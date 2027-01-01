using Avalonia.Media;

namespace VideoPiper.Avalonia.Ui;

/// <summary>
/// Single source of truth for the Vp* state colors (success/warning/error/accent),
/// ported from VideoPiper.Shared/VpColors.cs. The Avalonia app uses these as runtime
/// brush fallbacks; the App.axaml theme dictionaries carry the same hex values.
/// Alpha pattern: 0x22 ≈ 13% fill, 0x66 ≈ 40% stroke.
/// </summary>
public static class VpColors
{
    public const string SuccessHex = "#FF22C55E";
    public const string WarningHex = "#FFEAB308";
    public const string ErrorHex = "#FFEF4444";

    public const string LightSuccessHex = "#FF166534";
    public const string LightWarningHex = "#FF854D0E";
    public const string LightErrorHex = "#FFB91C1C";

    public const string DarkErrorHex = "#FFFCA5A5";

    public const string AccentHex = "#FF5CC8FF";
    public const string LightAccentHex = "#FF0067C0";

    public const string AccentFgDarkHex = "#FF0B0D12";
    public const string AccentFgLightHex = "#FFFFFFFF";

    public static SolidColorBrush AccentTint(byte alpha) => Tint(AccentHex, alpha);

    public static SolidColorBrush SecondaryFallback => new(Color.Parse("#FF9AA3B2"));

    public static (SolidColorBrush Solid, SolidColorBrush Bg, SolidColorBrush Border) Base(string state) => state switch
    {
        "success" => (Solid(SuccessHex), Tint(SuccessHex, 0x22), Tint(SuccessHex, 0x66)),
        "warning" => (Solid(WarningHex), Tint(WarningHex, 0x22), Tint(WarningHex, 0x66)),
        "error" => (Solid(ErrorHex), Tint(ErrorHex, 0x22), Tint(ErrorHex, 0x66)),
        _ => throw new ArgumentOutOfRangeException(nameof(state), state, "Unknown state color."),
    };

    public static SolidColorBrush Solid(string hex) => new(Color.Parse(hex));

    public static SolidColorBrush Tint(string hex, byte alpha)
    {
        var c = Color.Parse(hex);
        return new SolidColorBrush(Color.FromArgb(alpha, c.R, c.G, c.B));
    }

    public static Color ColorFromHex(string hex) => Color.Parse(hex);
}