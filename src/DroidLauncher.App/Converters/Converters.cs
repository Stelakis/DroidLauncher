using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;
using DroidLauncher.App.ViewModels;
using DroidLauncher.Core.Logging;

namespace DroidLauncher.App.Converters;

// Converters translate view-model values into things the XAML can show (icons, colors).
// They keep presentation decisions out of the view models.

public sealed class CheckStateToGlyphConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => value switch
    {
        CheckState.Ok => "",       // check mark
        CheckState.Warning => "",  // warning triangle
        CheckState.Error => "",    // error badge
        CheckState.Working => "",  // sync arrows
        _ => "",                    // unknown / help
    };
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotSupportedException();
}

public sealed class CheckStateToBrushConverter : IValueConverter
{
    private static readonly Brush Green = Freeze(new SolidColorBrush(Color.FromRgb(0x2E, 0xA0, 0x43)));
    private static readonly Brush Amber = Freeze(new SolidColorBrush(Color.FromRgb(0xD1, 0x8B, 0x00)));
    private static readonly Brush Red = Freeze(new SolidColorBrush(Color.FromRgb(0xD1, 0x34, 0x38)));
    private static readonly Brush Gray = Freeze(new SolidColorBrush(Color.FromRgb(0x88, 0x88, 0x88)));

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => value switch
    {
        CheckState.Ok => Green,
        CheckState.Warning => Amber,
        CheckState.Error => Red,
        _ => Gray,
    };
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotSupportedException();

    internal static Brush Freeze(Brush b) { b.Freeze(); return b; }
}

/// <summary>Dot color of a virtual device: amber while booting, green when running.</summary>
public sealed class RowStateToBrushConverter : IValueConverter
{
    private static readonly Brush Green = CheckStateToBrushConverter.Freeze(new SolidColorBrush(Color.FromRgb(0x2E, 0xA0, 0x43)));
    private static readonly Brush Amber = CheckStateToBrushConverter.Freeze(new SolidColorBrush(Color.FromRgb(0xD1, 0x8B, 0x00)));
    private static readonly Brush Gray = CheckStateToBrushConverter.Freeze(new SolidColorBrush(Color.FromRgb(0x88, 0x88, 0x88)));

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => value switch
    {
        ViewModels.RowState.Running => Green,
        ViewModels.RowState.Starting => Amber,
        _ => Gray,
    };
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotSupportedException();
}

public sealed class LogLevelToBrushConverter : IValueConverter
{
    private static readonly Brush Red = CheckStateToBrushConverter.Freeze(new SolidColorBrush(Color.FromRgb(0xE8, 0x4A, 0x4F)));
    private static readonly Brush Amber = CheckStateToBrushConverter.Freeze(new SolidColorBrush(Color.FromRgb(0xD1, 0x8B, 0x00)));
    private static readonly Brush Gray = CheckStateToBrushConverter.Freeze(new SolidColorBrush(Color.FromRgb(0x8A, 0x8A, 0x8A)));

    public object? Convert(object value, Type targetType, object parameter, CultureInfo culture) => value switch
    {
        LogLevel.Error => Red,
        LogLevel.Warning => Amber,
        LogLevel.Debug => Gray,
        _ => DependencyProperty.UnsetValue, // normal text color from the theme
    };
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotSupportedException();
}

public sealed class InverseBoolToVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is true ? Visibility.Collapsed : Visibility.Visible;
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotSupportedException();
}

public sealed class InverseBoolConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => value is not true;
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => value is not true;
}

/// <summary>Visible when the bound number is 0 (for "empty list" hints).</summary>
public sealed class ZeroToVisibleConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is 0 ? Visibility.Visible : Visibility.Collapsed;
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotSupportedException();
}

public sealed class NullToCollapsedConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object parameter, CultureInfo culture) =>
        value is null || value is string { Length: 0 } ? Visibility.Collapsed : Visibility.Visible;
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotSupportedException();
}
