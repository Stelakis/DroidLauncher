using DroidLauncher.Core.Accel;
using DroidLauncher.Core.Sdk;

namespace DroidLauncher.Core.Tests;

public class RepositoryParserTests
{
    // Trimmed copy of the real repository2-3.xml structure (Dec 2026), plus a fake newer *beta* package
    // to prove we only pick the stable channel.
    private const string Xml = """
        <?xml version='1.0' encoding='utf-8'?>
        <sdk:sdk-repository xmlns:sdk="http://schemas.android.com/sdk/android/repo/repository2/03" xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance" xmlns:generic="http://schemas.android.com/repository/android/generic/02">
          <channel id="channel-0">stable</channel>
          <channel id="channel-1">beta</channel>
          <remotePackage path="cmdline-tools;25.0-beta">
            <revision><major>25</major><minor>0</minor></revision>
            <channelRef ref="channel-1"/>
            <archives><archive><complete><size>1</size><checksum type="sha1">beta</checksum><url>beta-win.zip</url></complete><host-os>windows</host-os></archive></archives>
          </remotePackage>
          <remotePackage path="cmdline-tools;24.0">
            <type-details xsi:type="generic:genericDetailsType"/>
            <revision><major>24</major><minor>0</minor></revision>
            <channelRef ref="channel-0"/>
            <archives>
              <archive><complete><size>172115615</size><checksum type="sha1">004febf4fc1c08a429c3a8bb9811ce5b48c69652</checksum><url>commandlinetools-linux-17093898_latest.zip</url></complete><host-os>linux</host-os></archive>
              <archive><complete><size>148405829</size><checksum type="sha1">967ec3b35648fec8bb5720e2745b04073767a1ce</checksum><url>commandlinetools-win-17093898_latest.zip</url></complete><host-os>windows</host-os></archive>
            </archives>
          </remotePackage>
          <remotePackage path="cmdline-tools;23.0">
            <revision><major>23</major><minor>0</minor></revision>
            <channelRef ref="channel-0"/>
            <archives><archive><complete><size>2</size><checksum type="sha1">old</checksum><url>commandlinetools-win-old.zip</url></complete><host-os>windows</host-os></archive></archives>
          </remotePackage>
        </sdk:sdk-repository>
        """;

    [Fact]
    public void Picks_newest_stable_windows_archive()
    {
        var a = RepositoryParser.FindLatestCmdlineToolsForWindows(Xml);
        Assert.NotNull(a);
        Assert.Equal(new Version(24, 0, 0), a.Revision);
        Assert.Equal("https://dl.google.com/android/repository/commandlinetools-win-17093898_latest.zip", a.Url);
        Assert.Equal("967ec3b35648fec8bb5720e2745b04073767a1ce", a.Sha1);
        Assert.Equal(148405829, a.Size);
    }
}

public class JdkLocatorTests
{
    [Theory]
    [InlineData("1.8.0_392", 8)]
    [InlineData("17.0.9", 17)]
    [InlineData("21", 21)]
    [InlineData("21.0.5+11", 21)]
    public void Parses_major_version(string text, int expected) => Assert.Equal(expected, JdkLocator.ParseMajor(text));

    [Fact]
    public void Reads_release_file_with_windows_line_endings()
    {
        var (major, text) = JdkLocator.ParseReleaseFile("IMPLEMENTOR=\"Microsoft\"\r\nJAVA_VERSION=\"21.0.5\"\r\nOS_NAME=\"Windows\"\r\n");
        Assert.Equal(21, major);
        Assert.Equal("21.0.5", text);
    }
}

public class SdkManagerProgressTests
{
    [Theory]
    [InlineData("[=======                                ] 20% Downloading emulator-windows_x64-123.zip...", 20, "Downloading emulator-windows_x64-123.zip...")]
    [InlineData("[=========================================] 100% Unzipping... lib/foo", 100, "Unzipping... lib/foo")]
    [InlineData("[                                         ] 0% Fetch remote repository...", 0, "Fetch remote repository...")]
    public void Parses_progress_lines(string line, int pct, string text)
    {
        Assert.True(SdkManagerService.TryParseProgress(line, out var p, out var t));
        Assert.Equal(pct, p);
        Assert.Equal(text, t);
    }

    [Theory]
    [InlineData("Downloading platform-tools 37.0.0: 45%", 45)]
    [InlineData("Installing emulator (12.5%)", 12)]
    public void Parses_other_percent_formats(string line, int pct)
    {
        Assert.True(SdkManagerService.TryParseProgress(line, out var p, out _));
        Assert.Equal(pct, p);
    }

    [Fact]
    public void Ignores_normal_lines() =>
        Assert.False(SdkManagerService.TryParseProgress("Installing Android Emulator in C:\\sdk\\emulator", out _, out _));
}

public class LicenseParserTests
{
    private const string Chunk =
        "\r\n2/7: License android-sdk-license:\r\n---------------------------------------\r\nTerms and Conditions\r\n\r\nThis is the Android Software Development Kit License Agreement\r\n---------------------------------------\r\nAccept? (y/N): ";

    [Fact]
    public void Detects_prompts()
    {
        Assert.True(LicenseService.IsPrompt(Chunk));
        Assert.True(LicenseService.IsPrompt("7 of 7 SDK package licenses not accepted.\nReview licenses that have not been accepted (y/N)? "));
        Assert.False(LicenseService.IsPrompt("Terms and Conditions\r\n"));
    }

    [Fact]
    public void Parses_license_block()
    {
        var l = LicenseService.ParseLicense(Chunk);
        Assert.NotNull(l);
        Assert.Equal("android-sdk-license", l.Id);
        Assert.Equal(2, l.Index);
        Assert.Equal(7, l.Count);
        Assert.StartsWith("Terms and Conditions", l.Text);
        Assert.EndsWith("License Agreement", l.Text);
    }
}

public class AccelCheckTests
{
    [Fact]
    public void Parses_whpx_ok()
    {
        var r = AccelerationChecker.ParseAccelCheck("accel:\r\n0\r\nWHPX(10.0.26100) is installed and usable.\r\naccel\r\n");
        Assert.NotNull(r);
        Assert.True(r.Usable);
        Assert.Equal(AccelBackend.Whpx, r.Backend);
        Assert.Equal("WHPX(10.0.26100) is installed and usable.", r.Message);
    }

    [Fact]
    public void Parses_aehd_ok()
    {
        var r = AccelerationChecker.ParseAccelCheck("accel:\n0\nAEHD (version 2.2) is installed and usable.\naccel\n");
        Assert.Equal(AccelBackend.Aehd, r!.Backend);
    }

    [Fact]
    public void Parses_failure_and_gives_advice()
    {
        var r = AccelerationChecker.ParseAccelCheck("accel:\n2\nPlease install Android Emulator hypervisor driver or enable WHPX.\naccel\n");
        Assert.False(r!.Usable);

        var status = new AccelStatus { VirtualizationInFirmware = false, Emulator = r with { Backend = AccelBackend.None } };
        AccelerationChecker.BuildAdvice(status);
        Assert.Contains(status.Advice, a => a.Contains("SVM"));
        Assert.Contains(status.Advice, a => a.Contains("Windows Hypervisor Platform"));
    }

    [Fact]
    public void Returns_null_for_garbage() => Assert.Null(AccelerationChecker.ParseAccelCheck("emulator: command not found"));
}
