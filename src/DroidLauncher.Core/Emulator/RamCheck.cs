namespace DroidLauncher.Core.Emulator;

/// <summary>
/// Decides whether starting one more emulator is likely to overload the PC's memory.
///
/// An emulator needs the guest RAM (see <see cref="Avd.RamEstimate"/>: often more than config.ini says) plus roughly
/// 1 GB for itself (the qemu engine, graphics buffers and its window).
/// Measured: a Pixel 7 on Android 16 that really got 2560 MB used 3.4 GB in total. Windows also needs some headroom:
/// when free RAM runs out, it starts swapping to disk and everything, emulators included, becomes very slow.
/// </summary>
public static class RamCheck
{
    public const int EmulatorOverheadMb = 1024;
    public const int WindowsHeadroomMb = 1024;

    /// <returns>null if there's enough room, otherwise a warning to show before launching.</returns>
    public static string? Evaluate(Avd.RamEstimate ram, int availableMb, int runningEmulators)
    {
        var w = Evaluate(ram.EffectiveMb, availableMb, runningEmulators, settingsCanLower: !ram.IsRaised);
        if (w is null || !ram.IsRaised) return w;
        return $"Note: its settings say {Gb(ram.ConfiguredMb)}, but the emulator raises that to {Gb(ram.EffectiveMb)} for this " +
               $"system image ({ram.Source}).\n\n{w}";
    }

    /// <param name="settingsCanLower">false when the emulator already raised the RAM to its minimum:
    /// then lowering the setting doesn't help, so we don't suggest it.</param>
    public static string? Evaluate(int deviceRamMb, int availableMb, int runningEmulators, bool settingsCanLower = true)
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
               (settingsCanLower
                   ? "To fix it, close other emulators or programs, or lower this device's RAM in its settings."
                   : "To fix it, close other emulators or programs. Lowering this device's RAM setting won't help, because the emulator doesn't go below this minimum.");
    }

    public static string Gb(int mb) => $"{mb / 1024.0:0.#} GB";
}
