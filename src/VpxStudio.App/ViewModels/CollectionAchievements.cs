using System.Globalization;
using CommunityToolkit.Mvvm.Input;
using VpxStudio.App.Services;
using VpxStudio.Core.Library;
using VpxStudio.Core.Media;
using VpxStudio.Core.Play;

namespace VpxStudio.App.ViewModels;

/// <summary>How many of a game's achievements the player has.</summary>
public readonly record struct Reached(int Unlocked, int Total)
{
    public bool IsStarted => Unlocked > 0;
    public bool IsFinished => Total > 0 && Unlocked == Total;
    public double Part => Total == 0 ? 0 : (double)Unlocked / Total;

    public static Reached In(IReadOnlyList<AchievementProgress> progress) => new(progress.Count(one => one.UnlockedAt is not null), progress.Count);
}

/// <summary>A game of the player's on the page for the whole collection.</summary>
/// <param name="open">Opens its page, or null for a table that isn't matched to a game.</param>
public sealed class GameReachedRow(string name, Reached reached, Action? open, string? wheel = null)
{
    public string Name { get; } = name;

    /// <summary>The file with the table's logo, or null when it has none.</summary>
    public string? Wheel { get; } = wheel;
    public Reached Reached { get; } = reached;
    public double Part => Reached.Part;
    public bool IsFinished => Reached.IsFinished;
    public string State => string.Create(CultureInfo.CurrentCulture, $"{Reached.Unlocked} of {Reached.Total}");
    public IRelayCommand OpenCommand { get; } = new RelayCommand(() => open?.Invoke(), () => open is not null);
}

/// <summary>An achievement the player unlocked not long ago.</summary>
public sealed class LatestUnlock(Achievement achievement, string table, DateTimeOffset at, DateTimeOffset now, string? wheel = null)
{
    public BadgeFace Face { get; } = new(achievement, wheel);
    public string Name { get; } = achievement.Name;
    public string Table { get; } = table;
    public string When { get; } = PlayedText.When(at, now);
}

/// <summary>What the player has reached on every table, and on the collection as a whole.</summary>
public sealed class CollectionAchievements
{
    /// <summary>How many of the latest achievements are shown.</summary>
    public const int MostLatest = 6;

    private CollectionAchievements(IReadOnlyDictionary<string, Reached> byGame, IReadOnlyList<GameReachedRow> games, IReadOnlyList<AchievementCard> cards, IReadOnlyList<LatestUnlock> latest)
    {
        ByGame = byGame;
        Games = games;
        Cards = cards;
        Latest = latest;
        Unlocked = games.Sum(game => game.Reached.Unlocked) + cards.Count(card => card.IsUnlocked);
        Total = games.Sum(game => game.Reached.Total) + cards.Count;
    }

    /// <summary>By the id of the game in the table list.</summary>
    public IReadOnlyDictionary<string, Reached> ByGame { get; }

    /// <summary>Those that are begun first, the one closest to its end on top; then the finished ones, then the rest by name.</summary>
    public IReadOnlyList<GameReachedRow> Games { get; }

    public IReadOnlyList<AchievementCard> Cards { get; }
    public IReadOnlyList<LatestUnlock> Latest { get; }
    public bool HasLatest => Latest.Count > 0;
    public bool HasGames => Games.Count > 0;
    public int Unlocked { get; }
    public int Total { get; }
    public double Part => Total == 0 ? 0 : (double)Unlocked / Total;
    public string Summary => string.Create(CultureInfo.CurrentCulture, $"{Unlocked:N0} of {Total:N0} unlocked");

    /// <summary>Puts it together, or gives null when the files can't be read. It touches the disk: call it from a worker.</summary>
    public static CollectionAchievements? Read(AppServices services, LocalLibrary library, string? program, Action<string> open)
    {
        try
        {
            var plays = services.Plays.Read();
            var unlocks = services.UnlockLog.Read();
            var now = services.Now();
            var games = library.Tables.Select(table => (Table: table, Game: library.GameOf(table.TablePath)))
                .Where(one => one.Game is not null).GroupBy(one => one.Game!.Id, StringComparer.Ordinal)
                .Select(group => (Id: (string?)group.Key, group.First().Game!.Name, Tables: (IReadOnlyList<LocalTable>)group.Select(one => one.Table).ToList()))
                .Concat(library.Unmatched.Select(table => (Id: (string?)null, table.Name, Tables: (IReadOnlyList<LocalTable>)[table])))
                .AsParallel().AsOrdered().WithDegreeOfParallelism(2)
                .Select(game => (game.Id, game.Name, Progress: TableProgress.Read(program, game.Tables, game.Id, plays, unlocks, game.Tables.Any(table => TableProgress.HasList(program, table, plays))),
                    Wheel: game.Tables.Select(table => TableArt.Find(table, TableArt.Wheel)).FirstOrDefault(path => path is not null)))
                .ToList();
            var collection = TableProgress.OfCollection(plays, unlocks);
            var rows = games.Select(game => new GameReachedRow(game.Name, Reached.In(game.Progress), game.Id is { } id ? () => open(id) : null, game.Wheel))
                .OrderBy(row => row.IsFinished ? 1 : row.Reached.IsStarted ? 0 : 2).ThenByDescending(row => row.Part).ThenBy(row => row.Name, StringComparer.OrdinalIgnoreCase).ToList();
            var latest = games.SelectMany(game => game.Progress.Select(one => (One: one, game.Name, game.Wheel)))
                .Concat(collection.Select(one => (One: one, Name: "Your collection", Wheel: (string?)null)))
                .Where(entry => entry.One.UnlockedAt is not null).OrderByDescending(entry => entry.One.UnlockedAt).Take(MostLatest)
                .Select(entry => new LatestUnlock(entry.One.Achievement, entry.Name, entry.One.UnlockedAt!.Value, now, entry.Wheel)).ToList();
            return new CollectionAchievements(
                games.Where(game => game.Id is not null).ToDictionary(game => game.Id!, game => Reached.In(game.Progress), StringComparer.Ordinal),
                rows,
                collection.Select(one => new AchievementCard(one, now)).ToList(),
                latest);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException || error is AggregateException { InnerException: IOException or UnauthorizedAccessException })
        {
            return null;
        }
    }
}
