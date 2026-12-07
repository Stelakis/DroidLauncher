using System.Globalization;
using System.Text.RegularExpressions;

namespace DroidLauncher.Core.Avd;

public enum GpuMode { Auto, Host, SwiftShaderIndirect }

/// <summary>
/// The per-device settings you can edit, as typed values (MB, GB, enums) instead of raw strings.
/// <see cref="ReadFrom"/>/<see cref="WriteTo"/> translate to and from the config.ini keys:
///
///   hw.ramSize               RAM in MB                         e.g. 2048 (older files: "2048M", "2G")
///   vm.heapSize              Java heap per app                 e.g. 256M
///   disk.dataPartition.size  internal storage                  e.g. 6G   (or a byte count)
///   sdcard.size              SD card                           e.g. 512M (0 / missing = no SD card)
///   hw.lcd.width/height      screen resolution in pixels
///   hw.lcd.density           DPI                               e.g. 420
///   hw.cpu.ncore             virtual CPU cores
///   hw.gpu.mode              auto | host | swiftshader_indirect
///   hw.initialOrientation    portrait | landscape
///   skin.name / skin.path    device frame or "WIDTHxHEIGHT"
///   hw.keyboard              yes = your PC keyboard types into Android. avdmanager copies "no" from phone
///                            profiles (a Pixel has no physical keyboard), which makes the emulator ignore
///                            key presses; Android Studio overrides it to "yes", and so do we.
/// </summary>
public sealed partial record AvdSettings
{
    public int RamMb { get; init; } = 2048;
    public int VmHeapMb { get; init; } = 256;
    public int InternalStorageMb { get; init; } = 6144;
    public int SdCardMb { get; init; }
    public int ScreenWidth { get; init; } = 1080;
    public int ScreenHeight { get; init; } = 2400;
    public int Density { get; init; } = 420;
    public int CpuCores { get; init; } = 4;
    public GpuMode Gpu { get; init; } = GpuMode.Auto;
    public bool Landscape { get; init; }
    /// <summary>Folder name of a skin (device frame) in &lt;sdk&gt;\skins, or null for "no frame".</summary>
    public string? Skin { get; init; }
    public bool HardwareKeyboard { get; init; } = true;

    public static AvdSettings ReadFrom(AvdConfigFile c)
    {
        var d = new AvdSettings();
        int Mb(string key, int fallback) => ParseSizeMb(c.Get(key)) ?? fallback;
        int Int(string key, int fallback) => int.TryParse(c.Get(key), NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v : fallback;

        var skinName = c.Get("skin.name");
        return d with
        {
            RamMb = Mb("hw.ramSize", d.RamMb),
            VmHeapMb = Mb("vm.heapSize", d.VmHeapMb),
            InternalStorageMb = Mb("disk.dataPartition.size", d.InternalStorageMb),
            SdCardMb = Mb("sdcard.size", 0),
            ScreenWidth = Int("hw.lcd.width", d.ScreenWidth),
            ScreenHeight = Int("hw.lcd.height", d.ScreenHeight),
            Density = Int("hw.lcd.density", d.Density),
            CpuCores = Int("hw.cpu.ncore", d.CpuCores),
            Gpu = c.Get("hw.gpu.mode") switch
            {
                "host" => GpuMode.Host,
                "swiftshader_indirect" or "swiftshader" or "guest" => GpuMode.SwiftShaderIndirect,
                _ => GpuMode.Auto,
            },
            Landscape = string.Equals(c.Get("hw.initialOrientation"), "landscape", StringComparison.OrdinalIgnoreCase),
            HardwareKeyboard = string.Equals(c.Get("hw.keyboard"), "yes", StringComparison.OrdinalIgnoreCase),
            Skin = skinName is null || ResolutionSkin().IsMatch(skinName) || c.Get("skin.path") is null or "_no_skin" ? null : skinName,
        };
    }

    /// <param name="sdkRoot">Needed to point skin.path at &lt;sdk&gt;\skins\NAME.</param>
    public void WriteTo(AvdConfigFile c, string? sdkRoot)
    {
        c.Set("hw.ramSize", RamMb.ToString(CultureInfo.InvariantCulture));
        c.Set("vm.heapSize", $"{VmHeapMb}M");
        c.Set("disk.dataPartition.size", $"{InternalStorageMb}M");
        if (SdCardMb > 0)
        {
            c.Set("sdcard.size", $"{SdCardMb}M");
            c.Set("hw.sdCard", "yes");
        }
        else
        {
            c.Remove("sdcard.size");
            c.Set("hw.sdCard", "no");
        }
        c.Set("hw.lcd.width", ScreenWidth.ToString(CultureInfo.InvariantCulture));
        c.Set("hw.lcd.height", ScreenHeight.ToString(CultureInfo.InvariantCulture));
        c.Set("hw.lcd.density", Density.ToString(CultureInfo.InvariantCulture));
        c.Set("hw.cpu.ncore", CpuCores.ToString(CultureInfo.InvariantCulture));
        c.Set("hw.gpu.enabled", "yes");
        c.Set("hw.gpu.mode", Gpu switch { GpuMode.Host => "host", GpuMode.SwiftShaderIndirect => "swiftshader_indirect", _ => "auto" });
        c.Set("hw.initialOrientation", Landscape ? "landscape" : "portrait");
        c.Set("hw.keyboard", HardwareKeyboard ? "yes" : "no");

        if (Skin is not null && sdkRoot is not null)
        {
            c.Set("skin.name", Skin);
            c.Set("skin.path", Path.Combine(sdkRoot, "skins", Skin));
            c.Set("showDeviceFrame", "yes");
            c.Set("skin.dynamic", "yes");
        }
        else
        {
            // No frame: the emulator window simply shows the screen at the configured resolution.
            c.Set("skin.name", $"{ScreenWidth}x{ScreenHeight}");
            c.Set("skin.path", "_no_skin");
            c.Set("showDeviceFrame", "no");
            c.Set("skin.dynamic", "yes");
        }
    }

    /// <summary>Checks values against this PC's limits. Returns problems in plain words (empty = OK).</summary>
    public IReadOnlyList<string> Validate(int totalRamMb, int logicalCores)
    {
        var p = new List<string>();
        if (RamMb < 1024) p.Add("RAM must be at least 1024 MB for modern Android versions.");
        if (RamMb > totalRamMb - 2048) p.Add($"RAM is too high: this PC has {totalRamMb} MB, and Windows needs some for itself. Use at most {Math.Max(1024, totalRamMb - 2048)} MB.");
        if (VmHeapMb is < 64 or > 1024) p.Add("VM heap must be between 64 and 1024 MB.");
        if (InternalStorageMb < 2048) p.Add("Internal storage must be at least 2 GB.");
        if (SdCardMb is > 0 and < 32) p.Add("An SD card must be at least 32 MB (or 0 for none).");
        if (ScreenWidth is < 240 or > 4096 || ScreenHeight is < 240 or > 4096) p.Add("Resolution must be between 240 and 4096 pixels per side.");
        if (Density is < 100 or > 800) p.Add("Density must be between 100 and 800 dpi.");
        if (CpuCores < 1 || CpuCores > logicalCores) p.Add($"CPU cores must be between 1 and {logicalCores} (this PC's logical cores).");
        return p;
    }

    /// <summary>"2048" → 2048, "2048M" → 2048, "2G" → 2048, "6442450944" (bytes) → 6144, "512MB" → 512.</summary>
    public static int? ParseSizeMb(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var m = SizePattern().Match(value.Trim());
        if (!m.Success || !double.TryParse(m.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var n)) return null;
        return m.Groups[2].Value.ToUpperInvariant() switch
        {
            "K" or "KB" => (int)(n / 1024),
            "M" or "MB" => (int)n,
            "G" or "GB" => (int)(n * 1024),
            "T" or "TB" => (int)(n * 1024 * 1024),
            // A bare number: big values are bytes (disk sizes), small ones are MB (hw.ramSize).
            _ => n > 1024 * 1024 ? (int)(n / 1024 / 1024) : (int)n,
        };
    }

    [GeneratedRegex(@"^(\d+(?:\.\d+)?)\s*([KMGT]B?)?$", RegexOptions.IgnoreCase)]
    private static partial Regex SizePattern();

    [GeneratedRegex(@"^\d+x\d+$")]
    private static partial Regex ResolutionSkin();
}
