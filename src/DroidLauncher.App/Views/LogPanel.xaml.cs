using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using DroidLauncher.App.ViewModels;
using DroidLauncher.Core.Logging;

namespace DroidLauncher.App.Views;

/// <summary>
/// Code-behind only for pure view behaviour (scrolling, clipboard). No application logic lives here.
/// </summary>
public partial class LogPanel : UserControl
{
    public LogPanel()
    {
        InitializeComponent();
        DataContextChanged += (_, e) =>
        {
            if (e.OldValue is LogViewModel old) old.BatchAdded -= ScrollToEnd;
            if (e.NewValue is LogViewModel vm) vm.BatchAdded += ScrollToEnd;
        };
    }

    private void ScrollToEnd()
    {
        if (DataContext is LogViewModel { AutoScroll: true } && List.Items.Count > 0)
            List.ScrollIntoView(List.Items[^1]);
    }

    private void CopySelected(object sender, ExecutedRoutedEventArgs e)
    {
        var lines = List.SelectedItems.Cast<LogEntry>()
            .OrderBy(x => x.Time)
            .Select(x => $"{x.Time:HH:mm:ss} [{x.Level}] {x.Source}: {x.Message}");
        Clipboard.SetText(string.Join(Environment.NewLine, lines));
    }
}
