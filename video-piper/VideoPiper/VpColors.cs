using Microsoft.UI.Xaml.Media;
using WinColor = Windows.UI.Color;

namespace VideoPiper;

/// <summary>
/// Single source of truth for the Vp* state colors (success/warning/error), so each
/// hex lives in ONE place and every consumer stays in sync: the App.xaml design tokens,
/// the light/dark theme dictionaries in <see cref="App"/>, and the runtime brush
/// fallbacks in MainPage. Alpha pattern: 0x22 ≈ 13% fill, 0x66 ≈ 40% stroke.
/// </summary>
public static class VpColors
{
    /// <summary>Base (dark/default) palette — also the App.xaml Vp*Color token values.</summary>
    public const string SuccessHex = "#FF22C55E"; // 34, 197, 94
    public const string WarningHex = "#FFEAB308"; // 234, 179, 8
    public const string ErrorHex = "#FFEF4444"; // 239, 68, 68

    /// <summary>Light-theme solid state colors (AA-passing on white cards): red-700/amber-700/red-800.</summary>
    public const string LightSuccessHex = "#FF166534";
    public const string LightWarningHex = "#FF854D0E";
    public const string LightErrorHex = "#FFB91C1C";

    /// <summary>Dark-theme error override (AA on the dark tinted card).</summary>
    public const string DarkErrorHex = "#FFFCA5A5";

    /// <summary>Base brush pair for a state: solid + 13% fill (Bg) + 40% stroke (Border).</summary>
    public static (SolidColorBrush Solid, SolidColorBrush Bg, SolidColorBrush Border) Base(string state) => state switch
    {
        "success" => (Solid(SuccessHex), Tint(SuccessHex, 0x22), Tint(SuccessHex, 0x66)),
        "warning" => (Solid(WarningHex), Tint(WarningHex, 0x22), Tint(WarningHex, 0x66)),
        "error" => (Solid(ErrorHex), Tint(ErrorHex, 0x22), Tint(ErrorHex, 0x66)),
        _ => throw new ArgumentOutOfRangeException(nameof(state), state, "Unknown state color."),
    };

    /// <summary>The light-theme Vp* brush values from the App.xaml.cs theme dictionary.</summary>
    public static (SolidColorBrush Success, SolidColorBrush Warning, SolidColorBrush Error,
        SolidColorBrush SuccessBg, SolidColorBrush SuccessBorder,
        SolidColorBrush WarningBg, SolidColorBrush WarningBorder,
        SolidColorBrush ErrorBg, SolidColorBrush ErrorBorder) LightTheme =>
        (Solid(LightSuccessHex), Solid(LightWarningHex), Solid(LightErrorHex),
        Tint(LightSuccessHex, 0x22), Tint(LightSuccessHex, 0x66),
        Tint(LightWarningHex, 0x22), Tint(LightWarningHex, 0x66),
        Tint(LightErrorHex, 0x22), Tint(LightErrorHex, 0x66));

    /// <summary>The dark-theme Vp* error brushes from the App.xaml.cs theme dictionary.</summary>
    public static (SolidColorBrush Error, SolidColorBrush ErrorBg, SolidColorBrush ErrorBorder) DarkThemeError =>
        (Solid(DarkErrorHex), Tint(DarkErrorHex, 0x22), Tint(DarkErrorHex, 0x66));

    /// <summary>Parses a 6- or 8-digit hex color string ("#RRGGBB" / "#AARRGGBB").</summary>
    public static WinColor ColorFromHex(string hex)
    {
        if (hex.Length == 7 && hex[0] == '#')
        {
            return WinColor.FromArgb(255,
                byte.Parse(hex.Substring(1, 2), System.Globalization.NumberStyles.HexNumber),
                byte.Parse(hex.Substring(3, 2), System.Globalization.NumberStyles.HexNumber),
                byte.Parse(hex.Substring(5, 2), System.Globalization.NumberStyles.HexNumber));
        }
        if (hex.Length == 9 && hex[0] == '#')
        {
            return WinColor.FromArgb(
                byte.Parse(hex.Substring(1, 2), System.Globalization.NumberStyles.HexNumber),
                byte.Parse(hex.Substring(3, 2), System.Globalization.NumberStyles.HexNumber),
                byte.Parse(hex.Substring(5, 2), System.Globalization.NumberStyles.HexNumber),
                byte.Parse(hex.Substring(7, 2), System.Globalization.NumberStyles.HexNumber));
        }
        throw new ArgumentException("Expected a '#RRGGBB' or '#AARRGGBB' hex string.", nameof(hex));
    }

    private static SolidColorBrush Solid(string hex) => new(ColorFromHex(hex));

    private static SolidColorBrush Tint(string hex, byte alpha)
    {
        var c = ColorFromHex(hex);
        return new SolidColorBrush(WinColor.FromArgb(alpha, c.R, c.G, c.B));
    }
}