using System.ComponentModel;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Windows.Input;
using VideoPiper.Services;

namespace VideoPiper.ViewModels;

/// <summary>
/// One tool row in the settings page: installed/latest version, update status and the
/// "check for updates" command for that tool.
/// </summary>
public sealed class ToolSettingsModel : INotifyPropertyChanged
{
    private string? _installedVersion;
    private string? _latestVersion;
    private string? _statusText;
    private bool _busy;
    private bool _busyChecking;
    private bool _hasUpdate;

    private readonly IToolUpdateService _toolUpdateService;

    public ToolSettingsModel(string tool, string title, string glyph, IToolUpdateService toolUpdateService)
    {
        _toolUpdateService = toolUpdateService;
        Tool = tool;
        Title = title;
        Glyph = glyph;
        CheckCommand = new RelayCommand(CheckAsync, () => !Busy);
        UpdateCommand = new RelayCommand(UpdateAsync, () => !Busy && HasUpdate);
    }

    public string Tool { get; }

    public string Title { get; }

    public string Glyph { get; }

    public RelayCommand CheckCommand { get; }

    public RelayCommand UpdateCommand { get; }

    /// <summary>Short installed version (e.g. "2026.08.19"), or null when not installed.</summary>
    public string? InstalledVersion
    {
        get => _installedVersion;
        internal set => Set(ref _installedVersion, value);
    }

    public string? LatestVersion
    {
        get => _latestVersion;
        internal set => Set(ref _latestVersion, value);
    }

    /// <summary>Swedish status line under the title.</summary>
    public string? StatusText
    {
        get => _statusText;
        internal set => Set(ref _statusText, value);
    }

    public bool Busy
    {
        get => _busy;
        internal set
        {
            if (Set(ref _busy, value))
            {
                OnPropertyChanged(nameof(BusyChecking));
                OnPropertyChanged(nameof(CanUpdate));
                CheckCommand.RefreshCanExecute();
                UpdateCommand.RefreshCanExecute();
            }
        }
    }

    /// <summary>True while a version check (not an update) is running.</summary>
    public bool BusyChecking
    {
        get => _busyChecking;
        internal set => Set(ref _busyChecking, value);
    }

    /// <summary>True when a check has found a newer version (or the tool is missing).</summary>
    public bool HasUpdate
    {
        get => _hasUpdate;
        internal set
        {
            if (Set(ref _hasUpdate, value))
            {
                OnPropertyChanged(nameof(LatestText));
                OnPropertyChanged(nameof(CanUpdate));
                UpdateCommand.RefreshCanExecute();
            }
        }
    }

    /// <summary>True when an update can be started (update available and not busy).</summary>
    public bool CanUpdate => HasUpdate && !Busy;


    public string InstalledText => InstalledVersion is null ? "Inte installerad" : InstalledVersion;

    public string LatestText => HasUpdate && LatestVersion is not null ? $"Ny version tillgänglig: {LatestVersion}" : "";

    internal async Task RefreshInstalledAsync()
    {
        var raw = await SystemService.GetLocalVersionAsync(Tool == "yt-dlp" ? "yt-dlp.exe" : "ffmpeg.exe", Tool == "yt-dlp" ? "--version" : "-version");
        InstalledVersion = ToolUpdateService.FormatVersion(raw);
        OnPropertyChanged(nameof(InstalledText));
    }

    /// <summary>Checks GitHub for a newer version (read-only) and reports the result.</summary>
    internal async Task CheckAsync()
    {
        if (Busy)
        {
            return;
        }

        OnUi(() =>
        {
            Busy = true;
            BusyChecking = true;
            StatusText = "Kontrollerar...";
        });

        var result = await _toolUpdateService.CheckToolAsync(Tool, apply: false);
        OnUi(() =>
        {
            Busy = false;
            BusyChecking = false;
            if (result.Error is not null)
            {
                StatusText = $"Kontrollen misslyckades: {result.Error}";
                return;
            }

            LatestVersion = result.LatestVersion;
            _ = RefreshInstalledAsync();

            if (result.Updated)
            {
                HasUpdate = false;
                StatusText = $"Installerad: {result.LatestVersion}";
            }
            else if (result.InstalledVersion is null)
            {
                HasUpdate = true;
                StatusText = "Inte installerad – hämta senaste versionen.";
            }
            else if (result.LatestVersion is not null && ToolUpdateService.IsNewerVersion(result.InstalledVersion, result.LatestVersion))
            {
                HasUpdate = true;
                StatusText = $"Ny version tillgänglig ({result.LatestVersion}).";
            }
            else
            {
                HasUpdate = false;
                StatusText = "Senaste versionen är installerad.";
            }

            OnPropertyChanged(nameof(LatestText));
        });
    }

    /// <summary>Downloads and installs the latest version for this tool.</summary>
    internal async Task UpdateAsync()
    {
        if (Busy)
        {
            return;
        }

        OnUi(() =>
        {
            Busy = true;
            StatusText = "Hämtar...";
        });

        var result = await _toolUpdateService.CheckToolAsync(Tool, apply: true);
        OnUi(() =>
        {
            Busy = false;
            if (result.Error is not null)
            {
                StatusText = $"Uppdateringen misslyckades: {result.Error}";
                return;
            }

            LatestVersion = result.LatestVersion;
            _ = RefreshInstalledAsync();
            HasUpdate = false;
            StatusText = result.Updated
                ? $"Uppdaterad till {result.LatestVersion}."
                : "Senaste versionen är redan installerad.";
            OnPropertyChanged(nameof(LatestText));
        });
    }

    /// <summary>
    /// Pluggable UI-posting hook: <see cref="SettingsViewModel.PostToUi"/> is forwarded
    /// here by the settings view model's constructor. Null in unit tests, where the
    /// action runs inline.
    /// </summary>
    internal static Action<Action>? PostToUi { get; set; }

    private static void OnUi(Action action)
    {
        if (PostToUi is { } poster)
        {
            poster(action);
            return;
        }

        action();
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged([CallerMemberName] string? name = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

    private bool Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
        {
            return false;
        }

        field = value;
        OnPropertyChanged(name);
        return true;
    }
}

/// <summary>
/// View model for the settings page (Inställningar): one card per managed tool
/// (yt-dlp, ffmpeg) with installed/latest version, update status and check buttons.
/// Tools are checked automatically once per day in the background; the page
/// offers manual checks per tool.
/// </summary>
public sealed class SettingsViewModel : INotifyPropertyChanged
{
    private bool _isBusy;
    private bool _deleteFiles;
    private int _resolutionIndex;
    private int _framerateIndex;
    private string? _appCheckStatus;
    private bool _appBusy;
    private string? _appVersion;
    private bool _isDark;
    private bool _appHasUpdate;

    private readonly IAppUpdateService _appUpdateService;
    private readonly IToolUpdateService _toolUpdateService;

    /// <summary>
    /// Pluggable UI-posting hook (same pattern as <c>LibraryItem.PostToUi</c>): the app
    /// wires it to its dispatcher in <c>App.OnLaunched</c>. When null (unit tests) the
    /// action runs inline, so tests stay synchronous.
    /// </summary>
    public static Action<Action>? PostToUi { get; set; }

    /// <summary>
    /// Whether the library-settings card (delete mode + resolution/framerate) is shown.
    /// The advanced app keeps it; the simple app hides it (one-off downloads have no library).
    /// </summary>
    public bool ShowLibrarySettings { get; }

    public SettingsViewModel(IAppUpdateService appUpdateService, IToolUpdateService toolUpdateService, bool showLibrarySettings = true)
    {
        _appUpdateService = appUpdateService;
        _toolUpdateService = toolUpdateService;
        ShowLibrarySettings = showLibrarySettings;
        PreferencesService.ThemeChanged += OnThemeChanged;
        // Tool rows marshal their observable updates through the same hook the app wires.
        ToolSettingsModel.PostToUi = PostToUi;
        YtDlp = new ToolSettingsModel("yt-dlp", "yt-dlp", "\uE8D6", toolUpdateService);
        Ffmpeg = new ToolSettingsModel("ffmpeg", "ffmpeg", "\uE95D", toolUpdateService);
        Tools = new[] { YtDlp, Ffmpeg };
        CheckAllCommand = new RelayCommand(CheckAllAsync, () => !IsBusy);
        CheckAppCommand = new RelayCommand(() => CheckAppAsync(interactive: true), () => !AppBusy);
        UpdateAppCommand = new RelayCommand(() => UpdateAppAsync(), () => !AppBusy && AppHasUpdate);

        _deleteFiles = PreferencesService.GetDeleteMode() == DeleteMode.DeleteFiles;
        _resolutionIndex = Array.IndexOf(ResolutionHeights, PreferencesService.GetMaxHeight());
        if (_resolutionIndex < 0)
        {
            _resolutionIndex = 2;
        }
        _framerateIndex = Array.IndexOf(FramerateFps, PreferencesService.GetMinFps());
        if (_framerateIndex < 0)
        {
            _framerateIndex = FramerateFps.Length - 1;
        }

        _ = RefreshAppVersionAsync();
    }

    public IReadOnlyCollection<ToolSettingsModel> Tools { get; }

    public ToolSettingsModel YtDlp { get; }

    public ToolSettingsModel Ffmpeg { get; }

    /// <summary>
    /// Dark/light theme state, single-sourced from <see cref="PreferencesService"/>
    /// (#102): the getter reads the persisted theme live, and every
    /// <see cref="PreferencesService.ThemeChanged"/> event resyncs this flag so the
    /// toggle agrees with the title-strip glyph (Ctrl+T) without a restart. The
    /// setter persists through the service, which applies + notifies the rest.
    /// </summary>
    public bool IsDark
    {
        get => PreferencesService.GetTheme() != "light";
        set
        {
            // No-op when already in sync (the ThemeChanged event routes here too).
            if (PreferencesService.GetTheme() == (value ? "dark" : "light"))
            {
                return;
            }

            PreferencesService.SetTheme(value ? "dark" : "light");
        }
    }

    private void OnThemeChanged(string? theme)
    {
        // Refresh the toggle from the single source (may re-enter IsDark's setter as
        // a no-op — the value already matches).
        OnPropertyChanged(nameof(IsDark));
    }

    /// <summary>Resolution choices offered in the settings (label + max video height).</summary>
    public static readonly string[] ResolutionLabels =
    {
        "480p", "720p", "1080p", "1440p", "2160p",
    };

    internal static readonly int[] ResolutionHeights =
    {
        480, 720, 1080, 1440, 2160,
    };

    /// <summary>Framerate choices offered in the settings (label + minimum fps).</summary>
    public static readonly string[] FramerateLabels =
    {
        "24 fps", "30 fps", "60 fps",
    };

    internal static readonly int[] FramerateFps =
    {
        24, 30, 60,
    };

    /// <summary>Whether removing a library item also deletes its files and emptied folders.</summary>
    public bool DeleteFiles
    {
        get => _deleteFiles;
        set
        {
            if (Set(ref _deleteFiles, value))
            {
                PreferencesService.SetDeleteMode(value ? DeleteMode.DeleteFiles : DeleteMode.KeepFiles);
            }
        }
    }

    /// <summary>Selected resolution index (0 = 480p … 4 = 2160p).</summary>
    public int ResolutionIndex
    {
        get => _resolutionIndex;
        set
        {
            if (Set(ref _resolutionIndex, value) && value >= 0 && value < ResolutionHeights.Length)
            {
                PreferencesService.SetMaxHeight(ResolutionHeights[value]);
            }
        }
    }

    /// <summary>Selected framerate index (0 = 24 … 2 = 60).</summary>
    public int FramerateIndex
    {
        get => _framerateIndex;
        set
        {
            if (Set(ref _framerateIndex, value) && value >= 0 && value < FramerateFps.Length)
            {
                PreferencesService.SetMinFps(FramerateFps[value]);
            }
        }
    }

    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (Set(ref _isBusy, value))
            {
                OnPropertyChanged(nameof(CheckAllText));
                CheckAllCommand.RefreshCanExecute();
            }
        }
    }

    public string CheckAllText => IsBusy ? "Kontrollerar alla..." : "Kontrollera alla";

    public RelayCommand CheckAllCommand { get; }

    public async Task InitializeAsync()
    {
        foreach (var tool in Tools)
        {
            await tool.RefreshInstalledAsync();
        }
    }

    /// <summary>Checks both tools for updates (read-only).</summary>
    public async Task CheckAllAsync()
    {
        if (IsBusy)
        {
            return;
        }

        IsBusy = true;
        try
        {
            await Task.WhenAll(YtDlp.CheckAsync(), Ffmpeg.CheckAsync());
        }
        finally
        {
            IsBusy = false;
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged([CallerMemberName] string? name = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

    private bool Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
        {
            return false;
        }

        field = value;
        OnPropertyChanged(name);
        return true;
    }

    public RelayCommand CheckAppCommand { get; }

    public RelayCommand UpdateAppCommand { get; }

    /// <summary>The installed app version (from the executable), or null until known.</summary>
    public string? AppVersion
    {
        get => _appVersion;
        private set
        {
            if (Set(ref _appVersion, value))
            {
                OnPropertyChanged(nameof(AppInstalledText));
            }
        }
    }

    public string AppInstalledText => AppVersion is null ? "" : $"Installerad version: {AppVersion}";

    /// <summary>True when the last check found a newer app version. Raises
    /// PropertyChanged (the "Uppdatera nu" button's Visibility binds to it) and
    /// re-evaluates the update command's gate.</summary>
    public bool AppHasUpdate
    {
        get => _appHasUpdate;
        private set
        {
            if (Set(ref _appHasUpdate, value))
            {
                UpdateAppCommand.RefreshCanExecute();
            }
        }
    }

    public string? AppCheckStatus
    {
        get => _appCheckStatus;
        private set => Set(ref _appCheckStatus, value);
    }

    public bool AppBusy
    {
        get => _appBusy;
        private set
        {
            if (Set(ref _appBusy, value))
            {
                OnPropertyChanged(nameof(AppCheckText));
                CheckAppCommand.RefreshCanExecute();
                UpdateAppCommand.RefreshCanExecute();
            }
        }
    }

    public string AppCheckText => AppBusy ? "Kontrollerar..." : "Leta efter uppdateringar";

    /// <summary>
    /// Resolves the installed app version: the ENTRY assembly (the app exe, which
    /// carries the release FileVersion), falling back to the executing assembly when
    /// no entry assembly exists (unit-test hosts). The executing assembly is only
    /// correct when the VM is compiled INTO the app itself (#101).
    /// </summary>
    internal static string? ResolveAppVersion()
        => ResolveAppVersion(Assembly.GetEntryAssembly(), Assembly.GetExecutingAssembly());

    /// <summary>Pure resolution logic, extracted for unit tests (#101).</summary>
    internal static string? ResolveAppVersion(Assembly? entry, Assembly? executing)
    {
        var assembly = entry ?? executing;
        if (assembly is null)
        {
            return null;
        }

        var location = assembly.Location;
        if (string.IsNullOrWhiteSpace(location))
        {
            return null;
        }

        try
        {
            return FileVersionInfo.GetVersionInfo(location).FileVersion?.TrimEnd(',');
        }
        catch
        {
            return null;
        }
    }

    /// <summary>Reads the installed app version from the entry assembly (#101).</summary>
    private async Task RefreshAppVersionAsync()
    {
        var version = await Task.Run(() => ResolveAppVersion()).ConfigureAwait(false);
        if (!string.IsNullOrWhiteSpace(version))
        {
            OnUi(() => AppVersion = version);
        }
    }

    /// <summary>Checks the app for updates (read-only). Interactive = show failures.</summary>
    public async Task CheckAppAsync(bool interactive)
    {
        if (AppBusy)
        {
            return;
        }

        OnUi(() =>
        {
            AppBusy = true;
            AppCheckStatus = "Kontrollerar...";
        });

        try
        {
            var result = await _appUpdateService.CheckAsync();
            OnUi(() =>
            {
                AppBusy = false;
                switch (result)
                {
                    case AppUpdateCheckResult.UpdateAvailable:
                        AppHasUpdate = true;
                        AppCheckStatus = "Ny version tillgänglig – uppdatera när du vill.";
                        UpdateAppCommand.RefreshCanExecute();
                        break;

                    case AppUpdateCheckResult.UpToDate:
                        AppHasUpdate = false;
                        AppCheckStatus = "Senaste versionen är installerad.";
                        break;

                    case AppUpdateCheckResult.Error:
                        AppHasUpdate = false;
                        // Show the real reason on a manual check so a future feed
                        // problem is diagnosable; keep the startup check silent.
                        var detail = _appUpdateService.LastError;
                        AppCheckStatus = interactive ? (detail ?? "Uppdateringskontroll misslyckades.") : null;
                        break;

                    case AppUpdateCheckResult.NotAvailable:
                        // Non-Velopack install (dotnet run / portable): silently hide.
                        AppCheckStatus = null;
                        AppHasUpdate = false;
                        break;
                }
            });
        }
        catch (Exception ex)
        {
            Log.For(typeof(SettingsViewModel)).LogError(ex, "Uppdateringskontroll misslyckades");
            OnUi(() =>
            {
                AppBusy = false;
                if (interactive)
                {
                    var detail = _appUpdateService.LastError ?? ex.Message.Trim();
                    AppCheckStatus = string.IsNullOrEmpty(detail)
                        ? "Uppdateringskontroll misslyckades."
                        : $"Uppdateringskontroll misslyckades: {detail}";
                }
            });
        }
    }

    /// <summary>Applies the found update and restarts the app (user-initiated only).</summary>
    private async Task UpdateAppAsync()
    {
        if (AppBusy || !AppHasUpdate)
        {
            return;
        }

        OnUi(() =>
        {
            AppBusy = true;
            AppCheckStatus = "Uppdaterar... Appen startar om när den är klar.";
        });

        // Surface Velopack download progress in the status line (poll — the
        // service reports on its own download thread).
        using var progressCts = new CancellationTokenSource();
        var progressTask = Task.Run(async () =>
        {
            while (!progressCts.IsCancellationRequested)
            {
                var pct = _appUpdateService.LastProgress;
                if (pct is int p)
                {
                    OnUi(() => AppCheckStatus = $"Laddar ner Uppdatering {p}%...");
                }

                await Task.Delay(250, progressCts.Token).ConfigureAwait(false);
            }
        }, CancellationToken.None);

        try
        {
            await _appUpdateService.ApplyUpdateAsync();
        }
        catch (Exception ex)
        {
            Log.For(typeof(SettingsViewModel)).LogError(ex, "Uppdatering misslyckades");
            OnUi(() =>
            {
                AppBusy = false;
                AppCheckStatus = "Uppdateringen misslyckades.";
            });
        }
        finally
        {
            progressCts.Cancel();
            try
            {
                await progressTask;
            }
            catch (OperationCanceledException)
            {
            }
        }
    }

    private static void OnUi(Action action)
    {
        if (PostToUi is { } poster)
        {
            poster(action);
            return;
        }

        action();
    }
}
