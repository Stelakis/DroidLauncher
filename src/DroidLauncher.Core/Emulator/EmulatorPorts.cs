using System.Net.NetworkInformation;
using DroidLauncher.Core.Errors;

namespace DroidLauncher.Core.Emulator;

/// <summary>
/// Every running emulator uses two TCP ports on 127.0.0.1:
///   • an even "console" port (5554, 5556, …): a telnet control interface
///   • the next odd port (5555, 5557, …): where adb connects to the device
/// The adb serial is "emulator-&lt;console port&gt;". adb only scans 5554–5585 for emulators by itself,
/// so that's the range we use (16 emulators at once, far more than RAM allows anyway).
///
/// We pick the port ourselves instead of letting emulator.exe choose, so we know the serial
/// from the start and can follow the boot with adb.
/// </summary>
public static class EmulatorPorts
{
    public const int First = 5554;
    public const int Last = 5584;

    /// <summary>First free console port; <paramref name="reserved"/> are ports of emulators we started that may not be listening yet.</summary>
    public static int FindFree(IReadOnlySet<int> inUse, IEnumerable<int> reserved)
    {
        var taken = new HashSet<int>(inUse);
        taken.UnionWith(reserved);
        for (int p = First; p <= Last; p += 2)
            if (!taken.Contains(p) && !taken.Contains(p + 1)) return p;
        throw new DroidLauncherException(
            $"No free emulator port between {First} and {Last + 1}. Close some running emulators and try again.");
    }

    /// <summary>TCP ports something on this PC is listening on right now.</summary>
    public static IReadOnlySet<int> ListeningPorts() =>
        IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners().Select(e => e.Port).ToHashSet();
}
