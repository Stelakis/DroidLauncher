using System.Diagnostics;
using System.Text;
using DroidLauncher.Core.Logging;

namespace DroidLauncher.Core.Processes;

/// <summary>
/// A running process we talk to: wait for some text (a prompt) to appear, then answer it.
/// Think of it as a tiny version of the Unix "expect" tool.
/// </summary>
public sealed class InteractiveProcess : IAsyncDisposable
{
    private readonly Process _process;
    private readonly StringBuilder _pending = new();   // output not yet consumed by WaitForAsync
    private readonly object _lock = new();
    private readonly SemaphoreSlim _changed = new(0);
    private readonly Task _pumps;

    internal InteractiveProcess(Process process, AppLog log, string source, bool logOutput)
    {
        _process = process;
        void OnLine(string l) { if (logOutput) log.Write(LogLevel.ToolOutput, source, l); }
        void OnChunk(string chunk)
        {
            lock (_lock) _pending.Append(chunk);
            _changed.Release();
        }
        _pumps = Task.WhenAll(
            ProcessRunner.PumpAsync(process.StandardOutput, null, OnLine, OnChunk),
            ProcessRunner.PumpAsync(process.StandardError, null, OnLine, OnChunk))
            .ContinueWith(_ => _changed.Release(), TaskScheduler.Default);
    }

    public bool HasExited => _process.HasExited;
    public int ExitCode => _process.ExitCode;

    /// <summary>
    /// Waits until the unconsumed output satisfies <paramref name="isPrompt"/>.
    /// Returns that text (and consumes it), or null if the process ended first.
    /// </summary>
    public async Task<string?> WaitForAsync(Func<string, bool> isPrompt, CancellationToken ct)
    {
        while (true)
        {
            lock (_lock)
            {
                var text = _pending.ToString();
                if (isPrompt(text)) { _pending.Clear(); return text; }
            }
            if (_pumps.IsCompleted) return null;
            await _changed.WaitAsync(ct);
        }
    }

    public async Task SendLineAsync(string line)
    {
        await _process.StandardInput.WriteLineAsync(line);
        await _process.StandardInput.FlushAsync();
    }

    /// <summary>All output that arrived after the last matched prompt.</summary>
    public string RemainingOutput { get { lock (_lock) return _pending.ToString(); } }

    public async Task<int> WaitForExitAsync(CancellationToken ct)
    {
        try { _process.StandardInput.Close(); } catch { }
        await using (ct.Register(() => ProcessRunner.TryKill(_process)))
        {
            await _process.WaitForExitAsync(CancellationToken.None);
            await _pumps;
        }
        ct.ThrowIfCancellationRequested();
        return _process.ExitCode;
    }

    public async ValueTask DisposeAsync()
    {
        ProcessRunner.TryKill(_process);
        try { await _pumps.WaitAsync(TimeSpan.FromSeconds(3)); } catch { }
        _process.Dispose();
        _changed.Dispose();
    }
}
