using DroidLauncher.Core.Avd;
using DroidLauncher.Core.Images;

namespace DroidLauncher.Core.Tests;

public class SdkListParserTests
{
    private static string Fixture(string name) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", name));

    [Fact]
    public void Parses_real_android_cli_listing()
    {
        var listing = SdkListParser.Parse(Fixture("android-sdk-list-all.txt"));

        Assert.Equal(3, listing.Installed.Count);
        var tools = listing.Installed.Single(r => r.Path == "cmdline-tools;latest");
        Assert.Equal("unknown", tools.Version);
        Assert.Equal("24.0.0", tools.UpdateVersion);
        Assert.Equal("Android SDK Command-line Tools (latest)", tools.Description);

        var images = SdkListParser.X86_64Images(listing.Available).ToList();
        Assert.Equal(131, images.Count);
        Assert.Contains(images, i => i.PackageId == "system-images;android-36;google_apis_playstore;x86_64" && i.HasPlayStore);
        Assert.All(images, i => Assert.Equal("x86_64", i.Abi));
    }

    [Fact]
    public void Mainstream_filter_keeps_only_stable_core_variants()
    {
        var images = SdkListParser.X86_64Images(SdkListParser.Parse(Fixture("android-sdk-list-all.txt")).Available).ToList();
        var main = images.Where(i => i.IsMainstream).ToList();

        Assert.NotEmpty(main);
        Assert.All(main, i => Assert.Contains(i.Tag, new[] { "default", "google_apis", "google_apis_playstore" }));
        Assert.DoesNotContain(main, i => i.Platform.Contains("beta") || i.Platform.Contains("canary", StringComparison.OrdinalIgnoreCase) || i.Platform.Contains("-ext"));
        Assert.Contains(main, i => i.Platform == "android-34" && i.Variant == ImageVariant.GooglePlay);
    }

    [Fact]
    public void Parses_classic_sdkmanager_table()
    {
        const string text = """
            Installed packages:
              Path                 | Version | Description              | Location
              -------              | ------- | -------                  | -------
              platform-tools       | 35.0.2  | Android SDK Platform-Tools | platform-tools
            Available Packages:
              Path                                         | Version | Description
              -------                                      | ------- | -------
              system-images;android-34;google_apis;x86_64  | 14      | Google APIs Intel x86_64 Atom System Image
            """;
        var l = SdkListParser.Parse(text);
        Assert.Single(l.Installed);
        var img = Assert.Single(SdkListParser.X86_64Images(l.Available));
        Assert.Equal(ImageVariant.GoogleApis, img.Variant);
        Assert.True(img.SupportsAdbRoot);
        Assert.False(img.HasPlayStore);
    }
}

public class ApiLevelTests
{
    [Theory]
    [InlineData("android-34", "Android 14 (API 34)")]
    [InlineData("android-36.1", "Android 16 (API 36.1)")]
    [InlineData("android-34-ext8", "Android 14 (API 34), extension 8")]
    [InlineData("android-37.2-beta1", "Android 17 (API 37.2) – beta1")]
    [InlineData("android-CANARY", "Preview: CANARY")]
    public void Friendly_names(string platform, string expected) => Assert.Equal(expected, ApiLevel.Parse(platform).FriendlyName);

    [Fact]
    public void Sorts_by_api_then_minor()
    {
        var sorted = new[] { "android-36.1", "android-34", "android-36", "android-CANARY" }
            .Select(ApiLevel.Parse).Order().Select(a => a.Raw).ToArray();
        Assert.Equal(["android-34", "android-36", "android-36.1", "android-CANARY"], sorted);
    }

    [Fact]
    public void Play_images_are_not_rootable()
    {
        var play = new SystemImage("android-36", "google_apis_playstore", "x86_64", "7", "");
        Assert.True(play.HasPlayStore);
        Assert.False(play.SupportsAdbRoot);
        Assert.True(new SystemImage("android-36", "default", "x86_64", "2", "").SupportsAdbRoot);
    }
}

public class DeviceListParserTests
{
    [Fact]
    public void Parses_real_avdmanager_output()
    {
        var devices = DeviceListParser.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "avdmanager-list-device.txt")));

        Assert.Equal(98, devices.Count);
        var p7 = devices.Single(d => d.Id == "pixel_7");
        Assert.Equal("Pixel 7", p7.Name);
        Assert.Equal("Google", p7.Oem);
        Assert.Null(p7.Tag);
        Assert.Equal("Phone", p7.Category);
        Assert.Equal("Tablet", devices.Single(d => d.Id == "pixel_tablet").Category);
        Assert.Equal("TV", devices.Single(d => d.Id == "tv_1080p").Category);
        Assert.Equal("Nexus 5", devices.Single(d => d.Id == "Nexus 5").Name);
        Assert.Contains(devices, d => d.Id == "13.5in Freeform"); // last entry, no trailing separator
    }
}

public sealed class AvdConfigFileTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("dl-avd").FullName;

    private const string Original = """
        # written by avdmanager
        AvdId=Pixel_7
        hw.ramSize=2G
        hw.lcd.width=1080
        hw.lcd.height=2400
        hw.lcd.density=420
        someUnknownKey=keep me
        image.sysdir.1=system-images\android-36\google_apis\x86_64\
        """;

    [Fact]
    public void Edits_preserve_unknown_keys_comments_and_order()
    {
        var path = Path.Combine(_dir, "config.ini");
        File.WriteAllText(path, Original);

        var c = AvdConfigFile.Load(path);
        c.Set("hw.ramSize", "4096");
        c.Set("hw.cpu.ncore", "4");
        var backup = c.Save();

        var lines = File.ReadAllLines(path);
        Assert.Equal("# written by avdmanager", lines[0]);
        Assert.Equal("hw.ramSize=4096", lines[2]);           // changed in place
        Assert.Contains("someUnknownKey=keep me", lines);    // untouched
        Assert.Equal("hw.cpu.ncore=4", lines[^1]);           // new key appended
        Assert.NotNull(backup);
        Assert.Equal(Original.Replace("\r", ""), File.ReadAllText(backup).Replace("\r", "")); // backup = old content
    }

    [Fact]
    public void Keeps_only_the_newest_backups()
    {
        var path = Path.Combine(_dir, "config.ini");
        File.WriteAllText(path, Original);
        for (int i = 0; i < 15; i++)
            File.WriteAllText($"{path}.bak-20260101-0000{i:00}", "old");

        AvdConfigFile.Load(path).Save();
        Assert.Equal(AvdConfigFile.BackupsToKeep, Directory.GetFiles(_dir, "config.ini.bak-*").Length);
    }

    [Fact]
    public void Settings_round_trip()
    {
        var c = AvdConfigFile.FromText(Path.Combine(_dir, "config.ini"), Original);
        var s = AvdSettings.ReadFrom(c);
        Assert.Equal(2048, s.RamMb); // "2G"

        var changed = s with { RamMb = 3072, CpuCores = 6, Gpu = GpuMode.SwiftShaderIndirect, Landscape = true, SdCardMb = 512 };
        changed.WriteTo(c, "E:\\Android\\Sdk");
        Assert.Equal("swiftshader_indirect", c.Get("hw.gpu.mode"));
        Assert.Equal("landscape", c.Get("hw.initialOrientation"));
        Assert.Equal("1080x2400", c.Get("skin.name"));
        Assert.Equal(changed, AvdSettings.ReadFrom(c));
    }

    [Fact]
    public void Hardware_keyboard_is_on_for_new_devices_and_round_trips()
    {
        Assert.True(new AvdSettings().HardwareKeyboard);

        var c = AvdConfigFile.FromText(Path.Combine(_dir, "config.ini"), "hw.keyboard=no\nhw.ramSize=2048\n");
        Assert.False(AvdSettings.ReadFrom(c).HardwareKeyboard); // what avdmanager writes for a Pixel profile

        (AvdSettings.ReadFrom(c) with { HardwareKeyboard = true }).WriteTo(c, null);
        Assert.Equal("yes", c.Get("hw.keyboard"));
        Assert.True(AvdSettings.ReadFrom(c).HardwareKeyboard);
    }

    [Theory]
    [InlineData("2048", 2048)]
    [InlineData("2048M", 2048)]
    [InlineData("2G", 2048)]
    [InlineData("6442450944", 6144)]
    [InlineData("512MB", 512)]
    public void Parses_sizes(string text, int mb) => Assert.Equal(mb, AvdSettings.ParseSizeMb(text));

    [Fact]
    public void Validation_uses_pc_limits()
    {
        var s = new AvdSettings { RamMb = 15000, CpuCores = 32 };
        var problems = s.Validate(totalRamMb: 16384, logicalCores: 16);
        Assert.Contains(problems, p => p.Contains("RAM is too high"));
        Assert.Contains(problems, p => p.Contains("CPU cores"));
        Assert.Empty(new AvdSettings().Validate(16384, 16));
    }

    [Fact]
    public void Reads_image_from_config()
    {
        var img = AvdRepository.ImageFromConfig(new Dictionary<string, string> { ["image.sysdir.1"] = "system-images\\android-36\\google_apis\\x86_64\\" });
        Assert.Equal("system-images;android-36;google_apis;x86_64", img!.PackageId);
    }

    [Theory]
    [InlineData("E:\\Android\\Sdk\\emulator\\qemu\\windows-x86_64\\qemu-system-x86_64.exe -avd Pixel_7_API_36 -port 5554", "Pixel_7_API_36")]
    [InlineData("emulator.exe @Test1 -no-snapshot-load", "Test1")]
    [InlineData("emulator.exe -list-avds", null)]
    public void Extracts_avd_name_from_command_line(string cmd, string? expected) =>
        Assert.Equal(expected, AvdRepository.ExtractAvdName(cmd));

    public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }
}
