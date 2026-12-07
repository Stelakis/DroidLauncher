using DroidLauncher.Core.Images;

namespace DroidLauncher.Core.Avd;

/// <summary>
/// An existing Android Virtual Device. Each AVD is two things in the AVD home folder:
///   NAME.ini         a small pointer file:  path=C:\Users\…\.android\avd\NAME.avd
///   NAME.avd\        the device folder: config.ini (settings), userdata, snapshots, sdcard.img, …
/// </summary>
public sealed record AvdInfo(string Name, string Directory, string? DisplayName, SystemImage? Image, string? DeviceId)
{
    public string ConfigPath => Path.Combine(Directory, "config.ini");
    public string Title => DisplayName ?? Name;
    public string AndroidVersion => Image?.Api.FriendlyName ?? "Unknown system image";
}

/// <summary>One emulator process (launcher or engine) and the RAM it uses right now (working set).</summary>
public sealed record AvdProcess(string AvdName, int ProcessId, int MemoryMb);

public static class SystemInfo
{
    /// <summary>Total physical RAM in MB.</summary>
    public static int TotalRamMb => (int)(MemoryStatus().TotalPhys / 1024 / 1024);
    /// <summary>RAM currently available to new programs, in MB.</summary>
    public static int AvailableRamMb => (int)(MemoryStatus().AvailPhys / 1024 / 1024);
    /// <summary>Logical cores, e.g. 16 on a Ryzen 7 5700X (8 cores × 2 threads).</summary>
    public static int LogicalCores => Environment.ProcessorCount;

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct MEMORYSTATUSEX
    {
        public uint Length, MemoryLoad;
        public ulong TotalPhys, AvailPhys, TotalPageFile, AvailPageFile, TotalVirtual, AvailVirtual, AvailExtendedVirtual;
    }

    [System.Runtime.InteropServices.DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX buffer);

    private static MEMORYSTATUSEX MemoryStatus()
    {
        var s = new MEMORYSTATUSEX { Length = (uint)System.Runtime.InteropServices.Marshal.SizeOf<MEMORYSTATUSEX>() };
        GlobalMemoryStatusEx(ref s);
        return s;
    }
}
