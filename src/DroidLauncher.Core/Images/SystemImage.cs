using System.Globalization;
using System.Text.RegularExpressions;

namespace DroidLauncher.Core.Images;

/// <summary>The image "flavours" you asked for, plus "Other" for everything else (TV, Wear, tablet, ATD, …).</summary>
public enum ImageVariant { Default, GoogleApis, GooglePlay, Other }

/// <summary>
/// One Android system image, e.g. package id "system-images;android-36;google_apis_playstore;x86_64".
///
/// The id has four parts:  system-images ; &lt;platform&gt; ; &lt;tag&gt; ; &lt;abi&gt;
///   platform: "android-36", "android-36.1" (minor release), "android-34-ext8" (extension level),
///             "android-37.2-beta1", "android-CANARY", …
///   tag:      default | google_apis | google_apis_playstore | (others)
///   abi:      x86_64 | arm64-v8a | …   (we only use x86_64: ARM images would be emulated in software)
///
/// The classic tools write the id with ';', the new Android CLI with '/'. We store the ';' form,
/// because avdmanager (still the classic tool) needs it.
/// </summary>
public sealed partial record SystemImage(string Platform, string Tag, string Abi, string Version, string Description)
{
    public string PackageId => $"system-images;{Platform};{Tag};{Abi}";
    /// <summary>The '/' form used by the Android CLI.</summary>
    public string CliPackageId => PackageId.Replace(';', '/');
    /// <summary>Relative folder inside the SDK: system-images\android-36\google_apis\x86_64.</summary>
    public string RelativeDirectory => Path.Combine("system-images", Platform, Tag, Abi);

    public ImageVariant Variant => Tag switch
    {
        "default" => ImageVariant.Default,
        "google_apis" => ImageVariant.GoogleApis,
        "google_apis_playstore" => ImageVariant.GooglePlay,
        _ => ImageVariant.Other,
    };

    /// <summary>Images with the Google Play Store app (and Google Play services).</summary>
    public bool HasPlayStore => Tag.Contains("playstore", StringComparison.Ordinal);

    /// <summary>
    /// "adb root" only works on debuggable ("userdebug") builds: the Default and Google APIs images.
    /// Google Play images are production ("user") builds, like a retail phone, so adbd can't restart as root.
    /// </summary>
    public bool SupportsAdbRoot => !HasPlayStore && Tag is "default" or "google_apis" or "google_apis_tablet" or "google_apis_ps16k" or "aosp_atd" or "google_atd";

    public string VariantName => Variant switch
    {
        ImageVariant.Default => "Default (AOSP)",
        ImageVariant.GoogleApis => "Google APIs",
        ImageVariant.GooglePlay => "Google Play",
        _ => Description.Replace(" Intel x86_64 Atom System Image", "").Replace(" x86_64 System Image", "").Trim(),
    };

    public ApiLevel Api => ApiLevel.Parse(Platform);

    /// <summary>Stable release + one of the three standard variants: what the Images page shows by default.</summary>
    public bool IsMainstream => Variant != ImageVariant.Other && Api.IsStable && Api.Extension is null;
}

/// <summary>
/// The "android-…" part of a package id, decoded:
///   android-36        → API 36       → "Android 16 (API 36)"
///   android-36.1      → API 36.1     → "Android 16 (API 36.1)"   (a minor platform release)
///   android-34-ext8   → API 34, SDK extension 8
///   android-37.2-beta1, android-CANARY, android-canary-20261104 → previews
/// </summary>
public sealed partial record ApiLevel(int Major, int Minor, int? Extension, string? Preview, string Raw) : IComparable<ApiLevel>
{
    public bool IsStable => Preview is null;

    public static ApiLevel Parse(string platform)
    {
        var m = PlatformPattern().Match(platform);
        if (!m.Success) // android-CANARY, android-canary-20261104, android-UpsideDownCake …
            return new ApiLevel(int.MaxValue, 0, null, platform.Replace("android-", ""), platform);

        return new ApiLevel(
            int.Parse(m.Groups["major"].Value, CultureInfo.InvariantCulture),
            m.Groups["minor"].Success ? int.Parse(m.Groups["minor"].Value, CultureInfo.InvariantCulture) : 0,
            m.Groups["ext"].Success ? int.Parse(m.Groups["ext"].Value, CultureInfo.InvariantCulture) : null,
            m.Groups["pre"].Success ? m.Groups["pre"].Value : null,
            platform);
    }

    public string ApiText => Minor > 0 ? $"{Major}.{Minor}" : Major.ToString(CultureInfo.InvariantCulture);

    /// <summary>"Android 14 (API 34)" style name, as shown in the UI.</summary>
    public string FriendlyName
    {
        get
        {
            if (Major == int.MaxValue) return $"Preview: {Preview}";
            var name = VersionName(Major);
            var text = name is null ? $"API {ApiText}" : $"{name} (API {ApiText})";
            if (Extension is not null) text += $", extension {Extension}";
            if (Preview is not null) text += $" – {Preview}";
            return text;
        }
    }

    /// <summary>Marketing version for an API level. Source: developer.android.com API levels table.</summary>
    public static string? VersionName(int api) => api switch
    {
        21 => "Android 5.0", 22 => "Android 5.1", 23 => "Android 6.0", 24 => "Android 7.0", 25 => "Android 7.1",
        26 => "Android 8.0", 27 => "Android 8.1", 28 => "Android 9", 29 => "Android 10", 30 => "Android 11",
        31 => "Android 12", 32 => "Android 12L", 33 => "Android 13", 34 => "Android 14", 35 => "Android 15",
        36 => "Android 16", 37 => "Android 17", 38 => "Android 18",
        >= 15 and <= 20 => "Android 4.x",
        _ => null,
    };

    public int CompareTo(ApiLevel? other)
    {
        if (other is null) return 1;
        int c = Major.CompareTo(other.Major);
        if (c == 0) c = Minor.CompareTo(other.Minor);
        if (c == 0) c = (Extension ?? 0).CompareTo(other.Extension ?? 0);
        if (c == 0) c = string.CompareOrdinal(other.Preview ?? "~", Preview ?? "~"); // stable sorts above previews
        return c;
    }

    [GeneratedRegex(@"^android-(?<major>\d+)(?:\.(?<minor>\d+))?(?:-ext(?<ext>\d+))?(?:-(?<pre>[A-Za-z][\w]*))?$")]
    private static partial Regex PlatformPattern();
}
