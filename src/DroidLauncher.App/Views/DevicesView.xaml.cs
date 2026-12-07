using System.Windows.Controls;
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
}
