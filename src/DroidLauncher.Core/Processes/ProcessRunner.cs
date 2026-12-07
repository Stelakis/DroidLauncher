using System.Diagnostics;
using System.Text;
using DroidLauncher.Core.Errors;
using DroidLauncher.Core.Logging;

namespace DroidLauncher.Core.Processes;

public sealed record ProcessResult(int ExitCode, string StdOut, string StdErr)
{
    public bool Success => ExitCode == 0;
    /// <summary>stdout + stderr, handy for parsers that don't care which stream a line came from.</summary>
    public string AllOutput => StdOut + StdErr;
}

public sealed class ProcessOptions
{
    /// <summary>Extra environment variables for the child only (never changes the system environment).</summary>
    public Dictionary<string, string?> Environment { get; } = new(StringComparer.OrdinalIgnoreCase);
    public string? WorkingDirectory { get; set; }
    /// <summary>Text written to stdin right after start; stdin is then closed.</summary>
    public string? StandardInput { get; set; }
    /// <summary>Called for every output line (stdout and stderr), on a background thread.</summary>
    public Action<string>? OnLine { get; set; }
    /// <summary>Name shown in the log panel, e.g. "sdkmanager". Defaults to the exe name.</summary>
    public string? LogSource { get; set; }
    /// <summary>Set false for very chatty commands whose output we only parse.</summary>
    public bool LogOutput { get; set; } = true;
}

/// <summary>
/// The one place where external programs are started.
///
/// How it keeps the UI responsive: the process runs on its own, and we read its stdout/stderr
/// with async I/O (awaiting ReadAsync). While we're awaiting, the UI thread is free; when data arrives
/// the continuation runs on a thread-pool thread. Lines are pushed to the log as they arrive.
///
/// Lines are split on '\r' as well as '\n' because sdkmanager draws its progress bar by
/// rewriting the same console line with '\r'.
/// </summary>
public sealed class ProcessRunner
{
    private readonly AppLog _log;

    public ProcessRunner(AppLog log) => _log = log;

    public async Task<ProcessResult> RunAsync(string fileName, IEnumerable<string> args,
        ProcessOptions? options = null, CancellationToken ct = default)
    {
        options ??= new ProcessOptions();
        var argList = args.ToList();
        var source = options.LogSource ?? Path.GetFileNameWithoutExtension(fileName);

        using var process = new Process { StartInfo = BuildStartInfo(fileName, argList, options), EnableRaisingEvents = true };
        _log.Write(LogLevel.Debug, source, "> " + DisplayCommand(fileName, argList));

        StartOrThrow(process, fileName);

        var stdout = new StringBuilder();
        var stderr = new StringBuilder();
        void OnLine(string line)
        {
            if (options.LogOutput) _log.Write(LogLevel.ToolOutput, source, line);
            options.OnLine?.Invoke(line);
        }

        var outTask = PumpAsync(process.StandardOutput, stdout, OnLine, null);
        var errTask = PumpAsync(process.StandardError, stderr, OnLine, null);

        if (options.StandardInput is not null)
        {
            try { await process.StandardInput.WriteAsync(options.StandardInput); }
            catch (IOException) { /* process exited before reading stdin: not our problem */ }
        }
        try { process.StandardInput.Close(); } catch (IOException) { }

        // If the caller cancels (Cancel button), kill the whole tree: sdkmanager.bat -> cmd -> java.
        await using (ct.Register(() => TryKill(process)))
        {
            await process.WaitForExitAsync(CancellationToken.None);
            // Normally the pipes reach EOF right after exit. But "adb start-server" leaves a background
            // adb server running that can inherit our pipes, so EOF would never come: don't wait forever.
            await Task.WhenAny(Task.WhenAll(outTask, errTask), Task.Delay(TimeSpan.FromSeconds(3), CancellationToken.None));
        }
        ct.ThrowIfCancellationRequested();

        _log.Write(LogLevel.Debug, source, $"exited with code {process.ExitCode}");
        return new ProcessResult(process.ExitCode, stdout.ToString(), stderr.ToString());
    }

    /// <summary>
    /// Starts a process for a back-and-forth conversation (e.g. sdkmanager --licenses, which asks
    /// "Accept? (y/N):" and waits). Those prompts have no newline, so line-based reading
    /// would never see them: the session exposes the raw text as it arrives.
    /// </summary>
    public InteractiveProcess StartInteractive(string fileName, IEnumerable<string> args, ProcessOptions? options = null)
    {
        options ??= new ProcessOptions();
        var argList = args.ToList();
        var source = options.LogSource ?? Path.GetFileNameWithoutExtension(fileName);
        var process = new Process { StartInfo = BuildStartInfo(fileName, argList, options), EnableRaisingEvents = true };
        _log.Write(LogLevel.Debug, source, "> " + DisplayCommand(fileName, argList));
        StartOrThrow(process, fileName);
        return new InteractiveProcess(process, _log, source, options.LogOutput);
    }

    /// <summary>Starts a long-running program (e.g. emulator.exe) and returns immediately.</summary>
    public Process StartDetached(string fileName, IEnumerable<string> args, ProcessOptions? options = null)
    {
        options ??= new ProcessOptions();
        var argList = args.ToList();
        var source = options.LogSource ?? Path.GetFileNameWithoutExtension(fileName);
        var process = new Process { StartInfo = BuildStartInfo(fileName, argList, options), EnableRaisingEvents = true };
        _log.Write(LogLevel.Debug, source, "> " + DisplayCommand(fileName, argList));
        StartOrThrow(process, fileName);
        process.StandardInput.Close();
        void OnLine(string line)
        {
            if (options.LogOutput) _log.Write(LogLevel.ToolOutput, source, line);
            options.OnLine?.Invoke(line);
        }
        _ = PumpAsync(process.StandardOutput, null, OnLine, null);
        _ = PumpAsync(process.StandardError, null, OnLine, null);
        return process;
    }

    internal static ProcessStartInfo BuildStartInfo(string fileName, IReadOnlyList<string> args, ProcessOptions options)
    {
        var psi = new ProcessStartInfo
        {
            UseShellExecute = false,          // required to redirect streams
            CreateNoWindow = true,            // no black console windows popping up
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            WorkingDirectory = options.WorkingDirectory ?? "",
        };

        var ext = Path.GetExtension(fileName);
        if (ext.Equals(".bat", StringComparison.OrdinalIgnoreCase) || ext.Equals(".cmd", StringComparison.OrdinalIgnoreCase))
        {
            // sdkmanager/avdmanager are .bat files, which really run inside cmd.exe.
            // cmd treats ';' (as in "system-images;android-34;google_apis;x86_64") and other characters
            // specially, so we quote every argument ourselves and use the documented /s /c "..." form.
            psi.FileName = Path.Combine(Environment.SystemDirectory, "cmd.exe");
            psi.Arguments = "/d /s /c \"" + string.Join(' ', new[] { fileName }.Concat(args).Select(QuoteForCmd)) + "\"";
        }
        else
        {
            psi.FileName = fileName;
            foreach (var a in args) psi.ArgumentList.Add(a); // .NET quotes these correctly for us
        }

        foreach (var (k, v) in options.Environment)
        {
            if (v is null) psi.Environment.Remove(k);
            else psi.Environment[k] = v;
        }
        return psi;
    }

    internal static string QuoteForCmd(string arg)
    {
        // A double quote or % inside an argument can't be passed safely through cmd.exe.
        // None of our arguments (package ids, AVD names, paths) need them, so refuse loudly.
        if (arg.Contains('"') || arg.Contains('%'))
            throw new DroidLauncherException("A name or path contains a character (\" or %) that can't be passed to the SDK tools. Please rename it.",
                $"Unsafe argument for cmd.exe: {arg}");
        return "\"" + arg + "\"";
    }

    private static string DisplayCommand(string fileName, IEnumerable<string> args) =>
        string.Join(' ', new[] { fileName }.Concat(args).Select(a => a.Contains(' ') ? $"\"{a}\"" : a));

    private static void StartOrThrow(Process process, string fileName)
    {
        try
        {
            process.Start();
        }
        catch (System.ComponentModel.Win32Exception ex)
        {
            throw new DroidLauncherException(
                $"Could not start {Path.GetFileName(fileName)}. Re-run the setup checks to make sure the Android SDK is installed.",
                $"Failed to start '{fileName}'", ex);
        }
    }

    internal static void TryKill(Process p)
    {
        try { if (!p.HasExited) p.Kill(entireProcessTree: true); } catch { /* already gone */ }
    }

    /// <summary>
    /// Reads a stream until EOF, splitting into lines on \r or \n.
    /// <paramref name="onChunk"/> receives raw text (used by interactive sessions to see prompts).
    /// </summary>
    internal static async Task PumpAsync(StreamReader reader, StringBuilder? capture, Action<string> onLine, Action<string>? onChunk)
    {
        var buffer = new char[4096];
        var line = new StringBuilder();
        int n;
        try
        {
            while ((n = await reader.ReadAsync(buffer.AsMemory())) > 0)
            {
                capture?.Append(buffer, 0, n);
                onChunk?.Invoke(new string(buffer, 0, n));
                for (int i = 0; i < n; i++)
                {
                    char c = buffer[i];
                    if (c == '\r' || c == '\n')
                    {
                        if (line.Length > 0) { onLine(line.ToString()); line.Clear(); }
                    }
                    else line.Append(c);
                }
            }
        }
        catch (ObjectDisposedException) { /* process disposed while reading */ }
        catch (IOException) { /* pipe broken because the process was killed */ }
        if (line.Length > 0) onLine(line.ToString());
    }
}
