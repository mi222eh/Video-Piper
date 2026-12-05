namespace VideoPiper.Services;

/// <summary>
/// WCAG 2.x contrast math: relative luminance, contrast ratio and alpha compositing.
/// Pure static helpers (no UI) so the theme pairs the app actually uses can be
/// verified in unit tests: the semi-transparent theme brushes are composited over
/// their background and the result is checked against the WCAG AA/AAA thresholds.
/// </summary>
public static class Contrast
{
    /// <summary>WCAG 2.x relative luminance (0..1) of an opaque sRGB color (channels 0-255).</summary>
    public static double RelativeLuminance(int r, int g, int b)
    {
        static double Channel(int v)
        {
            var c = v / 255.0;
            return c <= 0.04045 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
        }

        return 0.2126 * Channel(r) + 0.7152 * Channel(g) + 0.0722 * Channel(b);
    }

    /// <summary>WCAG contrast ratio between two opaque colors (1..21).</summary>
    public static double Ratio(int fgR, int fgG, int fgB, int bgR, int bgG, int bgB)
    {
        var l1 = RelativeLuminance(fgR, fgG, fgB);
        var l2 = RelativeLuminance(bgR, bgG, bgB);
        var hi = Math.Max(l1, l2);
        var lo = Math.Min(l1, l2);
        return (hi + 0.05) / (lo + 0.05);
    }

    /// <summary>
    /// Alpha-composites an ARGB foreground over an opaque RGB background and
    /// returns the resulting opaque RGB (straight alpha, over-operator).
    /// </summary>
    public static (byte R, byte G, byte B) Composite(int fgA, int fgR, int fgG, int fgB, int bgR, int bgG, int bgB)
    {
        var a = fgA / 255.0;
        byte Mix(int fg, int bg) => (byte)Math.Round(fg * a + bg * (1.0 - a));
        return (Mix(fgR, bgR), Mix(fgG, bgG), Mix(fgB, bgB));
    }

    /// <summary>Parses #RGB, #RRGGBB or #AARRGGBB hex; returns (A,R,G,B).</summary>
    public static (byte A, byte R, byte G, byte B) ParseArgb(string hex)
    {
        var s = hex.StartsWith('#') ? hex[1..] : hex;
        if (s.Length == 3)
        {
            s = $"{s[0]}{s[0]}{s[1]}{s[1]}{s[2]}{s[2]}";
        }
        if (s.Length == 6)
        {
            s = "FF" + s;
        }
        if (s.Length != 8)
        {
            throw new ArgumentException($"Not an ARGB hex value: {hex}", nameof(hex));
        }
        return (byte.Parse(s.AsSpan(0, 2), System.Globalization.NumberStyles.HexNumber),
                byte.Parse(s.AsSpan(2, 2), System.Globalization.NumberStyles.HexNumber),
                byte.Parse(s.AsSpan(4, 2), System.Globalization.NumberStyles.HexNumber),
                byte.Parse(s.AsSpan(6, 2), System.Globalization.NumberStyles.HexNumber));
    }
}
