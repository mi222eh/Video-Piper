using System;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Data;
using Avalonia.Data.Converters;
using Avalonia.Interactivity;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using VideoPiper.Avalonia.Controls;
using VideoPiper.Avalonia.Ui;
using VideoPiper.Avalonia.ViewModels;
using VideoPiper.Models;
using VideoPiper.Services;
using VideoPiper.ViewModels;

namespace VideoPiper.Avalonia.Views;

/// <summary>
/// Library browse view, ported from the WinUI MainPage library builders: search row,
/// section chips + tools row, collection list / YouTube results / media page, status
/// cards, selected-item bar, player dock and the download-queue drawer. Code-built,
/// same Swedish strings and semantics as the WinUI app.
/// </summary>
public class LibraryView : Grid
{
    private readonly LibraryViewModel _vm;
    private readonly PlayerViewModel _player;
    private static readonly IValueConverter VisInverseBool = new InverseBoolToVisibilityConverter();
    private static readonly IValueConverter StatusBrush = new StatusToBrushConverter();
    private static readonly IValueConverter ThumbImage = new StringToImageConverter();

    public LibraryView(LibraryViewModel vm, PlayerViewModel player)
    {
        _vm = vm;
        _player = player;
        DataContext = vm;

        RowDefinitions = new RowDefinitions("*,Auto");

        var browse = new Grid
        {
            RowDefinitions = new RowDefinitions("Auto,Auto,*"),
            RowSpacing = 12,
            Margin = new Thickness(16),
        };
        browse.Children.Add(BuildSearchRow());
        Grid.SetRow(browse.Children[0], 0);

        var headerHost = new Grid();
        headerHost.Children.Add(BuildSearchHeader());
        headerHost.Children.Add(BuildCollectionHeader());
        browse.Children.Add(headerHost);
        Grid.SetRow(headerHost, 1);

        var listHost = new Grid();
        listHost.Children.Add(BuildSearchResultsArea());
        listHost.Children.Add(BuildCollectionList());
        browse.Children.Add(listHost);
        Grid.SetRow(listHost, 2);

        Children.Add(browse);

        var band = new StackPanel { Spacing = 10, Margin = new Thickness(16, 0, 16, 12) };
        band.Children.Add(BuildSelectedItemBar());
        band.Children.Add(new PlayerDockView(_player, _vm));
        band.Children.Add(BuildErrorCard());
        band.Children.Add(BuildProgressCard());
        Children.Add(band);
        Grid.SetRow(band, 1);

        var drawer = BuildQueueDrawer();
        Children.Add(drawer);
        Grid.SetRow(drawer, 0);
        Grid.SetRowSpan(drawer, 2);
    }

    // ── Search row ──────────────────────────────────────────────────────

    private Control BuildSearchRow()
    {
        var searchBox = new TextBox
        {
            Watermark = "Sök på YouTube...",
            FontSize = 14,
            MinHeight = 48,
            Padding = new Thickness(12, 9),
            CornerRadius = new CornerRadius(8),
        };
        searchBox.Bind(TextBox.TextProperty, new Binding(nameof(LibraryViewModel.SearchQuery)) { Mode = BindingMode.TwoWay });
        searchBox.Bind(IsEnabledProperty, new Binding(nameof(LibraryViewModel.IsBusy)) { Converter = VisInverseBool });
        searchBox.TextChanged += (_, _) =>
        {
            if (searchBox.Text != _vm.SearchQuery)
            {
                _vm.SearchQuery = searchBox.Text ?? string.Empty;
            }
        };
        searchBox.AddHandler(KeyDownEvent, (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                _ = _vm.RunSearchNowAsync();
            }
        }, RoutingStrategies.Tunnel);

        var searchButton = new Button
        {
            MinHeight = 48,
            Padding = new Thickness(12, 9),
            CornerRadius = new CornerRadius(8),
            Command = _vm.ExecuteSearchCommand,
        };
        var searchLabel = new TextBlock { FontSize = 14, FontWeight = FontWeight.SemiBold };
        searchLabel.Bind(TextBlock.TextProperty, new Binding(nameof(LibraryViewModel.IsUrlInput))
        {
            Converter = new FuncValueConverter<bool, string>(url => url ? "Ladda ner" : "Sök"),
        });
        var searchGlyph = Glyph("\uE721", 14);
        searchGlyph.Bind(TextBlock.TextProperty, new Binding(nameof(LibraryViewModel.IsUrlInput))
        {
            Converter = new FuncValueConverter<bool, string>(url => url ? "\uE896" : "\uE721"),
        });
        searchButton.Content = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            Children = { searchGlyph, searchLabel },
        };

        var kindButton = new Button
        {
            MinHeight = 32,
            Padding = new Thickness(10, 6),
            CornerRadius = new CornerRadius(8),
            Command = new RelayCommand(() =>
            {
                _vm.Kind = _vm.Kind == MediaKind.Audio ? MediaKind.Video : MediaKind.Audio;
                return Task.CompletedTask;
            }),
        };
        var kindLabel = new TextBlock { FontSize = 12, FontWeight = FontWeight.SemiBold };
        kindLabel.Bind(TextBlock.TextProperty, new Binding(nameof(LibraryViewModel.Kind))
        {
            Converter = new FuncValueConverter<MediaKind, string>(k => k == MediaKind.Audio ? "MP3" : "MP4"),
        });
        kindButton.Content = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            Children = { Glyph("\uE8D6", 14), kindLabel },
        };
        var formatStack = new StackPanel
        {
            Spacing = 4,
            VerticalAlignment = VerticalAlignment.Center,
            Children =
            {
                new TextBlock { Text = "Format", FontSize = 12, Foreground = Brush("VpTextSecondaryBrush"), HorizontalAlignment = HorizontalAlignment.Center },
                kindButton,
            },
        };

        var pasteButton = new Button
        {
            MinHeight = 40,
            Padding = new Thickness(10, 9),
            CornerRadius = new CornerRadius(8),
            Command = _vm.PasteCommand,
        };
        pasteButton.Content = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            Children = { Glyph("\uE77F", 14), new TextBlock { Text = "Klistra in", FontSize = 12 } },
        };

        var row = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto,Auto"),
            ColumnSpacing = 8,
        };
        row.Children.Add(searchBox);
        Grid.SetColumn(searchBox, 0);
        row.Children.Add(searchButton);
        Grid.SetColumn(searchButton, 1);
        row.Children.Add(formatStack);
        Grid.SetColumn(formatStack, 2);
        row.Children.Add(pasteButton);
        Grid.SetColumn(pasteButton, 3);

        var hint = new TextBlock
        {
            Text = "Välj en biblioteksmapp först för att kunna ladda ner.",
            FontSize = 12,
            Foreground = Brush("VpTextSecondaryBrush"),
        };
        hint.Bind(IsVisibleProperty, new Binding(nameof(LibraryViewModel.ShowNoRootHint)));

        return new StackPanel { Spacing = 4, Children = { row, hint } };
    }

    // ── Headers ─────────────────────────────────────────────────────────

    private Control BuildSearchHeader()
    {
        var title = new TextBlock
        {
            Text = "YouTube-sökning",
            FontSize = 16,
            FontWeight = FontWeight.Bold,
            VerticalAlignment = VerticalAlignment.Center,
        };
        var clear = new Button
        {
            MinHeight = 32,
            Padding = new Thickness(10, 6),
            CornerRadius = new CornerRadius(6),
            Command = _vm.ClearSearchCommand,
        };
        clear.Content = new TextBlock { Text = "Rensa", FontSize = 12 };

        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 8 };
        row.Children.Add(title);
        row.Children.Add(clear);
        Grid.SetColumn(clear, 1);
        row.Bind(IsVisibleProperty, new Binding(nameof(LibraryViewModel.IsSearchActive)));
        return row;
    }

    private Control BuildCollectionHeader()
    {
        var localBox = new TextBox
        {
            Watermark = "Sök i biblioteket...",
            FontSize = 12,
            Padding = new Thickness(10, 8),
            CornerRadius = new CornerRadius(6),
            Width = 190,
        };
        localBox.TextChanged += (_, _) => _vm.LocalSearchQuery = localBox.Text ?? string.Empty;

        Button Chip(string glyph, string label, LibrarySidebarSection section, string countProperty)
        {
            var chip = new Button
            {
                MinHeight = 32,
                Padding = new Thickness(10, 6),
                CornerRadius = new CornerRadius(8),
                BorderThickness = new Thickness(1),
                Command = new RelayCommand(() => { _vm.ActiveSection = section; return Task.CompletedTask; }),
            };
            chip.Bind(Button.BackgroundProperty, new Binding(nameof(LibraryViewModel.ActiveSection))
            {
                Converter = new FuncValueConverter<LibrarySidebarSection, IBrush>(sec =>
                    sec == section ? Brush("VpAccentBgBrush") : Brush("VpSurfaceAltBrush")),
            });
            var countText = new TextBlock
            {
                FontSize = 11,
                FontWeight = FontWeight.SemiBold,
                Foreground = Brush("VpTextSecondaryBrush"),
                VerticalAlignment = VerticalAlignment.Center,
            };
            countText.Bind(TextBlock.TextProperty, new Binding(countProperty) { Converter = new FuncValueConverter<object, string>(v => v?.ToString() ?? "0") });
            chip.Content = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 8,
                VerticalAlignment = VerticalAlignment.Center,
                Children = { Glyph(glyph, 14), new TextBlock { Text = label, FontSize = 12, FontWeight = FontWeight.SemiBold }, countText },
            };
            return chip;
        }

        var chips = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            VerticalAlignment = VerticalAlignment.Center,
            Children =
            {
                Chip("\uE8B7", "Alla filer", LibrarySidebarSection.AllMedia, nameof(LibraryViewModel.TotalCount)),
                Chip("\uE8D6", "Ljudfiler", LibrarySidebarSection.AudioOnly, nameof(LibraryViewModel.AudioCount)),
                Chip("\uE714", "Videofiler", LibrarySidebarSection.VideoOnly, nameof(LibraryViewModel.VideoCount)),
                Chip("\uE783", "Misslyckades", LibrarySidebarSection.FailedOnly, nameof(LibraryViewModel.FailedCount)),
            },
        };

        var chipsScroll = new ScrollViewer
        {
            HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalAlignment = VerticalAlignment.Center,
            Content = chips,
        };
        var chipsGrid = new Grid { ColumnDefinitions = new ColumnDefinitions("*") };
        chipsGrid.Children.Add(chipsScroll);

        var rootText = new TextBlock
        {
            FontSize = 11,
            Foreground = Brush("VpTextSecondaryBrush"),
            TextTrimming = TextTrimming.CharacterEllipsis,
            MaxWidth = 180,
            VerticalAlignment = VerticalAlignment.Center,
        };
        rootText.Bind(TextBlock.TextProperty, new Binding(nameof(LibraryViewModel.RootPathDisplay)));
        var browseButton = new Button { MinHeight = 32, Padding = new Thickness(6, 2), CornerRadius = new CornerRadius(4), Command = _vm.BrowseCommand };
        browseButton.Content = new TextBlock { Text = "Byt", FontSize = 11 };
        var openRootButton = new Button { MinHeight = 32, MinWidth = 28, Padding = new Thickness(6, 2), CornerRadius = new CornerRadius(4), Command = _vm.OpenRootFolderCommand };
        openRootButton.Content = Glyph("\uE838", 11);
        var resyncButton = new Button { MinHeight = 32, MinWidth = 28, Padding = new Thickness(6, 2), CornerRadius = new CornerRadius(4), Command = _vm.ResyncCommand };
        resyncButton.Content = Glyph("\uE895", 11);

        var folderChip = new Border
        {
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(8, 4),
            Background = Brush("VpSurfaceAltBrush"),
            BorderBrush = Brush("VpSurfaceStrokeBrush"),
            BorderThickness = new Thickness(1),
            VerticalAlignment = VerticalAlignment.Center,
            Child = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 8,
                VerticalAlignment = VerticalAlignment.Center,
                Children = { Glyph("\uED25", 12, Brush("VpAccentBrush")), rootText, browseButton, openRootButton, resyncButton },
            },
        };

        var chipsRow = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 8 };
        chipsRow.Children.Add(chipsGrid);
        chipsRow.Children.Add(folderChip);
        Grid.SetColumn(folderChip, 1);

        var sortBox = new ComboBox { MinHeight = 32, FontSize = 12 };
        sortBox.Items.Add("Nyast först");
        sortBox.Items.Add("Titel A–Ö");
        sortBox.Items.Add("Längst först");
        sortBox.Bind(ComboBox.SelectedIndexProperty, new Binding(nameof(LibraryViewModel.SortIndex)) { Mode = BindingMode.TwoWay });

        var sectionTitle = new TextBlock
        {
            FontSize = 16,
            FontWeight = FontWeight.Bold,
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        sectionTitle.Bind(TextBlock.TextProperty, new Binding(nameof(LibraryViewModel.SectionTitle)));

        var retryButton = new Button
        {
            MinHeight = 32,
            Padding = new Thickness(10, 6),
            CornerRadius = new CornerRadius(6),
            VerticalAlignment = VerticalAlignment.Center,
            Command = _vm.RetryFailedCommand,
        };
        retryButton.Content = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            Children = { Glyph("\uE72C", 12), new TextBlock { Text = "Försök igen", FontSize = 12, FontWeight = FontWeight.SemiBold } },
        };
        retryButton.Bind(IsVisibleProperty, new Binding(nameof(LibraryViewModel.IsFailedActive)));

        var toolsRow = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto,Auto"),
            ColumnSpacing = 8,
            Margin = new Thickness(0, 8, 0, 0),
        };
        toolsRow.Children.Add(sectionTitle);
        toolsRow.Children.Add(retryButton);
        Grid.SetColumn(retryButton, 1);
        toolsRow.Children.Add(sortBox);
        Grid.SetColumn(sortBox, 2);
        toolsRow.Children.Add(localBox);
        Grid.SetColumn(localBox, 3);

        var host = new Grid
        {
            RowDefinitions = new RowDefinitions("Auto,Auto"),
            RowSpacing = 8,
        };
        host.Children.Add(chipsRow);
        host.Children.Add(toolsRow);
        Grid.SetRow(toolsRow, 1);
        host.Bind(IsVisibleProperty, new Binding(nameof(LibraryViewModel.IsCollectionActive)));
        return host;
    }

    // ── Lists ───────────────────────────────────────────────────────────

    private Control BuildCollectionList()
    {
        var list = new ListBox
        {
            SelectionMode = SelectionMode.Single,
        };
        list.Bind(ItemsControl.ItemsSourceProperty, new Binding(nameof(LibraryViewModel.FilteredItems)));
        list.Bind(ListBox.SelectedItemProperty, new Binding(nameof(LibraryViewModel.SelectedItem)) { Mode = BindingMode.TwoWay });
        list.ItemTemplate = new FuncDataTemplate<LibraryItem>((item, _) => BuildItemRow(item));

        var empty = new StackPanel
        {
            Spacing = 12,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 40, 0, 0),
        };
        var emptyTitle = new TextBlock { FontSize = 16, FontWeight = FontWeight.SemiBold, HorizontalAlignment = HorizontalAlignment.Center };
        emptyTitle.Bind(TextBlock.TextProperty, new Binding(nameof(LibraryViewModel.EmptyStateTitle)));
        var emptyHint = new TextBlock { FontSize = 12, Foreground = Brush("VpTextSecondaryBrush"), HorizontalAlignment = HorizontalAlignment.Center };
        emptyHint.Bind(TextBlock.TextProperty, new Binding(nameof(LibraryViewModel.EmptyStateHint)));
        var openSearch = new Button
        {
            MinHeight = 48,
            Padding = new Thickness(14, 9),
            CornerRadius = new CornerRadius(6),
            HorizontalAlignment = HorizontalAlignment.Center,
            Command = new RelayCommand(() => { _vm.ActiveSection = LibrarySidebarSection.YouTubeSearch; return Task.CompletedTask; }),
        };
        openSearch.Content = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            Children = { Glyph("\uE721", 14), new TextBlock { Text = "Öppna YouTube-sökning", FontSize = 12, FontWeight = FontWeight.SemiBold } },
        };
        var retryCta = new Button
        {
            MinHeight = 48,
            Padding = new Thickness(14, 9),
            CornerRadius = new CornerRadius(6),
            HorizontalAlignment = HorizontalAlignment.Center,
            Command = _vm.RetryFailedCommand,
        };
        retryCta.Content = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            Children = { Glyph("\uE72C", 14), new TextBlock { Text = "Försök igen", FontSize = 12, FontWeight = FontWeight.SemiBold } },
        };
        empty.Children.Add(Glyph("\uE8B7", 44, Brush("VpTextSecondaryBrush")));
        empty.Children.Add(emptyTitle);
        empty.Children.Add(emptyHint);
        empty.Children.Add(openSearch);
        empty.Children.Add(retryCta);
        empty.Bind(IsVisibleProperty, new Binding(nameof(LibraryViewModel.ShowCollectionEmptyState)));

        var noRoot = new StackPanel
        {
            Spacing = 12,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 40, 0, 0),
        };
        noRoot.Children.Add(Glyph("\uED25", 44, Brush("VpTextSecondaryBrush")));
        noRoot.Children.Add(new TextBlock { Text = "Välj var ditt bibliotek ska sparas", FontSize = 16, FontWeight = FontWeight.SemiBold, HorizontalAlignment = HorizontalAlignment.Center });
        noRoot.Children.Add(new TextBlock
        {
            Text = "Dina nedladdningar lagras i den mapp du väljer. Du kan ändra mappen när som helst.",
            FontSize = 12,
            Foreground = Brush("VpTextSecondaryBrush"),
            HorizontalAlignment = HorizontalAlignment.Center,
        });
        var pickButton = new Button
        {
            MinHeight = 40,
            Padding = new Thickness(14, 9),
            CornerRadius = new CornerRadius(6),
            HorizontalAlignment = HorizontalAlignment.Center,
            Command = _vm.BrowseCommand,
        };
        pickButton.Content = new TextBlock { Text = "Välj mapp", FontSize = 12, FontWeight = FontWeight.SemiBold };
        noRoot.Children.Add(pickButton);
        noRoot.Bind(IsVisibleProperty, new Binding(nameof(LibraryViewModel.IsRootSet)) { Converter = VisInverseBool });

        var host = new Grid();
        host.Children.Add(list);
        host.Children.Add(empty);
        host.Children.Add(noRoot);
        host.Bind(IsVisibleProperty, new Binding(nameof(LibraryViewModel.IsCollectionActive)));
        return host;
    }

    private Control BuildItemRow(LibraryItem item)
    {
        var glyph = Glyph("\uE8B7", 20, Brush("VpTextSecondaryBrush"));
        var image = new Image
        {
            Width = 96,
            Height = 54,
            Stretch = Stretch.UniformToFill,
        };
        image.Bind(Image.SourceProperty, new Binding(nameof(LibraryItem.ThumbnailUri)) { Converter = ThumbImage });
        image.Bind(IsVisibleProperty, new Binding(nameof(LibraryItem.ThumbnailUri)) { Converter = new FuncValueConverter<string?, bool>(s => !string.IsNullOrWhiteSpace(s)) });

        var title = new TextBlock { FontSize = 13, FontWeight = FontWeight.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 420 };
        title.Bind(TextBlock.TextProperty, new Binding(nameof(LibraryItem.Title)));
        var meta = new TextBlock { FontSize = 11, Foreground = Brush("VpTextSecondaryBrush") };
        meta.Bind(TextBlock.TextProperty, new Binding(nameof(LibraryItem.Uploader)));
        var status = new TextBlock { FontSize = 11, FontWeight = FontWeight.SemiBold };
        status.Bind(TextBlock.TextProperty, new Binding(nameof(LibraryItem.StatusText)));
        status.Bind(TextBlock.ForegroundProperty, new Binding(nameof(LibraryItem.Status)) { Converter = StatusBrush });
        var kind = new TextBlock { FontSize = 11, Foreground = Brush("VpTextSecondaryBrush") };
        kind.Bind(TextBlock.TextProperty, new Binding(nameof(LibraryItem.KindLabel)));

        var textStack = new StackPanel
        {
            Spacing = 2,
            VerticalAlignment = VerticalAlignment.Center,
            Children = { title, meta, new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { status, kind } } },
        };

        var downloadAudio = new Button { MinHeight = 28, Padding = new Thickness(8, 4), Content = new TextBlock { Text = "MP3", FontSize = 11 }, Command = _vm.DownloadItemAudioCommand, CommandParameter = item };
        var downloadVideo = new Button { MinHeight = 28, Padding = new Thickness(8, 4), Content = new TextBlock { Text = "MP4", FontSize = 11 }, Command = _vm.DownloadItemVideoCommand, CommandParameter = item };

        return new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto,Auto"),
            ColumnSpacing = 10,
            Margin = new Thickness(4, 6),
            Children =
            {
                new Border { Width = 96, Height = 54, CornerRadius = new CornerRadius(6), Background = Brush("VpSurfaceAltBrush"), Child = new Panel { Children = { glyph, image } } },
                textStack,
                downloadAudio,
                downloadVideo,
            },
        };
    }

    private Control BuildSearchResultsArea()
    {
        var list = new ListBox { SelectionMode = SelectionMode.Single, HorizontalAlignment = HorizontalAlignment.Stretch };
        list.Bind(ItemsControl.ItemsSourceProperty, new Binding(nameof(LibraryViewModel.SearchResultsView)));
        list.ItemTemplate = new FuncDataTemplate<SearchResult>((item, _) =>
        {
            var title = new TextBlock { FontSize = 13, FontWeight = FontWeight.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 480 };
            title.Bind(TextBlock.TextProperty, new Binding(nameof(SearchResult.Title)));
            var meta = new TextBlock { FontSize = 11, Foreground = Brush("VpTextSecondaryBrush") };
            meta.Bind(TextBlock.TextProperty, new Binding(nameof(SearchResult.MetaText)));
            return new StackPanel
            {
                Spacing = 2,
                Margin = new Thickness(4, 6),
                Children = { title, meta },
            };
        });
        list.AddHandler(PointerPressedEvent, (_, e) =>
        {
            if (e.Source is Control { DataContext: SearchResult result })
            {
                _vm.SelectSearchResult(result);
            }
        }, RoutingStrategies.Direct);
        list.Bind(IsVisibleProperty, new Binding(nameof(LibraryViewModel.ShowSearchList)));

        var loading = new StackPanel
        {
            Spacing = 8,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 40, 0, 0),
        };
        loading.Children.Add(new ProgressBar { IsIndeterminate = true, Width = 200 });
        loading.Children.Add(new TextBlock { Text = "Söker på YouTube...", FontSize = 12, Foreground = Brush("VpTextSecondaryBrush") });
        loading.Bind(IsVisibleProperty, new Binding(nameof(LibraryViewModel.IsSearching)));

        var noResults = new TextBlock
        {
            Text = "Inga resultat.",
            FontSize = 13,
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 40, 0, 0),
        };
        noResults.Bind(IsVisibleProperty, new Binding(nameof(LibraryViewModel.ShowNoResults)));

        var detail = BuildSearchDetailPage();

        var host = new Grid();
        host.Children.Add(list);
        host.Children.Add(loading);
        host.Children.Add(noResults);
        host.Children.Add(detail);
        host.Bind(IsVisibleProperty, new Binding(nameof(LibraryViewModel.IsSearchActive)));
        return host;
    }

    private Control BuildSearchDetailPage()
    {
        var title = new TextBlock { FontSize = 16, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap };
        title.Bind(TextBlock.TextProperty, new Binding(nameof(LibraryViewModel.SelectedSearchResult) + "." + nameof(SearchResult.Title)));
        var meta = new TextBlock { FontSize = 12, Foreground = Brush("VpTextSecondaryBrush") };
        meta.Bind(TextBlock.TextProperty, new Binding(nameof(LibraryViewModel.SelectedSearchResult) + "." + nameof(SearchResult.MetaText)));

        var audioOffline = new TextBlock { FontSize = 11, Foreground = Brush("VpSuccessBrush") };
        audioOffline.Bind(IsVisibleProperty, new Binding(nameof(LibraryViewModel.SearchAudioOffline)));
        audioOffline.Text = "MP3 offline";
        var videoOffline = new TextBlock { FontSize = 11, Foreground = Brush("VpSuccessBrush") };
        videoOffline.Bind(IsVisibleProperty, new Binding(nameof(LibraryViewModel.SearchVideoOffline)));
        videoOffline.Text = "MP4 offline";

        var play = new Button { MinHeight = 40, Padding = new Thickness(14, 9), CornerRadius = new CornerRadius(6), Command = _vm.PlaySearchResultCommand };
        play.Content = new TextBlock { Text = "Spela", FontSize = 14, FontWeight = FontWeight.SemiBold };
        var stream = new Button { MinHeight = 40, Padding = new Thickness(14, 9), CornerRadius = new CornerRadius(6), Command = _vm.StreamSearchResultCommand };
        stream.Content = new TextBlock { Text = "Strömma", FontSize = 14 };
        var dlAudio = new Button { MinHeight = 36, Padding = new Thickness(12, 6), CornerRadius = new CornerRadius(6), Command = _vm.DownloadSearchResultAudioCommand };
        dlAudio.Content = new TextBlock { Text = "Ladda ner ljud", FontSize = 12 };
        var dlVideo = new Button { MinHeight = 36, Padding = new Thickness(12, 6), CornerRadius = new CornerRadius(6), Command = _vm.DownloadSearchResultVideoCommand };
        dlVideo.Content = new TextBlock { Text = "Ladda ner video", FontSize = 12 };

        var host = new StackPanel
        {
            Spacing = 10,
            Margin = new Thickness(4),
        };
        host.Children.Add(title);
        host.Children.Add(meta);
        host.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { audioOffline, videoOffline } });
        host.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { play, stream, dlAudio, dlVideo } });
        host.Bind(IsVisibleProperty, new Binding(nameof(LibraryViewModel.HasSelectedSearchResult)));
        return host;
    }

    // ── Status band ─────────────────────────────────────────────────────

    private Control BuildSelectedItemBar()
    {
        var title = new TextBlock { FontSize = 13, FontWeight = FontWeight.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 360, VerticalAlignment = VerticalAlignment.Center };
        title.Bind(TextBlock.TextProperty, new Binding(nameof(LibraryViewModel.SelectedItem) + "." + nameof(LibraryItem.Title)));

        var mp3 = new Button { MinHeight = 32, Padding = new Thickness(10, 6), CornerRadius = new CornerRadius(6) };
        mp3.Content = new TextBlock { Text = "MP3", FontSize = 12 };
        mp3.Command = new RelayCommand(() => _vm.DownloadSelectedAsAsync(MediaKind.Audio));
        var mp4 = new Button { MinHeight = 32, Padding = new Thickness(10, 6), CornerRadius = new CornerRadius(6) };
        mp4.Content = new TextBlock { Text = "MP4", FontSize = 12 };
        mp4.Command = new RelayCommand(() => _vm.DownloadSelectedAsAsync(MediaKind.Video));
        var play = new Button { MinHeight = 32, Padding = new Thickness(10, 6), CornerRadius = new CornerRadius(6), Command = _vm.PlaySelectedCommand };
        play.Content = new TextBlock { Text = "Spela", FontSize = 12, FontWeight = FontWeight.SemiBold };
        var openFolder = new Button { MinHeight = 32, Padding = new Thickness(10, 6), CornerRadius = new CornerRadius(6), Command = _vm.OpenFolderSelectedCommand };
        openFolder.Content = new TextBlock { Text = "Öppna mapp", FontSize = 12 };
        var delete = new Button { MinHeight = 32, Padding = new Thickness(10, 6), CornerRadius = new CornerRadius(6) };
        delete.Content = new TextBlock { Text = "Ta bort", FontSize = 12 };
        delete.Click += async (_, _) => await ConfirmAndDeleteAsync();

        var row = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            VerticalAlignment = VerticalAlignment.Center,
            Children = { title, mp3, mp4, play, openFolder, delete },
        };
        row.Bind(IsVisibleProperty, new Binding(nameof(LibraryViewModel.SelectedItem)) { Converter = new FuncValueConverter<LibraryItem?, bool>(i => i is not null) });
        return row;
    }

    private async Task ConfirmAndDeleteAsync()
    {
        var yes = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var dialog = new Window
        {
            Title = "Ta bort från biblioteket?",
            Width = 420,
            Height = 200,
            CanResize = false,
            Content = new StackPanel
            {
                Spacing = 12,
                Margin = new Thickness(20),
                Children =
                {
                    new TextBlock { Text = "Filen tas bort från disk och biblioteket. Detta går inte att ångra.", TextWrapping = TextWrapping.Wrap },
                    new StackPanel
                    {
                        Orientation = Orientation.Horizontal,
                        Spacing = 8,
                        HorizontalAlignment = HorizontalAlignment.Right,
                        Children =
                        {
                            new Button { Content = new TextBlock { Text = "Avbryt" } },
                        },
                    },
                },
            },
        };
        dialog.Closed += (_, _) => yes.TrySetResult(false);
        if (dialog.Content is StackPanel panel && panel.Children[1] is StackPanel buttons)
        {
            var confirm = new Button { Content = new TextBlock { Text = "Ta bort" } };
            confirm.Click += (_, _) => { yes.TrySetResult(true); dialog.Close(); };
            buttons.Children.Insert(0, confirm);
            ((Button)buttons.Children[1]).Click += (_, _) => { yes.TrySetResult(false); dialog.Close(); };
        }
        var owner = TopLevel.GetTopLevel(this) as Window;
        if (owner is not null)
        {
            await dialog.ShowDialog(owner);
        }
        else
        {
            dialog.Show();
        }
        if (await yes.Task)
        {
            _vm.DeleteSelectedCommand.Execute(null);
        }
    }

    private Control BuildErrorCard()
    {
        var text = new TextBlock { FontSize = 12, TextWrapping = TextWrapping.Wrap, Foreground = Brush("VpErrorBrush") };
        text.Bind(TextBlock.TextProperty, new Binding(nameof(LibraryViewModel.Error)));
        var clear = new Button { MinHeight = 28, Padding = new Thickness(8, 4), Command = _vm.ClearErrorCommand };
        clear.Content = new TextBlock { Text = "Stäng", FontSize = 11 };
        var card = new Border
        {
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(12, 8),
            Background = Brush("VpSurfaceAltBrush"),
            BorderBrush = Brush("VpErrorBrush"),
            BorderThickness = new Thickness(1),
            Child = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions("*,Auto"),
                ColumnSpacing = 8,
                Children = { text, clear },
            },
        };
        Grid.SetColumn(clear, 1);
        card.Bind(IsVisibleProperty, new Binding(nameof(LibraryViewModel.Error)) { Converter = new FuncValueConverter<string?, bool>(s => !string.IsNullOrEmpty(s)) });
        return card;
    }

    private Control BuildProgressCard()
    {
        var ring = new ProgressBar { IsIndeterminate = true, Width = 140, VerticalAlignment = VerticalAlignment.Center };
        var percent = new TextBlock { FontSize = 12, FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center };
        percent.Bind(TextBlock.TextProperty, new Binding(nameof(LibraryViewModel.JobPercent)));
        var stop = new Button { MinHeight = 28, Padding = new Thickness(8, 4), Command = _vm.StopDownloadCommand };
        stop.Content = new TextBlock { Text = "Avbryt", FontSize = 11 };
        var card = new Border
        {
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(12, 8),
            Background = Brush("VpSurfaceAltBrush"),
            BorderBrush = Brush("VpSurfaceStrokeBrush"),
            BorderThickness = new Thickness(1),
            Child = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 10,
                Children = { ring, percent, stop },
            },
        };
        card.Bind(IsVisibleProperty, new Binding(nameof(LibraryViewModel.IsQueueActive)));
        return card;
    }

    // ── Queue drawer ────────────────────────────────────────────────────

    private Control BuildQueueDrawer()
    {
        var list = new ListBox { SelectionMode = SelectionMode.Single, HorizontalAlignment = HorizontalAlignment.Stretch };
        list.Bind(ItemsControl.ItemsSourceProperty, new Binding(nameof(LibraryViewModel.QueueEntries)));
        list.Bind(ListBox.SelectedItemProperty, new Binding(nameof(LibraryViewModel.SelectedQueueEntry)) { Mode = BindingMode.TwoWay });
        list.ItemTemplate = new FuncDataTemplate<LibraryQueueEntry>((entry, _) =>
        {
            var glyph = new TextBlock { FontSize = 14, VerticalAlignment = VerticalAlignment.Center };
            glyph.Bind(TextBlock.TextProperty, new Binding(nameof(LibraryQueueEntry.StatusGlyph)));
            glyph.Bind(TextBlock.ForegroundProperty, new Binding(nameof(LibraryQueueEntry.Status)) { Converter = StatusBrush });
            var title = new TextBlock { FontSize = 12, FontWeight = FontWeight.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 260 };
            title.Bind(TextBlock.TextProperty, new Binding(nameof(LibraryQueueEntry.Title)));
            var statusText = new TextBlock { FontSize = 11 };
            statusText.Bind(TextBlock.TextProperty, new Binding(nameof(LibraryQueueEntry.StatusText)));
            statusText.Bind(TextBlock.ForegroundProperty, new Binding(nameof(LibraryQueueEntry.Status)) { Converter = StatusBrush });
            var kind = new TextBlock { FontSize = 11, Foreground = Brush("VpTextSecondaryBrush"), VerticalAlignment = VerticalAlignment.Center };
            kind.Bind(TextBlock.TextProperty, new Binding(nameof(LibraryQueueEntry.KindLabel)));
            var bar = new ProgressBar { Height = 4, Minimum = 0, Maximum = 100 };
            bar.Bind(RangeBase.ValueProperty, new Binding(nameof(LibraryQueueEntry.Percent)));
            var stack = new StackPanel
            {
                Spacing = 4,
                Children =
                {
                    new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { glyph, title, kind } },
                    statusText,
                    bar,
                },
            };
            return stack;
        });

        var logText = new TextBox
        {
            IsReadOnly = true,
            FontSize = 11,
            AcceptsReturn = true,
            Height = 160,
            TextWrapping = TextWrapping.Wrap,
        };
        logText.Bind(TextBox.TextProperty, new Binding(nameof(LibraryViewModel.SelectedQueueEntry) + "." + nameof(LibraryQueueEntry.JoinedLogs)));
        var logPanel = new Border
        {
            CornerRadius = new CornerRadius(6),
            Margin = new Thickness(0, 8, 0, 0),
            Child = logText,
        };
        logPanel.Bind(IsVisibleProperty, new Binding(nameof(LibraryViewModel.SelectedQueueEntry)) { Converter = new FuncValueConverter<LibraryQueueEntry?, bool>(e => e is { HasLogs: true }) });

        var clear = new Button { MinHeight = 28, Padding = new Thickness(8, 4), Command = _vm.ClearQueueCommand };
        clear.Content = new TextBlock { Text = "Rensa kön", FontSize = 11 };
        var clearFinished = new Button { MinHeight = 28, Padding = new Thickness(8, 4), Command = _vm.ClearFinishedQueueEntriesCommand };
        clearFinished.Content = new TextBlock { Text = "Rensa slutförda", FontSize = 11 };
        var close = new Button { MinHeight = 28, Padding = new Thickness(8, 4), Command = _vm.ToggleQueuePanelCommand };
        close.Content = new TextBlock { Text = "Stäng", FontSize = 11 };

        var panel = new Border
        {
            CornerRadius = new CornerRadius(10),
            Background = Brush("VpSurfaceBrush"),
            BorderBrush = Brush("VpSurfaceStrokeBrush"),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(12),
            Width = 420,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 8, 16, 8),
            Child = new StackPanel
            {
                Spacing = 8,
                Children =
                {
                    new TextBlock { Text = "Laddningskön", FontSize = 14, FontWeight = FontWeight.SemiBold },
                    list,
                    logPanel,
                    new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Children = { clear, clearFinished, close } },
                },
            },
        };
        panel.Bind(IsVisibleProperty, new Binding(nameof(LibraryViewModel.QueuePanelOpen)));
        return panel;
    }

    // ── Helpers ─────────────────────────────────────────────────────────

    private static TextBlock Glyph(string code, double size, Brush? foreground = null) => new()
    {
        Text = code,
        FontFamily = GlyphFont,
        FontSize = size,
        Foreground = foreground ?? Brush("VpTextBrush"),
        VerticalAlignment = VerticalAlignment.Center,
    };

    private static readonly FontFamily GlyphFont = new("avares://VideoPiper.Avalonia/Assets/Fonts/segmdl2.ttf#Segoe MDL2 Assets");

    internal static Brush Brush(string key)
    {
        if (Application.Current?.Resources.TryGetResource(key, null, out var value) == true && value is Brush brush)
        {
            return brush;
        }
        return new SolidColorBrush(Color.Parse("#808080"));
    }
}