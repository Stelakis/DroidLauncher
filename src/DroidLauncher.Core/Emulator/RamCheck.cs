namespace DroidLauncher.Core.Emulator;

/// <summary>
/// Decides whether starting one more emulator is likely to overload the PC's memory.
///
/// An emulator needs the guest RAM from config.ini (hw.ramSize) plus roughly 1.5 GB for itself
/// (the qemu engine, graphics buffers and its window). Measured: a 2 GB Pixel 7 on Android 16 used 3.4 GB. Windows also needs some headroom:
/// when free RAM runs out, it starts swapping to disk and everything, emulators included, becomes very slow.
/// </summary>
public static class RamCheck
{
    public const int EmulatorOverheadMb = 1536;
    public const int WindowsHeadroomMb = 1024;

    /// <returns>null if there's enough room, otherwise a warning to show before launching.</returns>
    public static string? Evaluate(int deviceRamMb, int availableMb, int runningEmulators)
    {
        var needed = deviceRamMb + EmulatorOverheadMb;
        if (availableMb >= needed + WindowsHeadroomMb) return null;

        var others = runningEmulators switch
        {
            0 => "",
            1 => " (1 emulator is already running)",
            _ => $" ({runningEmulators} emulators are already running)",
        };
        var severity = availableMb < needed
            ? "That's not enough: the emulator may fail to start, or Windows may become very slow."
            : "That's tight: Windows may slow down while the emulator runs.";
        return $"This device uses {Gb(deviceRamMb)} of RAM, plus about {Gb(EmulatorOverheadMb)} for the emulator itself, " +
               $"but only {Gb(availableMb)} is free right now{others}.\n\n{severity}\n\n" +
               "To fix it, close other emulators or programs, or lower this device's RAM in its settings.";
    }

    public static string Gb(int mb) => $"{mb / 1024.0:0.#} GB";
}
