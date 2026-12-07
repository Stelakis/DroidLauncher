using DroidLauncher.Core.Adb;
using DroidLauncher.Core.Avd;
using DroidLauncher.Core.Snapshots;
using Xunit;

namespace DroidLauncher.Core.Tests;

public class ConsoleReplyTests
{
    [Fact]
    public void Ok_reply_is_success() =>
        Assert.Null(AdbService.ParseConsoleReply("OK\r\n", 0));

    [Fact]
    public void Ok_after_text_is_success() =>
        Assert.Null(AdbService.ParseConsoleReply("There is no snapshot available.\nOK\n", 0));

    [Fact]
    public void Ko_lines_become_the_error_even_with_exit_code_zero()
    {
        var error = AdbService.ParseConsoleReply(
            "KO: Device 'cache' does not have the requested snapshot 'x'\nKO: Snapshot load failure: snapshot doesn't exist\n", 0);
        Assert.Equal("Device 'cache' does not have the requested snapshot 'x' Snapshot load failure: snapshot doesn't exist", error);
    }

    [Fact]
    public void Ko_text_starting_with_O_is_kept_intact() =>
        Assert.Equal("Out of space", AdbService.ParseConsoleReply("KO: Out of space", 0));

    [Fact]
    public void Adb_failure_is_an_error() =>
        Assert.Equal("error: device 'emulator-5554' not found", AdbService.ParseConsoleReply("error: device 'emulator-5554' not found\n", 1));

    [Fact]
    public void No_answer_is_an_error() =>
        Assert.NotNull(AdbService.ParseConsoleReply("", 0));
}

public class SnapshotListTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "dl_snap_" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_dir)) Directory.Delete(_dir, true);
    }

    private void Make(string name, DateTime saved, bool screenshot = false, int ramBytes = 100)
    {
        var d = Path.Combine(_dir, "snapshots", name);
        Directory.CreateDirectory(d);
        var pb = Path.Combine(d, "snapshot.pb");
        File.WriteAllBytes(pb, new byte[10]);
        File.WriteAllBytes(Path.Combine(d, "ram.bin"), new byte[ramBytes]);
        if (screenshot) File.WriteAllBytes(Path.Combine(d, "screenshot.png"), [1]);
        File.SetLastWriteTime(pb, saved);
    }

    private AvdInfo Avd => new("DL_Test", _dir, null, null, "pixel_7");

    [Fact]
    public void Missing_folder_gives_empty_list() => Assert.Empty(SnapshotService.List(Avd));

    [Fact]
    public void Own_snapshots_newest_first_quick_boot_last_and_incomplete_folders_ignored()
    {
        Make("default_boot", new DateTime(2026, 12, 8, 12, 0, 0));
        Make("old", new DateTime(2026, 1, 1));
        Make("new", new DateTime(2026, 6, 1), screenshot: true);
        Directory.CreateDirectory(Path.Combine(_dir, "snapshots", "half_written")); // no snapshot.pb
        var stub = Path.Combine(_dir, "snapshots", "failed_load"); // what a failed "load NAME" leaves behind
        Directory.CreateDirectory(stub);
        File.WriteAllBytes(Path.Combine(stub, "snapshot.pb"), new byte[12]);

        var list = SnapshotService.List(Avd);

        Assert.Equal(["new", "old", "default_boot"], list.Select(s => s.Name));
        Assert.True(list[2].IsQuickBoot);
        Assert.Equal(0, list[2].SizeBytes);
        Assert.Equal(111, list[0].SizeBytes); // pb + ram + screenshot
        Assert.NotNull(list[0].ScreenshotPath);
        Assert.Null(list[1].ScreenshotPath);
    }
}

public class SnapshotNameTests
{
    private static readonly SnapshotInfo[] Existing = [new("before_login", "x", DateTime.Now, 1, null)];

    [Theory]
    [InlineData("clean_install")]
    [InlineData("v1.2-test")]
    public void Good_names_pass(string name) => Assert.Null(SnapshotService.ValidateName(name, Existing));

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("has space")]
    [InlineData("../escape")]
    [InlineData("default_boot")]
    [InlineData("BEFORE_LOGIN")]
    public void Bad_names_are_refused(string name) => Assert.NotNull(SnapshotService.ValidateName(name, Existing));

    [Fact]
    public void Too_long_is_refused() => Assert.NotNull(SnapshotService.ValidateName(new string('a', 65), Existing));

    [Fact]
    public void Suggested_name_is_valid() => Assert.Null(SnapshotService.ValidateName(SnapshotService.SuggestName(), Existing));
}

public class SnapshotErrorTests
{
    [Fact]
    public void Missing_snapshot_on_load()
    {
        var ex = SnapshotService.Friendly("load", "x", "Device 'cache' does not have the requested snapshot 'x'");
        Assert.Contains("doesn't exist", ex.UserMessage);
        Assert.Contains("The emulator said:", ex.UserMessage);
    }

    [Fact]
    public void Other_load_failure_explains_compatibility() =>
        Assert.Contains("same device settings", SnapshotService.Friendly("load", "x", "snapshot load failure").UserMessage);

    [Fact]
    public void Save_out_of_space() =>
        Assert.Contains("disk space", SnapshotService.Friendly("save", "x", "Not enough space").UserMessage);
}
