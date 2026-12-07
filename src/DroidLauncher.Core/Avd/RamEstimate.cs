using DroidLauncher.Core.Images;

namespace DroidLauncher.Core.Avd;

/// <summary>How much RAM a device will really get, and where that number comes from.</summary>
/// <param name="ConfiguredMb">hw.ramSize in the device's config.ini (what the settings say).</param>
/// <param name="EffectiveMb">What the emulator will actually give the guest (≥ configured).</param>
/// <param name="Source">Why EffectiveMb is higher than ConfiguredMb, or null when they're equal.</param>
public sealed record RamEstimate(int ConfiguredMb, int EffectiveMb, string? Source)
{
    public bool IsRaised => EffectiveMb > ConfiguredMb;

    /// <summary>
    /// The emulator raises hw.ramSize to a minimum it decides itself per system image
    /// (it logs "Increasing RAM size to 4096MB"); no file in the system image states that minimum.
    /// But at every launch the emulator writes the values it really uses to NAME.avd\hardware-qemu.ini.
    /// Measured on this PC: Android 16 Default, configured 2048 → 2560; Android 17 Google Play, 2048 → 4096.
    ///
    /// So we use, in this order of evidence:
    ///   1. this device's own hardware-qemu.ini from its last launch
    ///   2. for a device never launched: what other devices with the same system image actually got
    /// and never less than config.ini. (If you lowered the setting since the last launch, this can overestimate
    /// a little until the next launch, which is the safe side for a memory warning.)
    /// </summary>
    public static RamEstimate For(AvdInfo avd, IEnumerable<AvdInfo> allAvds)
    {
        var configured = AvdSettings.ReadFrom(AvdConfigFile.Load(avd.ConfigPath)).RamMb;

        var lastRun = EffectiveRamOfLastLaunch(avd.Directory);
        if (lastRun > configured)
            return new(configured, lastRun.Value, "measured at this device's last launch");

        if (lastRun is null && avd.Image is not null)
        {
            var seen = allAvds
                .Where(o => o.Name != avd.Name && o.Image?.PackageId == avd.Image.PackageId)
                .Select(o => EffectiveRamOfLastLaunch(o.Directory) ?? 0)
                .DefaultIfEmpty(0)
                .Max();
            if (seen > configured)
                return new(configured, seen, $"what the emulator gave other {avd.Image.VariantName} {avd.Image.Api.FriendlyName} devices");
        }
        return new(configured, configured, null);
    }

    /// <summary>hw.ramSize from hardware-qemu.ini, or null if the device was never launched.</summary>
    internal static int? EffectiveRamOfLastLaunch(string avdDirectory)
    {
        var props = SystemImageService.ReadProperties(Path.Combine(avdDirectory, "hardware-qemu.ini"));
        return AvdSettings.ParseSizeMb(props.GetValueOrDefault("hw.ramSize"));
    }
}
