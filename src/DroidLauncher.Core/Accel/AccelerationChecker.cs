using System.Diagnostics;
using System.Management;
using DroidLauncher.Core.Logging;
using DroidLauncher.Core.Processes;
using DroidLauncher.Core.Sdk;

namespace DroidLauncher.Core.Accel;

public enum AccelBackend { None, Whpx, Aehd, Other }

/// <summary>Parsed output of "emulator -accel-check".</summary>
public sealed record AccelCheckResult(int Code, string Message, AccelBackend Backend)
{
    public bool Usable => Code == 0;
}

public sealed class AccelStatus
{
    /// <summary>SVM enabled in BIOS? null = Windows can't tell (it hides this when a hypervisor is already running).</summary>
    public bool? VirtualizationInFirmware { get; init; }
    /// <summary>True when Windows itself runs on a hypervisor (Hyper-V / WHPX / VBS active).</summary>
    public bool HypervisorPresent { get; init; }
    public bool AehdServiceInstalled { get; init; }
    /// <summary>null when the emulator isn't installed yet, so we couldn't ask it.</summary>
    public AccelCheckResult? Emulator { get; init; }

    public bool IsReady => Emulator?.Usable == true;
    public List<string> Advice { get; } = [];
}

/// <summary>
/// Checks whether x86_64 Android can run with hardware acceleration on this PC.
/// On AMD CPUs the emulator uses either:
///   • WHPX: Windows Hypervisor Platform, a Windows feature (recommended), or
///   • AEHD: Android Emulator Hypervisor Driver, a separate driver from Google.
/// Both need AMD-V ("SVM Mode") switched on in the BIOS/UEFI.
/// Without acceleration the emulator either refuses to start or is unusably slow.
/// </summary>
public sealed class AccelerationChecker
{
    private readonly ProcessRunner _runner;
    private readonly SdkEnvironment _env;
    private readonly AppLog _log;

    public AccelerationChecker(ProcessRunner runner, SdkEnvironment env, AppLog log)
    {
        _runner = runner;
        _env = env;
        _log = log;
    }

    public async Task<AccelStatus> CheckAsync(CancellationToken ct)
    {
        var (firmware, hypervisor) = await Task.Run(QueryWmi, ct);
        var aehd = await IsAehdInstalledAsync(ct);

        AccelCheckResult? emu = null;
        if (_env.Sdk?.Emulator is { } emulatorExe)
        {
            var options = _env.CreateOptions("emulator");
            options.LogOutput = false; // the one-line summary below says the same thing more readably
            var r = await _runner.RunAsync(emulatorExe, ["-accel-check"], options, ct);
            emu = ParseAccelCheck(r.AllOutput);
            if (emu is null) _log.Warn("Could not parse 'emulator -accel-check' output.");
        }

        var status = new AccelStatus
        {
            VirtualizationInFirmware = hypervisor ? null : firmware, // see property comment
            HypervisorPresent = hypervisor,
            AehdServiceInstalled = aehd,
            Emulator = emu,
        };
        BuildAdvice(status);
        _log.Info($"Acceleration: BIOS virtualization={firmware?.ToString() ?? "unknown"}, Windows hypervisor running={hypervisor}, " +
                  $"AEHD installed={aehd}, emulator check={(emu is null ? "not run (emulator not installed)" : $"code {emu.Code}: {emu.Message}")}");
        return status;
    }

    internal static void BuildAdvice(AccelStatus s)
    {
        if (s.IsReady) return;

        if (s.VirtualizationInFirmware == false)
        {
            s.Advice.Add("Virtualization (AMD-V / \"SVM Mode\") is OFF in your BIOS/UEFI. Restart the PC, enter the BIOS setup " +
                         "(usually Del or F2 during boot) and enable \"SVM Mode\". It's typically under Advanced → CPU Configuration " +
                         "(MSI: OC → Advanced CPU Configuration). Save and reboot.");
        }
        if (s.Emulator is null)
        {
            s.Advice.Add("The Android Emulator isn't installed yet, so its own acceleration check couldn't run. Install the SDK first.");
            return;
        }
        if (s.Emulator.Backend != AccelBackend.Whpx && !s.AehdServiceInstalled)
        {
            s.Advice.Add("Turn on \"Windows Hypervisor Platform\": Start → \"Turn Windows features on or off\" → tick " +
                         "\"Windows Hypervisor Platform\" → OK → restart. (Or use the button below, which asks for admin rights.)");
        }
        if (s.AehdServiceInstalled && s.Emulator.Backend != AccelBackend.Aehd)
        {
            s.Advice.Add("The AEHD driver is installed but not usable. If you use WHPX instead, you can remove AEHD; " +
                         "AEHD and Hyper-V/WHPX can't both be active.");
        }
    }

    /// <summary>
    /// Output looks like:
    ///   accel:
    ///   0
    ///   WHPX(10.0.26100) is installed and usable.
    ///   accel
    /// The number is the status code (0 = OK).
    /// </summary>
    internal static AccelCheckResult? ParseAccelCheck(string output)
    {
        var lines = output.Replace("\r", "").Split('\n').Select(l => l.Trim()).ToList();
        var start = lines.IndexOf("accel:");
        if (start < 0 || start + 1 >= lines.Count || !int.TryParse(lines[start + 1], out var code)) return null;

        var end = lines.IndexOf("accel", start + 2);
        var messageLines = lines.Skip(start + 2).Take((end < 0 ? lines.Count : end) - (start + 2)).Where(l => l.Length > 0);
        var message = string.Join(" ", messageLines);

        var backend = message.Contains("WHPX", StringComparison.OrdinalIgnoreCase) ? AccelBackend.Whpx
            : message.Contains("AEHD", StringComparison.OrdinalIgnoreCase) || message.Contains("GVM", StringComparison.OrdinalIgnoreCase) ? AccelBackend.Aehd
            : code == 0 ? AccelBackend.Other : AccelBackend.None;
        return new AccelCheckResult(code, message, backend);
    }

    private (bool? Firmware, bool Hypervisor) QueryWmi()
    {
        bool? firmware = null;
        bool hypervisor = false;
        try
        {
            using (var cpu = new ManagementObjectSearcher("SELECT VirtualizationFirmwareEnabled FROM Win32_Processor"))
                foreach (var o in cpu.Get()) firmware = o["VirtualizationFirmwareEnabled"] as bool?;
            using (var cs = new ManagementObjectSearcher("SELECT HypervisorPresent FROM Win32_ComputerSystem"))
                foreach (var o in cs.Get()) hypervisor = o["HypervisorPresent"] as bool? ?? false;
        }
        catch (Exception ex)
        {
            _log.Error("WMI query for virtualization status failed", ex);
        }
        return (firmware, hypervisor);
    }

    private async Task<bool> IsAehdInstalledAsync(CancellationToken ct)
    {
        try
        {
            var r = await _runner.RunAsync(Path.Combine(Environment.SystemDirectory, "sc.exe"), ["query", "aehd"],
                new ProcessOptions { LogOutput = false, LogSource = "sc" }, ct);
            return r.Success; // exit 1060 = service does not exist
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.Error("Could not query the AEHD service", ex);
            return false;
        }
    }

    /// <summary>
    /// Enables the "Windows Hypervisor Platform" feature. This changes system settings, so the UI
    /// must ask you first. Windows then shows its own UAC prompt. A restart is needed afterwards.
    /// Returns true if the command reported success.
    /// </summary>
    public async Task<bool> EnableWhpxElevatedAsync(CancellationToken ct)
    {
        _log.Info("Requesting admin rights to enable Windows Hypervisor Platform…");
        var psi = new ProcessStartInfo
        {
            FileName = "powershell.exe",
            Arguments = "-NoProfile -ExecutionPolicy Bypass -Command \"try { Enable-WindowsOptionalFeature -Online -FeatureName HypervisorPlatform -All -NoRestart -ErrorAction Stop | Out-Null; exit 0 } catch { exit 1 }\"",
            UseShellExecute = true,   // needed for Verb=runas (UAC elevation); output can't be redirected
            Verb = "runas",
            WindowStyle = ProcessWindowStyle.Hidden,
        };
        try
        {
            using var p = Process.Start(psi)!;
            await p.WaitForExitAsync(ct);
            _log.Info($"Enable-WindowsOptionalFeature exit code {p.ExitCode}");
            return p.ExitCode == 0;
        }
        catch (System.ComponentModel.Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            _log.Warn("UAC prompt was declined.");
            return false;
        }
    }
}
