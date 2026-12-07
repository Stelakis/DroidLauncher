using CommunityToolkit.Mvvm.ComponentModel;

namespace DroidLauncher.App.ViewModels;

public enum CheckState { Unknown, Working, Ok, Warning, Error }

/// <summary>One line of a checklist: icon (from State) + title + detail text.</summary>
public sealed partial class CheckItem : ObservableObject
{
    public CheckItem(string title) => _title = title;

    [ObservableProperty] private string _title;
    [ObservableProperty] private CheckState _state = CheckState.Unknown;
    [ObservableProperty] private string _detail = "";

    public void Set(CheckState state, string detail)
    {
        State = state;
        Detail = detail;
    }
}
