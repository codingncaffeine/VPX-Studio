using VpxStudio.Core.Catalog;
using VpxStudio.Core.Firmware;
using VpxStudio.Core.Library;
using VpxStudio.Core.Play;
using VpxStudio.Tests.Shared;

namespace VpxStudio.Core.Tests;

public sealed class LastGameTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 5, 4, 20, 0, 0, TimeSpan.Zero);
    private readonly string _root = Directory.CreateTempSubdirectory("vpxstudio-play-").FullName;

    private string Program => Path.Combine(_root, "install", "VPinballX_BGFX");
    private string LogFile => Path.Combine(_root, "config", "plays.jsonl");
    private string UnlockFile => Path.Combine(_root, "config", "achievements.jsonl");
    private static CatalogGame Game => new() { Id = "g1", Name = "Sample", Manufacturer = "Eastwick", Year = 1973 };
    private string MemoryFile => Path.Combine(_root, "table", "pinmame", "nvram", StandInMachine.Rom + ".nv");
    private LocalTable Table => new(Path.Combine(_root, "table", "Sample.vpx"), [StandInMachine.Rom], false, false) { RequiredRom = StandInMachine.Rom };

    public LastGameTests()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Program)!);
        Directory.CreateDirectory(Path.GetDirectoryName(MemoryFile)!);
        StandInMachine.WriteMaps(Program);
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private MachineReading Reading(byte[] memory) => MachineReading.From(memory, MemoryMap.Load(Program, StandInMachine.Rom)!)!;

    private PlayResult? Between(byte[] before, byte[] after) => PlayResult.Between(Reading(before), Reading(after));

    private FinishedPlay? Play(byte[]? before, byte[] after)
    {
        if (before is not null)
        {
            File.WriteAllBytes(MemoryFile, before);
        }

        var session = PlaySession.Begin(Program, Table, Now);
        File.WriteAllBytes(MemoryFile, after);
        return session.End(new PlayLog(LogFile), new UnlockLog(UnlockFile), Game, Now.AddMinutes(4));
    }

    [Fact]
    public void AGameGivesItsScoreAndWhatWasCounted()
    {
        var result = Between(StandInMachine.MemoryAfter(100, 5, lanes: 7), StandInMachine.MemoryAfter(123456, 6, lanes: 10))!;

        Assert.Equal([1234560], result.Scores);
        Assert.Equal(1, result.Games);
        Assert.True(result.Finished);
        Assert.Equal(1234560, result.OwnScore);
        Assert.Equal([("Wozzle lanes", 3)], PlayCounters.Feats(result));
    }

    [Fact]
    public void ATableThatWasOnlyOpenedGivesNothing()
    {
        // The score stays, or is cleared when the machine is switched on.
        Assert.Null(Between(StandInMachine.MemoryAfter(100, 5), StandInMachine.MemoryAfter(100, 5)));
        Assert.Null(Between(StandInMachine.MemoryAfter(100, 5), StandInMachine.MemoryAfter(0, 5)));

        // Or the machine shows the same made-up score for everyone while it waits for a coin.
        Assert.Null(Between(StandInMachine.MemoryAfter(100, 5), StandInMachine.MemoryAfter(50, 5, secondInTens: 50)));
    }

    [Fact]
    public void AGameLeftBeforeItsEndStillHasAScoreThatCounts()
    {
        var result = Between(StandInMachine.Memory(), StandInMachine.MemoryAfter(4200, 1, over: false))!;

        Assert.False(result.Finished);
        Assert.Equal(42000, result.OwnScore);
    }

    [Fact]
    public void AGameForTwoShowsBothScoresAndNoneIsThePlayersOwn()
    {
        var result = Between(StandInMachine.Memory(), StandInMachine.MemoryAfter(20, 1, secondInTens: 35))!;

        Assert.Equal([200, 350], result.Scores);
        Assert.Null(result.OwnScore);
    }

    [Fact]
    public void ACounterThatWasClearedIsLeftOut()
    {
        var result = Between(StandInMachine.MemoryAfter(100, 200, lanes: 90), StandInMachine.MemoryAfter(300, 1, lanes: 2))!;

        Assert.Empty(result.Counted);
        Assert.Null(result.Games);
        Assert.Equal([3000], result.Scores);
    }

    [Fact]
    public void TheBestScoreIsKeptFromPlayToPlay()
    {
        var first = Play(null, StandInMachine.MemoryAfter(500, 1))!;
        Assert.Equal((null, true), (first.BestBefore, first.IsBest));

        var worse = Play(StandInMachine.MemoryAfter(500, 1), StandInMachine.MemoryAfter(300, 2))!;
        Assert.Equal((5000L, false), (worse.BestBefore!.Value, worse.IsBest));

        // Two players' scores are kept, and are nobody's best.
        Assert.False(Play(StandInMachine.MemoryAfter(300, 2), StandInMachine.MemoryAfter(9000, 3, secondInTens: 10))!.IsBest);

        var better = Play(StandInMachine.MemoryAfter(300, 3), StandInMachine.MemoryAfter(700, 4))!;
        Assert.Equal((5000L, true), (better.BestBefore!.Value, better.IsBest));

        var plays = new PlayLog(LogFile).Read();
        Assert.Equal(4, plays.Count);
        Assert.Equal((Table.TablePath, StandInMachine.Rom, 240, Now), (plays[0].Table, plays[0].Rom, plays[0].Seconds, plays[0].Started));
    }

    [Fact]
    public void ACutOffLineInTheLogCostsOnlyThatPlay()
    {
        Play(null, StandInMachine.MemoryAfter(500, 1));
        File.AppendAllText(LogFile, "{\"table\":\"x\",\"sco");
        Play(StandInMachine.MemoryAfter(500, 1), StandInMachine.MemoryAfter(300, 2));

        Assert.Equal([5000, 3000], new PlayLog(LogFile).Read().Select(play => play.Scores[0]));
    }

    [Fact]
    public void AMachineThatCanTellThatNoGameWasPlayedIsBelieved()
    {
        var same = StandInMachine.MemoryAfter(500, 1);
        Assert.Null(Play(same, same));
        Assert.False(File.Exists(LogFile));
    }

    [Fact]
    public void ATableThatTellsNothingCountsAsPlayedAfterAMinute()
    {
        var play = Play(StandInMachine.Memory(), new byte[30])!;
        Assert.Null(play.Result);
        Assert.False(play.IsBest);
        Assert.Equal(["table-games-1"], play.Unlocked.Select(one => one.Id));

        var tooShort = PlaySession.Begin(Program, Table, Now).End(new PlayLog(LogFile), new UnlockLog(UnlockFile), Game, Now.AddSeconds(59));
        Assert.Null(tooShort);
        Assert.Single(new PlayLog(LogFile).Read());
    }

    [Fact]
    public void AScoreIsHeldAgainstTheListFromBeforeTheGame()
    {
        // The machine puts the player on its list, which must not count as having been there already.
        var low = Play(StandInMachine.WithList(StandInMachine.Memory(), 90, 50), StandInMachine.WithList(StandInMachine.MemoryAfter(4999, 1), 90, 50))!;
        Assert.DoesNotContain("table-listed", low.Unlocked.Select(one => one.Id));

        var second = Play(StandInMachine.WithList(StandInMachine.MemoryAfter(4999, 1), 90, 50), StandInMachine.WithList(StandInMachine.MemoryAfter(6000, 2), 90, 60))!;
        Assert.Equal(["table-listed"], second.Unlocked.Select(one => one.Id));

        var top = Play(StandInMachine.WithList(StandInMachine.MemoryAfter(6000, 2), 90, 60), StandInMachine.WithList(StandInMachine.MemoryAfter(9100, 3), 91, 90))!;
        Assert.Equal(["table-topped"], top.Unlocked.Select(one => one.Id));
        Assert.Equal([null, 2, 1], new PlayLog(LogFile).Read().Select(play => play.Place));
    }

    [Fact]
    public void ASecondPlayerScoresNothingForTheListOrTheBest()
    {
        var play = Play(StandInMachine.WithList(StandInMachine.Memory(), 90, 50), StandInMachine.WithList(StandInMachine.MemoryAfter(9500, 1, secondInTens: 30), 95, 90))!;
        Assert.Equal(["table-games-1"], play.Unlocked.Select(one => one.Id));
    }
}
