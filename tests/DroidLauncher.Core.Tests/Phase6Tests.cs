using DroidLauncher.Core.Avd;
using DroidLauncher.Core.Emulator;
using DroidLauncher.Core.Media;
using DroidLauncher.Core.Settings;
using Xunit;

namespace DroidLauncher.Core.Tests;

public class WipeArgsTests
{
    [Fact]
    public void Wipe_adds_wipe_data_flag()
    {
        var args = EmulatorService.BuildArgs("Pixel", 5554, BootMode.WipeData);
        Assert.Contains("-wipe-data", args);
        Assert.DoesNotContain("-no-snapshot-load", args);
    }

    [Fact]
    public void Quick_boot_has_no_wipe() =>
        Assert.DoesNotContain("-wipe-data", EmulatorService.BuildArgs("Pixel", 5554, BootMode.Quick));
}

public class CaptureFileTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("dl_cap_").FullName;
    public void Dispose() => Directory.Delete(_dir, true);

    [Fact]
    public void Name_has_device_and_time_and_never_overwrites()
    {
        var when = new DateTime(2026, 12, 8, 15, 30, 12);
        var first = CaptureService.NewFilePath(_dir, "Pixel_7", ".png", when);
        Assert.Equal("Pixel_7_20261208_153012.png", Path.GetFileName(first));
        File.WriteAllText(first, "x");
        Assert.Equal("Pixel_7_20261208_153012_2.png", Path.GetFileName(CaptureService.NewFilePath(_dir, "Pixel_7", ".png", when)));
    }
}

public class AvdManageTests
{
    [Theory]
    [InlineData("My phone")]
    [InlineData("Pixel 7 – test (Android 16)")]
    public void Display_names_allow_spaces_and_unicode(string name) => Assert.Null(AvdManagerService.ValidateDisplayName(name));

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData("a=b")]
    [InlineData("line\nbreak")]
    public void Bad_display_names(string name) => Assert.NotNull(AvdManagerService.ValidateDisplayName(name));

    [Fact]
    public void Too_long_display_name() => Assert.NotNull(AvdManagerService.ValidateDisplayName(new string('x', 61)));

    [Theory]
    [InlineData(@"snapshots\default_boot\ram.bin", true)]
    [InlineData(@"snapshots\mine\snapshot.pb", true)]
    [InlineData(@"tmpAdbCmds\x", true)]
    [InlineData("multiinstance.lock", true)]
    [InlineData("hardware-qemu.ini", true)]
    [InlineData("emu-launch-params.txt", true)]
    [InlineData("config.ini.bak-20261208-000320", true)]
    [InlineData("config.ini", false)]
    [InlineData("userdata-qemu.img", false)]
    [InlineData("userdata-qemu.img.qcow2", false)]
    [InlineData("sdcard.img", false)]
    [InlineData(@"data\misc\x.lock", false)]
    public void What_duplicate_skips(string relativePath, bool skipped) =>
        Assert.Equal(skipped, AvdManagerService.SkipWhenCopying(relativePath));

    [Fact]
    public void Pointer_file_points_to_the_new_folder()
    {
        var text = AvdManagerService.PointerFile(@"C:\Users\me\.android\avd", "Copy_1", "android-36");
        Assert.Contains(@"path=C:\Users\me\.android\avd\Copy_1.avd", text);
        Assert.Contains(@"path.rel=avd\Copy_1.avd", text);
        Assert.Contains("target=android-36", text);
    }
}

public class ThemeSettingsTests
{
    [Theory]
    [InlineData(EmulatorThemeChoice.LeaveAsIs, true, null)]
    [InlineData(EmulatorThemeChoice.Light, false, 0)]
    [InlineData(EmulatorThemeChoice.Dark, true, 1)]
    [InlineData(EmulatorThemeChoice.FollowWindows, true, 0)]
    [InlineData(EmulatorThemeChoice.FollowWindows, false, 1)]
    public void Registry_value_for_choice(EmulatorThemeChoice choice, bool windowsLight, int? expected) =>
        Assert.Equal(expected, EmulatorWindowTheme.ValueFor(choice, windowsLight));

    [Theory]
    [InlineData("Dark", EmulatorThemeChoice.Dark)]
    [InlineData("followwindows", EmulatorThemeChoice.FollowWindows)]
    [InlineData(null, EmulatorThemeChoice.LeaveAsIs)]
    [InlineData("purple", EmulatorThemeChoice.LeaveAsIs)]
    public void Parse_is_forgiving(string? text, EmulatorThemeChoice expected) =>
        Assert.Equal(expected, EmulatorWindowTheme.Parse(text));

    [Theory]
    [InlineData("dark", "Dark")]
    [InlineData("nonsense", "System")]
    [InlineData(null, "System")]
    public void App_theme_is_normalized(string? text, string expected) => Assert.Equal(expected, AppSettings.NormalizeTheme(text));

    [Fact]
    public void New_settings_round_trip_through_json()
    {
        var dir = Directory.CreateTempSubdirectory("dl_set_").FullName;
        try
        {
            var store = new SettingsStore(dir);
            store.Load();
            Assert.Equal("LeaveAsIs", store.Settings.EmulatorTheme); // default: don't touch the emulator's own choice
            store.Settings.Theme = "Dark";
            store.Settings.EmulatorTheme = "FollowWindows";
            store.Settings.CaptureFolder = @"D:\Shots";
            store.Save();

            var again = new SettingsStore(dir);
            again.Load();
            Assert.Equal("Dark", again.Settings.Theme);
            Assert.Equal("FollowWindows", again.Settings.EmulatorTheme);
            Assert.Equal(@"D:\Shots", again.Settings.CaptureFolder);
        }
        finally { Directory.Delete(dir, true); }
    }
}
