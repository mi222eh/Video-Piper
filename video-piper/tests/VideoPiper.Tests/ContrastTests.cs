using VideoPiper.Services;

namespace VideoPiper.Tests;

/// <summary>
/// Anchors the WCAG math against published reference values, then verifies that
/// the theme pairs the app actually renders meet the thresholds the a11y pass
/// promises (#53: normal text >= 4.5:1 = AA in both themes).
/// </summary>
[TestClass]
public class ContrastTests
{
    // --- WCAG reference values (the spec's own worked examples) ---

    [TestMethod]
    public void Ratio_BlackOnWhite_Is21()
    {
        Assert.AreEqual(21.0, Contrast.Ratio(0, 0, 0, 255, 255, 255), 0.01);
    }

    [TestMethod]
    public void Ratio_SameColor_Is1()
    {
        Assert.AreEqual(1.0, Contrast.Ratio(200, 100, 50, 200, 100, 50), 0.001);
    }

    [TestMethod]
    public void Ratio_KnownGreyOnWhite_MatchesSpec()
    {
        // #767676 on white is the classic AA boundary (4.54:1); #777777 just misses (4.48:1).
        Assert.IsTrue(Contrast.Ratio(0x76, 0x76, 0x76, 255, 255, 255) >= 4.5);
        Assert.IsTrue(Contrast.Ratio(0x77, 0x77, 0x77, 255, 255, 255) < 4.5);
    }

    [TestMethod]
    public void Ratio_IsSymmetric()
    {
        var a = Contrast.Ratio(10, 20, 30, 200, 210, 220);
        var b = Contrast.Ratio(200, 210, 220, 10, 20, 30);
        Assert.AreEqual(a, b, 0.001);
    }

    // --- Compositing ---

    [TestMethod]
    public void Composite_OpaqueForeground_ReplacesBackground()
    {
        var (r, g, b) = Contrast.Composite(255, 10, 20, 30, 200, 210, 220);
        Assert.AreEqual((10, 20, 30), (r, g, b));
    }

    [TestMethod]
    public void Composite_HalfBlackOverWhite_IsMidGrey()
    {
        var (r, g, b) = Contrast.Composite(128, 0, 0, 0, 255, 255, 255);
        Assert.AreEqual(127, r, 1);
        Assert.AreEqual(127, g, 1);
        Assert.AreEqual(127, b, 1);
    }

    [TestMethod]
    public void Composite_FullyTransparent_KeepsBackground()
    {
        var (r, g, b) = Contrast.Composite(0, 10, 20, 30, 200, 210, 220);
        Assert.AreEqual((200, 210, 220), (r, g, b));
    }

    [TestMethod]
    public void ParseArgb_HandlesAllForms()
    {
        Assert.AreEqual((0xFF, 0x11, 0x22, 0x33), Contrast.ParseArgb("#112233"));
        Assert.AreEqual((0x80, 0x11, 0x22, 0x33), Contrast.ParseArgb("#80112233"));
        Assert.AreEqual((0xFF, 0x11, 0x22, 0x33), Contrast.ParseArgb("112233"));
        Assert.ThrowsException<ArgumentException>(() => Contrast.ParseArgb("#12"));
    }

    // --- The pairs the app renders ---
    //
    // Colors below are the resolved theme values measured from the running app
    // (UiTreeProbe dump, light + dark). The text brushes are semi-transparent,
    // so the effective color is composited over the surface it sits on.
    //
    // Light theme surfaces: page #F3F3F3 (VpPageBackgroundBrush),
    //   cards #FFFFFF (CardBackgroundFillColorDefault).
    // Dark theme surfaces: page #202020, cards #2C2C2C.

    [TestMethod]
    public void LightTheme_PrimaryTextOnCard_PassesAA()
    {
        var (a, fg, g, b) = Contrast.ParseArgb("E4000000"); // TextFillColorPrimaryBrush
        var (bgR, bgG, bgB) = (255, 255, 255);
        var (r, gg, bb) = Contrast.Composite(a, fg, g, b, bgR, bgG, bgB);
        Assert.IsTrue(Contrast.Ratio(r, gg, bb, bgR, bgG, bgB) >= 4.5);
    }

    [TestMethod]
    public void LightTheme_SecondaryTextOnCard_PassesAA()
    {
        var (a, fg, g, b) = Contrast.ParseArgb("9E000000"); // TextFillColorSecondaryBrush
        var (bgR, bgG, bgB) = (255, 255, 255);
        var (r, gg, bb) = Contrast.Composite(a, fg, g, b, bgR, bgG, bgB);
        Assert.IsTrue(Contrast.Ratio(r, gg, bb, bgR, bgG, bgB) >= 4.5);
    }

    [TestMethod]
    public void LightTheme_TertiaryTextOnCard_FailsAA()
    {
        // Regression guard: tertiary text is NOT acceptable for readable content in
        // the light theme — this is exactly what #53 removes from text surfaces.
        var (a, fg, g, b) = Contrast.ParseArgb("5C000000"); // TextFillColorTertiaryBrush
        var (bgR, bgG, bgB) = (255, 255, 255);
        var (r, gg, bb) = Contrast.Composite(a, fg, g, b, bgR, bgG, bgB);
        Assert.IsTrue(Contrast.Ratio(r, gg, bb, bgR, bgG, bgB) < 4.5);
    }

    [TestMethod]
    public void DarkTheme_SecondaryTextOnCard_PassesAA()
    {
        var (a, fg, g, b) = Contrast.ParseArgb("CCFFFFFF"); // TextFillColorSecondaryBrush (dark)
        var (bgR, bgG, bgB) = (0x2C, 0x2C, 0x2C);
        var (r, gg, bb) = Contrast.Composite(a, fg, g, b, bgR, bgG, bgB);
        Assert.IsTrue(Contrast.Ratio(r, gg, bb, bgR, bgG, bgB) >= 4.5);
    }

    [TestMethod]
    public void DarkTheme_ErrorBrushOnErrorCard_PassesAA()
    {
        // VpErrorBrush (dark #FCA5A5) over its own 13% bg on the #2C2C2C card:
        // 5.57:1 (the previous #F87171 only reached 4.15:1 — below the AA floor).
        var (bgR, bgG, bgB) = (0x2C, 0x2C, 0x2C);
        var card = Contrast.Composite(34, 0xFC, 0xA5, 0xA5, bgR, bgG, bgB);
        var (r, gg, bb) = Contrast.Composite(255, 0xFC, 0xA5, 0xA5, card.Item1, card.Item2, card.Item3);
        Assert.IsTrue(Contrast.Ratio(r, gg, bb, card.Item1, card.Item2, card.Item3) >= 4.5);
    }

    // --- The remaining state-text pairs (state color on its own 13% tinted card) ---
    // The worst case for a state surface is its own tint: Vp*Brush text over
    // Vp*BgBrush (34 alpha) on the card surface. All six pairs must pass AA.

    private static double StateOnTintedCard(int fgR, int fgG, int fgB, int cardR, int cardG, int cardB)
    {
        var card = Contrast.Composite(34, fgR, fgG, fgB, cardR, cardG, cardB);
        var fg = Contrast.Composite(255, fgR, fgG, fgB, card.Item1, card.Item2, card.Item3);
        return Contrast.Ratio(fg.Item1, fg.Item2, fg.Item3, card.Item1, card.Item2, card.Item3);
    }

    [TestMethod]
    public void LightTheme_SuccessTextOnSuccessCard_PassesAA()
    {
        // #166534 (green-800) — the previous #15803D (green-700) only reached 4.19:1.
        Assert.IsTrue(StateOnTintedCard(0x16, 0x65, 0x34, 255, 255, 255) >= 4.5);
    }

    [TestMethod]
    public void LightTheme_WarningTextOnWarningCard_PassesAA()
    {
        // #854D0E (amber-800) — the previous #A16207 (amber-700) only reached 4.13:1.
        Assert.IsTrue(StateOnTintedCard(0x85, 0x4D, 0x0E, 255, 255, 255) >= 4.5);
    }

    [TestMethod]
    public void LightTheme_ErrorTextOnErrorCard_PassesAA()
    {
        // #B91C1C (red-700): 5.17:1 on its tinted white card.
        Assert.IsTrue(StateOnTintedCard(0xB9, 0x1C, 0x1C, 255, 255, 255) >= 4.5);
    }

    [TestMethod]
    public void DarkTheme_SuccessTextOnSuccessCard_PassesAA()
    {
        // #22C55E (App.xaml global, no dark override): 4.89:1 on its tinted dark card.
        Assert.IsTrue(StateOnTintedCard(0x22, 0xC5, 0x5E, 0x2C, 0x2C, 0x2C) >= 4.5);
    }

    [TestMethod]
    public void DarkTheme_WarningTextOnWarningCard_PassesAA()
    {
        // #EAB308 (App.xaml global, no dark override): 5.55:1 on its tinted dark card.
        Assert.IsTrue(StateOnTintedCard(0xEA, 0xB3, 0x08, 0x2C, 0x2C, 0x2C) >= 4.5);
    }
}
