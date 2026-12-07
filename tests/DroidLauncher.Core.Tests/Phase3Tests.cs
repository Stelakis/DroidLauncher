using DroidLauncher.Core.Adb;
using DroidLauncher.Core.Emulator;

namespace DroidLauncher.Core.Tests;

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
        // needs 2048 + 1536 = 3584; 4200 free is enough, but leaves Windows < 1 GB headroom
        var w = RamCheck.Evaluate(2048, 4200, 1);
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

    [Theory]
    [InlineData(2048, "2 GB")]
    [InlineData(1536, "1.5 GB")]
    [InlineData(16301, "15.9 GB")]
    public void Formats_gigabytes(int mb, string expected) =>
        Assert.Equal(expected, RamCheck.Gb(mb).Replace(',', '.'));
}
