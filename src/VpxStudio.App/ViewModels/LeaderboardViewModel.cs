using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using VpxStudio.App.Services;
using VpxStudio.Core.Library;
using VpxStudio.Core.Online;

namespace VpxStudio.App.ViewModels;

/// <summary>One of a few things to choose from, such as a period.</summary>
public sealed partial class BoardChoice(string name, IRelayCommand command) : ObservableObject
{
    public string Name => name;
    public IRelayCommand Command => command;

    [ObservableProperty]
    public partial bool IsPicked { get; set; }
}

/// <summary>A row of the board.</summary>
public sealed class BoardRow(string place, string name, int? avatar, string? from, string score, string when, bool isYou)
{
    public string Place { get; } = place;
    public string Name { get; } = name;
    public int? Avatar { get; } = avatar;
    public string? From { get; } = from;
    public string Score { get; } = score;
    public string When { get; } = when;
    public bool IsYou { get; } = isYou;
}

/// <summary>The online leaderboard of a table, on a tab of its page. Every release of a table has a board of its own.</summary>
public sealed partial class LeaderboardViewModel : ObservableObject
{
    private const int Top = 50;
    private static readonly (string Name, string Key)[] AllPeriods = [("All time", "all"), ("This month", "month"), ("This week", "week")];

    private enum Scope
    {
        Everyone,
        Friends,
        Country,
        State,
    }

    private readonly AppServices _services;
    private IReadOnlyList<(string Id, string Name)> _releases = [];
    private OnlinePlayer? _me;
    private string _period = "all";
    private Scope _scope;
    private string? _release;
    private int _version;

    public LeaderboardViewModel(AppServices services)
    {
        _services = services;
        Periods = AllPeriods.Select(one => new BoardChoice(one.Name, new AsyncRelayCommand(() =>
        {
            _period = one.Key;
            return LoadAsync();
        }))).ToList();
        SignInCommand = new AsyncRelayCommand(async () =>
        {
            await _services.OpenOnline();
            await LoadAsync();
        });
        ShowChoices();
    }

    public IReadOnlyList<BoardChoice> Periods { get; }
    public IAsyncRelayCommand SignInCommand { get; }

    [ObservableProperty]
    public partial IReadOnlyList<BoardChoice> Scopes { get; private set; } = [];

    /// <summary>The releases the player has, when there is more than one.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasReleases))]
    public partial IReadOnlyList<BoardChoice> Releases { get; private set; } = [];

    public bool HasReleases => Releases.Count > 1;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasRows))]
    public partial IReadOnlyList<BoardRow> Rows { get; private set; } = [];

    public bool HasRows => Rows.Count > 0;

    /// <summary>The player's own row when it is further down than the list goes.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasOwn))]
    public partial BoardRow? Own { get; private set; }

    public bool HasOwn => Own is not null;

    /// <summary>What there is to say in place of the board, or about the player's own score.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNote))]
    public partial string? Note { get; private set; }

    public bool HasNote => Note is not null;

    [ObservableProperty]
    public partial bool IsLoading { get; private set; }

    /// <summary>False for a table without a board, where there is nothing to choose.</summary>
    [ObservableProperty]
    public partial bool HasBoard { get; private set; } = true;

    public bool IsSignedOut => !_services.Online.IsSignedIn;

    /// <summary>Takes the player's tables of the game.</summary>
    public void Take(IReadOnlyList<LocalTable> tables)
    {
        _releases = tables.Select(table => (Id: _services.ReleaseOf(table), table.Name)).Where(one => one.Id is not null).DistinctBy(one => one.Id).Select(one => (one.Id!, one.Name)).ToList();
        if (_releases.All(one => one.Id != _release))
        {
            _release = _releases.FirstOrDefault().Id;
        }

        ShowChoices();
    }

    public async Task LoadAsync()
    {
        var version = ++_version;
        OnPropertyChanged(nameof(IsSignedOut));
        ShowChoices();
        if (_release is not { } release)
        {
            (HasBoard, Rows, Own) = (false, [], null);
            Note = "VPX Studio can't tell which release of this table you have, so it can't show its leaderboard. Tables you install with VPX Studio always have one if they use a ROM.";
            return;
        }

        (IsLoading, Note) = (true, null);
        var (period, scope, online) = (_period, _scope, _services.Online);
        try
        {
            var (me, rows, mine) = await Task.Run(async () =>
            {
                if (!online.IsSignedIn)
                {
                    return ((OnlinePlayer?)null, await online.Server.BoardAsync(release, period), (BoardPlace?)null);
                }

                var player = _me ?? await online.LoadAsync();
                var place = player.Place;
                var asked = scope == Scope.Friends ? online.BoardOfFriendsAsync(release, period)
                    : online.Server.BoardAsync(release, period, scope is Scope.Country or Scope.State ? place?.Country : null, scope == Scope.State ? place?.State : null);
                var own = await online.PlacesOnAsync(release);
                return (player, await asked, own.GetValueOrDefault(period));
            });
            if (version != _version)
            {
                return;
            }

            _me = me;
            HasBoard = true;
            ShowChoices();
            Show(rows, mine);
        }
        catch (OnlineException error) when (version == _version)
        {
            (Rows, Own) = ([], null);
            HasBoard = error.Code != "unknown-table";
            Note = HasBoard ? error.Message : "This table doesn't have an online leaderboard. Only tables that use a ROM have one.";
        }
        catch (OnlineException)
        {
        }
        finally
        {
            if (version == _version)
            {
                IsLoading = false;
            }
        }
    }

    private void Show(IReadOnlyList<BoardScore> scores, BoardPlace? mine)
    {
        var now = _services.Now();
        var me = _me?.Player;
        var list = scores.Select(one => (one.Player, one.Initials, one.Avatar, From: one.PlaceName, one.Score, one.At)).ToList();

        // Everyone's board is a few minutes old, and the player's own score is not. It takes its place at once.
        var isShown = mine is { State: null };
        if (isShown && _me is { } player)
        {
            list.RemoveAll(one => one.Player == player.Player);
            var index = list.FindIndex(one => one.Score < mine!.Score);
            index = index < 0 ? list.Count : index;
            if (index < Top && (list.Count < Top || index < list.Count))
            {
                list.Insert(index, (player.Player, player.Initials ?? "---", player.Avatar, player.Place?.Name, mine!.Score, mine.At));
            }
        }

        Rows = list.Take(Top).Select((one, index) => new BoardRow(Number(index + 1), one.Player == me ? "You" : one.Initials, one.Avatar, one.From, Number(one.Score),
            PlayedText.When(DateTimeOffset.FromUnixTimeSeconds(one.At).ToOffset(now.Offset), now), one.Player == me)).ToList();
        Own = isShown && Rows.All(row => !row.IsYou) && mine!.Place is { } place
            ? new BoardRow((mine.About ? "~" : "") + Number(place), "You", _me?.Avatar, _me?.Place?.Name, Number(mine.Score), PlayedText.When(DateTimeOffset.FromUnixTimeSeconds(mine.At).ToOffset(now.Offset), now), true)
            : null;
        Note = mine?.State switch
        {
            "checking" => $"Your score of {Number(mine.Score)} is being checked. Others will see it after that.",
            "taken-down" => $"Your score of {Number(mine.Score)} was taken down. {mine.Why}".Trim(),
            _ when Rows.Count > 0 => null,
            _ => _scope == Scope.Friends ? "None of your friends has a score here yet." : _period == "all" ? "Nobody has a score here yet. The first one could be yours." : "Nobody has a score here in this period yet.",
        };
    }

    private void ShowChoices()
    {
        foreach (var (index, choice) in Periods.Index())
        {
            choice.IsPicked = AllPeriods[index].Key == _period;
        }

        var place = _services.Online.IsSignedIn ? _me?.Place : null;
        var scopes = new List<(Scope Scope, string Name)> { (Scope.Everyone, "Everyone") };
        if (_services.Online.IsSignedIn)
        {
            scopes.Add((Scope.Friends, "Friends"));
        }

        if (place is not null)
        {
            scopes.Add((Scope.Country, new OnlinePlace(0, null, null, place.Country).Name));
            if (place.State is { Length: > 0 } state)
            {
                scopes.Add((Scope.State, state));
            }
        }

        if (scopes.All(one => one.Scope != _scope) && (_me is not null || !_services.Online.IsSignedIn))
        {
            _scope = Scope.Everyone;
        }

        // The same choices stay as they are, so that nothing changes under a click.
        if (!scopes.Select(one => one.Name).SequenceEqual(Scopes.Select(choice => choice.Name)))
        {
            Scopes = scopes.Select(one => new BoardChoice(one.Name, new AsyncRelayCommand(() =>
            {
                _scope = one.Scope;
                return LoadAsync();
            }))).ToList();
        }

        foreach (var (index, choice) in Scopes.Index())
        {
            choice.IsPicked = scopes[index].Scope == _scope;
        }

        if (!_releases.Select(one => one.Name).SequenceEqual(Releases.Select(choice => choice.Name)))
        {
            Releases = _releases.Select(one => new BoardChoice(one.Name, new AsyncRelayCommand(() =>
            {
                _release = one.Id;
                return LoadAsync();
            }))).ToList();
        }

        foreach (var (index, choice) in Releases.Index())
        {
            choice.IsPicked = _releases[index].Id == _release;
        }
    }

    private static string Number(long value) => value.ToString("N0", CultureInfo.CurrentCulture);
}
