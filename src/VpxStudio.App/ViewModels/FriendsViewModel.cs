using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using VpxStudio.App.Services;
using VpxStudio.Core.Library;
using VpxStudio.Core.Media;
using VpxStudio.Core.Online;

namespace VpxStudio.App.ViewModels;

/// <summary>A friend to pick, or everyone at once.</summary>
public sealed partial class FriendChoice(OnlineFriend? friend, IRelayCommand command) : ObservableObject
{
    public OnlineFriend? Friend => friend;
    public string Name => friend?.Initials ?? "Everyone";
    public int? Avatar => friend?.Avatar;
    public bool HasAvatar => friend is not null;
    public string? Tip => friend?.PlaceName;
    public IRelayCommand Command => command;

    [ObservableProperty]
    public partial bool IsPicked { get; set; }
}

/// <summary>One player's best score on a table.</summary>
public sealed class FriendScoreRow(int place, string name, int? avatar, long? score, bool isYou)
{
    public string Place { get; } = score is null ? "" : place.ToString(CultureInfo.CurrentCulture);
    public string Name { get; } = name;
    public int? Avatar { get; } = avatar;
    public string Score { get; } = score?.ToString("N0", CultureInfo.CurrentCulture) ?? "No score yet";
    public bool IsYou { get; } = isYou;
}

/// <summary>A table the player and their friends know, with everyone's best score.</summary>
public sealed class FriendTable
{
    /// <summary>How many of the best scores are listed. The player's own is always there.</summary>
    private const int MostRows = 5;

    /// <param name="scores">The friends' scores.</param>
    public FriendTable(string id, string name, string? wheel, long? own, int? avatar, IReadOnlyList<(OnlineFriend Friend, long Score)> scores, Action<string> open)
    {
        (Name, Wheel) = (name, wheel);
        OpenCommand = new RelayCommand(() => open(id));

        // Of two equal scores the player's own comes first, so that nobody is told to be behind by nothing.
        var all = scores.Select(one => (one.Friend.Initials, one.Friend.Avatar, Score: (long?)one.Score, IsYou: false))
            .Append(("You", avatar, own, true)).OrderByDescending(one => one.Item3 ?? -1).ThenByDescending(one => one.Item4)
            .Select((one, index) => new FriendScoreRow(index + 1, one.Item1, one.Item2, one.Item3, one.Item4)).ToList();
        Rows = all.Where((row, index) => index < MostRows || row.IsYou).ToList();

        var ahead = scores.Where(one => one.Score > (own ?? 0)).OrderBy(one => one.Score).FirstOrDefault();
        var behind = scores.OrderByDescending(one => one.Score).First();
        IsPlayed = own is not null;
        IsLeading = IsPlayed && ahead.Friend is null;
        Gap = own is not > 0 || IsLeading ? 0 : (double)(ahead.Score - own.Value) / own.Value;
        News = !IsPlayed ? "You haven't finished a game here yet."
            : ahead.Friend is { } next ? $"{Number(ahead.Score - own!.Value)} more to pass {next.Initials}"
            : own == behind.Score ? $"You and {behind.Friend.Initials} are tied." : $"You lead by {Number(own!.Value - behind.Score)}.";
    }

    public string Name { get; }
    public string? Wheel { get; }
    public IReadOnlyList<FriendScoreRow> Rows { get; }
    public string News { get; }
    public bool IsPlayed { get; }
    public bool IsLeading { get; }

    /// <summary>How far away the next friend is, as a part of the player's own score.</summary>
    public double Gap { get; }
    public IRelayCommand OpenCommand { get; }

    private static string Number(long value) => value.ToString("N0", CultureInfo.CurrentCulture);
}

public enum FriendsStep
{
    Loading,
    SignedOut,
    Unreachable,
    Ready,
}

/// <summary>The friends tab beside the achievements: who the player follows, and everyone's scores on the tables they share.</summary>
public sealed partial class FriendsViewModel : ObservableObject
{
    private static readonly TimeSpan Fresh = TimeSpan.FromSeconds(30);

    private readonly AppServices _services;
    private readonly Action<string> _open;
    private OnlineComparison? _known;
    private DateTime _asked;
    private int _version;
    private long? _picked;

    public FriendsViewModel(AppServices services, Action<string> open)
    {
        (_services, _open) = (services, open);
        SignInCommand = new AsyncRelayCommand(() => _services.OpenOnline());
    }

    public IAsyncRelayCommand SignInCommand { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsLoading), nameof(IsSignedOut), nameof(IsUnreachable), nameof(IsReady))]
    public partial FriendsStep Step { get; set; } = FriendsStep.Loading;

    public bool IsLoading => Step == FriendsStep.Loading;
    public bool IsSignedOut => Step == FriendsStep.SignedOut;
    public bool IsUnreachable => Step == FriendsStep.Unreachable;
    public bool IsReady => Step == FriendsStep.Ready;

    [ObservableProperty]
    public partial string OwnCode { get; set; } = "";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(AddCommand))]
    public partial string Code { get; set; } = "";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(AddCommand), nameof(RemoveCommand))]
    public partial bool IsBusy { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasStatus))]
    public partial string? Status { get; set; }

    [ObservableProperty]
    public partial bool IsError { get; set; }

    public bool HasStatus => !string.IsNullOrEmpty(Status);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasFriends), nameof(HasNoFriends))]
    public partial IReadOnlyList<FriendChoice> Friends { get; set; } = [];

    public bool HasFriends => Friends.Count > 0;
    public bool HasNoFriends => !HasFriends;

    [ObservableProperty]
    public partial IReadOnlyList<FriendTable> Tables { get; set; } = [];

    /// <summary>How the player stands, or why there is nothing to show.</summary>
    [ObservableProperty]
    public partial string Summary { get; set; } = "";

    /// <summary>Said about tables that friends play and the player doesn't have.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasOthers))]
    public partial string? Others { get; set; }

    public bool HasOthers => Others is not null;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPicked), nameof(RemoveText))]
    [NotifyCanExecuteChangedFor(nameof(RemoveCommand))]
    public partial OnlineFriend? Picked { get; set; }

    public bool HasPicked => Picked is not null;
    public string RemoveText => $"Remove {Picked?.Initials}";

    /// <summary>True while friends can't see the player's own scores.</summary>
    public bool IsNotSending => !_services.Settings.Read(settings => settings.SendScores);

    /// <summary>Gets the scores, unless that was done a moment ago.</summary>
    public async Task LoadAsync(bool again = false)
    {
        OnPropertyChanged(nameof(IsNotSending));
        if (!_services.Online.IsSignedIn)
        {
            (_known, Step) = (null, FriendsStep.SignedOut);
            return;
        }

        if (_known is not null && !again && DateTime.UtcNow - _asked < Fresh)
        {
            await ShowAsync();
            return;
        }

        var version = ++_version;
        try
        {
            var known = await Task.Run(() => _services.Online.ComparisonAsync());
            var code = OwnCode.Length > 0 && again ? OwnCode : (await Task.Run(() => _services.Online.LoadAsync())).SpacedCode;
            if (version == _version)
            {
                (_known, _asked, OwnCode) = (known, DateTime.UtcNow, code);
                await ShowAsync();
                Step = FriendsStep.Ready;
            }
        }
        catch (OnlineException error) when (version == _version)
        {
            Step = error.IsSignedOut ? FriendsStep.SignedOut : FriendsStep.Unreachable;
            Say(error.Message, error: true);
        }
        catch (OnlineException)
        {
        }
    }

    [RelayCommand]
    private Task RefreshAsync()
    {
        Status = null;
        return LoadAsync(again: true);
    }

    /// <summary>The player's own scores go out from the next game on.</summary>
    [RelayCommand]
    private async Task TurnOnSendingAsync()
    {
        await Task.Run(() => _services.Settings.Update(settings => settings.SendScores = true));
        OnPropertyChanged(nameof(IsNotSending));
        Say("Your scores will be sent from your next game on.", error: false);
    }

    [RelayCommand(CanExecute = nameof(CanAdd))]
    private Task AddAsync() => ChangeAsync(async () =>
    {
        var code = Code;
        await Task.Run(() => _services.Online.FollowAsync(code));
        Code = "";
        Say("Friend added.", error: false);
    });

    private bool CanAdd() => !IsBusy && Code.Count(char.IsAsciiLetterOrDigit) == 8;

    [RelayCommand(CanExecute = nameof(CanRemove))]
    private Task RemoveAsync() => ChangeAsync(async () =>
    {
        var friend = Picked!;
        await Task.Run(() => _services.Online.UnfollowAsync(friend.Player));
        _picked = null;
        Say($"{friend.Initials} was removed.", error: false);
    });

    private bool CanRemove() => !IsBusy && HasPicked;

    private async Task ChangeAsync(Func<Task> change)
    {
        IsBusy = true;
        try
        {
            await change();
            await LoadAsync(again: true);
        }
        catch (OnlineException error)
        {
            Say(error.Message, error: true);
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void Say(string text, bool error) => (IsError, Status) = (error, text);

    private async Task PickAsync(long? player)
    {
        _picked = player;
        await ShowAsync();
    }

    /// <summary>Puts the server's scores next to the ones on this computer.</summary>
    private async Task ShowAsync()
    {
        if (_known is not { } known)
        {
            return;
        }

        if (known.Friends.All(friend => friend.Player != _picked))
        {
            _picked = null;
        }

        var (picked, library) = (_picked, _services.Library);
        var names = _services.Listed?.Games.ToDictionary(game => game.Id, game => game.Name, StringComparer.Ordinal) ?? [];
        var avatar = _services.Online.Avatar;
        var (tables, others) = await Task.Run(() => Compare(known, picked, library, names, avatar));
        if (_known != known || _picked != picked)
        {
            return;
        }

        Friends = known.Friends.Count == 0 ? [] :
        [
            new FriendChoice(null, new AsyncRelayCommand(() => PickAsync(null))) { IsPicked = picked is null },
            .. known.Friends.Select(friend => new FriendChoice(friend, new AsyncRelayCommand(() => PickAsync(friend.Player))) { IsPicked = friend.Player == picked }),
        ];
        Picked = known.Friends.FirstOrDefault(friend => friend.Player == picked);
        Tables = tables;
        var who = Picked?.Initials ?? "your friends";
        var played = tables.Count(table => table.IsPlayed);
        var leading = tables.Count(table => table.IsLeading);
        Summary = tables.Count == 0 ? $"There are no tables yet that both you and {who} play."
            : played == 0 ? $"You haven't finished a game yet on the tables {who} {(Picked is null ? "play" : "plays")}."
            : $"You share {played} {(played == 1 ? "table" : "tables")} with {who}, and you lead on {(leading == 0 ? "none so far" : leading == played ? played == 1 ? "it" : "all of them" : leading.ToString(CultureInfo.CurrentCulture))}.";
        Others = others switch
        {
            0 => null,
            1 => $"{Capital(who)} also {(Picked is null ? "play" : "plays")} 1 table you don't have.",
            _ => $"{Capital(who)} also {(Picked is null ? "play" : "plays")} {others:N0} tables you don't have.",
        };
    }

    private static string Capital(string text) => char.ToUpper(text[0], CultureInfo.CurrentCulture) + text[1..];

    private (IReadOnlyList<FriendTable> Tables, int Others) Compare(OnlineComparison known, long? picked, LocalLibrary library, Dictionary<string, string> names, int? avatar)
    {
        // Scores from before the player signed in were never sent, and they are the player's own all the same.
        Dictionary<string, long> own;
        try
        {
            own = _services.Plays.Read().Where(play => play.GameId is not null).SelectMany(play => play.OwnScores.Select(score => (play.GameId, Score: score)))
                .GroupBy(one => one.GameId!, StringComparer.Ordinal).ToDictionary(group => group.Key, group => group.Max(one => one.Score), StringComparer.Ordinal);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            own = [];
        }

        var friends = known.Friends.ToDictionary(friend => friend.Player);
        var (tables, others) = (new List<FriendTable>(), 0);
        foreach (var game in known.Games)
        {
            var theirs = game.Scores.Where(one => friends.ContainsKey(one.Player) && (picked is null || one.Player == picked)).Select(one => (friends[one.Player], one.Score)).ToList();
            if (theirs.Count == 0 || !names.TryGetValue(game.Game, out var name))
            {
                continue;
            }

            var mine = game.Scores.Where(one => one.Player == known.Player).Select(one => (long?)one.Score).FirstOrDefault();
            if (own.TryGetValue(game.Game, out var here) && !(here <= mine))
            {
                mine = here;
            }

            if (mine is null && !library.Has(game.Game))
            {
                others++;
                continue;
            }

            var wheel = library.For(game.Game).Select(table => TableArt.Find(table, TableArt.Wheel)).FirstOrDefault(path => path is not null);
            tables.Add(new FriendTable(game.Game, name, wheel, mine, avatar, theirs, _open));
        }

        // The friend who is easiest to pass comes first, then the tables the player leads on, then the ones not played yet.
        return (tables.OrderBy(table => !table.IsPlayed ? 2 : table.IsLeading ? 1 : 0).ThenBy(table => table.Gap).ThenBy(table => table.Name, StringComparer.OrdinalIgnoreCase).ToList(), others);
    }
}
