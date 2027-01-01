using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using System.Windows.Input;
using global::Avalonia.Controls;
using global::Avalonia.Input.Platform;
using VideoPiper.Models;
using VideoPiper.Services;
using VideoPiper.ViewModels;

namespace VideoPiper.Avalonia.Simple.ViewModels;

/// <summary>
/// Cross-platform MainViewModel for the Avalonia Simple app.
/// Replaces the Uno WinUI version (VideoPiper.ViewModels.MainViewModel) with
/// Avalonia-compatible clipboard and folder picker APIs.
/// </summary>
public sealed class MainViewModel : INotifyPropertyChanged
{
    /// <summary>Idle hint shown in the status slot before any download has run.</summary>
    public const string IdleHint = "Klistra in en länk och tryck Ladda ner.";

    private string _link = string.Empty;
    private string _savePath = string.Empty;
    private bool _isBusy;
    private bool _showProgress;
    private string _progressLabel = IdleHint;
    private string _progressPhase = string.Empty;
    private double _progressPercent;
    private string? _error;
    private string? _ytDlpVersion;
    private bool _downloadFinished;
    private string? _destinationFile;
    private bool _toolsReady = true;
    private bool _ytDlpMissing;
    private bool _ffmpegMissing;
    private bool _installYtDlpBusy;
    private bool _installFfmpegBusy;
    private string? _installStatus;
    private string? _installPhase;
    private bool _isDark = true;
    private MediaKind _format = MediaKind.Audio;
    private CancellationTokenSource? _downloadCts;

    private readonly RelayCommand _downloadCommand;
    private readonly RelayCommand _stopDownloadCommand;
    private readonly RelayCommand _installYtDlpCommand;
    private readonly RelayCommand _installFfmpegCommand;
    private readonly RelayCommand _chooseAudioCommand;
    private readonly RelayCommand _chooseVideoCommand;

    private readonly ISystemService _systemService;
    private readonly IDownloadService _downloadService;
    private readonly IToolUpdateService _toolUpdateService;

    public ICommand PasteCommand { get; }
    public ICommand BrowseCommand { get; }
    public ICommand DownloadCommand => _downloadCommand;
    public ICommand StopDownloadCommand => _stopDownloadCommand;
    public ICommand OpenFolderCommand { get; }
    public ICommand OpenFileCommand { get; }
    public ICommand InstallYtDlpCommand => _installYtDlpCommand;
    public ICommand InstallFfmpegCommand => _installFfmpegCommand;
    public ICommand ChooseAudioCommand => _chooseAudioCommand;
    public ICommand ChooseVideoCommand => _chooseVideoCommand;
    public ICommand ToggleThemeCommand { get; }

    public MainViewModel(ISystemService systemService, IDownloadService downloadService, IToolUpdateService toolUpdateService)
    {
        _systemService = systemService;
        _downloadService = downloadService;
        _toolUpdateService = toolUpdateService;
        PasteCommand = new RelayCommand(PasteAsync, () => !IsBusy);
        BrowseCommand = new RelayCommand(BrowseAsync, () => !IsBusy);
        _downloadCommand = new RelayCommand(DownloadAsync, () => CanDownload);
        _stopDownloadCommand = new RelayCommand(StopDownload, () => IsBusy);
        OpenFolderCommand = new RelayCommand(OpenFolder);
        OpenFileCommand = new RelayCommand(OpenFile);
        _installYtDlpCommand = new RelayCommand(() => InstallAsync("yt-dlp"), () => !IsBusy && !InstallYtDlpBusy && !InstallFfmpegBusy);
        _installFfmpegCommand = new RelayCommand(() => InstallAsync("ffmpeg"), () => !IsBusy && !InstallYtDlpBusy && !InstallFfmpegBusy);
        _chooseAudioCommand = new RelayCommand(() => Format = MediaKind.Audio, () => !IsBusy);
        _chooseVideoCommand = new RelayCommand(() => Format = MediaKind.Video, () => !IsBusy);
        ToggleThemeCommand = new RelayCommand(ToggleThemeAsync);
    }

    public string Link
    {
        get => _link;
        set
        {
            if (Set(ref _link, value))
            {
                if (!IsBusy && !string.IsNullOrWhiteSpace(value) && (DownloadFinished || ShowProgress || Error != null))
                {
                    ResetForNewLink();
                }
                OnPropertyChanged(nameof(CanDownload));
                _downloadCommand.RefreshCanExecute();
            }
        }
    }

    public string SavePath
    {
        get => _savePath;
        set
        {
            if (Set(ref _savePath, value))
            {
                OnPropertyChanged(nameof(SavePathDisplay));
            }
        }
    }

    public string SavePathDisplay => string.IsNullOrWhiteSpace(_savePath) ? "Standard / Arbetskatalog (Musik)" : _savePath;

    /// <summary>Output format for one-off downloads: MP3 (audio) or MP4 (video). Persisted.</summary>
    public MediaKind Format
    {
        get => _format;
        set
        {
            if (Set(ref _format, value))
            {
                PreferencesService.SetFormat(value);
                OnPropertyChanged(nameof(IsAudioSelected));
                OnPropertyChanged(nameof(IsVideoSelected));
                OnPropertyChanged(nameof(DownloadButtonText));
                _chooseAudioCommand.RefreshCanExecute();
                _chooseVideoCommand.RefreshCanExecute();
            }
        }
    }

    /// <summary>Label for the primary download button, using the user-facing output type.</summary>
    public string DownloadButtonText => _format == MediaKind.Audio ? "Ladda ner ljud" : "Ladda ner video";

    /// <summary>Selection state for the compact ljud/video segmented choice.</summary>
    public bool IsAudioSelected => _format == MediaKind.Audio;

    public bool IsVideoSelected => _format == MediaKind.Video;

    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (Set(ref _isBusy, value))
            {
                OnPropertyChanged(nameof(CanDownload));
                OnPropertyChanged(nameof(IsFinishedNotBusy));
                OnPropertyChanged(nameof(IsNormalNotBusy));
                OnPropertyChanged(nameof(IsProgressIndeterminate));
                OnPropertyChanged(nameof(ShowPlainStatus));
                _downloadCommand.RefreshCanExecute();
                _stopDownloadCommand.RefreshCanExecute();
                _installYtDlpCommand.RefreshCanExecute();
                _installFfmpegCommand.RefreshCanExecute();
                _chooseAudioCommand.RefreshCanExecute();
                _chooseVideoCommand.RefreshCanExecute();
                (PasteCommand as RelayCommand)?.RefreshCanExecute();
                (BrowseCommand as RelayCommand)?.RefreshCanExecute();
            }
        }
    }

    public string? Error
    {
        get => _error;
        private set
        {
            if (Set(ref _error, value))
            {
                OnPropertyChanged(nameof(ShowPlainStatus));
            }
        }
    }

    public bool ShowProgress
    {
        get => _showProgress;
        private set => Set(ref _showProgress, value);
    }

    public string ProgressLabel
    {
        get => _progressLabel;
        private set => Set(ref _progressLabel, value);
    }

    /// <summary>Phase-only progress text (no percent): the target of the polite live
    /// region, so screen readers announce phase changes once, never per-tick percent.</summary>
    public string ProgressPhase
    {
        get => _progressPhase;
        private set => Set(ref _progressPhase, value);
    }

    public double ProgressPercent
    {
        get => _progressPercent;
        private set
        {
            if (Set(ref _progressPercent, value))
            {
                OnPropertyChanged(nameof(IsProgressIndeterminate));
            }
        }
    }

    public bool IsProgressIndeterminate => IsBusy && ProgressPercent <= 0;

    /// <summary>Version string shown in the header pill (e.g. "yt-dlp v2026.07.04").</summary>
    public string? YtDlpVersion
    {
        get => _ytDlpVersion;
        private set => Set(ref _ytDlpVersion, value);
    }

    public bool ToolsReady
    {
        get => _toolsReady;
        private set
        {
            if (Set(ref _toolsReady, value))
            {
                OnPropertyChanged(nameof(CanDownload));
                _downloadCommand.RefreshCanExecute();
            }
        }
    }

    public bool YtDlpMissing
    {
        get => _ytDlpMissing;
        private set => Set(ref _ytDlpMissing, value);
    }

    public bool FfmpegMissing
    {
        get => _ffmpegMissing;
        private set => Set(ref _ffmpegMissing, value);
    }

    public bool InstallYtDlpBusy
    {
        get => _installYtDlpBusy;
        private set
        {
            if (Set(ref _installYtDlpBusy, value))
            {
                OnPropertyChanged(nameof(CanDownload));
                _downloadCommand.RefreshCanExecute();
                _installYtDlpCommand.RefreshCanExecute();
            }
        }
    }

    public bool InstallFfmpegBusy
    {
        get => _installFfmpegBusy;
        private set
        {
            if (Set(ref _installFfmpegBusy, value))
            {
                OnPropertyChanged(nameof(CanDownload));
                _downloadCommand.RefreshCanExecute();
                _installFfmpegCommand.RefreshCanExecute();
            }
        }
    }

    public string? InstallStatus
    {
        get => _installStatus;
        private set => Set(ref _installStatus, value);
    }

    /// <summary>Phase-only install text (no percent): the target of the polite live
    /// region, so screen readers announce the phase once, never per download chunk.</summary>
    public string? InstallPhase
    {
        get => _installPhase;
        private set => Set(ref _installPhase, value);
    }

    public bool DownloadFinished
    {
        get => _downloadFinished;
        private set
        {
            if (Set(ref _downloadFinished, value))
            {
                OnPropertyChanged(nameof(IsFinishedNotBusy));
                OnPropertyChanged(nameof(IsNormalNotBusy));
                OnPropertyChanged(nameof(ShowPlainStatus));
            }
        }
    }

    public bool IsFinishedNotBusy => DownloadFinished && !IsBusy;

    public bool IsNormalNotBusy => !DownloadFinished && !IsBusy;

    /// <summary>True when the plain status line (ProgressLabel) is the visible status
    /// text — i.e. no error and not finished. The success line replaces it then, so
    /// the two never display at once.</summary>
    public bool ShowPlainStatus => string.IsNullOrEmpty(_error) && !IsFinishedNotBusy;

    /// <summary>Absolute path to the downloaded file, set when a download completes.</summary>
    public string? DestinationFile
    {
        get => _destinationFile;
        private set
        {
            if (Set(ref _destinationFile, value))
            {
                OnPropertyChanged(nameof(HasDestinationFile));
            }
        }
    }

    public bool HasDestinationFile =>
        !string.IsNullOrEmpty(_destinationFile) && File.Exists(_destinationFile!);

    public bool CanDownload => !IsBusy && !InstallYtDlpBusy && !InstallFfmpegBusy && !string.IsNullOrWhiteSpace(Link) && ToolsReady;

    /// <summary>
    /// Dark/light theme state, single-sourced from <see cref="PreferencesService"/>
    /// (#102): refreshed on every <see cref="PreferencesService.ThemeChanged"/> event,
    /// so this VM never drifts from the settings toggle or the window theme.
    /// </summary>
    public bool IsDark
    {
        get => _isDark;
        private set => Set(ref _isDark, value);
    }

    private void OnThemeChanged(string? theme)
        => IsDark = PreferencesService.GetTheme() != "light";

    public async Task InitializeAsync()
    {
        SavePath = PreferencesService.GetSavePath() ?? string.Empty;
        Format = PreferencesService.GetFormat();
        IsDark = PreferencesService.GetTheme() != "light";
        PreferencesService.ThemeChanged += OnThemeChanged;
        await RefreshToolsAsync();

        // Automatically ensure tools (download if missing, auto-update yt-dlp) in the background
        _ = Task.Run(async () =>
        {
            try
            {
                var status = await _systemService.EnsureToolsAsync(msg => OnUi(() =>
                {
                    InstallStatus = msg;
                    InstallPhase = msg;
                }));
                OnUi(() =>
                {
                    YtDlpVersion = status.YtDlp.Available ? $"yt-dlp v{StripVersionPrefix(status.YtDlp.Version)}" : null;
                    ToolsReady = status.AllAvailable;
                    YtDlpMissing = !status.YtDlp.Available;
                    FfmpegMissing = !status.Ffmpeg.Available;
                    InstallStatus = null;
                    InstallPhase = null;
                });
            }
            catch (Exception ex)
            {
                OnUi(() =>
                {
                    InstallStatus = $"Verktygsfel: {UiErrors.FromException(ex, "okänt fel")}";
                    InstallPhase = "Verktygsfel";
                });
            }
        });
    }

    private async Task RefreshToolsAsync()
    {
        var status = await _systemService.CheckToolsAsync();
        YtDlpVersion = status.YtDlp.Available ? $"yt-dlp v{StripVersionPrefix(status.YtDlp.Version)}" : null;
        ToolsReady = status.AllAvailable;
        YtDlpMissing = !status.YtDlp.Available;
        FfmpegMissing = !status.Ffmpeg.Available;
    }

    private static string? StripVersionPrefix(string? version)
    {
        if (string.IsNullOrWhiteSpace(version))
        {
            return null;
        }

        var firstLine = version.Split('\n')[0].Trim();
        var match = Regex.Match(firstLine, @"version\s+([\w.\-]+)");
        return match.Success ? match.Groups[1].Value : firstLine;
    }

    private async Task PasteAsync()
    {
        try
        {
            // Use Avalonia's clipboard API (cross-platform)
            var window = global::Avalonia.Application.Current?.ApplicationLifetime is global::Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime desktop
                ? desktop.MainWindow
                : null;
            if (window is TopLevel topLevel)
            {
                var clipboard = topLevel.Clipboard;
                if (clipboard != null)
                {
                    var text = await clipboard.GetTextAsync();
                    if (!string.IsNullOrWhiteSpace(text))
                    {
                        Link = text.Trim();
                    }
                }
            }
        }
        catch
        {
            // Clipboard unavailable — ignore.
        }
    }

    private async Task BrowseAsync()
    {
        // TODO: Implement folder picker using Avalonia's StorageProvider
        // For now, this is a placeholder - the user can type the path manually
        await Task.CompletedTask;
    }

    private void StopDownload()
    {
        _downloadCts?.Cancel();
        OnUi(() =>
        {
            ProgressLabel = "Avbruten";
            ProgressPhase = "Avbruten";
            ShowProgress = true;
        });
    }

    private void OpenFolder()
    {
        var folder = string.IsNullOrWhiteSpace(SavePath)
            ? Environment.GetFolderPath(Environment.SpecialFolder.MyMusic)
            : SavePath;

        if (!Directory.Exists(folder))
        {
            Directory.CreateDirectory(folder);
        }

        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = folder,
                UseShellExecute = true,
            });
        }
        catch
        {
            // Ignore if unable to open
        }
    }

    private void OpenFile()
    {
        if (!HasDestinationFile)
        {
            return;
        }

        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = _destinationFile!,
                UseShellExecute = true,
            });
        }
        catch
        {
            // Fall back to opening the containing folder.
            OpenFolder();
        }
    }

    /// <summary>Clears the finished/errored state so a new link starts fresh.</summary>
    private void ResetForNewLink()
    {
        DownloadFinished = false;
        DestinationFile = null;
        ShowProgress = false;
        ProgressPercent = 0;
        ProgressLabel = IdleHint;
        Error = null;
    }

    private async Task DownloadAsync()
    {
        if (string.IsNullOrWhiteSpace(Link))
        {
            return;
        }

        if (!ToolsReady)
        {
            Error = "yt-dlp eller ffmpeg saknas. Hämta verktygen först.";
            ShowProgress = true;
            ProgressLabel = "Ett fel uppstod";
            ProgressPhase = "Ett fel uppstod";
            return;
        }

        IsBusy = true;
        DownloadFinished = false;
        ShowProgress = true;
        ProgressPercent = 0;
        ProgressLabel = "Initierar...";
        ProgressPhase = "Initierar...";
        Error = null;
        _downloadCts = new CancellationTokenSource();

        try
        {
            var url = CleanUrl(Link.Trim());
            await _downloadService.RunAsync(url, SavePath, Format, _downloadCts.Token, OnProgress);
        }
        catch (OperationCanceledException)
        {
            OnUi(() =>
            {
                ProgressLabel = "Avbruten";
                ProgressPhase = "Avbruten";
                ShowProgress = true;
                DownloadFinished = false;
            });
        }
        catch (Exception ex)
        {
            var message = UiErrors.FromException(ex, "Nedladdningen misslyckades.");
            OnUi(() =>
            {
                Error = message;
                ProgressLabel = "Kunde inte ladda ner";
                ProgressPhase = "Kunde inte ladda ner";
                ShowProgress = true;
                DownloadFinished = false;
            });
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void OnProgress(DownloadProgress progress)
    {
        OnUi(() =>
        {
            switch (progress.Status)
            {
                case "starting":
                    ProgressLabel = "Initierar...";
                    ProgressPhase = "Initierar...";
                    break;

                case "downloading":
                    ProgressLabel = progress.Percent is > 0
                        ? $"Laddar ner ({progress.Percent.Value:0}%)"
                        : "Laddar ner...";
                    ProgressPhase = "Laddar ner...";
                    break;

                case "converting":
                    ProgressLabel = "Konverterar ljud...";
                    ProgressPhase = "Konverterar ljud...";
                    ProgressPercent = 99;
                    break;

                case "finished":
                    ProgressLabel = "Nedladdning slutförd!";
                    ProgressPhase = "Nedladdning slutförd!";
                    ProgressPercent = 100;
                    DownloadFinished = true;
                    DestinationFile = progress.Destination;
                    ShowProgress = true;
                    Link = string.Empty;
                    return;
            }

            ShowProgress = true;
        });
    }

    private async Task InstallAsync(string tool)
    {
        var isYtDlp = tool == "yt-dlp";
        if (isYtDlp)
        {
            InstallYtDlpBusy = true;
        }
        else
        {
            InstallFfmpegBusy = true;
        }

        _toolUpdateService.Progress += OnInstallProgress;
        try
        {
            var result = await _toolUpdateService.CheckToolAsync(tool, apply: true);
            await RefreshToolsAsync();
            InstallStatus = result.Error is not null ? $"Kunde inte hämta {tool}: {result.Error}" : null;
        }
        catch (Exception ex)
        {
            InstallStatus = $"Kunde inte hämta {tool}: {UiErrors.FromException(ex, "okänt fel")}";
        }
        finally
        {
            _toolUpdateService.Progress -= OnInstallProgress;
            if (isYtDlp)
            {
                InstallYtDlpBusy = false;
            }
            else
            {
                InstallFfmpegBusy = false;
            }
        }
    }

    private void OnInstallProgress(string message, double? percent)
    {
        OnUi(() =>
        {
            InstallStatus = percent is > 0 ? $"{message} ({percent.Value:0}%)" : message;
            InstallPhase = message;
        });
    }

    private Task ToggleThemeAsync()
    {
        // Persists + notifies (ThemeChanged: resyncs IsDark here, repaints the window
        // via the app's apply hook) — the single source of theme state (#102).
        PreferencesService.SetTheme(IsDark ? "light" : "dark");
        return Task.CompletedTask;
    }

    /// <summary>Strips query parameters except "v" before passing the URL to yt-dlp.</summary>
    internal static string CleanUrl(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri))
        {
            return url;
        }

        if (string.IsNullOrEmpty(uri.Query))
        {
            return url;
        }

        var kept = uri.Query.TrimStart('?')
            .Split('&', StringSplitOptions.RemoveEmptyEntries)
            .Where(p => p.StartsWith("v=", StringComparison.OrdinalIgnoreCase));

        if (!kept.Any())
        {
            return url;
        }

        var builder = new UriBuilder(uri)
        {
            Query = string.Join("&", kept)
        };

        return builder.Uri.ToString();
    }

    /// <summary>
    /// Pluggable UI-thread marshal (same pattern as LibraryItem.PostToUi): wired to
    /// App.PostToUiThread in App.OnLaunched. Null (tests / startup) runs inline.
    /// </summary>
    public static Action<Action>? PostToUi { get; set; }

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
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }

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