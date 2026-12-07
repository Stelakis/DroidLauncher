using DroidLauncher.Core.Errors;
using DroidLauncher.Core.Processes;

namespace DroidLauncher.Core.Sdk;

/// <summary>
/// Installs Microsoft Build of OpenJDK 21 (an LTS Java release) with winget, Windows' own package manager.
/// Only called after you confirm in the UI. The JDK's installer shows its own UAC prompt.
/// </summary>
public sealed class JdkInstaller
{
    public const string WingetPackageId = "Microsoft.OpenJDK.21";
    private readonly ProcessRunner _runner;

    public JdkInstaller(ProcessRunner runner) => _runner = runner;

    public async Task InstallAsync(CancellationToken ct)
    {
        var options = new ProcessOptions { LogSource = "winget" };
        var result = await _runner.RunAsync("winget.exe",
            ["install", "--id", WingetPackageId, "--exact", "--source", "winget",
             "--accept-package-agreements", "--accept-source-agreements", "--disable-interactivity"],
            options, ct);

        // winget returns a non-zero code when the package is already installed; that's fine for us.
        const int AlreadyInstalled = unchecked((int)0x8A15002B);
        if (!result.Success && result.ExitCode != AlreadyInstalled && !result.StdOut.Contains("already installed", StringComparison.OrdinalIgnoreCase))
        {
            throw new DroidLauncherException("Installing Java with winget failed. You can install any JDK 17+ manually and pick its folder on the Setup page.",
                $"winget exit code 0x{result.ExitCode:X8}");
        }
    }
}
