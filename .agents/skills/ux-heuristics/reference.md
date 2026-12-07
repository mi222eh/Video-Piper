# UX Heuristics — Reference Digests

Deep material behind `.agents/skills/ux-heuristics/SKILL.md`. Read SKILL.md
first; this file is the lookup table, not the intro.

## Nielsen's 10 — one line each, mapped to Video Piper

1. **Visibility of system status** — queue/download state must be visible at all
   times: progress %, "N i kön" position, per-item log. A frozen bar reads as a
   frozen app.
2. **Match between system and real world** — Swedish user words ("Ladda ner",
   "Bränn CD", "Klart"), never architecture words ("Hämta resurs", "Jobbarkiv").
3. **User control and freedom** — every job cancellable (Avbryt), every failure
   retryable (Försök igen), every clear scoped ("Rensa väntande" ≠ "Rensa klara").
4. **Consistency and standards** — same action = same word + glyph + color +
   placement everywhere; same concept (MP3/MP4) in one place per context; follow
   platform conventions (ContentDialog for confirmation, real Buttons).
5. **Error prevention** — confirm deletes with the named consequence; disable
   impossible actions *with a reason text* ("Den här videon finns redan i
   biblioteket."), never a silent no-op.
6. **Recognition rather than recall** — rows carry enough context (title,
   channel, duration, format chip) to act without opening; omnibox matches
   surface inline.
7. **Flexibility and efficiency of use** — accelerators (Ctrl+Q queue, Ctrl+,
   settings), keyboard-first operation, power paths (URL paste → one-click
   download) alongside the guided flow.
8. **Aesthetic and minimalist design** — one accent button per view; no
   always-on chrome for state that isn't active; overlays only on request.
9. **Help users recognize, diagnose, and recover from errors** — Swedish,
   specific, non-blaming error copy with a next step, via `UiErrors.FromException`
   — never raw `ex.Message`.
10. **Help and documentation** — tooltips + accessible names on every
    icon-only control; the app is self-explanatory without a manual (tooltips on
    the nav rail, format toggle, transport icons).

## Gestalt principles — what they buy you in a layout

- **Proximity**: items near each other read as related. Actions belong next to
  their target (list actions by the list, CTA next to its progress) — not in a
  far-away toolbar.
- **Common region**: things inside one card/section read as one group. Parallel
  rows of similar content need a shared region, not just whitespace.
- **Figure/ground**: one element must be the figure; everything else is ground.
  An empty 360 px column is ground stealing the figure's place.
- **Similarity**: same-looking things = same function. Different control types
  for the same concept (ToggleSwitch vs chips for MP3/MP4) breaks this.

## Visual hierarchy tools (rank in this order)

1. **Size** — dominant element biggest: view title 16–20, row title 13–14,
   metadata 12, timestamps 10–11.
2. **Weight** — SemiBold headings, Medium sub-headings, regular body.
3. **Color** — accent only for the primary action; secondary text via
   `TextFillColorSecondaryBrush`; never accent for decoration.
4. **Position** — top-left first; primary CTA at the end of the reading flow.
5. **Space** — proximity beats lines; a divider per group max, not per row.

## Spacing & type systems (measured in the 2026-12 audit)

- **Measured state (before):** `Spacing(6)` ×42, `(8)` ×21, `(4)` ×20, `(10)` ×12,
  `(2)` ×8, `(3)` ×5, `(12)` ×5; RowSpacing included a magic `14`. FontSize:
  **12 distinct sizes** (10/11/12/13/14/15/16/18/20/28/32/44), `FontSize(12)` ×102.
- **Target:** 4/8 grid — spacing values from {4, 8, 12, 16, 24}; type scale of
  **6 sizes** {11, 12, 14, 16, 20, 28} + the 44 px empty-state glyph. Anything
  off-grid (3, 5, 6, 7, 10, 13, 15, 18) is a migration candidate, per view, in
  small passes.
- **Target sizes:** the app's own ladder is 32 / 40 / 48 (commented `#54` in
  code). Off-ladder MinHeights are bugs, not styles: 28 px mapp-chips at
  `MainPage.cs:1585,1593,1602`, 36 px rows at `:1474,1643`.

## Color semantics

- **One accent + neutrals + state tokens.** Accent (`AccentFillColorDefaultBrush`
  / `#5CC8FF` in dark) for the primary action only; structural colors from WinUI
  theme resources; state from the `Vp*` tokens only (`VpSuccessColor #22C55E`,
  `VpWarningColor #EAB308`, `VpErrorColor #EF4444`, each with `Bg` 13% /
  `Border` 40% variants — full table in the designer skill).
- **Single source:** never `ColorHelper.FromArgb` for a state or accent color —
  the audit found hardcoded `FromArgb(34, 92, 200, 255)` at
  `MainPage.cs:1479,2979` and `Colors.White` glyphs at `:2595,3034,3186,3934`.
- **Measured dark-theme contrast (2026-12, WCAG 2.x):** secondary text on bg
  7.64:1 ✅, accent on bg 10.33:1 ✅, success/warning 8.53/10.13:1 ✅, error
  5.16:1 ✅ — the palette is fine; **white glyph on accent = 1.88:1 ❌** (needs
  ≥3:1 for UI). The problem was never the palette — it's layout, hierarchy,
  density.

## WCAG 2.1 basics that apply here

- **1.4.3 Contrast (min):** 4.5:1 body text, 3:1 large text (≥18.66 px bold /
  24 px) and UI components/graphic objects.
- **1.4.5 Image of text:** no text-as-image; 10 px labels are a size failure
  even when contrast passes.
- **1.1.1 / 4.1.2:** every non-text control has a text alternative —
  `AutomationProperties.Name` on icon-only buttons (tooltip alone is invisible
  to Narrator).
- **2.5.8 Target size (min):** ≥24 px CSS / ≥32 px physical pointer target;
  this app's floor is 32 (40 primary).
- **1.4.11 Non-text contrast** is the 3:1 rule that caught the play glyph.

### Contrast computation (verified — reproduces every audit figure above)

```python
def luminance(hexcolor):  # WCAG 2.x relative luminance
    h = hexcolor.lstrip('#')
    c = [int(h[i:i+2], 16) / 255 for i in (0, 2, 4)]
    f = lambda v: v / 12.92 if v <= 0.03928 else ((v + 0.055) / 1.055) ** 2.4
    r, g, b = (f(v) for v in c)
    return 0.2126 * r + 0.7152 * g + 0.0722 * b

def contrast(fg, bg):
    a, b = luminance(fg), luminance(bg)
    hi, lo = max(a, b), min(a, b)
    return (hi + 0.05) / (lo + 0.05)

contrast("#FFFFFF", "#5CC8FF")  # 1.88 — white on accent: FAILS 3:1
contrast("#9AA3B2", "#0B0D12")  # 7.64 — secondary text on bg: passes 4.5:1
```

## Fluent 2 / WinUI 3 — use the control, don't hand-build

The audit's finding #5: **zero** InfoBar / NavigationView / Transition /
ConnectedAnimation usage in the whole app — everything is hand-built
Border/StackPanel. Prefer the platform control when one exists:

| Need | Use | Not |
|---|---|---|
| Transient status message (queue, error, update) | `InfoBar` (severity + close) | always-on Border card |
| Modal decision / destructive confirm | `ContentDialog` (`ConfirmDeleteAsync` pattern) | custom overlay |
| Top-level navigation | the existing 56 px nav rail is fine (AccessKeys + accent bar); a NavigationView rebuild was *rejected* as L-risk with no win | — |
| Settings with many sections | settings-page pattern with sections | 5 cards in one scroll |
| Row context actions | `MenuFlyout` (⋯ per row) | 6-button block in a far panel |
| Progress | thin `ProgressBar` + `ProgressRing` | fake bars / silent gaps |

Uno caveat: `TabView<T>` generics, `TabView.Items`, and
`RelativeSource AncestorType=…` are rejected; `ToolTipService` lives in
`Microsoft.UI.Xaml.Controls` (not Primitives). Check the designer skill's Uno
gotchas before reaching for a control.

## Media-app patterns — what transfers, what doesn't

**Worth copying:**
- **Spotify bottom player bar** — persistent, minimal transport at the bottom;
  browse stays full-width; theater = expand. (The audit's #1 recommendation.)
- **YouTube tile browse** — thumbnail-first collection grid; 4–6 tiles per row
  beats one row per item for scanability; title truncates with ellipsis, never
  wraps into overflow.
- **Jellyfin metadata presentation** — title + channel/artist + duration as
  lower-emphasis secondary line; badges (offline, kind) as small chips.

**Doesn't transfer to desktop WinUI:** mobile bottom nav bars, swipe gestures,
infinite scroll (desktop wants explicit paging/filters), touch-only target
sizes, and Acrylic/Mica (unverifiable in this build's capture path — rejected
from the top-20 for that reason). The custom nav rail stays; only its 10 px
labels were the problem.

## Audit procedure (full)

Run from the repo root. All recipes were used in the 2026-12 audit.

**1. Magic-number census (spacing / targets / type).**

```bash
rg --no-line-number -o "\.Spacing\(\d+" video-piper/VideoPiper/MainPage.cs | sort | uniq -c | sort -rn
rg --no-line-number -o "\.(Row|Column)Spacing\(\d+" video-piper/VideoPiper/MainPage.cs | sort | uniq -c
rg -n "MinHeight\(\d+\)" video-piper/VideoPiper/MainPage.cs | rg -v "MinHeight\((32|40|48)\)"
rg --no-line-number -o "FontSize\(\d+" video-piper/VideoPiper/MainPage.cs | sort | uniq -c | sort -rn
```

The first recipe counts plain `.Spacing` only (Row/ColumnSpacing are separate);
the MinHeight recipe also flags the 180 px player surface — a surface, not a
target. The audit found 12 FontSizes and spacing {2,3,4,5,6,8,10,12,14} in use.

**2. Hardcoded colors vs Vp* brushes / theme resources.**

```bash
rg -n "Colors\.(White|Black|Gray|Red|Green|Blue)" video-piper/VideoPiper/
rg -n "ColorHelper\.FromArgb" video-piper/VideoPiper/
```

`Colors.Black` on the video surface is fine (video is always black); anything
else is a finding. Check the fallback arguments of `BrushFromResource` too —
a light fallback in a dark theme is a latent bug.

**3. Icon buttons missing automation names.** Grep the icon-button constructions
(`FontIcon` / glyph-only `Button`s; the `WithTip` helper at
`MainPage.cs:511-516` sets Name already) and audit that every icon-only button
routes through it; then confirm in a live UIA dump — any `Button` with an empty
Name is a finding (the baseline MANIFEST found all section chips + transport
icons unnamed).

**4. Contrast.** Pair every new fg/bg with the Python snippet above; threshold
4.5:1 text, 3:1 UI/glyph-on-color.

**5. Live UIA review** via the qa-agent harness
(`.agents/skills/qa-agent/tools/`): `run-e2e.ps1 -Action dump` for the tree,
`-Action region` for zoomed captures. Remember UIA mangles Swedish
(ö→`, å→„, ä→†) — match with wildcards, never literals.

**6. Before/after screenshots.** Capture every touched view at 1600×900 and
900×600 before and after (qa-agent `launch-once.ps1`, `run-e2e.ps1 -Action shot`,
`resize.ps1`); the overflow scan (`overflow-scan2.ps1`) is mandatory at both —
the 900×600 pass is where the audit's text-soup (B10) showed.

## Pointers

- `.local/ux-research.md` — full audit: per-view file:line evidence + ranked
  top-20 change list. **Gitignored / per-machine** — don't depend on it.
- `.local/ux-baseline/` — before-state shots + `MANIFEST.md` (same caveat).
- `../designer/SKILL.md` — tokens/radii/C# Markup patterns; `../qa-agent/SKILL.md`
  + `tools/` — the E2E harness referenced above.
