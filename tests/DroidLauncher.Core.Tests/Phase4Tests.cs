using System.IO.Compression;
using DroidLauncher.Core.Apps;
using DroidLauncher.Core.Errors;

namespace DroidLauncher.Core.Tests;

public sealed class InstallPlannerTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("dl-install-").FullName;
    public void Dispose() => Directory.Delete(_dir, true);

    [Theory]
    [InlineData(new[] { "app.apk" }, ApkGrouping.Separate)]
    [InlineData(new[] { "base.apk", "split_config.x86_64.apk", "split_config.xxhdpi.apk" }, ApkGrouping.SplitSet)]
    [InlineData(new[] { "com.foo.apk", "config.arm64_v8a.apk", "config.en.apk" }, ApkGrouping.SplitSet)]
    [InlineData(new[] { "base-master.apk", "base-x86_64.apk" }, ApkGrouping.SplitSet)]
    [InlineData(new[] { "whatsapp.apk", "telegram.apk" }, ApkGrouping.Ambiguous)]
    public void Classifies_dropped_apks(string[] names, ApkGrouping expected) =>
        Assert.Equal(expected, InstallPlanner.Classify(names.Select(n => Path.Combine(_dir, n)).ToList()));

    [Fact]
    public void Separate_apks_become_one_job_each_and_a_split_set_one_job()
    {
        var apks = new[] { "a.apk", "b.apk" }.Select(n => Path.Combine(_dir, n)).ToList();
        Assert.Equal(2, InstallPlanner.PlanApks(apks, asSplitSet: false).Count);
        var split = Assert.Single(InstallPlanner.PlanApks(apks, asSplitSet: true));
        Assert.True(split.IsSplit);
    }

    [Fact]
    public void Keeps_only_the_best_cpu_split_for_the_device()
    {
        var apks = new[] { "base.apk", "split_config.arm64_v8a.apk", "split_config.x86_64.apk", "split_config.xxhdpi.apk", "split_config.en.apk" };
        // x86_64 emulator with ARM translation: its own type comes first
        var chosen = InstallPlanner.SelectSplitsForDevice(apks, ["x86_64", "x86", "arm64-v8a", "armeabi-v7a"]);
        Assert.Equal(["base.apk", "split_config.x86_64.apk", "split_config.xxhdpi.apk", "split_config.en.apk"], chosen);
    }

    [Fact]
    public void Uses_arm_split_through_translation_when_no_x86_split_exists()
    {
        var apks = new[] { "base.apk", "split_config.arm64_v8a.apk", "split_config.armeabi_v7a.apk" };
        var chosen = InstallPlanner.SelectSplitsForDevice(apks, ["x86_64", "x86", "arm64-v8a", "armeabi-v7a"]);
        Assert.Equal(["base.apk", "split_config.arm64_v8a.apk"], chosen);
    }

    [Fact]
    public void Keeps_everything_when_no_cpu_split_matches() =>
        Assert.Equal(3, InstallPlanner.SelectSplitsForDevice(["base.apk", "config.arm64_v8a.apk", "config.armeabi_v7a.apk"], ["x86_64"]).Count);

    [Fact]
    public void Reads_xapk_with_manifest_splits_and_obb()
    {
        var xapk = MakeZip("game.xapk", new()
        {
            ["manifest.json"] = """
                {"xapk_version":2,"package_name":"com.example.game","name":"Example Game",
                 "split_apks":[{"file":"com.example.game.apk","id":"base"},{"file":"config.x86_64.apk","id":"config.x86_64"}],
                 "expansions":[{"file":"Android/obb/com.example.game/main.7.com.example.game.obb","install_location":"EXTERNAL_STORAGE",
                                "install_path":"Android/obb/com.example.game/main.7.com.example.game.obb"}]}
                """,
            ["com.example.game.apk"] = "apk",
            ["config.x86_64.apk"] = "apk",
            ["Android/obb/com.example.game/main.7.com.example.game.obb"] = "obb",
            ["icon.png"] = "png",
        });

        var job = InstallPlanner.PlanXapk(xapk, Path.Combine(_dir, "out"));
        Assert.Equal("Example Game", job.Title);
        Assert.Equal("com.example.game", job.PackageName);
        Assert.Equal(2, job.Apks.Count);
        var obb = Assert.Single(job.Obbs);
        Assert.Equal("/sdcard/Android/obb/com.example.game/main.7.com.example.game.obb", obb.RemotePath);
        Assert.True(File.Exists(obb.LocalPath));
    }

    [Fact]
    public void Reads_old_style_xapk_without_manifest()
    {
        var xapk = MakeZip("old.xapk", new()
        {
            ["com.old.app.apk"] = "apk",
            ["Android/obb/com.old.app/main.1.com.old.app.obb"] = "obb",
        });
        var job = InstallPlanner.PlanXapk(xapk, Path.Combine(_dir, "out"));
        Assert.Single(job.Apks);
        Assert.Equal("/sdcard/Android/obb/com.old.app/main.1.com.old.app.obb", Assert.Single(job.Obbs).RemotePath);
    }

    [Fact]
    public void Zip_slip_entries_are_not_extracted_outside_the_folder()
    {
        var xapk = MakeZip("evil.xapk", new() { ["app.apk"] = "apk", ["../../escaped.txt"] = "x" });
        InstallPlanner.PlanXapk(xapk, Path.Combine(_dir, "a", "b", "out"));
        Assert.False(File.Exists(Path.Combine(_dir, "a", "escaped.txt")));
        Assert.False(File.Exists(Path.Combine(_dir, "escaped.txt")));
    }

    [Fact]
    public void Not_a_zip_gives_a_friendly_error()
    {
        var bad = Path.Combine(_dir, "bad.xapk");
        File.WriteAllText(bad, "this is not a zip");
        var ex = Assert.Throws<DroidLauncherException>(() => InstallPlanner.PlanXapk(bad, Path.Combine(_dir, "out")));
        Assert.Contains("not a valid .xapk", ex.UserMessage);
    }

    private string MakeZip(string name, Dictionary<string, string> entries)
    {
        var path = Path.Combine(_dir, name);
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        foreach (var (entry, content) in entries)
        {
            using var w = new StreamWriter(zip.CreateEntry(entry).Open());
            w.Write(content);
        }
        return path;
    }
}

public class InstallErrorsTests
{
    [Fact]
    public void Downgrade_offers_retry_with_d()
    {
        var f = InstallErrors.Parse("Performing Streamed Install\nadb: failed to install app.apk: Failure [INSTALL_FAILED_VERSION_DOWNGRADE: Downgrade detected: Update version code 1 is older than current 2]");
        Assert.Equal("INSTALL_FAILED_VERSION_DOWNGRADE", f.Code);
        Assert.Equal(InstallRetry.AllowDowngrade, f.Retry);
    }

    [Fact]
    public void Signature_mismatch_offers_uninstall_and_finds_package()
    {
        var f = InstallErrors.Parse("adb: failed to install a.apk: Failure [INSTALL_FAILED_UPDATE_INCOMPATIBLE: Existing package com.example.app signatures do not match newer version; ignoring!]");
        Assert.Equal(InstallRetry.UninstallFirst, f.Retry);
        Assert.Equal("com.example.app", f.PackageName);
    }

    [Fact]
    public void No_matching_abis_explains_arm()
    {
        var f = InstallErrors.Parse("Failure [INSTALL_FAILED_NO_MATCHING_ABIS: Failed to extract native libraries, res=-113]");
        Assert.Equal(InstallRetry.None, f.Retry);
        Assert.Contains("ARM", f.UserMessage);
    }

    [Fact]
    public void Unknown_code_keeps_androids_text()
    {
        var f = InstallErrors.Parse("Failure [INSTALL_FAILED_SOMETHING_NEW: weird thing]");
        Assert.Contains("weird thing", f.UserMessage);
        Assert.Contains("INSTALL_FAILED_SOMETHING_NEW", f.UserMessage);
    }

    [Fact]
    public void Output_without_failure_code_is_handled() =>
        Assert.Equal("UNKNOWN", InstallErrors.Parse("adb: error: cannot connect").Code);
}
