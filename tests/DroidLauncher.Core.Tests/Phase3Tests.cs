using DroidLauncher.Core.Adb;
using DroidLauncher.Core.Avd;
using DroidLauncher.Core.Emulator;
using DroidLauncher.Core.Images;

namespace DroidLauncher.Core.Tests;

public sealed class RamEstimateTests : IDisposable
{
    private readonly string _home = Directory.CreateTempSubdirectory("dl-ram-").FullName;
    public void Dispose() => Directory.Delete(_home, true);

    private static readonly SystemImage Play37 = new("android-37.0", "google_apis_playstore", "x86_64", "1", "");
    private static readonly SystemImage Default36 = new("android-36", "default", "x86_64", "1", "");

    private AvdInfo MakeAvd(string name, SystemImage image, int configuredMb, int? launchedWithMb)
    {
        var dir = Directory.CreateDirectory(Path.Combine(_home, name + ".avd")).FullName;
        File.WriteAllText(Path.Combine(dir, "config.ini"), $"hw.ramSize={configuredMb}\n");
        if (launchedWithMb is int mb) // the emulator writes "key = value" with spaces
            File.WriteAllText(Path.Combine(dir, "hardware-qemu.ini"), $"hw.cpu.ncore = 4\nhw.ramSize = {mb}\nvm.heapSize = 576\n");
        return new AvdInfo(name, dir, null, image, "pixel_7");
    }

    [Fact]
    public void Uses_what_the_emulator_gave_at_the_last_launch()
    {
        var avd = MakeAvd("Play", Play37, 2048, 4096);
        var r = RamEstimate.For(avd, [avd]);
        Assert.Equal(4096, r.EffectiveMb);
        Assert.Equal(2048, r.ConfiguredMb);
        Assert.Contains("last launch", r.Source);
    }

    [Fact]
    public void Never_launched_device_learns_from_devices_with_the_same_image()
    {
        var old = MakeAvd("Old", Play37, 2048, 4096);
        var other = MakeAvd("OtherImage", Default36, 2048, 2560);
        var fresh = MakeAvd("Fresh", Play37, 2048, null);
        Assert.Equal(4096, RamEstimate.For(fresh, [old, other, fresh]).EffectiveMb);
    }

    [Fact]
    public void A_higher_setting_wins_and_unknown_images_use_the_setting()
    {
        var big = MakeAvd("Big", Default36, 6144, 2560); // settings raised since the last launch
        Assert.Equal(6144, RamEstimate.For(big, [big]).EffectiveMb);
        Assert.False(RamEstimate.For(big, [big]).IsRaised);

        var lonely = MakeAvd("Lonely", Play37, 2048, null);
        Assert.Equal(2048, RamEstimate.For(lonely, [lonely]).EffectiveMb);
    }
}

public class AdbParserTests
{
    [Fact]
    public void Parses_adb_devices()
    {
        const string output = "* daemon not running; starting now at tcp:5037\r\n* daemon started successfully\r\n" +
                              "List of devices attached\r\nemulator-5554\tdevice\r\nemulator-5556\toffline\r\nR58M123ABC\tunauthorized\r\n\r\n";
        var devices = AdbService.ParseDevices(output);
        Assert.Equal(3, devices.Count);
        Assert.Equal(("emulator-5554", "device"), devices[0]);
        Assert.Equal(("emulator-5556", "offline"), devices[1]);
    }

    [Fact]
    public void Parses_no_devices() =>
        Assert.Empty(AdbService.ParseDevices("List of devices attached\r\n\r\n"));

    [Theory]
    [InlineData("Pixel_7_API_36\r\nOK\r\n", "Pixel_7_API_36")]
    [InlineData("\r\nTablet.1\nOK", "Tablet.1")]
    [InlineData("OK\r\n", null)]
    [InlineData("KO: unknown command\r\n", null)]
    public void Parses_emu_avd_name(string output, string? expected) =>
        Assert.Equal(expected, AdbService.ParseEmuAvdName(output));
}

public class RamCheckTests
{
    [Fact]
    public void Plenty_of_ram_gives_no_warning() =>
        Assert.Null(RamCheck.Evaluate(deviceRamMb: 2048, availableMb: 8000, runningEmulators: 0));

    [Fact]
    public void Tight_ram_warns_but_says_tight()
    {
        // needs 2048 + 1024 = 3072; 3500 free is enough, but leaves Windows < 1 GB headroom
        var w = RamCheck.Evaluate(2048, 3500, 1);
        Assert.NotNull(w);
        Assert.Contains("tight", w);
        Assert.Contains("1 emulator is already running", w);
    }

    [Fact]
    public void Too_little_ram_says_not_enough()
    {
        var w = RamCheck.Evaluate(4096, 3000, 2);
        Assert.NotNull(w);
        Assert.Contains("not enough", w);
        Assert.Contains("2 emulators are already running", w);
    }

    [Fact]
    public void Warning_explains_when_the_emulator_raises_ram()
    {
        // The Android 17 Play case: settings 2 GB, emulator uses 4 GB. 5 GB free is fine for 2 GB but tight for 4 GB.
        Assert.Null(RamCheck.Evaluate(2048, 5000, 0));
        var w = RamCheck.Evaluate(new RamEstimate(2048, 4096, "measured at this device's last launch"), 5000, 0);
        Assert.NotNull(w);
        Assert.Contains("settings say 2 GB", w);
        Assert.Contains("raises that to 4 GB", w);
        Assert.DoesNotContain("lower this device's RAM in its settings", w); // can't go below the image's minimum
        Assert.Contains("close other emulators or programs", w);
    }

    [Theory]
    [InlineData(2048, "2 GB")]
    [InlineData(1536, "1.5 GB")]
    [InlineData(16301, "15.9 GB")]
    public void Formats_gigabytes(int mb, string expected) =>
        Assert.Equal(expected, RamCheck.Gb(mb).Replace(',', '.'));
}
