using System.Xml.Linq;

namespace DroidLauncher.Core.Sdk;

public sealed record CmdlineToolsArchive(Version Revision, string Url, string Sha1, long Size);

/// <summary>
/// Reads Google's official SDK package index (https://dl.google.com/android/repository/repository2-3.xml).
/// We only need it once: to find the newest stable "Command-line Tools" zip for Windows.
/// After that, sdkmanager itself handles every other package.
/// </summary>
public static class RepositoryParser
{
    public const string BaseUrl = "https://dl.google.com/android/repository/";
    public const string IndexUrl = BaseUrl + "repository2-3.xml";

    public static CmdlineToolsArchive? FindLatestCmdlineToolsForWindows(string xml)
    {
        var doc = XDocument.Parse(xml);

        // channel-0 is "stable". We ignore beta/dev/canary builds.
        var best = doc.Descendants()
            .Where(e => e.Name.LocalName == "remotePackage")
            .Where(p => ((string?)p.Attribute("path"))?.StartsWith("cmdline-tools;") == true)
            .Where(p => Child(p, "channelRef")?.Attribute("ref")?.Value is null or "channel-0")
            .Select(p => (Package: p, Revision: ParseRevision(Child(p, "revision"))))
            .OrderByDescending(x => x.Revision)
            .FirstOrDefault(x => WindowsArchive(x.Package) is not null);

        if (best.Package is null) return null;
        var complete = Child(WindowsArchive(best.Package)!, "complete")!;
        var checksum = Child(complete, "checksum")!.Value.Trim();
        return new CmdlineToolsArchive(
            best.Revision,
            BaseUrl + Child(complete, "url")!.Value.Trim(),
            checksum,
            long.Parse(Child(complete, "size")!.Value.Trim()));
    }

    private static XElement? WindowsArchive(XElement package) =>
        package.Descendants().Where(e => e.Name.LocalName == "archive")
            .FirstOrDefault(a => Child(a, "host-os")?.Value.Trim() == "windows" && Child(a, "complete") is not null);

    private static Version ParseRevision(XElement? rev)
    {
        if (rev is null) return new Version(0, 0);
        int Part(string name) => int.TryParse(Child(rev, name)?.Value, out var v) ? v : 0;
        return new Version(Part("major"), Part("minor"), Part("micro"));
    }

    private static XElement? Child(XElement e, string localName) =>
        e.Elements().FirstOrDefault(c => c.Name.LocalName == localName);
}
