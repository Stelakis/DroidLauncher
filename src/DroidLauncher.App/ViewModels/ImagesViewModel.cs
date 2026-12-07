using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows.Data;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DroidLauncher.App.Services;
using DroidLauncher.Core.Avd;
using DroidLauncher.Core.Images;
using DroidLauncher.Core.Logging;

namespace DroidLauncher.App.ViewModels;

/// <summary>One row on the System images page.</summary>
public sealed partial class ImageRow : ObservableObject
{
    public ImageRow(SystemImage image, bool installed)
    {
        Image = image;
        _isInstalled = installed;
    }

    public SystemImage Image { get; }
    public string AndroidVersion => Image.Api.FriendlyName;
    public string Variant => Image.VariantName;
    public bool HasPlayStore => Image.HasPlayStore;
    public bool SupportsRoot => Image.SupportsAdbRoot;
    public string Version => Image.Version;
    public string PackageId => Image.PackageId;

    [ObservableProperty] private bool _isInstalled;
}

/// <summary>Android version selection: list, install and uninstall x86_64 system images.</summary>
public sealed partial class ImagesViewModel : BusyViewModel, IActivatable
{
    private readonly SystemImageService _images;
    private readonly AvdRepository _avds;
    private bool _loadedOnce;

    public ObservableCollection<ImageRow> Rows { get; } = [];
    /// <summary>The filtered + grouped view the list binds to (grouped by Android version).</summary>
    public ICollectionView View { get; }

    [ObservableProperty] private bool _showAllVariants;
    [ObservableProperty] private bool _installedOnly;
    [ObservableProperty] private string _summary = "";

    public ImagesViewModel(AppLog log, IDialogService dialogs, SystemImageService images, AvdRepository avds) : base(log, dialogs)
    {
        _images = images;
        _avds = avds;
        View = CollectionViewSource.GetDefaultView(Rows);
        View.GroupDescriptions.Add(new PropertyGroupDescription(nameof(ImageRow.AndroidVersion)));
        View.Filter = o => o is ImageRow r && (ShowAllVariants || r.Image.IsMainstream || r.IsInstalled) && (!InstalledOnly || r.IsInstalled);
    }

    partial void OnShowAllVariantsChanged(bool value) => RefreshView();
    partial void OnInstalledOnlyChanged(bool value) => RefreshView();

    private void RefreshView()
    {
        View.Refresh();
        var visible = View.Cast<ImageRow>().ToList();
        Summary = $"{visible.Count} images shown · {Rows.Count(r => r.IsInstalled)} installed";
    }

    public async Task OnActivatedAsync()
    {
        if (_loadedOnce) { RefreshInstalledState(); return; }
        _loadedOnce = true;
        await RefreshAsync();
    }

    [RelayCommand]
    private Task RefreshAsync() => RunBusyAsync("Loading the list of system images…", async (ct, progress) =>
    {
        var installed = _images.ScanInstalled();
        Fill(installed, installed); // show installed ones immediately, before the network call

        progress.Report(new(null, "Asking Google for available system images…"));
        var available = await _images.ListAvailableAsync(ct);
        Fill(available.Concat(installed).DistinctBy(i => i.PackageId), installed);
    });

    private void Fill(IEnumerable<SystemImage> images, IReadOnlyList<SystemImage> installed)
    {
        var installedIds = installed.Select(i => i.PackageId).ToHashSet();
        Rows.Clear();
        foreach (var img in images
                     .OrderByDescending(i => i.Api)        // newest Android first
                     .ThenBy(i => i.Variant)                // Default, Google APIs, Google Play, others
                     .ThenBy(i => i.Tag, StringComparer.Ordinal))
        {
            Rows.Add(new ImageRow(img, installedIds.Contains(img.PackageId)));
        }
        RefreshView();
    }

    private void RefreshInstalledState()
    {
        var installedIds = _images.ScanInstalled().Select(i => i.PackageId).ToHashSet();
        foreach (var r in Rows) r.IsInstalled = installedIds.Contains(r.PackageId);
        RefreshView();
    }

    [RelayCommand]
    private Task InstallAsync(ImageRow row) => RunBusyAsync($"Installing {row.AndroidVersion}, {row.Variant}…", async (ct, progress) =>
    {
        await _images.InstallAsync(row.Image, progress, ct);
        RefreshInstalledState();
        Log.Info($"Installed {row.PackageId}");
    });

    [RelayCommand]
    private Task UninstallAsync(ImageRow row) => RunBusyAsync($"Uninstalling {row.AndroidVersion}, {row.Variant}…", async (ct, progress) =>
    {
        var users = _avds.List().Where(a => a.Image?.PackageId == row.PackageId).Select(a => a.Name).ToList();
        var warning = users.Count == 0 ? ""
            : $"\n\nThese virtual devices use this image and won't start until it's reinstalled:\n  • {string.Join("\n  • ", users)}";
        if (!Dialogs.Confirm("Uninstall system image", $"Remove {row.AndroidVersion} – {row.Variant}?\n\n{row.PackageId}{warning}"))
            return;

        await _images.UninstallAsync(row.Image, progress, ct);
        RefreshInstalledState();
    });
}

/// <summary>Pages that want to (re)load data when you navigate to them.</summary>
public interface IActivatable
{
    Task OnActivatedAsync();
}
