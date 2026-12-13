using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Input;
using VideoPiper.Services;

namespace VideoPiper.ViewModels;

public enum ShellMode
{
    Library,
    Burn,
}

/// <summary>App bar queue icon state (record equality suppresses redundant property raises).</summary>
public sealed record QueueState(bool Visible, bool Open, int Count);

/// <summary>
/// View model for the app-wide top bar: mode switcher (Bibliotek/Bränn CD), tool status
/// and theme. Owns the navigation state shared by the feature view models. The simple
/// (one-off download) app is a SEPARATE product (VideoPiper.Simple) — there is no mode
/// switch back to it (spec docs/simple-and-advanced-modes.md §2).
/// </summary>
public sealed class ShellViewModel : INotifyPropertyChanged
{
    private ShellMode _mode = ShellMode.Library;
    private bool _isDark = true;
    private bool _settingsOpen;
    private string? _toolStatus;
    private QueueState _queueState = new(false, false, 0);

    public ICommand ToggleThemeCommand { get; }
    public ICommand ToggleSettingsCommand { get; }
    public ShellViewModel()
    {
        _isDark = PreferencesService.GetTheme() != "light";
        PreferencesService.ThemeChanged += OnThemeChanged;

        ToggleThemeCommand = new RelayCommand(ToggleTheme);
        ToggleSettingsCommand = new RelayCommand(() => SettingsOpen = !SettingsOpen);
    }

    /// <summary>
    /// Tool startup check (moved here from the simple app's MainViewModel when the two
    /// products were split): checks the app-managed tools, populates <see cref="ToolStatus"/>
    /// for the title-strip pill, then ensures them in the background (download when missing,
    /// auto-update) and refreshes the status. Called once from MainPage's constructor.
    /// </summary>
    public async Task InitializeToolsAsync(ISystemService systemService)
    {
        var status = await systemService.CheckToolsAsync();
        ToolStatus = status.AllAvailable
            ? (status.YtDlp.Version is { } v ? $"yt-dlp v{StripVersionPrefix(v)}" : null)
            : "Hämtar verktyg...";

        _ = Task.Run(async () =>
        {
            try
            {
                var ensured = await systemService.EnsureToolsAsync(msg => PostToUi?.Invoke(() => ToolStatus = msg));
                PostToUi?.Invoke(() =>
                {
                    ToolStatus = ensured.AllAvailable
                        ? (ensured.YtDlp.Version is { } v ? $"yt-dlp v{StripVersionPrefix(v)}" : null)
                        : "Hämtar verktyg...";
                });
            }
            catch (Exception ex)
            {
                PostToUi?.Invoke(() => ToolStatus = $"Verktygsfel: {Services.UiErrors.FromException(ex, "okänt fel")}");
            }
        });
    }

    private static string? StripVersionPrefix(string? version)
    {
        if (string.IsNullOrWhiteSpace(version))
        {
            return null;
        }

        var firstLine = version.Split('\n')[0].Trim();
        var match = System.Text.RegularExpressions.Regex.Match(firstLine, @"version\s+([\w.\-]+)");
        return match.Success ? match.Groups[1].Value : firstLine;
    }

    /// <summary>Pluggable UI-thread marshal, wired by MainPage (tests/startup fall back to inline).</summary>
    internal static Action<Action>? PostToUi { get; set; }

    public bool IsLibrary => _mode == ShellMode.Library;
    public bool IsBurn => _mode == ShellMode.Burn;

    public ShellMode Mode
    {
        get => _mode;
        private set
        {
            if (Set(ref _mode, value))
            {
                OnPropertyChanged(nameof(IsLibrary));
                OnPropertyChanged(nameof(IsBurn));
            }
        }
    }

    /// <summary>Switches the active mode (nav rail).</summary>
    public void SetMode(ShellMode mode)
    {
        // A mode switch always leaves the settings page closed — settings overlay
        // both mode views and is only reachable from the nav rail.
        SettingsOpen = false;
        Mode = mode;
    }

    /// <summary>Current tool state for the status pill: null = loading, "ready" = ok, else a Swedish warning.</summary>
    public string? ToolStatus
    {
        get => _toolStatus;
        set => Set(ref _toolStatus, value);
    }

    /// <summary>
    /// Snapshot of the library queue for the app bar icon: whether the icon shows
    /// (library mode + queue entries exist), whether the queue panel is open, and how
    /// many jobs are active (queued or downloading). Mirrored from LibraryViewModel by
    /// MainPage (the app bar binds to ShellViewModel, not the feature VMs).
    /// </summary>
    public QueueState QueueState
    {
        get => _queueState;
        set => Set(ref _queueState, value);
    }

    /// <summary>
    /// Dark/light theme state for the title-strip glyph, single-sourced from
    /// <see cref="PreferencesService"/> (#102): refreshed on every
    /// <see cref="PreferencesService.ThemeChanged"/> event, so the glyph follows the
    /// settings toggle (and vice versa) without a restart.
    /// </summary>
    public bool IsDark
    {
        get => _isDark;
        private set => Set(ref _isDark, value);
    }

    private void OnThemeChanged(string? theme)
        => IsDark = PreferencesService.GetTheme() != "light";

    /// <summary>Whether the settings (Inställningar) page is open.</summary>
    public bool SettingsOpen
    {
        get => _settingsOpen;
        private set => Set(ref _settingsOpen, value);
    }

    private void ToggleTheme()
    {
        // Persists + notifies (ThemeChanged) + applies via the app's apply hook (#102).
        PreferencesService.SetTheme(IsDark ? "light" : "dark");
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged([CallerMemberName] string? name = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

    private bool Set<T>(ref T field, T value, [CallerMemberName] string? propertyName = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
        {
            return false;
        }

        field = value;
        OnPropertyChanged(propertyName);
        return true;
    }
}