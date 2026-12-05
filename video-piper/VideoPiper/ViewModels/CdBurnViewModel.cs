using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Windows.Input;
#if WINDOWS
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml.Media;
#endif
using VideoPiper.Models;
using VideoPiper.Services;

namespace VideoPiper.ViewModels;

/// <summary>
/// What the burn view model reads from the library: downloaded audio items become
/// burn candidates. <see cref="LibraryViewModel"/> implements it; unit tests use a
/// stub (the VM compiles into the test project, which cannot reference the full VM).
/// </summary>
public interface IBurnTrackSource : INotifyPropertyChanged
{
    /// <summary>Library items (the burn list reads the audio-complete subset).</summary>
    ObservableCollection<LibraryItem> Items { get; }

    /// <summary>True once a library root has been chosen.</summary>
    bool IsRootSet { get; }
}

/// <summary>
/// One row in the burn track list: a library item converted to a burn candidate. The
/// selection is kept by the view model (a set of checked ids) so it survives a library
/// refresh; this record is one-way-rendered and lets rows raise change notifications
/// when the selection flips.
/// </summary>
public sealed class BurnTrackItem : INotifyPropertyChanged
{
    private bool _isSelected;

    public BurnTrackItem(string id, string title, string durationFormatted, long fileSize, bool isSelected)
    {
        Id = id;
        Title = title;
        DurationFormatted = durationFormatted;
        FileSize = fileSize;
        _isSelected = isSelected;
    }

    public string Id { get; }
    public string Title { get; }
    public string DurationFormatted { get; }
    public long FileSize { get; }

    public string FileSizeDisplay => CdBurnHelpers.FormatFileSize(FileSize);

    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (_isSelected == value)
            {
                return;
            }
            _isSelected = value;
            OnPropertyChanged(nameof(IsSelected));
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged([CallerMemberName] string? name = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

/// <summary>
/// View model for the CD-burn page. Reads library audio files (never writes to the
/// library), lists the recordable drives (Windows IMAPI2; empty list elsewhere), and
/// burns the selected files to the chosen drive. Progress is marshaled to the UI thread
/// via <see cref="OnUi"/> — the service raises progress from the COM thread.
/// </summary>
public sealed class CdBurnViewModel : INotifyPropertyChanged
{
    private readonly ICdBurnService _service;
    private readonly IBurnTrackSource _trackSource;

    private List<CdBurnDriveInfo> _drives = new();
    private int _selectedDriveIndex = -1;
    private bool _isBusy;
    private double _progressPercent;
    private string _progressPhase = string.Empty;
    private string? _progressCurrentFile;
    private int _progressCompletedFiles;
    private int _progressTotalFiles;
    private string? _error;
    private bool _isComplete;
    private bool _isSuccess;
    private string _discName = "MIN CD";
    private CancellationTokenSource? _burnCts;
    private readonly HashSet<string> _selectedIds = new(StringComparer.Ordinal);

    public ObservableCollection<BurnTrackItem> Tracks { get; } = new();

    public RelayCommand RefreshDrivesCommand { get; }
    public RelayCommand SelectAllCommand { get; }
    public RelayCommand DeselectAllCommand { get; }
    public ParameterizedRelayCommand ToggleTrackCommand { get; }
    public RelayCommand BurnCommand { get; }
    public RelayCommand CancelBurnCommand { get; }
    public RelayCommand ResetCommand { get; }

    public CdBurnViewModel(ICdBurnService service, IBurnTrackSource trackSource)
    {
        _service = service;
        _trackSource = trackSource;

        RefreshDrivesCommand = new RelayCommand(RefreshDrivesAsync);
        SelectAllCommand = new RelayCommand(() => { SelectAll(); return Task.CompletedTask; }, () => Tracks.Count > 0 && !IsBusy);
        DeselectAllCommand = new RelayCommand(() => { DeselectAll(); return Task.CompletedTask; }, () => SelectedCount > 0 && !IsBusy);
        ToggleTrackCommand = new ParameterizedRelayCommand(p => ToggleTrackAsync(p as string));
        BurnCommand = new RelayCommand(BurnAsync, () => CanBurn);
        CancelBurnCommand = new RelayCommand(CancelBurn, () => IsBusy);
        ResetCommand = new RelayCommand(() => { ResetResult(); return Task.CompletedTask; }, () => IsComplete || HasError);

        _trackSource.PropertyChanged += OnLibraryPropertyChanged;
        _trackSource.Items.CollectionChanged += OnItemsCollectionChanged;
    }

    // ─── Drives ─────────────────────────────────────────────────────────────

    /// <summary>Drives that can record a disc. Empty on failure or non-Windows.</summary>
    public IReadOnlyList<CdBurnDriveInfo> Drives => _drives;

    public bool HasDrives => _drives.Count > 0;

    /// <summary>The selected drive index (position in <see cref="Drives"/>), or -1.</summary>
    public int SelectedDriveIndex
    {
        get => _selectedDriveIndex;
        set
        {
            if (_selectedDriveIndex == value)
            {
                return;
            }
            _selectedDriveIndex = value;
            OnPropertyChanged(nameof(SelectedDriveIndex));
            OnPropertyChanged(nameof(SelectedDriveName));
            OnPropertyChanged(nameof(BurnState));
            OnPropertyChanged(nameof(BurnStateReason));
            OnPropertyChanged(nameof(ShowBurnStateReason));
            OnPropertyChanged(nameof(CanBurn));
            BurnCommand.RefreshCanExecute();
        }
    }

    public string SelectedDriveName =>
        _selectedDriveIndex >= 0 && _selectedDriveIndex < _drives.Count
            ? _drives[_selectedDriveIndex].Name
            : "Välj en brännare";

    /// <summary>
    /// Burn-readiness of the selected drive (the first drive when none is
    /// selected), derived from the IMAPI media state read during
    /// <see cref="RefreshDrivesAsync"/>. Re-queried when the selection changes
    /// and after every burn attempt (a finished disc is no longer blank).
    /// </summary>
    public CdBurnState BurnState => SelectedDriveState().State;

    /// <summary>Swedish reason why burning is blocked; empty when <see cref="CdBurnState.Ready"/>.</summary>
    public string BurnStateReason =>
        _drives.Count == 0 ? "Ingen CD-upptagare hittades." : SelectedDriveState().Reason;

    public bool ShowBurnStateReason => BurnState != CdBurnState.Ready;

    private (CdBurnState State, string Reason) SelectedDriveState()
    {
        if (_drives.Count == 0)
        {
            return (CdBurnState.NoRecorder, string.Empty);
        }

        var index = _selectedDriveIndex >= 0 && _selectedDriveIndex < _drives.Count ? _selectedDriveIndex : 0;
        return CdBurnHelpers.MapMediaState(_drives[index].MediaState);
    }

    // ─── Tracks ─────────────────────────────────────────────────────────────

    public int SelectedCount => _selectedIds.Count;

    public int TotalCount => Tracks.Count;

    public bool HasTracks => Tracks.Count > 0;

    public long TotalSelectedBytes => Tracks.Where(t => _selectedIds.Contains(t.Id)).Sum(t => t.FileSize);

    public string TotalSelectedSizeDisplay => CdBurnHelpers.FormatFileSize(TotalSelectedBytes);

    public string DiscName
    {
        get => _discName;
        set
        {
            if (Set(ref _discName, value))
            {
                OnPropertyChanged(nameof(DiscNameDisplay));
            }
        }
    }

    public string DiscNameDisplay => CdBurnHelpers.SanitizeDiscName(_discName);

    // ─── Busy / progress ─────────────────────────────────────────────────────

    public bool IsBusy => _isBusy;

    public double ProgressPercent => _progressPercent;

    public string ProgressPhase => _progressPhase;

    public string? ProgressCurrentFile => _progressCurrentFile;

    public int ProgressCompletedFiles => _progressCompletedFiles;

    public int ProgressTotalFiles => _progressTotalFiles;

    public string ProgressText
    {
        get
        {
            if (_isBusy)
            {
                return _progressPhase is { Length: > 0 } ? $"{_progressPhase} — {_progressPercent:0}%" : $"Bränner… {_progressPercent:0}%";
            }
            return _isComplete && _isSuccess ? "Klart!" : string.Empty;
        }
    }

    public bool IsComplete => _isComplete;

    public bool IsSuccess => _isComplete && _isSuccess;

    /// <summary>Outcome text for the assertive live region: empty until the burn
    /// completes, then the result — it changes on both success and failure, so the
    /// screen reader announces the outcome either way.</summary>
    public string ResultMessage => _isComplete
        ? (_isSuccess ? "CD:en är färdig!" : "Brännningen misslyckades")
        : string.Empty;

    public bool HasError => !string.IsNullOrEmpty(_error);

    public string? Error => _error;

    public bool ShowProgress => _isBusy;

    public bool ShowResult => _isComplete || HasError;

    public bool ShowList => !_isBusy && !_isComplete && !HasError;

    // ─── Commands ────────────────────────────────────────────────────────────

    /// <summary>Loads the recorder list and re-reads the track set. Never throws.</summary>
    public async Task InitializeAsync()
    {
        RefreshTracks();
        await RefreshDrivesAsync();
    }

    private async Task RefreshDrivesAsync()
    {
        try
        {
            var drives = await _service.ListDrivesAsync();
            OnUi(() =>
            {
                _drives = drives.ToList();
                OnPropertyChanged(nameof(Drives));
                OnPropertyChanged(nameof(HasDrives));
                if (_selectedDriveIndex >= _drives.Count)
                {
                    _selectedDriveIndex = _drives.Count > 0 ? 0 : -1;
                }
                OnPropertyChanged(nameof(SelectedDriveIndex));
                OnPropertyChanged(nameof(SelectedDriveName));
                OnPropertyChanged(nameof(BurnState));
                OnPropertyChanged(nameof(BurnStateReason));
                OnPropertyChanged(nameof(ShowBurnStateReason));
                OnPropertyChanged(nameof(CanBurn));
                BurnCommand.RefreshCanExecute();
            });
        }
        catch
        {
            OnUi(() =>
            {
                _drives = new List<CdBurnDriveInfo>();
                _selectedDriveIndex = -1;
                OnPropertyChanged(nameof(Drives));
                OnPropertyChanged(nameof(HasDrives));
                OnPropertyChanged(nameof(SelectedDriveIndex));
                OnPropertyChanged(nameof(SelectedDriveName));
                OnPropertyChanged(nameof(BurnState));
                OnPropertyChanged(nameof(BurnStateReason));
                OnPropertyChanged(nameof(ShowBurnStateReason));
                OnPropertyChanged(nameof(CanBurn));
                BurnCommand.RefreshCanExecute();
            });
        }
    }

    private void SelectAll()
    {
        foreach (var t in Tracks)
        {
            _selectedIds.Add(t.Id);
            t.IsSelected = true;
        }
        OnPropertyChanged(nameof(SelectedCount));
        OnPropertyChanged(nameof(TotalSelectedBytes));
        OnPropertyChanged(nameof(TotalSelectedSizeDisplay));
        OnPropertyChanged(nameof(CanBurn));
        SelectAllCommand.RefreshCanExecute();
        DeselectAllCommand.RefreshCanExecute();
        BurnCommand.RefreshCanExecute();
    }

    private void DeselectAll()
    {
        _selectedIds.Clear();
        foreach (var t in Tracks)
        {
            t.IsSelected = false;
        }
        OnPropertyChanged(nameof(SelectedCount));
        OnPropertyChanged(nameof(TotalSelectedBytes));
        OnPropertyChanged(nameof(TotalSelectedSizeDisplay));
        OnPropertyChanged(nameof(CanBurn));
        SelectAllCommand.RefreshCanExecute();
        DeselectAllCommand.RefreshCanExecute();
        BurnCommand.RefreshCanExecute();
    }

    private Task ToggleTrackAsync(string? id)
    {
        if (string.IsNullOrEmpty(id))
        {
            return Task.CompletedTask;
        }

        var track = Tracks.FirstOrDefault(t => t.Id == id);
        if (track is null)
        {
            return Task.CompletedTask;
        }

        if (!_selectedIds.Add(id))
        {
            _selectedIds.Remove(id);
        }
        track.IsSelected = _selectedIds.Contains(id);
        OnPropertyChanged(nameof(SelectedCount));
        OnPropertyChanged(nameof(TotalSelectedBytes));
        OnPropertyChanged(nameof(TotalSelectedSizeDisplay));
        OnPropertyChanged(nameof(CanBurn));
        SelectAllCommand.RefreshCanExecute();
        DeselectAllCommand.RefreshCanExecute();
        BurnCommand.RefreshCanExecute();
        return Task.CompletedTask;
    }

    private bool CanBurn =>
        _selectedIds.Count > 0
        && _selectedDriveIndex >= 0
        && BurnState == CdBurnState.Ready
        && !_isBusy
        && _isComplete is false;

    private async Task BurnAsync()
    {
        if (!CanBurn)
        {
            return;
        }

        if (!await ConfirmBurnAsync())
        {
            return;
        }

        var paths = Tracks.Where(t => _selectedIds.Contains(t.Id)).Select(t => GetAudioFilePath(t.Id)).Where(p => p is not null).Select(p => p!).ToList();
        if (paths.Count == 0)
        {
            ShowError("Välj minst en låt att bränna.");
            return;
        }

        _burnCts?.Dispose();
        var cts = new CancellationTokenSource();
        _burnCts = cts;

        OnUi(() =>
        {
            _isBusy = true;
            _isComplete = false;
            _isSuccess = false;
            _error = null;
            _progressPercent = 0;
            _progressPhase = "Förbereder…";
            RaiseBurnState();
        });

        try
        {
            var result = await _service.BurnAsync(
                _selectedDriveIndex,
                paths,
                _discName,
                progress => OnUi(() =>
                {
                    _progressPercent = progress.Percent;
                    _progressPhase = progress.Phase;
                    _progressCurrentFile = progress.CurrentFile;
                    _progressCompletedFiles = progress.CompletedFiles;
                    _progressTotalFiles = progress.TotalFiles;
                    OnPropertyChanged(nameof(ProgressPercent));
                    OnPropertyChanged(nameof(ProgressPhase));
                    OnPropertyChanged(nameof(ProgressCurrentFile));
                    OnPropertyChanged(nameof(ProgressCompletedFiles));
                    OnPropertyChanged(nameof(ProgressTotalFiles));
                    OnPropertyChanged(nameof(ProgressText));
                }),
                cts.Token);

            OnUi(() =>
            {
                _isBusy = false;
                _isComplete = true;
                _isSuccess = result.Success;
                if (!result.Success)
                {
                    _error = result.Error ?? "Brännningen misslyckades.";
                }
                RaiseBurnState();
            });
        }
        catch (OperationCanceledException)
        {
            OnUi(() =>
            {
                _isBusy = false;
                _isComplete = true;
                _isSuccess = false;
                _error = "Avbrutet.";
                RaiseBurnState();
            });
        }
        catch (Exception ex)
        {
            OnUi(() =>
            {
                _isBusy = false;
                _isComplete = true;
                _isSuccess = false;
                _error = UiErrors.FromException(ex, "Brännningen misslyckades.");
                RaiseBurnState();
            });
        }
        finally
        {
            _burnCts = null;
            cts.Dispose();
            // The media state may have changed (a finished disc is no longer
            // blank, a failed write may have left the disc not-blank) — re-query.
            _ = RefreshDrivesAsync();
        }
    }

    private void CancelBurn()
    {
        try
        {
            _burnCts?.Cancel();
        }
        catch
        {
            // Best effort.
        }
    }

    private void ResetResult()
    {
        OnUi(() =>
        {
            _isComplete = false;
            _isSuccess = false;
            _error = null;
            _progressPercent = 0;
            _progressPhase = string.Empty;
            _isBusy = false;
            _progressCurrentFile = null;
            _progressCompletedFiles = 0;
            _progressTotalFiles = 0;
            RaiseBurnState();
        });
    }

    private void ShowError(string message)
    {
        OnUi(() =>
        {
            _error = message;
            _isComplete = true;
            _isSuccess = false;
            _isBusy = false;
            RaiseBurnState();
        });
    }

    private void RaiseBurnState()
    {
        OnPropertyChanged(nameof(IsBusy));
        OnPropertyChanged(nameof(IsComplete));
        OnPropertyChanged(nameof(IsSuccess));
        OnPropertyChanged(nameof(ResultMessage));
        OnPropertyChanged(nameof(HasError));
        OnPropertyChanged(nameof(Error));
        OnPropertyChanged(nameof(ShowProgress));
        OnPropertyChanged(nameof(ShowResult));
        OnPropertyChanged(nameof(ShowList));
        OnPropertyChanged(nameof(ProgressText));
        OnPropertyChanged(nameof(ProgressPercent));
        OnPropertyChanged(nameof(ProgressPhase));
        OnPropertyChanged(nameof(ProgressCurrentFile));
        OnPropertyChanged(nameof(ProgressCompletedFiles));
        OnPropertyChanged(nameof(ProgressTotalFiles));
        OnPropertyChanged(nameof(CanBurn));
        BurnCommand.RefreshCanExecute();
        CancelBurnCommand.RefreshCanExecute();
        ResetCommand.RefreshCanExecute();
        SelectAllCommand.RefreshCanExecute();
        DeselectAllCommand.RefreshCanExecute();
    }

    private string? GetAudioFilePath(string itemId)
    {
        var item = _trackSource.Items.FirstOrDefault(i => i.Id == itemId);
        return item is { HasAudioFile: true } ? item.AudioFilePath : null;
    }

    // ─── Tracks ──────────────────────────────────────────────────────────────

    private void RefreshTracks()
    {
        OnUi(() =>
        {
            var selected = new HashSet<string>(_selectedIds);
            Tracks.Clear();
            var audioItems = _trackSource.Items
                .Where(i => i.HasAudioFile && i.Status == ItemStatus.Complete)
                .OrderByDescending(i => i.AddedUtc);

            foreach (var item in audioItems)
            {
                var fileSize = 0L;
                try
                {
                    fileSize = new FileInfo(item.AudioFilePath!).Length;
                }
                catch
                {
                    // File vanished — keep the row but let the burn skip it.
                }

                Tracks.Add(new BurnTrackItem(
                    item.Id,
                    item.Title,
                    item.DurationFormatted,
                    fileSize,
                    selected.Contains(item.Id)));

            }

            // Drop selected ids whose items no longer exist or no longer qualify.
            var currentIds = new HashSet<string>(Tracks.Select(t => t.Id), StringComparer.Ordinal);
            _selectedIds.RemoveWhere(id => !currentIds.Contains(id));

            OnPropertyChanged(nameof(Tracks));
            OnPropertyChanged(nameof(HasTracks));
            OnPropertyChanged(nameof(TotalCount));
            OnPropertyChanged(nameof(SelectedCount));
            OnPropertyChanged(nameof(TotalSelectedBytes));
            OnPropertyChanged(nameof(TotalSelectedSizeDisplay));
            OnPropertyChanged(nameof(CanBurn));
            SelectAllCommand.RefreshCanExecute();
            DeselectAllCommand.RefreshCanExecute();
            BurnCommand.RefreshCanExecute();
        });
    }

    private void OnItemsCollectionChanged(object? sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e)
    {
        RefreshTracks();
    }

    private void OnLibraryPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(IBurnTrackSource.IsRootSet))
        {
            RefreshTracks();
        }
    }

    // ─── Confirm ─────────────────────────────────────────────────────────────

    private async Task<bool> ConfirmBurnAsync()
    {
#if WINDOWS
        var dialog = new ContentDialog
        {
            Title = "Bränna CD?",
            Content = new StackPanel
            {
                Spacing = 10,
                Children =
                {
                    new TextBlock
                    {
                        Text = $"Du bräner {_selectedIds.Count} låt{(_selectedIds.Count == 1 ? "" : "s")} ({TotalSelectedSizeDisplay}) på {SelectedDriveName}.",
                        FontSize = 13,
                        FontWeight = FontWeights.SemiBold,
                        TextWrapping = TextWrapping.Wrap
                    },
                    new TextBlock
                    {
                        Text = "Lägger in en tom CD i upptagaren och trycker på »Bränn«. Låt inte CD:n upphettas eller rör den under brännningen.",
                        FontSize = 12,
                        Foreground = new SolidColorBrush(Colors.Gray),
                        TextWrapping = TextWrapping.Wrap
                    },
                    new TextBlock
                    {
                        Text = "Bränns som en audio-CD (Red Book) som spelar i vilken CD-spelare som helst. Låtarna konverteras till 44,1 kHz / 16-bit stereo PCM.",
                        FontSize = 11,
                        Foreground = new SolidColorBrush(Colors.Gray),
                        TextWrapping = TextWrapping.Wrap
                    }
                }
            },
            PrimaryButtonText = "Bränn",
            CloseButtonText = "Avbryt"
        };
        dialog.XamlRoot = (App.MainWindowInstance?.Content as UIElement)?.XamlRoot;
        return (await dialog.ShowAsync()) == ContentDialogResult.Primary;
#else
        return true;
#endif
    }

    // ─── Helpers ─────────────────────────────────────────────────────────────

    /// <summary>
    /// Pluggable UI-posting hook, the same pattern as <c>LibraryItem.PostToUi</c>:
    /// unit tests set it to run the update inline so observable state is
    /// deterministic. The app leaves it null; the dispatcher logic below then
    /// applies (the VM compiles into the test project, which has no Uno App).
    /// </summary>
    public static Action<Action>? UiPoster;

    // Marshals observable-state updates to the UI thread. A missing dispatcher
    // is a programming error: the update is DROPPED (logged, and asserted in
    // debug builds) instead of being run inline - inline execution would raise
    // PropertyChanged off the UI thread, the documented 0xC000027B stowed-
    // exception recipe (#35, #42). Since #40 the burn VM only runs after the
    // window exists, so this path should be unreachable.
    private static void OnUi(Action action)
    {
        if (UiPoster is { } poster)
        {
            poster(action);
            return;
        }

#if WINDOWS
        if (App.MainWindowInstance?.DispatcherQueue is { } queue)
        {
            if (queue.HasThreadAccess)
            {
                action();
            }
            else if (!queue.TryEnqueue(() => action()))
            {
                Log.For(typeof(CdBurnViewModel)).LogWarning("Dispatcher queue unavailable; UI update dropped");
            }
        }
        else
        {
            Debug.Assert(false, "OnUi invoked with no dispatcher - UI update dropped");
            Log.For(typeof(CdBurnViewModel)).LogError("OnUi invoked with no dispatcher; UI update dropped");
        }
#else
        Log.For(typeof(CdBurnViewModel)).LogError("OnUi invoked without a UI poster; update dropped");
#endif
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
