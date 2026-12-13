using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using VideoPiper.Services;

namespace VideoPiper.Shared;

/// <summary>
/// Shared theme/window plumbing for both apps (advanced + simple): the Studio Black
/// ThemeDictionaries, theme application, UI-thread marshaling and window-size
/// remember/restore. Compiled into each app via <c>VideoPiper.Shared.targets</c>, so
/// the ~150 lines of theme setup live in ONE place instead of being duplicated per
/// app. Namespaces of the moved code are unchanged (VideoPiper / VideoPiper.Services),
/// so existing callers keep working.
/// </summary>
public static class SharedThemeHelper
{
    /// <summary>
    /// Builds the app's Light/Dark ThemeDictionaries (the Vp* token overrides) onto
    /// <paramref name="resources"/>. Call once from <c>App.OnLaunched</c> before any
    /// UI is created: the app's ThemeDictionaries are consulted first by the
    /// ThemeResource resolver, so every Vp* token resolves to the intended color for
    /// the current theme.
    /// </summary>
    public static void ConfigureThemeDictionaries(ResourceDictionary resources)
    {
        // In this Uno/WinAppSDK theme build, the Light entry of XamlControlsResources for
        // "ApplicationPageBackgroundThemeBrush" resolves to the dark value, so the page
        // background stays dark in light mode. The app's own ThemeDictionaries are consulted
        // first by the ThemeResource resolver, so an app-owned token always resolves to the
        // intended color for the current theme.
        var lightVp = VpColors.LightTheme;
        resources.ThemeDictionaries["Light"] = new ResourceDictionary
        {
            // This Uno/WinAppSDK build's Light entries for the text fills resolve to the
            // dark values (white text), leaving secondary/tertiary text unreadable in light
            // mode (measured ~1.0:1). The app's ThemeDictionaries are consulted first by the
            // ThemeResource resolver, so restore the standard WinUI light values here.
            // Secondary: 62% black -> ~6.0:1 on the white cards (AA + AAA).
            ["TextFillColorSecondaryBrush"] = new SolidColorBrush(Windows.UI.Color.FromArgb(0x9E, 0, 0, 0)),
            // Tertiary: 36% black -> decorative glyphs only (2.8:1, never readable text).
            ["TextFillColorTertiaryBrush"] = new SolidColorBrush(Windows.UI.Color.FromArgb(0x5C, 0, 0, 0)),
            ["VpPageBackgroundBrush"] = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 0xF3, 0xF3, 0xF3)),
            // Light-theme solid state colors (VpColors single source): AA-passing on
            // white cards AND on their own 13% tinted state cards (5.79:1 / 5.60:1 / 5.17:1).
            ["VpSuccessBrush"] = lightVp.Success,
            ["VpWarningBrush"] = lightVp.Warning,
            ["VpErrorBrush"] = lightVp.Error,
            ["VpSuccessBgBrush"] = lightVp.SuccessBg,
            ["VpSuccessBorderBrush"] = lightVp.SuccessBorder,
            ["VpWarningBgBrush"] = lightVp.WarningBg,
            ["VpWarningBorderBrush"] = lightVp.WarningBorder,
            ["VpErrorBgBrush"] = lightVp.ErrorBg,
            ["VpErrorBorderBrush"] = lightVp.ErrorBorder,
            // Studio Black light palette (surface ramp + accent + text).
            ["VpAccentBrush"] = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 0x00, 0x67, 0xC0)),
            ["VpAccentHoverBrush"] = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 0x1A, 0x78, 0xCF)),
            ["VpAccentBgBrush"] = new SolidColorBrush(Windows.UI.Color.FromArgb(34, 0x00, 0x67, 0xC0)),
            ["VpAccentBorderBrush"] = new SolidColorBrush(Windows.UI.Color.FromArgb(102, 0x00, 0x67, 0xC0)),
            ["VpAccentFgBrush"] = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 0xFF, 0xFF, 0xFF)),
            ["VpBgBrush"] = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 0xF5, 0xF6, 0xF8)),
            ["VpSurfaceBrush"] = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 0xFF, 0xFF, 0xFF)),
            ["VpSurfaceAltBrush"] = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 0xEE, 0xF1, 0xF5)),
            ["VpSurfaceStrokeBrush"] = new SolidColorBrush(Windows.UI.Color.FromArgb(26, 0, 0, 0)),
            ["VpTextBrush"] = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 0x17, 0x18, 0x1C)),
            ["VpTextSecondaryBrush"] = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 0x5A, 0x61, 0x70)),
        };

        var darkVp = VpColors.DarkThemeError;
        resources.ThemeDictionaries["Dark"] = new ResourceDictionary
        {
            ["VpPageBackgroundBrush"] = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 0x20, 0x20, 0x20)),
            // Dark-theme red (VpColors single source): AA-passing even on its own 13% tinted error card
            // (#2C2C2C card + 34% tint -> 5.57:1 with #FCA5A5; #F87171 only reaches 4.15:1).
            ["VpErrorBrush"] = darkVp.Error,
            ["VpErrorBgBrush"] = darkVp.ErrorBg,
            ["VpErrorBorderBrush"] = darkVp.ErrorBorder,
            // Studio Black dark palette (surface ramp + accent + text).
            ["VpAccentBrush"] = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 0x5C, 0xC8, 0xFF)),
            ["VpAccentHoverBrush"] = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 0x8A, 0xD4, 0xFF)),
            ["VpAccentBgBrush"] = new SolidColorBrush(Windows.UI.Color.FromArgb(34, 0x5C, 0xC8, 0xFF)),
            ["VpAccentBorderBrush"] = new SolidColorBrush(Windows.UI.Color.FromArgb(102, 0x5C, 0xC8, 0xFF)),
            ["VpBgBrush"] = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 0x0B, 0x0D, 0x12)),
            ["VpAccentFgBrush"] = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 0x0B, 0x0D, 0x12)),
            ["VpSurfaceBrush"] = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 0x14, 0x17, 0x1F)),
            ["VpSurfaceAltBrush"] = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 0x1B, 0x1F, 0x2A)),
            ["VpSurfaceStrokeBrush"] = new SolidColorBrush(Windows.UI.Color.FromArgb(36, 255, 255, 255)),
            ["VpTextBrush"] = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 0xF2, 0xF4, 0xF8)),
            ["VpTextSecondaryBrush"] = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 0x9A, 0xA3, 0xB2)),
        };
    }

    /// <summary>Applies the dark/light theme to the window (and its framed page).</summary>
    public static void ApplyTheme(Window? window, bool isDark)
    {
        var theme = isDark ? ElementTheme.Dark : ElementTheme.Light;
        if (window?.Content is FrameworkElement root)
        {
            root.RequestedTheme = theme;
            if (root is Frame { Content: FrameworkElement page })
            {
                page.RequestedTheme = theme;
            }
        }
    }

    /// <summary>
    /// Marshals an action to the UI thread (dispatcher queue when available, inline
    /// otherwise). Shared by both apps so worker-thread model/VM mutations never raise
    /// PropertyChanged off the UI thread (the 0xC000027B stowed-exception recipe).
    /// </summary>
    public static void PostToUiThread(Window? window, Action action)
    {
        if (window?.DispatcherQueue is { } queue)
        {
            if (queue.HasThreadAccess)
            {
                action();
            }
            else
            {
                queue.TryEnqueue(() => action());
            }
        }
        else
        {
            action();
        }
    }

    /// <summary>
    /// Restores the app's remembered window size at launch and persists it on close.
    /// <paramref name="isSimple"/> selects the per-app size keys (spec §6): the simple
    /// app (default 600x640) and the advanced app (default 1060x740) never fight over
    /// one pair. Windows-only (AppWindow is WinAppSDK-only); no-op elsewhere.
    /// </summary>
    public static void ConfigureWindowSize(Window window, bool isSimple, int defaultW, int defaultH)
    {
#if WINDOWS
        var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(window);
        if (hwnd == IntPtr.Zero)
        {
            return;
        }

        var windowId = Microsoft.UI.Win32Interop.GetWindowIdFromWindow(hwnd);
        var appWindow = Microsoft.UI.Windowing.AppWindow.GetFromWindowId(windowId);
        if (appWindow is null)
        {
            return;
        }

        var savedSize = PreferencesService.GetWindowSize(isSimple);
        appWindow.Resize(savedSize is { } s
            ? new Windows.Graphics.SizeInt32(s.Width, s.Height)
            : new Windows.Graphics.SizeInt32(defaultW, defaultH));

        // Persist the size the moment the window is about to close.
        appWindow.Closing += (_, _) =>
        {
            var size = appWindow.Size;
            if (size.Width > 0 && size.Height > 0)
            {
                PreferencesService.SetWindowSize(isSimple, size.Width, size.Height);
            }
        };
#endif
    }
}