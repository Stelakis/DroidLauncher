using DroidLauncher.Core.Emulator;
using DroidLauncher.Core.Errors;

namespace DroidLauncher.Core.Tests;

public class EmulatorPortsTests
{
    [Fact]
    public void Picks_first_port_when_everything_is_free() =>
        Assert.Equal(5554, EmulatorPorts.FindFree(new HashSet<int>(), []));

    [Fact]
    public void Skips_pairs_where_either_port_is_taken()
    {
        // 5554 busy, 5557 (adb port of 5556) busy → 5558
        Assert.Equal(5558, EmulatorPorts.FindFree(new HashSet<int> { 5554, 5557 }, []));
    }

    [Fact]
    public void Skips_ports_reserved_by_emulators_still_starting() =>
        Assert.Equal(5556, EmulatorPorts.FindFree(new HashSet<int>(), [5554]));

    [Fact]
    public void Throws_friendly_error_when_all_ports_are_taken()
    {
        var all = Enumerable.Range(5554, 32).ToHashSet();
        var ex = Assert.Throws<DroidLauncherException>(() => EmulatorPorts.FindFree(all, []));
        Assert.Contains("Close some running emulators", ex.UserMessage);
    }
}

public class EmulatorArgsTests
{
    [Fact]
    public void Quick_boot_uses_saved_state() =>
        Assert.Equal(["-avd", "Pixel_7", "-port", "5556", "-no-metrics"], EmulatorService.BuildArgs("Pixel_7", 5556, BootMode.Quick));

    [Fact]
    public void Cold_boot_skips_snapshot_load() =>
        Assert.Contains("-no-snapshot-load", EmulatorService.BuildArgs("Pixel_7", 5554, BootMode.Cold));
}

public class StuckBootTests
{
    private static readonly string[] SnapshotFailed =
        ["INFO         | Loading snapshot 'default_boot'...", "WARNING      | Error -5 while loading VM state", "WARNING      | Failed to load snapshot 'default_boot'"];

    [Fact]
    public void Broken_quickboot_is_reported_after_90_seconds()
    {
        Assert.Null(EmulatorService.StuckHint(EmulatorState.Starting, TimeSpan.FromSeconds(60), SnapshotFailed));
        Assert.Contains("Cold boot", EmulatorService.StuckHint(EmulatorState.Starting, TimeSpan.FromSeconds(100), SnapshotFailed));
    }

    [Fact]
    public void Normal_first_boot_gets_three_minutes()
    {
        Assert.Null(EmulatorService.StuckHint(EmulatorState.Starting, TimeSpan.FromSeconds(150), []));
        Assert.NotNull(EmulatorService.StuckHint(EmulatorState.Starting, TimeSpan.FromMinutes(4), []));
    }

    [Fact]
    public void Booting_device_is_only_flagged_after_four_minutes()
    {
        Assert.Null(EmulatorService.StuckHint(EmulatorState.Booting, TimeSpan.FromMinutes(3), SnapshotFailed));
        Assert.NotNull(EmulatorService.StuckHint(EmulatorState.Booting, TimeSpan.FromMinutes(5), []));
    }

    [Fact]
    public void Only_a_snapshot_written_during_this_run_counts_as_unfinished()
    {
        var dir = Directory.CreateTempSubdirectory("dl-snap-").FullName;
        try
        {
            var file = Path.Combine(dir, "snapshot.pb");
            File.WriteAllText(file, "x");
            File.SetLastWriteTime(file, DateTime.Now.AddHours(-20)); // yesterday's good save
            var launchedAt = DateTime.Now.AddMinutes(-1);
            Assert.False(EmulatorService.SnapshotWrittenSince(dir, launchedAt));

            File.SetLastWriteTime(file, DateTime.Now); // rewritten by this run
            Assert.True(EmulatorService.SnapshotWrittenSince(dir, launchedAt));
            Assert.False(EmulatorService.SnapshotWrittenSince(Path.Combine(dir, "missing"), launchedAt));
        }
        finally { Directory.Delete(dir, true); }
    }
}

public class EmulatorErrorTranslatorTests
{
    [Theory]
    [InlineData("ERROR   | x86_64 emulation currently requires hardware acceleration!", "hardware acceleration")]
    [InlineData("PANIC: Unknown AVD name [Foo], use -list-avds to see valid list.", "could not find this virtual device")]
    [InlineData("ERROR   | Another emulator instance is running. Please close it or run all emulators with -read-only flag.", "already running")]
    [InlineData("ERROR   | Your device does not have enough disk space to run avd: `Pixel_7`", "disk space")]
    [InlineData("FATAL   | Vulkan: failed to create instance", "graphics")]
    public void Recognises_common_failures(string line, string expected)
    {
        var lines = new[] { "INFO    | Android emulator version 37.3.10", line };
        Assert.Contains(expected, EmulatorErrorTranslator.Translate(lines, 1), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Gpu_words_in_info_lines_are_not_mistaken_for_errors()
    {
        var lines = new[] { "INFO    | Using GPU mode host", "ERROR   | Something nobody expected" };
        var message = EmulatorErrorTranslator.Translate(lines, 3);
        Assert.Contains("Something nobody expected", message);
        Assert.Contains("exit code 3", message);
    }

    [Fact]
    public void Unknown_failure_without_error_lines_points_to_the_log() =>
        Assert.Contains("log panel", EmulatorErrorTranslator.Translate(["INFO    | starting"], null));
}
