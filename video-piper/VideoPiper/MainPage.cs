using Microsoft.UI;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
// WinUI 3 keeps the live-region enum in the Automation.Peers namespace (not LiveSettingState).
using AutomationLiveSetting = Microsoft.UI.Xaml.Automation.Peers.AutomationLiveSetting;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Data;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using VideoPiper.Models;
using VideoPiper.Services;
using VideoPiper.ViewModels;

namespace VideoPiper;

public sealed partial class MainPage : Page
{
    private readonly Grid _simpleView;
    private readonly Grid _libraryView;
    private readonly Grid _burnView;
    private readonly Grid _settingsView;
    private readonly ShellViewModel _shell;
    private readonly MainViewModel _simpleVm;
    private readonly LibraryViewModel _libraryVm;
    private readonly SettingsViewModel _settingsVm;
    private readonly CdBurnViewModel _burnVm;
    // Not readonly: assigned when the library view is first built (lazy mode init, #40).
    private TextBox? _searchBox;
    // Collection list + tile grid (grid mode) and the settings section index. The
    // list/grid toggle swaps their visibility in code (D1: no markup visibility games).
    private ListView? _libraryList;
    private GridView? _gridView;
    private int _settingsSection;
    // App-update banner state (built once from the SettingsViewModel).
    private Border? _updateBanner;
    private bool _updateBannerDismissed;
    // Persistent player (media-app shell): the video host (theater surface, a child of
    // the content column), the bottom player bar, the dock band (queue/error InfoBars +
    // bar) and the queue drawer host. SyncPlayerDock / SyncTheater / SyncDockState
    // toggle their visibility from code (D1 lesson).
    private Grid _playerVideoHost;
    private Border _playerBar;
    private Grid _playerDockHost;
    private InfoBar _queueInfoBar = null!;
    private InfoBar _errorInfoBar = null!;
    private Grid _queueDrawerHost;
    // Bar faces / control groups SyncDockState flips (assigned in BuildPlayer).
    private StackPanel _playerIdle;
    private StackPanel _playerNowPlaying;
    private Grid _playerTransport;
    private StackPanel _playerControls;
    private StackPanel _playerKindSwitch;
    private Button _errorRetryButton = null!;
    // Theater mode (video-hero): the video host fills the content region while watching
    // and the browse content collapses. Driven entirely from code (SyncTheater) —
    // never a markup visibility binding (E2E D1 lesson).
    private bool _theaterMode;
    private bool _theaterActive;
    private bool _theaterShown;
    private Button? _theaterToggleButton;
    private Button? _theaterExpandButton;


    public MainPage()
    {
        _shell = new ShellViewModel();
        // View models are registered as singletons in App.OnLaunched (Uno Hosting) and
        // resolved here from the shared provider (the app uses frame navigation, not
        // Uno.Extensions Navigation, so the page pulls them from the container).
        _simpleVm = App.Host.Services.GetRequiredService<MainViewModel>();
        _libraryVm = App.Host.Services.GetRequiredService<LibraryViewModel>();
        _settingsVm = App.Host.Services.GetRequiredService<SettingsViewModel>();
        _settingsVm.PropertyChanged += OnSettingsVmPropertyChanged;
        _burnVm = App.Host.Services.GetRequiredService<CdBurnViewModel>();
        // Row-menu delete confirmation lives in the UI layer (consequence-named dialog);
        // the VM asks through this pluggable hook.
        LibraryViewModel.DeleteConfirmationHook = ConfirmDeleteAsync;

        // Lazy mode init (#40): the views are empty slots until their mode is
        // first activated - SyncModeViews builds the content and starts the
        // view model's work on first use, so startup no longer touches IMAPI2
        // or the library collection for modes that are not shown.
        _simpleView = new Grid();
        _libraryView = new Grid();
        _burnView = new Grid();
        _settingsView = new Grid();

        // Media-app shell: 88px nav rail (left, full height) + 48px title strip (top) +
        // the mode views (center) + the persistent player dock (bottom: queue/error
        // InfoBars + player bar). The video surface is a child of the content column and
        // is revealed by theater mode (SyncTheater) — theater stays the primary player.
        BuildPlayer(_libraryVm, ExitTheater);
        _queueDrawerHost = new Grid();
        // The drawer's bindings resolve against this DataContext (it lives outside every
        // mode view — same reason as the player hosts below).
        _queueDrawerHost.DataContext(_libraryVm);

        var viewHost = new Grid()
            .Children(
                _simpleView,
                _libraryView,
                _burnView,
                _settingsView,
                _playerVideoHost
            );

        var root = new Grid()
            .ColumnDefinitions(
                new ColumnDefinition { Width = new GridLength(88) },  // Nav rail
                new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) } // Content column
            )
            .RowDefinitions(
                new RowDefinition { Height = new GridLength(48) }, // Title strip
                new RowDefinition { Height = new GridLength(1, GridUnitType.Star) }, // Content
                new RowDefinition { Height = GridLength.Auto } // Player dock
            )
            .Children(
                BuildNavRail(_shell, _libraryVm).Grid(row: 0, rowSpan: 2, column: 0),
                BuildTitleStrip(_shell, _simpleVm, _libraryVm).Grid(row: 0, column: 1),
                viewHost.Grid(row: 1, column: 1),
                _playerDockHost.Grid(row: 2, column: 0, columnSpan: 2),
                _queueDrawerHost.Grid(row: 1, column: 1)
            );

        this
            .Background(ThemeResource.Get<Brush>("VpBgBrush"))
            .Content(root);

        // Global keyboard accelerators (#52): work regardless of focus, so keyboard-only
        // users reach search, the queue panel, settings and the theme without hunting for
        // buttons. Each also has an AccessKey (Alt+letter) on its on-screen control.
        var searchAccelerator = new KeyboardAccelerator { Key = Windows.System.VirtualKey.F, Modifiers = Windows.System.VirtualKeyModifiers.Control };
        searchAccelerator.Invoked += (_, e) =>
        {
            _searchBox?.Focus(FocusState.Programmatic);
            e.Handled = true;
        };
        var queueAccelerator = new KeyboardAccelerator { Key = Windows.System.VirtualKey.Q, Modifiers = Windows.System.VirtualKeyModifiers.Control };
        queueAccelerator.Invoked += (_, e) =>
        {
            _libraryVm.ToggleQueuePanelCommand.Execute(null);
            e.Handled = true;
        };
        var settingsAccelerator = new KeyboardAccelerator { Key = Windows.System.VirtualKey.I, Modifiers = Windows.System.VirtualKeyModifiers.Control };
        settingsAccelerator.Invoked += (_, e) =>
        {
            _shell.ToggleSettingsCommand.Execute(null);
            e.Handled = true;
        };
        var themeAccelerator = new KeyboardAccelerator { Key = Windows.System.VirtualKey.T, Modifiers = Windows.System.VirtualKeyModifiers.Control };
        themeAccelerator.Invoked += (_, e) =>
        {
            _shell.ToggleThemeCommand.Execute(null);
            e.Handled = true;
        };
        KeyboardAccelerators.Add(searchAccelerator);
        KeyboardAccelerators.Add(queueAccelerator);
        KeyboardAccelerators.Add(settingsAccelerator);
        KeyboardAccelerators.Add(themeAccelerator);

        SyncModeViews();
        _shell.PropertyChanged += OnShellPropertyChanged;
        _libraryVm.PropertyChanged += OnLibraryVmPropertyChanged;
        // Theater mode (#76 video-hero): a VM "Spela" on VIDEO content expands the
        // player to the main screen area. Audio-only playback keeps the compact bar —
        // and if theater is still open from a video edition (the MP3/MP4 switch can
        // flip the kind mid-playback), it is left here instead of playing audio
        // inside the full-region black video host. The docked TryPlay wiring stays
        // inside BuildPlayer; the playback-state promotion for the bar's ▶ (which
        // never raises PlaybackRequested) lives there.
        _libraryVm.PlaybackRequested += () =>
        {
            if (_libraryVm.PlayerKind != MediaKind.Video)
            {
                if (_theaterMode)
                {
                    _theaterMode = false;
                    App.PostToUiThread(SyncTheater);
                }
                return;
            }
            _theaterMode = true;
            App.PostToUiThread(SyncTheater);
        };

        // MainViewModel's init stays eager: it applies the persisted theme,
        // which must be in place before any view is shown. The library and
        // burn view models start their work when their mode is first
        // activated (#40).
        _ = _simpleVm.InitializeAsync();

        // App-update check: non-blocking, off the UI thread. The result surfaces as a
        // dismissible banner on the settings page (see SyncUpdateBanner). Silently
        // skipped for non-Velopack installs (dotnet run / portable).
        _ = _settingsVm.CheckAppAsync(interactive: false);
    }

    private void OnShellPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(ShellViewModel.IsSimple) or nameof(ShellViewModel.IsLibrary) or nameof(ShellViewModel.IsBurn) or nameof(ShellViewModel.SettingsOpen))
        {
            // Leaving library mode (or opening settings) always exits theater.
            if (!_shell.IsLibrary || _shell.SettingsOpen)
            {
                _theaterMode = false;
            }
            SyncModeViews();
        }
    }

    // The queue drawer is driven by the library VM's queue state (the same properties
    // the title-strip queue icon mirrors): visible only in library mode with entries.
    private void OnLibraryVmPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(LibraryViewModel.HasQueueEntries) or nameof(LibraryViewModel.QueuePanelOpen))
        {
            SyncQueueDrawer();
        }

        // Theater exits when the player is cleared (close/deselect) or the source goes away.
        if (e.PropertyName is nameof(LibraryViewModel.PlayerTitle) or nameof(LibraryViewModel.PlayerSourceUri))
        {
            if (!_libraryVm.IsPlayerVisible)
            {
                _theaterMode = false;
            }
            SyncTheater();
        }

        // A missing-file prompt is a player-area state: give it the theater surface so its
        // Ladda ner / Strömma actions have a full-width home (the dock bar can't carry
        // them). SyncTheater decides whether theater stays.
        if (e.PropertyName is nameof(LibraryViewModel.ShowMissingPrompt)
            && _libraryVm.ShowMissingPrompt
            && _shell.IsLibrary
            && !_shell.SettingsOpen)
        {
            _theaterMode = true;
        }

        // The dock reports queue/error state and the bar's faces — all code-driven (D1).
        if (e.PropertyName is nameof(LibraryViewModel.IsQueueActive)
            or nameof(LibraryViewModel.Error)
            or nameof(LibraryViewModel.HasFailedItems)
            or nameof(LibraryViewModel.PlayerCanSwitchKind)
            or nameof(LibraryViewModel.PlayerIsVideo)
            or nameof(LibraryViewModel.IsPlayerVisible))
        {
            SyncDockState();
        }
    }

    private void SyncModeViews()
    {
        if (_shell.SettingsOpen)
        {
            EnsureSettingsViewBuilt();
            _simpleView.Visibility = Visibility.Collapsed;
            _libraryView.Visibility = Visibility.Collapsed;
            _burnView.Visibility = Visibility.Collapsed;
            _settingsView.Visibility = Visibility.Visible;
            SyncPlayerDock();
            SyncTheater();
            SyncQueueDrawer();
            return;
        }

        if (_shell.IsSimple)
        {
            EnsureSimpleViewBuilt();
        }
        else if (_shell.IsLibrary)
        {
            EnsureLibraryViewBuilt();
        }
        else if (_shell.IsBurn)
        {
            EnsureBurnViewBuilt();
        }

        _simpleView.Visibility = _shell.IsSimple ? Visibility.Visible : Visibility.Collapsed;
        _libraryView.Visibility = _shell.IsLibrary ? Visibility.Visible : Visibility.Collapsed;
        _burnView.Visibility = _shell.IsBurn ? Visibility.Visible : Visibility.Collapsed;
        _settingsView.Visibility = Visibility.Collapsed;
        SyncPlayerDock();
        SyncTheater();
        SyncQueueDrawer();
    }

    // The player dock (queue/error InfoBars + player bar) is the library mode's
    // persistent bottom band: visible while library mode is active (and settings are
    // closed), hidden in every other mode.
    private void SyncPlayerDock()
    {
        _playerDockHost.Visibility = _shell.IsLibrary && !_shell.SettingsOpen
            ? Visibility.Visible
            : Visibility.Collapsed;
        SyncDockState();
    }

    // Code-driven visibility for everything the dock reports (D1: markup visibility
    // bindings on computed VM props never re-evaluate — the kind-switch defect was
    // exactly this): the InfoBars, the bar's idle/now-playing faces, transport, kind
    // switch and the theater expand button.
    private void SyncDockState()
    {
        var libraryVisible = _shell.IsLibrary && !_shell.SettingsOpen;
        _queueInfoBar.IsOpen = libraryVisible && _libraryVm.IsQueueActive;
        _errorInfoBar.IsOpen = libraryVisible && !string.IsNullOrEmpty(_libraryVm.Error);
        _errorRetryButton.Visibility = libraryVisible && _libraryVm.HasFailedItems
            ? Visibility.Visible
            : Visibility.Collapsed;

        var loaded = _libraryVm.IsPlayerVisible || _libraryVm.ShowMissingPrompt;
        _playerIdle.Visibility = loaded ? Visibility.Collapsed : Visibility.Visible;
        _playerNowPlaying.Visibility = loaded ? Visibility.Visible : Visibility.Collapsed;
        _playerTransport.Visibility = loaded ? Visibility.Visible : Visibility.Collapsed;
        _playerControls.Visibility = loaded ? Visibility.Visible : Visibility.Collapsed;
        _playerKindSwitch.Visibility = _libraryVm.PlayerCanSwitchKind && loaded
            ? Visibility.Visible
            : Visibility.Collapsed;

        // The expand button offers theater while the bar is the only player surface;
        // while theater is active the bar's "Tillbaka" toggle takes over. It only makes
        // sense for video (#76): audio-only playback keeps the compact bar.
        if (_theaterExpandButton is not null)
        {
            _theaterExpandButton.Visibility =
                loaded && !_theaterActive && _libraryVm.PlayerIsVideo
                    ? Visibility.Visible
                    : Visibility.Collapsed;
        }
    }

    // Theater mode: the video host (a permanent child of the content column) fills the
    // content region and the mode views step aside; the player bar stays in the dock as
    // the minimal transport. Entered for VIDEO playback (#76): a VM Spela raises
    // PlaybackRequested, and any surface that starts playback (the bar's ▶) is promoted
    // by the player-state hook in BuildPlayer; the bar's expand button and the
    // missing-file prompt also enter. Audio-only playback keeps the compact bar. Exited
    // via the "Tillbaka" toggle, the nav rail, leaving library mode / settings, or the
    // player being cleared. G1 invariant (#86): every exit path restores the mode views
    // — the inactive branch calls SyncModeViews exactly once per theater visit
    // (re-entry safe: _theaterShown gates the nested call).
    private void SyncTheater()
    {
        var active = _theaterMode && _shell.IsLibrary && !_shell.SettingsOpen
            && (_libraryVm.IsPlayerVisible || _libraryVm.ShowMissingPrompt);
        _theaterActive = active;

        if (active)
        {
            // The video host lives inside the content column (viewHost): reveal it and
            // collapse the mode views so the video dominates the content region.
            _playerVideoHost.Visibility = Visibility.Visible;
            _simpleView.Visibility = Visibility.Collapsed;
            _libraryView.Visibility = Visibility.Collapsed;
            _burnView.Visibility = Visibility.Collapsed;
            _settingsView.Visibility = Visibility.Collapsed;
            _theaterShown = true;
        }
        else
        {
            _playerVideoHost.Visibility = Visibility.Collapsed;
            if (_theaterShown)
            {
                _theaterShown = false;
                // G1 (#86): restore the mode views exactly as SyncModeViews would set
                // them for the current shell state.
                SyncModeViews();
            }
        }

        // Flip the "Tillbaka" toggle: visible only while theater is active.
        if (_theaterToggleButton is not null)
        {
            _theaterToggleButton.Visibility = active ? Visibility.Visible : Visibility.Collapsed;
        }

        SyncDockState();
    }

    // Exits theater mode (used by the bar's "Tillbaka" toggle + nav-rail Bibliotek/Sök
    // + mode changes). SyncTheater restores the mode views (G1 invariant).
    private void ExitTheater()
    {
        if (_theaterMode)
        {
            _theaterMode = false;
            SyncTheater();
        }
    }

    // The queue drawer overlays the content column while the queue panel is open in
    // library mode (the VM auto-closes it when every job has finished).
    private void SyncQueueDrawer()
    {
        var open = _shell.IsLibrary && !_shell.SettingsOpen && _libraryVm.HasQueueEntries && _libraryVm.QueuePanelOpen;
        _queueDrawerHost.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
        if (open && _queueDrawerHost.Children.Count == 0)
        {
            _queueDrawerHost.Children.Add(BuildQueueDrawer(_libraryVm));
        }
    }

    // Lazy mode init (#40): a mode's view content is built the first time the
    // mode is activated (empty slot -> built exactly once), and that mode's
    // view model starts its work only then.

    private void EnsureSimpleViewBuilt()
    {
        if (_simpleView.Children.Count == 0)
        {
            _simpleView.Children.Add(BuildSimpleView(_simpleVm));
            // MainViewModel.InitializeAsync runs from the constructor (it
            // applies the persisted theme), so only the view is built here.
        }
    }

    private void EnsureLibraryViewBuilt()
    {
        if (_libraryView.Children.Count == 0)
        {
            _libraryView.Children.Add(BuildLibraryView(_libraryVm, out var searchBox));
            _searchBox = searchBox;
            _ = _libraryVm.InitializeAsync();
        }
    }

    private void EnsureBurnViewBuilt()
    {
        if (_burnView.Children.Count == 0)
        {
            _burnView.Children.Add(BuildBurnView(_burnVm));
            _ = _burnVm.InitializeAsync();
        }
    }

    private void EnsureSettingsViewBuilt()
    {
        if (_settingsView.Children.Count == 0)
        {
            _settingsView.Children.Add(BuildSettingsView(_settingsVm));
            _ = _settingsVm.InitializeAsync();
        }
    }

    /// <summary>
    /// Builds the app-update banner (dismissible, non-modal) and mirrors its state
    /// from the SettingsViewModel: shown when a newer version was found, updated in
    /// place when the check status changes.
    /// </summary>
    private Border BuildUpdateBanner()
    {
        var status = new TextBlock()
            .Text(x => x.Binding(() => _settingsVm.AppCheckStatus))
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
                                    .Command(x => x.Binding(() => _settingsVm.UpdateAppCommand))
                                    .Style(ThemeResource.Get<Style>("VpAccentButtonStyle"))
                                    .Content(
                                        new StackPanel()
                                            .Orientation(Orientation.Horizontal)
                                            .Spacing(8)
                                            .Children(
                                                new ProgressRing()
                                                    .Width(14)
                                                    .Height(14)
                                                    .IsActive(x => x.Binding(() => _settingsVm.AppBusy))
                                                    .Visibility(x => x.Binding(() => _settingsVm.AppBusy).Convert(b => b ? Visibility.Visible : Visibility.Collapsed)),
                                                new TextBlock()
                                                    .Text(x => x.Binding(() => _settingsVm.AppBusy).Convert(b => b ? "Uppdaterar..." : "Uppdatera nu"))
                                                    .FontSize(14)
                                                    .FontWeight(FontWeights.SemiBold)
                                            )
                                    ),
                                WithTip(
                                    new Button()
                                        .MinHeight(32)
                                        .Padding(new Thickness(10, 6, 10, 6))
                                        .CornerRadius(new CornerRadius(6))
                                        .Command(new RelayCommand(() =>
                                        {
                                            _updateBannerDismissed = true;
                                            if (_updateBanner is { } b)
                                            {
                                                b.Visibility = Visibility.Collapsed;
                                            }
                                        }))
                                        .Content(
                                            new FontIcon()
                                                .Glyph("\uE711")
                                                .FontSize(12)
                                        ),
                                    "Stäng")
                            )
                    )
            );

        _updateBanner = banner;
        SyncUpdateBanner();
        return banner;
    }

    /// <summary>Mirrors the VM's app-update state into the banner.</summary>
    private void SyncUpdateBanner()
    {
        if (_updateBanner is null)
        {
            return;
        }

        var show = !_updateBannerDismissed && _settingsVm.AppHasUpdate && _settingsVm.AppCheckStatus is { Length: > 0 };
        _updateBanner.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnSettingsVmPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(SettingsViewModel.AppCheckStatus) or nameof(SettingsViewModel.AppBusy))
        {
            SyncUpdateBanner();
        }
    }

    /// <summary>Attaches a tooltip. Icon-only controls must explain themselves on hover.</summary>
    private static T WithTip<T>(T element, string text) where T : DependencyObject
    {
        ToolTipService.SetToolTip(element, new ToolTip { Content = text });
        AutomationProperties.SetName(element, text);
        return element;
    }

    /// <summary>
    /// Confirms an irreversible delete (delete-mode "Ta bort filer" removes the media on
    /// disk). Windows shows a ContentDialog with the concrete consequence; other targets
    /// proceed without a dialog. Keep-files mode never asks — the media survives the delete.
    /// </summary>
    private static async Task<bool> ConfirmDeleteAsync(string title)
    {
#if WINDOWS
        var dialog = new ContentDialog
        {
            Title = "Ta bort från biblioteket?",
            Content = new StackPanel
            {
                Spacing = 8,
                Children =
                {
                    new TextBlock { Text = title, FontSize = 13, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap },
                    new TextBlock
                    {
                        Text = "Filen raderas från datorn och posten tas bort ur biblioteket. Det går inte att ångra.",
                        FontSize = 12,
                        Foreground = BrushFromResource("VpTextSecondaryBrush", VpColors.SecondaryFallback),
                        TextWrapping = TextWrapping.Wrap
                    }
                }
            },
            PrimaryButtonText = "Ta bort",
            SecondaryButtonText = "Avbryt"
        };
        dialog.XamlRoot = (App.MainWindowInstance?.Content as UIElement)?.XamlRoot;
        return (await dialog.ShowAsync()) == ContentDialogResult.Primary;
#else
        return true;
#endif
    }


    /// <summary>
    /// CD-burn page: drives picker + disc name, a selectable track list (library audio),
    /// and a burn/progress/result flow. All state lives in <see cref="CdBurnViewModel"/>.
    /// </summary>
    private static Grid BuildBurnView(CdBurnViewModel vm)
    {
        // ── Drive picker ─────────────────────────────────────────────────────
        var driveCombo = new ComboBox()
            .Width(220)
            .VerticalAlignment(VerticalAlignment.Center)
            .ItemsSource(x => x.Binding(() => vm.Drives))
            .DisplayMemberPath("Name")
            .SelectedIndex(x => x.Binding(() => vm.SelectedDriveIndex).TwoWay())
            .IsEnabled(x => x.Binding(() => vm.HasDrives));

        var refreshDrivesButton = WithTip(
            new Button()
                .MinHeight(32) // target size: compact tier (a11y #54)
                .MinWidth(32)
                .Padding(new Thickness(8, 6, 8, 6))
                .CornerRadius(new CornerRadius(6))
                .Command(x => x.Binding(() => vm.RefreshDrivesCommand))
                .Content(new FontIcon().Glyph("\uE895").FontSize(14)),
            "Uppdatera brännare");

        // ── Track list ──────────────────────────────────────────────────────
        var trackList = new ListView()
            .ItemsSource(x => x.Binding(() => vm.Tracks))
            .IsItemClickEnabled(true)
            // Single (not None): arrow keys move the selection, so the native keyboard
            // activation always has a SelectedItem to act on. (The list consumes
            // Enter/Space itself and fires ItemClick for them, so no KeyDown handler is
            // needed — a plain one would never run for those keys.) The row card's own
            // background keeps the selection highlight from showing through.
            .SelectionMode(ListViewSelectionMode.Single)
            .MaxHeight(320);
        trackList.ItemTemplate = Application.Current.Resources["BurnTrackTemplate"] as DataTemplate;
        trackList.ItemClick += (_, e) =>
        {
            if (e.ClickedItem is BurnTrackItem item)
            {
                vm.ToggleTrackCommand.Execute(item.Id);
            }
        };

        // ── Empty states ────────────────────────────────────────────────────
        var noTracksState = new StackPanel()
            .VerticalAlignment(VerticalAlignment.Center)
            .HorizontalAlignment(HorizontalAlignment.Center)
            .Spacing(8)
            .Visibility(x => x.Binding(() => vm.HasTracks).Convert(has => has ? Visibility.Collapsed : Visibility.Visible))
            .Children(
                new FontIcon().Glyph("\uE8D6").FontSize(44).Foreground(ThemeResource.Get<Brush>("VpTextSecondaryBrush")).HorizontalAlignment(HorizontalAlignment.Center),
                new TextBlock().Text("Inga spår att bränna").FontSize(16).FontWeight(FontWeights.SemiBold).HorizontalAlignment(HorizontalAlignment.Center),
                new TextBlock().Text("Ladda ner MP3-filer i biblioteket först — de dyker upp här automatiskt.")
                    .FontSize(12).Foreground(ThemeResource.Get<Brush>("VpTextSecondaryBrush")).HorizontalAlignment(HorizontalAlignment.Center)
            );

        var noDrivesHint = new TextBlock()
            .Text("Inga brännare hittades — kontrollera att en CD/DVD-brännare sitter i datorn.")
            .FontSize(12)
            .Foreground(ThemeResource.Get<Brush>("VpWarningBrush"))
            .Visibility(x => x.Binding(() => vm.HasDrives).Convert(h => h ? Visibility.Collapsed : Visibility.Visible));

        // ── Progress / result banner ───────────────────────────────────────
        var progressRing = new ProgressRing()
            .Width(16)
            .Height(16)
            .IsActive(x => x.Binding(() => vm.IsBusy));

        // Phase as a Polite live region (#55): the visible ProgressText embeds the percent
        // (which changes every tick), so the live region binds to the phase-only text on a
        // transparent element — screen readers announce the phase change once, never the
        // per-tick percent. Opacity 0 keeps the element in the automation tree; it sits in
        // the Star column (1) so it takes no layout space and cannot squeeze the visible
        // progress text out of the Auto columns.
        var progressPhaseLive = new TextBlock()
            .Text(x => x.Binding(() => vm.ProgressPhase))
            .Opacity(0);
        AutomationProperties.SetLiveSetting(progressPhaseLive, AutomationLiveSetting.Polite);

        var progressCard = new Border()
            .CornerRadius(new CornerRadius(8))
            .Padding(new Thickness(12, 10, 12, 10))
            .Background(ThemeResource.Get<Brush>("VpSurfaceBrush"))
            .BorderBrush(ThemeResource.Get<Brush>("VpSurfaceStrokeBrush"))
            .BorderThickness(new Thickness(1))
            .Visibility(x => x.Binding(() => vm.ShowProgress).Convert(show => show ? Visibility.Visible : Visibility.Collapsed))
            .Child(
                new Grid()
                    .ColumnDefinitions(
                        new ColumnDefinition { Width = GridLength.Auto },
                        new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) },
                        new ColumnDefinition { Width = GridLength.Auto }
                    )
                    .ColumnSpacing(8)
                    .VerticalAlignment(VerticalAlignment.Center)
                    .Children(
                        progressPhaseLive.Grid(column: 1),
                        progressRing.Grid(column: 0).VerticalAlignment(VerticalAlignment.Center),
                        new StackPanel()
                            .Grid(column: 1)
                            .Spacing(4)
                            .VerticalAlignment(VerticalAlignment.Center)
                            .Children(
                                new TextBlock()
                                    .Text(x => x.Binding(() => vm.ProgressText))
                                    .FontSize(14)
                                    .FontWeight(FontWeights.SemiBold)
                                    .TextTrimming(TextTrimming.CharacterEllipsis),
                                new TextBlock()
                                    .Text(x => x.Binding(() => vm.ProgressCurrentFile).Convert(f => string.IsNullOrEmpty(f) ? string.Empty : $"Fil: {f}"))
                                    .FontSize(11)
                                    .Foreground(ThemeResource.Get<Brush>("VpTextSecondaryBrush"))
                                    .TextTrimming(TextTrimming.CharacterEllipsis)
                            ),
                        new StackPanel()
                            .Grid(column: 2)
                            .Spacing(4)
                            .VerticalAlignment(VerticalAlignment.Center)
                            .Children(
                                new TextBlock()
                                    .Text(x => x.Binding(() => vm.ProgressPercent).Convert(p => $"{p:0}%"))
                                    .FontSize(14)
                                    .FontWeight(FontWeights.SemiBold)
                                    .HorizontalAlignment(HorizontalAlignment.Right),
                                new TextBlock()
                                    .Text(x => x.Binding(() => vm.ProgressCompletedFiles).Convert(c => $"{c}/{vm.ProgressTotalFiles} filer"))
                                    .FontSize(11)
                                    .Foreground(ThemeResource.Get<Brush>("VpTextSecondaryBrush"))
                                    .HorizontalAlignment(HorizontalAlignment.Right)
                            )
                    )
            );

        // Assertive live region: ResultMessage is empty until the burn completes, then
        // the outcome — so it changes on both success and failure, and the screen
        // reader announces the result either way.
        var resultText = new TextBlock()
            .Text(x => x.Binding(() => vm.ResultMessage))
            .FontSize(14)
            .FontWeight(FontWeights.SemiBold);
        AutomationProperties.SetLiveSetting(resultText, AutomationLiveSetting.Assertive);

        var resultCard = new Border()
            .CornerRadius(new CornerRadius(8))
            .Padding(new Thickness(12, 10, 12, 10))
            .Background(x => x.Binding(() => vm.IsSuccess).Convert(s => s
                ? BrushFromResource("VpSuccessBgBrush", VpColors.Base("success").Bg)
                : BrushFromResource("VpErrorBgBrush", VpColors.Base("error").Bg)))
            .BorderBrush(x => x.Binding(() => vm.IsSuccess).Convert(s => s
                ? BrushFromResource("VpSuccessBorderBrush", VpColors.Base("success").Border)
                : BrushFromResource("VpErrorBorderBrush", VpColors.Base("error").Border)))
            .BorderThickness(new Thickness(1))
            .Visibility(x => x.Binding(() => vm.ShowResult).Convert(show => show ? Visibility.Visible : Visibility.Collapsed))
            .Child(
                new Grid()
                    .ColumnDefinitions(
                        new ColumnDefinition { Width = GridLength.Auto },
                        new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) },
                        new ColumnDefinition { Width = GridLength.Auto }
                    )
                    .ColumnSpacing(8)
                    .VerticalAlignment(VerticalAlignment.Center)
                    .Children(
                        new FontIcon()
                            .Glyph(x => x.Binding(() => vm.IsSuccess).Convert(s => s ? "\uE73E" : "\uE74B"))
                            .FontSize(20)
                            .Foreground(x => x.Binding(() => vm.IsSuccess).Convert(s => s
                                ? BrushFromResource("VpSuccessBrush", VpColors.Base("success").Solid)
                                : BrushFromResource("VpErrorBrush", VpColors.Base("error").Solid)))
                            .Grid(column: 0)
                            .VerticalAlignment(VerticalAlignment.Center),
                        new StackPanel()
                            .Grid(column: 1)
                            .Spacing(4)
                            .VerticalAlignment(VerticalAlignment.Center)
                            .Children(
                                // Assertive live region (#55): the outcome (done/failed) must
                                // be announced immediately, not queued behind polite speech.
                                resultText,
                                new TextBlock()
                                    .Text(x => x.Binding(() => vm.Error).Convert(e => string.IsNullOrEmpty(e) ? string.Empty : e))
                                    .FontSize(12)
                                    .TextWrapping(TextWrapping.Wrap)
                                    .Visibility(x => x.Binding(() => vm.Error).Convert(e => string.IsNullOrEmpty(e) ? Visibility.Collapsed : Visibility.Visible))
                            ),
                        new Button()
                            .Grid(column: 2)
                            .MinHeight(40) // target size: default tier (a11y #54)
                            .Padding(new Thickness(12, 8, 12, 8))
                            .CornerRadius(new CornerRadius(6))
                            .Command(x => x.Binding(() => vm.ResetCommand))
                            .Content(
                                new StackPanel().Orientation(Orientation.Horizontal).Spacing(8)
                                    .Children(
                                        new FontIcon().Glyph("\uE72C").FontSize(12),
                                        new TextBlock().Text("Nya valet").FontSize(12).FontWeight(FontWeights.SemiBold)
                                    )
                            )
                    )
            );

        // ── Main layout ───────────────────────────────────────────────────────
        return new Grid()
            .DataContext(vm)
            .Padding(new Thickness(24, 8, 24, 16))
            .RowDefinitions(
                new RowDefinition { Height = GridLength.Auto },   // Header
                new RowDefinition { Height = GridLength.Auto },   // Drive picker
                new RowDefinition { Height = GridLength.Auto },   // Disc name
                new RowDefinition { Height = GridLength.Auto },   // Progress / result
                new RowDefinition { Height = GridLength.Auto },   // Action row
                new RowDefinition { Height = new GridLength(1, GridUnitType.Star) } // List
            )
            .RowSpacing(8)
            .Children(
                // Header
                new StackPanel()
                    .Grid(row: 0)
                    .Spacing(4)
                    .Children(
                        new TextBlock().Text("Bränn CD").FontSize(20).FontWeight(FontWeights.Bold),
                        new TextBlock().Text("Välj biblioteksljudfiler, döp skivan och bränn en audio-CD (Red Book) som spelar i vilken CD-spelare som helst.")
                            .FontSize(12)
                            .Foreground(ThemeResource.Get<Brush>("VpTextSecondaryBrush"))
                    ),

                // Drive picker row
                new StackPanel()
                    .Grid(row: 1)
                    .Orientation(Orientation.Horizontal)
                    .Spacing(8)
                    .Children(
                        new TextBlock()
                            .Text("Brännare")
                            .FontSize(14)
                            .FontWeight(FontWeights.SemiBold)
                            .VerticalAlignment(VerticalAlignment.Center),
                        driveCombo,
                        refreshDrivesButton,
                        noDrivesHint.VerticalAlignment(VerticalAlignment.Center),
                        new TextBlock()
                            .Text(x => x.Binding(() => vm.BurnStateReason))
                            .FontSize(12)
                            .Foreground(ThemeResource.Get<Brush>("VpWarningBrush"))
                            .VerticalAlignment(VerticalAlignment.Center)
                            .Visibility(x => x.Binding(() => vm.ShowBurnStateReason).Convert(v => v ? Visibility.Visible : Visibility.Collapsed))
                    ),

                // Disc name
                new Grid()
                    .Grid(row: 2)
                    .ColumnDefinitions(
                        new ColumnDefinition { Width = GridLength.Auto },
                        new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) }
                    )
                    .ColumnSpacing(12)
                    .VerticalAlignment(VerticalAlignment.Center)
                    .Children(
                        new TextBlock()
                            .Grid(column: 0)
                            .Text("Skivan")
                            .FontSize(14)
                            .FontWeight(FontWeights.SemiBold)
                            .VerticalAlignment(VerticalAlignment.Center),
                        new TextBox()
                            .Grid(column: 1)
                            .Text(x => x.Binding(() => vm.DiscName).TwoWay().UpdateSourceTrigger(UpdateSourceTrigger.PropertyChanged))
                            .PlaceholderText("MIN CD")
                            .IsEnabled(x => x.Binding(() => vm.IsBusy).Convert(b => !b))
                            .FontSize(14)
                            .Padding(new Thickness(10, 8, 10, 8))
                            .CornerRadius(new CornerRadius(6))
                    ),

                // Progress + result (only one visible at a time)
                new Grid()
                    .Grid(row: 3)
                    .Children(progressCard, resultCard),

                // Action row: selected count + select all / clear / burn / cancel
                new Grid()
                    .Grid(row: 4)
                    .ColumnDefinitions(
                        new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) },
                        new ColumnDefinition { Width = GridLength.Auto }
                    )
                    .ColumnSpacing(8)
                    .VerticalAlignment(VerticalAlignment.Center)
                    .Children(
                        new TextBlock()
                            .Text(x => x.Binding(() => vm.SelectedCount).Convert(n => $"{n} av {vm.TotalCount} spår vald — {vm.TotalSelectedSizeDisplay}"))
                            .FontSize(12)
                            .Foreground(ThemeResource.Get<Brush>("VpTextSecondaryBrush"))
                            .VerticalAlignment(VerticalAlignment.Center),
                        new StackPanel()
                            .Grid(column: 1)
                            .Orientation(Orientation.Horizontal)
                            .Spacing(8)
                            .Children(
                                new Button()
                                    .MinHeight(32) // target size: compact tier (a11y #54)
                                    .Padding(new Thickness(10, 7, 10, 7))
                                    .CornerRadius(new CornerRadius(6))
                                    .Command(x => x.Binding(() => vm.SelectAllCommand))
                                    .Content(
                                        new StackPanel().Orientation(Orientation.Horizontal).Spacing(4)
                                            .Children(new FontIcon().Glyph("\uE73E").FontSize(11), new TextBlock().Text("Välj alla").FontSize(12))
                                    ),
                                new Button()
                                    .MinHeight(32) // target size: compact tier (a11y #54)
                                    .Padding(new Thickness(10, 7, 10, 7))
                                    .CornerRadius(new CornerRadius(6))
                                    .Command(x => x.Binding(() => vm.DeselectAllCommand))
                                    .Content(
                                        new StackPanel().Orientation(Orientation.Horizontal).Spacing(4)
                                            .Children(new FontIcon().Glyph("\uE73F").FontSize(11), new TextBlock().Text("Rensa").FontSize(12))
                                    ),
                                new Button()
                                    .MinHeight(48) // target size: primary tier — the burn CTA (a11y #54)
                                    .Style(ThemeResource.Get<Style>("VpAccentButtonStyle"))
                                    .Padding(new Thickness(14, 7, 14, 7))
                                    .CornerRadius(new CornerRadius(6))
                                    .Command(x => x.Binding(() => vm.BurnCommand))
                                    .Content(
                                        new StackPanel().Orientation(Orientation.Horizontal).Spacing(8)
                                            .Children(new FontIcon().Glyph("\uE8D6").FontSize(14), new TextBlock().Text("Bränn").FontSize(14).FontWeight(FontWeights.SemiBold))
                                    ),
                                new Button()
                                    .MinHeight(32) // target size: compact tier (a11y #54)
                                    .Padding(new Thickness(10, 7, 10, 7))
                                    .CornerRadius(new CornerRadius(6))
                                    .Command(x => x.Binding(() => vm.CancelBurnCommand))
                                    .Visibility(x => x.Binding(() => vm.IsBusy).Convert(b => b ? Visibility.Visible : Visibility.Collapsed))
                                    .Content(
                                        new StackPanel().Orientation(Orientation.Horizontal).Spacing(4)
                                            .Children(new FontIcon().Glyph("\uE711").FontSize(11), new TextBlock().Text("Avbryt").FontSize(12))
                                    )
                            )
                    ),

                // List area (tracks + empty state)
                new Grid()
                    .Grid(row: 5)
                    .Children(trackList, noTracksState)
            );
    }

    private static Grid BuildSimpleView(MainViewModel vm)
    {
        return new Grid()
            .DataContext(vm)
            .Padding(new Thickness(24, 8, 24, 16))
            .RowDefinitions(
                new RowDefinition { Height = new GridLength(1, GridUnitType.Star) } // Content
            )
            .Children(
                new ScrollViewer()
                    .Grid(row: 0)
                    .VerticalScrollBarVisibility(ScrollBarVisibility.Auto)
                    .HorizontalScrollBarVisibility(ScrollBarVisibility.Disabled)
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
                                BuildMissingToolsCard(vm).Grid(row: 0),
                                BuildErrorCard(vm).Grid(row: 1),
                                BuildLinkField(vm).Grid(row: 2),
                                BuildSavePathField(vm).Grid(row: 3),
                                BuildSimpleFormatToggle(vm).Grid(row: 4),
                                BuildProgressCard(vm).Grid(row: 5),
                                BuildDownloadButton(vm).Grid(row: 6)
                            )
                    )
            );
    }

    private Grid BuildLibraryView(LibraryViewModel vm, out TextBox searchBox)
    {
        // Studio Black: no left sidebar — the section chips live in the collection
        // header and the folder box in the header row; the browse area is full width.
        var rootGrid = new Grid()
            .DataContext(vm);

        rootGrid.Children(
            BuildLibraryMainContent(vm, out searchBox)
        );

        return rootGrid;
    }

    private Grid BuildLibraryMainContent(LibraryViewModel vm, out TextBox searchBox)
    {
        // Studio Black: the browse area is the hero (full width); the player lives in
        // the persistent right-column stage, so the bottom band only carries the
        // status cards (error + progress) and the download queue.
        return new Grid()
            .Padding(new Thickness(16, 16, 16, 16))
            .RowDefinitions(
                new RowDefinition { Height = new GridLength(1, GridUnitType.Star) }, // Browse hero
                new RowDefinition { Height = GridLength.Auto }                        // Status band
            )
            .RowSpacing(12)
            .Children(
                // Main content: the "browse" area — search box on top, then the section
                // header and the list (collection items or search results), or the video
                // info page when a search result is selected. Full width.
                new Grid()
                    .Grid(row: 0)
                    .RowDefinitions(
                        new RowDefinition { Height = GridLength.Auto },                       // Search box
                        new RowDefinition { Height = GridLength.Auto },                       // Section header
                        new RowDefinition { Height = new GridLength(1, GridUnitType.Star) }   // List / detail
                    )
                    .RowSpacing(12)
                    .Children(
                        BuildSearchBoxRow(vm, out searchBox).Grid(row: 0),
                        new Grid()
                            .Grid(row: 1)
                            .Children(
                                BuildSearchHeader(vm),
                                BuildCollectionHeader(vm)
                            ),
                        new Grid()
                            .Grid(row: 2)
                            .Children(
                                BuildSearchResultsArea(vm),
                                BuildCollectionListArea(vm),
                                BuildSearchDetailPage(vm)
                            )
                    ),

                // Status band: the error card and the compact progress card (the queue
                // drawer is an overlay driven by SyncQueueDrawer, not a band row).
                new StackPanel()
                    .Grid(row: 1)
                    .Spacing(8)
                    .Children(
                        BuildLibraryErrorCard(vm),
                        BuildLibraryProgressCard(vm)
                    )
            );
    }

    private static UIElement BuildSearchBoxRow(LibraryViewModel vm, out TextBox searchBox)
    {
        searchBox = new TextBox()
            .MinHeight(48) // target size: primary tier, matches the Sök button (a11y #54)
            .PlaceholderText("Sök på YouTube...")
            .FontSize(14)
            .Padding(new Thickness(12, 9, 12, 9))
            .CornerRadius(new CornerRadius(8))
            .IsEnabled(x => x.Binding(() => vm.IsBusy).Convert(b => !b));

        // Update query as user types
        searchBox.TextChanged += (s, _) =>
        {
            if (s is TextBox tb && tb.Text != vm.SearchQuery)
            {
                vm.SearchQuery = tb.Text;
            }
        };

        // Immediate search on Enter key
        searchBox.KeyUp += (_, e) =>
        {
            if (e.Key == Windows.System.VirtualKey.Enter)
            {
                _ = vm.RunSearchNowAsync();
            }
        };

        var searchRow = new Grid()
            .ColumnDefinitions(
                new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) }, // Input
                new ColumnDefinition { Width = GridLength.Auto },                     // Sök / Ladda ner
                new ColumnDefinition { Width = GridLength.Auto },                     // Format (MP3/MP4)
                new ColumnDefinition { Width = GridLength.Auto }                      // Klistra in
            )
            .ColumnSpacing(8)
            .Children(
                searchBox.Grid(column: 0),

                // Search / download button — label reflects whether the box holds a URL or a query
                new Button()
                    .Grid(column: 1)
                    .MinHeight(48) // target size: primary tier (a11y #54)
                    .AccessKey("s")
                    .Style(ThemeResource.Get<Style>("VpAccentButtonStyle"))
                    .Padding(new Thickness(12, 9, 12, 9))
                    .CornerRadius(new CornerRadius(8))
                    .Command(x => x.Binding(() => vm.ExecuteSearchCommand))
                    .Content(
                        new StackPanel().Orientation(Orientation.Horizontal).Spacing(8)
                            .Children(
                                new FontIcon().Glyph(x => x.Binding(() => vm.IsUrlInput).Convert(url => url ? "\uE896" : "\uE721")).FontSize(14),
                                new TextBlock().Text(x => x.Binding(() => vm.IsUrlInput).Convert(url => url ? "Ladda ner" : "Sök")).FontSize(14).FontWeight(FontWeights.SemiBold)
                            )
                    ),

                // Global format toggle — the *default* format for new downloads. Labeled so
                // it is not confused with the per-item MP3/MP4 buttons on the selected-item bar.
                new StackPanel()
                    .Grid(column: 2)
                    .Spacing(4)
                    .VerticalAlignment(VerticalAlignment.Center)
                    .Children(
                        new TextBlock()
                            .Text("Format")
                            .FontSize(12)
                            .Foreground(ThemeResource.Get<Brush>("VpTextSecondaryBrush"))
                            .HorizontalAlignment(HorizontalAlignment.Center),
                        WithTip(
                            new Button()
                                .MinHeight(32) // target size: compact tier (a11y #54)
                                .AccessKey("f")
                                .Padding(new Thickness(10, 6, 10, 6))
                                .CornerRadius(new CornerRadius(8))
                                .Command(new RelayCommand(() => { vm.Kind = vm.Kind == MediaKind.Audio ? MediaKind.Video : MediaKind.Audio; return Task.CompletedTask; }))
                                .Content(
                                    new StackPanel().Orientation(Orientation.Horizontal).Spacing(8)
                                        .Children(
                                            new FontIcon().Glyph(x => x.Binding(() => vm.Kind).Convert(k => k == MediaKind.Audio ? "\uE8D6" : "\uE714")).FontSize(14),
                                            new TextBlock().Text(x => x.Binding(() => vm.Kind).Convert(k => k == MediaKind.Audio ? "MP3" : "MP4")).FontSize(12).FontWeight(FontWeights.SemiBold)
                                        )
                                ),
                            "Standardformat för nya nedladdningar")
                    ),

                // Paste button
                new Button()
                    .Grid(column: 3)
                    .MinHeight(40) // target size: default tier (a11y #54)
                    .AccessKey("k")
                    .Padding(new Thickness(10, 9, 10, 9))
                    .CornerRadius(new CornerRadius(8))
                    .Command(x => x.Binding(() => vm.PasteCommand))
                    .Content(
                        new StackPanel().Orientation(Orientation.Horizontal).Spacing(8)
                            .Children(
                                new FontIcon().Glyph("\uE77F").FontSize(14),
                                new TextBlock().Text("Klistra in").FontSize(12).FontWeight(FontWeights.Medium)
                            )
                    )
            );

        // While a URL sits in the box but no library folder is chosen, "Ladda ner"
        // is disabled — explain why instead of leaving a silent dead button.
        return new StackPanel()
            .Spacing(4)
            .Children(
                searchRow,
                new TextBlock()
                    .Text("Välj en biblioteksmapp först för att kunna ladda ner.")
                    .FontSize(12)
                    .Foreground(ThemeResource.Get<Brush>("VpTextSecondaryBrush"))
                    .Visibility(x => x.Binding(() => vm.ShowNoRootHint).Convert(show => show ? Visibility.Visible : Visibility.Collapsed))
            );
    }

    private static Grid BuildSearchHeader(LibraryViewModel vm)
    {
        return new Grid()
            .Visibility(x => x.Binding(() => vm.IsSearchActive).Convert(a => a ? Visibility.Visible : Visibility.Collapsed))
            .Children(
                new StackPanel()
                    .Spacing(4)
                    .Children(
                        new TextBlock().Text("YouTube-sökning").FontSize(16).FontWeight(FontWeights.Bold),
                        new TextBlock().Text("Sök och spara direkt till ditt bibliotek").FontSize(12).Foreground(ThemeResource.Get<Brush>("VpTextSecondaryBrush"))
                    )
            );
    }

    private static Grid BuildSearchResultsArea(LibraryViewModel vm)
    {
        // Offline matches appear instantly while typing; no request is made for them.
        var localList = new ListView()
            .ItemsSource(x => x.Binding(() => vm.LocalSearchResults))
            .IsItemClickEnabled(true)
            // Single (not None): arrow keys move the selection, so the native
            // Enter/Space activation (which fires ItemClick on the focused row) always
            // has a SelectedItem.
            .SelectionMode(ListViewSelectionMode.Single)
            .MaxHeight(220);
        localList.ItemTemplate = Application.Current.Resources["LibraryItemTemplate"] as DataTemplate;
        localList.ItemClick += (_, e) =>
        {
            if (e.ClickedItem is LibraryItem item)
            {
                vm.OpenLibraryItem(item);
            }
        };

        var localSection = new StackPanel()
            .Spacing(8)
            .Visibility(x => x.Binding(() => vm.ShowLocalSearch).Convert(s => s ? Visibility.Visible : Visibility.Collapsed))
            .Children(
                new TextBlock()
                    .Text(x => x.Binding(() => vm.LocalMatchesHeader))
                    .FontSize(12)
                    .FontWeight(FontWeights.SemiBold)
                    .Foreground(ThemeResource.Get<Brush>("VpTextSecondaryBrush")),
                localList
            );

        var searchList = new ListView()
            .ItemsSource(x => x.Binding(() => vm.SearchResults))
            .IsItemClickEnabled(true)
            // Single (not None): ItemClick only fires in a selection mode (E2E D2).
            .SelectionMode(ListViewSelectionMode.Single)
            .Visibility(x => x.Binding(() => vm.ShowSearchList).Convert(h => h ? Visibility.Visible : Visibility.Collapsed));
        searchList.ItemTemplate = Application.Current.Resources["SearchResultTemplate"] as DataTemplate;
        searchList.ItemClick += (_, e) =>
        {
            // Clicking a result opens its media page (no download) — that page
            // chooses between playing/streaming and downloading either format.
            if (e.ClickedItem is SearchResult result)
            {
                vm.SelectSearchResult(result);
            }
        };

        var emptyHelp = new StackPanel()
            .VerticalAlignment(VerticalAlignment.Center)
            .HorizontalAlignment(HorizontalAlignment.Center)
            .Spacing(12)
            .Visibility(x => x.Binding(() => vm.HasSearchResults).Convert(h => h ? Visibility.Collapsed : Visibility.Visible))
            .Children(
                new FontIcon().Glyph("\uE721").FontSize(44).Foreground(ThemeResource.Get<Brush>("VpTextSecondaryBrush")).HorizontalAlignment(HorizontalAlignment.Center),
                new TextBlock().Text("Sök efter musik på YouTube").FontSize(16).FontWeight(FontWeights.SemiBold).HorizontalAlignment(HorizontalAlignment.Center),
                new TextBlock().Text("Dina offline-filer matchas medan du skriver. Tryck Sök eller Enter för YouTube-resultat.")
                    .FontSize(12).Foreground(ThemeResource.Get<Brush>("VpTextSecondaryBrush")).HorizontalAlignment(HorizontalAlignment.Center)
            );

        var loadingRing = new StackPanel()
            .VerticalAlignment(VerticalAlignment.Center)
            .HorizontalAlignment(HorizontalAlignment.Center)
            .Spacing(8)
            .Visibility(x => x.Binding(() => vm.IsSearching).Convert(s => s ? Visibility.Visible : Visibility.Collapsed))
            .Children(
                new ProgressRing().Width(32).Height(32).IsActive(true),
                new TextBlock().Text("Söker på YouTube...").FontSize(14).FontWeight(FontWeights.Medium)
            );

        var noResults = new StackPanel()
            .VerticalAlignment(VerticalAlignment.Center)
            .HorizontalAlignment(HorizontalAlignment.Center)
            .Spacing(12)
            .Visibility(x => x.Binding(() => vm.ShowNoResults).Convert(s => s ? Visibility.Visible : Visibility.Collapsed))
            .Children(
                new FontIcon().Glyph("\uE916").FontSize(44).Foreground(ThemeResource.Get<Brush>("VpTextSecondaryBrush")).HorizontalAlignment(HorizontalAlignment.Center),
                new TextBlock().Text("Inga träffar").FontSize(16).FontWeight(FontWeights.SemiBold).HorizontalAlignment(HorizontalAlignment.Center),
                new TextBlock().Text("Hittade inga resultat. Pröv en annan sökterm eller ett annat sökord.")
                    .FontSize(12).Foreground(ThemeResource.Get<Brush>("VpTextSecondaryBrush")).HorizontalAlignment(HorizontalAlignment.Center)
            );

        var youtubeArea = new Grid().Children(
            emptyHelp,
            searchList,
            loadingRing,
            noResults
        );

        return new Grid()
            .Visibility(x => x.Binding(() => vm.ShowSearchBrowser).Convert(a => a ? Visibility.Visible : Visibility.Collapsed))
            .RowDefinitions(
                new RowDefinition { Height = GridLength.Auto },
                new RowDefinition { Height = new GridLength(1, GridUnitType.Star) }
            )
            .RowSpacing(8)
            .Children(
                localSection.Grid(row: 0),
                youtubeArea.Grid(row: 1)
            );
    }

    /// <summary>
    /// The media page shown when a search result is clicked: thumbnail, title, metadata,
    /// offline availability, a Spela action (offline-first, streaming otherwise), a forced
    /// Strömma action, and per-format download buttons.
    /// </summary>
    private static Border BuildSearchDetailPage(LibraryViewModel vm)
    {
        var detailErrorText = new TextBlock()
            .Text(x => x.Binding(() => vm.SelectedSearchDetailError))
            .FontSize(12)
            .TextWrapping(TextWrapping.Wrap);
        AutomationProperties.SetLiveSetting(detailErrorText, AutomationLiveSetting.Assertive);
        var thumbnail = new Border()
            .Width(260)
            .Height(146)
            .CornerRadius(new CornerRadius(8))
            .Background(ThemeResource.Get<Brush>("VpSurfaceAltBrush"))
            .BorderBrush(ThemeResource.Get<Brush>("VpSurfaceStrokeBrush"))
            .BorderThickness(new Thickness(1))
            .VerticalAlignment(VerticalAlignment.Top)
            .Child(
                new Grid().Children(
                    new FontIcon().Glyph("\uE714").FontSize(28).HorizontalAlignment(HorizontalAlignment.Center).VerticalAlignment(VerticalAlignment.Center).Foreground(ThemeResource.Get<Brush>("VpTextSecondaryBrush")),
                    new Image()
                        .Stretch(Stretch.UniformToFill)
                        .Source(x => x.Binding(() => vm.SelectedSearchResult).Convert(r =>
                            string.IsNullOrEmpty(r?.ThumbnailUrl)
                                ? null!
                                : new Microsoft.UI.Xaml.Media.Imaging.BitmapImage(new Uri(r.ThumbnailUrl))))
                )
            );

        var header = new Grid()
            .ColumnDefinitions(
                new ColumnDefinition { Width = GridLength.Auto },
                new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) }
            )
            .ColumnSpacing(16)
            .Children(
                thumbnail.Grid(column: 0),
                new StackPanel()
                    .Grid(column: 1)
                    .Spacing(8)
                    .Children(
                        new TextBlock()
                            .Text("VIDEO")
                            .FontSize(12)
                            .FontWeight(FontWeights.SemiBold)
                            .Foreground(ThemeResource.Get<Brush>("VpTextSecondaryBrush")),
                        new TextBlock()
                            .Text(x => x.Binding(() => vm.SelectedSearchResult).Convert(r => r?.Title ?? string.Empty))
                            .FontSize(20)
                            .FontWeight(FontWeights.SemiBold)
                            .TextWrapping(TextWrapping.Wrap),
                        new TextBlock()
                            .Text(x => x.Binding(() => vm.SelectedSearchResult).Convert(r => r?.DetailText ?? string.Empty))
                            .FontSize(12)
                            .Foreground(ThemeResource.Get<Brush>("VpTextSecondaryBrush"))
                            .Visibility(x => x.Binding(() => vm.SelectedSearchResult).Convert(r => !string.IsNullOrEmpty(r?.DetailText) ? Visibility.Visible : Visibility.Collapsed)),
                        new StackPanel()
                            .Orientation(Orientation.Horizontal)
                            .Spacing(8)
                            .Children(
                                new Border()
                                    .CornerRadius(new CornerRadius(6))
                                    .Padding(new Thickness(8, 2, 8, 2))
                                    .Background(ThemeResource.Get<Brush>("VpSuccessBgBrush"))
                                    .BorderBrush(ThemeResource.Get<Brush>("VpSuccessBorderBrush"))
                                    .BorderThickness(new Thickness(1))
                                    .Visibility(x => x.Binding(() => vm.SearchAudioOffline).Convert(s => s ? Visibility.Visible : Visibility.Collapsed))
                                    .Child(
                                        new TextBlock().Text("MP3 offline").FontSize(12).FontWeight(FontWeights.SemiBold)
                                            .Foreground(ThemeResource.Get<Brush>("VpSuccessBrush"))),
                                new Border()
                                    .CornerRadius(new CornerRadius(6))
                                    .Padding(new Thickness(8, 2, 8, 2))
                                    .Background(ThemeResource.Get<Brush>("VpSuccessBgBrush"))
                                    .BorderBrush(ThemeResource.Get<Brush>("VpSuccessBorderBrush"))
                                    .BorderThickness(new Thickness(1))
                                    .Visibility(x => x.Binding(() => vm.SearchVideoOffline).Convert(s => s ? Visibility.Visible : Visibility.Collapsed))
                                    .Child(
                                        new TextBlock().Text("MP4 offline").FontSize(12).FontWeight(FontWeights.SemiBold)
                                            .Foreground(ThemeResource.Get<Brush>("VpSuccessBrush")))
                            )
                    )
            );

        var playButton = new Button()
            .MinHeight(48) // target size: primary tier — the media page CTA (a11y #54)
            .Style(ThemeResource.Get<Style>("VpAccentButtonStyle"))
            .Padding(new Thickness(14, 9, 14, 9))
            .CornerRadius(new CornerRadius(8))
            .Command(x => x.Binding(() => vm.PlaySearchResultCommand))
            .Content(
                new StackPanel().Orientation(Orientation.Horizontal).Spacing(8)
                    .Children(
                        new FontIcon().Glyph("\uE768").FontSize(14),
                        new TextBlock().Text("Spela").FontSize(14).FontWeight(FontWeights.SemiBold)
                    )
            );

        var streamButton = new Button()
            .MinHeight(40) // target size: default tier (a11y #54)
            .Padding(new Thickness(14, 9, 14, 9))
            .CornerRadius(new CornerRadius(8))
            .Command(x => x.Binding(() => vm.StreamSearchResultCommand))
            .Content(
                new StackPanel().Orientation(Orientation.Horizontal).Spacing(8)
                    .Children(
                        new FontIcon().Glyph("\uE774").FontSize(14),
                        new TextBlock().Text("Strömma").FontSize(14).FontWeight(FontWeights.SemiBold)
                    )
            );
#if !WINDOWS
        streamButton.Visibility = Visibility.Collapsed;
#endif

        var audioButton = new Button()
            .MinHeight(40) // target size: default tier (a11y #54)
            .Padding(new Thickness(14, 9, 14, 9))
            .CornerRadius(new CornerRadius(8))
            .Command(x => x.Binding(() => vm.DownloadSearchResultAudioCommand))
            .Content(
                new StackPanel().Orientation(Orientation.Horizontal).Spacing(8)
                    .Children(
                        new FontIcon().Glyph("\uE8D6").FontSize(14),
                        new TextBlock().Text("Ladda ner ljud").FontSize(14).FontWeight(FontWeights.SemiBold)
                    )
            );

        var videoButton = new Button()
            .MinHeight(40) // target size: default tier (a11y #54)
            .Padding(new Thickness(14, 9, 14, 9))
            .CornerRadius(new CornerRadius(8))
            .Command(x => x.Binding(() => vm.DownloadSearchResultVideoCommand))
            .Visibility(x => x.Binding(() => vm.SelectedSearchResult)
                .Convert(r => (r?.HasVideo ?? true) ? Visibility.Visible : Visibility.Collapsed))
            .Content(
                new StackPanel().Orientation(Orientation.Horizontal).Spacing(8)
                    .Children(
                        new FontIcon().Glyph("\uE714").FontSize(14),
                        new TextBlock().Text("Ladda ner video").FontSize(14).FontWeight(FontWeights.SemiBold)
                    )
            );

        var actions = new StackPanel()
            .Orientation(Orientation.Horizontal)
            .Spacing(8)
            .Margin(new Thickness(0, 6, 0, 0))
            .Children(playButton, streamButton, audioButton, videoButton);

        return new Border()
            .CornerRadius(new CornerRadius(10))
            .Background(ThemeResource.Get<Brush>("VpSurfaceBrush"))
            .BorderBrush(ThemeResource.Get<Brush>("VpSurfaceStrokeBrush"))
            .BorderThickness(new Thickness(1))
            .Padding(new Thickness(20, 18, 20, 18))
            .Visibility(x => x.Binding(() => vm.HasSelectedSearchResult).Convert(v => v ? Visibility.Visible : Visibility.Collapsed))
            .Child(
                new ScrollViewer()
                    .VerticalScrollBarVisibility(ScrollBarVisibility.Auto)
                    .HorizontalScrollBarVisibility(ScrollBarVisibility.Disabled)
                    .Content(
                        new StackPanel()
                            .Spacing(8)
                            .Children(
                                header,
                                new TextBlock()
                                    .Text(x => x.Binding(() => vm.SearchDetailHint))
                                    .FontSize(12)
                                    .Foreground(ThemeResource.Get<Brush>("VpTextSecondaryBrush"))
                                    .TextWrapping(TextWrapping.Wrap),
                                actions,
                                new StackPanel()
                                    .Spacing(8)
                                    .HorizontalAlignment(HorizontalAlignment.Left)
                                    .Visibility(x => x.Binding(() => vm.IsSearchingDetail).Convert(s => s ? Visibility.Visible : Visibility.Collapsed))
                                    .Children(
                                        new ProgressRing().Width(20).Height(20).IsActive(true),
                                        new TextBlock().Text("Hämtar detaljer...").FontSize(12)
                                    ),
                                new Border()
                                    .CornerRadius(new CornerRadius(8))
                                    .Padding(new Thickness(12, 6, 12, 6))
                                    .Background(ThemeResource.Get<Brush>("VpErrorBgBrush"))
                                    .BorderBrush(ThemeResource.Get<Brush>("VpErrorBorderBrush"))
                                    .BorderThickness(new Thickness(1))
                                    .Visibility(x => x.Binding(() => vm.SelectedSearchDetailError).Convert(s => string.IsNullOrEmpty(s) ? Visibility.Collapsed : Visibility.Visible))
                                    // Assertive live region (#55): a fetch failure is a failure surface.
                                    .Child(detailErrorText),
                                // Description last: the long, scrollable content.
                                new TextBlock()
                                    .Text(x => x.Binding(() => vm.SelectedSearchResult).Convert(r => r?.Description ?? string.Empty))
                                    .FontSize(14)
                                    .Foreground(ThemeResource.Get<Brush>("VpTextSecondaryBrush"))
                                    .TextWrapping(TextWrapping.Wrap)
                                    .Visibility(x => x.Binding(() => vm.SelectedSearchResult).Convert(r => !string.IsNullOrEmpty(r?.Description) ? Visibility.Visible : Visibility.Collapsed))
                            )
                    )
            );
    }

    /// <summary>
    /// Studio Black collection header: section chips (Alla filer / Ljudfiler /
    /// Videofiler / Misslyckades, with counts) on the left, the retry CTA + sort +
    /// filter + library-folder chip on the right. Replaces the old 230px sidebar.
    /// </summary>
    private Grid BuildCollectionHeader(LibraryViewModel vm)
    {
        var localFilterBox = new TextBox()
            .PlaceholderText("Filtrera...")
            .FontSize(12)
            .Padding(new Thickness(10, 8, 10, 8))
            .CornerRadius(new CornerRadius(6))
            .Width(140);

        localFilterBox.TextChanged += (s, _) =>
        {
            if (s is TextBox tb)
            {
                vm.LocalSearchQuery = tb.Text;
            }
        };

        // Section chip: glyph + label + count, accent-tinted when active.
        Button SectionChip(string glyph, string label, LibrarySidebarSection section, Func<string>? countFunc)
        {
            var chip = new Button()
                .MinHeight(32) // target size: compact tier (a11y #54)
                .Padding(new Thickness(10, 6, 10, 6))
                .CornerRadius(new CornerRadius(8))
                .Command(new RelayCommand(() => { vm.ActiveSection = section; return Task.CompletedTask; }))
                .Background(x => x.Binding(() => vm.ActiveSection).Convert(sec => sec == section
                    ? BrushFromResource("VpAccentBgBrush", VpColors.AccentTint(0x22))
                    : BrushFromResource("VpSurfaceAltBrush", new SolidColorBrush(Colors.Transparent))))
                .BorderBrush(x => x.Binding(() => vm.ActiveSection).Convert(sec => sec == section
                    ? BrushFromResource("VpAccentBorderBrush", new SolidColorBrush(Colors.Transparent))
                    : BrushFromResource("VpSurfaceStrokeBrush", new SolidColorBrush(Colors.Transparent))))
                .BorderThickness(new Thickness(1))
                .Content(
                    new StackPanel().Orientation(Orientation.Horizontal).Spacing(8)
                        .VerticalAlignment(VerticalAlignment.Center)
                        .Children(
                            new FontIcon().Glyph(glyph).FontSize(14).VerticalAlignment(VerticalAlignment.Center),
                            new TextBlock().Text(label).FontSize(12).FontWeight(FontWeights.SemiBold).VerticalAlignment(VerticalAlignment.Center)
                        )
                );

            if (countFunc is not null)
            {
                chip.Content = new Grid()
                    .ColumnDefinitions(
                        new ColumnDefinition { Width = GridLength.Auto },
                        new ColumnDefinition { Width = GridLength.Auto }
                    )
                    .ColumnSpacing(8)
                    .Children(
                        new StackPanel().Orientation(Orientation.Horizontal).Spacing(8)
                            .VerticalAlignment(VerticalAlignment.Center)
                            .Grid(column: 0)
                            .Children(
                                new FontIcon().Glyph(glyph).FontSize(14).VerticalAlignment(VerticalAlignment.Center),
                                new TextBlock().Text(label).FontSize(12).FontWeight(FontWeights.SemiBold).VerticalAlignment(VerticalAlignment.Center)
                            ),
                        new Border()
                            .Grid(column: 1)
                            .VerticalAlignment(VerticalAlignment.Center)
                            .Padding(new Thickness(5, 1, 5, 1))
                            .MinWidth(16)
                            .CornerRadius(new CornerRadius(6))
                            .Background(ThemeResource.Get<Brush>("VpSurfaceAltBrush"))
                            .Child(
                                new TextBlock()
                                    .Text(x => x.Binding(() => vm.SidebarCountsVersion).Convert(_ => countFunc()))
                                    .FontSize(11)
                                    .FontWeight(FontWeights.SemiBold)
                                    .Foreground(ThemeResource.Get<Brush>("VpTextSecondaryBrush"))
                                    .HorizontalAlignment(HorizontalAlignment.Center)
                            )
                    );
            }

            return chip;
        }

        // ScrollViewer (not a bare StackPanel): at narrow window widths the four chips +
        // counts overflow the header and clip mid-word ("Alla fi", "Misslyckac") — E2E D3.
        // The ScrollViewer's horizontal ScrollMode is enabled so the row scrolls when it
        // does not fit; the scrollbar itself stays hidden (Auto) and only appears while
        // scrolling. WrapGrid was tried first but crashes WinUI 3 at startup
        // (0xc000027b in Microsoft.UI.Xaml.dll), so it is deliberately not used.
        var chipsScroll = new ScrollViewer()
            .HorizontalScrollBarVisibility(ScrollBarVisibility.Hidden)
            .VerticalScrollBarVisibility(ScrollBarVisibility.Disabled)
            .HorizontalScrollMode(ScrollMode.Auto)
            .VerticalAlignment(VerticalAlignment.Center)
            .Content(
                new StackPanel()
                    .Orientation(Orientation.Horizontal)
                    .Spacing(8)
                    .VerticalAlignment(VerticalAlignment.Center)
                    .Children(
                        SectionChip("\uE8B7", "Alla filer", LibrarySidebarSection.AllMedia, () => vm.TotalCount.ToString()),
                        SectionChip("\uE8D6", "Ljudfiler", LibrarySidebarSection.AudioOnly, () => vm.AudioCount.ToString()),
                        SectionChip("\uE714", "Videofiler", LibrarySidebarSection.VideoOnly, () => vm.VideoCount.ToString()),
                        SectionChip("\uE783", "Misslyckades", LibrarySidebarSection.FailedOnly, () => vm.FailedCount.ToString())
                    )
            );

        // A Star-column Grid gives the ScrollViewer a bounded width, so it scrolls
        // instead of being measured at the chips' full desired width (which clipped).
        var chips = new Grid()
            .ColumnDefinitions(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) })
            .Children(chipsScroll.Grid(column: 0));

        // Library folder chip: the old sidebar's folder box, demoted to the header.
        var folderChip = new Border()
            .CornerRadius(new CornerRadius(8))
            .Padding(new Thickness(8, 4, 8, 4))
            .Background(ThemeResource.Get<Brush>("VpSurfaceAltBrush"))
            .BorderBrush(ThemeResource.Get<Brush>("VpSurfaceStrokeBrush"))
            .BorderThickness(new Thickness(1))
            .VerticalAlignment(VerticalAlignment.Center)
            .Child(
                new StackPanel()
                    .Orientation(Orientation.Horizontal)
                    .Spacing(8)
                    .VerticalAlignment(VerticalAlignment.Center)
                    .Children(
                        new FontIcon().Glyph("\uED25").FontSize(12).Foreground(ThemeResource.Get<Brush>("VpAccentBrush")).VerticalAlignment(VerticalAlignment.Center),
                        new TextBlock()
                            .Text(x => x.Binding(() => vm.RootPathDisplay))
                            .FontSize(11)
                            .Foreground(ThemeResource.Get<Brush>("VpTextSecondaryBrush"))
                            .TextTrimming(TextTrimming.CharacterEllipsis)
                            .MaxWidth(180)
                            .VerticalAlignment(VerticalAlignment.Center),
                        WithTip(
                            new Button()
                                .MinHeight(32) // target size: compact tier (a11y #54)
                                .Padding(new Thickness(6, 2, 6, 2))
                                .CornerRadius(new CornerRadius(4))
                                .Command(x => x.Binding(() => vm.BrowseCommand))
                                .Content(new TextBlock().Text("Byt").FontSize(11)),
                            "Byt biblioteksmapp"),
                        WithTip(
                            new Button()
                                .MinHeight(32) // target size: compact tier (a11y #54)
                                .MinWidth(28)
                                .Padding(new Thickness(6, 2, 6, 2))
                                .CornerRadius(new CornerRadius(4))
                                .Command(x => x.Binding(() => vm.OpenRootFolderCommand))
                                .Content(new FontIcon().Glyph("\uE838").FontSize(11)),
                            "Öppna mapp"),
                        WithTip(
                            new Button()
                                .MinHeight(32) // target size: compact tier (a11y #54)
                                .MinWidth(28)
                                .Padding(new Thickness(6, 2, 6, 2))
                                .CornerRadius(new CornerRadius(4))
                                .Command(x => x.Binding(() => vm.ResyncCommand))
                                .Content(new FontIcon().Glyph("\uE895").FontSize(11)),
                            "Synchronisera biblioteket")
                    )
            );

        return new Grid()
            .Visibility(x => x.Binding(() => vm.IsCollectionActive).Convert(a => a ? Visibility.Visible : Visibility.Collapsed))
            .RowDefinitions(
                new RowDefinition { Height = GridLength.Auto }, // Chips row
                new RowDefinition { Height = GridLength.Auto }  // Tools row
            )
            .RowSpacing(8)
            .Children(
                chips.Grid(row: 0),
                new Grid()
                    .Grid(row: 1)
                    .ColumnDefinitions(
                        new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) },
                        new ColumnDefinition { Width = GridLength.Auto },
                        new ColumnDefinition { Width = GridLength.Auto },
                        new ColumnDefinition { Width = GridLength.Auto },
                        new ColumnDefinition { Width = GridLength.Auto }
                    )
                    .ColumnSpacing(8)
                    .Children(
                        new TextBlock()
                            .Grid(column: 0)
                            .Text(x => x.Binding(() => vm.SectionTitle))
                            .FontSize(16)
                            .FontWeight(FontWeights.Bold)
                            .VerticalAlignment(VerticalAlignment.Center)
                            .TextTrimming(TextTrimming.CharacterEllipsis),

                        // Retry failed (failed section only)
                        new Button()
                            .Grid(column: 1)
                            .MinHeight(32) // target size: compact tier (a11y #54)
                            .Style(ThemeResource.Get<Style>("VpAccentButtonStyle"))
                            .Padding(new Thickness(10, 6, 10, 6))
                            .CornerRadius(new CornerRadius(6))
                            .VerticalAlignment(VerticalAlignment.Center)
                            .Visibility(x => x.Binding(() => vm.IsFailedActive).Convert(f => f ? Visibility.Visible : Visibility.Collapsed))
                            .Command(x => x.Binding(() => vm.RetryFailedCommand))
                            .Content(
                                new StackPanel().Orientation(Orientation.Horizontal).Spacing(8)
                                    .Children(
                                        new FontIcon().Glyph("\uE72C").FontSize(12),
                                        new TextBlock().Text("Försök igen").FontSize(12).FontWeight(FontWeights.SemiBold)
                                    )
                            ),

                        // Sort dropdown
                        new ComboBox()
                            .Grid(column: 2)
                            .Width(130)
                            .VerticalAlignment(VerticalAlignment.Center)
                            .SelectedIndex(x => x.Binding(() => vm.SortIndex).TwoWay())
                            .ItemsSource(new[] { "Nyast först", "Titel A–Ö", "Längst först" }),

                        localFilterBox.Grid(column: 3),

                        new StackPanel()
                            .Grid(column: 4)
                            .Orientation(Orientation.Horizontal)
                            .Spacing(4)
                            .VerticalAlignment(VerticalAlignment.Center)
                            .Children(
                                folderChip,
                                WithTip(
                                    new Button()
                                        .MinHeight(32) // target size: compact tier (a11y #54)
                                        .MinWidth(32)
                                        .Padding(new Thickness(8, 6, 8, 6))
                                        .CornerRadius(new CornerRadius(6))
                                        .VerticalAlignment(VerticalAlignment.Center)
                                        .Command(new RelayCommand(() => { vm.GridBrowse = !vm.GridBrowse; ApplyBrowseMode(vm); return Task.CompletedTask; }))
                                        .Content(new FontIcon()
                                            .FontSize(14)
                                            .Glyph(x => x.Binding(() => vm.GridBrowse).Convert(g => g ? "\uE8FD" : "\uE80D"))),
                                    "Byt listningsläge (rutor / lista)")
                            )
                    )
            );
    }


    /// <summary>Swaps the collection between row cards (ListView) and the tile grid
    /// (GridView). The mode lives on the VM (GridBrowse) so the toggle glyph binds;
    /// the swap is direct visibility assignment (D1: code-driven).</summary>
    private void ApplyBrowseMode(LibraryViewModel vm)
    {
        if (_libraryList is null || _gridView is null)
        {
            return;
        }

        _libraryList.Visibility = vm.GridBrowse ? Visibility.Collapsed : Visibility.Visible;
        _gridView.Visibility = vm.GridBrowse ? Visibility.Visible : Visibility.Collapsed;
    }

    private Grid BuildCollectionListArea(LibraryViewModel vm)
    {
        var libraryList = new ListView()
            .ItemsSource(x => x.Binding(() => vm.FilteredItems))
            .SelectedItem(x => x.Binding(() => vm.SelectedItem).TwoWay())
            .IsItemClickEnabled(true)
            // Single (not None): with the default None mode WinUI never raises
            // ItemClick, so clicking a row never loaded it into the player (E2E D2).
            .SelectionMode(ListViewSelectionMode.Single);
        libraryList.ItemTemplate = Application.Current.Resources["LibraryItemTemplate"] as DataTemplate;
        libraryList.ItemClick += (_, e) =>
        {
            // Selecting an item only loads it into the player (no auto-play);
            // the play button in the player / action bar starts playback.
            if (e.ClickedItem is LibraryItem item)
            {
                vm.SelectedItem = item;
            }
        };

        // Tile grid mode: GridView (WinUI-native virtualizing grid whose default items
        // panel wraps). The VariableSizedWrapGrid/WrapGrid panel family is what silently
        // killed the app in the first phase-3 attempt (D3 family), so the wrap comes from
        // GridView itself, never from an ItemsPanelTemplate override.
        var gridView = new GridView()
            .ItemsSource(x => x.Binding(() => vm.FilteredItems))
            .SelectedItem(x => x.Binding(() => vm.SelectedItem).TwoWay())
            .IsItemClickEnabled(true)
            // Single (not None): ItemClick only fires in a selection mode (E2E D2).
            .SelectionMode(ListViewSelectionMode.Single)
            .Visibility(Visibility.Collapsed);
        gridView.ItemTemplate = Application.Current.Resources["LibraryTileTemplate"] as DataTemplate;
        gridView.ItemClick += (_, e) =>
        {
            if (e.ClickedItem is LibraryItem item)
            {
                vm.SelectedItem = item;
            }
        };
        _libraryList = libraryList;
        _gridView = gridView;

        // Search CTA (hidden in the failed section, which offers a retry instead)
        var emptySearchCta = new Button()
            .MinHeight(48) // target size: primary tier — empty-state CTA (a11y #54)
            .Style(ThemeResource.Get<Style>("VpAccentButtonStyle"))
            .Padding(new Thickness(14, 9, 14, 9))
            .CornerRadius(new CornerRadius(6))
            .HorizontalAlignment(HorizontalAlignment.Center)
            .Visibility(x => x.Binding(() => vm.ActiveSection).Convert(sec => sec == LibrarySidebarSection.FailedOnly ? Visibility.Collapsed : Visibility.Visible))
            .Content(
                new StackPanel().Orientation(Orientation.Horizontal).Spacing(8)
                    .Children(
                        new FontIcon().Glyph("\uE721").FontSize(14),
                        new TextBlock().Text("Öppna YouTube-sökning").FontSize(12).FontWeight(FontWeights.SemiBold)
                    )
            )
            .Command(new RelayCommand(() => { vm.ActiveSection = LibrarySidebarSection.YouTubeSearch; return Task.CompletedTask; }));

        // Retry CTA (failed section only)
        var emptyRetryCta = new Button()
            .MinHeight(48) // target size: primary tier — empty-state CTA (a11y #54)
            .Style(ThemeResource.Get<Style>("VpAccentButtonStyle"))
            .Padding(new Thickness(14, 9, 14, 9))
            .CornerRadius(new CornerRadius(6))
            .HorizontalAlignment(HorizontalAlignment.Center)
            .Visibility(x => x.Binding(() => vm.ActiveSection).Convert(sec => sec == LibrarySidebarSection.FailedOnly ? Visibility.Visible : Visibility.Collapsed))
            .Command(x => x.Binding(() => vm.RetryFailedCommand))
            .Content(
                new StackPanel().Orientation(Orientation.Horizontal).Spacing(8)
                    .Children(
                        new FontIcon().Glyph("\uE72C").FontSize(14),
                        new TextBlock().Text("Försök igen").FontSize(12).FontWeight(FontWeights.SemiBold)
                    )
            );

        var emptyCollection = new StackPanel()
            .VerticalAlignment(VerticalAlignment.Center)
            .HorizontalAlignment(HorizontalAlignment.Center)
            .Spacing(12)
            .Visibility(x => x.Binding(() => vm.ShowCollectionEmptyState).Convert(show => show ? Visibility.Visible : Visibility.Collapsed))
            .Children(
                new FontIcon().Glyph(x => x.Binding(() => vm.ActiveSection).Convert(sec => sec == LibrarySidebarSection.FailedOnly ? "\uE783" : "\uE8B7")).FontSize(44).Foreground(ThemeResource.Get<Brush>("VpTextSecondaryBrush")).HorizontalAlignment(HorizontalAlignment.Center),
                new TextBlock().Text(x => x.Binding(() => vm.EmptyStateTitle)).FontSize(16).FontWeight(FontWeights.SemiBold).HorizontalAlignment(HorizontalAlignment.Center),
                new TextBlock().Text(x => x.Binding(() => vm.EmptyStateHint))
                    .FontSize(12).Foreground(ThemeResource.Get<Brush>("VpTextSecondaryBrush")).HorizontalAlignment(HorizontalAlignment.Center),
                emptySearchCta,
                emptyRetryCta
            );

        // First-launch state: no library folder chosen yet — ask the user to pick one.
        // This is the view's single accent action until a folder exists.
        var noRootCard = new StackPanel()
            .VerticalAlignment(VerticalAlignment.Center)
            .HorizontalAlignment(HorizontalAlignment.Center)
            .Spacing(12)
            .Visibility(x => x.Binding(() => vm.IsRootSet).Convert(set => set ? Visibility.Collapsed : Visibility.Visible))
            .Children(
                new FontIcon().Glyph("\uED25").FontSize(44).Foreground(ThemeResource.Get<Brush>("VpTextSecondaryBrush")).HorizontalAlignment(HorizontalAlignment.Center),
                new TextBlock().Text("Välj var ditt bibliotek ska sparas").FontSize(16).FontWeight(FontWeights.SemiBold).HorizontalAlignment(HorizontalAlignment.Center),
                new TextBlock().Text("Dina nedladdningar lagras i den mapp du väljer. Du kan ändra mappen när som helst under Biblioteksmapp i sidopanelen.")
                    .FontSize(12)
                    .Foreground(ThemeResource.Get<Brush>("VpTextSecondaryBrush")).HorizontalAlignment(HorizontalAlignment.Center),
                new Button()
                    .Style(ThemeResource.Get<Style>("VpAccentButtonStyle"))
                    .Padding(new Thickness(14, 9, 14, 9))
                    .CornerRadius(new CornerRadius(6))
                    .HorizontalAlignment(HorizontalAlignment.Center)
                    .Command(x => x.Binding(() => vm.BrowseCommand))
                    .Content(
                        new StackPanel().Orientation(Orientation.Horizontal).Spacing(8)
                            .Children(
                                new FontIcon().Glyph("\uED25").FontSize(14),
                                new TextBlock().Text("Välj mapp").FontSize(12).FontWeight(FontWeights.SemiBold)
                            )
                    )
            );

        return new Grid()
            .Visibility(x => x.Binding(() => vm.IsCollectionActive).Convert(a => a ? Visibility.Visible : Visibility.Collapsed))
            .Children(
                noRootCard,
                emptyCollection,
                libraryList,
                gridView
            );
    }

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


    private static Border BuildLibraryErrorCard(LibraryViewModel vm)
    {
        var errorText = new TextBlock()
            .Text(x => x.Binding(() => vm.Error))
            .FontSize(12)
            .TextWrapping(TextWrapping.Wrap)
            .VerticalAlignment(VerticalAlignment.Center);
        AutomationProperties.SetLiveSetting(errorText, AutomationLiveSetting.Assertive);

        return new Border()
            .CornerRadius(new CornerRadius(8))
            .Padding(new Thickness(12, 6, 12, 6))
            .Background(ThemeResource.Get<Brush>("VpErrorBgBrush"))
            .BorderBrush(ThemeResource.Get<Brush>("VpErrorBorderBrush"))
            .BorderThickness(new Thickness(1))
            .Visibility(x => x.Binding(() => vm.Error).Convert(s => string.IsNullOrEmpty(s) ? Visibility.Collapsed : Visibility.Visible))
            .Child(
                new Grid()
                    .ColumnDefinitions(
                        new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) },
                        new ColumnDefinition { Width = GridLength.Auto },
                        new ColumnDefinition { Width = GridLength.Auto }
                    )
                    .Children(
                        new StackPanel()
                            .Grid(column: 0)
                            .Orientation(Orientation.Horizontal)
                            .Spacing(8)
                            .VerticalAlignment(VerticalAlignment.Center)
                            .Children(
                                new FontIcon().Glyph("\uE783").FontSize(14).Foreground(ThemeResource.Get<Brush>("VpErrorBrush")),
                                // Assertive live region (#55): a download failure is a
                                // failure surface — announced immediately.
                                errorText
                            ),
                        new Button()
                            .Grid(column: 1)
                            .MinHeight(32) // target size: compact tier (a11y #54)
                            .Padding(new Thickness(10, 6, 10, 6))
                            .CornerRadius(new CornerRadius(4))
                            .Margin(new Thickness(8, 0, 0, 0))
                            .Command(x => x.Binding(() => vm.RetryFailedCommand))
                            .Content("Försök igen")
                            .FontSize(12)
                            .Visibility(x => x.Binding(() => vm.HasFailedItems)
                                .Convert(b => b ? Visibility.Visible : Visibility.Collapsed)),
                        WithTip(
                            new Button()
                                .Grid(column: 2)
                                .MinHeight(32) // target size: compact tier (a11y #54)
                                .MinWidth(32)
                                .Padding(new Thickness(8, 4, 8, 4))
                                .CornerRadius(new CornerRadius(4))
                                .Margin(new Thickness(6, 0, 0, 0))
                                .Command(x => x.Binding(() => vm.ClearErrorCommand))
                                .Content(new FontIcon().Glyph("\uE711").FontSize(12)),
                            "Dölj meddelandet")
                    )
            );
    }

    private static Border BuildLibraryProgressCard(LibraryViewModel vm)
    {
        // Polite live region (#55): JobTitle changes once per queued job, so it is safe to
        // announce — the percent bar beside it is not a live region (per-tick updates would
        // storm the screen reader).
        var jobTitle = new TextBlock()
            .Text(x => x.Binding(() => vm.JobTitle))
            .FontSize(12)
            .FontWeight(FontWeights.SemiBold)
            .TextTrimming(TextTrimming.CharacterEllipsis)
            .VerticalAlignment(VerticalAlignment.Center);
        AutomationProperties.SetLiveSetting(jobTitle, AutomationLiveSetting.Polite);

        var queueCountText = new TextBlock()
            .Text(x => x.Binding(() => vm.QueueCount).Convert(n => $"{n} i kön"))
            .FontSize(12)
            .Foreground(ThemeResource.Get<Brush>("VpTextSecondaryBrush"));
        AutomationProperties.SetLiveSetting(queueCountText, AutomationLiveSetting.Polite);

        return new Border()
            .CornerRadius(new CornerRadius(8))
            .Padding(new Thickness(12, 8, 12, 8))
            .Background(ThemeResource.Get<Brush>("VpSurfaceBrush"))
            .BorderBrush(ThemeResource.Get<Brush>("VpSurfaceStrokeBrush"))
            .BorderThickness(new Thickness(1))
            .Visibility(x => x.Binding(() => vm.IsQueueActive).Convert(b => b ? Visibility.Visible : Visibility.Collapsed))
            .Child(
                new Grid()
                    .RowDefinitions(
                        new RowDefinition { Height = GridLength.Auto },
                        new RowDefinition { Height = GridLength.Auto }
                    )
                    .RowSpacing(8)
                    .Children(
                        new Grid()
                            .Grid(row: 0)
                            .ColumnDefinitions(
                                new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) },
                                new ColumnDefinition { Width = GridLength.Auto }
                            )
                            .Children(
                                new StackPanel()
                                    .Grid(column: 0)
                                    .Orientation(Orientation.Horizontal)
                                    .Spacing(8)
                                    .Children(
                                        new ProgressRing()
                                            .Width(14)
                                            .Height(14)
                                            .IsActive(true)
                                            .VerticalAlignment(VerticalAlignment.Center),
                                        jobTitle
                                    ),
                                new StackPanel()
                                    .Grid(column: 1)
                                    .Orientation(Orientation.Horizontal)
                                    .Spacing(8)
                                    .Children(
                                        // Queue badge (Kö N) — visible when more jobs are queued
                                        new Border()
                                            .Padding(new Thickness(8, 3, 8, 3))
                                            .CornerRadius(new CornerRadius(6))
                                            .Background(ThemeResource.Get<Brush>("VpSurfaceAltBrush"))
                                            .Visibility(x => x.Binding(() => vm.QueueCount).Convert(n => n > 0 ? Visibility.Visible : Visibility.Collapsed))
                                            // Polite live region (#55): announced when the queue size changes.
                                            .Child(queueCountText),
                                        new Button()
                                            .MinHeight(32) // target size: compact tier (a11y #54)
                                            .Padding(new Thickness(10, 6, 10, 6))
                                            .CornerRadius(new CornerRadius(4))
                                            .Command(x => x.Binding(() => vm.StopDownloadCommand))
                                            .Content(
                                                new StackPanel().Orientation(Orientation.Horizontal).Spacing(4)
                                                    .Children(
                                                        new FontIcon().Glyph("\uE711").FontSize(12),
                                                        new TextBlock().Text("Avbryt").FontSize(12)
                                                    )
                                            )
                                    )
                            ),
                        new ProgressBar()
                            .Grid(row: 1)
                            .Height(4)
                            .CornerRadius(new CornerRadius(2))
                            .Maximum(100)
                            .Value(x => x.Binding(() => vm.JobPercent))
                            .IsIndeterminate(x => x.Binding(() => vm.IsFetching))
                    )
            );
    }

    /// <summary>
    /// The download queue drawer: a right-edge overlay (over the content column) with
    /// one row per job (queued, downloading, finished) with live per-item progress,
    /// plus a per-item log panel that opens when a row is clicked. Driven by
    /// SyncQueueDrawer (visible only while the queue panel is open in library mode).
    /// </summary>
    private static Border BuildQueueDrawer(LibraryViewModel vm)
    {
        var queueList = new ListView()
            .Padding(new Thickness(4, 4, 4, 4))
            .IsItemClickEnabled(true)
            // Single (not None): ItemClick only fires in a selection mode (E2E D2).
            .SelectionMode(ListViewSelectionMode.Single)
            .ItemsSource(x => x.Binding(() => vm.QueueEntries))
            .SelectedItem(x => x.Binding(() => vm.SelectedQueueEntry).TwoWay());
        queueList.ItemTemplate = Application.Current.Resources["QueueEntryTemplate"] as DataTemplate;
        queueList.ItemClick += (_, e) =>
        {
            if (e.ClickedItem is LibraryQueueEntry entry)
            {
                // Select the row so its log shows in the log panel. A failed row's
                // log panel exposes a "Försök igen" button that re-queues it
                // (vm.RetryQueueEntryCommand) — auto-retrying here instead would
                // flip the entry to Queued and hide that button.
                vm.SelectedQueueEntry = entry;
            }
        };

        return new Border()
            .CornerRadius(new CornerRadius(12, 0, 0, 12))
            .Background(ThemeResource.Get<Brush>("VpSurfaceBrush"))
            .BorderBrush(ThemeResource.Get<Brush>("VpSurfaceStrokeBrush"))
            .BorderThickness(new Thickness(1, 1, 0, 1))
            .Padding(new Thickness(12, 10, 12, 10))
            // Fixed-width, right-anchored pane (Gestalt common region): the drawer is a
            // pane over the content column, not a full-width sheet that covers the list.
            .HorizontalAlignment(HorizontalAlignment.Right)
            .Width(400)
            .VerticalAlignment(VerticalAlignment.Stretch)
            .Child(
                new Grid()
                    .RowDefinitions(
                        new RowDefinition { Height = GridLength.Auto }, // Header: label + count + actions
                        new RowDefinition { Height = new GridLength(1, GridUnitType.Star) }, // Queue rows
                        new RowDefinition { Height = GridLength.Auto }  // Per-item log panel
                    )
                    .RowSpacing(8)
                    .Children(
                        new Grid()
                            .Grid(row: 0)
                            .Children(
                                new StackPanel()
                                    .Grid(row: 0)
                                    .Orientation(Orientation.Horizontal)
                                    .Spacing(8)
                                    .Children(
                                        new FontIcon()
                                            .Glyph("\uE9D2")
                                            .FontSize(14),
                                        new TextBlock()
                                            .Text("Laddningskön")
                                            .FontSize(14)
                                            .FontWeight(FontWeights.SemiBold),
                                        new TextBlock()
                                            .Text(x => x.Binding(() => vm.QueueCountText))
                                            .FontSize(12)
                                            .Foreground(ThemeResource.Get<Brush>("VpTextSecondaryBrush"))
                                    ),
                                new StackPanel()
                                    .Grid(row: 0)
                                    .HorizontalAlignment(HorizontalAlignment.Right)
                                    .Orientation(Orientation.Horizontal)
                                    .Spacing(8)
                                    .Children(
                                        new Button()
                                            .MinHeight(32) // target size: compact tier (a11y #54)
                                            .Content("Rensa klara")
                                            .FontSize(12)
                                            .Padding(new Thickness(10, 6, 10, 6))
                                            .CornerRadius(new CornerRadius(6))
                                            .Command(x => x.Binding(() => vm.ClearFinishedQueueEntriesCommand)),
                                        // "Rensa väntande" (not just "Rensa"): this only removes
                                        // not-yet-started jobs — the active download keeps running.
                                        new Button()
                                            .MinHeight(32) // target size: compact tier (a11y #54)
                                            .Content("Rensa väntande")
                                            .FontSize(12)
                                            .Padding(new Thickness(10, 6, 10, 6))
                                            .CornerRadius(new CornerRadius(6))
                                            .Command(x => x.Binding(() => vm.ClearQueueCommand))
                                    )
                            ),
                        queueList.Grid(row: 1),
                        BuildQueueLogPanel(vm).Grid(row: 2)
                    )
            );
    }

    /// <summary>
    /// Log panel for the currently selected queue row: the live yt-dlp output of that item,
    /// auto-scrolling to the newest line while it downloads.
    /// </summary>
    private static Border BuildQueueLogPanel(LibraryViewModel vm)
    {
        // The log text is driven from code (not a binding): a binding to the
        // SelectedQueueEntry object never re-evaluates when the entry appends lines,
        // so the text used to sit frozen after a row was clicked.
        var logText = new TextBlock()
            .TextWrapping(TextWrapping.Wrap)
            .FontSize(12);

        var logViewer = new ScrollViewer()
            .MaxHeight(170)
            .VerticalScrollBarVisibility(ScrollBarVisibility.Auto)
            .HorizontalScrollBarVisibility(ScrollBarVisibility.Disabled)
            .Padding(new Thickness(10, 8, 10, 8))
            .CornerRadius(new CornerRadius(8))
            .Background(ThemeResource.Get<Brush>("VpSurfaceAltBrush"))
            .Content(logText);

        var noLogsPlaceholder = new TextBlock()
            .Text("Inga loggar ännu.")
            .FontSize(12)
            .Foreground(ThemeResource.Get<Brush>("VpTextSecondaryBrush"))
            .Visibility(Visibility.Collapsed); // driven in code

        var retryButton = new Button()
            .MinHeight(32) // target size: compact tier (a11y #54)
            .Content("Försök igen")
            .FontSize(12)
            .Padding(new Thickness(12, 6, 12, 6))
            .CornerRadius(new CornerRadius(6))
            .Visibility(Visibility.Collapsed) // driven in code
            .HorizontalAlignment(HorizontalAlignment.Left);
        retryButton.Click += (_, _) => vm.RetryQueueEntryCommand.Execute(vm.SelectedQueueEntry);

        // Keeps the log text, the placeholder and the retry button in sync with the
        // tracked entry, and follows the newest line — but only while the user is
        // already at the bottom, so reading older lines isn't yanked away.
        LibraryQueueEntry? tracked = null;
        void SyncFromTracked(bool forceScroll)
        {
            logText.Text = tracked?.JoinedLogs ?? string.Empty;
            noLogsPlaceholder.Visibility = tracked is null || !tracked.HasLogs
                ? Visibility.Visible
                : Visibility.Collapsed;
            retryButton.Visibility = tracked is { IsFailed: true }
                ? Visibility.Visible
                : Visibility.Collapsed;

            var nearBottom = logViewer.VerticalOffset + logViewer.ViewportHeight >= logViewer.ScrollableHeight - 64;
            if (forceScroll || nearBottom)
            {
                logViewer.ScrollToVerticalOffset(double.PositiveInfinity);
            }
        }
        void EntryPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            if (e.PropertyName is nameof(LibraryQueueEntry.JoinedLogs)
                or nameof(LibraryQueueEntry.HasLogs)
                or nameof(LibraryQueueEntry.IsFailed))
            {
                SyncFromTracked(false);
            }
        }
        vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName != nameof(LibraryViewModel.SelectedQueueEntry))
            {
                return;
            }
            if (tracked is not null)
            {
                tracked.PropertyChanged -= EntryPropertyChanged;
            }
            tracked = vm.SelectedQueueEntry;
            if (tracked is not null)
            {
                tracked.PropertyChanged += EntryPropertyChanged;
            }
            SyncFromTracked(true);
        };

        return new Border()
            .Padding(new Thickness(10, 8, 10, 8))
            .CornerRadius(new CornerRadius(8))
            .Visibility(x => x.Binding(() => vm.IsQueuePanelExpanded)
                .Convert(b => b ? Visibility.Visible : Visibility.Collapsed))
            .Child(
                new StackPanel()
                    .Spacing(8)
                    .Children(
                        // Log panel header with an explicit close (deselect) affordance —
                        // before this the only way to hide the panel was clearing the queue.
                        new Grid()
                            .Children(
                                new TextBlock()
                                    .Text(x => x.Binding(() => vm.SelectedQueueEntry)
                                        .Convert(e => e is null ? "Logg" : $"Logg — {e.Title}"))
                                    .FontSize(12)
                                    .FontWeight(FontWeights.SemiBold),
                                WithTip(
                                    new Button()
                                        .HorizontalAlignment(HorizontalAlignment.Right)
                                        .Padding(new Thickness(10, 6, 10, 6))
                                        .CornerRadius(new CornerRadius(4))
                                        .Command(new RelayCommand(() => { vm.SelectedQueueEntry = null; return Task.CompletedTask; }))
                                        .Content(new TextBlock().Text("Dölj").FontSize(12)),
                                    "Dölj loggen")
                            ),
                        noLogsPlaceholder,
                        retryButton,
                        logViewer
                    )
            );
    }


    /// <summary>
    /// Builds the persistent player — the core of the media-app redesign:
    ///  - the video host: MediaPlayerElement + the four overlay states. It lives inside
    ///    the content column and is revealed by theater mode (SyncTheater); theater
    ///    stays the primary player.
    ///  - the player bar: a Spotify-style persistent bottom band (thumbnail, title/meta,
    ///    transport, seek, kind switch, theater/pop-out/close) in the dock row.
    ///  - the dock band: queue + error InfoBars above the bar (the old status band).
    /// All dynamic visibility is code-driven (SyncPlayerVisibility / SyncDockState /
    /// SyncTheater): markup visibility bindings on computed VM props never re-evaluate
    /// (D1 lesson) — which also retires the kind-switch markup binding defect.
    /// </summary>
    private void BuildPlayer(LibraryViewModel vm, Action exitTheater)
    {
        // ── Video host: surface + overlays (the theater stage) ───────────────────
        _playerVideoHost = new Grid();
        // The video host and the dock live outside every mode view, so their vm.* bindings
        // resolve against THIS DataContext — without it every binding in the player
        // silently dead-ends (the old stage column never set one: its title / source
        // badge / stream-status bindings rendered empty in the baseline screenshots).
        _playerVideoHost.DataContext(vm);
#if WINDOWS
        var dockedPlayer = new MediaPlayerElement()
            .Stretch(Stretch.Uniform)
            .Background(new SolidColorBrush(Colors.Black))
            // Visibility driven by SyncPlayerVisibility (code) — the markup binding never
            // re-evaluated (E2E defect: player surface stayed visible under overlays).
            .Visibility(Visibility.Collapsed)
            .AutoPlay(false)
            .AreTransportControlsEnabled(false)
            .Source(x => x.Binding(() => vm.PlayerSourceUri).Convert(uri =>
                string.IsNullOrEmpty(uri)
                    ? null!
                    : Windows.Media.Core.MediaSource.CreateFromUri(new Uri(uri))));
        // "Spela" is a view-model event: the element's transport Play is the only way to
        // start playback, and a source set by a binding is not open yet when the event
        // fires. Queue the play and run it on MediaOpened.
        var playPending = false;
        void TryPlay()
        {
            var player = dockedPlayer.MediaPlayer;
            if (player?.Source is null)
            {
                playPending = true;
                return;
            }
            playPending = false;
            player.Play();
        }

        // Video-hero promotion (#76): called from the playback-state hook below on
        // every transition into Playing with video content — the bar's ▶ never raises
        // PlaybackRequested, so the media state is the only signal covering all start
        // paths (▶, VM Spela, stream-ready). Re-promotion is deliberate: an explicit
        // ▶ resume after "Tillbaka" re-enters theater (the video is the hero while
        // playing); there is no memory of a previous exit. Audio-only playback never
        // promotes; while the pop-out window is open it owns playback, so the docked
        // state must not steal it back.
        void PromoteVideoToTheater()
        {
            if (_theaterMode || vm.PlayerIsPopOut || vm.PlayerKind != MediaKind.Video)
            {
                return;
            }
            _theaterMode = true;
            SyncTheater();
        }

        // WinUI 3 creates MediaPlayerElement.MediaPlayer lazily: it is null while the
        // element is being built, so the old construction-time
        // `dockedPlayer.MediaPlayer is { } x` guards silently skipped wiring the
        // play/pause glyph, the seek labels and the #76 promotion (E2E review of
        // 96c5ce5: ▶ played but nothing updated and theater never activated).
        // AttachPlaybackStateHandlers is idempotent and is called from points where
        // the player provably exists: Loaded, every MediaOpened, the ▶ click path
        // and every player PropertyChanged. onPlaybackStateChanged is assigned by
        // the transport section once its controls exist; the attach hook only
        // guarantees the promotion until then.
        bool playbackStateAttached = false;
        bool playbackSessionAttached = false;
        Action? onPlaybackStateChanged = null;
        void AttachPlaybackStateHandlers()
        {
            if (dockedPlayer.MediaPlayer is not { } player)
            {
                return;
            }
            if (!playbackStateAttached)
            {
                playbackStateAttached = true;
                // Media events can arrive on the media pipeline's thread — every UI
                // touch (glyph, seek labels, theater promotion) must run on the UI
                // thread (repo rule §5.1). The old dead construction-time guards never
                // exercised this path, so the threading was never proven.
                player.CurrentStateChanged += (_, _) =>
                {
                    var state = player.CurrentState;
                    App.PostToUiThread(() =>
                    {
                        onPlaybackStateChanged?.Invoke();
                        if (state == Windows.Media.Playback.MediaPlayerState.Playing)
                        {
                            PromoteVideoToTheater();
                        }
                    });
                };
            }
            // PlaybackSession may only exist once a source has opened — retry on
            // MediaOpened (and on every later call) until it attaches.
            if (!playbackSessionAttached && player.PlaybackSession is { } session)
            {
                playbackSessionAttached = true;
                session.PositionChanged += (_, _) =>
                    App.PostToUiThread(() => onPlaybackStateChanged?.Invoke());
            }
        }

        dockedPlayer.Loaded += (_, _) =>
        {
            AttachPlaybackStateHandlers();
            if (dockedPlayer.MediaPlayer is { } player)
            {
                player.MediaOpened += (_, _) =>
                {
                    AttachPlaybackStateHandlers();
                    if (playPending)
                    {
                        App.PostToUiThread(TryPlay);
                    }
                };
            }
            if (playPending)
            {
                TryPlay();
            }
        };
        vm.PlaybackRequested += () => App.PostToUiThread(TryPlay);

        // The pop-out window owns its own MediaPlayer and pauses the docked player while
        // it is open (bug 3). Closing the pop-out must NOT resume the docked player: the
        // pop-out's audio is stopped by the window's own Closed handler, and the user
        // expects "closing stops playback", not "closing hands playback back". The docked
        // player stays paused; the user can press Play to resume.
        vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName != nameof(LibraryViewModel.PlayerIsPopOut) || dockedPlayer.MediaPlayer is not { } player)
            {
                return;
            }
            if (vm.PlayerIsPopOut)
            {
                // Pop-out opened: suspend the docked player so it does not double up with
                // the pop-out window's own player.
                player.Pause();
            }
            // else: pop-out closed — do nothing. The docked player stays paused; the
            // pop-out window's Closed handler already stopped its own player.
        };
#endif

        // The "file is missing" prompt shows in place of the player surface — unless a
        // stream is loading/playing (the user chose Strömma instead of downloading).
        var downloadMissingButton = new Button()
            .MinHeight(40) // target size: default tier (a11y #54)
            .Style(ThemeResource.Get<Style>("VpAccentButtonStyle"))
            .Padding(new Thickness(14, 9, 14, 9))
            .CornerRadius(new CornerRadius(6))
            .Command(x => x.Binding(() => vm.DownloadSelectedCommand))
            .Content(
                new StackPanel().Orientation(Orientation.Horizontal).Spacing(8)
                    .Children(
                        new FontIcon().Glyph("\uE896").FontSize(14),
                        new TextBlock().Text("Ladda ner").FontSize(14).FontWeight(FontWeights.SemiBold)
                    )
            );

        var streamMissingButton = new Button()
            .MinHeight(40) // target size: default tier (a11y #54)
            .Padding(new Thickness(14, 9, 14, 9))
            .CornerRadius(new CornerRadius(6))
            .Command(x => x.Binding(() => vm.StreamSelectedCommand))
            .Content(
                new StackPanel().Orientation(Orientation.Horizontal).Spacing(8)
                    .Children(
                        new FontIcon().Glyph("\uE774").FontSize(14),
                        new TextBlock().Text("Strömma").FontSize(14).FontWeight(FontWeights.SemiBold)
                    )
            );
#if !WINDOWS
        streamMissingButton.Visibility = Visibility.Collapsed;
#endif

        var missingPrompt = new StackPanel()
            .Spacing(8)
            .HorizontalAlignment(HorizontalAlignment.Center)
            .VerticalAlignment(VerticalAlignment.Center)
            // Visibility is driven by SyncPlayerVisibility (code), not a markup binding:
            // the C#-Markup Visibility binding never re-evaluated for these computed VM
            // props, so every overlay rendered on top of each other (E2E defect D1).
            .Visibility(Visibility.Collapsed)
            .Children(
                new FontIcon().Glyph("\uE895").FontSize(44).Foreground(ThemeResource.Get<Brush>("VpTextSecondaryBrush")).HorizontalAlignment(HorizontalAlignment.Center),
                new TextBlock().Text("Filen saknas på disk").FontSize(16).FontWeight(FontWeights.SemiBold).HorizontalAlignment(HorizontalAlignment.Center),
                new TextBlock().Text("Filen har tagits bort eller flyttats. Ladda ner den igen eller strömma den från YouTube.")
                    .FontSize(12).Foreground(ThemeResource.Get<Brush>("VpTextSecondaryBrush")).HorizontalAlignment(HorizontalAlignment.Center),
                new StackPanel()
                    .Orientation(Orientation.Horizontal)
                    .Spacing(8)
                    .HorizontalAlignment(HorizontalAlignment.Center)
                    .Children(downloadMissingButton, streamMissingButton)
            );

        var loadingOverlay = new StackPanel()
            .Spacing(8)
            .HorizontalAlignment(HorizontalAlignment.Center)
            .VerticalAlignment(VerticalAlignment.Center)
            .Visibility(Visibility.Collapsed)
            .Children(
                new ProgressRing().Width(34).Height(34).IsActive(true).Foreground(ThemeResource.Get<Brush>("VpAccentBrush")),
                new TextBlock()
                    .Text(x => x.Binding(() => vm.PlayerStreamStatus).Convert(s => s ?? "Buffrar..."))
                    .FontSize(12)
                    .Foreground(ThemeResource.Get<Brush>("VpTextSecondaryBrush"))
            );

        var streamErrorText = new TextBlock()
            .Text(x => x.Binding(() => vm.PlayerStreamError))
            .FontSize(12)
            .TextWrapping(TextWrapping.Wrap)
            .HorizontalAlignment(HorizontalAlignment.Center)
            .Foreground(ThemeResource.Get<Brush>("VpErrorBrush"));
        AutomationProperties.SetLiveSetting(streamErrorText, AutomationLiveSetting.Assertive);

        var streamError = new StackPanel()
            .Spacing(8)
            .MaxWidth(460)
            .HorizontalAlignment(HorizontalAlignment.Center)
            .VerticalAlignment(VerticalAlignment.Center)
            .Visibility(Visibility.Collapsed)
            .Children(
                // Assertive live region (#55): a stream failure is a failure surface.
                streamErrorText,
                new Button()
                    .MinHeight(32) // target size: compact tier (a11y #54)
                    .Padding(new Thickness(12, 6, 12, 6))
                    .CornerRadius(new CornerRadius(6))
                    .HorizontalAlignment(HorizontalAlignment.Center)
                    .Command(x => x.Binding(() => vm.RetryStreamCommand))
                    .Content(new TextBlock().Text("Försök igen").FontSize(12))
            );

        // Pop-out indicator: while the pop-out window is open the docked surface is
        // hidden — show where the playback went. Closing the pop-out stops playback
        // (the docked player stays paused; the user presses Play to resume).
        var popOutIndicator = new StackPanel()
            .Spacing(8)
            .HorizontalAlignment(HorizontalAlignment.Center)
            .VerticalAlignment(VerticalAlignment.Center)
            .Visibility(Visibility.Collapsed)
            .Children(
                new FontIcon().Glyph("\uE835").FontSize(28).Foreground(ThemeResource.Get<Brush>("VpAccentBrush")).HorizontalAlignment(HorizontalAlignment.Center),
                new TextBlock().Text("Spelas i eget fönster").FontSize(14).FontWeight(FontWeights.SemiBold).HorizontalAlignment(HorizontalAlignment.Center),
                new TextBlock().Text("Stänger du fönstret stoppas uppspelningen.")
                    .FontSize(12).Foreground(ThemeResource.Get<Brush>("VpTextSecondaryBrush")).HorizontalAlignment(HorizontalAlignment.Center)
            );

#if WINDOWS
        var playerSurface = new Grid()
            .Children(dockedPlayer, missingPrompt, loadingOverlay, streamError, popOutIndicator);
#else
        var playerSurface = new Grid()
            .Children(
                new StackPanel()
                    .Spacing(4)
                    .Visibility(x => x.Binding(() => vm.ShowMissingPrompt).Convert(m => m ? Visibility.Collapsed : Visibility.Visible))
                    .Children(
                        new TextBlock()
                            .Text("Spelning i appen stöds endast på Windows. Filen är sparad i biblioteket.")
                            .FontSize(12)
                            .Foreground(ThemeResource.Get<Brush>("VpTextSecondaryBrush"))
                    ),
                missingPrompt,
                popOutIndicator
            );
#endif
        _playerVideoHost.Children(playerSurface);

        // ── Player bar: idle face + now-playing face ─────────────────────────────
        _playerIdle = new StackPanel()
            .Orientation(Orientation.Horizontal)
            .Spacing(8)
            .VerticalAlignment(VerticalAlignment.Center)
            .Children(
                new FontIcon().Glyph("\uE714").FontSize(20).Foreground(ThemeResource.Get<Brush>("VpTextSecondaryBrush")).VerticalAlignment(VerticalAlignment.Center),
                new StackPanel()
                    .Spacing(4)
                    .VerticalAlignment(VerticalAlignment.Center)
                    .Children(
                        new TextBlock().Text("Inget spelas nu").FontSize(14).FontWeight(FontWeights.SemiBold),
                        new TextBlock().Text("Välj en video i biblioteket eller sök på YouTube.")
                            .FontSize(12).Foreground(ThemeResource.Get<Brush>("VpTextSecondaryBrush"))
                    )
            );

        var thumbnail = new Border()
            .Width(64)
            .Height(36)
            .CornerRadius(new CornerRadius(4))
            .Background(ThemeResource.Get<Brush>("VpSurfaceAltBrush"))
            .BorderBrush(ThemeResource.Get<Brush>("VpSurfaceStrokeBrush"))
            .BorderThickness(new Thickness(1))
            .VerticalAlignment(VerticalAlignment.Center)
            .Child(
                new Grid().Children(
                    new FontIcon().Glyph("\uE714").FontSize(14).HorizontalAlignment(HorizontalAlignment.Center).VerticalAlignment(VerticalAlignment.Center).Foreground(ThemeResource.Get<Brush>("VpTextSecondaryBrush")),
                    new Image()
                        .Stretch(Stretch.UniformToFill)
                        .Source(x => x.Binding(() => vm.PlayerThumbnailUri).Convert(u =>
                            string.IsNullOrEmpty(u)
                                ? null!
                                : new Microsoft.UI.Xaml.Media.Imaging.BitmapImage(new Uri(u))))
                )
            );

        var sourceBadge = new Border()
            .Padding(new Thickness(6, 2, 6, 2))
            .CornerRadius(new CornerRadius(4))
            .Background(ThemeResource.Get<Brush>("VpSurfaceAltBrush"))
            .VerticalAlignment(VerticalAlignment.Center)
            .Child(
                new TextBlock()
                    .Text(x => x.Binding(() => vm.PlayerSourceLabel))
                    .FontSize(12)
                    .FontWeight(FontWeights.SemiBold)
                    .Foreground(ThemeResource.Get<Brush>("VpTextSecondaryBrush"))
            );

        _playerNowPlaying = new StackPanel()
            .Orientation(Orientation.Horizontal)
            .Spacing(8)
            .VerticalAlignment(VerticalAlignment.Center)
            .Children(
                thumbnail,
                new StackPanel()
                    .Spacing(4)
                    .VerticalAlignment(VerticalAlignment.Center)
                    .Children(
                        new StackPanel()
                            .Orientation(Orientation.Horizontal)
                            .Spacing(8)
                            .Children(
                                new TextBlock()
                                    .Text(x => x.Binding(() => vm.PlayerTitle).Convert(t => string.IsNullOrEmpty(t) ? "Spelar" : t))
                                    .FontSize(14)
                                    .FontWeight(FontWeights.SemiBold)
                                    .TextTrimming(TextTrimming.CharacterEllipsis)
                                    .VerticalAlignment(VerticalAlignment.Center),
                                sourceBadge
                            ),
                        new TextBlock()
                            .Text(x => x.Binding(() => vm.PlayerSubtitle).Convert(s => s ?? string.Empty))
                            .FontSize(12)
                            .Foreground(ThemeResource.Get<Brush>("VpTextSecondaryBrush"))
                            .TextTrimming(TextTrimming.CharacterEllipsis)
                            .Visibility(x => x.Binding(() => vm.PlayerSubtitle).Convert(s => string.IsNullOrEmpty(s) ? Visibility.Collapsed : Visibility.Visible))
                    )
            );

        // ── Transport (Windows-only: drives the MediaPlayerElement) ───────────────
        // Streams are seekable (the ffmpeg VOD playlist declares a finite duration), so
        // the seek slider is always enabled. Slider headers are gone (they cost two rows
        // in a thin bar); the sliders carry automation names instead.
#if WINDOWS
        var seekPositionText = new TextBlock()
            .FontSize(12)
            .Foreground(ThemeResource.Get<Brush>("VpTextSecondaryBrush"))
            .VerticalAlignment(VerticalAlignment.Center);
        var seekDurationText = new TextBlock()
            .FontSize(12)
            .Foreground(ThemeResource.Get<Brush>("VpTextSecondaryBrush"))
            .VerticalAlignment(VerticalAlignment.Center);

        void UpdateSeekLabels()
        {
            var session = dockedPlayer.MediaPlayer?.PlaybackSession;
            var position = session?.Position.TotalSeconds ?? 0;
            var duration = session?.NaturalDuration.TotalSeconds ?? 0;
            seekPositionText.Text = TimeSpan.FromSeconds(position).ToString(@"h\:mm\:ss").TrimStart('0', ':');
            seekDurationText.Text = duration > 0
                ? TimeSpan.FromSeconds(duration).ToString(@"h\:mm\:ss").TrimStart('0', ':')
                : "--:--";
        }
#if WINDOWS
        // The seek labels initialize here; live updates are wired by
        // AttachPlaybackStateHandlers (the construction-time `dockedPlayer.MediaPlayer
        // is { } x` guard was dead — MediaPlayer is created lazily; #76 review).
        UpdateSeekLabels();
#endif

        var playPauseButton = new Button()
            .Width(48)
            .Height(48)
            .CornerRadius(new CornerRadius(24))
            .Padding(new Thickness(0))
            .Background(ThemeResource.Get<Brush>("VpAccentBrush"))
            .BorderThickness(new Thickness(0))
            .Command(new RelayCommand(() =>
            {
                // Defensive retry: the state handlers attach at Loaded; if that ever
                // missed, the click path (MediaPlayer provably exists here) catches it.
                AttachPlaybackStateHandlers();
                var player = dockedPlayer.MediaPlayer;
                if (player is null)
                {
                    return;
                }
                if (player.CurrentState == Windows.Media.Playback.MediaPlayerState.Playing)
                {
                    player.Pause();
                }
                else
                {
                    player.Play();
                }
            }))
            .Content(
                new FontIcon()
                    .Glyph("\uE768")
                    .FontSize(16)
                    .Foreground(ThemeResource.Get<Brush>("VpAccentFgBrush"))
                    .HorizontalAlignment(HorizontalAlignment.Center)
                    .VerticalAlignment(VerticalAlignment.Center)
            );
        WithTip(playPauseButton, "Spela / pausa");

        // The play/pause glyph tracks the playback state (the icon is the only state
        // indicator the transport shows).
        var playPauseGlyph = (FontIcon)playPauseButton.Content;
        void UpdatePlayPauseGlyph()
        {
            var state = dockedPlayer.MediaPlayer?.CurrentState;
            playPauseGlyph.Glyph = state == Windows.Media.Playback.MediaPlayerState.Playing ? "\uE769" : "\uE768";
        }
        // The glyph is initialized here; live updates (and the #76 theater promotion)
        // run through AttachPlaybackStateHandlers — the old construction-time
        // `dockedPlayer.MediaPlayer is { } glyphPlayer` guard was dead (#76 review).
        UpdatePlayPauseGlyph();

        var seekSlider = new Slider()
            .MinWidth(120)
            .VerticalAlignment(VerticalAlignment.Center)
            .SmallChange(5)
            .LargeChange(30);
        AutomationProperties.SetName(seekSlider, "Sök i videon");
        // Dragging the thumb seeks on release (the slider is not bound two-way to the
        // position — a live binding would fight the playback clock every tick).
        bool sliderDragged = false;
        seekSlider.PointerPressed += (_, _) => sliderDragged = true;
        seekSlider.PointerReleased += (_, _) =>
        {
            sliderDragged = false;
            var session = dockedPlayer.MediaPlayer?.PlaybackSession;
            if (session is not null && session.NaturalDuration.TotalSeconds > 0)
            {
                session.Position = TimeSpan.FromSeconds(Math.Clamp(seekSlider.Value, 0, session.NaturalDuration.TotalSeconds));
            }
        };
#if WINDOWS
        // Late-bound state updates for the attach hook (declared above): glyph +
        // seek labels + thumb sync. This replaces the dead construction-time
        // `dockedPlayer.MediaPlayer is { } clockPlayer` guard — MediaPlayer is
        // created lazily and null during BuildPlayer (#76 review). Keep the thumb
        // in sync with the playback clock while not dragging.
        onPlaybackStateChanged = () =>
        {
            UpdatePlayPauseGlyph();
            UpdateSeekLabels();
            if (!sliderDragged)
            {
                var session = dockedPlayer.MediaPlayer?.PlaybackSession;
                if (session is not null && session.NaturalDuration.TotalSeconds > 0)
                {
                    seekSlider.Value = session.Position.TotalSeconds;
                    seekSlider.Maximum = session.NaturalDuration.TotalSeconds;
                }
            }
        };
#endif

        var seekCluster = new Grid()
            .ColumnDefinitions(
                new ColumnDefinition { Width = GridLength.Auto },
                new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) },
                new ColumnDefinition { Width = GridLength.Auto }
            )
            .ColumnSpacing(8)
            .VerticalAlignment(VerticalAlignment.Center)
            .Children(
                seekPositionText.Grid(column: 0),
                seekSlider.Grid(column: 1),
                seekDurationText.Grid(column: 2)
            );

        _playerTransport = new Grid()
            .ColumnDefinitions(
                new ColumnDefinition { Width = GridLength.Auto },
                new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) }
            )
            .ColumnSpacing(8)
            .VerticalAlignment(VerticalAlignment.Center)
            .Children(
                playPauseButton.Grid(column: 0),
                seekCluster.Grid(column: 1)
            );
#else
        _playerTransport = new Grid();
#endif

        // ── Bar controls: kind switch, volume, theater/pop-out/close ──────────────
        // The kind switch visibility is CODE-driven (SyncDockState): the old markup
        // binding on the computed PlayerCanSwitchKind never re-evaluated (D1 class),
        // leaving MP3/MP4 clickable in the rest state.
        _playerKindSwitch = new StackPanel()
            .Orientation(Orientation.Horizontal)
            .Spacing(4)
            .VerticalAlignment(VerticalAlignment.Center)
            .Visibility(Visibility.Collapsed)
            .Children(
                BuildPlayerKindButton(vm, MediaKind.Audio),
                BuildPlayerKindButton(vm, MediaKind.Video)
            );

        var closeButton = new Button()
            .MinHeight(32) // target size: compact tier (a11y #54)
            .MinWidth(32)
            .Padding(new Thickness(8, 6, 8, 6))
            .CornerRadius(new CornerRadius(4))
            .Command(x => x.Binding(() => vm.ClosePlayerCommand))
            .Content(
                new FontIcon().Glyph("\uE711").FontSize(12)
            );
        WithTip(closeButton, "Stäng avspelaren");

        // Theater toggle: "Tillbaka till biblioteket" — exits theater mode so the user
        // can browse again. Visible only while theater is active (SyncTheater flips it).
        var theaterToggleButton = new Button()
            .MinHeight(32)
            .MinWidth(32)
            .Padding(new Thickness(8, 6, 8, 6))
            .CornerRadius(new CornerRadius(4))
            .Command(new RelayCommand(() => { exitTheater(); return Task.CompletedTask; }))
            .Content(
                new StackPanel().Orientation(Orientation.Horizontal).Spacing(4)
                    .Children(
                        new FontIcon().Glyph("\uE8A0").FontSize(12), // Back button glyph
                        new TextBlock().Text("Tillbaka").FontSize(12)
                    )
            )
            .Visibility(Visibility.Collapsed); // Flipped by SyncTheater via _theaterToggleButton
        WithTip(theaterToggleButton, "Tillbaka till biblioteket");
        _theaterToggleButton = theaterToggleButton;

        // Expand: enter theater (the video host fills the content region). The bar is
        // the minimal transport; theater is the full player.
        _theaterExpandButton = WithTip(
            new Button()
                .MinHeight(32)
                .MinWidth(32)
                .Padding(new Thickness(8, 6, 8, 6))
                .CornerRadius(new CornerRadius(4))
                .Command(new RelayCommand(() => { _theaterMode = true; SyncTheater(); return Task.CompletedTask; }))
                .Content(new FontIcon().Glyph("\uE740").FontSize(12)),
            "Visa videon i teaterläge");

#if WINDOWS
        var popOutButton = new Button()
            .MinHeight(32) // target size: compact tier (a11y #54)
            .MinWidth(32)
            .Padding(new Thickness(8, 6, 8, 6))
            .CornerRadius(new CornerRadius(4))
            .Command(x => x.Binding(() => vm.PopOutPlayerCommand))
            .Content(
                new FontIcon().Glyph("\uE835").FontSize(12)
            );
        WithTip(popOutButton, "Öppna i eget fönster");
#endif

        var volumeButton = new Button()
            .MinHeight(32) // target size: compact tier (a11y #54)
            .MinWidth(32)
            .Padding(new Thickness(6, 4, 6, 4))
            .CornerRadius(new CornerRadius(4))
            .Command(new RelayCommand(() =>
            {
#if WINDOWS
                var player = dockedPlayer.MediaPlayer;
                if (player is not null)
                {
                    player.IsMuted = !player.IsMuted;
                }
#endif
            }))
            .Content(new FontIcon().Glyph("\uE767").FontSize(14));
        WithTip(volumeButton, "Ljud av/på");

        var volumeSlider = new Slider()
            .Width(80)
            .VerticalAlignment(VerticalAlignment.Center)
            .Minimum(0)
            .Maximum(1)
            .StepFrequency(0.05)
            .Value(1); // the docked MediaPlayer defaults to Volume 1
        AutomationProperties.SetName(volumeSlider, "Volym");
#if WINDOWS
        // Code-driven one-way push: a binding expression over dockedPlayer would resolve
        // as a path against the DataContext and dead-end (see the DataContext note above).
        volumeSlider.ValueChanged += (_, e) =>
        {
            if (dockedPlayer.MediaPlayer is { } p && Math.Abs(p.Volume - (double)e.NewValue) > 0.001)
            {
                p.Volume = (double)e.NewValue;
            }
        };
#endif

        _playerControls = new StackPanel()
            .Orientation(Orientation.Horizontal)
            .Spacing(4)
            .VerticalAlignment(VerticalAlignment.Center)
            .Children(
                _playerKindSwitch,
                volumeButton,
                volumeSlider,
                theaterToggleButton,
                _theaterExpandButton
            );
#if WINDOWS
        _playerControls.Children.Add(popOutButton);
#endif
        _playerControls.Children.Add(closeButton);

        _playerBar = new Border()
            .Background(ThemeResource.Get<Brush>("VpSurfaceBrush"))
            .BorderBrush(ThemeResource.Get<Brush>("VpSurfaceStrokeBrush"))
            .BorderThickness(new Thickness(0, 1, 0, 0))
            .Padding(new Thickness(12, 8, 12, 8))
            .Child(
                new Grid()
                    .ColumnDefinitions(
                        new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) },  // title / idle
                        new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) },  // transport
                        new ColumnDefinition { Width = GridLength.Auto }                       // controls
                    )
                    .ColumnSpacing(8)
                    .Children(
                        _playerIdle.Grid(column: 0),
                        _playerNowPlaying.Grid(column: 0),
                        _playerTransport.Grid(column: 1),
                        _playerControls.Grid(column: 2)
                    )
            );

        // ── Dock: queue + error InfoBars above the bar (the old status band) ───────
        // Polite live regions (#55): the job title changes once per queued job and the
        // count when the queue size changes — both safe to announce; the percent bar is
        // not a live region (per-tick updates would storm the screen reader).
        var jobTitleText = new TextBlock()
            .Text(x => x.Binding(() => vm.JobTitle))
            .FontSize(12)
            .FontWeight(FontWeights.SemiBold)
            .TextTrimming(TextTrimming.CharacterEllipsis)
            .VerticalAlignment(VerticalAlignment.Center);
        AutomationProperties.SetLiveSetting(jobTitleText, AutomationLiveSetting.Polite);

        var queueCountText = new TextBlock()
            .Text(x => x.Binding(() => vm.QueueCountText))
            .FontSize(12)
            .Foreground(ThemeResource.Get<Brush>("VpTextSecondaryBrush"))
            .VerticalAlignment(VerticalAlignment.Center);
        AutomationProperties.SetLiveSetting(queueCountText, AutomationLiveSetting.Polite);

        var percentText = new TextBlock()
            .Text(x => x.Binding(() => vm.JobPercent).Convert(p => $"{p:0}%"))
            .FontSize(12)
            .Foreground(ThemeResource.Get<Brush>("VpTextSecondaryBrush"))
            .VerticalAlignment(VerticalAlignment.Center);

        var queueStopButton = new Button()
            .MinHeight(32) // target size: compact tier (a11y #54)
            .Padding(new Thickness(10, 6, 10, 6))
            .CornerRadius(new CornerRadius(6))
            .Command(x => x.Binding(() => vm.StopDownloadCommand))
            .Content(
                new StackPanel().Orientation(Orientation.Horizontal).Spacing(4)
                    .Children(new FontIcon().Glyph("\uE711").FontSize(12), new TextBlock().Text("Avbryt").FontSize(12))
            );
        var queueShowButton = new Button()
            .MinHeight(32) // target size: compact tier (a11y #54)
            .Padding(new Thickness(10, 6, 10, 6))
            .CornerRadius(new CornerRadius(6))
            .Command(x => x.Binding(() => vm.ToggleQueuePanelCommand))
            .Content(new TextBlock().Text("Visa kön").FontSize(12));

        // Actions ride inside Content (this InfoBar projection exposes no Actions panel):
        // a second column keeps them right-aligned next to the progress readout.
        _queueInfoBar = new InfoBar()
            .Severity(InfoBarSeverity.Informational)
            .Content(
                new Grid()
                    .ColumnDefinitions(
                        new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) },
                        new ColumnDefinition { Width = GridLength.Auto }
                    )
                    .ColumnSpacing(8)
                    .Children(
                        new Grid()
                            .Grid(column: 0)
                            .RowDefinitions(
                                new RowDefinition { Height = GridLength.Auto },
                                new RowDefinition { Height = GridLength.Auto }
                            )
                            .RowSpacing(4)
                            .Children(
                                new StackPanel()
                                    .Grid(row: 0)
                                    .Orientation(Orientation.Horizontal)
                                    .Spacing(8)
                                    .VerticalAlignment(VerticalAlignment.Center)
                                    .Children(
                                        new ProgressRing().Width(14).Height(14).IsActive(true),
                                        jobTitleText,
                                        queueCountText,
                                        percentText
                                    ),
                                new ProgressBar()
                                    .Grid(row: 1)
                                    .Height(4)
                                    .CornerRadius(new CornerRadius(2))
                                    .Maximum(100)
                                    .Value(x => x.Binding(() => vm.JobPercent))
                                    .IsIndeterminate(x => x.Binding(() => vm.IsFetching))
                            ),
                        new StackPanel()
                            .Grid(column: 1)
                            .Orientation(Orientation.Horizontal)
                            .Spacing(4)
                            .VerticalAlignment(VerticalAlignment.Center)
                            .Children(queueStopButton, queueShowButton)
                    )
            );

        // The error InfoBar keeps the assertive live region of the old error card: the
        // visible message is the InfoBar title; the hidden twin announces it.
        var errorLiveText = new TextBlock()
            .Text(x => x.Binding(() => vm.Error))
            .Opacity(0);
        AutomationProperties.SetLiveSetting(errorLiveText, AutomationLiveSetting.Assertive);

        _errorRetryButton = new Button()
            .MinHeight(32) // target size: compact tier (a11y #54)
            .Padding(new Thickness(10, 6, 10, 6))
            .CornerRadius(new CornerRadius(6))
            .Visibility(Visibility.Collapsed) // flipped by SyncDockState (HasFailedItems)
            .Command(x => x.Binding(() => vm.RetryFailedCommand))
            .Content(new TextBlock().Text("Försök igen").FontSize(12));

        _errorInfoBar = new InfoBar()
            .Severity(InfoBarSeverity.Error)
            .IsClosable(true)
            .Title(x => x.Binding(() => vm.Error))
            .Content(
                new StackPanel()
                    .Orientation(Orientation.Horizontal)
                    .Spacing(8)
                    .VerticalAlignment(VerticalAlignment.Center)
                    .Children(errorLiveText, _errorRetryButton)
            );
        _errorInfoBar.CloseButtonClick += (_, _) => vm.ClearErrorCommand.Execute(null);

        _playerDockHost = new Grid()
            .RowDefinitions(
                new RowDefinition { Height = GridLength.Auto }, // InfoBars
                new RowDefinition { Height = GridLength.Auto }  // player bar
            )
            .Children(
                new StackPanel()
                    .Grid(row: 0)
                    .Spacing(4)
                    .Margin(new Thickness(12, 0, 12, 0))
                    .Children(_errorInfoBar, _queueInfoBar),
                _playerBar.Grid(row: 1)
            );
        _playerDockHost.DataContext(vm);

        // Code-driven visibility for the video host overlays. The C#-Markup
        // `.Visibility(x => x.Binding(...))` bindings on these elements never re-evaluated
        // when the computed VM properties changed (ShowMissingPrompt,
        // PlayerIsStreamLoading, PlayerStreamError, PlayerIsPopOut,
        // IsDockedPlayerVisible) — at runtime every overlay stacked on top of the others.
        // Syncing from PropertyChanged is the deterministic fix (D1).
        void SyncPlayerVisibility()
        {
            missingPrompt.Visibility = vm.ShowMissingPrompt ? Visibility.Visible : Visibility.Collapsed;
            loadingOverlay.Visibility = vm.PlayerIsStreamLoading ? Visibility.Visible : Visibility.Collapsed;
            streamError.Visibility = string.IsNullOrEmpty(vm.PlayerStreamError) ? Visibility.Collapsed : Visibility.Visible;
            popOutIndicator.Visibility = vm.PlayerIsPopOut ? Visibility.Visible : Visibility.Collapsed;
#if WINDOWS
            dockedPlayer.Visibility = vm.IsDockedPlayerVisible ? Visibility.Visible : Visibility.Collapsed;
#endif
        }

        vm.PropertyChanged += (_, e) =>
        {
#if WINDOWS
            // The player may only expose its MediaPlayer after the element is loaded
            // and a source has been set; every player PropertyChanged is a cheap
            // idempotent retry for the playback-state attach (#76 review).
            AttachPlaybackStateHandlers();
#endif
            switch (e.PropertyName)
            {
                case nameof(LibraryViewModel.PlayerTitle):
                case nameof(LibraryViewModel.PlayerSubtitle):
                case nameof(LibraryViewModel.PlayerSourceUri):
                case nameof(LibraryViewModel.PlayerStreamError):
                case nameof(LibraryViewModel.PlayerStreamStatus):
                case nameof(LibraryViewModel.PlayerIsStreamLoading):
                case nameof(LibraryViewModel.PlayerIsPopOut):
                case nameof(LibraryViewModel.SelectedFileMissing):
                case nameof(LibraryViewModel.IsBusy):
                case nameof(LibraryViewModel.QueueCount):
                    SyncPlayerVisibility();
                    SyncDockState();
                    break;
            }
        };
        SyncPlayerVisibility();
    }

    private static Button BuildPlayerKindButton(LibraryViewModel vm, MediaKind kind)
    {
        var isAudio = kind == MediaKind.Audio;
        var button = new Button()
            .MinHeight(32) // target size: compact tier (a11y #54)
            .Padding(new Thickness(8, 4, 8, 4))
            .CornerRadius(new CornerRadius(6))
            .Command(new RelayCommand(() => vm.SetPlayerKindAsync(kind)))
            .Content(
                new StackPanel().Orientation(Orientation.Horizontal).Spacing(4)
                    .Children(
                        new FontIcon().Glyph(isAudio ? "\uE8D6" : "\uE714").FontSize(12),
                        new TextBlock().Text(isAudio ? "MP3" : "MP4").FontSize(12)
                    )
            );
        WithTip(button, isAudio ? "Spela ljudversionen (offline eller strömmad)" : "Spela videoversionen (offline eller strömmad)");
        return button;
    }

    /// <summary>Runtime theme-resource lookup for use inside .Convert lambdas (returns a real Brush).</summary>
    private static Brush BrushFromResource(string key, Brush fallback)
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

    /// <summary>
    /// Studio Black nav rail: 72px vertical column with glyph+label items for every
    /// mode (Bibliotek, Sök, Snabb, Bränn CD, Inställningar). The selected item gets
    /// an accent tint + a 3px left accent bar. Every item is a real Button (keyboard
    /// + automation) with an AccessKey and a tooltip.
    /// </summary>
    private Border BuildNavRail(ShellViewModel shell, LibraryViewModel libraryVm)
    {
        Grid RailItem(string glyph, string label, string accessKey, Func<bool> isActive, Action activate)
        {
            var icon = new FontIcon().Glyph(glyph).FontSize(20);
            var text = new TextBlock().Text(label).FontSize(12);
            var item = new Button()
                .Width(72)
                .Height(56)
                .CornerRadius(new CornerRadius(8))
                .Padding(new Thickness(0))
                .AccessKey(accessKey)
                .Command(new RelayCommand(() => { activate(); return Task.CompletedTask; }))
                .Content(
                    new StackPanel()
                        .Spacing(4)
                        .HorizontalAlignment(HorizontalAlignment.Center)
                        .Children(icon.HorizontalAlignment(HorizontalAlignment.Center), text.HorizontalAlignment(HorizontalAlignment.Center))
                )
                .Background(x => x.Binding(() => isActive()).Convert(active => active
                    ? BrushFromResource("VpAccentBgBrush", VpColors.AccentTint(0x22))
                    : new SolidColorBrush(Colors.Transparent)))
                .BorderThickness(new Thickness(0));
            WithTip(item, label);

            // The 3px accent bar rides on the left edge of the selected item.
            var bar = new Border()
                .Width(3)
                .Height(28)
                .CornerRadius(new CornerRadius(2))
                .HorizontalAlignment(HorizontalAlignment.Left)
                .VerticalAlignment(VerticalAlignment.Center)
                .Background(ThemeResource.Get<Brush>("VpAccentBrush"))
                .Visibility(x => x.Binding(() => isActive()).Convert(active => active ? Visibility.Visible : Visibility.Collapsed));

            return new Grid()
                .Margin(new Thickness(0, 2, 0, 2))
                .Children(bar, item);
        }

        var rail = new StackPanel()
            .Spacing(8)
            .HorizontalAlignment(HorizontalAlignment.Center)
            .Children(
                RailItem("\uE8B7", "Bibliotek", "b", () => shell.IsLibrary && !shell.SettingsOpen, () => { ExitTheater(); shell.SetMode(ShellMode.Library); libraryVm.ActiveSection = LibrarySidebarSection.AllMedia; }),
                RailItem("\uE721", "Sök", "s", () => shell.IsLibrary && libraryVm.IsSearchActive, () => { ExitTheater(); shell.SetMode(ShellMode.Library); libraryVm.ActiveSection = LibrarySidebarSection.YouTubeSearch; }),
                RailItem("\uE896", "Snabb", "n", () => shell.IsSimple && !shell.SettingsOpen, () => { shell.SetMode(ShellMode.Simple); }),
                RailItem("\uE713", "Bränn CD", "c", () => shell.IsBurn && !shell.SettingsOpen, () => { shell.SetMode(ShellMode.Burn); }),
                RailItem("\uE7BA", "Inställningar", "i", () => shell.SettingsOpen, () => { shell.ToggleSettingsCommand.Execute(null); })
            );

        return new Border()
            .Background(ThemeResource.Get<Brush>("VpSurfaceAltBrush"))
            .BorderBrush(ThemeResource.Get<Brush>("VpSurfaceStrokeBrush"))
            .BorderThickness(new Thickness(0, 0, 1, 0))
            .Padding(new Thickness(8, 12, 8, 12))
            .Child(
                new Grid()
                    .RowDefinitions(
                        new RowDefinition { Height = GridLength.Auto }, // Logo
                        new RowDefinition { Height = new GridLength(1, GridUnitType.Star) } // Nav items
                    )
                    .Children(
                        new Border()
                            .Grid(row: 0)
                            .Width(40)
                            .Height(40)
                            .CornerRadius(new CornerRadius(10))
                            .Margin(new Thickness(0, 0, 0, 12))
                            .HorizontalAlignment(HorizontalAlignment.Center)
                            .Background(ThemeResource.Get<Brush>("VpAccentBrush"))
                            .Child(
                                new FontIcon()
                                    .Glyph("\uE8D6")
                                    .FontSize(16)
                                    .Foreground(ThemeResource.Get<Brush>("VpAccentFgBrush"))
                                    .HorizontalAlignment(HorizontalAlignment.Center)
                                    .VerticalAlignment(VerticalAlignment.Center)
                            ),
                        new StackPanel()
                            .Grid(row: 1)
                            .VerticalAlignment(VerticalAlignment.Top)
                            .Children(rail)
                    )
            );
    }

    /// <summary>
    /// Studio Black title strip: the app title on the left, the global actions on the
    /// right (tool status pill, queue icon + badge, theme toggle). The queue icon
    /// mirrors the library VM's queue state; the tool pill mirrors the simple VM's
    /// tool state.
    /// </summary>
    private static Grid BuildTitleStrip(ShellViewModel shell, MainViewModel simpleVm, LibraryViewModel libraryVm)
    {
        // Bind the shared tool status: ready = version pill; missing = warning pill.
        simpleVm.PropertyChanged += (s, e) =>
        {
            if (e.PropertyName is nameof(MainViewModel.YtDlpVersion) or nameof(MainViewModel.ToolsReady) or nameof(MainViewModel.InstallStatus))
            {
                shell.ToolStatus = !simpleVm.ToolsReady
                    ? (simpleVm.InstallStatus is { Length: > 0 } msg ? msg : "Hämtar verktyg...")
                    : simpleVm.YtDlpVersion;
            }
        };
        shell.ToolStatus = !simpleVm.ToolsReady ? "Hämtar verktyg..." : simpleVm.YtDlpVersion;

        // The queue icon mirrors the library VM's queue state (the strip binds to ShellViewModel).
        void SyncQueueIcon()
        {
            shell.QueueState = new QueueState(libraryVm.HasQueueEntries && shell.IsLibrary, libraryVm.QueuePanelOpen, libraryVm.ActiveQueueCount);
        }

        libraryVm.PropertyChanged += (s, e) =>
        {
            if (e.PropertyName is nameof(LibraryViewModel.HasQueueEntries) or nameof(LibraryViewModel.QueuePanelOpen) or nameof(LibraryViewModel.ActiveQueueCount))
            {
                SyncQueueIcon();
            }
        };
        shell.PropertyChanged += (s, e) =>
        {
            if (e.PropertyName is nameof(ShellViewModel.IsLibrary))
            {
                SyncQueueIcon();
            }
        };
        SyncQueueIcon();

        return new Grid()
            .DataContext(shell)
            .Padding(new Thickness(16, 0, 16, 0))
            .Background(ThemeResource.Get<Brush>("VpSurfaceBrush"))
            .BorderBrush(ThemeResource.Get<Brush>("VpSurfaceStrokeBrush"))
            .BorderThickness(new Thickness(0, 0, 0, 1))
            .ColumnDefinitions(
                new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) }, // Title
                new ColumnDefinition { Width = GridLength.Auto }, // Tool status pill
                new ColumnDefinition { Width = GridLength.Auto }, // Queue
                new ColumnDefinition { Width = GridLength.Auto }  // Theme
            )
            .ColumnSpacing(8)
            .Children(
                new TextBlock()
                    .Grid(column: 0)
                    .Text("Video Piper")
                    .FontSize(16)
                    .FontWeight(FontWeights.SemiBold)
                    .VerticalAlignment(VerticalAlignment.Center)
                    .TextTrimming(TextTrimming.CharacterEllipsis),

                // Tool status pill: green dot = ready (version), amber = installing/missing.
                new Border()
                    .Grid(column: 1)
                    .VerticalAlignment(VerticalAlignment.Center)
                    .CornerRadius(new CornerRadius(12))
                    .Padding(new Thickness(10, 4, 10, 4))
                    .Background(x => x.Binding(() => shell.ToolStatus).Convert(v =>
                        string.IsNullOrEmpty(v) || v.StartsWith("yt-dlp v", StringComparison.OrdinalIgnoreCase)
                            ? BrushFromResource("VpSurfaceAltBrush", new SolidColorBrush(Colors.Transparent))
                            : BrushFromResource("VpWarningBgBrush", VpColors.Base("warning").Bg)))
                    .BorderBrush(x => x.Binding(() => shell.ToolStatus).Convert(v =>
                        string.IsNullOrEmpty(v) || v.StartsWith("yt-dlp v", StringComparison.OrdinalIgnoreCase)
                            ? BrushFromResource("VpSurfaceStrokeBrush", new SolidColorBrush(Colors.Transparent))
                            : BrushFromResource("VpWarningBorderBrush", VpColors.Base("warning").Border)))
                    .BorderThickness(new Thickness(1))
                    .Visibility(x => x.Binding(() => shell.ToolStatus).Convert(v => string.IsNullOrEmpty(v) ? Visibility.Collapsed : Visibility.Visible))
                    .Child(
                        new StackPanel()
                            .Orientation(Orientation.Horizontal)
                            .Spacing(8)
                            .VerticalAlignment(VerticalAlignment.Center)
                            .Children(
                                new Ellipse()
                                    .Width(8)
                                    .Height(8)
                                    .Fill(x => x.Binding(() => shell.ToolStatus).Convert(v =>
                                        string.IsNullOrEmpty(v) || v.StartsWith("yt-dlp v", StringComparison.OrdinalIgnoreCase)
                                            ? BrushFromResource("VpSuccessBrush", VpColors.Base("success").Solid)
                                            : BrushFromResource("VpWarningBrush", VpColors.Base("warning").Solid)))
                                    .VerticalAlignment(VerticalAlignment.Center),
                                new TextBlock()
                                    .Text(x => x.Binding(() => shell.ToolStatus))
                                    .FontSize(12)
                                    .Foreground(ThemeResource.Get<Brush>("VpTextSecondaryBrush"))
                                    .VerticalAlignment(VerticalAlignment.Center)
                            )
                    ),

                // Queue icon (library mode) — toggles the queue drawer. Hidden until the
                // queue has entries; the badge shows how many jobs are still in flight.
                // NOTE: the command is assigned DIRECTLY (no x.Binding): the strip's
                // DataContext is the ShellViewModel, and a binding to the LibraryViewModel
                // command would silently resolve to null (cross-VM markup binding gotcha).
                WithTip(
                    new Button()
                        .Grid(column: 2)
                        .VerticalAlignment(VerticalAlignment.Center)
                        .AccessKey("q")
                        .Padding(new Thickness(10, 8, 10, 8))
                        .CornerRadius(new CornerRadius(8))
                        .Command(libraryVm.ToggleQueuePanelCommand)
                        .Background(x => x.Binding(() => shell.QueueState).Convert(s => s.Open
                            ? BrushFromResource("VpAccentBgBrush", new SolidColorBrush(Colors.Transparent))
                            : new SolidColorBrush(Colors.Transparent)))
                        .Visibility(x => x.Binding(() => shell.QueueState).Convert(s => s.Visible ? Visibility.Visible : Visibility.Collapsed))
                        .Content(
                            new Grid().Children(
                                new FontIcon()
                                    .Glyph("\uE9D2")
                                    .FontSize(16)
                                    .HorizontalAlignment(HorizontalAlignment.Center)
                                    .VerticalAlignment(VerticalAlignment.Center),
                                new Border()
                                    .CornerRadius(new CornerRadius(8))
                                    .Padding(new Thickness(5, 1, 5, 1))
                                    .MinWidth(16)
                                    .HorizontalAlignment(HorizontalAlignment.Left)
                                    .VerticalAlignment(VerticalAlignment.Top)
                                    .Margin(new Thickness(0, 0, 0, 0))
                                    .Background(ThemeResource.Get<Brush>("VpAccentBrush"))
                                    .Visibility(x => x.Binding(() => shell.QueueState).Convert(s => s.Count > 0 ? Visibility.Visible : Visibility.Collapsed))
                                    .Child(
                                        new TextBlock()
                                            .Text(x => x.Binding(() => shell.QueueState).Convert(s => s.Count.ToString()))
                                            .FontSize(12)
                                            .FontWeight(FontWeights.SemiBold)
                                            .Foreground(ThemeResource.Get<Brush>("VpAccentFgBrush"))
                                            .HorizontalAlignment(HorizontalAlignment.Center)
                                    )
                            )
                        ),
                    "Laddningskön"),

                // Theme toggle — icon-only, so it carries a tooltip (moon = dark, sun = light).
                WithTip(
                    new Button()
                        .Grid(column: 3)
                        .VerticalAlignment(VerticalAlignment.Center)
                        .AccessKey("t")
                        .Padding(new Thickness(10, 8, 10, 8))
                        .CornerRadius(new CornerRadius(8))
                        .Command(x => x.Binding(() => shell.ToggleThemeCommand))
                        .Content(
                            new FontIcon()
                                .Glyph(x => x.Binding(() => shell.IsDark).Convert(dark => dark ? "\uE793" : "\uE706"))
                                .FontSize(16)
                        ),
                    "Växla tema")
            );
    }
    /// <summary>
    /// Settings page (Inställningar): one card per managed tool (yt-dlp, ffmpeg) with
    /// installed/latest version, a status line, and per-tool "check for updates" buttons.
    /// The app's own update check lives here too ("Leta efter uppdateringar" + banner).
    /// </summary>
    private Grid BuildSettingsView(SettingsViewModel vm)
    {
        var header = new Grid()
            .ColumnDefinitions(
                new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) },
                new ColumnDefinition { Width = GridLength.Auto }
            )
            .Children(
                new StackPanel()
                    .Grid(column: 0)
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
                    .Grid(column: 1)
                    .MinHeight(40) // target size: default tier (a11y #54)
                    .VerticalAlignment(VerticalAlignment.Top)
                    .Padding(new Thickness(14, 9, 14, 9))
                    .CornerRadius(new CornerRadius(6))
                    .Style(ThemeResource.Get<Style>("VpAccentButtonStyle"))
                    .Command(x => x.Binding(() => vm.CheckAllCommand))
                    .Content(
                        new StackPanel()
                            .Orientation(Orientation.Horizontal)
                            .Spacing(8)
                            .Children(
                                new FontIcon().Glyph("\uE895").FontSize(12),
                                new TextBlock().Text(x => x.Binding(() => vm.CheckAllText)).FontSize(14).FontWeight(FontWeights.SemiBold)
                            )
                    )
            );

        // In-page section nav (Fluent settings-pane convention): Verktyg / Bibliotek / Om
        // instead of five cards in one scroll. Code-driven visibility + tint (D1).
        var toolsStack = new StackPanel()
            .Spacing(12)
            .Children(BuildToolCard(vm.YtDlp), BuildToolCard(vm.Ffmpeg), BuildAppUpdateCard(vm), BuildUpdateBanner());
        var libraryStack = new StackPanel()
            .Spacing(12)
            .Children(BuildLibrarySettingsCard(vm));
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
                                    .Text("Video Piper hämtar, sorterar och spelar media via sina egna binärfiler (yt-dlp, ffmpeg). Appens egen uppdatering kontrolleras en gång per dag i bakgrunden.")
                                    .FontSize(12)
                                    .TextWrapping(TextWrapping.Wrap)
                                    .Foreground(ThemeResource.Get<Brush>("VpTextSecondaryBrush")),
                                new TextBlock()
                                    .Text(x => x.Binding(() => vm.AppInstalledText))
                                    .FontSize(12)
                                    .Foreground(ThemeResource.Get<Brush>("VpTextSecondaryBrush"))
                            )
                    ));

        var stacks = new[] { toolsStack, libraryStack, aboutStack };
        var sectionNames = new[] { "Verktyg", "Bibliotek", "Om" };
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
                    ? BrushFromResource("VpAccentBgBrush", VpColors.AccentTint(0x22))
                    : new SolidColorBrush(Colors.Transparent);
            }
        }

        SyncSettingsSection();

        return new Grid()
            .DataContext(vm)
            .Padding(new Thickness(24, 8, 24, 16))
            .ColumnDefinitions(
                new ColumnDefinition { Width = GridLength.Auto },
                new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) }
            )
            .ColumnSpacing(16)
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

    /// <summary>
    /// Settings card for the app itself: installed version, "Leta efter uppdateringar"
    /// (check) button, and an "Uppdatera nu" (apply) button that only appears after a
    /// newer version was found. The check is never forced — the user decides.
    /// </summary>
    private Border BuildAppUpdateCard(SettingsViewModel vm)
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

    /// <summary>One settings card for a single tool (yt-dlp or ffmpeg).</summary>
    private static Border BuildToolCard(ToolSettingsModel tool)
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

    /// <summary>One settings row: label on the left, control right-aligned — the standard
    /// app-settings layout at full card width (the old narrow right column clipped controls).</summary>
    private static Grid BuildSettingRow(string label, FrameworkElement control)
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

    /// <summary>Library settings card: delete-mode toggle plus video resolution/framerate.</summary>
    private static Border BuildLibrarySettingsCard(SettingsViewModel vm)
    {
        var deleteToggle = new ToggleSwitch()
            .IsOn(x => x.Binding(() => vm.DeleteFiles).TwoWay())
            .OffContent("Behåll filer")
            .OnContent("Ta bort filer och tomma mappar");

        var resolutionCombo = new ComboBox()
            .ItemsSource(SettingsViewModel.ResolutionLabels)
            .SelectedIndex(x => x.Binding(() => vm.ResolutionIndex).TwoWay())
            .Width(140);

        var framerateCombo = new ComboBox()
            .ItemsSource(SettingsViewModel.FramerateLabels)
            .SelectedIndex(x => x.Binding(() => vm.FramerateIndex).TwoWay())
            .Width(140);

        return new Border()
            .DataContext(vm)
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
                                            .Glyph("\uE8B7")
                                            .FontSize(16)
                                            .Foreground(ThemeResource.Get<Brush>("VpAccentBrush"))
                                            .HorizontalAlignment(HorizontalAlignment.Center)
                                            .VerticalAlignment(VerticalAlignment.Center)
                                    ),
                                new StackPanel()
                                    .Grid(column: 1)
                                    .Spacing(4)
                                    .Children(
                                        new TextBlock().Text("Bibliotek").FontSize(14).FontWeight(FontWeights.SemiBold),
                                        new TextBlock().Text("Video-kvalitet och bildfrekvens för nya nedladdningar, samt vad som händer med filer när du tar bort en post.")
                                            .FontSize(12)
                                            .TextWrapping(TextWrapping.Wrap)
                                            .Foreground(ThemeResource.Get<Brush>("VpTextSecondaryBrush"))
                                    )
                            ),
                        BuildSettingRow("Filer vid borttagning", deleteToggle),
                        BuildSettingRow("Upplösning", resolutionCombo),
                        BuildSettingRow("Bildfrekvens", framerateCombo)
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





