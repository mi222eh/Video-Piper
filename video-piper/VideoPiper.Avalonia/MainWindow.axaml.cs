using System;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using VideoPiper.Avalonia.Controls;
using VideoPiper.Models;

namespace VideoPiper.Avalonia;

public partial class MainWindow : Window
{
    private LibVlcPlayer _player = null!;

    public MainWindow()
    {
        InitializeComponent();

        _player = this.GetControl<LibVlcPlayer>("PlayerDock");

        StatusText.Text = "Redo. Klistra in en URL eller välj en fil.";
    }

    private async void OnLoadUrlClick(object? sender, RoutedEventArgs e)
    {
        var url = UrlInput.Text?.Trim();
        if (string.IsNullOrEmpty(url))
        {
            StatusText.Text = "Ange en URL i fältet.";
            return;
        }

        try
        {
            _player.Load(url, autoPlay: true);
            StatusText.Text = "Spelar upp: " + url;
        }
        catch (Exception ex)
        {
            StatusText.Text = "Fel: " + ex.Message;
        }
    }

    private async void OnLoadFileClick(object? sender, RoutedEventArgs e)
    {
        var topLevel = TopLevel.GetTopLevel(this);
        if (topLevel == null) return;

        var files = await topLevel.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Välj videofil",
            AllowMultiple = false,
            FileTypeFilter = new[]
            {
                new FilePickerFileType("Videofiler")
                {
                    Patterns = new[] { "*.mp4", "*.mkv", "*.avi", "*.webm", "*.mov", "*.wmv", "*.flv", "*.m4v" }
                },
                new FilePickerFileType("Alla filer") { Patterns = new[] { "*" } }
            }
        });

        if (files.Count > 0)
        {
            var filePath = files[0].Path.LocalPath;
            try
            {
                _player.Load(filePath, autoPlay: true);
                StatusText.Text = "Spelar upp: " + System.IO.Path.GetFileName(filePath);
            }
            catch (Exception ex)
            {
                StatusText.Text = "Fel: " + ex.Message;
            }
        }
    }

    private void OnClosePlayerClick(object? sender, RoutedEventArgs e)
    {
        _player.Stop();
        StatusText.Text = "Avspelare stängd.";
    }
}