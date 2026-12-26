using System.Globalization;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using VpxStudio.App.Services;
using VpxStudio.Core.Catalog;

namespace VpxStudio.App.ViewModels;

/// <summary>One game in the grid. Its picture is fetched the first time the card is shown.</summary>
public sealed partial class GameCard : ObservableObject, IThumbnailHolder
{
    /// <summary>Decoded at one and a half times the card's width, so it stays sharp on a scaled display.</summary>
    private const int ThumbnailWidth = 256;

    private readonly Thumbnails _thumbnails;
    private readonly string? _previewUrl;
    private readonly string _made;
    private Bitmap? _thumbnail;
    private bool _requested;
    private bool _failed;

    public GameCard(CatalogGame game, Thumbnails thumbnails, Action<GameCard> view)
    {
        Game = game;
        _thumbnails = thumbnails;
        _previewUrl = game.PreviewUrl();
        Caption = _made = game.Year > 0
            ? $"{game.Manufacturer} · {game.Year.ToString(CultureInfo.InvariantCulture)}"
            : game.Manufacturer;
        ViewCommand = new RelayCommand(() => view(this));
    }

    public CatalogGame Game { get; }
    public string Name => Game.Name;

    /// <summary>The line under the name: who built the machine and when, or who made the table when the grid is in that order.</summary>
    [ObservableProperty]
    public partial string Caption { get; set; }

    public void ShowAuthor(TableAuthor? author) => Caption = author is null ? _made : "by " + author.Name;

    /// <summary>Gives the whole window to this game.</summary>
    public IRelayCommand ViewCommand { get; }

    [ObservableProperty]
    public partial bool IsSelected { get; set; }

    /// <summary>True when the user has a table of this game.</summary>
    [ObservableProperty]
    public partial bool IsInstalled { get; set; }

    /// <summary>True when one of the user's tables of this game has something to look at before playing.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(BadgeText))]
    public partial bool NeedsLook { get; set; }

    /// <summary>True when a newer version of one of the user's tables of this game is out.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(BadgeText))]
    public partial bool HasNewer { get; set; }

    /// <summary>True when one of the user's tables of this game is a favorite.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(BadgeText))]
    public partial bool IsFavorite { get; set; }

    public string BadgeText => (IsFavorite ? "★ " : "") + (NeedsLook ? "Needs a look" : HasNewer ? "Newer version" : "Installed");

    /// <summary>What the player has reached on it.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasReached), nameof(ReachedText), nameof(IsFinished))]
    public partial Reached Reached { get; set; }

    public bool HasReached => Reached.IsStarted;
    public bool IsFinished => Reached.IsFinished;
    public string ReachedText => $"{Reached.Unlocked}/{Reached.Total}";

    /// <summary>For a game the user has: when it was last played and for how long. Empty otherwise.</summary>
    [ObservableProperty]
    public partial string Played { get; set; } = "";

    /// <summary>True when there is no picture to wait for, so the card shows the game's name in its place.</summary>
    public bool HasNoPicture => _previewUrl is null || _failed;

    public Bitmap? Thumbnail
    {
        get
        {
            if (_thumbnail is null && !_requested && !_failed && _previewUrl is not null)
            {
                _requested = true;
                _thumbnails.Request(this, _previewUrl, ThumbnailWidth);
            }

            return _thumbnail;
        }
    }

    void IThumbnailHolder.SetThumbnail(Bitmap? bitmap, bool skipped)
    {
        _requested = false;
        _thumbnail = bitmap;
        if (bitmap is null && !skipped)
        {
            _failed = true;
            OnPropertyChanged(nameof(HasNoPicture));
        }

        // A card passed over while scrolling asks again here if it is still on screen.
        OnPropertyChanged(nameof(Thumbnail));
    }

    void IThumbnailHolder.ReleaseThumbnail()
    {
        _thumbnail = null;
        OnPropertyChanged(nameof(Thumbnail));
    }
}

/// <summary>One row of cards in the grid.</summary>
public sealed record CardRow(IReadOnlyList<GameCard> Cards);
