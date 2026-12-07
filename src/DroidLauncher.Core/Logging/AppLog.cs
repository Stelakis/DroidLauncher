using System.Collections.Concurrent;
using System.Text;

namespace DroidLauncher.Core.Logging;

public enum LogLevel { Debug, Info, Warning, Error, ToolOutput }

/// <summary>One line in the log. "Source" is e.g. "sdkmanager" or "app".</summary>
public sealed record LogEntry(DateTime Time, LogLevel Level, string Source, string Message);

/// <summary>
/// The single log of the application.
///  - Anything can call Write() from any thread (it's thread-safe).
///  - The UI subscribes to <see cref="EntryWritten"/> to show a live log panel.
///  - Everything is also appended to a daily file in %LOCALAPPDATA%\DroidLauncher\logs,
///    which is where full stack traces end up.
/// </summary>
public sealed class AppLog : IDisposable
{
    private readonly BlockingCollection<LogEntry> _fileQueue = new(new ConcurrentQueue<LogEntry>());
    private readonly Thread _fileWriter;

    public string LogDirectory { get; }

    /// <summary>Raised on the thread that called Write(). UI code must marshal to the dispatcher.</summary>
    public event Action<LogEntry>? EntryWritten;

    public AppLog(string? logDirectory = null)
    {
        LogDirectory = logDirectory ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DroidLauncher", "logs");
        Directory.CreateDirectory(LogDirectory);

        // A dedicated background thread writes to disk, so logging never blocks the caller
        // (tool output can be hundreds of lines per second during an install).
        _fileWriter = new Thread(WriteFileLoop) { IsBackground = true, Name = "LogFileWriter" };
        _fileWriter.Start();
    }

    public void Write(LogLevel level, string source, string message)
    {
        var entry = new LogEntry(DateTime.Now, level, source, message);
        if (!_fileQueue.IsAddingCompleted) _fileQueue.Add(entry);
        EntryWritten?.Invoke(entry);
    }

    public void Info(string message, string source = "app") => Write(LogLevel.Info, source, message);
    public void Warn(string message, string source = "app") => Write(LogLevel.Warning, source, message);
    public void Debug(string message, string source = "app") => Write(LogLevel.Debug, source, message);

    /// <summary>Logs an error. The full exception (with stack trace) goes to the log, never to a dialog.</summary>
    public void Error(string message, Exception? ex = null, string source = "app")
    {
        Write(LogLevel.Error, source, ex is null ? message : $"{message}{Environment.NewLine}{ex}");
    }

    private void WriteFileLoop()
    {
        foreach (var e in _fileQueue.GetConsumingEnumerable())
        {
            try
            {
                var file = Path.Combine(LogDirectory, $"{e.Time:yyyy-MM-dd}.log");
                File.AppendAllText(file, $"{e.Time:HH:mm:ss.fff} [{e.Level,-10}] {e.Source}: {e.Message}{Environment.NewLine}", Encoding.UTF8);
            }
            catch
            {
                // Logging must never crash the app (e.g. disk full / file locked).
            }
        }
    }

    public void Dispose()
    {
        _fileQueue.CompleteAdding();
        _fileWriter.Join(TimeSpan.FromSeconds(2));
    }
}
