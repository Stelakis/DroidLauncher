using System.Collections.Concurrent;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Text;
using System.Windows;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DroidLauncher.Core.Logging;

namespace DroidLauncher.App.ViewModels;

/// <summary>
/// Feeds the log panel.
///
/// Log entries arrive from many threads, sometimes hundreds per second (sdkmanager output).
/// Updating a WPF list once per line would swamp the UI thread. So entries go into a thread-safe queue,
/// and a timer on the UI thread moves them to the visible list in batches, 10 times a second.
/// </summary>
public sealed partial class LogViewModel : ObservableObject
{
    private const int MaxEntries = 5000;
    private readonly ConcurrentQueue<LogEntry> _incoming = new();
    private readonly AppLog _log;

    public ObservableCollection<LogEntry> Entries { get; } = [];

    [ObservableProperty] private bool _showDebug;
    [ObservableProperty] private bool _autoScroll = true;

    /// <summary>Raised after a batch was added, so the view can scroll to the bottom.</summary>
    public event Action? BatchAdded;

    public LogViewModel(AppLog log)
    {
        _log = log;
        log.EntryWritten += e => _incoming.Enqueue(e);

        var timer = new DispatcherTimer(TimeSpan.FromMilliseconds(100), DispatcherPriority.Background, (_, _) => Flush(),
            Application.Current.Dispatcher);
        timer.Start();
    }

    private void Flush()
    {
        bool added = false;
        while (_incoming.TryDequeue(out var e))
        {
            if (e.Level == LogLevel.Debug && !ShowDebug) continue;
            Entries.Add(e);
            added = true;
        }
        while (Entries.Count > MaxEntries) Entries.RemoveAt(0);
        if (added) BatchAdded?.Invoke();
    }

    [RelayCommand]
    private void Clear() => Entries.Clear();

    [RelayCommand]
    private void CopyAll()
    {
        var sb = new StringBuilder();
        foreach (var e in Entries) sb.AppendLine($"{e.Time:HH:mm:ss} [{e.Level}] {e.Source}: {e.Message}");
        Clipboard.SetText(sb.ToString());
    }

    [RelayCommand]
    private void OpenLogFolder() =>
        Process.Start(new ProcessStartInfo { FileName = _log.LogDirectory, UseShellExecute = true });
}
