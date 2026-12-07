using System.Collections.ObjectModel;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using DroidLauncher.Core.Avd;

namespace DroidLauncher.App.ViewModels;

/// <summary>
/// Editable copy of <see cref="AvdSettings"/> for the form. Every change re-validates, so problems
/// show up while you type, not only when you click Save.
/// </summary>
public sealed partial class AvdSettingsEditor : ObservableObject
{
    public static IReadOnlyList<GpuOption> GpuOptions { get; } =
    [
        new(GpuMode.Auto, "Auto (let the emulator decide)"),
        new(GpuMode.Host, "Host: use your graphics card (fastest)"),
        new(GpuMode.SwiftShaderIndirect, "SwiftShader: software rendering (most compatible)"),
    ];
    public static IReadOnlyList<int> CoreOptions { get; } = Enumerable.Range(1, SystemInfo.LogicalCores).ToList();

    /// <summary>"(no frame)" plus every skin folder in &lt;sdk&gt;\skins.</summary>
    public ObservableCollection<string> SkinOptions { get; } = [];
    public const string NoSkin = "(no frame)";

    [ObservableProperty] private int _ramMb;
    [ObservableProperty] private int _vmHeapMb;
    [ObservableProperty] private int _internalStorageGb;
    [ObservableProperty] private int _sdCardMb;
    [ObservableProperty] private int _screenWidth;
    [ObservableProperty] private int _screenHeight;
    [ObservableProperty] private int _density;
    [ObservableProperty] private int _cpuCores;
    [ObservableProperty] private GpuOption _gpu = GpuOptions[0];
    [ObservableProperty] private bool _landscape;
    [ObservableProperty] private string _skin = NoSkin;
    [ObservableProperty] private bool _hardwareKeyboard;

    /// <summary>Set when the emulator gives this device more RAM than configured (see RamEstimate).</summary>
    [ObservableProperty] private string? _ramNote;

    [ObservableProperty] private string _problems = "";
    public bool HasProblems => Problems.Length > 0;

    public string PcInfo => $"This PC: {SystemInfo.TotalRamMb / 1024.0:0.#} GB RAM ({SystemInfo.AvailableRamMb / 1024.0:0.#} GB free now), {SystemInfo.LogicalCores} logical CPU cores.";

    public AvdSettingsEditor(AvdSettings s, string? sdkRoot)
    {
        SkinOptions.Add(NoSkin);
        var skinsDir = sdkRoot is null ? null : Path.Combine(sdkRoot, "skins");
        if (skinsDir is not null && Directory.Exists(skinsDir))
            foreach (var d in Directory.GetDirectories(skinsDir).Select(Path.GetFileName).Order()) SkinOptions.Add(d!);
        if (s.Skin is not null && !SkinOptions.Contains(s.Skin)) SkinOptions.Add(s.Skin);

        _ramMb = s.RamMb;
        _vmHeapMb = s.VmHeapMb;
        _internalStorageGb = Math.Max(1, (int)Math.Round(s.InternalStorageMb / 1024.0));
        _sdCardMb = s.SdCardMb;
        _screenWidth = s.ScreenWidth;
        _screenHeight = s.ScreenHeight;
        _density = s.Density;
        _cpuCores = Math.Clamp(s.CpuCores, 1, SystemInfo.LogicalCores);
        _gpu = GpuOptions.First(g => g.Mode == s.Gpu);
        _landscape = s.Landscape;
        _skin = s.Skin ?? NoSkin;
        _hardwareKeyboard = s.HardwareKeyboard;
        Validate();
    }

    public AvdSettings ToSettings() => new()
    {
        RamMb = RamMb,
        VmHeapMb = VmHeapMb,
        InternalStorageMb = InternalStorageGb * 1024,
        SdCardMb = SdCardMb,
        ScreenWidth = ScreenWidth,
        ScreenHeight = ScreenHeight,
        Density = Density,
        CpuCores = CpuCores,
        Gpu = Gpu.Mode,
        Landscape = Landscape,
        Skin = Skin == NoSkin ? null : Skin,
        HardwareKeyboard = HardwareKeyboard,
    };

    // CommunityToolkit calls OnPropertyChanged for every generated property; re-validate on each change.
    protected override void OnPropertyChanged(System.ComponentModel.PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.PropertyName is not (nameof(Problems) or nameof(HasProblems) or nameof(RamNote))) Validate();
    }

    private void Validate()
    {
        Problems = string.Join("\n", ToSettings().Validate(SystemInfo.TotalRamMb, SystemInfo.LogicalCores));
        OnPropertyChanged(nameof(HasProblems));
    }
}

public sealed record GpuOption(GpuMode Mode, string Label)
{
    public override string ToString() => Label;
}
