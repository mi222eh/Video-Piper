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
    // Settings view state: which section is shown (0 = Utseende & Video, 1 = Verktyg, 2 = Om)
    // and the update-banner dismiss state.
    private int _settingsSection;
    private bool _settingsOpen;
    private Border? _updateBanner;
    private Action? _syncUpdateBanner;
    private bool _updateBannerDismissed;

    public MainPage()
    {
        // View models are registered as singletons in App.OnLaunched (Uno Hosting) and
        // resolved here from the shared provider.
        _vm = App.Host.Services.GetRequiredService<MainViewModel>();
        _settingsVm = App.Host.Services.GetRequiredService<SettingsViewModel>();
        _settingsVm.PropertyChanged += OnSettingsVmPropertyChanged;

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

        // App-update check: non-blocking, off the UI thread. The result surfaces as a
        // dismissible banner on the settings page (see SyncUpdateBanner). Silently
        // skipped for non-Velopack installs (dotnet run / portable).
        _ = _settingsVm.CheckAppAsync(interactive: false);
    }

    private void OnSettingsVmPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(SettingsViewModel.AppCheckStatus) or nameof(SettingsViewModel.AppBusy))
        {
            SyncUpdateBanner();
        }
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
    /// The simple app's settings page: header (Tillbaka + title + Kontrollera alla),
    /// a section nav (Utseende & Video / Verktyg / Om) and a scrollable card stack.
    /// NO library card / delete-mode toggle — one-off downloads have no library.
    /// </summary>
    private Grid BuildSettingsView()
    {
        var header = new Grid()
            .ColumnDefinitions(
                new ColumnDefinition { Width = GridLength.Auto },
                new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) },
                new ColumnDefinition { Width = GridLength.Auto }
            )
            .ColumnSpacing(12)
            .Children(
                new Button()
                    .Grid(column: 0)
                    .MinHeight(40) // target size: default tier (a11y #54)
                    .VerticalAlignment(VerticalAlignment.Top)
                    .Padding(new Thickness(12, 8, 12, 8))
                    .CornerRadius(new CornerRadius(6))
                    .Command(new RelayCommand(() => { ToggleSettings(); return Task.CompletedTask; }))
                    .Content(
                        new StackPanel()
                            .Orientation(Orientation.Horizontal)
                            .Spacing(8)
                            .Children(
                                new FontIcon().Glyph("\uE72B").FontSize(12),
                                new TextBlock().Text("Tillbaka").FontSize(14).FontWeight(FontWeights.SemiBold)
                            )
                    ),
                new StackPanel()
                    .Grid(column: 1)
                    .Spacing(4)
                    .Children(
                        new TextBlock()
                            .Text("Inställningar")
                            .FontSize(20)
                            .FontWeight(FontWeights.SemiBold),
                        new TextBlock()
                            .Text("Appen använder egna binärfiler för yt-dlp och ffmpeg – systemets används aldrig. Uppdateringar kontrolleras automatiskt en gång per dag i bakgrunden, eller manuellt via knapparna nedan.")
                            .FontSize(12)
                            .TextWrapping(TextWrapping.Wrap)
                            .Foreground(ThemeResource.Get<Brush>("VpTextSecondaryBrush"))
                    ),
                new Button()
                    .Grid(column: 2)
                    .MinHeight(40) // target size: default tier (a11y #54)
                    .VerticalAlignment(VerticalAlignment.Top)
                    .Padding(new Thickness(14, 9, 14, 9))
                    .CornerRadius(new CornerRadius(6))
                    .Style(ThemeResource.Get<Style>("VpAccentButtonStyle"))
                    .Command(x => x.Binding(() => _settingsVm.CheckAllCommand))
                    .Content(
                        new StackPanel()
                            .Orientation(Orientation.Horizontal)
                            .Spacing(8)
                            .Children(
                                new FontIcon().Glyph("\uE895").FontSize(12),
                                new TextBlock().Text(x => x.Binding(() => _settingsVm.CheckAllText)).FontSize(14).FontWeight(FontWeights.SemiBold)
                            )
                    )
            );

        // In-page section nav (Fluent settings-pane convention): Utseende & Video / Verktyg / Om.
        var appearanceStack = new StackPanel()
            .Spacing(12)
            .Children(BuildAppearanceCard());
        var toolsStack = new StackPanel()
            .Spacing(12)
            .Children(SharedSettingsUi.BuildToolCard(_settingsVm.YtDlp), SharedSettingsUi.BuildToolCard(_settingsVm.Ffmpeg), SharedSettingsUi.BuildAppUpdateCard(_settingsVm), BuildUpdateBanner());
        var aboutStack = new StackPanel()
            .Spacing(12)
            .Children(
                new Border()
                    .CornerRadius(new CornerRadius(10))
                    .Padding(new Thickness(12, 10, 12, 10))
                    .Background(ThemeResource.Get<Brush>("VpSurfaceBrush"))
                    .BorderBrush(ThemeResource.Get<Brush>("VpSurfaceStrokeBrush"))
                    .BorderThickness(new Thickness(1))
                    .Child(
                        new StackPanel()
                            .Spacing(4)
                            .Children(
                                new TextBlock().Text("Om").FontSize(14).FontWeight(FontWeights.SemiBold),
                                new TextBlock()
                                    .Text("Video Piper Enkel hämtar MP3 och MP4 via sina egna binärfiler (yt-dlp, ffmpeg).")
                                    .FontSize(12)
                                    .TextWrapping(TextWrapping.Wrap)
                                    .Foreground(ThemeResource.Get<Brush>("VpTextSecondaryBrush")),
                                new TextBlock()
                                    .Text(x => x.Binding(() => _settingsVm.AppInstalledText))
                                    .FontSize(12)
                                    .Foreground(ThemeResource.Get<Brush>("VpTextSecondaryBrush"))
                            )
                    ));

        var stacks = new[] { appearanceStack, toolsStack, aboutStack };
        var sectionNames = new[] { "Utseende & Video", "Verktyg", "Om" };
        var sectionButtons = new Button[sectionNames.Length];
        for (var i = 0; i < sectionNames.Length; i++)
        {
            var index = i;
            sectionButtons[i] = new Button()
                .MinHeight(40) // target size: default tier (a11y #54)
                .Padding(new Thickness(12, 8, 12, 8))
                .CornerRadius(new CornerRadius(6))
                .HorizontalContentAlignment(HorizontalAlignment.Left)
                .Command(new RelayCommand(() => { _settingsSection = index; SyncSettingsSection(); return Task.CompletedTask; }))
                .Content(new TextBlock().Text(sectionNames[i]).FontSize(14).FontWeight(FontWeights.SemiBold));
        }

        void SyncSettingsSection()
        {
            for (var i = 0; i < stacks.Length; i++)
            {
                stacks[i].Visibility = i == _settingsSection ? Visibility.Visible : Visibility.Collapsed;
                sectionButtons[i].Background = i == _settingsSection
                    ? SharedSettingsUi.BrushFromResource("VpAccentBgBrush", VpColors.AccentTint(0x22))
                    : new SolidColorBrush(Colors.Transparent);
            }
        }

        SyncSettingsSection();

        return new Grid()
            .DataContext(_settingsVm)
            .Padding(new Thickness(24, 8, 24, 16))
            .ColumnDefinitions(
                new ColumnDefinition { Width = GridLength.Auto },
                new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) }
            )
            .ColumnSpacing(16)
            .RowSpacing(12)
            .RowDefinitions(
                new RowDefinition { Height = GridLength.Auto },
                new RowDefinition { Height = new GridLength(1, GridUnitType.Star) }
            )
            .Children(
                header.Grid(row: 0, column: 0, columnSpan: 2),
                new StackPanel()
                    .Grid(row: 1, column: 0)
                    .Width(160)
                    .Spacing(4)
                    .VerticalAlignment(VerticalAlignment.Top)
                    .Children(sectionButtons),
                new ScrollViewer()
                    .Grid(row: 1, column: 1)
                    .VerticalScrollBarVisibility(ScrollBarVisibility.Auto)
                    .HorizontalScrollBarVisibility(ScrollBarVisibility.Disabled)
                    .Content(
                        new StackPanel()
                            .MaxWidth(640)
                            .HorizontalAlignment(HorizontalAlignment.Center)
                            .VerticalAlignment(VerticalAlignment.Top)
                            .Padding(new Thickness(0, 0, 0, 16))
                            .Spacing(12)
                            .Children(stacks)
                    )
            );
    }

    /// <summary>Utseende & Video card: dark-mode toggle + resolution/framerate combos.</summary>
    private Border BuildAppearanceCard()
    {
        var themeToggle = new ToggleSwitch()
            .IsOn(x => x.Binding(() => _settingsVm.IsDark).TwoWay())
            .OffContent("Ljust läge")
            .OnContent("Mörkt läge");

        var resolutionCombo = new ComboBox()
            .ItemsSource(SettingsViewModel.ResolutionLabels)
            .SelectedIndex(x => x.Binding(() => _settingsVm.ResolutionIndex).TwoWay())
            .Width(140);

        var framerateCombo = new ComboBox()
            .ItemsSource(SettingsViewModel.FramerateLabels)
            .SelectedIndex(x => x.Binding(() => _settingsVm.FramerateIndex).TwoWay())
            .Width(140);

        return new Border()
            .DataContext(_settingsVm)
            .CornerRadius(new CornerRadius(10))
            .Padding(new Thickness(12, 10, 12, 10))
            .Background(ThemeResource.Get<Brush>("VpSurfaceBrush"))
            .BorderBrush(ThemeResource.Get<Brush>("VpSurfaceStrokeBrush"))
            .BorderThickness(new Thickness(1))
            .Child(
                new StackPanel()
                    .Spacing(8)
                    .Children(
                        new Grid()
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
                                    .Child(
                                        new FontIcon()
                                            .Glyph("\uE771")
                                            .FontSize(16)
                                            .Foreground(ThemeResource.Get<Brush>("VpAccentBrush"))
                                            .HorizontalAlignment(HorizontalAlignment.Center)
                                            .VerticalAlignment(VerticalAlignment.Center)
                                    ),
                                new StackPanel()
                                    .Grid(column: 1)
                                    .Spacing(4)
                                    .Children(
                                        new TextBlock().Text("Utseende & Video").FontSize(14).FontWeight(FontWeights.SemiBold),
                                        new TextBlock().Text("Tema samt video-kvalitet och bildfrekvens för nya nedladdningar.")
                                            .FontSize(12)
                                            .TextWrapping(TextWrapping.Wrap)
                                            .Foreground(ThemeResource.Get<Brush>("VpTextSecondaryBrush"))
                                    )
                            ),
                        SharedSettingsUi.BuildSettingRow("Mörkt läge", themeToggle),
                        SharedSettingsUi.BuildSettingRow("Upplösning", resolutionCombo),
                        SharedSettingsUi.BuildSettingRow("Bildfrekvens", framerateCombo)
                    )
            );
    }

    /// <summary>
    /// Builds the app-update banner (dismissible, non-modal) via the shared builder and
    /// mirrors its state from the SettingsViewModel.
    /// </summary>
    private Border BuildUpdateBanner()
    {
        (_updateBanner, _syncUpdateBanner) = SharedSettingsUi.BuildUpdateBanner(
            _settingsVm,
            onDismiss: () => _updateBannerDismissed = true);
        return _updateBanner;
    }

    /// <summary>Mirrors the VM's app-update state into the banner.</summary>
    private void SyncUpdateBanner()
    {
        if (_updateBannerDismissed || _syncUpdateBanner is null)
        {
            if (_updateBanner is { } b)
            {
                b.Visibility = Visibility.Collapsed;
            }
            return;
        }

        _syncUpdateBanner();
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