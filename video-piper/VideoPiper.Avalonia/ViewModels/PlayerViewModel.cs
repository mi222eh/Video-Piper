using System;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using System.Windows.Input;
using Avalonia.Threading;
using VideoPiper.Avalonia.Controls;
using VideoPiper.Models;
using VideoPiper.ViewModels;

namespace VideoPiper.Avalonia.ViewModels;

/// <summary>
/// ViewModel for the player dock. Manages playback state, transport commands,
/// and coordinates with the LibVlcPlayer control.
/// </summary>
public sealed class PlayerViewModel : INotifyPropertyChanged, IDisposable
{
    private LibVlcPlayer? _player;
    private string? _title;
    private string? _subtitle;
    private string? _sourceUri;
    private bool _isPlaying;
    private bool _isPlayerVisible;
    private int _volume = 100;
    private bool _isMuted;
    private MediaKind _currentKind = MediaKind.Video;
    private string? _sourceLabel;

    public PlayerViewModel()
    {
        PlayPauseCommand = new RelayCommand(OnPlayPause);
        StopCommand = new RelayCommand(OnStop);
        CloseCommand = new RelayCommand(OnClose);
        SetVolumeCommand = new ParameterizedRelayCommand(OnSetVolume);
    }

    /// <summary>Attach the underlying player control (called by the view).</summary>
    public void AttachPlayer(LibVlcPlayer player)
    {
        _player = player;
        _player.SetVolume(_volume);
    }

    // ── Observable properties ───────────────────────────────────────────

    public string? Title
    {
        get => _title;
        set { if (Set(ref _title, value)) OnPropertyChanged(nameof(HasTitle)); }
    }

    public string? Subtitle
    {
        get => _subtitle;
        set { if (Set(ref _subtitle, value)) OnPropertyChanged(nameof(HasSubtitle)); }
    }

    public string? SourceUri
    {
        get => _sourceUri;
        set { if (Set(ref _sourceUri, value)) OnPropertyChanged(nameof(HasSource)); }
    }

    public bool IsPlaying
    {
        get => _isPlaying;
        set { if (Set(ref _isPlaying, value)) OnPropertyChanged(nameof(PlayPauseGlyph)); }
    }

    public bool IsPlayerVisible
    {
        get => _isPlayerVisible;
        set => Set(ref _isPlayerVisible, value);
    }

    public int Volume
    {
        get => _volume;
        set
        {
            if (Set(ref _volume, value))
            {
                _player?.SetVolume(_volume);
                OnPropertyChanged(nameof(VolumeGlyph));
            }
        }
    }

    public bool IsMuted
    {
        get => _isMuted;
        set
        {
            if (Set(ref _isMuted, value))
            {
                OnPropertyChanged(nameof(VolumeGlyph));
            }
        }
    }

    public MediaKind CurrentKind
    {
        get => _currentKind;
        set => Set(ref _currentKind, value);
    }

    public string? SourceLabel
    {
        get => _sourceLabel;
        set => Set(ref _sourceLabel, value);
    }

    // ── Computed properties ─────────────────────────────────────────────

    public bool HasTitle => !string.IsNullOrEmpty(_title);
    public bool HasSubtitle => !string.IsNullOrEmpty(_subtitle);
    public bool HasSource => !string.IsNullOrEmpty(_sourceUri);
    public string PlayPauseGlyph => _isPlaying ? "⏸" : "▶";
    public string VolumeGlyph => _isMuted ? "🔇" : _volume > 50 ? "🔊" : _volume > 0 ? "🔉" : "🔇";

    // ── Commands ────────────────────────────────────────────────────────

    public ICommand PlayPauseCommand { get; }
    public ICommand StopCommand { get; }
    public ICommand CloseCommand { get; }
    public ICommand SetVolumeCommand { get; }

    private void OnPlayPause()
    {
        if (_player == null) return;

        if (_player.IsPlaying)
            _player.Pause();
        else if (_player.IsLoaded)
            _player.Play();

        IsPlaying = _player.IsPlaying;
    }

    private void OnStop()
    {
        _player?.Stop();
        IsPlaying = false;
    }

    private void OnClose()
    {
        _player?.Stop();
        IsPlayerVisible = false;
        Title = null;
        Subtitle = null;
        SourceUri = null;
        IsPlaying = false;
    }

    private Task OnSetVolume(object? parameter)
    {
        if (parameter is int vol)
            Volume = vol;
        return Task.CompletedTask;
    }

    // ── Public methods ──────────────────────────────────────────────────

    /// <summary>Load and optionally play a media source.</summary>
    public void LoadAndPlay(string sourceUri, string? title = null, string? subtitle = null,
                            MediaKind kind = MediaKind.Video, string? sourceLabel = null,
                            bool autoPlay = true)
    {
        SourceUri = sourceUri;
        Title = title;
        Subtitle = subtitle;
        CurrentKind = kind;
        SourceLabel = sourceLabel;
        IsPlayerVisible = true;

        if (_player != null)
        {
            _player.Load(sourceUri, autoPlay);
            IsPlaying = autoPlay;
        }
    }

    /// <summary>Called by the view when the player's state changes.</summary>
    public void OnPlayerStateChanged(bool isPlaying)
    {
        IsPlaying = isPlaying;
    }

    // ── INotifyPropertyChanged ─────────────────────────────────────────

    public event PropertyChangedEventHandler? PropertyChanged;

    private bool Set<T>(ref T field, T value, [CallerMemberName] string? propertyName = null)
    {
        if (Equals(field, value)) return false;
        field = value;
        OnPropertyChanged(propertyName);
        return true;
    }

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }

    public void Dispose()
    {
        _player?.Dispose();
    }
}