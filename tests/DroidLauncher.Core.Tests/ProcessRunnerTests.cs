using DroidLauncher.Core.Errors;
using DroidLauncher.Core.Logging;
using DroidLauncher.Core.Processes;
using DroidLauncher.Core.Sdk;

namespace DroidLauncher.Core.Tests;

/// <summary>These run real processes (cmd.exe), so they test the actual Windows behaviour.</summary>
public sealed class ProcessRunnerTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("dl-tests").FullName;
    private readonly AppLog _log;
    private readonly ProcessRunner _runner;

    public ProcessRunnerTests()
    {
        _log = new AppLog(Path.Combine(_dir, "logs"));
        _runner = new ProcessRunner(_log);
    }

    [Fact]
    public async Task Bat_file_receives_semicolon_arguments_intact()
    {
        // sdkmanager.bat gets package ids like "system-images;android-34;google_apis;x86_64".
        // Without correct quoting, cmd.exe would split them at the semicolons.
        var bat = Path.Combine(_dir, "echo args.bat"); // the space in the name matters too
        File.WriteAllText(bat, "@echo off\r\necho [%~1]\r\necho [%~2]\r\n");

        var r = await _runner.RunAsync(bat, ["system-images;android-34;google_apis;x86_64", "C:\\some path\\x"]);

        Assert.True(r.Success);
        Assert.Contains("[system-images;android-34;google_apis;x86_64]", r.StdOut);
        Assert.Contains("[C:\\some path\\x]", r.StdOut);
    }

    [Fact]
    public async Task Streams_lines_split_on_carriage_return()
    {
        // Emulates sdkmanager's progress bar: two updates on one console line, separated only by \r.
        // ("type" prints the file's raw bytes; cmd.exe would strip a \r inside a .bat line.)
        var data = Path.Combine(_dir, "progress.txt");
        File.WriteAllText(data, "[=   ] 10%\r[==  ] 50%\r\ndone\r\n");
        var cmd = Path.Combine(Environment.SystemDirectory, "cmd.exe");

        var lines = new List<string>();
        await _runner.RunAsync(cmd, ["/c", "type", data], new ProcessOptions { OnLine = l => { lock (lines) lines.Add(l); } });

        Assert.Contains("done", lines);
        Assert.Contains(lines, l => l.Contains("10%"));
        Assert.Contains(lines, l => l.Contains("50%") && !l.Contains("10%"));
    }

    [Fact]
    public async Task Interactive_session_answers_prompt_without_newline()
    {
        var bat = Path.Combine(_dir, "ask.bat");
        File.WriteAllText(bat, "@echo off\r\nset /p ans=Accept? (y/N): \r\necho you said %ans%\r\n");

        await using var s = _runner.StartInteractive(bat, []);
        var prompt = await s.WaitForAsync(LicenseService.IsPrompt, CancellationToken.None);
        Assert.NotNull(prompt);
        await s.SendLineAsync("y");
        Assert.Equal(0, await s.WaitForExitAsync(CancellationToken.None));
        Assert.Contains("you said y", s.RemainingOutput);
    }

    [Fact]
    public async Task Cancellation_kills_the_process()
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(300));
        var cmd = Path.Combine(Environment.SystemDirectory, "cmd.exe");
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            _runner.RunAsync(cmd, ["/c", "ping -n 30 127.0.0.1 >nul"], null, cts.Token));
    }

    [Fact]
    public void Refuses_unsafe_cmd_arguments() =>
        Assert.Throws<DroidLauncherException>(() => ProcessRunner.QuoteForCmd("50%done"));

    [Fact]
    public async Task Missing_program_gives_friendly_error()
    {
        var ex = await Assert.ThrowsAsync<DroidLauncherException>(() => _runner.RunAsync(Path.Combine(_dir, "nope.exe"), []));
        Assert.Contains("Could not start", ex.UserMessage);
    }

    public void Dispose()
    {
        _log.Dispose();
        try { Directory.Delete(_dir, true); } catch { }
    }
}

public sealed class SdkLocatorTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("dl-sdk").FullName;

    [Fact]
    public void Detects_components()
    {
        Directory.CreateDirectory(Path.Combine(_root, "cmdline-tools", "latest", "bin"));
        File.WriteAllText(Path.Combine(_root, "cmdline-tools", "latest", "bin", "sdkmanager.bat"), "");
        File.WriteAllText(Path.Combine(_root, "cmdline-tools", "latest", "bin", "avdmanager.bat"), "");
        Directory.CreateDirectory(Path.Combine(_root, "platform-tools"));
        File.WriteAllText(Path.Combine(_root, "platform-tools", "adb.exe"), "");

        var info = SdkLocator.Locate(_root)!;
        Assert.Equal("settings", info.Origin);
        Assert.True(info.HasCmdlineTools);
        Assert.True(info.HasPlatformTools);
        Assert.False(info.HasEmulator);
        Assert.False(info.IsComplete);
    }

    [Fact]
    public void Falls_back_to_versioned_cmdline_tools_folder()
    {
        foreach (var v in new[] { "9.0", "19.0" })
        {
            var bin = Path.Combine(_root, "cmdline-tools", v, "bin");
            Directory.CreateDirectory(bin);
            File.WriteAllText(Path.Combine(bin, "sdkmanager.bat"), "");
            File.WriteAllText(Path.Combine(bin, "avdmanager.bat"), "");
        }
        var info = SdkLocator.Inspect(_root, "test");
        Assert.Contains(Path.Combine("cmdline-tools", "19.0"), info.SdkManager);
    }

    [Fact]
    public void Detects_new_android_cli()
    {
        var bin = Path.Combine(_root, "cmdline-tools", "latest", "bin");
        Directory.CreateDirectory(bin);
        foreach (var f in new[] { "sdkmanager.bat", "avdmanager.bat", "android.exe" }) File.WriteAllText(Path.Combine(bin, f), "");
        Assert.Equal(Path.Combine(bin, "android.exe"), SdkLocator.Inspect(_root, "test").AndroidCli);
    }

    [Theory]
    [InlineData("E:\\")]
    [InlineData("E:")]
    [InlineData("C:\\")]
    public void Drive_root_is_not_a_valid_sdk_folder(string path)
    {
        Assert.Contains("root of a drive", SdkLocator.ValidateSdkPath(path));
        Assert.Equal(Path.Combine(Path.GetPathRoot(Path.GetFullPath(path))!, "Android", "Sdk"), SdkLocator.SuggestSdkPath(path));
    }

    [Fact]
    public void Non_ascii_path_is_rejected() =>
        Assert.Contains("non-English", SdkLocator.ValidateSdkPath("C:\\Χρήστες\\Sdk"));

    [Fact]
    public void Normal_folder_is_valid() => Assert.Null(SdkLocator.ValidateSdkPath("E:\\Android\\Sdk"));

    [Fact]
    public void Relocator_moves_only_sdk_folders()
    {
        var from = Path.Combine(_root, "drive");
        var to = Path.Combine(_root, "drive", "Android", "Sdk");
        Directory.CreateDirectory(Path.Combine(from, "cmdline-tools", "latest"));
        Directory.CreateDirectory(Path.Combine(from, "SteamLibrary"));

        var movable = SdkRelocator.FindMovable(from, to);
        Assert.Equal(["cmdline-tools"], movable);

        using var log = new AppLog(Path.Combine(_root, "logs"));
        SdkRelocator.Move(from, to, movable, log);
        Assert.True(Directory.Exists(Path.Combine(to, "cmdline-tools", "latest")));
        Assert.True(Directory.Exists(Path.Combine(from, "SteamLibrary")));
        Assert.False(Directory.Exists(Path.Combine(from, "cmdline-tools")));
    }

    public void Dispose() { try { Directory.Delete(_root, true); } catch { } }
}
