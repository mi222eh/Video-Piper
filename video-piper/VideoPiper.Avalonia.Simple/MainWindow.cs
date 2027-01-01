using System;
using System.Windows.Input;
using global::Avalonia;
using global::Avalonia.Controls;
using global::Avalonia.Controls.Primitives;
using global::Avalonia.Input;
using global::Avalonia.Layout;
using global::Avalonia.Media;
using global::Avalonia.Threading;
using Microsoft.Extensions.DependencyInjection;
using VideoPiper.Avalonia.Simple.ViewModels;
using VideoPiper.Models;
using VideoPiper.Services;
using VideoPiper.ViewModels;

namespace VideoPiper.Avalonia.Simple;

/// <summary>
/// The simple app's main window: a compact one-off downloader (paste a link, choose ljud
/// or video, download) plus its own settings view (gear button).
/// </summary>
public class MainWindow : Window
{
    private readonly MainViewModel _vm;
    private readonly SettingsViewModel _settingsVm;
    private bool _settingsOpen;
    private int _settingsSection;
    private Panel? _downloadView;
    private Panel? _settingsView;

    public MainWindow()
    {
        _vm = App.Services.GetRequiredService<MainViewModel>();
        _settingsVm = App.Services.GetRequiredService<SettingsViewModel>();

        Title = "Video Piper Enkel";
        Width = 820;
        Height = 560;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Background = new SolidColorBrush(Color.Parse("#0B0D12"));

        // Ctrl+I opens settings
        var settingsKeyBinding = new KeyBinding
        {
            Gesture = new KeyGesture(Key.I, KeyModifiers.Control),
            Command = new RelayCommand(() => { ToggleSettings(); return System.Threading.Tasks.Task.CompletedTask; })
        };
        KeyBindings.Add(settingsKeyBinding);

        Content = new Grid
        {
            Children = { BuildDownloadView(), BuildSettingsView() }
        };

        SyncViews();

        // Eager init
        _ = _vm.InitializeAsync();
        _ = _settingsVm.CheckAppAsync(interactive: false);
    }

    private void ToggleSettings()
    {
        _settingsOpen = !_settingsOpen;
        SyncViews();
    }

    private void SyncViews()
    {
        if (_downloadView != null)
            _downloadView.IsVisible = !_settingsOpen;
        if (_settingsView != null)
            _settingsView.IsVisible = _settingsOpen;
    }

    // ─── Download View ──────────────────────────────────────────────────────

    private Grid BuildDownloadView()
    {
        var content = new Grid
        {
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, 16, 0, 20),
            RowSpacing = 10,
            RowDefinitions =
            {
                new RowDefinition { Height = GridLength.Auto }, // Missing Tools
                new RowDefinition { Height = GridLength.Auto }, // Link field
                new RowDefinition { Height = GridLength.Auto }, // Save path
                new RowDefinition { Height = GridLength.Auto }, // ljud/video choice
                new RowDefinition { Height = GridLength.Auto }, // Status/progress
                new RowDefinition { Height = GridLength.Auto }, // Action row
            }
        };

        content.Children.Add(BuildMissingToolsCard().WithRow(0));
        content.Children.Add(BuildLinkField().WithRow(1));
        content.Children.Add(BuildSavePathField().WithRow(2));
        content.Children.Add(BuildSimpleFormatToggle().WithRow(3));
        content.Children.Add(BuildStatusSlot().WithRow(4));
        content.Children.Add(BuildActionRow().WithRow(5));

        var scroll = new ScrollViewer
        {
            Content = content,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
        };

        var gearRow = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 0, 0, 8)
        };
        var gearBtn = new Button
        {
            Content = "Inställningar",
            Padding = new Thickness(8, 4, 8, 4),
            Command = new RelayCommand(() => { ToggleSettings(); return System.Threading.Tasks.Task.CompletedTask; })
        };
        gearRow.Children.Add(gearBtn);

        var result = new Grid
        {
            RowDefinitions =
            {
                new RowDefinition { Height = GridLength.Auto },
                new RowDefinition { Height = GridLength.Star }
            },
            Margin = new Thickness(20, 8, 20, 14)
        };
        result.Children.Add(gearRow.WithRow(0));
        result.Children.Add(scroll.WithRow(1));

        _downloadView = result;
        return result;
    }

    // ─── Settings View ──────────────────────────────────────────────────────

    private Grid BuildSettingsView()
    {
        var header = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 12,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 0, 8)
        };

        var backBtn = new Button
        {
            Content = "Tillbaka",
            Padding = new Thickness(8, 4, 8, 4),
            Command = new RelayCommand(() => { ToggleSettings(); return System.Threading.Tasks.Task.CompletedTask; })
        };
        header.Children.Add(backBtn);

        var titleText = new TextBlock
        {
            Text = "Inställningar",
            FontSize = 20,
            FontWeight = FontWeight.SemiBold,
            VerticalAlignment = VerticalAlignment.Center
        };
        header.Children.Add(titleText);

        // Settings content - simplified for proof of concept
        var content = new StackPanel
        {
            Spacing = 12,
            Width = 520,
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 0, 0, 16)
        };

        // Utseende & Video section
        content.Children.Add(BuildSettingsCard("Utseende & Video", BuildAppearanceRows()));

        // Verktyg section
        content.Children.Add(BuildSettingsCard("Verktyg", BuildToolRows()));

        // Om section
        content.Children.Add(BuildSettingsCard("Om", BuildAboutContent()));

        var scroll = new ScrollViewer
        {
            Content = content,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
        };

        var result = new Grid
        {
            RowDefinitions =
            {
                new RowDefinition { Height = GridLength.Auto }, // Header
                new RowDefinition { Height = GridLength.Star }  // Scroll content
            },
            Margin = new Thickness(16, 8, 16, 16)
        };
        result.Children.Add(header.WithRow(0));
        result.Children.Add(scroll.WithRow(1));

        _settingsView = result;
        result.IsVisible = false; // Initially hidden
        return result;
    }

    // ─── Card Builders ──────────────────────────────────────────────────────

    private Border BuildSettingsCard(string title, Control content)
    {
        var stack = new StackPanel { Spacing = 8 };

        if (!string.IsNullOrEmpty(title))
        {
            var titleText = new TextBlock
            {
                Text = title,
                FontSize = 16,
                FontWeight = FontWeight.SemiBold,
                Margin = new Thickness(0, 0, 0, 8)
            };
            stack.Children.Add(titleText);
        }

        // Add the content directly without re-parenting children
        stack.Children.Add(content);

        return new Border
        {
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(16, 12, 16, 12),
            Background = GetBrush("VpSurfaceBrush"),
            BorderBrush = GetBrush("VpSurfaceStrokeBrush"),
            BorderThickness = new Thickness(1),
            Child = stack
        };
    }

    private StackPanel BuildAppearanceRows()
    {
        var panel = new StackPanel { Spacing = 4 };

        // Theme toggle
        var themeRow = new Grid
        {
            MinHeight = 48,
            Margin = new Thickness(0, 6, 0, 6),
            ColumnDefinitions =
            {
                new ColumnDefinition { Width = GridLength.Star },
                new ColumnDefinition { Width = GridLength.Auto }
            },
            ColumnSpacing = 12
        };

        var themeStack = new StackPanel
        {
            Spacing = 2,
            VerticalAlignment = VerticalAlignment.Center
        };
        themeStack.Children.Add(new TextBlock { Text = "Mörkt läge", FontSize = 14, FontWeight = FontWeight.SemiBold });
        themeStack.Children.Add(new TextBlock { Text = "Växlar mellan ljust och mörkt tema.", FontSize = 12, Foreground = GetBrush("VpTextSecondaryBrush") });

        themeRow.Children.Add(themeStack.WithColumn(0));

        var themeToggle = new CheckBox
        {
            IsChecked = _settingsVm.IsDark,
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Right
        };
        themeToggle.IsCheckedChanged += (s, e) =>
        {
            if (themeToggle.IsChecked.HasValue)
            {
                _settingsVm.IsDark = themeToggle.IsChecked.Value;
            }
        };

        themeRow.Children.Add(themeToggle.WithColumn(1));
        panel.Children.Add(themeRow);

        // Resolution combo
        var resRow = new Grid
        {
            MinHeight = 48,
            Margin = new Thickness(0, 6, 0, 6),
            ColumnDefinitions =
            {
                new ColumnDefinition { Width = GridLength.Star },
                new ColumnDefinition { Width = GridLength.Auto }
            },
            ColumnSpacing = 12
        };

        var resStack = new StackPanel
        {
            Spacing = 2,
            VerticalAlignment = VerticalAlignment.Center
        };
        resStack.Children.Add(new TextBlock { Text = "Upplösning", FontSize = 14, FontWeight = FontWeight.SemiBold });
        resStack.Children.Add(new TextBlock { Text = "Standard för nya nedladdningar.", FontSize = 12, Foreground = GetBrush("VpTextSecondaryBrush") });

        resRow.Children.Add(resStack.WithColumn(0));

        var resCombo = new ComboBox
        {
            ItemsSource = SettingsViewModel.ResolutionLabels,
            SelectedIndex = _settingsVm.ResolutionIndex,
            Width = 140,
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Right
        };
        resCombo.SelectionChanged += (s, e) =>
        {
            if (resCombo.SelectedIndex >= 0)
            {
                _settingsVm.ResolutionIndex = resCombo.SelectedIndex;
            }
        };

        resRow.Children.Add(resCombo.WithColumn(1));
        panel.Children.Add(resRow);

        // Framerate combo
        var fpsRow = new Grid
        {
            MinHeight = 48,
            Margin = new Thickness(0, 6, 0, 6),
            ColumnDefinitions =
            {
                new ColumnDefinition { Width = GridLength.Star },
                new ColumnDefinition { Width = GridLength.Auto }
            },
            ColumnSpacing = 12
        };

        var fpsStack = new StackPanel
        {
            Spacing = 2,
            VerticalAlignment = VerticalAlignment.Center
        };
        fpsStack.Children.Add(new TextBlock { Text = "Bildfrekvens", FontSize = 14, FontWeight = FontWeight.SemiBold });
        fpsStack.Children.Add(new TextBlock { Text = "Standard för nya nedladdningar.", FontSize = 12, Foreground = GetBrush("VpTextSecondaryBrush") });

        fpsRow.Children.Add(fpsStack.WithColumn(0));

        var fpsCombo = new ComboBox
        {
            ItemsSource = SettingsViewModel.FramerateLabels,
            SelectedIndex = _settingsVm.FramerateIndex,
            Width = 140,
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Right
        };
        fpsCombo.SelectionChanged += (s, e) =>
        {
            if (fpsCombo.SelectedIndex >= 0)
            {
                _settingsVm.FramerateIndex = fpsCombo.SelectedIndex;
            }
        };

        fpsRow.Children.Add(fpsCombo.WithColumn(1));
        panel.Children.Add(fpsRow);

        return panel;
    }

    private StackPanel BuildToolRows()
    {
        var panel = new StackPanel { Spacing = 4 };

        // yt-dlp row
        panel.Children.Add(BuildToolRow(_settingsVm.YtDlp, "yt-dlp"));

        // Separator
        panel.Children.Add(new Border
        {
            Height = 1,
            Background = GetBrush("VpSurfaceStrokeBrush")
        });

        // ffmpeg row
        panel.Children.Add(BuildToolRow(_settingsVm.Ffmpeg, "ffmpeg"));

        return panel;
    }

    private Grid BuildToolRow(ToolSettingsModel tool, string title)
    {
        var grid = new Grid
        {
            MinHeight = 56,
            Margin = new Thickness(0, 6, 0, 6),
            ColumnDefinitions =
            {
                new ColumnDefinition { Width = GridLength.Auto },
                new ColumnDefinition { Width = GridLength.Star },
                new ColumnDefinition { Width = GridLength.Auto }
            },
            ColumnSpacing = 12
        };

        var textStack = new StackPanel
        {
            Spacing = 2,
            VerticalAlignment = VerticalAlignment.Center
        };
        textStack.Children.Add(new TextBlock { Text = title, FontSize = 14, FontWeight = FontWeight.SemiBold });
        textStack.Children.Add(new TextBlock { Text = tool.InstalledText, FontSize = 12, Foreground = GetBrush("VpTextSecondaryBrush") });

        grid.Children.Add(textStack.WithColumn(1));

        var actionStack = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            VerticalAlignment = VerticalAlignment.Center
        };

        var checkBtn = new Button
        {
            Content = "Kontrollera",
            MinHeight = 32,
            Padding = new Thickness(10, 6, 10, 6),
            Command = tool.CheckCommand,
            IsEnabled = !tool.Busy
        };
        actionStack.Children.Add(checkBtn);

        grid.Children.Add(actionStack.WithColumn(2));

        return grid;
    }

    private StackPanel BuildAboutContent()
    {
        var panel = new StackPanel { Spacing = 8 };

        panel.Children.Add(new TextBlock
        {
            Text = "Video Piper Enkel",
            FontSize = 14,
            FontWeight = FontWeight.SemiBold
        });

        panel.Children.Add(new TextBlock
        {
            Text = "Hämtar YouTube-video som MP4 eller ljud som MP3 via sina egna lokala binärfiler.",
            FontSize = 12,
            Foreground = GetBrush("VpTextSecondaryBrush")
        });

        return panel;
    }

    // ─── Download View Builders ─────────────────────────────────────────────

    private Border BuildMissingToolsCard()
    {
        var stack = new StackPanel { Spacing = 8 };

        var headerStack = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            VerticalAlignment = VerticalAlignment.Center
        };
        headerStack.Children.Add(new TextBlock { Text = "Saknade verktyg", FontSize = 14, FontWeight = FontWeight.SemiBold });

        stack.Children.Add(headerStack);
        stack.Children.Add(new TextBlock
        {
            Text = "Vid nedladdning krävs yt-dlp och ffmpeg. Du kan hämta dem direkt här – de sparas lokalt i appen.",
            FontSize = 14,
            TextWrapping = TextWrapping.Wrap,
            Foreground = GetBrush("VpTextSecondaryBrush")
        });

        var buttonRow = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8
        };

        var ytDlpBtn = new Button
        {
            Content = "Hämta yt-dlp",
            MinHeight = 40,
            Padding = new Thickness(14, 9, 14, 9),
            Command = _vm.InstallYtDlpCommand
        };
        buttonRow.Children.Add(ytDlpBtn);

        var ffmpegBtn = new Button
        {
            Content = "Hämta ffmpeg",
            MinHeight = 40,
            Padding = new Thickness(14, 9, 14, 9),
            Command = _vm.InstallFfmpegCommand
        };
        buttonRow.Children.Add(ffmpegBtn);

        stack.Children.Add(buttonRow);

        return new Border
        {
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(16),
            Background = GetBrush("VpSurfaceBrush"),
            BorderBrush = GetBrush("VpWarningBorderBrush"),
            BorderThickness = new Thickness(1),
            IsVisible = !_vm.ToolsReady,
            Child = stack
        };
    }

    private StackPanel BuildLinkField()
    {
        var stack = new StackPanel { Spacing = 5 };

        stack.Children.Add(new TextBlock
        {
            Text = "YouTube Länk",
            FontSize = 14,
            FontWeight = FontWeight.Medium
        });

        var grid = new Grid
        {
            ColumnDefinitions =
            {
                new ColumnDefinition { Width = GridLength.Star },
                new ColumnDefinition { Width = GridLength.Auto }
            },
            ColumnSpacing = 8
        };

        var textBox = new TextBox
        {
            Watermark = "https://www.youtube.com/watch?v=...",
            MinHeight = 38,
            Padding = new Thickness(12, 8, 12, 8),
            IsEnabled = !_vm.IsBusy,
            Text = _vm.Link
        };
        textBox.GetObservable(TextBox.TextProperty).Subscribe(new Observer<string>(text =>
        {
            if (text != null)
            {
                _vm.Link = text;
            }
        }));

        grid.Children.Add(textBox.WithColumn(0));

        var pasteBtn = new Button
        {
            Content = "Klistra in",
            MinHeight = 38,
            Padding = new Thickness(12, 8, 12, 8),
            Command = _vm.PasteCommand,
            IsEnabled = !_vm.IsBusy
        };
        grid.Children.Add(pasteBtn.WithColumn(1));

        stack.Children.Add(grid);

        return stack;
    }

    private StackPanel BuildSavePathField()
    {
        var stack = new StackPanel { Spacing = 4 };

        stack.Children.Add(new TextBlock
        {
            Text = "Spara till mapp",
            FontSize = 14,
            FontWeight = FontWeight.Medium
        });

        var pathBox = new TextBox
        {
            Watermark = "Standard / Arbetskatalog (Musik)",
            MinHeight = 38,
            Padding = new Thickness(12, 8, 12, 8),
            IsReadOnly = true,
            IsEnabled = !_vm.IsBusy,
            Text = _vm.SavePathDisplay
        };
        stack.Children.Add(pathBox);

        var buttonRow = new Grid
        {
            MinHeight = 36,
            ColumnDefinitions =
            {
                new ColumnDefinition { Width = GridLength.Star },
                new ColumnDefinition { Width = GridLength.Star }
            },
            ColumnSpacing = 8
        };

        var browseBtn = new Button
        {
            Content = "Byt",
            MinHeight = 36,
            Padding = new Thickness(12, 8, 12, 8),
            Command = _vm.BrowseCommand,
            IsEnabled = !_vm.IsBusy
        };
        buttonRow.Children.Add(browseBtn.WithColumn(0));

        var openBtn = new Button
        {
            Content = "Öppna",
            MinHeight = 36,
            Padding = new Thickness(12, 8, 12, 8),
            Command = _vm.OpenFolderCommand
        };
        buttonRow.Children.Add(openBtn.WithColumn(1));

        stack.Children.Add(buttonRow);

        return stack;
    }

    private Grid BuildSimpleFormatToggle()
    {
        var grid = new Grid
        {
            VerticalAlignment = VerticalAlignment.Top,
            ColumnDefinitions =
            {
                new ColumnDefinition { Width = GridLength.Star },
                new ColumnDefinition { Width = GridLength.Star }
            },
            ColumnSpacing = 12
        };

        var audioBtn = new Button
        {
            Content = "Ljud",
            Height = 40,
            Padding = new Thickness(16, 10, 16, 10),
            CornerRadius = new CornerRadius(8),
            Command = _vm.ChooseAudioCommand,
            IsEnabled = !_vm.IsBusy,
            Background = _vm.IsAudioSelected ? GetBrush("VpAccentBgBrush") : GetBrush("VpSurfaceBrush")
        };
        grid.Children.Add(audioBtn.WithColumn(0));

        var videoBtn = new Button
        {
            Content = "Video",
            Height = 40,
            Padding = new Thickness(16, 10, 16, 10),
            CornerRadius = new CornerRadius(8),
            Command = _vm.ChooseVideoCommand,
            IsEnabled = !_vm.IsBusy,
            Background = _vm.IsVideoSelected ? GetBrush("VpAccentBgBrush") : GetBrush("VpSurfaceBrush")
        };
        grid.Children.Add(videoBtn.WithColumn(1));

        return grid;
    }

    private Grid BuildStatusSlot()
    {
        var grid = new Grid
        {
            RowDefinitions =
            {
                new RowDefinition { Height = GridLength.Auto },
                new RowDefinition { Height = GridLength.Star }
            },
            RowSpacing = 6,
            ColumnDefinitions =
            {
                new ColumnDefinition { Width = GridLength.Star },
                new ColumnDefinition { Width = GridLength.Auto }
            },
            ColumnSpacing = 8
        };

        var progressBar = new ProgressBar
        {
            Height = 4,
            Minimum = 0,
            Maximum = 100,
            Value = _vm.ProgressPercent,
            IsIndeterminate = _vm.IsProgressIndeterminate,
            IsVisible = _vm.ShowProgress
        };
        grid.Children.Add(progressBar.WithRow(0));

        var statusText = new TextBlock
        {
            Text = _vm.ProgressLabel,
            FontSize = 12,
            Foreground = GetBrush("VpTextSecondaryBrush"),
            IsVisible = _vm.ShowPlainStatus,
            VerticalAlignment = VerticalAlignment.Center
        };
        grid.Children.Add(statusText.WithRow(1));

        var stopBtn = new Button
        {
            Content = "Avbryt",
            MinHeight = 32,
            Padding = new Thickness(10, 6, 10, 6),
            Command = _vm.StopDownloadCommand,
            IsVisible = _vm.IsBusy,
            VerticalAlignment = VerticalAlignment.Center
        };
        grid.Children.Add(stopBtn.WithRow(1).WithColumn(1));

        return grid;
    }

    private Grid BuildActionRow()
    {
        var grid = new Grid();

        var downloadBtn = new Button
        {
            Content = _vm.DownloadButtonText,
            Height = 44,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            CornerRadius = new CornerRadius(8),
            Command = _vm.DownloadCommand,
            IsEnabled = _vm.CanDownload,
            IsVisible = !_vm.IsFinishedNotBusy
        };
        grid.Children.Add(downloadBtn);

        var openFileBtn = new Button
        {
            Content = "Öppna fil",
            Height = 44,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            CornerRadius = new CornerRadius(8),
            Command = _vm.OpenFileCommand,
            IsEnabled = _vm.HasDestinationFile,
            IsVisible = _vm.IsFinishedNotBusy
        };
        grid.Children.Add(openFileBtn);

        return grid;
    }

    // ─── Helper Methods ─────────────────────────────────────────────────────

    private static Brush GetBrush(string key)
    {
        var resource = Application.Current?.FindResource(key);
        if (resource is IImmutableSolidColorBrush immutableBrush)
            return (Brush)immutableBrush;
        if (resource is Brush brush)
            return brush;
        return new SolidColorBrush(Colors.Gray);
    }
}