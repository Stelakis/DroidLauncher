using System.Windows;
using System.Windows.Controls;

namespace DroidLauncher.App.Views;

/// <summary>Asks for one line of text, checking it as you type (OK stays disabled while it's invalid).</summary>
public partial class InputWindow : Window
{
    private readonly Func<string, string?> _validate;

    public InputWindow(string title, string prompt, string initial, Func<string, string?> validate)
    {
        InitializeComponent();
        _validate = validate;
        Title = title;
        PromptText.Text = prompt;
        Input.Text = initial;
        Loaded += (_, _) => { Input.Focus(); Input.SelectAll(); };
        OnTextChanged(this, null!);
    }

    public string Value => Input.Text.Trim();

    private void OnTextChanged(object sender, TextChangedEventArgs e)
    {
        var problem = _validate(Value);
        ProblemText.Text = problem ?? "";
        ProblemText.Visibility = problem is null ? Visibility.Collapsed : Visibility.Visible;
        OkButton.IsEnabled = problem is null;
    }

    private void OnOk(object sender, RoutedEventArgs e) => DialogResult = true;
}
