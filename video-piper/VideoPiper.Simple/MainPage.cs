using Microsoft.UI;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
// WinUI 3 keeps the live-region enum in the Automation.Peers namespace (not LiveSettingState).
using AutomationLiveSetting = Microsoft.UI.Xaml.Automation.Peers.AutomationLiveSetting;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using VideoPiper.Services;
using VideoPiper.ViewModels;
using VideoPiper.Shared;

namespace VideoPiper.Simple;

/// <summary>
/// The simple app's single page: a compact one-off downloader (paste a link, choose ljud
/// or video, download) plus its own settings view (gear button). NO nav rail, NO title strip, NO
/// mode switch, NO library/search/player/burn code — those live in the advanced app
/// (docs/simple-and-advanced-modes.md §2/§4). Shared Studio Black cards come from
/// VideoPiper.Shared (SharedSettingsUi / SharedThemeHelper).
/// </summary>
public sealed partial class MainPage : Page
{
    private readonly Grid _downloadView;
    private readonly Grid _settingsView;
    private readonly MainViewModel _vm;
    private readonly SettingsViewModel _settingsVm;
    // Settings view state: which pivot section is shown (0 = Utseende & Video,
    // 1 = Verktyg, 2 = Om). The app-update state lives in the Verktyg card rows.
    private int _settingsSection;
    private bool _settingsOpen;

    public MainPage()
    {
        // View models are registered as singletons in App.OnLaunched (Uno Hosting) and
        // resolved here from the shared provider.
        _vm = App.Host.Services.GetRequiredService<MainViewModel>();
        _settingsVm = App.Host.Services.GetRequiredService<SettingsViewModel>();
        // (The settings VM's update state is bound live by the Verktyg card rows.)

        _downloadView = new Grid();
        _settingsView = new Grid();

        var root = new Grid()
            .Children(
                _downloadView,
                _settingsView
            );

        this
            .Background(ThemeResource.Get<Brush>("VpBgBrush"))
            .Content(root);

        // Ctrl+I opens the settings page (the gear button is the mouse affordance).
        var settingsAccelerator = new KeyboardAccelerator { Key = Windows.System.VirtualKey.I, Modifiers = Windows.System.VirtualKeyModifiers.Control };
        settingsAccelerator.Invoked += (_, e) =>
        {
            ToggleSettings();
            e.Handled = true;
        };
        KeyboardAccelerators.Add(settingsAccelerator);

        SyncViews();

        // Eager init: applies the persisted theme + checks/installs the app-managed tools
        // (the missing-tools card surfaces any install work).
        _ = _vm.InitializeAsync();

        // App-update check: non-blocking, off the UI thread. The result surfaces in
        // the settings page's Verktyg rows. Silently skipped for non-Velopack
        // installs (dotnet run / portable).
        _ = _settingsVm.CheckAppAsync(interactive: false);
    }

    private void ToggleSettings()
    {
        _settingsOpen = !_settingsOpen;
        SyncViews();
    }

    private void SyncViews()
    {
        if (_settingsOpen)
        {
            EnsureSettingsViewBuilt();
            _downloadView.Visibility = Visibility.Collapsed;
            _settingsView.Visibility = Visibility.Visible;
            return;
        }

        EnsureDownloadViewBuilt();
        _downloadView.Visibility = Visibility.Visible;
        _settingsView.Visibility = Visibility.Collapsed;
    }

    private void EnsureDownloadViewBuilt()
    {
        if (_downloadView.Children.Count == 0)
        {
            _downloadView.Children.Add(BuildDownloadView());
        }
    }

    private void EnsureSettingsViewBuilt()
    {
        if (_settingsView.Children.Count == 0)
        {
            _settingsView.Children.Add(BuildSettingsView());
            // Refresh the installed tool versions for the freshly built cards.
            _ = _settingsVm.InitializeAsync();
        }
    }

    // ─── Download view ───────────────────────────────────────────────────────────

    /// <summary>
    /// The simple download view: a compact gear button (top right, opens settings) over
    /// the centered fixed-slot download column (missing tools / link / save path +
    /// Öppna mapp / ljud-video / status+progress / action row).
    /// </summary>
    private Grid BuildDownloadView()
    {
        // Fixed-slot skeleton: every slot (link 60 / path 86 / ljud-video 50 / status 44 /
        // action 44 + 10 spacing) has the SAME HEIGHT in idle, downloading, success and
        // error — only the content inside a slot swaps, so nothing ever jumps. Widths
        // are fluid: the column is HorizontalAlignment.Stretch inside the ScrollViewer
        // (HorizontalScrollMode.Disabled arranges content at the viewport width), so
        // inputs stretch/shrink with the window. An explicit Width sync was tried and
        // removed: once the missing-tools card collapses, the ScrollViewer's measure
        // pass no longer converges on a viewport-sized width and the column falls back
        // to the widest child's desired width — Stretch has no such feedback loop.
        // The missing-tools card (Auto row) is the one startup-only exception.
        var content = new Grid()
            .HorizontalAlignment(HorizontalAlignment.Stretch)
            .VerticalAlignment(VerticalAlignment.Top)
            .Padding(new Thickness(0, 16, 0, 20))
            .RowSpacing(10)
            .RowDefinitions(
                new RowDefinition { Height = GridLength.Auto }, // Missing Tools Card (startup only)
                new RowDefinition { Height = new GridLength(60) }, // S1 Link field
                new RowDefinition { Height = new GridLength(86) }, // S2 Save path field
                new RowDefinition { Height = new GridLength(56) }, // S3 ljud/video choice (40px buttons + spacing)
                new RowDefinition { Height = new GridLength(44) }, // S4 Status/progress slot
                new RowDefinition { Height = new GridLength(44) }  // S5 Action row
            )
            .Children(
                BuildMissingToolsCard(_vm).Grid(row: 0),
                BuildLinkField(_vm).Grid(row: 1),
                BuildSavePathField(_vm).Grid(row: 2),
                BuildSimpleFormatToggle(_vm).Grid(row: 3),
                BuildStatusSlot(_vm).Grid(row: 4),
                BuildActionRow(_vm).Grid(row: 5)
            );

        var scroll = new ScrollViewer()
            .Grid(row: 1)
            .VerticalScrollBarVisibility(ScrollBarVisibility.Auto)
            .HorizontalScrollBarVisibility(ScrollBarVisibility.Disabled)
            .HorizontalScrollMode(ScrollMode.Disabled)
            .Content(content);
        // No width sync for the download column: Stretch + ScrollMode.Disabled already
        // fills the viewport (see the comment in BuildDownloadView).

        return new Grid()
            .DataContext(_vm)
            .Padding(new Thickness(20, 8, 20, 14))
            .RowDefinitions(
                new RowDefinition { Height = GridLength.Auto }, // Gear row
                new RowDefinition { Height = new GridLength(1, GridUnitType.Star) } // Content
            )
            .Children(
                BuildGearButton().Grid(row: 0),
                scroll
            );
    }

    /// <summary>Compact gear button (top right): opens the settings page. Also Ctrl+I.</summary>
    private Button BuildGearButton()
    {
        return SharedSettingsUi.WithTip(
            new Button()
                .HorizontalAlignment(HorizontalAlignment.Right)
                .MinWidth(32) // target size: compact tier (a11y #54)
                .MinHeight(32)
                .Padding(new Thickness(8, 6, 8, 6))
                .CornerRadius(new CornerRadius(6))
                .Background(new SolidColorBrush(Colors.Transparent))
                .BorderThickness(new Thickness(0))
                .Command(new RelayCommand(() => { ToggleSettings(); return Task.CompletedTask; }))
                .Content(new FontIcon().Glyph("\uE713").FontSize(16)),
            "Inställningar");
    }

    // ─── Settings view ───────────────────────────────────────────────────────────

    /// <summary>
    /// The simple app's settings page (820×560 friendly): a clean header (icon back
    /// button + title), a pivot tab strip (Utseende & Video / Verktyg / Om) and one
    /// scrollable 520px card column — NO 2-column split, NO nav rail, NO header
    /// paragraph or accent button. NO library card / delete-mode toggle — one-off
    /// downloads have no library.
    /// </summary>
    private Grid BuildSettingsView()
    {
        // Header: icon-only back button + title. Nothing else lives here.
        var header = new StackPanel()
            .Orientation(Orientation.Horizontal)
            .Spacing(12)
            .VerticalAlignment(VerticalAlignment.Center)
            .Children(
                SharedSettingsUi.WithTip(
                    new Button()
                        .Width(32)
                        .Height(32)
                        .Padding(new Thickness(0))
                        .CornerRadius(new CornerRadius(6))
                        .Command(new RelayCommand(() => { ToggleSettings(); return Task.CompletedTask; }))
                        .Content(new FontIcon().Glyph("\uE72B").FontSize(14)),
                    "Tillbaka"),
                new TextBlock()
                    .Text("Inställningar")
                    .FontSize(20)
                    .FontWeight(FontWeights.SemiBold)
                    .VerticalAlignment(VerticalAlignment.Center)
            );

        // "Kontrollera alla" lives in the Verktyg card header as a compact icon button
        // (refresh glyph ↔ busy ring, swapped in code — D1).
        var refreshAllIconBtn = new Button()
            .Width(32)
            .Height(32)
            .Padding(new Thickness(0))
            .CornerRadius(new CornerRadius(6))
            .Command(x => x.Binding(() => _settingsVm.CheckAllCommand))
            .IsEnabled(x => x.Binding(() => _settingsVm.IsBusy).Convert(b => !b))
            .Content(new FontIcon().Glyph("\uE72C").FontSize(14));
        SharedSettingsUi.WithTip(refreshAllIconBtn, "Kontrollera alla");
        var refreshAllRing = new ProgressRing()
            .Width(16)
            .Height(16)
            .Visibility(Visibility.Collapsed)
            .HorizontalAlignment(HorizontalAlignment.Center)
            .VerticalAlignment(VerticalAlignment.Center);
        var refreshAllGrid = new Grid().Children(refreshAllIconBtn, refreshAllRing);
        _settingsVm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(SettingsViewModel.IsBusy))
            {
                refreshAllRing.IsActive = _settingsVm.IsBusy;
                refreshAllRing.Visibility = _settingsVm.IsBusy ? Visibility.Visible : Visibility.Collapsed;
                refreshAllIconBtn.Visibility = _settingsVm.IsBusy ? Visibility.Collapsed : Visibility.Visible;
            }
        };

        // Section 0 — Utseende & Video: theme + video quality rows, no repeated title.
        var appearanceCard = SharedSettingsUi.BuildSettingsCard(null, null, null, null, SharedSettingsUi.BuildAppearanceRows(_settingsVm));

        // Section 1 — Verktyg: the salvaged header paragraph as the card subtitle, one
        // status row per tool + one app-update row (no duplicate update banner).
        var toolsCard = SharedSettingsUi.BuildSettingsCard(
            "Verktyg",
            "Appen använder egna binärfiler för yt-dlp och ffmpeg. Uppdateringar kontrolleras automatiskt en gång per dag.",
            null,
            refreshAllGrid,
            SharedSettingsUi.BuildToolStatusRow(_settingsVm.YtDlp),
            SharedSettingsUi.BuildRowDivider(),
            SharedSettingsUi.BuildToolStatusRow(_settingsVm.Ffmpeg),
            SharedSettingsUi.BuildRowDivider(),
            SharedSettingsUi.BuildAppUpdateRow(_settingsVm, "Video Piper Enkel"));

        // Section 2 — Om: one crisp card.
        var aboutCard = SharedSettingsUi.BuildSettingsCard(
            null,
            null,
            null,
            null,
            new Grid()
                .MinHeight(56)
                .Padding(new Thickness(0, 6, 0, 6))
                .ColumnDefinitions(
                    new ColumnDefinition { Width = GridLength.Auto },
                    new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) }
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
                                .Glyph("\uE946")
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
                            new TextBlock().Text("Video Piper Enkel").FontSize(14).FontWeight(FontWeights.SemiBold),
                            new TextBlock()
                                .Text(x => x.Binding(() => _settingsVm.AppInstalledText))
                                .FontSize(12)
                                .Foreground(ThemeResource.Get<Brush>("VpTextSecondaryBrush"))
                                .Visibility(x => x.Binding(() => _settingsVm.AppInstalledText).Convert(s => string.IsNullOrEmpty(s) ? Visibility.Collapsed : Visibility.Visible)),
                            new TextBlock()
                                .Text("Hämtar YouTube-video som MP4 eller ljud som MP3 via sina egna lokala binärfiler.")
                                .FontSize(12)
                                .TextWrapping(TextWrapping.Wrap)
                                .Foreground(ThemeResource.Get<Brush>("VpTextSecondaryBrush"))
                        )
                ));

        // Pivot tabs (Win11 language) drive the visible section; code-driven visibility (D1).
        var stacks = new UIElement[] { appearanceCard, toolsCard, aboutCard };
        var tabs = SharedSettingsUi.BuildPivotTabs(
            new[] { "Utseende & Video", "Verktyg", "Om" },
            index =>
            {
                _settingsSection = index;
                for (var i = 0; i < stacks.Length; i++)
                {
                    stacks[i].Visibility = i == index ? Visibility.Visible : Visibility.Collapsed;
                }
            },
            out _);
        _settingsSection = 0;
        for (var i = 0; i < stacks.Length; i++)
        {
            stacks[i].Visibility = i == 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        // ScrollViewer: horizontal scrolling is fully disabled (mode + bar), and the
        // content keeps an explicit Width = min(520, viewport) — see
        // SyncContentWidth.
        var settingsContent = new Grid()
            .Width(520)
            .HorizontalAlignment(HorizontalAlignment.Center)
            .VerticalAlignment(VerticalAlignment.Top)
            .Padding(new Thickness(0, 0, 0, 16))
            .Children(
                new StackPanel()
                    .Spacing(12)
                    .Children(stacks)
            );
        var scroll = new ScrollViewer()
            .VerticalScrollBarVisibility(ScrollBarVisibility.Auto)
            .HorizontalScrollBarVisibility(ScrollBarVisibility.Disabled)
            .HorizontalScrollMode(ScrollMode.Disabled)
            .Content(settingsContent);
        SyncContentWidth(scroll, settingsContent, 520); // settings column stays capped at 520

        return new Grid()
            .DataContext(_settingsVm)
            .Padding(new Thickness(16, 8, 16, 16))
            .RowSpacing(12)
            .RowDefinitions(
                new RowDefinition { Height = GridLength.Auto }, // Header
                new RowDefinition { Height = GridLength.Auto }, // Pivot tabs
                new RowDefinition { Height = new GridLength(1, GridUnitType.Star) } // Scroll content
            )
            .Children(
                header.Grid(row: 0),
                tabs
                    .Grid(row: 1)
                    .HorizontalAlignment(HorizontalAlignment.Center),
                scroll.Grid(row: 2)
            );
    }

    /// <summary>Keeps scroll content at an explicit width = min(maxWidth, the
    /// ScrollViewer's laid-out width), centered. Inside a ScrollViewer the available
    /// width is unconstrained, so a MaxWidth+Stretch container can measure children at
    /// an oversized extent (unwrapped text / ToggleSwitch template MinWidth) and then
    /// center the overflow — the classic right-shift. An explicit Width synced to the
    /// viewport can never exceed it, so no overflow-centering offset is possible.
    /// <paramref name="maxWidth"/> caps the column (settings: 520; the download column
    /// passes PositiveInfinity for a fluid width that tracks the window). The view is
    /// built lazily before the Grid is attached, so the width is only known after first
    /// layout — sync from ActualWidth on LayoutUpdated (ViewportWidth is unreliable in
    /// this Uno build) + SizeChanged.</summary>
    private static void SyncContentWidth(ScrollViewer sv, FrameworkElement content, double maxWidth)
    {
        void Sync()
        {
            var available = sv.ActualWidth > 0 ? sv.ActualWidth : sv.ViewportWidth;
            var w = Math.Min(maxWidth, available);
            if (w > 0 && Math.Abs(content.Width - w) > 0.5)
            {
                content.Width = w;
            }
        }

        sv.Loaded += (_, _) => Sync();
        sv.LayoutUpdated += (_, _) => Sync();
        sv.SizeChanged += (_, _) => Sync();
        Sync();
    }
    // ─── Simple download card builders (moved from the advanced app's MainPage) ──


    private static Border BuildMissingToolsCard(MainViewModel vm)
    {
        var installStatusText = new TextBlock()
            .Text(x => x.Binding(() => vm.InstallStatus))
            .FontSize(12)
            .Foreground(ThemeResource.Get<Brush>("VpTextSecondaryBrush"))
            .Visibility(x => x.Binding(() => vm.InstallStatus).Convert(s => string.IsNullOrEmpty(s) ? Visibility.Collapsed : Visibility.Visible));

        // Polite live region (#55): the visible status embeds (N%), which changes per
        // download chunk — the live region binds to the phase-only text on a transparent
        // element sharing its cell, so screen readers announce the phase once, never
        // the per-chunk percent.
        var installPhaseLive = new TextBlock()
            .Text(x => x.Binding(() => vm.InstallPhase))
            .Opacity(0);
        AutomationProperties.SetLiveSetting(installPhaseLive, AutomationLiveSetting.Polite);

        return new Border()
            .CornerRadius(new CornerRadius(12))
            .Padding(new Thickness(16))
            .Background(ThemeResource.Get<Brush>("VpSurfaceBrush"))
            .BorderBrush(ThemeResource.Get<Brush>("VpWarningBorderBrush"))
            .BorderThickness(new Thickness(1))
            .Visibility(x => x.Binding(() => vm.ToolsReady).Convert(ready => ready ? Visibility.Collapsed : Visibility.Visible))
            .Child(
                new StackPanel()
                    .Spacing(8)
                    .Children(
                        new StackPanel()
                            .Orientation(Orientation.Horizontal)
                            .Spacing(8)
                            .VerticalAlignment(VerticalAlignment.Center)
                            .Children(
                                new FontIcon()
                                    .Glyph("\uE7BA")
                                    .FontSize(16)
                                    .Foreground(ThemeResource.Get<Brush>("VpWarningBrush")),
                                new TextBlock()
                                    .Text("Saknade verktyg")
                                    .FontSize(14)
                                    .FontWeight(FontWeights.SemiBold)
                            ),
                        new TextBlock()
                            .Text("Vid nedladdning krävs yt-dlp och ffmpeg. Du kan hämta dem direkt här – de sparas lokalt i appen.")
                            .FontSize(14)
                            .TextWrapping(TextWrapping.Wrap)
                            .Foreground(ThemeResource.Get<Brush>("VpTextSecondaryBrush")),
                        new StackPanel()
                            .Orientation(Orientation.Horizontal)
                            .Spacing(8)
                            .Children(
                                new Button()
                                    .MinHeight(40) // target size: default tier (a11y #54)
                                    .Padding(new Thickness(14, 9, 14, 9))
                                    .CornerRadius(new CornerRadius(6))
                                    .Command(x => x.Binding(() => vm.InstallYtDlpCommand))
                                    .Visibility(x => x.Binding(() => vm.YtDlpMissing).Convert(m => m ? Visibility.Visible : Visibility.Collapsed))
                                    .Content(
                                        new StackPanel()
                                            .Orientation(Orientation.Horizontal)
                                            .Spacing(8)
                                            .Children(
                                                new ProgressRing()
                                                    .Width(14)
                                                    .Height(14)
                                                    .IsActive(x => x.Binding(() => vm.InstallYtDlpBusy))
                                                    .Visibility(x => x.Binding(() => vm.InstallYtDlpBusy).Convert(b => b ? Visibility.Visible : Visibility.Collapsed)),
                                                new TextBlock()
                                                    .Text("Hämta yt-dlp")
                                                    .VerticalAlignment(VerticalAlignment.Center)
                                            )
                                    ),
                                new Button()
                                    .MinHeight(40) // target size: default tier (a11y #54)
                                    .Padding(new Thickness(14, 9, 14, 9))
                                    .CornerRadius(new CornerRadius(6))
                                    .Command(x => x.Binding(() => vm.InstallFfmpegCommand))
                                    .Visibility(x => x.Binding(() => vm.FfmpegMissing).Convert(m => m ? Visibility.Visible : Visibility.Collapsed))
                                    .Content(
                                        new StackPanel()
                                            .Orientation(Orientation.Horizontal)
                                            .Spacing(8)
                                            .Children(
                                                new ProgressRing()
                                                    .Width(14)
                                                    .Height(14)
                                                    .IsActive(x => x.Binding(() => vm.InstallFfmpegBusy))
                                                    .Visibility(x => x.Binding(() => vm.InstallFfmpegBusy).Convert(b => b ? Visibility.Visible : Visibility.Collapsed)),
                                                new TextBlock()
                                                    .Text("Hämta ffmpeg")
                                                    .VerticalAlignment(VerticalAlignment.Center)
                                            )
                                    )
                            ),
                        // Tool install status: visible text + hidden live region in one
                        // cell (the live element adds no layout size of its own).
                        new Grid()
                            .Children(
                                installStatusText,
                                installPhaseLive
                            )
                    )
            );
    }

    private static StackPanel BuildLinkField(MainViewModel vm)
    {
        return new StackPanel()
            .Spacing(5)
            .VerticalAlignment(VerticalAlignment.Top)
            .Children(
                new TextBlock()
                    .Text("YouTube Länk")
                    .FontSize(14)
                    .FontWeight(FontWeights.Medium),
                new Grid()
                    .ColumnDefinitions(
                        new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) },
                        new ColumnDefinition { Width = GridLength.Auto }
                    )
                    .ColumnSpacing(8)
                    .Children(
                        new TextBox()
                            .Grid(column: 0)
                            .MinHeight(38)
                            .PlaceholderText("https://www.youtube.com/watch?v=...")
                            .Text(x => x.Binding(() => vm.Link).TwoWay().UpdateSourceTrigger(UpdateSourceTrigger.PropertyChanged))
                            .IsEnabled(x => x.Binding(() => vm.IsBusy).Convert(b => !b))
                            .FontSize(14)
                            .Padding(new Thickness(12, 8, 12, 8))
                            .CornerRadius(new CornerRadius(6)),
                        new Button()
                            .Grid(column: 1)
                            .MinHeight(38) // compact tier; retains a full touch target
                            .Command(x => x.Binding(() => vm.PasteCommand))
                            .IsEnabled(x => x.Binding(() => vm.IsBusy).Convert(b => !b))
                            .Padding(new Thickness(12, 8, 12, 8))
                            .CornerRadius(new CornerRadius(6))
                            .Content(
                                new StackPanel()
                                    .Orientation(Orientation.Horizontal)
                                    .Spacing(8)
                                    .Children(
                                        new FontIcon().Glyph("\uE77F").FontSize(14),
                                        new TextBlock().Text("Klistra in").FontSize(14).FontWeight(FontWeights.Medium)
                                    )
                            )
                    )
            );
    }

    private static StackPanel BuildSavePathField(MainViewModel vm)
    {
        return new StackPanel()
            .Spacing(4)
            .VerticalAlignment(VerticalAlignment.Top)
            .Children(
                new TextBlock()
                    .Text("Spara till mapp")
                    .FontSize(14)
                    .FontWeight(FontWeights.Medium),
                new TextBox()
                    .MinHeight(38)
                    .PlaceholderText("Standard / Arbetskatalog (Musik)")
                    .Text(x => x.Binding(() => vm.SavePathDisplay))
                    .IsReadOnly(true)
                    .IsEnabled(x => x.Binding(() => vm.IsBusy).Convert(b => !b))
                    .FontSize(14)
                    .Padding(new Thickness(12, 8, 12, 8))
                    .CornerRadius(new CornerRadius(6)),
                // Two equal half-width buttons below the input: "Byt" (pick folder,
                // disabled while busy) and "Öppna" (always visible + enabled — opening
                // the save folder is harmless even mid-download; SavePath/MyMusic
                // fallback inside the VM).
                new Grid()
                    .MinHeight(36)
                    .ColumnDefinitions(
                        new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) },
                        new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) }
                    )
                    .ColumnSpacing(8)
                    .Children(
                        SharedSettingsUi.WithTip(
                            new Button()
                                .Grid(column: 0)
                                .MinHeight(36) // compact tier; retains a full touch target
                                .HorizontalAlignment(HorizontalAlignment.Stretch)
                                .Command(x => x.Binding(() => vm.BrowseCommand))
                                .IsEnabled(x => x.Binding(() => vm.IsBusy).Convert(b => !b))
                                .Padding(new Thickness(12, 8, 12, 8))
                                .CornerRadius(new CornerRadius(6))
                                .Content(
                                    new StackPanel()
                                        .Orientation(Orientation.Horizontal)
                                        .Spacing(8)
                                        .HorizontalAlignment(HorizontalAlignment.Center)
                                        .Children(
                                            new FontIcon().Glyph("\uED25").FontSize(14),
                                            new TextBlock().Text("Byt").FontSize(14).FontWeight(FontWeights.Medium)
                                        )
                                ),
                            "Byt mapp"),
                        SharedSettingsUi.WithTip(
                            new Button()
                                .Grid(column: 1)
                                .MinHeight(36)
                                .HorizontalAlignment(HorizontalAlignment.Stretch)
                                .Command(x => x.Binding(() => vm.OpenFolderCommand))
                                .Padding(new Thickness(12, 8, 12, 8))
                                .CornerRadius(new CornerRadius(6))
                                .Content(
                                    new StackPanel()
                                        .Orientation(Orientation.Horizontal)
                                        .Spacing(8)
                                        .HorizontalAlignment(HorizontalAlignment.Center)
                                        .Children(
                                            new FontIcon().Glyph("\uED25").FontSize(14),
                                            new TextBlock().Text("Öppna").FontSize(14).FontWeight(FontWeights.Medium)
                                        )
                                ),
                            "Öppna mapp")
                    )
            );
    }

    /// <summary>Compact ljud/video choice: a 2-column segmented control where the
    /// selected option uses the accent surface and the other stays neutral.</summary>
    private static Grid BuildSimpleFormatToggle(MainViewModel vm)
    {
        var accent = ThemeResource.Get<Brush>("VpAccentBrush");
        var accentBg = ThemeResource.Get<Brush>("VpAccentBgBrush");
        var accentBorder = ThemeResource.Get<Brush>("VpAccentBorderBrush");
        var surface = ThemeResource.Get<Brush>("VpSurfaceBrush");
        var stroke = ThemeResource.Get<Brush>("VpSurfaceStrokeBrush");
        var secondary = ThemeResource.Get<Brush>("VpTextSecondaryBrush");
        var textPrimary = ThemeResource.Get<Brush>("TextFillColorPrimaryBrush");

        Button BuildChoice(string label, string glyph, System.Windows.Input.ICommand command)
        {
            var btn = new Button()
                .Height(40)
                .HorizontalAlignment(HorizontalAlignment.Stretch)
                .Padding(new Thickness(16, 10, 16, 10))
                .CornerRadius(new CornerRadius(8))
                .Background(x => x.Binding(() =>
                {
                    var selected = command == vm.ChooseAudioCommand ? vm.IsAudioSelected : vm.IsVideoSelected;
                    return selected ? accentBg : surface;
                }))
                .BorderBrush(x => x.Binding(() =>
                {
                    var selected = command == vm.ChooseAudioCommand ? vm.IsAudioSelected : vm.IsVideoSelected;
                    return selected ? accentBorder : stroke;
                }))
                .BorderThickness(new Thickness(2))
                .Command(command)
                .IsEnabled(x => x.Binding(() => vm.IsBusy).Convert(b => !b));

            // Set automation name for accessibility
            AutomationProperties.SetName(btn, label);

            btn.Content(
                new StackPanel()
                    .Orientation(Orientation.Horizontal)
                    .Spacing(10)
                    .HorizontalAlignment(HorizontalAlignment.Center)
                    .VerticalAlignment(VerticalAlignment.Center)
                    .Children(
                        new FontIcon().Glyph(glyph).FontSize(18).Foreground(x => x.Binding(() =>
                        {
                            var selected = command == vm.ChooseAudioCommand ? vm.IsAudioSelected : vm.IsVideoSelected;
                            return selected ? accent : secondary;
                        })),
                        new TextBlock()
                            .Text(label)
                            .FontSize(15)
                            .FontWeight(FontWeights.SemiBold)
                            .Foreground(x => x.Binding(() =>
                            {
                                var selected = command == vm.ChooseAudioCommand ? vm.IsAudioSelected : vm.IsVideoSelected;
                                return selected ? textPrimary : secondary;
                            }))
                            .VerticalAlignment(VerticalAlignment.Center)
                    ));

            return btn;
        }

        return new Grid()
            .VerticalAlignment(VerticalAlignment.Top)
            .ColumnDefinitions(
                new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) },
                new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) })
            .ColumnSpacing(12)
            .Children(
                BuildChoice("Ljud", "\uE7F6", vm.ChooseAudioCommand).Grid(column: 0),
                BuildChoice("Video", "\uE714", vm.ChooseVideoCommand).Grid(column: 1));
    }

    /// <summary>S4 status/progress slot (fixed 44 px, present in every state): one thin
    /// determinate bar (indeterminate until the total is known) + ONE status line +
    /// right-aligned Avbryt. Errors render here as red ellipsized text (assertive live
    /// region); success as green "Nedladdning slutförd"; idle as the hint.</summary>
    private static UIElement BuildStatusSlot(MainViewModel vm)
    {
        // Polite live region (#55): the visible status embeds the percent, which changes
        // every tick — the live region binds to the phase-only text on a transparent
        // element in the same cell (no layout impact). Screen readers announce each
        // phase once, never the percent.
        var progressPhaseLive = new TextBlock()
            .Grid(row: 1, column: 0)
            .Text(x => x.Binding(() => vm.ProgressPhase))
            .Opacity(0);
        AutomationProperties.SetLiveSetting(progressPhaseLive, AutomationLiveSetting.Polite);

        // Plain status line (idle/downloading): hidden on success (successText takes
        // over) and on error (errorText takes over) — ShowPlainStatus keeps the three
        // mutually exclusive.
        var statusText = new TextBlock()
            .Grid(row: 1, column: 0)
            .FontSize(12)
            .TextTrimming(TextTrimming.CharacterEllipsis)
            .Text(x => x.Binding(() => vm.ProgressLabel))
            .Foreground(ThemeResource.Get<Brush>("VpTextSecondaryBrush"))
            .Visibility(x => x.Binding(() => vm.ShowPlainStatus).Convert(show => show ? Visibility.Visible : Visibility.Collapsed));
        // (The idle hint is the default ProgressLabel; it returns after a reset/error-clear.)

        // Success variant: green "Nedladdning slutförd".
        var successText = new TextBlock()
            .Grid(row: 1, column: 0)
            .FontSize(12)
            .TextTrimming(TextTrimming.CharacterEllipsis)
            .Text("Nedladdning slutförd")
            .Foreground(ThemeResource.Get<Brush>("VpSuccessBrush"))
            .Visibility(x => x.Binding(() => vm.IsFinishedNotBusy).Convert(f => f ? Visibility.Visible : Visibility.Collapsed));

        // Error variant: red ellipsized text, assertive live region (#55).
        var errorText = new TextBlock()
            .Grid(row: 1, column: 0)
            .FontSize(12)
            .TextTrimming(TextTrimming.CharacterEllipsis)
            .Text(x => x.Binding(() => vm.Error))
            .Foreground(ThemeResource.Get<Brush>("VpErrorBrush"))
            .Visibility(x => x.Binding(() => vm.Error).Convert(err => string.IsNullOrEmpty(err) ? Visibility.Collapsed : Visibility.Visible));
        AutomationProperties.SetLiveSetting(errorText, AutomationLiveSetting.Assertive);

        return new Grid()
            .RowDefinitions(
                new RowDefinition { Height = new GridLength(4) },  // progress bar
                new RowDefinition { Height = new GridLength(1, GridUnitType.Star) } // status line
            )
            .RowSpacing(6)
            .ColumnDefinitions(
                new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) },
                new ColumnDefinition { Width = GridLength.Auto }
            )
            .ColumnSpacing(8)
            .Children(
                new ProgressBar()
                    .Grid(row: 0, column: 0, columnSpan: 2)
                    .Height(4)
                    .CornerRadius(new CornerRadius(2))
                    .Maximum(100)
                    .Value(x => x.Binding(() => vm.ProgressPercent))
                    .IsIndeterminate(x => x.Binding(() => vm.IsProgressIndeterminate))
                    .Visibility(x => x.Binding(() => vm.ShowProgress).Convert(show => show ? Visibility.Visible : Visibility.Collapsed)),
                progressPhaseLive,
                statusText,
                successText,
                errorText,
                new Button()
                    .Grid(row: 1, column: 1)
                    .MinHeight(32) // target size: compact tier (a11y #54)
                    .Padding(new Thickness(10, 6, 10, 6))
                    .CornerRadius(new CornerRadius(6))
                    .Command(x => x.Binding(() => vm.StopDownloadCommand))
                    .Visibility(x => x.Binding(() => vm.IsBusy).Convert(b => b ? Visibility.Visible : Visibility.Collapsed))
                    .Content(
                        new StackPanel()
                            .Orientation(Orientation.Horizontal)
                            .Spacing(4)
                            .Children(
                                new FontIcon().Glyph("\uE711").FontSize(12),
                                new TextBlock().Text("Avbryt").FontSize(12)
                            )
                    )
            );
    }

    /// <summary>S5 action row (fixed 48 px): the accent download button in idle/
    /// downloading/error (retry), a single stretched "Öppna fil" accent button on
    /// success. "Öppna mapp" lives permanently in the save-path row, so the success
    /// state needs no second button — and nothing here collapses or expands.</summary>
    private static UIElement BuildActionRow(MainViewModel vm)
    {
        return new Grid()
            .Children(
                // Download / retry button (visible when not finished)
                new Button()
                    .Height(44)
                    .HorizontalAlignment(HorizontalAlignment.Stretch)
                    .CornerRadius(new CornerRadius(8))
                    .Style(ThemeResource.Get<Style>("VpAccentButtonStyle"))
                    .Command(x => x.Binding(() => vm.DownloadCommand))
                    .IsEnabled(x => x.Binding(() => vm.CanDownload))
                    .Visibility(x => x.Binding(() => vm.IsFinishedNotBusy).Convert(f => f ? Visibility.Collapsed : Visibility.Visible))
                    .Content(
                        new Grid()
                            .Children(
                                // Busy state
                                new StackPanel()
                                    .Orientation(Orientation.Horizontal)
                                    .Spacing(8)
                                    .HorizontalAlignment(HorizontalAlignment.Center)
                                    .VerticalAlignment(VerticalAlignment.Center)
                                    .Visibility(x => x.Binding(() => vm.IsBusy).Convert(b => b ? Visibility.Visible : Visibility.Collapsed))
                                    .Children(
                                        new ProgressRing()
                                            .Width(18)
                                            .Height(18)
                                            .IsActive(true)
                                            .Foreground(ThemeResource.Get<Brush>("VpAccentFgBrush")),
                                        new TextBlock()
                                            .Text("Laddar ner & konverterar...")
                                            .FontSize(16)
                                            .FontWeight(FontWeights.SemiBold)
                                            .VerticalAlignment(VerticalAlignment.Center)
                                    ),

                                // Normal ready state
                                new StackPanel()
                                    .Orientation(Orientation.Horizontal)
                                    .Spacing(8)
                                    .HorizontalAlignment(HorizontalAlignment.Center)
                                    .VerticalAlignment(VerticalAlignment.Center)
                                    .Visibility(x => x.Binding(() => vm.IsBusy).Convert(b => b ? Visibility.Collapsed : Visibility.Visible))
                                    .Children(
                                        new FontIcon()
                                            .Glyph("\uE896")
                                            .FontSize(16),
                                        new TextBlock()
                                            .Text(x => x.Binding(() => vm.DownloadButtonText))
                                            .FontSize(16)
                                            .FontWeight(FontWeights.SemiBold)
                                            .VerticalAlignment(VerticalAlignment.Center)
                                    )
                            )
                    ),

                // Finished state: single stretched accent "Öppna fil" (always present,
                // disabled when no destination file is known — fixed height invariant).
                new Button()
                    .Height(44)
                    .HorizontalAlignment(HorizontalAlignment.Stretch)
                    .CornerRadius(new CornerRadius(8))
                    .Style(ThemeResource.Get<Style>("VpAccentButtonStyle"))
                    .Command(x => x.Binding(() => vm.OpenFileCommand))
                    .IsEnabled(x => x.Binding(() => vm.HasDestinationFile))
                    .Visibility(x => x.Binding(() => vm.IsFinishedNotBusy).Convert(f => f ? Visibility.Visible : Visibility.Collapsed))
                    .Content(
                        new StackPanel()
                            .Orientation(Orientation.Horizontal)
                            .Spacing(8)
                            .HorizontalAlignment(HorizontalAlignment.Center)
                            .Children(
                                new FontIcon().Glyph("\uE7F3").FontSize(16),
                                new TextBlock().Text("Öppna fil").FontSize(14).FontWeight(FontWeights.SemiBold)
                            )
                    )
            );
    }
}