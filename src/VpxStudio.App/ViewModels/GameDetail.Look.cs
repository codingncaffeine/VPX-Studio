using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using VpxStudio.App.Services;
using VpxStudio.Core.Catalog;
using VpxStudio.Core.Library;
using VpxStudio.Core.Media;

namespace VpxStudio.App.ViewModels;

/// <summary>What a game's page looks like: the light behind it, the art of the user's own table, its video, and who made it.</summary>
public sealed partial class GameDetail
{
    private readonly AppServices _services;
    private TableClip? _clip;
    private bool _clipAllowed;
    private int _clipVersion;
    private int _clipWidth = 1280;
    private string? _clipFor;
    private string? _logoOf;
    private string? _backglassOf;
    private int _backglassVersion;

    /// <summary>The first picture in a handful of dots: stretched over the page, it is a soft light in the table's own colors.</summary>
    [ObservableProperty]
    public partial Bitmap? Backdrop { get; set; }

    /// <summary>The title art of the user's table, when it has any.</summary>
    [ObservableProperty]
    public partial Bitmap? Logo { get; set; }

    /// <summary>The backglass, behind the title at the top of the page: the user's own picture of it, or one from the lists.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasBackglass))]
    public partial Bitmap? Backglass { get; set; }

    /// <summary>True while the backglass is looked for. Its place is kept, so that the page doesn't move when it comes.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasBackglass))]
    public partial bool AwaitsBackglass { get; set; }

    public bool HasBackglass => Backglass is not null || AwaitsBackglass;

    /// <summary>The video of the user's table, which plays in the place of the first picture.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsClip), nameof(ShownCaption))]
    public partial Bitmap? Clip { get; set; }

    [ObservableProperty]
    public partial double ClipAngle { get; set; }

    public bool ShowsClip => Clip is not null && OnFirstPicture;

    /// <summary>What the page shows: a picture from the list, or the video of the user's own table.</summary>
    public string? ShownCaption => ShowsClip ? "Video of your table" : PictureCaption;

    /// <summary>The video has its next picture. It is in the same bitmap as the one before.</summary>
    public event Action? ClipMoved;

    /// <summary>Who made the user's table, or the newest one in the list. Each name leads to everything that person made.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasAuthors))]
    public partial IReadOnlyList<OtherPlace> Authors { get; set; } = [];

    public bool HasAuthors => Authors.Count > 0;

    private bool OnFirstPicture => Pictures.Count == 0 || _current == Pictures[0];

    /// <summary>Lets the video play while the page is in sight, and ends it when it no longer is.</summary>
    /// <param name="allowed">True while the page is in sight.</param>
    /// <param name="width">The most dots the video's pictures are to be wide.</param>
    public void AllowClip(bool allowed, int width)
    {
        _clipWidth = width;
        if (_clipAllowed != allowed)
        {
            _clipAllowed = allowed;
            _ = PlayClipAsync();
        }
    }

    private async Task PlayClipAsync()
    {
        var version = ++_clipVersion;
        _clip?.Dispose();
        _clip = null;
        OnPropertyChanged(nameof(ShowsClip));
        OnPropertyChanged(nameof(ShownCaption));
        if (!_clipAllowed || !OnFirstPicture || Installed.Count == 0)
        {
            return;
        }

        var tables = _services.Library.For(Game.Id);
        var width = _clipWidth;
        var clip = await Task.Run(() => tables.Select(table => TableClip.Find(_services, table, width)).FirstOrDefault(found => found is not null));
        if (version != _clipVersion)
        {
            clip?.Dispose();
            return;
        }

        if (clip is not null)
        {
            _clip = clip;
            await clip.StartAsync((picture, angle) => (ClipAngle, Clip) = (angle, picture), () => ClipMoved?.Invoke());
        }
    }

    /// <summary>Shows what goes with the user's tables of this game, or with none.</summary>
    private void ShowLook(IReadOnlyList<LocalTable> tables)
    {
        var names = tables.Select(table => _services.Library.VersionOf(table.TablePath)?.File.Authors).FirstOrDefault(authors => authors is { Count: > 0 })
            ?? Game.VpxTables().OrderByDescending(file => file.UpdatedAt).Select(file => file.Authors).FirstOrDefault(authors => authors is { Count: > 0 })
            ?? [];
        Authors = names.Where(name => !string.IsNullOrWhiteSpace(name)).Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(name => new OtherPlace(name.Trim(), new AsyncRelayCommand(() =>
            {
                _services.ShowAuthor(name);
                return Task.CompletedTask;
            })))
            .ToList();
        _ = ShowLogoAsync(tables);
        _ = ShowBackglassAsync(tables);
        if (tables.Count == 0)
        {
            Clip = null;
        }

        // Another table can have become the primary one, and it has a video of its own.
        var first = tables.FirstOrDefault()?.TablePath;
        var other = first != _clipFor;
        _clipFor = first;
        if ((other || (_clip is null) == (tables.Count > 0)) && _clipAllowed)
        {
            _ = PlayClipAsync();
        }
    }

    private async Task ShowLogoAsync(IReadOnlyList<LocalTable> tables)
    {
        var known = _logoOf;
        var (file, logo) = await Task.Run(() =>
        {
            var found = tables.Select(table => TableArt.Find(table, TableArt.Wheel)).FirstOrDefault(path => path is not null);
            if (found is null || found == known)
            {
                return (found, (Bitmap?)null);
            }

            try
            {
                using var stream = File.OpenRead(found);
                return (found, Bitmap.DecodeToWidth(stream, 480));
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
            {
                // A damaged picture is shown as a missing one.
                return (found, null);
            }
        });
        if (file is null || logo is not null)
        {
            (_logoOf, Logo) = (file, logo);
        }
    }

    private async Task ShowBackglassAsync(IReadOnlyList<LocalTable> tables)
    {
        var version = ++_backglassVersion;
        var known = _backglassOf;
        var listed = Newest(Game.B2sFiles).Select(file => file.ImgUrl).FirstOrDefault(url => !string.IsNullOrEmpty(url));
        AwaitsBackglass = Backglass is null && (listed is not null || tables.Count > 0);
        var (source, picture) = await Task.Run(() => FindBackglassAsync(tables, listed, known));
        if (version != _backglassVersion)
        {
            return;
        }

        if (source is null || source != known)
        {
            (_backglassOf, Backglass) = (source, picture);
        }

        AwaitsBackglass = false;
    }

    /// <summary>
    /// The user's own picture of the backglass, the table list's, or the picture list's, and where it is from. There is
    /// no picture with it when it is the one the page has already. Called on a worker.
    /// </summary>
    private async Task<(string? Source, Bitmap? Picture)> FindBackglassAsync(IReadOnlyList<LocalTable> tables, string? listed, string? known)
    {
        if (tables.Select(table => TableArt.Find(table, TableArt.Backglass)).FirstOrDefault(path => path is not null) is { } own)
        {
            if (own == known)
            {
                return (own, null);
            }

            try
            {
                using var stream = File.OpenRead(own);
                return (own, Bitmap.DecodeToWidth(stream, 1920));
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
            {
                // A damaged picture is as good as none: the lists may have one.
            }
        }

        if (listed is not null)
        {
            if (listed == known)
            {
                return (listed, null);
            }

            if (await _services.Thumbnails.DecodeAsync(listed).ConfigureAwait(false) is { } picture)
            {
                return (listed, picture);
            }
        }

        try
        {
            if ((await _services.MediaAsync().ConfigureAwait(false)).Find(Game.Id, "1k/bg")?.Url is { } other)
            {
                return other == known ? (other, null) : await _services.Thumbnails.DecodeAsync(other).ConfigureAwait(false) is { } picture ? (other, picture) : (null, null);
            }
        }
        catch (Exception error) when (error is HttpRequestException or IOException or UnauthorizedAccessException or System.Text.Json.JsonException or OperationCanceledException)
        {
            // Without the list there is no picture, and the page does without one.
        }

        return (null, null);
    }

    /// <summary>Makes the light behind the page from its first picture. Called on a worker.</summary>
    private void Light(Bitmap picture)
    {
        const int across = 20;
        var size = new PixelSize(across, Math.Clamp(across * picture.PixelSize.Height / Math.Max(1, picture.PixelSize.Width), 8, 60));
        var small = picture.CreateScaledBitmap(size, BitmapInterpolationMode.HighQuality);
        Dispatcher.UIThread.Post(() => Backdrop = small);
    }
}
