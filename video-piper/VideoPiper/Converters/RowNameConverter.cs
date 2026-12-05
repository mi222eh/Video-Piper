using Microsoft.UI.Xaml.Data;
using VideoPiper.Models;
using VideoPiper.Services;
using VideoPiper.ViewModels;

namespace VideoPiper.Converters;

/// <summary>
/// Composes a data row's accessibility name from its fields (a11y #51):
/// "title — format — status". The visible text already conveys this, but an explicit
/// AutomationProperties.Name keeps the screen-reader output stable when the layout
/// changes. The converter takes the row's DataContext object (single binding), so the
/// templates use attribute syntax — the property-element form of an attached property
/// crashes the WinAppSDK 1.7 XAML compiler silently.
/// </summary>
public sealed class RowNameConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language)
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

    public object ConvertBack(object value, Type targetType, object parameter, string language)
        => throw new NotSupportedException();
}
