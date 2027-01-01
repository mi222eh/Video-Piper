using System;
using global::Avalonia;
using global::Avalonia.Controls;
using global::Avalonia.Controls.Primitives;
using global::Avalonia.Input;
using global::Avalonia.Interactivity;
using global::Avalonia.Layout;
using global::Avalonia.Media;
using global::Avalonia.Threading;
using LibVLCSharp.Shared;
using LibVLCSharp.Avalonia;

namespace VideoPiper.Avalonia.Controls;

/// <summary>
/// A reusable video player control wrapping LibVLCSharp.Avalonia's VideoView.
/// Provides play/pause/stop/seek/volume controls and state management.
/// </summary>
public class LibVlcPlayer : Grid, IDisposable
{
    private readonly LibVLC? _libVlc;
    private readonly MediaPlayer? _mediaPlayer;
    private readonly VideoView _videoView;

    // UI elements
    private Button _playPauseButton = null!;
    private TextBlock _playPauseGlyph = null!;
    private Slider _seekSlider = null!;
    private TextBlock _seekPositionText = null!;
    private TextBlock _seekDurationText = null!;
    private Button _stopButton = null!;
    private Slider _volumeSlider = null!;
    private TextBlock _statusText = null!;

    // State
    private bool _isPlaying;
    private bool _isMediaLoaded;
    private bool _sliderDragged;
    private string? _currentSource;

    public LibVlcPlayer()
    {
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Star });    // Video area
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });    // Transport bar

        // ── Video surface ──────────────────────────────────────────────
        _videoView = new VideoView
        {
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch,
        };
        try
        {
            _libVlc = new LibVLC();
            _mediaPlayer = new MediaPlayer(_libVlc);
            _videoView.MediaPlayer = _mediaPlayer;
        }
        catch (Exception)
        {
            // Headless sessions or machines without the native libVLC DLL:
            // keep the control inert instead of throwing at construction.
            _libVlc = null;
            _mediaPlayer = null;
        }
        // VideoView (NativeControlHost) has no Background of its own — wrap it.
        var videoSurface = new Border
        {
            Background = Brushes.Black,
            Child = _videoView,
        };
        Children.Add(videoSurface);
        Grid.SetRow(videoSurface, 0);

        // Status overlay (error/loading messages)
        _statusText = new TextBlock
        {
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            FontSize = 14,
            Foreground = Brushes.White,
            IsVisible = false,
        };
        Children.Add(_statusText);
        Grid.SetRow(_statusText, 0);

        // ── Transport bar ──────────────────────────────────────────────
        var transportBar = new Grid
        {
            Background = new SolidColorBrush(Color.Parse("#1A1A2E")),
            Margin = new Thickness(12, 8),
            ColumnSpacing = 12,
        };
        transportBar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });   // Play/Pause + Stop
        transportBar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Star });   // Seek
        transportBar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });   // Volume

        // Play/Pause button
        _playPauseGlyph = new TextBlock
        {
            Text = "▶",
            FontSize = 18,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        _playPauseButton = new Button
        {
            Content = _playPauseGlyph,
            Width = 40,
            Height = 40,
            CornerRadius = new CornerRadius(20),
            Background = new SolidColorBrush(Color.Parse("#E94560")),
            BorderThickness = new Thickness(0),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        _playPauseButton.Click += OnPlayPauseClick;

        // Stop button
        _stopButton = new Button
        {
            Content = new TextBlock { Text = "■", FontSize = 14, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
            Width = 32,
            Height = 32,
            CornerRadius = new CornerRadius(16),
            Background = new SolidColorBrush(Color.Parse("#333355")),
            BorderThickness = new Thickness(0),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            IsVisible = false,
        };
        _stopButton.Click += OnStopClick;

        var transportLeft = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            VerticalAlignment = VerticalAlignment.Center,
        };
        transportLeft.Children.Add(_playPauseButton);
        transportLeft.Children.Add(_stopButton);
        transportBar.Children.Add(transportLeft);
        Grid.SetColumn(transportLeft, 0);

        // Seek cluster
        _seekPositionText = new TextBlock
        {
            Text = "0:00",
            FontSize = 11,
            Foreground = Brushes.Gray,
            VerticalAlignment = VerticalAlignment.Center,
            MinWidth = 40,
        };
        _seekDurationText = new TextBlock
        {
            Text = "--:--",
            FontSize = 11,
            Foreground = Brushes.Gray,
            VerticalAlignment = VerticalAlignment.Center,
            MinWidth = 40,
            HorizontalAlignment = HorizontalAlignment.Right,
        };

        _seekSlider = new Slider
        {
            Minimum = 0,
            Maximum = 100,
            Value = 0,
            VerticalAlignment = VerticalAlignment.Center,
            SmallChange = 5,
            LargeChange = 30,
        };
        _seekSlider.PointerPressed += (_, _) => _sliderDragged = true;
        _seekSlider.PointerReleased += OnSeekReleased;

        var seekCluster = new Grid
        {
            ColumnSpacing = 8,
            VerticalAlignment = VerticalAlignment.Center,
        };
        seekCluster.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        seekCluster.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Star });
        seekCluster.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        seekCluster.Children.Add(_seekPositionText);
        Grid.SetColumn(_seekPositionText, 0);
        seekCluster.Children.Add(_seekSlider);
        Grid.SetColumn(_seekSlider, 1);
        seekCluster.Children.Add(_seekDurationText);
        Grid.SetColumn(_seekDurationText, 2);

        transportBar.Children.Add(seekCluster);
        Grid.SetColumn(seekCluster, 1);

        // Volume
        _volumeSlider = new Slider
        {
            Minimum = 0,
            Maximum = 100,
            Value = 100,
            Width = 80,
            VerticalAlignment = VerticalAlignment.Center,
        };
        _volumeSlider.ValueChanged += OnVolumeChanged;
        transportBar.Children.Add(_volumeSlider);
        Grid.SetColumn(_volumeSlider, 2);

        Children.Add(transportBar);
        Grid.SetRow(transportBar, 1);

        // ── Wire up MediaPlayer events ────────────────────────────────
        _mediaPlayer?.Playing += (_, _) => Dispatcher.UIThread.Post(() =>
        {
            _isPlaying = true;
            UpdatePlayPauseGlyph();
            _stopButton.IsVisible = true;
        });

        _mediaPlayer?.Paused += (_, _) => Dispatcher.UIThread.Post(() =>
        {
            _isPlaying = false;
            UpdatePlayPauseGlyph();
        });

        _mediaPlayer?.Stopped += (_, _) => Dispatcher.UIThread.Post(() =>
        {
            _isPlaying = false;
            _isMediaLoaded = false;
            UpdatePlayPauseGlyph();
            _stopButton.IsVisible = false;
            _seekSlider.Value = 0;
            _seekPositionText.Text = "0:00";
            _seekDurationText.Text = "--:--";
        });

        _mediaPlayer?.EndReached += (_, _) => Dispatcher.UIThread.Post(() =>
        {
            _isPlaying = false;
            _isMediaLoaded = false;
            UpdatePlayPauseGlyph();
            _stopButton.IsVisible = false;
            _seekSlider.Value = 0;
        });

        _mediaPlayer?.EncounteredError += (_, _) => Dispatcher.UIThread.Post(() =>
        {
            ShowStatus("Fel: kunde inte spela upp media");
        });

        _mediaPlayer?.LengthChanged += (_, _) => Dispatcher.UIThread.Post(UpdateDuration);
        _mediaPlayer?.PositionChanged += (_, _) => Dispatcher.UIThread.Post(UpdateSeekPosition);

        // Initial state
        UpdatePlayPauseGlyph();
    }

    /// <summary>Load a media source (file path or URL) and optionally auto-play.</summary>
    public void Load(string source, bool autoPlay = false)
    {
        if (_mediaPlayer is null)
        {
            ShowStatus("Video (LibVLC) ej tillgängligt");
            return;
        }

        if (string.IsNullOrEmpty(source))
        {
            Stop();
            return;
        }

        try
        {
            _mediaPlayer!.Stop();

            var uri = source.StartsWith("http", StringComparison.OrdinalIgnoreCase)
                ? new Uri(source)
                : new Uri(source);

            var media = new Media(_libVlc, uri);
            _mediaPlayer!.Media = media;
            _currentSource = source;
            _isMediaLoaded = true;
            HideStatus();

            if (autoPlay)
            {
                _mediaPlayer.Play();
            }
        }
        catch (Exception ex)
        {
            ShowStatus($"Fel: {ex.Message}");
        }
    }

    /// <summary>Play the loaded media.</summary>
    public void Play()
    {
        if (_isMediaLoaded)
            _mediaPlayer?.Play();
    }

    /// <summary>Pause playback.</summary>
    public void Pause()
    {
        if (_isMediaLoaded && _isPlaying)
            _mediaPlayer?.Pause();
    }

    /// <summary>Stop playback and reset.</summary>
    public void Stop()
    {
        _mediaPlayer?.Stop();
        _currentSource = null;
        _isMediaLoaded = false;
    }

    /// <summary>Set volume (0-100).</summary>
    public void SetVolume(int volume)
    {
        _volumeSlider.Value = Math.Clamp(volume, 0, 100);
        _mediaPlayer?.Volume = (int)_volumeSlider.Value;
    }

    /// <summary>Whether the player is currently playing.</summary>
    public bool IsPlaying => _isPlaying;

    /// <summary>Whether a media source is loaded.</summary>
    public new bool IsLoaded => _isMediaLoaded;

    private void OnPlayPauseClick(object? sender, RoutedEventArgs e)
    {
        if (_isPlaying)
            _mediaPlayer.Pause();
        else if (_isMediaLoaded)
            _mediaPlayer.Play();
    }

    private void OnStopClick(object? sender, RoutedEventArgs e)
    {
        Stop();
    }

    private void OnSeekReleased(object? sender, PointerReleasedEventArgs e)
    {
        _sliderDragged = false;
        if (_isMediaLoaded && _mediaPlayer is { Length: > 0 })
        {
            _mediaPlayer!.Time = (long)(_seekSlider.Value / 100.0 * _mediaPlayer.Length);
        }
    }

    private void OnVolumeChanged(object? sender, RangeBaseValueChangedEventArgs e)
    {
        if (_mediaPlayer != null)
            _mediaPlayer.Volume = (int)e.NewValue;
    }

    private void UpdatePlayPauseGlyph()
    {
        _playPauseGlyph.Text = _isPlaying ? "⏸" : "▶";
    }

    private void UpdateDuration()
    {
        if (_mediaPlayer is { Length: > 0 })
        {
            _seekSlider.Maximum = 100;
            _seekDurationText.Text = FormatTime(_mediaPlayer.Length);
        }
    }

    private void UpdateSeekPosition()
    {
        if (_isMediaLoaded && _mediaPlayer is { Length: > 0 } && !_sliderDragged)
        {
            var pct = _mediaPlayer.Position * 100.0;
            _seekSlider.Value = pct;
            _seekPositionText.Text = FormatTime(_mediaPlayer.Time);
        }
    }

    private void ShowStatus(string message)
    {
        _statusText.Text = message;
        _statusText.IsVisible = true;
    }

    private void HideStatus()
    {
        _statusText.IsVisible = false;
    }

    private static string FormatTime(long milliseconds)
    {
        var ts = TimeSpan.FromMilliseconds(milliseconds);
        return ts.TotalHours >= 1
            ? ts.ToString(@"h\:mm\:ss")
            : ts.ToString(@"m\:ss");
    }

    public void Dispose()
    {
        _mediaPlayer?.Dispose();
        _libVlc?.Dispose();
    }
}