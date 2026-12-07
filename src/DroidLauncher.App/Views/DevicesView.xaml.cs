using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using DroidLauncher.App.ViewModels;

namespace DroidLauncher.App.Views;

public partial class DevicesView : UserControl
{
    public DevicesView() => InitializeComponent();

    // Once you type a name yourself, stop replacing it with the suggested one.
    private void NameBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (NameBox.IsKeyboardFocusWithin && DataContext is DevicesViewModel vm) vm.MarkNameEdited();
    }

    // ── Drag & drop of APK/XAPK files ──
    // Drag events are pure UI plumbing (mouse position, which list item is under the cursor), so they live in
    // the view's code-behind. The decisions (which device, is this file supported, install) are in the view model.

    private void OnDragOver(object sender, DragEventArgs e)
    {
        e.Handled = true;
        if (DataContext is not DevicesViewModel vm || e.Data.GetData(DataFormats.FileDrop) is not string[] files)
        {
            e.Effects = DragDropEffects.None;
            return;
        }
        var (text, canDrop) = vm.DropHint(RowUnder(e.OriginalSource), files);
        e.Effects = canDrop ? DragDropEffects.Copy : DragDropEffects.None;
        DropText.Text = text;
        DropOverlay.Opacity = canDrop ? 1.0 : 0.85;
        DropOverlay.Visibility = Visibility.Visible;
    }

    private void OnDragLeave(object sender, DragEventArgs e)
    {
        // DragLeave also fires when the cursor moves from one child element to another; only hide the overlay
        // when it really left the page.
        var p = e.GetPosition(this);
        if (p.X <= 0 || p.Y <= 0 || p.X >= ActualWidth || p.Y >= ActualHeight)
            DropOverlay.Visibility = Visibility.Collapsed;
    }

    private async void OnDrop(object sender, DragEventArgs e)
    {
        DropOverlay.Visibility = Visibility.Collapsed;
        if (DataContext is DevicesViewModel vm && e.Data.GetData(DataFormats.FileDrop) is string[] files)
        {
            var row = RowUnder(e.OriginalSource);
            e.Handled = true;
            await vm.InstallFilesAsync(files, row);
        }
    }

    /// <summary>The device row (list item) under the cursor, if any: walk up the visual tree from the element hit.</summary>
    private static AvdRow? RowUnder(object source)
    {
        for (var d = source as DependencyObject; d is not null;
             d = d is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d))
            if (d is ListBoxItem { DataContext: AvdRow row }) return row;
        return null;
    }
}
