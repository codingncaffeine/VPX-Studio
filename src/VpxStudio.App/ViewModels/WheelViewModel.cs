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

    /// <summary>The player's own best score on it.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasBest))]
    public partial string? Best { get; set; }

    public bool HasBest => Best is not null;

    /// <summary>What the player has reached on its game.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasReached), nameof(ReachedText))]
    public partial Reached Reached { get; set; }

    public bool HasReached => Reached.Total > 0;
    public string ReachedText => string.Create(CultureInfo.CurrentCulture, $"{Reached.Unlocked} of {Reached.Total} achievements");

    internal async Task ShowBestAsync(AppServices services)
    {
        var (scores, reached) = await Task.Run(() => (services.ScoresOf(Table), services.ReachedOn(Table, Game?.Id)));
        Best = scores is [var best, ..] ? "Your high score: " + best.Score.ToString("N0", CultureInfo.CurrentCulture) : null;
        Reached = reached;
    }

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
    private IControllerSource? _source;
    private MenuInput _input = new(null);
    private DateTime _deafUntil;
    private MenuAction? _held;
    private int _repeats;
    private int _pictures;
    private TableClip? _video;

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
        services.Pictures.Arrived += OnArrived;
        CloseCommand = new RelayCommand(() =>
        {
            // The first press only puts the result of the last game away.
            if (LastGame is not null)
            {
                LastGame = null;
                return;
            }

            CloseRequested?.Invoke();
        });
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
    }

    public IReadOnlyList<WheelItem> Items { get; }
    public bool HasNoTables => Items.Count == 0;
    public IAsyncRelayCommand PlayCommand { get; }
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

    /// <summary>What happened in the game that was just played. It goes away with the next turn of the wheel.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasLastGame))]
    public partial PlayCard? LastGame { get; set; }

    public bool HasLastGame => LastGame is not null;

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

    /// <summary>What went wrong.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasStatus))]
    public partial string? Status { get; set; }

    public bool HasStatus => !string.IsNullOrEmpty(Status);

    [ObservableProperty]
    public partial bool IsError { get; set; }

    /// <summary>Gets the pictures and videos that are missing. The view says how far it is.</summary>
    public ArtKeeper Pictures => _services.Pictures;

    /// <summary>True when a controller is plugged in, so that its buttons are shown and not the keys.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PlayKey), nameof(CloseKey), nameof(TurnKey))]
    public partial string? ControllerName { get; set; }

    private Controller? _controller;

    public string TurnKey => _controller?.ByRole("dpleft") is null ? "← →" : "D-pad";
    public string PlayKey => _controller?.ByRole("south")?.Name ?? "Enter";
    public string CloseKey => _controller?.ByRole("east")?.Name ?? "Esc";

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
        LastGame = null;
        Status = null;
        IsError = false;

        LoadWheels();
        _ = LoadPicturesAsync(wait: true);
        _ = Selected?.ShowBestAsync(_services);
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

        var width = VideoWidth;
        var clip = await Task.Run(() => TableClip.Find(_services, item.Table, width));
        if (clip is null)
        {
            return;
        }

        if (version != _pictures || IsPlaying || _closed.IsCancellationRequested)
        {
            clip.Dispose();
            return;
        }

        StopVideo();
        _video = clip;
        await clip.StartAsync((picture, angle) => (PlayfieldAngle, Playfield) = (angle, picture), () => FrameShown?.Invoke());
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
        LastGame = null;
        IsError = false;
        Status = null;
        StopListening();
        StopVideo();
        try
        {
            await item.Row.PlayCommand.ExecuteAsync(null);
            LastGame = item.Row.LastGame;
            _ = item.ShowBestAsync(_services);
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

    /// <summary>A table's pictures are there: they are shown at once when it is in sight.</summary>
    private void OnArrived(LocalTable table)
    {
        if (Items.FirstOrDefault(item => item.Table.TablePath == table.TablePath) is { Wheel: null } item)
        {
            item.Looked = false;
            LoadWheels();
        }

        if (Selected?.Table.TablePath == table.TablePath && !IsPlaying)
        {
            _ = LoadPicturesAsync(wait: false);
        }
    }

    public void Dispose()
    {
        _services.Pictures.Arrived -= OnArrived;
        _closed.Cancel();
        StopListening();
        StopVideo();
    }
}
