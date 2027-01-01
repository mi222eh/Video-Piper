using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Data.Converters;
using Avalonia.Layout;
using Avalonia.Media;
using VideoPiper.Avalonia.Controls;
using VideoPiper.Avalonia.ViewModels;
using VideoPiper.Models;

namespace VideoPiper.Avalonia.Views;

/// <summary>
/// Persistent player dock (WinUI BuildPlayer, minus theater mode and pop-out):
/// now-playing header with the Offline/Strömmar badge and the MP3/MP4 kind switch,
/// the LibVLC surface with its overlays (missing-file prompt, buffering, stream error),
/// and the transport lives inside <see cref="LibVlcPlayer"/>.
/// </summary>
public class PlayerDockView : Grid
{
    private readonly PlayerViewModel _player;
    private readonly LibraryViewModel _vm;
    private readonly LibVlcPlayer _vlc;

    public PlayerDockView(PlayerViewModel player, LibraryViewModel vm)
    {
        _player = player;
        _vm = vm;

        RowDefinitions = new RowDefinitions("Auto,*");

        var title = new TextBlock { FontSize = 13, FontWeight = FontWeight.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 420, VerticalAlignment = VerticalAlignment.Center };
        title.Bind(TextBlock.TextProperty, new Binding(nameof(LibraryViewModel.PlayerTitle)));
        var subtitle = new TextBlock { FontSize = 11, Foreground = Brush("VpTextSecondaryBrush"), TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 300, VerticalAlignment = VerticalAlignment.Center };
        subtitle.Bind(TextBlock.TextProperty, new Binding(nameof(LibraryViewModel.PlayerSubtitle)));

        var badge = new Border
        {
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(6, 2),
            Background = Brush("VpSurfaceAltBrush"),
            BorderBrush = Brush("VpSurfaceStrokeBrush"),
            BorderThickness = new Thickness(1),
            VerticalAlignment = VerticalAlignment.Center,
        };
        var badgeText = new TextBlock { FontSize = 11, FontWeight = FontWeight.SemiBold };
        badgeText.Bind(TextBlock.TextProperty, new Binding(nameof(LibraryViewModel.PlayerSourceLabel)));
        badge.Child = badgeText;

        var kindAudio = KindButton(MediaKind.Audio, "MP3", "Spela ljudversionen (offline eller strömmad)");
        var kindVideo = KindButton(MediaKind.Video, "MP4", "Spela videoversionen (offline eller strömmad)");
        var close = new Button { MinHeight = 32, Padding = new Thickness(8, 4), Command = _vm.ClosePlayerCommand };
        close.Content = new TextBlock { Text = "Stäng", FontSize = 11 };

        var header = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto,Auto,Auto"),
            ColumnSpacing = 8,
            Margin = new Thickness(0, 0, 0, 8),
        };
        var headerStack = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            VerticalAlignment = VerticalAlignment.Center,
            Children = { title, subtitle, badge },
        };
        header.Children.Add(headerStack);
        header.Children.Add(kindAudio);
        Grid.SetColumn(kindAudio, 1);
        header.Children.Add(kindVideo);
        Grid.SetColumn(kindVideo, 2);
        header.Children.Add(close);
        Grid.SetColumn(close, 3);
        Children.Add(header);
        Grid.SetRow(header, 0);

        // ── Surface ─────────────────────────────────────────────────────
        _vlc = new LibVlcPlayer();
        _player.AttachPlayer(_vlc);

        var missing = new StackPanel
        {
            Spacing = 8,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Children =
            {
                new TextBlock { Text = "Filen saknas på disk", FontSize = 16, FontWeight = FontWeight.SemiBold, HorizontalAlignment = HorizontalAlignment.Center },
                new TextBlock
                {
                    Text = "Filen har tagits bort eller flyttats. Ladda ner den igen eller strömma den från YouTube.",
                    FontSize = 12,
                    Foreground = Brush("VpTextSecondaryBrush"),
                    HorizontalAlignment = HorizontalAlignment.Center,
                },
                new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Spacing = 8,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    Children =
                    {
                        AccentButton("Ladda ner", _vm.DownloadSelectedCommand),
                        SecondaryButton("Strömma", _vm.StreamSelectedCommand),
                    },
                },
            },
        };
        missing.Bind(IsVisibleProperty, new Binding(nameof(LibraryViewModel.ShowMissingPrompt)));

        var loading = new StackPanel
        {
            Spacing = 8,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        loading.Children.Add(new ProgressBar { IsIndeterminate = true, Width = 160 });
        var loadingText = new TextBlock { FontSize = 12, Foreground = Brush("VpTextSecondaryBrush"), HorizontalAlignment = HorizontalAlignment.Center };
        loadingText.Bind(TextBlock.TextProperty, new Binding(nameof(LibraryViewModel.PlayerStreamStatus)));
        loading.Children.Add(loadingText);
        loading.Bind(IsVisibleProperty, new Binding(nameof(LibraryViewModel.PlayerIsStreamLoading)));

        var errorText = new TextBlock { FontSize = 12, TextWrapping = TextWrapping.Wrap, HorizontalAlignment = HorizontalAlignment.Center, Foreground = Brush("VpErrorBrush") };
        errorText.Bind(TextBlock.TextProperty, new Binding(nameof(LibraryViewModel.PlayerStreamError)));
        var retry = new Button { MinHeight = 32, Padding = new Thickness(12, 6), CornerRadius = new CornerRadius(6), HorizontalAlignment = HorizontalAlignment.Center, Command = _vm.RetryStreamCommand };
        retry.Content = new TextBlock { Text = "Försök igen", FontSize = 12 };
        var error = new StackPanel
        {
            Spacing = 8,
            MaxWidth = 460,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Children = { errorText, retry },
        };
        error.Bind(IsVisibleProperty, new Binding(nameof(LibraryViewModel.PlayerStreamError)) { Converter = new FuncValueConverter<string?, bool>(s => !string.IsNullOrEmpty(s)) });

        var surface = new Grid { RowDefinitions = new RowDefinitions("*") };
        surface.Children.Add(_vlc);
        surface.Children.Add(missing);
        surface.Children.Add(loading);
        surface.Children.Add(error);
        Children.Add(surface);
        Grid.SetRow(surface, 1);

        // The dock is hidden entirely when nothing is loaded and no prompt applies.
        Bind(IsVisibleProperty, new Binding(nameof(LibraryViewModel.IsPlayerVisible)));
    }

    private Button KindButton(MediaKind kind, string label, string tip)
    {
        var button = new Button
        {
            MinHeight = 32,
            Padding = new Thickness(10, 6),
            CornerRadius = new CornerRadius(6),
            Command = _vm.SwitchPlayerKindCommand,
            CommandParameter = kind,
        };
        ToolTip.SetTip(button, tip);
        var text = new TextBlock { FontSize = 12, FontWeight = FontWeight.SemiBold, Text = label };
        button.Content = text;
        button.Bind(Button.BackgroundProperty, new Binding(nameof(LibraryViewModel.PlayerKind))
        {
            Converter = new FuncValueConverter<MediaKind, IBrush>(k => k == kind
                ? Brush("VpAccentBgBrush")
                : Brush("VpSurfaceAltBrush")),
        });
        return button;
    }

    private static Button AccentButton(string label, System.Windows.Input.ICommand command)
    {
        var button = new Button { MinHeight = 36, Padding = new Thickness(14, 8), CornerRadius = new CornerRadius(6), Command = command };
        button.Content = new TextBlock { Text = label, FontSize = 13, FontWeight = FontWeight.SemiBold };
        return button;
    }

    private static Button SecondaryButton(string label, System.Windows.Input.ICommand command)
    {
        var button = new Button { MinHeight = 36, Padding = new Thickness(14, 8), CornerRadius = new CornerRadius(6), Command = command };
        button.Content = new TextBlock { Text = label, FontSize = 13 };
        return button;
    }

    private static Brush Brush(string key)
    {
        if (Application.Current?.Resources.TryGetResource(key, null, out var value) == true && value is Brush brush)
        {
            return brush;
        }
        return new SolidColorBrush(Color.Parse("#808080"));
    }
}