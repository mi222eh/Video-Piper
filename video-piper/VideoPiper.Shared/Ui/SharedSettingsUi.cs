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
/// Shared settings-page building blocks (Studio Black cards) for both apps: the
/// settings card/row/divider primitives, the tool status rows, the app-update row,
/// the pivot tab strip and the runtime brush/tooltip helpers. Compiled into each app
/// via <c>VideoPiper.Shared.targets</c> so both Settings views reuse the exact same
/// cards. All builders take the view model (or plain values) as parameters — no
/// app-instance state is captured here.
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

    /// <summary>1px separator line between rows inside a settings card.</summary>
    public static Border BuildRowDivider()
        => new Border()
            .Height(1)
            .Background(ThemeResource.Get<Brush>("VpSurfaceStrokeBrush"))
            .HorizontalAlignment(HorizontalAlignment.Stretch);

    /// <summary>One settings row: title (+ optional subtitle) on the left, compact
    /// control right-aligned — the Windows 11 Settings row language.</summary>
    public static Grid BuildSettingsRow(string title, string? subtitle, FrameworkElement control)
    {
        var textColumn = new StackPanel()
            .Grid(column: 0)
            .Spacing(2)
            .VerticalAlignment(VerticalAlignment.Center)
            .Children(
                new TextBlock()
                    .Text(title)
                    .FontSize(14)
                    .FontWeight(FontWeights.SemiBold)
                    .TextWrapping(TextWrapping.Wrap)
            );
        if (subtitle is not null)
        {
            textColumn.Children.Add(
                new TextBlock()
                    .Text(subtitle)
                    .FontSize(12)
                    .Foreground(ThemeResource.Get<Brush>("VpTextSecondaryBrush"))
                    .TextWrapping(TextWrapping.Wrap));
        }

        return new Grid()
            .MinHeight(48)
            .Padding(new Thickness(0, 6, 0, 6))
            .HorizontalAlignment(HorizontalAlignment.Stretch)
            .ColumnDefinitions(
                new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) },
                new ColumnDefinition { Width = GridLength.Auto }
            )
            .ColumnSpacing(12)
            .Children(
                textColumn,
                control
                    .Grid(column: 1)
                    .HorizontalAlignment(HorizontalAlignment.Right)
                    .VerticalAlignment(VerticalAlignment.Center)
            );
    }

    /// <summary>One settings card: optional header (icon tile + 16px title + subtitle +
    /// right-aligned header action) followed by the row stack.</summary>
    public static Border BuildSettingsCard(string? title, string? subtitle, string? glyph, FrameworkElement? headerAction, params UIElement[] rows)
    {
        var body = new StackPanel().Spacing(4);

        if (title is not null)
        {
            // Header columns: with a glyph — Auto (tile), 1* (text), Auto (action);
            // without — 1* (text), Auto (action). The text column is ALWAYS 1* so
            // the subtitle wraps inside the card instead of measuring unbounded.
            var header = new Grid()
                .ColumnSpacing(12)
                .Margin(new Thickness(0, 0, 0, 8));
            if (glyph is null)
            {
                // 2 columns: 1* (text, wraps cleanly) + Auto (action).
                header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            }
            else
            {
                // 3 columns: Auto (tile) + 1* (text) + Auto (action).
                header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            }
            header.Children.Add(
                new StackPanel()
                    .Grid(column: glyph is null ? 0 : 1)
                    .VerticalAlignment(VerticalAlignment.Center)
                    .Spacing(2)
                    .Children(
                        new TextBlock()
                            .Text(title)
                            .FontSize(16)
                            .FontWeight(FontWeights.SemiBold)
                    )
            );
            if (subtitle is not null)
            {
                ((StackPanel)((Grid)header).Children[0]).Children.Add(
                    new TextBlock()
                        .Text(subtitle)
                        .FontSize(12)
                        .Foreground(ThemeResource.Get<Brush>("VpTextSecondaryBrush"))
                        .TextWrapping(TextWrapping.Wrap));
            }
            if (glyph is not null)
            {
                ((Grid)header).Children.Insert(
                    0,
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
                                .Glyph(glyph)
                                .FontSize(16)
                                .Foreground(ThemeResource.Get<Brush>("VpAccentBrush"))
                                .HorizontalAlignment(HorizontalAlignment.Center)
                                .VerticalAlignment(VerticalAlignment.Center)
                        ));
            }
            if (headerAction is not null)
            {
                ((Grid)header).Children.Add(
                    headerAction
                        .Grid(column: glyph is null ? 1 : 2)
                        .HorizontalAlignment(HorizontalAlignment.Right)
                        .VerticalAlignment(VerticalAlignment.Top));
            }

            body.Children.Add(header);
        }

        foreach (var row in rows)
        {
            body.Children.Add(row);
        }

        return new Border()
            .CornerRadius(new CornerRadius(10))
            .Padding(new Thickness(16, 12, 16, 12))
            .HorizontalAlignment(HorizontalAlignment.Stretch)
            .Background(ThemeResource.Get<Brush>("VpSurfaceBrush"))
            .BorderBrush(ThemeResource.Get<Brush>("VpSurfaceStrokeBrush"))
            .BorderThickness(new Thickness(1))
            .Child(body);
    }

    /// <summary>One tool status row (yt-dlp / ffmpeg): icon tile + title + installed
    /// text + state-colored status, with a single contextual action column — the
    /// refresh ring replaces the old two-stacked-buttons card.</summary>
    public static Grid BuildToolStatusRow(ToolSettingsModel tool)
    {
        // State-colored status line: errors red, an available update amber, everything
        // else neutral secondary. Assertive live region (#55): a failed check or an
        // available update should be announced immediately.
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

        return new Grid()
            .DataContext(tool)
            .MinHeight(56)
            .Padding(new Thickness(0, 6, 0, 6))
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
                    .VerticalAlignment(VerticalAlignment.Center)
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
                    .Spacing(2)
                    .VerticalAlignment(VerticalAlignment.Center)
                    .Children(
                        new TextBlock()
                            .Text(x => x.Binding(() => tool.Title))
                            .FontSize(14)
                            .FontWeight(FontWeights.SemiBold),
                        new TextBlock()
                            .Text(x => x.Binding(() => tool.InstalledText))
                            .FontSize(12)
                            .Foreground(ThemeResource.Get<Brush>("VpTextSecondaryBrush")),
                        statusText
                    ),
                new StackPanel()
                    .Grid(column: 2)
                    .Orientation(Orientation.Horizontal)
                    .Spacing(8)
                    .VerticalAlignment(VerticalAlignment.Center)
                    .Children(
                        // Contextual action: only shown when there is something to update/fetch.
                        new Button()
                            .MinHeight(32) // target size: compact tier (a11y #54)
                            .Padding(new Thickness(10, 6, 10, 6))
                            .CornerRadius(new CornerRadius(6))
                            .VerticalAlignment(VerticalAlignment.Center)
                            .Visibility(x => x.Binding(() => tool.HasUpdate).Convert(b => b ? Visibility.Visible : Visibility.Collapsed))
                            .Command(x => x.Binding(() => tool.UpdateCommand))
                            .IsEnabled(x => x.Binding(() => tool.CanUpdate))
                            .Content(
                                new TextBlock()
                                    .Text(x => x.Binding(() => tool.InstalledVersion).Convert(v => v is null ? "Hämta" : "Uppdatera"))
                                    .FontSize(13)
                            ),
                        // The busy spinner replaces the refresh glyph in place — one
                        // control column, no layout jump.
                        new ProgressRing()
                            .Width(16)
                            .Height(16)
                            .IsActive(x => x.Binding(() => tool.Busy))
                            .Visibility(x => x.Binding(() => tool.Busy).Convert(b => b ? Visibility.Visible : Visibility.Collapsed))
                            .VerticalAlignment(VerticalAlignment.Center),
                        WithTip(
                            new Button()
                                .Width(32)
                                .Height(32)
                                .Padding(new Thickness(0))
                                .CornerRadius(new CornerRadius(6))
                                .VerticalAlignment(VerticalAlignment.Center)
                                .Command(x => x.Binding(() => tool.CheckCommand))
                                .IsEnabled(x => x.Binding(() => tool.Busy).Convert(b => !b))
                                .Content(new FontIcon().Glyph("\uE72C").FontSize(14)),
                            "Kontrollera uppdatering")
                    )
            );
    }

    /// <summary>One app-update status row: the app's own icon tile + version +
    /// amber/red check status, the accent "Uppdatera nu" when an update was found,
    /// and a compact refresh button. Replaces the old app card + duplicate banner.</summary>
    public static Grid BuildAppUpdateRow(SettingsViewModel vm, string appTitle)
    {
        // Amber when a newer version was found, red on failure, neutral otherwise.
        var statusText = new TextBlock()
            .Text(x => x.Binding(() => vm.AppCheckStatus))
            .FontSize(12)
            .TextWrapping(TextWrapping.Wrap)
            .Foreground(x => x.Binding(() => vm.AppCheckStatus).Convert(s =>
                string.IsNullOrEmpty(s)
                    ? BrushFromResource("VpTextSecondaryBrush", VpColors.SecondaryFallback)
                    : s.Contains("misslyckades")
                        ? BrushFromResource("VpErrorBrush", VpColors.Base("error").Solid)
                        : s.Contains("Ny version")
                            ? BrushFromResource("VpWarningBrush", VpColors.Base("warning").Solid)
                            : BrushFromResource("VpTextSecondaryBrush", VpColors.SecondaryFallback)))
            .Visibility(x => x.Binding(() => vm.AppCheckStatus).Convert(s => string.IsNullOrEmpty(s) ? Visibility.Collapsed : Visibility.Visible));
        AutomationProperties.SetLiveSetting(statusText, AutomationLiveSetting.Assertive);

        return new Grid()
            .DataContext(vm)
            .MinHeight(56)
            .Padding(new Thickness(0, 6, 0, 6))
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
                    .VerticalAlignment(VerticalAlignment.Center)
                    .Child(
                        new FontIcon()
                            .Glyph("\uE895")
                            .FontSize(16)
                            .Foreground(ThemeResource.Get<Brush>("VpAccentBrush"))
                            .HorizontalAlignment(HorizontalAlignment.Center)
                            .VerticalAlignment(VerticalAlignment.Center)
                    ),
                new StackPanel()
                    .Grid(column: 1)
                    .Spacing(2)
                    .VerticalAlignment(VerticalAlignment.Center)
                    .Children(
                        new TextBlock()
                            .Text(appTitle)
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
                    .Orientation(Orientation.Horizontal)
                    .Spacing(8)
                    .VerticalAlignment(VerticalAlignment.Center)
                    .Children(
                        // Explicit user action — shown only after a newer version was found.
                        new Button()
                            .MinHeight(32) // target size: compact tier (a11y #54)
                            .Padding(new Thickness(10, 6, 10, 6))
                            .CornerRadius(new CornerRadius(6))
                            .VerticalAlignment(VerticalAlignment.Center)
                            .Visibility(x => x.Binding(() => vm.AppHasUpdate).Convert(b => b ? Visibility.Visible : Visibility.Collapsed))
                            .Command(x => x.Binding(() => vm.UpdateAppCommand))
                            .Style(ThemeResource.Get<Style>("VpAccentButtonStyle"))
                            .Content(
                                new TextBlock()
                                    .Text(x => x.Binding(() => vm.AppBusy).Convert(b => b ? "Uppdaterar..." : "Uppdatera nu"))
                                    .FontSize(13)
                                    .FontWeight(FontWeights.SemiBold)
                            ),
                        new ProgressRing()
                            .Width(16)
                            .Height(16)
                            .IsActive(x => x.Binding(() => vm.AppBusy))
                            .Visibility(x => x.Binding(() => vm.AppBusy).Convert(b => b ? Visibility.Visible : Visibility.Collapsed))
                            .VerticalAlignment(VerticalAlignment.Center),
                        WithTip(
                            new Button()
                                .Width(32)
                                .Height(32)
                                .Padding(new Thickness(0))
                                .CornerRadius(new CornerRadius(6))
                                .VerticalAlignment(VerticalAlignment.Center)
                                .Command(x => x.Binding(() => vm.CheckAppCommand))
                                .IsEnabled(x => x.Binding(() => vm.AppBusy).Convert(b => !b))
                                .Content(new FontIcon().Glyph("\uE72C").FontSize(14)),
                            "Leta efter uppdateringar")
                    )
            );
    }

    /// <summary>The appearance rows shared by both apps: theme toggle + resolution +
    /// framerate, with NO duplicate toggle text (the row title carries the label).</summary>
    public static UIElement[] BuildAppearanceRows(SettingsViewModel vm)
    {
        var resolutionCombo = new ComboBox()
            .ItemsSource(SettingsViewModel.ResolutionLabels)
            .SelectedIndex(x => x.Binding(() => vm.ResolutionIndex).TwoWay())
            .Width(140);

        var framerateCombo = new ComboBox()
            .ItemsSource(SettingsViewModel.FramerateLabels)
            .SelectedIndex(x => x.Binding(() => vm.FramerateIndex).TwoWay())
            .Width(140);

        return new UIElement[]
        {
            BuildSettingsRow("Mörkt läge", "Växlar mellan ljust och mörkt tema.",
                new ToggleSwitch()
                    .OnContent("")
                    .OffContent("")
                    .MinWidth(0)
                    .Padding(new Thickness(0))
                    .IsOn(x => x.Binding(() => vm.IsDark).TwoWay())),
            BuildRowDivider(),
            BuildSettingsRow("Upplösning", "Standard för nya nedladdningar.", resolutionCombo),
            BuildRowDivider(),
            BuildSettingsRow("Bildfrekvens", "Standard för nya nedladdningar.", framerateCombo)
        };
    }

    /// <summary>Clean pivot tab strip (Win11 pivot language): 32px transparent tab
    /// buttons with a 2px accent underline bar on the active tab. <paramref name="updateSelection"/>
    /// returns a setter the page calls to re-tint the tabs after a selection change.</summary>
    public static StackPanel BuildPivotTabs(string[] labels, Action<int> onSelect, out Action<int> updateSelection)
    {
        var buttons = new Button[labels.Length];
        var underlines = new Border[labels.Length];
        var texts = new TextBlock[labels.Length];

        void Apply(int selected)
        {
            for (var i = 0; i < labels.Length; i++)
            {
                var active = i == selected;
                underlines[i].Background = active
                    ? BrushFromResource("VpAccentBrush", VpColors.AccentTint(0xFF))
                    : new SolidColorBrush(Colors.Transparent);
                texts[i].FontWeight = active ? FontWeights.SemiBold : FontWeights.Normal;
                texts[i].Foreground = active
                    ? BrushFromResource("VpTextBrush", (Application.Current?.RequestedTheme ?? ApplicationTheme.Dark) == ApplicationTheme.Dark
                        ? new SolidColorBrush(Colors.White)
                        : new SolidColorBrush(Colors.Black))
                    : BrushFromResource("VpTextSecondaryBrush", VpColors.SecondaryFallback);
            }
        }

        for (var i = 0; i < labels.Length; i++)
        {
            var index = i;
            texts[i] = new TextBlock().Text(labels[i]).FontSize(13);
            underlines[i] = new Border()
                .Height(2)
                .CornerRadius(new CornerRadius(1))
                .HorizontalAlignment(HorizontalAlignment.Stretch)
                .Margin(new Thickness(2, 2, 2, 0))
                .Background(new SolidColorBrush(Colors.Transparent));
            buttons[i] = new Button()
                .Height(32)
                .Padding(new Thickness(12, 4, 12, 4))
                .CornerRadius(new CornerRadius(4))
                .Background(new SolidColorBrush(Colors.Transparent))
                .BorderThickness(new Thickness(0))
                .Command(new RelayCommand(() => { onSelect(index); Apply(index); return Task.CompletedTask; }))
                .Content(
                    new StackPanel()
                        .Spacing(0)
                        .Children(texts[i], underlines[i])
                );
        }

        var strip = new StackPanel()
            .Orientation(Orientation.Horizontal)
            .Spacing(4)
            .Children(buttons.Cast<UIElement>().ToArray());

        updateSelection = Apply;
        Apply(0);
        return strip;
    }
}