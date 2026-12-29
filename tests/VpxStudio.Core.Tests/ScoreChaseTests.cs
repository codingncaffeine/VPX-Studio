using VpxStudio.Core.Firmware;
using VpxStudio.Core.Play;
using VpxStudio.Tests.Shared;

namespace VpxStudio.Core.Tests;

public sealed class ScoreChaseTests
{
    private static readonly ListedScore[] List = [new(1000, "ABC"), new(500, "DEF"), new(400, null)];

    [Fact]
    public void ThereIsNothingToSayUntilAScoreIsClose()
    {
        var chase = new ScoreChase(List, null);
        Assert.Null(chase.See(null));
        Assert.Null(chase.See(0));
        Assert.Null(chase.See(199));

        // It is told about from halfway, and again at three quarters and when it is almost there.
        var news = chase.See(200)!;
        Assert.Equal(new ScoreToBeat(400, 3, null, false), news.Target);
        Assert.Equal((0.5, 1, false), (news.Progress, news.Step, news.IsBeaten));
        Assert.Equal(1, chase.See(299)!.Step);
        Assert.Equal((0.75, 2), (chase.See(300)!.Progress, chase.See(300)!.Step));
        Assert.Equal(2, chase.See(359)!.Step);
        Assert.Equal(3, chase.See(360)!.Step);

        // The same score is not enough.
        Assert.Equal((1.0, false), (chase.See(400)!.Progress, chase.See(400)!.IsBeaten));
        Assert.True(chase.See(410)!.IsBeaten);
    }

    [Fact]
    public void TheWayIsMeasuredFromTheScoreBefore()
    {
        var chase = new ScoreChase(List, null);
        chase.See(410);
        Assert.Null(chase.See(420));
        Assert.Equal(("DEF", 0.8), (chase.See(480)!.Target.Initials, chase.See(480)!.Progress));

        // Going past several at once tells about the best of them.
        chase = new ScoreChase(List, null);
        Assert.Equal((2, true), (chase.See(700)!.Target.Place, chase.See(700)?.IsBeaten ?? true));

        Assert.Equal(1, chase.See(2000)!.Target.Place);
        Assert.Null(chase.See(3000));
    }

    [Fact]
    public void ThePlayersOwnBestIsAScoreToBeatToo()
    {
        var chase = new ScoreChase([], 1000);
        Assert.Equal(new ScoreToBeat(1000, null, null, true), chase.See(900)!.Target);

        // It is told about once when it is on the machine's list as well.
        Assert.Equal(new ScoreToBeat(400, 3, null, true), new ScoreChase(List, 400).See(390)!.Target);
        Assert.Null(new ScoreChase([], null).See(5000));
    }

    [Fact]
    public void TheScoreOfTheLastGameIsOneToBeatInTheNext()
    {
        var chase = new ScoreChase(List, 100);
        chase.See(600);
        Assert.Null(chase.See(0));
        Assert.Null(chase.See(290));
        var news = chase.See(490)!;
        Assert.Equal((new ScoreToBeat(600, 2, null, true), 1), (news.Target, news.Game));
        Assert.Equal(new ScoreToBeat(600, 2, null, true), chase.See(590)!.Target);
    }

    [Fact]
    public void ScoresBelowThePlayersOwnBestAreNotToldAbout()
    {
        // The player leads the machine's list: nothing is said on the way past the others.
        var chase = new ScoreChase(List, 1000);
        Assert.Null(chase.See(390));
        Assert.Null(chase.See(450));
        Assert.Equal(new ScoreToBeat(1000, 1, "ABC", true), chase.See(510)!.Target);
        Assert.True(chase.See(1010)!.IsBeaten);
        Assert.Null(chase.See(5000));

        // Someone online with a higher score is next, and one with a lower score is left out.
        chase = new ScoreChase(List, 1000);
        chase.Add([new ScoreToBeat(700, 2, "LOW", false) { Online = new OnlineRival(null, true) }, new ScoreToBeat(2000, 1, "TOP", false) { Online = new OnlineRival(null, false) }]);
        Assert.True(chase.See(690)!.Target.IsOwnBest);
        chase.See(1010);
        Assert.Equal("TOP", chase.See(1600)!.Target.Initials);

        // From the middle of the list, only the scores above are left.
        chase = new ScoreChase(List, 500);
        Assert.Equal(2, chase.See(390)!.Target.Place);
        chase.See(510);
        Assert.Equal(1, chase.See(900)!.Target.Place);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AGameThatWasLeftEarlyLeavesNoScoreToBeat(bool over)
    {
        var chase = new ScoreChase([], 100);
        chase.See(600, false);
        if (over)
        {
            chase.See(600, true);
        }

        chase.See(0, false);
        Assert.Equal(new ScoreToBeat(over ? 600 : 100, null, null, true), chase.See(over ? 500 : 90, false)!.Target);
    }

    [Fact]
    public void TheMachinesListSaysWhoMadeAScore()
    {
        var root = Directory.CreateTempSubdirectory("vpxstudio-chase-").FullName;
        try
        {
            var program = Path.Combine(root, "VPinballX_BGFX");
            StandInMachine.WriteMaps(program);
            var map = MemoryMap.Load(program, StandInMachine.Rom)!;
            ListedScore[] Read(string leader) => [.. MachineReading.From(StandInMachine.WithList(StandInMachine.Memory(), 90, 50, leader), map)!.List];

            // Scores of games with bought balls are on a list of their own, and left out.
            Assert.Equal([new(90000, "ABC"), new(50000, null)], Read("ABC"));
            Assert.Equal("A B", Read("A B")[0].Initials);
            Assert.Null(Read("   ")[0].Initials);
            Assert.Null(Read("\u0001\u0002A")[0].Initials);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }
}
