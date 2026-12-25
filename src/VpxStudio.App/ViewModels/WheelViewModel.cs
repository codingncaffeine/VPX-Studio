using System.Globalization;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using VpxStudio.App.Services;
using VpxStudio.Core.Catalog;
using VpxStudio.Core.Controls;
using VpxStudio.Core.Library;
using VpxStudio.Core.Media;

namespace VpxStudio.App.ViewModels;

/// <summary>One table on the wheel.</summary>
public sealed partial class WheelItem : ObservableObject
{
    public WheelItem(LocalTable table, CatalogGame? game, bool several, AppServices services)
    {
        Table = table;
        Game = game;
        Row = new LocalTableRow(services, table);

        // A table the list doesn't know goes by what its file name says.
        var parsed = TableNameParser.Parse(table.Name);
        Name = game?.Name ?? (parsed.Title.Length > 0 ? parsed.Title : table.Name);
        var year = game?.Year ?? parsed.Year;
        Caption = string.Join(" · ", new[]
        {
            game?.Manufacturer ?? parsed.Manufacturer,
            year is > 0 and var known ? known.ToString(CultureInfo.InvariantCulture) : null,
            several ? table.Name : null,
        }.Where(part => !string.IsNullOrWhiteSpace(part)));
        ShowPlayed(table, services);
    }

    public LocalTable Table { get; }
    public CatalogGame? Game { get; }
    public LocalTableRow Row { get; }
    public string Name { get; }
    public string Caption { get; }

    /// <summary>When it was last played and for how long.</summary>
    [ObservableProperty]
    public partial string Played { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNoWheel))]
    public partial Bitmap? Wheel { get; set; }

    /// <summary>True while the table's name stands in for its wheel.</summary>
    public bool HasNoWheel => Wheel is null;

    /// <summary>True once its wheel has been looked for on the disk, until it is let go or a new one arrives.</summary>
    internal bool Looked { get; set; }

    internal void ShowPlayed(LocalTable table, AppServices services) => Played = PlayedText.Long(table.Stats, services.Now());
}

/// <summary>The wheel view: every installed table on a wheel over the whole screen, for the keyboard, a controller or the mouse.</summary>
public sealed partial class WheelViewModel : ObservableObject, IDisposable
{
    /// <summary>Wheels are loaded this far to each side of the chosen one, and let go beyond twice that.</summary>
    private const int Near = 8;
    private const int WheelWidth = 420;

    private readonly AppServices _services;
    private readonly CancellationTokenSource _closed = new();
    private readonly DispatcherTimer _repeat = new();
    private readonly HashSet<string> _asked = new(StringComparer.Ordinal);
    private IControllerSource? _source;
    private MenuInput _input = new(null);
    private DateTime _deafUntil;
    private MenuAction? _held;
    private int _repeats;
    private int _pictures;
    private int _counts;
    private IVideoSource? _video;

    public WheelViewModel(AppServices services, string? startAt = null)
    {
        _services = services;
        var library = services.Library;
        Items = library.Tables.Concat(library.Unmatched)
            .Select(table => (Table: table, Game: library.GameOf(table.TablePath)))
            .Select(one => new WheelItem(one.Table, one.Game, one.Game is { } game && library.For(game.Id).Count > 1, services))
            .OrderBy(item => item.Name, StringComparer.OrdinalIgnoreCase).ThenBy(item => item.Table.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
        PlayCommand = new AsyncRelayCommand(PlayAsync, () => Selected is not null);
        GetPicturesCommand = new AsyncRelayCommand(GetPicturesAsync);
        CloseCommand = new RelayCommand(() => CloseRequested?.Invoke());
        _repeat.Tick += (_, _) => Repeat();

        // It opens on the table it was asked for, else on the one played last.
        var start = Items.ToList().FindIndex(item => item.Table.TablePath == startAt);
        if (start < 0 && Items.Count > 0)
        {
            var last = Items.Max(item => item.Table.Stats.LastPlayed);
            start = last is null ? 0 : Items.ToList().FindIndex(item => item.Table.Stats.LastPlayed == last);
        }

        SelectedIndex = start;
        OnSelectedIndexChanged(start);
        CountMissing();
    }

    public IReadOnlyList<WheelItem> Items { get; }
    public bool HasNoTables => Items.Count == 0;
    public IAsyncRelayCommand PlayCommand { get; }
    public IAsyncRelayCommand GetPicturesCommand { get; }
    public IRelayCommand CloseCommand { get; }

    /// <summary>The view is to close.</summary>
    public event Action? CloseRequested;

    /// <summary>Visual Pinball is closed again, so the view wants to be in front.</summary>
    public event Action? CameBack;

    /// <summary>The playfield's video has its next picture. It is in the same bitmap as the one before.</summary>
    public event Action? FrameShown;

    /// <summary>The most dots a video's pictures are wide: about as many as the screen shows of them.</summary>
    public int VideoWidth { get; set; } = 1280;

    /// <summary>How long a table has to stay chosen before its video begins.</summary>
    public TimeSpan VideoDelay { get; set; } = TimeSpan.FromMilliseconds(300);

    /// <summary>How long after a controller is found its buttons are passed over: one held down from before is no press.</summary>
    public TimeSpan Settling { get; set; } = TimeSpan.FromMilliseconds(250);

    [ObservableProperty]
    public partial int SelectedIndex { get; set; } = -1;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PlaceText))]
    public partial WheelItem? Selected { get; set; }

    public string PlaceText => Selected is null ? "" : string.Create(CultureInfo.CurrentCulture, $"{SelectedIndex + 1:N0} of {Items.Count:N0}");

    [ObservableProperty]
    public partial Bitmap? Backglass { get; set; }

    [ObservableProperty]
    public partial Bitmap? Playfield { get; set; }

    /// <summary>How far the playfield's picture has to be turned to stand upright.</summary>
    [ObservableProperty]
    public partial double PlayfieldAngle { get; set; }

    [ObservableProperty]
    public partial bool IsPlaying { get; set; }

    /// <summary>What went wrong or how far something is.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasStatus))]
    public partial string? Status { get; set; }

    public bool HasStatus => !string.IsNullOrEmpty(Status);

    [ObservableProperty]
    public partial bool IsError { get; set; }

    /// <summary>The offer to download pictures, or null when every table has a wheel.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(OffersPictures))]
    public partial string? PicturesText { get; set; }

    public bool OffersPictures => PicturesText is not null && !IsGettingPictures;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(OffersPictures))]
    public partial bool IsGettingPictures { get; set; }

    /// <summary>True when a controller is plugged in, so that its buttons are shown and not the keys.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PlayKey), nameof(CloseKey), nameof(PicturesKey), nameof(TurnKey))]
    public partial string? ControllerName { get; set; }

    private Controller? _controller;

    public string TurnKey => _controller?.ByRole("dpleft") is null ? "← →" : "D-pad";
    public string PlayKey => _controller?.ByRole("south")?.Name ?? "Enter";
    public string CloseKey => _controller?.ByRole("east")?.Name ?? "Esc";
    public string PicturesKey => _controller?.ByRole("north")?.Name ?? "F5";

    /// <summary>Starts listening to the controllers.</summary>
    public async Task ListenAsync()
    {
        if (_source is not null || _closed.IsCancellationRequested)
        {
            return;
        }

        try
        {
            var program = _services.Settings.Read(settings => settings.VisualPinballPath);
            var (settings, source) = await Task.Run(() => (_services.FindControlsFile() is { } file ? ControlSettings.Load(file) : null, _services.OpenControllers(program)));
            if (source is null)
            {
                return;
            }

            if (_closed.IsCancellationRequested || IsPlaying || _source is not null)
            {
                source.Dispose();
                return;
            }

            _source = source;
            _input = new MenuInput(settings);
            source.Changed += OnChanged;
            source.Input += OnInput;
            await Task.Run(source.Start);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            // The keyboard and the mouse still work.
        }

        void OnChanged(IReadOnlyList<Controller> all) => Dispatcher.UIThread.Post(() =>
        {
            _input.SetControllers(all);
            _deafUntil = DateTime.UtcNow + Settling;
            Release();
            _controller = all.FirstOrDefault(one => one.ByRole("south") is not null);
            ControllerName = (_controller ?? all.FirstOrDefault())?.DisplayName;
        });
        void OnInput(ControllerInput input) => Dispatcher.UIThread.Post(() =>
        {
            foreach (var press in _input.Take(input))
            {
                Press(press);
            }
        });
    }

    /// <summary>Stops listening, so that a game has the controllers to itself.</summary>
    private void StopListening()
    {
        Release();
        _source?.Dispose();
        _source = null;
    }

    private void Press(MenuPress press)
    {
        if (_source is null || IsPlaying)
        {
            return;
        }

        if (!press.Down)
        {
            if (_held == press.Action)
            {
                Release();
            }

            return;
        }

        if (DateTime.UtcNow < _deafUntil)
        {
            return;
        }

        switch (press.Action)
        {
            case MenuAction.Accept:
                PlayCommand.Execute(null);
                break;
            case MenuAction.Back:
                CloseCommand.Execute(null);
                break;
            case MenuAction.More:
                GetPicturesCommand.Execute(null);
                break;
            default:
                _held = press.Action;
                _repeats = 0;
                Step(press.Action);
                _repeat.Interval = TimeSpan.FromMilliseconds(380);
                _repeat.Start();
                break;
        }
    }

    /// <summary>A direction held down keeps turning the wheel, faster after a while.</summary>
    private void Repeat()
    {
        if (_held is not { } action)
        {
            _repeat.Stop();
            return;
        }

        _repeats++;
        _repeat.Interval = TimeSpan.FromMilliseconds(action is MenuAction.PageLeft or MenuAction.PageRight ? 260 : _repeats > 12 ? 70 : 130);
        Step(action);
    }

    private void Release()
    {
        _held = null;
        _repeat.Stop();
    }

    private void Step(MenuAction action) => Move(action switch
    {
        MenuAction.Left => -1,
        MenuAction.Right => 1,
        MenuAction.PageLeft => -Page,
        _ => Page,
    });

    /// <summary>How far a page turns the wheel.</summary>
    public int Page => Math.Clamp(Items.Count / 6, 1, 10);

    /// <summary>Turns the wheel. It goes round at both ends.</summary>
    public void Move(int by)
    {
        if (Items.Count > 0 && !IsPlaying)
        {
            SelectedIndex = (((SelectedIndex + by) % Items.Count) + Items.Count) % Items.Count;
        }
    }

    /// <summary>Goes to the next table that begins with a letter, and round to the first of them.</summary>
    public void JumpTo(char letter)
    {
        for (var step = 1; step <= Items.Count; step++)
        {
            var index = (SelectedIndex + step) % Items.Count;
            if (Items[index].Name.StartsWith(letter.ToString(), StringComparison.OrdinalIgnoreCase))
            {
                Move(index - SelectedIndex);
                return;
            }
        }
    }

    partial void OnSelectedIndexChanged(int value)
    {
        Selected = value >= 0 && value < Items.Count ? Items[value] : null;
        OnPropertyChanged(nameof(PlaceText));
        if (!IsGettingPictures)
        {
            Status = null;
            IsError = false;
        }

        LoadWheels();
        _ = LoadPicturesAsync(wait: true);
    }

    private void LoadWheels()
    {
        for (var index = 0; index < Items.Count; index++)
        {
            var away = Math.Abs(index - SelectedIndex);
            away = Math.Min(away, Items.Count - away);
            var item = Items[index];
            if (away > Near * 2)
            {
                item.Wheel = null;
                item.Looked = false;
            }
            else if (away <= Near && !item.Looked)
            {
                item.Looked = true;
                _ = LoadWheelAsync(item);
            }
        }
    }

    private static async Task LoadWheelAsync(WheelItem item)
    {
        var wheel = await Task.Run(() => TableArt.Find(item.Table, TableArt.Wheel) is { } file ? Decode(file, WheelWidth) : null);
        if (item.Looked && wheel is not null)
        {
            item.Wheel = wheel;
        }
    }

    /// <summary>Shows the chosen table's backglass and playfield. While the wheel is turning, only the one it stops at is loaded.</summary>
    private async Task LoadPicturesAsync(bool wait)
    {
        var version = ++_pictures;
        StopVideo();
        if (Selected is not { } item)
        {
            return;
        }

        if (wait)
        {
            await Task.Delay(120);
            if (version != _pictures)
            {
                return;
            }
        }

        var (backglass, playfield, angle) = await Task.Run(async () =>
        {
            var back = TableArt.Find(item.Table, TableArt.Backglass) is { } file ? Decode(file, 1280) : null;
            if (TableArt.Find(item.Table, TableArt.Playfield) is { } own && Decode(own, 1280) is { } field)
            {
                // Front ends keep the playfield as a cabinet's screen shows it, lying on its side with the flippers on the right.
                return (back, field, field.PixelSize.Width > field.PixelSize.Height ? 90d : 0d);
            }

            // Without one of its own, the table list's picture is shown.
            return (back, item.Game?.PreviewUrl() is { } url ? await _services.Thumbnails.DecodeAsync(url, 720) : null, 0d);
        });
        if (version == _pictures)
        {
            (Backglass, PlayfieldAngle, Playfield) = (backglass, angle, playfield);
            await Task.Delay(wait ? VideoDelay : TimeSpan.Zero);
            await PlayVideoAsync(item, version);
        }
    }

    /// <summary>Plays the chosen table's video in the place of its playfield's picture, which stays until the video has begun.</summary>
    private async Task PlayVideoAsync(WheelItem item, int version)
    {
        if (version != _pictures || IsPlaying)
        {
            return;
        }

        var (program, width) = (_services.Settings.Read(settings => settings.VisualPinballPath), VideoWidth);
        var source = await Task.Run(() => TableArt.FindVideo(item.Table, TableArt.Playfield) is { } file ? _services.FindVideoPlayer(program)?.Invoke(file, width) : null);
        if (source is null)
        {
            return;
        }

        if (version != _pictures || IsPlaying || _closed.IsCancellationRequested)
        {
            source.Dispose();
            return;
        }

        StopVideo();
        _video = source;
        WriteableBitmap? bitmap = null;
        source.Frame += frame =>
        {
            var begins = bitmap is null;
            bitmap ??= new WriteableBitmap(new PixelSize(frame.Width, frame.Height), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Opaque);
            Copy(frame, bitmap);
            Dispatcher.UIThread.Post(() =>
            {
                if (_video != source)
                {
                    return;
                }

                if (begins)
                {
                    (PlayfieldAngle, Playfield) = (frame.Width > frame.Height ? 90 : 0, bitmap);
                }

                FrameShown?.Invoke();
            });
        };
        try
        {
            await Task.Run(source.Start);
        }
        catch (Exception error) when (error is IOException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            // The picture stays.
        }

        static void Copy(VideoFrame frame, WriteableBitmap bitmap)
        {
            if (bitmap.PixelSize != new PixelSize(frame.Width, frame.Height) || !MemoryMarshal.TryGetArray(frame.Pixels, out var pixels))
            {
                return;
            }

            using var to = bitmap.Lock();
            for (var row = 0; row < frame.Height; row++)
            {
                Marshal.Copy(pixels.Array!, pixels.Offset + (row * frame.Width * 4), to.Address + (row * to.RowBytes), frame.Width * 4);
            }
        }
    }

    private void StopVideo()
    {
        _video?.Dispose();
        _video = null;
    }

    private static Bitmap? Decode(string file, int width)
    {
        try
        {
            using var stream = File.OpenRead(file);
            return Bitmap.DecodeToWidth(stream, width);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
        {
            // A damaged picture is shown as a missing one.
            return null;
        }
    }

    private async Task PlayAsync()
    {
        if (Selected is not { } item || IsPlaying)
        {
            return;
        }

        IsPlaying = true;
        IsError = false;
        Status = null;
        StopListening();
        StopVideo();
        try
        {
            await item.Row.PlayCommand.ExecuteAsync(null);
            IsError = item.Row.IsError;
            Status = item.Row.IsError ? item.Row.Status : null;
            if (_services.Library.Tables.Concat(_services.Library.Unmatched).FirstOrDefault(table => table.TablePath == item.Table.TablePath) is { } now)
            {
                item.ShowPlayed(now, _services);
            }
        }
        finally
        {
            IsPlaying = false;
        }

        CameBack?.Invoke();
        _ = PlayVideoAsync(item, _pictures);
        await ListenAsync();
    }

    /// <summary>The tables a video can be downloaded for. None when there is nothing to play it with.</summary>
    private Task<IReadOnlySet<string>> LackingVideoAsync(IReadOnlyList<(LocalTable Table, CatalogGame Game)> tables)
    {
        var program = _services.Settings.Read(settings => settings.VisualPinballPath);
        return Task.Run(async () => _services.FindVideoPlayer(program) is null ? new HashSet<string>() : await _services.Art.LackingVideoAsync(tables, _closed.Token));
    }

    private void CountMissing()
    {
        var version = ++_counts;
        var tables = Items.Where(item => item.Game is not null && !_asked.Contains(item.Table.TablePath)).Select(item => (item.Table, item.Game!)).ToList();
        _ = CountAsync();

        async Task CountAsync()
        {
            var pictures = await Task.Run(() => tables.Where(one => TableArt.Find(one.Table, TableArt.Wheel) is null).Select(one => one.Table.TablePath).ToHashSet(StringComparer.Ordinal));
            Offer(pictures.Count, pictures.Count > 0 ? "pictures" : null);

            // The list of videos may have to be downloaded first, so the pictures don't wait for it.
            try
            {
                var videos = await LackingVideoAsync(tables);
                if (videos.Count > 0)
                {
                    Offer(pictures.Union(videos).Count(), pictures.Count > 0 ? "pictures and videos" : "videos");
                }
            }
            catch (OperationCanceledException)
            {
                // The view was closed.
            }
        }

        void Offer(int count, string? what)
        {
            if (version == _counts)
            {
                PicturesText = what is null ? null : string.Create(CultureInfo.CurrentCulture, $"Get {what} for {count:N0} {(count == 1 ? "table" : "tables")}");
            }
        }
    }

    /// <summary>Downloads the wheel, playfield, backglass and video of every table that has some missing, starting with the ones in sight.</summary>
    private async Task GetPicturesAsync()
    {
        if (IsPlaying)
        {
            return;
        }

        var wanted = Items.Where(item => item.Game is not null)
            .OrderBy(item => Math.Abs(Items.ToList().IndexOf(item) - SelectedIndex))
            .Select(item => (item.Table, item.Game!)).ToList();
        IReadOnlySet<string> lacking;
        try
        {
            lacking = await LackingVideoAsync(wanted);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        wanted = await Task.Run(() => wanted.Where(one => lacking.Contains(one.Table.TablePath) || TableArt.Missing(one.Table).Count > 0).ToList());
        IsError = false;
        if (wanted.Count == 0)
        {
            Status = "Every table has its pictures.";
            return;
        }

        IsGettingPictures = true;
        Status = string.Create(CultureInfo.CurrentCulture, $"Getting pictures… 0 of {wanted.Count:N0} tables");
        var progress = new Progress<ArtProgress>(OnProgress);
        try
        {
            var result = await Task.Run(() => _services.Art.FetchAsync(wanted, progress, lacking.Count > 0, _closed.Token), _closed.Token);
            _asked.UnionWith(wanted.Select(one => one.Table.TablePath));
            var parts = new[]
            {
                result.Added == 0 ? "No new pictures were found."
                    : result.Videos > 0 ? Count(result.Added, "table has new pictures or a new video.", "tables have new pictures or a new video.")
                    : Count(result.Added, "table has new pictures.", "tables have new pictures."),
                result.Without > 0 ? Count(result.Without, "table has no wheel to download.", "tables have no wheel to download.") : null,
                result.Failed > 0 ? Count(result.Failed, "table's pictures could not be downloaded.", "tables' pictures could not be downloaded.") : null,
                result.Problem,
            };
            IsGettingPictures = false;
            IsError = result.Failed > 0 || result.Problem is not null;
            Status = string.Join(" ", parts.Where(part => part is not null));
            CountMissing();
        }
        catch (OperationCanceledException)
        {
            // The view was closed. What had arrived stays.
        }
        catch (InvalidOperationException error)
        {
            IsError = true;
            Status = error.Message;
        }
        finally
        {
            IsGettingPictures = false;
        }

        static string Count(int count, string one, string more) => string.Create(CultureInfo.CurrentCulture, $"{count:N0} {(count == 1 ? one : more)}");
    }

    private void OnProgress(ArtProgress step)
    {
        if (!IsGettingPictures)
        {
            return;
        }

        Status = string.Create(CultureInfo.CurrentCulture, $"Getting pictures… {step.Done:N0} of {step.Total:N0} tables");
        if (Items.FirstOrDefault(item => item.Table.TablePath == step.Table.TablePath) is { Wheel: null } item)
        {
            item.Looked = false;
            LoadWheels();
        }

        if (Selected?.Table.TablePath == step.Table.TablePath)
        {
            _ = LoadPicturesAsync(wait: false);
        }
    }

    public void Dispose()
    {
        _closed.Cancel();
        StopListening();
        StopVideo();
    }
}
