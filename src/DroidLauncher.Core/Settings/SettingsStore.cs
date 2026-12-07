using System.Text.Json;
using System.Text.Json.Serialization;

namespace DroidLauncher.Core.Settings;

public sealed class AppSettings
{
    /// <summary>Android SDK root chosen by the user (overrides environment variables).</summary>
    public string? SdkPath { get; set; }
    /// <summary>JDK home chosen by the user (overrides JAVA_HOME).</summary>
    public string? JdkPath { get; set; }
    /// <summary>
    /// When you clicked "I agree" to the Android SDK Terms in DroidLauncher. The new Android CLI
    /// no longer asks for each license, so DroidLauncher asks once itself before installing anything.
    /// </summary>
    public DateTime? SdkTermsAcceptedUtc { get; set; }
    /// <summary>DroidLauncher's own look: "System" (follow Windows), "Light" or "Dark".</summary>
    public string Theme { get; set; } = "System";
    /// <summary>The emulator's window and Extended Controls: "LeaveAsIs", "FollowWindows", "Light" or "Dark".</summary>
    public string EmulatorTheme { get; set; } = nameof(EmulatorThemeChoice.LeaveAsIs);
    /// <summary>Where screenshots and recordings go; null = Pictures\DroidLauncher.</summary>
    public string? CaptureFolder { get; set; }

    public static readonly string[] AppThemes = ["System", "Light", "Dark"];
    public static string NormalizeTheme(string? theme) =>
        AppThemes.FirstOrDefault(t => t.Equals(theme, StringComparison.OrdinalIgnoreCase)) ?? "System";
}

/// <summary>
/// Loads/saves JSON files under %APPDATA%\DroidLauncher.
/// Writes go to a temp file first and are then swapped in, so a crash mid-write
/// can never leave a half-written (corrupt) settings file.
/// </summary>
public sealed class SettingsStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public string Directory { get; }
    public AppSettings Settings { get; private set; } = new();

    public SettingsStore(string? directory = null)
    {
        Directory = directory ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "DroidLauncher");
        System.IO.Directory.CreateDirectory(Directory);
    }

    public void Load() => Settings = Read<AppSettings>("settings.json") ?? new AppSettings();
    public void Save() => Write("settings.json", Settings);

    public T? Read<T>(string fileName) where T : class
    {
        var path = Path.Combine(Directory, fileName);
        if (!File.Exists(path)) return null;
        try
        {
            return JsonSerializer.Deserialize<T>(File.ReadAllText(path), JsonOptions);
        }
        catch (JsonException)
        {
            // Corrupt file: keep a copy for inspection and start fresh rather than crash.
            File.Copy(path, path + ".corrupt", overwrite: true);
            return null;
        }
    }

    public void Write<T>(string fileName, T value)
    {
        var path = Path.Combine(Directory, fileName);
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(value, JsonOptions));
        File.Move(tmp, path, overwrite: true);
    }
}
