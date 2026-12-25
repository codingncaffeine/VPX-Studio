using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using VpxStudio.App.Services;

namespace VpxStudio.App.ViewModels;

/// <summary>One of a game's pictures, in the row under the large one.</summary>
public sealed partial class TablePicture : ObservableObject, IThumbnailHolder
{
    private const int ThumbnailWidth = 128;

    private readonly Thumbnails _thumbnails;
    private Bitmap? _thumbnail;
    private bool _requested;

    public TablePicture(string url, string caption, Thumbnails thumbnails, Action<TablePicture> show)
    {
        Url = url;
        Caption = caption;
        _thumbnails = thumbnails;
        ShowCommand = new RelayCommand(() => show(this));
    }

    public string Url { get; }

    /// <summary>What the picture is of: a table's version and who made it, or a backglass.</summary>
    public string Caption { get; }
    public IRelayCommand ShowCommand { get; }

    /// <summary>True for the one shown large.</summary>
    [ObservableProperty]
    public partial bool IsCurrent { get; set; }

    public Bitmap? Thumbnail
    {
        get
        {
            if (_thumbnail is null && !_requested)
            {
                _requested = true;
                _thumbnails.Request(this, Url, ThumbnailWidth);
            }

            return _thumbnail;
        }
    }

    void IThumbnailHolder.SetThumbnail(Bitmap? bitmap, bool skipped)
    {
        // One that could not be had is not asked for again.
        _requested = !skipped;
        _thumbnail = bitmap;
        OnPropertyChanged(nameof(Thumbnail));
    }

    void IThumbnailHolder.ReleaseThumbnail()
    {
        _requested = false;
        _thumbnail = null;
        OnPropertyChanged(nameof(Thumbnail));
    }
}
