using System;
using System.ComponentModel;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Microsoft.Extensions.DependencyInjection;
using VideoPiper.Avalonia.ViewModels;
using VideoPiper.Avalonia.Views;
using VideoPiper.Models;
using VideoPiper.Services;

namespace VideoPiper.Avalonia;

/// <summary>
/// App shell: nav rail (Bibliotek / Bränn CD / Inställningar) beside the content host.
/// Code-built like the WinUI MainPage — the library view itself lives in
/// <see cref="LibraryView"/>; this window owns mode switching, the tool pill, the
/// theme toggle, playback wiring and the library's startup initialization.
/// </summary>
public class MainWindow : Window
{
    private readonly LibraryViewModel _library;
    private readonly ShellViewModel _shell;
    private readonly PlayerViewModel _player;
    private readonly ContentControl _content = new();
    private LibraryView? _libraryView;
    private TextBlock _toolStatus = null!;

    /// <summary>Headless test sessions set this to skip tool downloads and library IO.</summary>
    private const string HeadlessEnvVar = "VP_AVALONIA_HEADLESS";

    public MainWindow()
    {
        _library = App.EnsureServices().GetRequiredService<LibraryViewModel>();
        _shell = App.EnsureServices().GetRequiredService<ShellViewModel>();
        _player = App.EnsureServices().GetRequiredService<PlayerViewModel>();

        Title = "Video Piper";
        Width = 1060;
        Height = 740;
        Background = BrushFromResource("VpBgBrush", Color.Parse("#0B0D12"));

        var rail = BuildRail();
        _content.HorizontalAlignment = HorizontalAlignment.Stretch;
        _content.VerticalAlignment = VerticalAlignment.Stretch;

        var root = new Grid { ColumnDefinitions = new ColumnDefinitions("210,*") };
        root.Children.Add(rail);
        Grid.SetColumn(rail, 0);
        root.Children.Add(_content);
        Grid.SetColumn(_content, 1);
        Content = root;

        _shell.PropertyChanged += OnShellPropertyChanged;
        _library.PropertyChanged += OnLibraryPropertyChanged;
        _library.PlaybackRequested += OnPlaybackRequested;

        SyncContent();

        if (Environment.GetEnvironmentVariable(HeadlessEnvVar) != "1")
        {
            ShellViewModel.PostToUi = action => Dispatcher.UIThread.Post(action);
            _ = _shell.InitializeToolsAsync(App.EnsureServices().GetRequiredService<ISystemService>());
            _ = InitializeLibraryAsync();
        }
    }

    private async Task InitializeLibraryAsync()
    {
        try
        {
            await _library.InitializeAsync();
        }
        catch (Exception ex)
        {
            _shell.ToolStatus = "Kunde inte läsa biblioteket: " + ex.Message;
        }
    }

    // ── Nav rail ────────────────────────────────────────────────────────

    private Control BuildRail()
    {
        var panel = new StackPanel
        {
            Orientation = Orientation.Vertical,
            Spacing = 4,
            Margin = new Thickness(12, 16, 12, 12),
            Background = BrushFromResource("VpSurfaceBrush", Color.Parse("#14171F")),
        };

        panel.Children.Add(new TextBlock
        {
            Text = "Video Piper",
            FontSize = 18,
            FontWeight = FontWeight.SemiBold,
            Foreground = BrushFromResource("VpTextBrush", Brushes.White),
            Margin = new Thickness(4, 0, 4, 12),
        });

        panel.Children.Add(NavButton("Bibliotek", () => _shell.SetMode(ShellMode.Library), () => _shell.IsLibrary));
        panel.Children.Add(NavButton("Bränn CD", () => _shell.SetMode(ShellMode.Burn), () => _shell.IsBurn));
        panel.Children.Add(NavButton("Inställningar", () => _shell.SetMode(_shell.Mode), () => _shell.SettingsOpen));

        var spacer = new Border { Height = 1 };
        panel.Children.Add(spacer);

        _toolStatus = new TextBlock
        {
            Text = _shell.ToolStatus ?? "Hämtar verktyg...",
            FontSize = 11,
            Foreground = BrushFromResource("VpTextSecondaryBrush", Brushes.Gray),
            Margin = new Thickness(4, 8, 4, 0),
            TextWrapping = TextWrapping.Wrap,
        };
        panel.Children.Add(_toolStatus);
        _shell.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ShellViewModel.ToolStatus))
            {
                _toolStatus.Text = _shell.ToolStatus ?? "Hämtar verktyg...";
            }
        };

        var themeButton = new Button
        {
            Content = "Växla tema",
            Margin = new Thickness(0, 12, 0, 0),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Command = _shell.ToggleThemeCommand,
        };
        panel.Children.Add(themeButton);

        return new Border
        {
            Child = panel,
            BorderBrush = BrushFromResource("VpSurfaceStrokeBrush", Brushes.Transparent),
            BorderThickness = new Thickness(0, 0, 1, 0),
        };
    }

    private Button NavButton(string label, Action onClick, Func<bool> isActive)
    {
        var button = new Button
        {
            Content = label,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Left,
            Padding = new Thickness(10, 8),
        };
        button.Click += (_, _) => onClick();
        SyncNavActive(button, isActive);
        _shell.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(ShellViewModel.IsLibrary) or nameof(ShellViewModel.IsBurn) or nameof(ShellViewModel.SettingsOpen))
            {
                SyncNavActive(button, isActive);
            }
        };
        return button;
    }

    private static void SyncNavActive(Button button, Func<bool> isActive)
    {
        button.FontWeight = FontWeight.SemiBold;
        button.Background = isActive()
            ? BrushFromResource("VpAccentBgBrush", Brushes.Transparent)
            : Brushes.Transparent;
    }

    // ── Content switching ───────────────────────────────────────────────

    private void OnShellPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(ShellViewModel.IsLibrary) or nameof(ShellViewModel.IsBurn) or nameof(ShellViewModel.SettingsOpen))
        {
            SyncContent();
        }
    }

    private void SyncContent()
    {
        if (_shell.SettingsOpen)
        {
            _content.Content = BuildSettingsPlaceholder();
        }
        else if (_shell.IsLibrary)
        {
            _libraryView ??= new LibraryView(_library, _player);
            _content.Content = _libraryView;
        }
        else
        {
            _content.Content = BuildBurnPlaceholder();
        }
    }

    private Control BuildSettingsPlaceholder()
    {
        return new StackPanel
        {
            Orientation = Orientation.Vertical,
            Spacing = 8,
            Margin = new Thickness(24),
            Children =
            {
                new TextBlock { Text = "Inställningar", FontSize = 20, FontWeight = FontWeight.SemiBold },
                new TextBlock { Text = "Inställningssidan portas till Avalonia. Verktyg: " + (_shell.ToolStatus ?? "okänt"), TextWrapping = TextWrapping.Wrap },
            },
        };
    }

    private Control BuildBurnPlaceholder()
    {
        return new StackPanel
        {
            Orientation = Orientation.Vertical,
            Spacing = 8,
            Margin = new Thickness(24),
            Children =
            {
                new TextBlock { Text = "Bränn CD", FontSize = 20, FontWeight = FontWeight.SemiBold },
                new TextBlock { Text = "CD-brännaren portas till Avalonia i en senare etapp." },
            },
        };
    }

    // ── Playback + queue mirroring ──────────────────────────────────────

    private void OnPlaybackRequested()
    {
        Dispatcher.UIThread.Post(() =>
        {
            var source = _library.PlayerSourceUri;
            if (string.IsNullOrEmpty(source))
            {
                return;
            }

            _player.LoadAndPlay(
                source,
                _library.PlayerTitle,
                _library.PlayerSubtitle,
                _library.PlayerKind,
                _library.PlayerSourceLabel,
                autoPlay: true);
        });
    }

    private void OnLibraryPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(LibraryViewModel.QueueEntries) or nameof(LibraryViewModel.IsQueueActive) or nameof(LibraryViewModel.QueuePanelOpen))
        {
            var active = _library.QueueEntries.Count(q => q.Status is ItemStatus.Queued or ItemStatus.Downloading);
            _shell.QueueState = new QueueState(
                Visible: _library.QueueEntries.Count > 0,
                Open: _library.QueuePanelOpen,
                Count: active);
        }
    }

    private static IBrush BrushFromResource(string key, Color fallback)
    {
        if (Application.Current?.Resources.TryGetResource(key, null, out var value) == true && value is Brush brush)
        {
            return brush;
        }

        return new SolidColorBrush(fallback);
    }

    private static IBrush BrushFromResource(string key, IBrush fallback)
    {
        if (Application.Current?.Resources.TryGetResource(key, null, out var value) == true && value is Brush brush)
        {
            return brush;
        }

        return fallback;
    }
}