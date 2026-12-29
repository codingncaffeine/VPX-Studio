using VpxStudio.Core.Catalog;
using VpxStudio.Core.Firmware;
using VpxStudio.Core.Library;
using VpxStudio.Core.Play;
using VpxStudio.Tests.Shared;

namespace VpxStudio.Core.Tests;

public sealed class LiveTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 5, 4, 20, 0, 0, TimeSpan.Zero);
    private readonly string _root = Directory.CreateTempSubdirectory("vpxstudio-live-").FullName;

    private string Program => Path.Combine(_root, "install", "VPinballX_BGFX");
    private string MemoryFile => Path.Combine(_root, "table", "pinmame", "nvram", StandInMachine.Rom + ".nv");
    private LocalTable Table => new(Path.Combine(_root, "table", "Sample.vpx"), [StandInMachine.Rom], false, false) { RequiredRom = StandInMachine.Rom };
    private PlayLog Log => new(Path.Combine(_root, "plays.jsonl"));
    private UnlockLog Unlocks => new(Path.Combine(_root, "achievements.jsonl"));

    public LiveTests()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Program)!);
        Directory.CreateDirectory(Path.GetDirectoryName(MemoryFile)!);
        StandInMachine.WriteMaps(Program);
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private MachineReading Reading(byte[] memory) => MachineReading.From(memory, MemoryMap.Load(Program, StandInMachine.Rom)!)!;

    /// <summary>Answers a request as the plugin does, from a machine's memory.</summary>
    private static void Answer(LiveFeed feed, byte[] memory, string game = StandInMachine.Rom, string end = ".")
    {
        var request = File.ReadAllLines(feed.RequestFile);
        var bytes = request.Skip(2).Where(line => !line.StartsWith("picture", StringComparison.Ordinal)).Select(line => line.Split(' ')).SelectMany(range =>
            memory.Skip(Convert.ToInt32(range[0], 16) - 0x1000).Take(Convert.ToInt32(range[1], 16)));
        File.WriteAllText(request[0], $"{game} {StandInMachine.Rom} {Convert.ToHexStringLower([.. bytes])}{end}\n");
    }

    [Fact]
    public void WhatTheMachineSoundedLikeIsReadWithTheRomThatRan()
    {
        using var feed = LiveFeed.Open(Program, Table, Path.Combine(_root, "live"))!;
        Assert.Null(feed.Sound());

        // An older plugin writes three lines.
        Answer(feed, StandInMachine.MemoryAfter(1, 1, lanes: 0, over: false));
        var answer = File.ReadAllLines(feed.RequestFile)[0];
        File.AppendAllText(answer, "41:3 .\n.\n");
        Assert.Null(feed.Sound());

        File.AppendAllText(answer, "sound 05714 013613 001130.\n");
        Assert.Equal((StandInMachine.Rom, new VpxStudio.Core.Library.HeardSound(0.5714, 0.13613, 113)), feed.Sound());
    }

    [Fact]
    public void WhatThePluginReadsSaysTheSameAsTheSavedFile()
    {
        using var feed = LiveFeed.Open(Program, Table, Path.Combine(_root, "live"))!;
        Assert.Null(feed.Read());

        var memory = StandInMachine.MemoryAfter(123456, 7, lanes: 3, over: false);
        Answer(feed, memory);
        Assert.Null(feed.Read());
        var live = feed.Read()!;
        var saved = Reading(memory);
        Assert.Equal(saved.Scores, live.Scores);
        Assert.Equal(saved.Counters, live.Counters);
        Assert.False(live.GameOver);

        // While it changes from look to look it says nothing, and neither does half a line or another machine's.
        Answer(feed, StandInMachine.MemoryAfter(123457, 7));
        Assert.Null(feed.Read());
        Answer(feed, memory, end: "");
        Assert.Null(feed.Read());
        Assert.Null(feed.Read());
        Assert.Null(feed.Parse("other_1 other_1 00."));
    }

    /// <summary>The emulator gives out nothing but zeros at the first of the places where this memory shows up.</summary>
    [Fact]
    public void AMachineWhoseMemoryShowsUpFourTimesIsReadAtTheSecondPlace()
    {
        string[] Asked()
        {
            using var feed = LiveFeed.Open(Program, Table, Path.Combine(_root, "live"))!;
            return [.. File.ReadAllLines(feed.RequestFile).Skip(2)];
        }

        var before = Asked();
        var maps = Path.Combine(Path.GetDirectoryName(Program)!, "plugins", "pinmame", "memmaps");
        File.Copy(Path.Combine(maps, "platforms", "sample.json"), Path.Combine(maps, "platforms", "zaccaria-gen2.json"));
        var map = Path.Combine(maps, "maps", "sample.map.json");
        var text = File.ReadAllText(map).Replace("\"platform\": \"sample\"", "\"platform\": \"zaccaria-gen2\"", StringComparison.Ordinal);
        Assert.Contains("zaccaria-gen2", text, StringComparison.Ordinal);
        File.WriteAllText(map, text);
        Assert.NotEmpty(before);
        Assert.Equal(before.Select(line => line.Split(' ')).Select(range => $"{Convert.ToInt32(range[0], 16) + 0x2000:x} {range[1]}"), Asked());
    }

    [Theory]
    [InlineData("12:3 40:20 -7:1 .", "12=3 40=20 -7=1")]
    [InlineData(".", "")]
    [InlineData("12:3 40:2", null)]
    [InlineData("12:3 40 .", null)]
    [InlineData(null, null)]
    public void TheSwitchesThatClosedAreCounted(string? line, string? counts) =>
        Assert.Equal(counts, LiveFeed.ParseSwitches(line) is { } switches ? string.Join(' ', switches.Select(one => $"{one.Key}={one.Value}")) : null);

    /// <summary>The machine's memory with one record changed, and its check byte with it.</summary>
    private static byte[] With(byte[] memory, int at, byte value)
    {
        (memory[at], memory[at + 1]) = (value, (byte)~value);
        return memory;
    }

    [Theory]
    [InlineData(0, 10, false)] // the volume
    [InlineData(4, 1, false)] // free play
    [InlineData(2, 5, true)] // balls
    public void OnlyChangedRulesTurnAchievementsOff(int at, byte value, bool off)
    {
        File.WriteAllBytes(MemoryFile, With(StandInMachine.MemoryAfter(100, 4), at, value));
        var session = PlaySession.Begin(Program, Table, Now);
        Assert.Equal(off ? [new RuleChange("Balls per game", "5", "3")] : [], session.RuleChanges);

        File.WriteAllBytes(MemoryFile, With(StandInMachine.MemoryAfter(300, 5), at, value));
        var finished = session.End(Log, Unlocks, null, Now.AddMinutes(5))!;
        Assert.Equal(off, finished.RuleChanges.Count > 0);
        Assert.Equal(off, finished.Unlocked.Count == 0);
        Assert.Equal((!off, off ? null : (int?)1), (finished.IsBest, finished.Rank));
        Assert.Equal(off, Unlocks.Read().Count == 0);

        // With the maker's rules back it counts again, but not the play from before.
        File.WriteAllBytes(MemoryFile, StandInMachine.MemoryAfter(300, 5));
        session = PlaySession.Begin(Program, Table, Now.AddHours(1));
        File.WriteAllBytes(MemoryFile, StandInMachine.MemoryAfter(400, 6));
        Assert.Equal(off, session.End(Log, Unlocks, null, Now.AddHours(2))!.Unlocked.Any(one => one.Id == "table-games-1"));
        Assert.Equal(off ? [4000] : [4000, 3000], HighScores.Of(Log.Read(), Table.TablePath, null).Select(one => one.Score));
    }

    [Theory]
    [InlineData(true, 1200, 1)] // seen while it is played
    [InlineData(true, 700, 2)]
    [InlineData(true, 300, null)]
    [InlineData(false, 1200, 1)] // told by the file alone
    [InlineData(false, 700, 2)]
    [InlineData(false, 300, null)]
    public void TheFirstGameOnATableCanMakeTheMachinesList(bool live, int thousands, int? place)
    {
        // Nothing is saved before it.
        var session = PlaySession.Begin(Program, Table, Now);
        if (live)
        {
            using var feed = LiveFeed.Open(Program, Table, Path.Combine(_root, "live"), session.Rules)!;
            foreach (var tens in new[] { 0, thousands * 100 })
            {
                Answer(feed, StandInMachine.WithList(StandInMachine.MemoryAfter(tens, 1, over: false), 1000, 500, "ABC"));
                session.Look(feed.Read(), Log, Unlocks, null, Now.AddSeconds(20));
                session.Look(feed.Read(), Log, Unlocks, null, Now.AddSeconds(20));
            }
        }

        var (first, second) = place switch { 1 => (thousands, 1000), 2 => (1000, thousands), _ => (1000, 500) };
        File.WriteAllBytes(MemoryFile, StandInMachine.WithList(StandInMachine.MemoryAfter(thousands * 100, 1), first, second, "ME"));
        var finished = session.End(Log, Unlocks, null, Now.AddMinutes(5))!;
        Assert.Equal(place, Assert.Single(Log.Read()).Place);
        Assert.Equal(place is not null, Unlocks.Read().Any(one => one.Achievement == "table-listed"));
        Assert.Equal(place == 1, finished.Unlocked.Any(one => one.Id == "table-topped"));
    }

    [Fact]
    public void ARuleThatIsChangedDuringTheGameIsNoticed()
    {
        File.WriteAllBytes(MemoryFile, StandInMachine.MemoryAfter(100, 4));
        var session = PlaySession.Begin(Program, Table, Now);
        using var feed = LiveFeed.Open(Program, Table, Path.Combine(_root, "live"), session.Rules)!;
        void Look(byte[] memory)
        {
            Answer(feed, memory);
            Assert.Empty(session.Look(feed.Read(), Log, Unlocks, null, Now.AddSeconds(20)));
            Assert.Empty(session.Look(feed.Read(), Log, Unlocks, null, Now.AddSeconds(20)));
        }

        // Before a game is on, the memory can hold anything.
        Look(With(StandInMachine.MemoryAfter(100, 4), 2, 5));
        Assert.Empty(session.RuleChanges);
        Look(With(StandInMachine.MemoryAfter(0, 5, over: false), 2, 5));
        Assert.Equal([new RuleChange("Balls per game", "5", "3")], session.RuleChanges);

        // Putting it back before the end does not help.
        File.WriteAllBytes(MemoryFile, StandInMachine.MemoryAfter(300, 5));
        Assert.Empty(session.End(Log, Unlocks, null, Now.AddMinutes(5))!.Unlocked);
        Assert.True(Assert.Single(Log.Read()).ChangedRules);
    }

    [Fact]
    public void PicturesAreAskedForByTheRomAndCounted()
    {
        using var feed = LiveFeed.Open(Program, Table, Path.Combine(_root, "live"), picturesOf: rom => rom == StandInMachine.Rom ? [0x1fUL, ulong.MaxValue] : [])!;
        var request = File.ReadAllLines(feed.RequestFile);
        Assert.Equal(["picture 000000000000001f", "picture ffffffffffffffff"], request[^2..]);

        Assert.Null(feed.Read());
        Assert.Empty(feed.Pictures);
        File.WriteAllText(request[0], $"{StandInMachine.Rom} {StandInMachine.Rom} .\n12:1 .\nffffffffffffffff:2 .\n");
        feed.Read();
        Assert.Equal((ulong.MaxValue, 2), (Assert.Single(feed.Pictures).Key, feed.Pictures[ulong.MaxValue]));

        // Half a line says nothing new.
        File.WriteAllText(request[0], $"{StandInMachine.Rom} {StandInMachine.Rom} .\n12:1 .\nffffffffffffffff:");
        feed.Read();
        Assert.Equal(2, feed.Pictures[ulong.MaxValue]);
    }

    [Fact]
    public void ATableWithoutAMachineIsNotAskedAbout() =>
        Assert.Null(LiveFeed.Open(Program, Table with { RequiredRom = null }, Path.Combine(_root, "live")));

    [Theory]
    [InlineData("other_1", null)]
    [InlineData("unknown", null)]
    [InlineData(null, "VPinMAME")]
    public void ATableThatChoosesItsRomItselfIsFollowedOnceItRuns(string? named, string? emulator)
    {
        // The script names one ROM first, or none, or one without a map, and the table runs another.
        StandInMachine.WriteMaps(Program, "other_1", StandInMachine.Rom);
        File.WriteAllBytes(MemoryFile, StandInMachine.MemoryAfter(100, 4));
        File.WriteAllBytes(MemoryFile.Replace(StandInMachine.Rom, "other_1"), With(StandInMachine.MemoryAfter(100, 4), 2, 5));
        var table = Table with { RequiredRom = named, Emulator = emulator };
        var session = PlaySession.Begin(Program, table, Now);
        using var feed = LiveFeed.Open(Program, table, Path.Combine(_root, "live"))!;
        IEnumerable<string> Look() => session.Look(feed.Read(), Log, Unlocks, null, Now.AddSeconds(20)).Select(one => one.Id);

        // All the plugin says is which machine is running.
        File.WriteAllText(File.ReadAllLines(feed.RequestFile)[0], $"{StandInMachine.Rom} {StandInMachine.Rom} .\n");
        Assert.Empty(Look());
        Assert.Empty(Look());
        Assert.Equal(StandInMachine.Rom, File.ReadAllLines(feed.RequestFile)[1]);

        Answer(feed, StandInMachine.MemoryAfter(0, 5, over: false));
        Assert.Empty(Look());
        Assert.Equal(["table-games-1"], Look());
        Answer(feed, StandInMachine.MemoryAfter(300, 5, over: false));
        Assert.Empty(Look().Concat(Look()));

        // The memory never changes on the disk, so the score is the one that was seen.
        var finished = session.End(Log, Unlocks, null, Now.AddSeconds(50))!;
        Assert.Equal(StandInMachine.Rom, finished.Rom);
        Assert.Empty(finished.RuleChanges);
        Assert.Equal([3000], finished.Result!.Scores);
    }

    [Fact]
    public void AMachineThatStartsShowsTheLastScoreAndThatIsNoGame()
    {
        var game = new LiveGame(Reading(StandInMachine.MemoryAfter(500, 4)));

        Assert.Null(game.See(Reading(StandInMachine.MemoryAfter(500, 4))));

        // Test patterns while it starts, zeros while nobody plays, and the last score again.
        Assert.Null(game.See(Reading(StandInMachine.MemoryAfter(555555, 4, secondInTens: 55))));
        Assert.Null(game.See(Reading(StandInMachine.MemoryAfter(0, 4))));
        Assert.Null(game.See(Reading(StandInMachine.MemoryAfter(777, 4))));

        // Then someone starts a game.
        Assert.Equal(1, game.See(Reading(StandInMachine.MemoryAfter(0, 5, over: false)))!.Games);
        Assert.Equal([1200], game.See(Reading(StandInMachine.MemoryAfter(120, 5, over: false)))!.Scores);
    }

    [Fact]
    public void AGameThatDoesNotStartAtZeroCountsOnceTheMachineSaysItIsOn()
    {
        var over = new MachineReading([1500, 1500], 1, true, null, new Dictionary<string, long>());
        var game = new LiveGame(over);

        Assert.Null(game.See(over));
        game.See(over with { GameOver = false });
        Assert.Equal(541540, game.See(over with { GameOver = false, Scores = [541540, 1500] })!.OwnScore);
    }

    [Fact]
    public void AMachineThatUsesHalfOfEachByteIsReadThatWayWhileItRuns()
    {
        // The first player's score is in working memory, a digit to a byte, with something else in the other half.
        var maps = Path.Combine(_root, "install", "plugins", "pinmame", "memmaps");
        var (platform, map) = (Path.Combine(maps, "platforms", "sample.json"), Path.Combine(maps, "maps", "sample.map.json"));
        File.WriteAllText(platform, File.ReadAllText(platform).Replace("\"type\": \"ram\"", "\"type\": \"ram\", \"nibble\": \"low\"", StringComparison.Ordinal));
        File.WriteAllText(map, File.ReadAllText(map).Replace("\"start\": \"0x1039\", \"length\": 3", "\"start\": \"0x0100\", \"length\": 4", StringComparison.Ordinal));

        using var feed = LiveFeed.Open(Program, Table, Path.Combine(_root, "live"))!;
        var ranges = File.ReadAllLines(feed.RequestFile).Skip(2).ToList();
        Assert.Equal("100 4", ranges[0]);
        var rest = ranges.Skip(1).Sum(range => Convert.ToInt32(range.Split(' ')[1], 16));

        var live = feed.Parse($"{StandInMachine.Rom} {StandInMachine.Rom} f4a3b0c1{new string('0', rest * 2)}.")!;
        Assert.Equal(43010, live.Scores![0]);
    }

    [Fact]
    public void AchievementsUnlockWhileTheTableIsPlayedAndOnlyOnce()
    {
        File.WriteAllBytes(MemoryFile, StandInMachine.WithList(StandInMachine.MemoryAfter(100, 4), 90, 50));
        var session = PlaySession.Begin(Program, Table, Now);
        IEnumerable<string> Look(byte[]? memory, int seconds) =>
            session.Look(memory is null ? null : Reading(memory), Log, Unlocks, null, Now.AddSeconds(seconds)).Select(one => one.Id);

        Assert.Empty(Look(null, 1));
        Assert.Empty(Look(StandInMachine.MemoryAfter(100, 4), 3));
        Assert.Equal(["table-games-1"], Look(StandInMachine.MemoryAfter(0, 5, over: false), 20));
        Assert.Empty(Look(StandInMachine.MemoryAfter(4000, 5, over: false), 40));

        // A score is good enough for the list once the game is over.
        Assert.Empty(Look(StandInMachine.MemoryAfter(6000, 5, over: false), 60));
        Assert.Equal(["table-listed"], Look(StandInMachine.MemoryAfter(6000, 5), 61));
        Assert.Empty(Look(StandInMachine.MemoryAfter(0, 6, over: false), 62));
        Assert.Empty(Look(StandInMachine.MemoryAfter(9500, 6, over: false), 90));
        Assert.Equal(["table-topped"], Look(StandInMachine.MemoryAfter(9500, 6), 91));

        // They are kept right away, and closing the table adds the play and nothing twice.
        Assert.Equal(3, Unlocks.Read().Count);
        File.WriteAllBytes(MemoryFile, StandInMachine.WithList(StandInMachine.MemoryAfter(9500, 6), 95, 90));
        var finished = session.End(Log, Unlocks, null, Now.AddSeconds(100))!;
        Assert.Equal(["table-games-1", "table-listed", "table-topped"], finished.Unlocked.Select(one => one.Id));
        Assert.Equal(3, Unlocks.Read().Count);
        Assert.Equal([95000], Assert.Single(Log.Read()).Scores);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AScoreTheMachineNeverSavesIsKeptFromTheGame(bool over)
    {
        var session = PlaySession.Begin(Program, Table, Now);
        session.Look(Reading(StandInMachine.MemoryAfter(0, 0, over: false)), Log, Unlocks, null, Now.AddSeconds(20));
        session.Look(Reading(StandInMachine.MemoryAfter(300, 1, over: false)), Log, Unlocks, null, Now.AddSeconds(40));
        session.Look(Reading(StandInMachine.MemoryAfter(300, 1, over: over)), Log, Unlocks, null, Now.AddSeconds(45));

        var finished = session.End(Log, Unlocks, null, Now.AddSeconds(50))!;
        Assert.Equal([3000], finished.Result!.Scores);

        // A game that was left early makes no high score.
        Assert.Equal(over, finished.IsBest);
        Assert.Equal(over ? 1 : null, finished.Rank);
        Assert.Equal(over ? [3000] : [], HighScores.Of(Log.Read(), Table.TablePath, null).Select(score => score.Score));
    }

    [Fact]
    public void AScoreTheFileLeavesOutIsTakenFromTheGame()
    {
        File.WriteAllBytes(MemoryFile, StandInMachine.MemoryAfter(0, 4));
        var session = PlaySession.Begin(Program, Table, Now);
        session.Look(Reading(StandInMachine.MemoryAfter(0, 5, over: false)), Log, Unlocks, null, Now.AddSeconds(20));
        session.Look(Reading(StandInMachine.MemoryAfter(300, 5)), Log, Unlocks, null, Now.AddSeconds(40));
        File.WriteAllBytes(MemoryFile, StandInMachine.MemoryAfter(0, 5));

        var finished = session.End(Log, Unlocks, null, Now.AddSeconds(50))!;
        Assert.Equal([3000], finished.Result!.Scores);
        Assert.Equal(1, finished.Rank);
        Assert.Empty(finished.Earlier);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void EveryGameOfASittingGoesOnThePlayersList(bool cleared)
    {
        File.WriteAllBytes(MemoryFile, StandInMachine.MemoryAfter(100, 4));
        var session = PlaySession.Begin(Program, Table, Now);
        void Look(int tens, byte games, bool over = false) => session.Look(Reading(StandInMachine.MemoryAfter(tens, games, over: over)), Log, Unlocks, null, Now.AddSeconds(20));

        // The second game has the best score, but the player starts over in the middle of it.
        foreach (var (tens, games, over) in new (int, byte, bool)[] { (0, 5, false), (300, 5, false), (800, 5, true), (0, 6, false), (900, 6, false), (0, 7, false), (500, 7, false) })
        {
            Look(tens, games, over);
        }

        if (cleared)
        {
            Look(0, 7, over: true);
        }

        // The last look comes a moment before the end, so the file can have a little more.
        File.WriteAllBytes(MemoryFile, StandInMachine.MemoryAfter(cleared ? 510 : 500, 7));
        var finished = session.End(Log, Unlocks, null, Now.AddSeconds(100))!;

        Assert.Equal([8000], finished.Earlier);
        Assert.False(finished.IsBest);
        Assert.Equal(2, finished.Rank);
        Assert.Equal([8000, cleared ? 5100 : 5000], HighScores.Of(Log.Read(), Table.TablePath, null).Select(score => score.Score));
        Assert.Equal(8000, PlayLog.BestOf(Log.Read(), Table.TablePath, null));
    }

    [Fact]
    public void AGameForTwoIsOnNobodysList()
    {
        var games = new EarlierGames();
        static PlayResult Scores(params long[] scores) => new(scores, 1, true, 3, new Dictionary<string, long>());
        games.See(1, Scores(500));
        games.See(2, Scores(500));
        games.See(2, Scores(900, 700));
        games.See(1, Scores());
        Assert.Empty(games.Scores);

        games.See(null, Scores(400));
        games.See(null, Scores());
        Assert.Equal([400], games.Scores);
    }

    [Fact]
    public void ThePlayersListHasOnlyThatTablesGamesTheBestFirst()
    {
        static PlayRecord Play(string table, string? file, int day, params long[] scores) =>
            new(table, null, file, "", Now.AddDays(day), 60, scores, 1, true, 3, new Dictionary<string, long>());
        PlayRecord[] plays = [Play("a", "f", 0, 200), Play("b", null, 1, 900), Play("a", "f", 2, 300, 800), Play("moved", "f", 3, 500), Play("a", "f", 4, 200), Play("a", "f", 5, 0)];

        Assert.Equal([new(500, Now.AddDays(3)), new(200, Now), new(200, Now.AddDays(4))], HighScores.Of(plays, "a", "f"));
        Assert.Empty(HighScores.Of(plays, "c", null));
    }

    [Fact]
    public void ATableWithoutAMachineUnlocksByTheClock()
    {
        var session = PlaySession.Begin(Program, Table with { RequiredRom = null }, Now);
        Assert.Empty(session.Look(null, Log, Unlocks, null, Now.AddSeconds(59)));
        Assert.Equal(["table-games-1"], session.Look(null, Log, Unlocks, new CatalogGame { Id = "g" }, Now.AddSeconds(61)).Select(one => one.Id));
        Assert.Equal(["all-hours-10"], session.Look(null, Log, Unlocks, new CatalogGame { Id = "g" }, Now.AddHours(10)).Select(one => one.Id));
    }

    [Theory]
    [InlineData("", "\n[Plugin.VpxStudioLive]\nEnable = 1\n")]
    [InlineData("[Player]\r\nVolume = 3\r\n", "[Player]\r\nVolume = 3\r\n\r\n[Plugin.VpxStudioLive]\r\nEnable = 1\r\n")]
    [InlineData("[Plugin.VpxStudioLive]\nEnable = \n\n[Plugin.Other]\nEnable = 0\n", "[Plugin.VpxStudioLive]\nEnable = 1\n\n[Plugin.Other]\nEnable = 0\n")]
    [InlineData("[Plugin.VpxStudioLive]\n[Plugin.Other]\nEnable = 0\n", "[Plugin.VpxStudioLive]\nEnable = 1\n[Plugin.Other]\nEnable = 0\n")]
    [InlineData("[Plugin.VpxStudioLive]\nEnable = 1\n", "[Plugin.VpxStudioLive]\nEnable = 1\n")]
    public void OnlyThePluginsOwnLineChangesInTheSettings(string before, string after) => Assert.Equal(after, LivePlugin.SwitchedOn(before));

    [Fact]
    public void TheSoundGetsLouderWithoutBeingCutOff()
    {
        static short[] At(int volume, params short[] samples) =>
            System.Runtime.InteropServices.MemoryMarshal.Cast<byte, short>(UnlockSound.Louder(System.Runtime.InteropServices.MemoryMarshal.AsBytes<short>(samples).ToArray(), volume)).ToArray();

        Assert.Equal([0, 0], At(0, 9000, -9000));
        Assert.InRange(At(80, 1000)[0], 4900, 5100);
        short[] rising = [0, 2000, 4000, 8000, 16000, 32000];
        foreach (var volume in new[] { 20, 80, 100 })
        {
            var louder = At(volume, rising);
            Assert.Equal(louder.Order(), louder);
            Assert.Equal(louder.Select(sample => (short)-sample), At(volume, [.. rising.Select(sample => (short)-sample)]));
        }
    }

    [Fact]
    public void ThePluginIsInstalledUpdatedAndTakenOut()
    {
        var name = OperatingSystem.IsWindows() ? "plugin-vpxstudio-live64.dll" : "plugin-vpxstudio-live.so";
        var app = Directory.CreateDirectory(Path.Combine(_root, "app", "vpx-plugin")).Parent!.FullName;
        Assert.Null(LivePlugin.Source(app));
        File.WriteAllText(Path.Combine(app, "vpx-plugin", name), "one");
        File.WriteAllText(Path.Combine(app, "vpx-plugin", "plugin.cfg"), "[configuration]");
        var source = LivePlugin.Source(app)!;
        var settings = Path.Combine(_root, "VPinballX.ini");
        File.WriteAllText(settings, "[Player]\nVolume = 3\n");

        Assert.False(LivePlugin.IsReady(Program, source, settings));
        LivePlugin.Install(Program, source, settings);
        Assert.True(LivePlugin.IsReady(Program, source, settings));
        var installed = Path.Combine(_root, "install", "plugins", "vpxstudio-live", name);
        Assert.Equal("one", File.ReadAllText(installed));

        File.WriteAllText(Path.Combine(source, name), "two");
        Assert.False(LivePlugin.IsReady(Program, source, settings));
        LivePlugin.Install(Program, source, settings);
        Assert.Equal("two", File.ReadAllText(installed));

        LivePlugin.Remove(Program);
        Assert.False(File.Exists(installed));
        Assert.True(Directory.Exists(Path.Combine(_root, "install", "plugins", "pinmame")));
    }
}
