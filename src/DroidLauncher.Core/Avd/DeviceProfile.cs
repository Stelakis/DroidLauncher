namespace DroidLauncher.Core.Avd;

/// <summary>A hardware profile from "avdmanager list device", e.g. id "pixel_7", name "Pixel 7".</summary>
public sealed record DeviceProfile(string Id, string Name, string Oem, string? Tag)
{
    /// <summary>Phones, tablets and foldables have no tag. TV/Wear/Automotive/XR/desktop do.</summary>
    public bool IsPhoneOrTablet => Tag is null;

    public string Category => Tag switch
    {
        null => Name.Contains("Tablet", StringComparison.OrdinalIgnoreCase) || Id.Contains("tablet") || Id is "pixel_c" or "Nexus 9" or "Nexus 10" or "Nexus 7" or "Nexus 7 2013"
            ? "Tablet"
            : Name.Contains("Fold", StringComparison.OrdinalIgnoreCase) || Id.Contains("fold") ? "Foldable" : "Phone",
        var t when t.Contains("wear") => "Wear OS",
        var t when t.Contains("tv") => "TV",
        var t when t.Contains("automotive") => "Automotive",
        var t when t.Contains("desktop") => "Desktop",
        _ => "Other",
    };

    public string DisplayName => $"{Name}  ({Oem})";
}

public static class DeviceListParser
{
    /// <summary>
    /// Parses "avdmanager list device":
    ///   id: 49 or "pixel_7"
    ///       Name: Pixel 7
    ///       OEM : Google
    ///       Tag : android-tv        (optional)
    ///   ---------
    /// </summary>
    public static IReadOnlyList<DeviceProfile> Parse(string output)
    {
        var result = new List<DeviceProfile>();
        string? id = null, name = null, oem = null, tag = null;

        void Flush()
        {
            if (id is not null) result.Add(new DeviceProfile(id, name ?? id, oem ?? "", tag));
            id = name = oem = tag = null;
        }

        foreach (var raw in output.Replace("\r", "").Split('\n'))
        {
            var line = raw.Trim();
            if (line.StartsWith("id:", StringComparison.Ordinal))
            {
                Flush();
                var q1 = line.IndexOf('"');
                var q2 = line.LastIndexOf('"');
                if (q1 >= 0 && q2 > q1) id = line[(q1 + 1)..q2];
            }
            else if (id is not null && TryValue(line, "Name", out var v)) name = v;
            else if (id is not null && TryValue(line, "OEM", out v)) oem = v;
            else if (id is not null && TryValue(line, "Tag", out v)) tag = v.Length == 0 ? null : v;
            else if (line.StartsWith("---", StringComparison.Ordinal)) Flush();
        }
        Flush();
        return result;
    }

    private static bool TryValue(string line, string key, out string value)
    {
        value = "";
        if (!line.StartsWith(key, StringComparison.Ordinal)) return false;
        var colon = line.IndexOf(':');
        if (colon < 0 || line[..colon].Trim() != key) return false;
        value = line[(colon + 1)..].Trim();
        return true;
    }
}
