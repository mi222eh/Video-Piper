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
/// The simple app's single page: a compact one-off downloader (paste a link, pick MP3/MP4,
/// download) plus its own settings view (gear button). NO nav rail, NO title strip, NO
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
    /// the centered download card stack (missing-tools / error / link / save path /
    /// format / progress / download button).
    /// </summary>
    private Grid BuildDownloadView()
    {
        return new Grid()
            .DataContext(_vm)
            .Padding(new Thickness(24, 8, 24, 16))
            .RowDefinitions(
                new RowDefinition { Height = GridLength.Auto }, // Gear row
                new RowDefinition { Height = new GridLength(1, GridUnitType.Star) } // Content
            )
            .Children(
                BuildGearButton().Grid(row: 0),
                new ScrollViewer()
                    .Grid(row: 1)
                    .Content(
                        new Grid()
                            .MaxWidth(520)
                            .HorizontalAlignment(HorizontalAlignment.Center)
                            .VerticalAlignment(VerticalAlignment.Top)
                            .Padding(new Thickness(0, 24, 0, 24))
                            .RowSpacing(12)
                            .RowDefinitions(
                                new RowDefinition { Height = GridLength.Auto }, // Missing Tools Card
                                new RowDefinition { Height = GridLength.Auto }, // Error Card
                                new RowDefinition { Height = GridLength.Auto }, // Link Field
                                new RowDefinition { Height = GridLength.Auto }, // Save Path Field
                                new RowDefinition { Height = GridLength.Auto }, // Format Toggle (MP3/MP4)
                                new RowDefinition { Height = GridLength.Auto }, // Progress Card
                                new RowDefinition { Height = GridLength.Auto }  // Download Action Button
                            )
                            .Children(
                                BuildMissingToolsCard(_vm).Grid(row: 0),
                                BuildErrorCard(_vm).Grid(row: 1),
                                BuildLinkField(_vm).Grid(row: 2),
                                BuildSavePathField(_vm).Grid(row: 3),
                                BuildSimpleFormatToggle(_vm).Grid(row: 4),
                                BuildProgressCard(_vm).Grid(row: 5),
                                BuildDownloadButton(_vm).Grid(row: 6)
                            )
                    )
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
    /// The simple app's settings page (600×640 friendly): a clean header (icon back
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
                                .Text("Hämtar YouTube-videor som MP3 eller MP4 via sina egna lokala binärfiler.")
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
        // SyncSettingsContentWidth.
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
        SyncSettingsContentWidth(scroll, settingsContent);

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

    /// <summary>Keeps the settings scroll content at an explicit width = min(520,
    /// the ScrollViewer's laid-out width), centered. Inside a ScrollViewer the
    /// available width is unconstrained, so a MaxWidth+Stretch container can measure
    /// children at an oversized extent (unwrapped text / ToggleSwitch template
    /// MinWidth) and then center the overflow — the classic right-shift. An explicit
    /// Width synced to the viewport can never exceed it, so no overflow-centering
    /// offset is possible. The view is built lazily before the Grid is attached, so
    /// the width is only known after first layout — sync from ActualWidth on
    /// LayoutUpdated (ViewportWidth is unreliable in this Uno build) + SizeChanged.</summary>
    private static void SyncSettingsContentWidth(ScrollViewer sv, FrameworkElement content)
    {
        void Sync()
        {
            var available = sv.ActualWidth > 0 ? sv.ActualWidth : sv.ViewportWidth;
            var w = Math.Min(520, available);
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

    private static Border BuildErrorCard(MainViewModel vm)
    {
        // Assertive live region (#55): a download failure is a failure surface — announced
        // immediately, not queued behind polite speech.
        var errorText = new TextBlock()
            .Text(x => x.Binding(() => vm.Error))
            .FontSize(12)
            .TextWrapping(TextWrapping.Wrap)
            .VerticalAlignment(VerticalAlignment.Center);
        AutomationProperties.SetLiveSetting(errorText, AutomationLiveSetting.Assertive);

        return new Border()
            .CornerRadius(new CornerRadius(10))
            .Padding(new Thickness(14, 10, 14, 10))
            .Background(ThemeResource.Get<Brush>("VpErrorBgBrush"))
            .BorderBrush(ThemeResource.Get<Brush>("VpErrorBorderBrush"))
            .BorderThickness(new Thickness(1))
            .Visibility(x => x.Binding(() => vm.Error).Convert(err => string.IsNullOrEmpty(err) ? Visibility.Collapsed : Visibility.Visible))
            .Child(
                new StackPanel()
                    .Orientation(Orientation.Horizontal)
                    .Spacing(8)
                    .Children(
                        new FontIcon()
                            .Glyph("\uE783")
                            .FontSize(16)
                            .Foreground(ThemeResource.Get<Brush>("VpErrorBrush"))
                            .VerticalAlignment(VerticalAlignment.Center),
                        errorText
                    )
            );
    }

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
            .Spacing(8)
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
                            .PlaceholderText("https://www.youtube.com/watch?v=...")
                            .Text(x => x.Binding(() => vm.Link).TwoWay().UpdateSourceTrigger(UpdateSourceTrigger.PropertyChanged))
                            .IsEnabled(x => x.Binding(() => vm.IsBusy).Convert(b => !b))
                            .FontSize(14)
                            .Padding(new Thickness(12, 10, 12, 10))
                            .CornerRadius(new CornerRadius(6)),
                        new Button()
                            .Grid(column: 1)
                            .MinHeight(40) // target size: default tier (a11y #54)
                            .Command(x => x.Binding(() => vm.PasteCommand))
                            .IsEnabled(x => x.Binding(() => vm.IsBusy).Convert(b => !b))
                            .Padding(new Thickness(14, 10, 14, 10))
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
            .Spacing(8)
            .Children(
                new TextBlock()
                    .Text("Spara till mapp")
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
                            .PlaceholderText("Standard / Arbetskatalog (Musik)")
                            .Text(x => x.Binding(() => vm.SavePathDisplay))
                            .IsReadOnly(true)
                            .IsEnabled(x => x.Binding(() => vm.IsBusy).Convert(b => !b))
                            .FontSize(14)
                            .Padding(new Thickness(12, 10, 12, 10))
                            .CornerRadius(new CornerRadius(6)),
                        new Button()
                            .Grid(column: 1)
                            .MinHeight(40) // target size: default tier (a11y #54)
                            .Command(x => x.Binding(() => vm.BrowseCommand))
                            .IsEnabled(x => x.Binding(() => vm.IsBusy).Convert(b => !b))
                            .Padding(new Thickness(14, 10, 14, 10))
                            .CornerRadius(new CornerRadius(6))
                            .Content(
                                new StackPanel()
                                    .Orientation(Orientation.Horizontal)
                                    .Spacing(8)
                                    .Children(
                                        new FontIcon().Glyph("\uED25").FontSize(14),
                                        new TextBlock().Text("Bläddra").FontSize(14).FontWeight(FontWeights.Medium)
                                    )
                            )
                    )
            );
    }

    /// <summary>MP3/MP4 format switch for one-off downloads (ON = MP3, OFF = MP4).</summary>
    private static StackPanel BuildSimpleFormatToggle(MainViewModel vm)
    {
        return new StackPanel()
            .Spacing(8)
            .Children(
                new TextBlock()
                    .Text("Format")
                    .FontSize(12)
                    .Foreground(ThemeResource.Get<Brush>("VpTextSecondaryBrush")),
                new ToggleSwitch()
                    .IsOn(x => x.Binding(() => vm.IsAudioSelected).TwoWay())
                    .IsEnabled(x => x.Binding(() => vm.IsBusy).Convert(b => !b))
                    .OffContent("MP4 (video)")
                    .OnContent("MP3 (ljud)")
            );
    }

    private static Border BuildProgressCard(MainViewModel vm)
    {
        var progressLabel = new TextBlock()
            .Grid(column: 0)
            .Text(x => x.Binding(() => vm.ProgressLabel))
            .FontSize(14)
            .FontWeight(FontWeights.SemiBold);

        // Polite live region (#55): the visible label embeds the percent, which changes
        // every tick — the live region binds to the phase-only text on a transparent
        // element in the same Star column (no layout impact). Screen readers announce
        // each phase once, never the percent.
        var progressPhaseLive = new TextBlock()
            .Grid(column: 0)
            .Text(x => x.Binding(() => vm.ProgressPhase))
            .Opacity(0);
        AutomationProperties.SetLiveSetting(progressPhaseLive, AutomationLiveSetting.Polite);

        return new Border()
            .CornerRadius(new CornerRadius(12))
            .Padding(new Thickness(16))
            .Background(ThemeResource.Get<Brush>("VpSurfaceBrush"))
            .BorderBrush(ThemeResource.Get<Brush>("VpSurfaceStrokeBrush"))
            .BorderThickness(new Thickness(1))
            .Visibility(x => x.Binding(() => vm.ShowProgress).Convert(show => show ? Visibility.Visible : Visibility.Collapsed))
            .Child(
                new StackPanel()
                    .Spacing(8)
                    .Children(
                        new Grid()
                            .ColumnDefinitions(
                                new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) },
                                new ColumnDefinition { Width = GridLength.Auto }
                            )
                            .Children(
                                progressLabel,
                                progressPhaseLive,
                                new TextBlock()
                                    .Grid(column: 1)
                                    .Text(x => x.Binding(() => vm.ProgressSpeed))
                                    .FontSize(12)
                                    .Foreground(ThemeResource.Get<Brush>("VpTextSecondaryBrush"))
                                    .Visibility(x => x.Binding(() => vm.ProgressSpeed).Convert(s => string.IsNullOrEmpty(s) ? Visibility.Collapsed : Visibility.Visible))
                            ),
                        new ProgressBar()
                            .Height(6)
                            .CornerRadius(new CornerRadius(3))
                            .Maximum(100)
                            .Value(x => x.Binding(() => vm.ProgressPercent))
                            .IsIndeterminate(x => x.Binding(() => vm.IsProgressIndeterminate)),
                        new Grid()
                            .ColumnDefinitions(
                                new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) },
                                new ColumnDefinition { Width = GridLength.Auto }
                            )
                            .Children(
                                new TextBlock()
                                    .Grid(column: 0)
                                    .Text(x => x.Binding(() => vm.ProgressMessage))
                                    .FontSize(12)
                                    .TextTrimming(TextTrimming.CharacterEllipsis)
                                    .Foreground(ThemeResource.Get<Brush>("VpTextSecondaryBrush"))
                                    .VerticalAlignment(VerticalAlignment.Center)
                                    .Visibility(x => x.Binding(() => vm.ProgressMessage).Convert(m => string.IsNullOrEmpty(m) ? Visibility.Collapsed : Visibility.Visible)),
                                new Button()
                                    .Grid(column: 1)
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
                            )
                    )
            );
    }

    private static Grid BuildDownloadButton(MainViewModel vm)
    {
        return new Grid()
            .Children(
                // Download button (visible when not finished)
                new Button()
                    .Height(48)
                    .HorizontalAlignment(HorizontalAlignment.Stretch)
                    .CornerRadius(new CornerRadius(8))
                    .Style(ThemeResource.Get<Style>("VpAccentButtonStyle"))
                    .Command(x => x.Binding(() => vm.DownloadCommand))
                    .IsEnabled(x => x.Binding(() => vm.CanDownload))
                    .Visibility(x => x.Binding(() => vm.IsFinishedNotBusy).Convert(f => f ? Visibility.Collapsed : Visibility.Visible))
                    .Content(
                        new Grid()
                            .Children(
                                // Busy State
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

                                // Normal Ready State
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

                // Finished State: success card with Open file / Open folder / Download another
                new StackPanel()
                    .Spacing(8)
                    .Visibility(x => x.Binding(() => vm.IsFinishedNotBusy).Convert(f => f ? Visibility.Visible : Visibility.Collapsed))
                    .Children(
                        // Open file (when the finished path is known)
                        new Button()
                            .Height(40)
                            .HorizontalAlignment(HorizontalAlignment.Stretch)
                            .CornerRadius(new CornerRadius(8))
                            .Command(x => x.Binding(() => vm.OpenFileCommand))
                            .IsEnabled(x => x.Binding(() => vm.HasDestinationFile))
                            .Visibility(x => x.Binding(() => vm.HasDestinationFile).Convert(h => h ? Visibility.Visible : Visibility.Collapsed))
                            .Content(
                                new StackPanel()
                                    .Orientation(Orientation.Horizontal)
                                    .Spacing(8)
                                    .HorizontalAlignment(HorizontalAlignment.Center)
                                    .Children(
                                        new FontIcon().Glyph("\uE7F3").FontSize(14),
                                        new TextBlock().Text("Öppna fil").FontSize(14).FontWeight(FontWeights.SemiBold)
                                    )
                            ),
                        // Two-button row
                        new Grid()
                    .ColumnDefinitions(
                        new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) },
                        new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) }
                    )
                    .ColumnSpacing(8)
                    .Children(
                        new Button()
                            .Grid(column: 0)
                            .Height(48)
                            .HorizontalAlignment(HorizontalAlignment.Stretch)
                            .CornerRadius(new CornerRadius(8))
                            .Command(x => x.Binding(() => vm.OpenFolderCommand))
                            .Content(
                                new StackPanel()
                                    .Orientation(Orientation.Horizontal)
                                    .Spacing(8)
                                    .HorizontalAlignment(HorizontalAlignment.Center)
                                    .Children(
                                        new FontIcon().Glyph("\uED25").FontSize(16),
                                        new TextBlock().Text("Öppna mapp").FontSize(14).FontWeight(FontWeights.SemiBold)
                                    )
                            ),
                        new Button()
                            .Grid(column: 1)
                            .Height(48)
                            .HorizontalAlignment(HorizontalAlignment.Stretch)
                            .CornerRadius(new CornerRadius(8))
                            .Style(ThemeResource.Get<Style>("VpAccentButtonStyle"))
                            .Command(x => x.Binding(() => vm.ResetCommand))
                            .Content(
                                new StackPanel()
                                    .Orientation(Orientation.Horizontal)
                                    .Spacing(8)
                                    .HorizontalAlignment(HorizontalAlignment.Center)
                                    .Children(
                                        new FontIcon().Glyph("\uE73E").FontSize(16),
                                        new TextBlock().Text("Ladda ner en till").FontSize(14).FontWeight(FontWeights.SemiBold)
                                    )
                            )
                    )
                    )
            );
    }
}