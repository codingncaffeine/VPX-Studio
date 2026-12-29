using VpxStudio.Core.Online;
using VpxStudio.Core.Play;

namespace VpxStudio.Core.Tests;

public sealed class OnlineRivalsTests
{
    private static BoardScore Row(long player, long score, string initials = "ABC") => new(player, initials, 1030, score, 1, null, null, null);

    private static ScoreToBeat Rival(long score, int? place = null, bool isFriend = false) => new(score, place, "TWO", false) { Online = new OnlineRival(1030, isFriend) };

    [Fact]
    public void OnlyFriendsAndTheMilestonesOfTheBoardAreChased()
    {
        var board = Enumerable.Range(1, 50).Select(i => Row(i, 10000 - (i * 100))).ToList();
        var targets = OnlineRivals.From(board, [Row(3, 9700, "TRE"), Row(20, 8000, "TWE"), Row(77, 50, "LOW"), Row(99, 60)], me: 99, ownBest: null);
        Assert.Equal([(9900, 1, false), (9700, 3, true), (9000, 10, false), (8000, null, true), (5000, 50, false), (50L, (int?)null, true)],
            targets.OrderByDescending(one => one.Score).Select(one => (one.Score, one.Place, one.Online!.IsFriend)));

        // The player's own row is nobody's to beat, and what the player has beaten online is done.
        Assert.Equal([9900, 9700], OnlineRivals.From(board, [Row(3, 9700)], me: 40, ownBest: 9500).Select(one => one.Score).OrderDescending());
        Assert.Equal([1], OnlineRivals.From([Row(1, 500), Row(2, 400)], [], me: 5, ownBest: null).Select(one => one.Place));
        Assert.Empty(OnlineRivals.From([Row(5, 500)], [Row(5, 500)], me: 5, ownBest: 500));
        Assert.Null(OnlineRivals.From([], [Row(2, 400, "---")], me: 5, ownBest: null).Single().Initials);
    }

    [Fact]
    public void OnlineScoresJoinTheChaseWithoutSayingAnythingTwice()
    {
        // A factory score next to a friend's gives way.
        var chase = new ScoreChase([new(1000, "ABC"), new(500, null)], null);
        chase.Add([Rival(1005, isFriend: true)]);
        Assert.Null(chase.See(400)!.Target.Online);
        Assert.True(chase.See(501)!.IsBeaten);
        Assert.True(chase.See(900)!.Target is { Score: 1005, Online.IsFriend: true });
        Assert.True(chase.See(1006)!.IsBeaten);

        // The player's own best stays, and a place on the board next to it goes.
        chase = new ScoreChase([], 2000);
        chase.Add([Rival(2010, 10)]);
        Assert.True(chase.See(1990)!.Target is { Score: 2000, IsOwnBest: true });
        Assert.True(chase.See(2001)!.IsBeaten);
        Assert.Null(chase.See(2100));

        // A friend a little ahead of the player's own best is chased as well.
        chase = new ScoreChase([], 2000);
        chase.Add([Rival(2010, isFriend: true)]);
        Assert.True(chase.See(2001)!.IsBeaten);
        Assert.Equal(2010, chase.See(2008)!.Target.Score);
    }

    [Fact]
    public void ScoresThatComeInDuringAGameAreNoNewsWhenTheyAreBehindIt()
    {
        var chase = new ScoreChase([], null);
        Assert.Null(chase.See(5000));
        chase.Add([Rival(3000, isFriend: true), Rival(9000, 1)]);
        Assert.Null(chase.See(5100));
        Assert.Equal(9000, chase.See(6500)!.Target.Score);
        Assert.True(chase.See(9100)!.IsBeaten);

        // The game counts, so in the next one the player's own score is the one to beat.
        Assert.Null(chase.See(0, true));
        Assert.True(chase.See(8000)!.Target.IsOwnBest);
    }
}
