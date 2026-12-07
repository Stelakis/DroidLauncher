using System.Net.Http;
using System.Windows;
using System.Windows.Threading;
using DroidLauncher.App.Services;
using DroidLauncher.App.ViewModels;
using DroidLauncher.Core.Accel;
using DroidLauncher.Core.Adb;
using DroidLauncher.Core.Apps;
using DroidLauncher.Core.Emulator;
using DroidLauncher.Core.Avd;
using DroidLauncher.Core.Images;
using DroidLauncher.Core.Errors;
using DroidLauncher.Core.Logging;
using DroidLauncher.Core.Media;
using DroidLauncher.Core.Processes;
using DroidLauncher.Core.Sdk;
using DroidLauncher.Core.Settings;
using DroidLauncher.Core.Snapshots;
using Microsoft.Extensions.DependencyInjection;

namespace DroidLauncher.App;

/// <summary>
/// Entry point. Two jobs:
///  1. Build the dependency-injection container. Each class gets the services it needs in its constructor,
///     instead of creating them itself (which keeps classes small and testable).
///  2. Install global error handlers, so an unexpected exception shows a friendly message (stack trace → log)
///     instead of crashing the app.
/// </summary>
public partial class App : Application
{
    private ServiceProvider? _services;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        var services = new ServiceCollection();

        // Core (no UI)
        services.AddSingleton<AppLog>();
        services.AddSingleton(_ => { var s = new SettingsStore(); s.Load(); return s; });
        services.AddSingleton<SdkEnvironment>();
        services.AddSingleton<ProcessRunner>();
        services.AddSingleton(_ =>
        {
            var http = new HttpClient { Timeout = TimeSpan.FromMinutes(30) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("DroidLauncher/0.1");
            return http;
        });
        services.AddSingleton<SdkBootstrapper>();
        services.AddSingleton<SdkManagerService>();
        services.AddSingleton<LicenseService>();
        services.AddSingleton<JdkInstaller>();
        services.AddSingleton<AccelerationChecker>();
        services.AddSingleton<SystemImageService>();
        services.AddSingleton<AvdRepository>();
        services.AddSingleton<AvdManagerService>();
        services.AddSingleton<AdbService>();
        services.AddSingleton<EmulatorService>();
        services.AddSingleton<AppInstaller>();
        services.AddSingleton<SnapshotService>();
        services.AddSingleton<RootService>();
        services.AddSingleton<CaptureService>();

        // UI
        services.AddSingleton<IDialogService, DialogService>();
        services.AddSingleton<LogViewModel>();
        services.AddSingleton<SetupViewModel>();
        services.AddSingleton<ImagesViewModel>();
        services.AddSingleton<DevicesViewModel>();
        services.AddSingleton<SettingsViewModel>();
        services.AddSingleton<MainViewModel>();
        services.AddSingleton<MainWindow>();

        _services = services.BuildServiceProvider();

        var log = _services.GetRequiredService<AppLog>();
        _services.GetRequiredService<LogViewModel>(); // subscribe the log panel before the first message
        InstallGlobalErrorHandlers(log);
        log.Info($"DroidLauncher {typeof(App).Assembly.GetName().Version} starting. Log files: {log.LogDirectory}");

        // Light/dark as chosen on the Settings page (App.xaml starts with "System").
        SettingsViewModel.ApplyAppTheme(_services.GetRequiredService<SettingsStore>().Settings.Theme);

        var window = _services.GetRequiredService<MainWindow>();
        MainWindow = window;
        window.Show();

        // Developer options used for README screenshots:  DroidLauncher.exe --page 1 --screenshot out.png
        var p = Array.IndexOf(e.Args, "--page");
        if (p >= 0 && p + 1 < e.Args.Length && int.TryParse(e.Args[p + 1], out var page))
        {
            var main = _services.GetRequiredService<MainViewModel>();
            if (page >= 0 && page < main.AllItems.Count) main.Navigate(main.AllItems[page]);
        }
        var i = Array.IndexOf(e.Args, "--screenshot");
        if (i >= 0 && i + 1 < e.Args.Length) _ = SaveScreenshotAndExitAsync(window, e.Args[i + 1]);
    }

    private async Task SaveScreenshotAndExitAsync(Window window, string path)
    {
        await Task.Delay(TimeSpan.FromSeconds(15)); // let the startup checks and page loading finish
        var dpi = System.Windows.Media.VisualTreeHelper.GetDpi(window);
        var content = (FrameworkElement)window.Content;
        var bmp = new System.Windows.Media.Imaging.RenderTargetBitmap(
            (int)(content.ActualWidth * dpi.DpiScaleX), (int)(content.ActualHeight * dpi.DpiScaleY),
            dpi.PixelsPerInchX, dpi.PixelsPerInchY, System.Windows.Media.PixelFormats.Pbgra32);
        // Paint the window background first; otherwise transparent areas come out black.
        var visual = new System.Windows.Media.DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            // The Fluent window uses a see-through system backdrop; use the theme's solid base color instead.
            var background = window.TryFindResource("SolidBackgroundFillColorBaseBrush") as System.Windows.Media.Brush ?? window.Background;
            dc.DrawRectangle(background, null, new Rect(0, 0, content.ActualWidth, content.ActualHeight));
            dc.DrawRectangle(new System.Windows.Media.VisualBrush(content), null, new Rect(0, 0, content.ActualWidth, content.ActualHeight));
        }
        bmp.Render(visual);
        var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
        encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bmp));
        await using (var fs = System.IO.File.Create(path)) encoder.Save(fs);
        Shutdown();
    }

    private void InstallGlobalErrorHandlers(AppLog log)
    {
        // Exceptions on the UI thread: log the full details, show one friendly sentence, keep running.
        DispatcherUnhandledException += (_, e) =>
        {
            log.Error("Unhandled UI exception", e.Exception);
            MessageBox.Show(ErrorTranslator.ToUserMessage(e.Exception), "DroidLauncher", MessageBoxButton.OK, MessageBoxImage.Warning);
            e.Handled = true;
        };
        // A Task that failed and nobody awaited.
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            log.Error("Unobserved task exception", e.Exception);
            e.SetObserved();
        };
        // Background threads: can't be recovered, but at least it ends up in the log file.
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            log.Error("Fatal unhandled exception", e.ExceptionObject as Exception);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _services?.Dispose(); // flushes the log file
        base.OnExit(e);
    }
}
