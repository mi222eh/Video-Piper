using System.Globalization;
using Avalonia.Data.Converters;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using VideoPiper.Models;
using VideoPiper.Services;
using VideoPiper.Avalonia.ViewModels;
using VideoPiper.ViewModels;

namespace VideoPiper.Avalonia.Ui;

/// <summary>
/// Avalonia has no Visibility enum (WinUI/WPF concept) — elements use a bool
/// <c>IsVisible</c>. These converters therefore produce bools for IsVisible bindings.
/// </summary>
public sealed class BoolToVisibilityConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        => value is true;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => value is true;
}

public sealed class InverseBoolToVisibilityConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        => value is not true;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => value is not true;
}

public sealed class StringToVisibilityConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        => value is string { Length: > 0 };

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}

/// <summary>
/// Turns a cached thumbnail path or a remote thumbnail URL into an image.
/// Returns null for empty values so the row falls back to its glyph.
/// </summary>
public sealed class StringToImageConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var text = value as string;
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        try
        {
            return new Bitmap(text);
        }
        catch
        {
            return null;
        }
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}

/// <summary>
/// Maps <see cref="ItemStatus"/> to a state brush using the Vp* design tokens so
/// queue rows stay coherent in both themes.
/// </summary>
public sealed class StatusToBrushConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var key = value switch
        {
            ItemStatus.Downloading => "VpWarningBrush",
            ItemStatus.Complete => "VpSuccessBrush",
            ItemStatus.Failed => "VpErrorBrush",
            _ => "VpTextSecondaryBrush",
        };
        return (global::Avalonia.Application.Current?.Resources[key] as IBrush) ?? new SolidColorBrush(Color.Parse("#808080"));
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}

/// <summary>
/// Maps true to the accent brush and false to a muted brush — used by the burn
/// track rows so the selected state is visible in both themes.
/// </summary>
public sealed class BooleanToBrushConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var key = value is true ? "VpAccentBrush" : "VpTextSecondaryBrush";
        return (global::Avalonia.Application.Current?.Resources[key] as IBrush) ?? new SolidColorBrush(Color.Parse("#808080"));
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}

/// <summary>
/// Maps true to the check glyph and false to the empty-box glyph — burn track rows.
/// </summary>
public sealed class BurnCheckGlyphConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        => value is true ? "\uE73E" : "\uE73F";

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}

/// <summary>
/// Composes a data row's accessibility name from its fields (a11y #51):
/// "title — format — status".
/// </summary>
public sealed class RowNameConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var parts = value switch
        {
            LibraryItem item => new[] { item.Title, item.KindLabel, item.StatusText },
            SearchResult result => new[] { result.Title, result.MetaText },
            LibraryQueueEntry entry => new[] { entry.Title, entry.KindLabel, entry.StatusText },
            BurnTrackItem track => new[] { track.Title, track.IsSelected ? "vald" : string.Empty, track.DurationFormatted },
            _ => Array.Empty<string>()
        };

        return string.Join(" — ", parts.Where(p => !string.IsNullOrEmpty(p)));
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}