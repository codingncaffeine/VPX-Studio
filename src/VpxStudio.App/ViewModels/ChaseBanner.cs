using System.Globalization;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using VpxStudio.Core.Play;

namespace VpxStudio.App.ViewModels;

/// <summary>
/// Says during a game that a score is about to be beaten, and that it has been. It comes up once for each score in a game,
/// and its bar follows the game for as long as it is there.
/// </summary>
public sealed partial class ChaseBanner : ObservableObject
{
    /// <summary>The empty part of the picture to the left of the bar, and the bar itself, in the picture's own size.</summary>
    private const double BarStart = 245, BarLength = 732;

    private static readonly TimeSpan Stay = TimeSpan.FromSeconds(6), StayWhenNextWaits = TimeSpan.FromSeconds(3);

    private readonly DispatcherTimer _timer = new();
    private readonly System.Diagnostics.Stopwatch _open = new();
    private (int Game, long Score, bool IsBeaten, int Step)? _shown;
    private ChaseNews? _next;

    public ChaseBanner()
    {
        _timer.Tick += (_, _) => Next();
    }

    [ObservableProperty]
    public partial bool IsShowing { get; private set; }

    [ObservableProperty]
    public partial string Heading { get; private set; } = "";

    [ObservableProperty]
    public partial string Name { get; private set; } = "";

    [ObservableProperty]
    public partial string Text { get; private set; } = "";

    [ObservableProperty]
    public partial string? Place { get; private set; }

    /// <summary>True when the score is only the player's own best, so that it has no place on the machine's list.</summary>
    [ObservableProperty]
    public partial bool HasNoPlace { get; private set; }

    /// <summary>The picture of the friend whose score it is.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasAvatar), nameof(HasPlace))]
    public partial int? Avatar { get; private set; }

    public bool HasAvatar => Avatar is not null;
    public bool HasPlace => !HasAvatar;

    /// <summary>How much of the picture with the full bar is to be seen.</summary>
    [ObservableProperty]
    public partial double BarWidth { get; private set; }

    /// <summary>Takes what is new about the game. Null when there is nothing to say.</summary>
    public void Show(ChaseNews? news)
    {
        if (news is null)
        {
            return;
        }

        if (KeyOf(news) == _shown)
        {
            if (IsShowing)
            {
                Fill(news);
            }
        }
        else if (IsShowing && _shown is { IsBeaten: true } && !news.IsBeaten)
        {
            // What was achieved stays up before the next score is talked about.
            if (_next is null)
            {
                Start(StayWhenNextWaits - _open.Elapsed);
            }

            _next = news;
        }
        else
        {
            Open(news);
        }
    }

    public void Clear()
    {
        _timer.Stop();
        _next = null;
        _shown = null;
        IsShowing = false;
    }

    /// <summary>The banner comes up once for each step of a chase, and once more when the score is beaten.</summary>
    private static (int, long, bool, int) KeyOf(ChaseNews news) => (news.Game, news.Target.Score, news.IsBeaten, news.IsBeaten ? 0 : news.Step);

    private void Next()
    {
        _timer.Stop();
        IsShowing = false;
        if (_next is { } next)
        {
            _next = null;
            Open(next);
        }
    }

    private void Open(ChaseNews news)
    {
        _next = null;
        _shown = KeyOf(news);
        Fill(news);
        IsShowing = true;
        _open.Restart();
        Start(Stay);
    }

    private void Start(TimeSpan time)
    {
        _timer.Stop();
        _timer.Interval = time > TimeSpan.Zero ? time : TimeSpan.FromMilliseconds(1);
        _timer.Start();
    }

    private void Fill(ChaseNews news)
    {
        var target = news.Target;
        Heading = news.IsBeaten ? "SCORE BEATEN" : news.Step switch { <= 1 => "HALFWAY THERE", 2 => "CLOSING IN", _ => "ALMOST THERE" };
        Name = target.Online is { } online ? NameOf(target, online) : target.IsOwnBest ? "Your best score" : target.Goal is { } goal ? $"Goal: {goal}" : target.Initials is { } who ? $"{who}'s score" : target.Place == 1 ? "The best score" : $"The number {target.Place} score";
        Text = news.IsBeaten
            ? target.Online is not null || target.IsOwnBest || target.Goal is not null ? "Finish the game to make it count." : target.Place == 1 ? "Nobody has done better on this machine." : $"You passed {Number(target.Score)}."
            : target.Score == news.Score ? "One more point beats it." : $"{Number(target.Score - news.Score + (target.Goal is null ? 0 : 1))} points to go";
        Place = target.Place is { } place ? "#" + place.ToString(CultureInfo.InvariantCulture) : null;
        Avatar = target.Online is { IsFriend: true } friend ? friend.Avatar : null;
        HasNoPlace = target.Place is null && Avatar is null;
        BarWidth = BarStart + (BarLength * news.Progress);
    }

    /// <summary>A friend is somebody, and the others are a place to take.</summary>
    private static string NameOf(ScoreToBeat target, OnlineRival rival) => rival.IsFriend
        ? (target.Initials is { } who ? $"{who}'s score" : "A friend's score") + (target.Place == 1 ? " (first online)" : "")
        : target.Place switch { 1 => "First place online", 50 => "The online leaderboard", var place => $"The online top {place}" };

    private static string Number(long value) => value.ToString("N0", CultureInfo.CurrentCulture);
}
