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
        StreamWriter? writer = null;
        string? currentFile = null;
        bool reportedFailure = false;

        foreach (var e in _fileQueue.GetConsumingEnumerable())
        {
            try
            {
                var file = Path.Combine(LogDirectory, $"{e.Time:yyyy-MM-dd}.log");
                if (file != currentFile) // first entry, or the date changed at midnight
                {
                    writer?.Dispose();
                    // FileShare.ReadWrite: other programs (and a second DroidLauncher) may read or append at the same time.
                    var stream = new FileStream(file, FileMode.Append, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
                    writer = new StreamWriter(stream, new UTF8Encoding(false)) { AutoFlush = true };
                    currentFile = file;
                }
                writer!.WriteLine($"{e.Time:HH:mm:ss.fff} [{e.Level,-10}] {e.Source}: {e.Message}");
                reportedFailure = false;
            }
            catch (Exception ex)
            {
                // Logging must never crash the app, but it mustn't fail silently either:
                // tell the log panel once (UI only, since the file is what's broken).
                writer?.Dispose();
                writer = null;
                currentFile = null;
                if (!reportedFailure)
                {
                    reportedFailure = true;
                    EntryWritten?.Invoke(new LogEntry(DateTime.Now, LogLevel.Warning, "app",
                        $"Could not write the log file in {LogDirectory}: {ex.Message}"));
                }
            }
        }
        writer?.Dispose();
    }

    public void Dispose()
    {
        _fileQueue.CompleteAdding();
        _fileWriter.Join(TimeSpan.FromSeconds(2));
    }
}
