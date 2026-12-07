using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DroidLauncher.App.Services;
using DroidLauncher.Core.Errors;
using DroidLauncher.Core.Logging;
using DroidLauncher.Core.Sdk;

namespace DroidLauncher.App.ViewModels;

/// <summary>
/// Base class for pages that run long operations. It provides:
///  • IsBusy / BusyText / progress bar state for the UI
///  • a Cancel command
///  • one place that turns exceptions into a friendly dialog (stack trace → log)
///
/// [ObservableProperty] is a CommunityToolkit.Mvvm source generator: for a field "isBusy" it writes
/// a public "IsBusy" property that raises PropertyChanged, which is what WPF bindings listen to.
/// </summary>
public abstract partial class BusyViewModel : ObservableObject
{
    protected readonly AppLog Log;
    protected readonly IDialogService Dialogs;
    private CancellationTokenSource? _cts;

    protected BusyViewModel(AppLog log, IDialogService dialogs)
    {
        Log = log;
        Dialogs = dialogs;
    }

    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsIdle))]
    private bool _isBusy;

    public bool IsIdle => !IsBusy;

    [ObservableProperty] private string? _busyText;
    [ObservableProperty] private double _progressValue;          // 0..100
    [ObservableProperty] private bool _progressIndeterminate = true;

    [RelayCommand]
    private void Cancel() => _cts?.Cancel();

    /// <summary>
    /// Runs <paramref name="work"/> with busy UI, progress reporting and friendly error handling.
    /// Progress&lt;T&gt; captures the UI thread when it's created, so reports from background threads
    /// are delivered back on the UI thread automatically.
    /// </summary>
    protected async Task RunBusyAsync(string text, Func<CancellationToken, IProgress<OperationProgress>, Task> work)
    {
        if (IsBusy) return;
        IsBusy = true;
        BusyText = text;
        ProgressIndeterminate = true;
        ProgressValue = 0;
        _cts = new CancellationTokenSource();

        var progress = new Progress<OperationProgress>(p =>
        {
            BusyText = p.Status;
            if (p.Fraction is double f)
            {
                ProgressIndeterminate = false;
                ProgressValue = Math.Clamp(f * 100, 0, 100);
            }
            else ProgressIndeterminate = true;
        });

        try
        {
            await work(_cts.Token, progress);
        }
        catch (OperationCanceledException)
        {
            Log.Warn($"Cancelled: {text}");
        }
        catch (Exception ex)
        {
            Log.Error($"{text} failed", ex);
            Dialogs.ShowError(ErrorTranslator.ToUserMessage(ex));
        }
        finally
        {
            _cts.Dispose();
            _cts = null;
            IsBusy = false;
            BusyText = null;
        }
    }
}
