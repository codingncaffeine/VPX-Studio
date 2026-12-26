using VpxStudio.Core.Play;

namespace VpxStudio.Core.Tests;

public sealed class AchievementTests
{
    private static readonly DateTimeOffset Start = new(2026, 5, 4, 20, 0, 0, TimeSpan.FromHours(-5));

    private static PlayRecord Play(int day, string table = "a", long score = 100, int? games = 1, int minutes = 5, string maker = "Eastwick", int year = 1973, int? place = null) =>
        new($"/tables/{table}.vpx", table, null, "", Start.AddDays(day), minutes * 60, score > 0 ? [score] : [], games, true, 3, new Dictionary<string, long>())
        {
            Maker = maker,
            Year = year,
            Place = place,
        };

    /// <summary>Plays them one by one as the app does, and gives what was unlocked at which play.</summary>
    private static List<(int Play, string Id)> Run(IReadOnlyList<PlayRecord> plays)
    {
        var unlocks = new List<Unlock>();
        var found = new List<(int, string)>();
        for (var count = 1; count <= plays.Count; count++)
        {
            foreach (var one in Achievements.Earned(plays.Take(count).ToList(), unlocks))
            {
                unlocks.Add(new Unlock(one.Id, plays[count - 1].Table, plays[count - 1].GameId, plays[count - 1].Started));
                found.Add((count, one.Id));
            }
        }

        return found;
    }

    [Fact]
    public void EveryAchievementCanBeToldFromTheOthersAndHasItsWords()
    {
        Assert.Equal(Achievements.All.Count, Achievements.All.Select(one => one.Id).Distinct().Count());
        Assert.Equal(Achievements.All.Count, Achievements.All.Select(one => one.Name).Distinct().Count());
        Assert.All(Achievements.All, one =>
        {
            Assert.EndsWith(".", one.Text, StringComparison.Ordinal);
            Assert.True(one.Target > 0);
            Assert.Equal(one.IsPerTable, one.Id.StartsWith("table-", StringComparison.Ordinal));
        });

        // These ids are in players' files. New ones are added to the list; none of these is ever changed or taken out.
        Assert.Equal(
            ["table-games-1", "table-games-10", "table-games-50", "table-hours-1", "table-hours-10", "table-bests-3", "table-listed", "table-topped",
             "all-tables-5", "all-tables-25", "all-tables-50", "all-makers-5", "all-decades-4", "all-hours-10", "all-hours-100", "all-days-7"],
            Achievements.All.Select(one => one.Id));
    }

    [Fact]
    public void GamesAreCountedForEachTableAndUnlockOnce()
    {
        var found = Run([Play(0, games: 4), Play(0, "b"), Play(0, games: 5), Play(0, games: null), Play(0, games: 3)]);

        Assert.Equal([(1, "table-games-1"), (2, "table-games-1"), (4, "table-games-10")], found);
    }

    [Fact]
    public void TheBestScoreHasToBeBeatenThreeTimes()
    {
        var found = Run([Play(0, score: 100), Play(0, score: 200), Play(0, score: 150), Play(0, score: 300), Play(0, score: 300), Play(0, score: 301)]);

        Assert.Equal([(6, "table-bests-3")], found.Where(one => one.Id.Contains("bests", StringComparison.Ordinal)));
    }

    [Fact]
    public void TimeAddsUpOnATableAndOverall()
    {
        var found = Run([Play(0, minutes: 59), Play(0, "b", minutes: 540), Play(0, minutes: 1)]);

        Assert.Equal([(2, "table-hours-1"), (3, "table-hours-1"), (3, "all-hours-10")], found.Where(one => one.Id.Contains("hours", StringComparison.Ordinal)));
    }

    [Fact]
    public void TheCollectionCountsTablesMakersAndDecades()
    {
        var found = Run([.. Enumerable.Range(0, 5).Select(number => Play(0, $"t{number}", maker: $"Maker {number}", year: 1960 + (number * 10)))]);

        Assert.Equal([(4, "all-decades-4"), (5, "all-tables-5"), (5, "all-makers-5")], found.Where(one => one.Id.StartsWith("all", StringComparison.Ordinal)));
    }

    [Theory]
    [InlineData(new[] { 0, 1, 2, 2, 3, 4, 5, 6 }, true)]
    [InlineData(new[] { 0, 1, 2, 4, 5, 6, 7 }, false)]
    public void ADayWithoutAGameStartsTheRowAgain(int[] days, bool unlocks) =>
        Assert.Equal(unlocks, Run([.. days.Select(day => Play(day))]).Any(one => one.Id == "all-days-7"));

    [Fact]
    public void AnUnlockStaysWithTheGameWhenItsFileMoves()
    {
        var moved = Play(1) with { Table = "/elsewhere/a.vpx" };

        Assert.Equal([(1, "table-games-1")], Run([Play(0), moved]));
    }
}
