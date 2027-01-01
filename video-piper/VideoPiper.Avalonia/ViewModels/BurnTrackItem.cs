using System.ComponentModel;
using System.Runtime.CompilerServices;
using VideoPiper.Services;

namespace VideoPiper.Avalonia.ViewModels;

/// <summary>
/// One row in the burn track list: a library item converted to a burn candidate. The
/// selection is kept by the view model (a set of checked ids) so it survives a library
/// refresh; this record is one-way-rendered and lets rows raise change notifications
/// when the selection flips. Ported from VideoPiper/ViewModels/CdBurnViewModel.cs.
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