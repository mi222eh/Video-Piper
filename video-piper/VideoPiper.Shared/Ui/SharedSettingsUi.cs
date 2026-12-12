using Microsoft.UI;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using VideoPiper.ViewModels;

// WinUI 3 keeps the live-region enum in the Automation.Peers namespace (not LiveSettingState).
using AutomationLiveSetting = Microsoft.UI.Xaml.Automation.Peers.AutomationLiveSetting;

namespace VideoPiper.Shared;

/// <summary>
/// Shared settings-page building blocks (Studio Black cards) for both apps: the tool
/// cards, the app-update card, the update banner, the setting row and the runtime
/// brush/tooltip helpers. Compiled into each app via <c>VideoPiper.Shared.targets</c>
/// so both Settings views reuse the exact same cards. All builders take the view model
/// (or plain values) as parameters — no app-instance state is captured here.
/// </summary>
public static class SharedSettingsUi
{
    /// <summary>Attaches a tooltip. Icon-only controls must explain themselves on hover.</summary>
    public static T WithTip<T>(T element, string text) where T : DependencyObject
    {
        ToolTipService.SetToolTip(element, new ToolTip { Content = text });
        AutomationProperties.SetName(element, text);
        return element;
    }

    /// <summary>Runtime theme-resource lookup for use inside .Convert lambdas (returns a real Brush).</summary>
    public static Brush BrushFromResource(string key, Brush fallback)
    {
        try
        {
            if (Application.Current?.Resources is { } res && res[key] is Brush b)
            {
                return b;
            }
        }
        catch
        {
            // Fall through to fallback.
        }
        return fallback;
    }

    /// <summary>One settings row: label on the left, control right-aligned — the standard
    /// app-settings layout at full card width (the old narrow right column clipped controls).</summary>
    public static Grid BuildSettingRow(string label, FrameworkElement control)
    {
        return new Grid()
            .ColumnDefinitions(
                new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) },
                new ColumnDefinition { Width = GridLength.Auto }
            )
            .ColumnSpacing(12)
            .Children(
                new TextBlock()
                    .Text(label)
                    .FontSize(14)
                    .VerticalAlignment(VerticalAlignment.Center),
                control
                    .HorizontalAlignment(HorizontalAlignment.Right)
                    .VerticalAlignment(VerticalAlignment.Center)
            );
    }

    /// <summary>One settings card for a single tool (yt-dlp or ffmpeg).</summary>
    public static Border BuildToolCard(ToolSettingsModel tool)
    {
        var statusText = new TextBlock()
            .Text(x => x.Binding(() => tool.StatusText))
            .FontSize(12)
            .TextWrapping(TextWrapping.Wrap)
            .Foreground(x => x.Binding(() => tool.StatusText).Convert(s =>
                string.IsNullOrEmpty(s)
                    ? BrushFromResource("VpTextSecondaryBrush", VpColors.SecondaryFallback)
                    : s.Contains("misslyckades")
                        ? BrushFromResource("VpErrorBrush", VpColors.Base("error").Solid)
                        : s.StartsWith("Ny version tillgänglig", StringComparison.Ordinal)
                            ? BrushFromResource("VpWarningBrush", VpColors.Base("warning").Solid)
                            : BrushFromResource("VpTextSecondaryBrush", VpColors.SecondaryFallback)))
            .Visibility(x => x.Binding(() => tool.StatusText).Convert(s => string.IsNullOrEmpty(s) ? Visibility.Collapsed : Visibility.Visible));
        AutomationProperties.SetLiveSetting(statusText, AutomationLiveSetting.Assertive);

        return new Border()
            .DataContext(tool)
            .CornerRadius(new CornerRadius(10))
            .Padding(new Thickness(12, 10, 12, 10))
            .Background(ThemeResource.Get<Brush>("VpSurfaceBrush"))
            .BorderBrush(ThemeResource.Get<Brush>("VpSurfaceStrokeBrush"))
            .BorderThickness(new Thickness(1))
            .Child(
                new Grid()
                    .ColumnDefinitions(
                        new ColumnDefinition { Width = GridLength.Auto },
                        new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) },
                        new ColumnDefinition { Width = GridLength.Auto }
                    )
                    .ColumnSpacing(12)
                    .Children(
                        new Border()
                            .Grid(column: 0)
                            .Width(36)
                            .Height(36)
                            .CornerRadius(new CornerRadius(8))
                            .Background(ThemeResource.Get<Brush>("VpSurfaceAltBrush"))
                            .BorderBrush(ThemeResource.Get<Brush>("VpSurfaceStrokeBrush"))
                            .BorderThickness(new Thickness(1))
                            .Child(
                                new FontIcon()
                                    .Glyph(tool.Glyph)
                                    .FontSize(16)
                                    .Foreground(ThemeResource.Get<Brush>("VpAccentBrush"))
                                    .HorizontalAlignment(HorizontalAlignment.Center)
                                    .VerticalAlignment(VerticalAlignment.Center)
                            ),
                        new StackPanel()
                            .Grid(column: 1)
                            .VerticalAlignment(VerticalAlignment.Center)
                            .Spacing(4)
                            .Children(
                                new TextBlock()
                                    .Text(x => x.Binding(() => tool.Title))
                                    .FontSize(14)
                                    .FontWeight(FontWeights.SemiBold),
                                new TextBlock()
                                    .Text(x => x.Binding(() => tool.InstalledText))
                                    .FontSize(12)
                                    .Foreground(ThemeResource.Get<Brush>("VpTextSecondaryBrush")),
                                // State-colored status line: errors red, an available update
                                // amber, everything else neutral secondary. Assertive live
                                // region (#55): a failed check or an available update should
                                // be announced immediately.
                                statusText
                            ),
                        new StackPanel()
                            .Grid(column: 2)
                            .VerticalAlignment(VerticalAlignment.Center)
                            .Spacing(8)
                            .Children(
                                // Contextual action: only shown when there is something to
                                // update/fetch — a disabled "Senaste" status button was
                                // replaced by the state-colored status line above.
                                new Button()
                                    .MinHeight(32) // target size: compact tier (a11y #54)
                                    .Padding(new Thickness(10, 6, 10, 6))
                                    .CornerRadius(new CornerRadius(6))
                                    .Visibility(x => x.Binding(() => tool.HasUpdate).Convert(b => b ? Visibility.Visible : Visibility.Collapsed))
                                    .Command(x => x.Binding(() => tool.UpdateCommand))
                                    .IsEnabled(x => x.Binding(() => tool.CanUpdate))
                                    .Content(
                                        new TextBlock()
                                            .Text(x => x.Binding(() => tool.InstalledVersion).Convert(v => v is null ? "Hämta" : "Uppdatera"))
                                            .FontSize(14)
                                            .FontWeight(FontWeights.SemiBold)
                                    ),
                                new Button()
                                    .MinHeight(32) // target size: compact tier (a11y #54)
                                    .Padding(new Thickness(10, 6, 10, 6))
                                    .CornerRadius(new CornerRadius(6))
                                    .Command(x => x.Binding(() => tool.CheckCommand))
                                    .IsEnabled(x => x.Binding(() => tool.Busy).Convert(b => !b))
                                    .Content(
                                        new StackPanel()
                                            .Orientation(Orientation.Horizontal)
                                            .Spacing(8)
                                            .Children(
                                                new ProgressRing()
                                                    .Width(14)
                                                    .Height(14)
                                                    .IsActive(x => x.Binding(() => tool.Busy))
                                                    .Visibility(x => x.Binding(() => tool.Busy).Convert(b => b ? Visibility.Visible : Visibility.Collapsed)),
                                                new TextBlock()
                                                    .Text(x => x.Binding(() => tool.Busy).Convert(b => b ? "Hämtar..." : "Kontrollera uppdatering"))
                                                    .FontSize(14)
                                            )
                                    )
                            )
                    )
            );
    }

    /// <summary>
    /// Settings card for the app itself: installed version, "Leta efter uppdateringar"
    /// (check) button, and an "Uppdatera nu" (apply) button that only appears after a
    /// newer version was found. The check is never forced — the user decides.
    /// </summary>
    public static Border BuildAppUpdateCard(SettingsViewModel vm)
    {
        var statusText = new TextBlock()
            .Text(x => x.Binding(() => vm.AppCheckStatus))
            .FontSize(12)
            .TextWrapping(TextWrapping.Wrap)
            .Foreground(x => x.Binding(() => vm.AppCheckStatus).Convert(s =>
                string.IsNullOrEmpty(s)
                    ? BrushFromResource("VpTextSecondaryBrush", VpColors.SecondaryFallback)
                    : s.Contains("misslyckades")
                        ? BrushFromResource("VpErrorBrush", VpColors.Base("error").Solid)
                        : BrushFromResource("VpTextSecondaryBrush", VpColors.SecondaryFallback)))
            .Visibility(x => x.Binding(() => vm.AppCheckStatus).Convert(s => string.IsNullOrEmpty(s) ? Visibility.Collapsed : Visibility.Visible));

        return new Border()
            .DataContext(vm)
            .CornerRadius(new CornerRadius(10))
            .Padding(new Thickness(12, 10, 12, 10))
            .Background(ThemeResource.Get<Brush>("VpSurfaceBrush"))
            .BorderBrush(ThemeResource.Get<Brush>("VpSurfaceStrokeBrush"))
            .BorderThickness(new Thickness(1))
            .Child(
                new Grid()
                    .ColumnDefinitions(
                        new ColumnDefinition { Width = GridLength.Auto },
                        new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) },
                        new ColumnDefinition { Width = GridLength.Auto }
                    )
                    .ColumnSpacing(12)
                    .Children(
                        new Border()
                            .Grid(column: 0)
                            .Width(36)
                            .Height(36)
                            .CornerRadius(new CornerRadius(8))
                            .Background(ThemeResource.Get<Brush>("VpSurfaceAltBrush"))
                            .BorderBrush(ThemeResource.Get<Brush>("VpSurfaceStrokeBrush"))
                            .BorderThickness(new Thickness(1))
                            .Child(
                                new FontIcon()
                                    .Glyph("\uE777")
                                    .FontSize(16)
                                    .Foreground(ThemeResource.Get<Brush>("VpAccentBrush"))
                                    .HorizontalAlignment(HorizontalAlignment.Center)
                                    .VerticalAlignment(VerticalAlignment.Center)
                            ),
                        new StackPanel()
                            .Grid(column: 1)
                            .VerticalAlignment(VerticalAlignment.Center)
                            .Spacing(4)
                            .Children(
                                new TextBlock()
                                    .Text("appen")
                                    .FontSize(14)
                                    .FontWeight(FontWeights.SemiBold),
                                new TextBlock()
                                    .Text(x => x.Binding(() => vm.AppInstalledText))
                                    .FontSize(12)
                                    .Foreground(ThemeResource.Get<Brush>("VpTextSecondaryBrush"))
                                    .Visibility(x => x.Binding(() => vm.AppInstalledText).Convert(s => string.IsNullOrEmpty(s) ? Visibility.Collapsed : Visibility.Visible)),
                                statusText
                            ),
                        new StackPanel()
                            .Grid(column: 2)
                            .VerticalAlignment(VerticalAlignment.Center)
                            .Spacing(8)
                            .Children(
                                // Explicit user action — shown only after a newer version was found.
                                new Button()
                                    .MinHeight(32)
                                    .Padding(new Thickness(10, 6, 10, 6))
                                    .CornerRadius(new CornerRadius(6))
                                    .Visibility(x => x.Binding(() => vm.AppHasUpdate).Convert(b => b ? Visibility.Visible : Visibility.Collapsed))
                                    .Command(x => x.Binding(() => vm.UpdateAppCommand))
                                    .Style(ThemeResource.Get<Style>("VpAccentButtonStyle"))
                                    .Content(
                                        new StackPanel()
                                            .Orientation(Orientation.Horizontal)
                                            .Spacing(8)
                                            .Children(
                                                new ProgressRing()
                                                    .Width(14)
                                                    .Height(14)
                                                    .IsActive(x => x.Binding(() => vm.AppBusy))
                                                    .Visibility(x => x.Binding(() => vm.AppBusy).Convert(b => b ? Visibility.Visible : Visibility.Collapsed)),
                                                new TextBlock()
                                                    .Text(x => x.Binding(() => vm.AppBusy).Convert(b => b ? "Uppdaterar..." : "Uppdatera nu"))
                                                    .FontSize(14)
                                                    .FontWeight(FontWeights.SemiBold)
                                            )
                                    ),
                                new Button()
                                    .MinHeight(32)
                                    .Padding(new Thickness(10, 6, 10, 6))
                                    .CornerRadius(new CornerRadius(6))
                                    .Command(x => x.Binding(() => vm.CheckAppCommand))
                                    .IsEnabled(x => x.Binding(() => vm.AppBusy).Convert(b => !b))
                                    .Content(
                                        new StackPanel()
                                            .Orientation(Orientation.Horizontal)
                                            .Spacing(8)
                                            .Children(
                                                new FontIcon().Glyph("\uE895").FontSize(12),
                                                new TextBlock()
                                                    .Text(x => x.Binding(() => vm.AppCheckText))
                                                    .FontSize(14)
                                            )
                                    )
                            )
                    )
            );
    }

    /// <summary>
    /// Builds the app-update banner (dismissible, non-modal) and returns it together
    /// with its sync hook: <paramref name="sync"/> mirrors the VM's state into the
    /// banner (call it whenever AppCheckStatus/AppBusy change). The dismiss action is
    /// supplied by the caller (<paramref name="onDismiss"/>) so the banner stays free
    /// of page-instance state.
    /// </summary>
    public static (Border Banner, Action Sync) BuildUpdateBanner(SettingsViewModel vm, Action onDismiss)
    {
        var status = new TextBlock()
            .Text(x => x.Binding(() => vm.AppCheckStatus))
            .FontSize(12)
            .TextWrapping(TextWrapping.Wrap)
            .Foreground(ThemeResource.Get<Brush>("VpTextSecondaryBrush"));

        var banner = new Border()
            .CornerRadius(new CornerRadius(10))
            .Padding(new Thickness(12, 10, 12, 10))
            .Background(ThemeResource.Get<Brush>("VpWarningBgBrush"))
            .BorderBrush(ThemeResource.Get<Brush>("VpWarningBorderBrush"))
            .BorderThickness(new Thickness(1))
            .Visibility(Visibility.Collapsed)
            .Child(
                new Grid()
                    .ColumnDefinitions(
                        new ColumnDefinition { Width = GridLength.Auto },
                        new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) },
                        new ColumnDefinition { Width = GridLength.Auto }
                    )
                    .ColumnSpacing(12)
                    .Children(
                        new Border()
                            .Grid(column: 0)
                            .Width(36)
                            .Height(36)
                            .CornerRadius(new CornerRadius(8))
                            .Background(ThemeResource.Get<Brush>("VpSurfaceAltBrush"))
                            .BorderBrush(ThemeResource.Get<Brush>("VpSurfaceStrokeBrush"))
                            .BorderThickness(new Thickness(1))
                            .Child(
                                new FontIcon()
                                    .Glyph("\uE77C")
                                    .FontSize(16)
                                    .Foreground(ThemeResource.Get<Brush>("VpWarningBrush"))
                                    .HorizontalAlignment(HorizontalAlignment.Center)
                                    .VerticalAlignment(VerticalAlignment.Center)
                            ),
                        new StackPanel()
                            .Grid(column: 1)
                            .VerticalAlignment(VerticalAlignment.Center)
                            .Spacing(4)
                            .Children(
                                new TextBlock()
                                    .Text("Ny version tillgänglig")
                                    .FontSize(14)
                                    .FontWeight(FontWeights.SemiBold),
                                status
                            ),
                        new StackPanel()
                            .Grid(column: 2)
                            .VerticalAlignment(VerticalAlignment.Center)
                            .Spacing(8)
                            .Children(
                                // Explicit user action — never auto-applied.
                                new Button()
                                    .MinHeight(32)
                                    .Padding(new Thickness(10, 6, 10, 6))
                                    .CornerRadius(new CornerRadius(6))
                                    .Command(x => x.Binding(() => vm.UpdateAppCommand))
                                    .Style(ThemeResource.Get<Style>("VpAccentButtonStyle"))
                                    .Content(
                                        new StackPanel()
                                            .Orientation(Orientation.Horizontal)
                                            .Spacing(8)
                                            .Children(
                                                new ProgressRing()
                                                    .Width(14)
                                                    .Height(14)
                                                    .IsActive(x => x.Binding(() => vm.AppBusy))
                                                    .Visibility(x => x.Binding(() => vm.AppBusy).Convert(b => b ? Visibility.Visible : Visibility.Collapsed)),
                                                new TextBlock()
                                                    .Text(x => x.Binding(() => vm.AppBusy).Convert(b => b ? "Uppdaterar..." : "Uppdatera nu"))
                                                    .FontSize(14)
                                                    .FontWeight(FontWeights.SemiBold)
                                            )
                                    ),
                                WithTip(
                                    new Button()
                                        .MinHeight(32)
                                        .Padding(new Thickness(10, 6, 10, 6))
                                        .CornerRadius(new CornerRadius(6))
                                        .Command(new RelayCommand(onDismiss))
                                        .Content(
                                            new FontIcon()
                                                .Glyph("\uE711")
                                                .FontSize(12)
                                        ),
                                    "Stäng")
                            )
                    )
            );

        void Sync()
        {
            var show = vm.AppHasUpdate && vm.AppCheckStatus is { Length: > 0 };
            banner.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        }

        Sync();
        return (banner, Sync);
    }
}