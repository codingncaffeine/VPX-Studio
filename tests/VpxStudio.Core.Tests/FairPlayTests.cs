using System.IO.Compression;
using VpxStudio.Core.Library;
using VpxStudio.Core.Play;
using VpxStudio.Tests.Shared;

namespace VpxStudio.Core.Tests;

public sealed class FairPlayTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("vpxstudio-fair-").FullName;

    private string TablePath => Path.Combine(_root, "Sample", "Sample.vpx");
    private string Settings => Path.Combine(_root, "VPinballX.ini");
    private string Recordings => Path.Combine(_root, "Sample", "pinmame", "inp");
    private LocalTable Table => new(TablePath, [StandInMachine.Rom], false, false) { RequiredRom = StandInMachine.Rom };

    public FairPlayTests()
    {
        Directory.CreateDirectory(Path.Combine(_root, "Sample"));
        TableFile.Write(TablePath, TableFile.ScriptFor(StandInMachine.Rom));
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Fact]
    public void AChangedTableOrScriptHasAnotherChecksum()
    {
        var before = FairPlay.Read(TablePath, null)!;
        Assert.Equal(64, before.Table.Length);
        Assert.Null(before.Script);
        Assert.Empty(before.Aids);

        File.WriteAllText(Path.ChangeExtension(TablePath, ".vbs"), "' other rules");
        var scripted = FairPlay.Read(TablePath, null)!;
        Assert.Equal(before.Table, scripted.Table);
        Assert.NotNull(scripted.Script);

        TableFile.Write(TablePath, TableFile.ScriptFor("other_1"));
        Assert.NotEqual(before.Table, FairPlay.Read(TablePath, null)!.Table);
        Assert.Null(FairPlay.Read(Path.Combine(_root, "missing.vpx"), null));
    }

    [Theory]
    [InlineData("[Editor]\nBallControlAlwaysOn = \nThrowBallsAlwaysOn =", "")]
    [InlineData("[Editor]\nBallControlAlwaysOn = 0\nThrowBallsAlwaysOn = 0", "")]
    [InlineData("[Editor]\n; BallControlAlwaysOn = 1", "")]
    [InlineData("[Other]\nBallControlAlwaysOn = 1", "")]
    [InlineData("[Editor]\nBallControlAlwaysOn = 1", "BallControl")]
    [InlineData("[editor]\r\nthrowballsalwayson=1\r\n", "ThrownBalls")]
    [InlineData("[Player]\nFlipperPhysicsStrength2 =\nPhysicsSetName0 = Mine", "")]
    [InlineData("[Player]\nFlipperPhysicsStrength2 = 9000\n[Editor]\nBallControlAlwaysOn = 1", "BallControl OwnPhysics")]
    public void AidsThatAreSwitchedOnAreFound(string settings, string aids)
    {
        File.WriteAllText(Settings, settings);

        Assert.Equal(aids, string.Join(' ', FairPlay.AidsOf(TablePath, Settings)));
    }

    [Fact]
    public void ATablesOwnSettingsCountToo()
    {
        File.WriteAllText(Settings, "[Editor]\nBallControlAlwaysOn = 0");
        File.WriteAllText(Path.ChangeExtension(TablePath, ".ini"), "[Editor]\nBallControlAlwaysOn = 1");

        Assert.Equal([PlayAid.BallControl], FairPlay.AidsOf(TablePath, Settings));
    }

    private void Record(string switches)
    {
        File.WriteAllText(Path.Combine(Recordings, "vpxstudio.sw"), switches);
        File.WriteAllBytes(Path.Combine(Recordings, "vpxstudio.inp"), new byte[50_000]);
        File.WriteAllBytes(Path.Combine(Recordings, "vpxstudio.nv"), new byte[8192]);
    }

    [Fact]
    public void ARecordingIsTakenAndNothingOfItIsLeft()
    {
        // The emulator keeps its files somewhere else.
        Assert.False(GameRecording.Prepare(Table));
        Directory.CreateDirectory(Path.Combine(_root, "Sample", "pinmame"));
        Assert.True(GameRecording.Prepare(Table));
        Record("# PinMAME switch log\ngame smpl_1\nrtc 2026-12-26 16:55:12\n2500 22 1\n2610 22 0\n61500 -7 1\n");

        var recording = GameRecording.Collect(Table)!;

        Assert.Equal(("smpl_1", 3, 61.5), (recording.Rom, recording.Changes, recording.Length.TotalSeconds));
        using var archive = new ZipArchive(new MemoryStream(recording.Packed));
        Assert.Equal(["vpxstudio.inp", "vpxstudio.nv", "vpxstudio.sw"], archive.Entries.Select(entry => entry.Name).Order());
        Assert.InRange(recording.Packed.Length, 1, 2000);
        Assert.False(Directory.Exists(Recordings));
        Assert.Null(GameRecording.Collect(Table));
    }

    [Fact]
    public void TheRecordingsOfThePlayerAreLeftAlone()
    {
        Directory.CreateDirectory(Recordings);
        File.WriteAllText(Path.Combine(Recordings, "mine.inp"), "mine");
        File.WriteAllText(Path.Combine(Recordings, "vpxstudio.sw"), "game old_1\n1 1 1\n");

        // One that was left behind is not taken for the next game's.
        Assert.True(GameRecording.Prepare(Table));
        Assert.Null(GameRecording.Collect(Table));
        Assert.Equal(["mine.inp"], Directory.GetFiles(Recordings).Select(Path.GetFileName));
    }

    [Theory]
    [InlineData("")]
    [InlineData("game smpl_1\n")]
    [InlineData("12 3 1\n")]
    [InlineData("game smpl_1\nnonsense\n12 3 7\n")]
    public void ARecordingThatSaysNothingIsNoRecording(string switches)
    {
        Directory.CreateDirectory(Recordings);
        Record(switches);

        Assert.Null(GameRecording.Collect(Table));
    }

    [Fact]
    public void OnlyTheBestGameOfATableIsKept()
    {
        var folder = Path.Combine(_root, "best");
        var proofs = new ScoreProofs(folder);
        var proof = new ScoreProof("a-B_9", "smpl_1", 1000, DateTimeOffset.UnixEpoch, 300, 290, new FairPlay("aa", null, [PlayAid.ThrownBalls]));
        Assert.Null(proofs.Find("a-B_9"));
        Assert.True(proofs.Keep(proof, new GameRecording("smpl_1", 5, TimeSpan.FromSeconds(290), [1, 2])));
        Assert.True(proofs.Keep(proof with { Score = 2000 }, new GameRecording("smpl_1", 5, TimeSpan.FromSeconds(290), [3])));

        var (kept, recording) = proofs.Find("a-B_9")!.Value;
        Assert.Equal((2000, "aa"), (kept.Score, kept.Fair.Table));
        Assert.Equal([PlayAid.ThrownBalls], kept.Fair.Aids);
        Assert.Equal([3], recording);
        Assert.Equal(2, Directory.GetFiles(folder).Length);

        // A name that leads somewhere else is never used.
        Assert.False(proofs.Keep(proof with { FileId = "../outside" }, new GameRecording("smpl_1", 5, TimeSpan.Zero, [1])));
        Assert.Null(proofs.Find("../a-B_9"));
        File.WriteAllText(Path.Combine(folder, "a-B_9.json"), "{ half");
        Assert.Null(proofs.Find("a-B_9"));
    }

    [Fact]
    public void ThePluginIsToldToRecordOnlyWithAnEmulatorThatIsThere()
    {
        var program = Path.Combine(_root, "install", "VPinballX_BGFX");
        StandInMachine.WriteMaps(program);
        using (var feed = LiveFeed.Open(program, Table, Path.Combine(_root, "live"), records: true)!)
        {
            Assert.DoesNotContain("record vpxstudio", File.ReadAllLines(feed.RequestFile));
        }

        var library = Path.Combine(_root, "install", "plugins", "pinmame", OperatingSystem.IsWindows() ? "pinmame64.dll" : OperatingSystem.IsMacOS() ? "libpinmame.dylib" : "libpinmame.so");
        File.WriteAllBytes(library, []);
        using (var feed = LiveFeed.Open(program, Table, Path.Combine(_root, "live"), records: true)!)
        {
            Assert.Equal([$"library {library}", "record vpxstudio"], File.ReadAllLines(feed.RequestFile)[^2..]);
        }

        using (var feed = LiveFeed.Open(program, Table, Path.Combine(_root, "live"))!)
        {
            Assert.DoesNotContain("record vpxstudio", File.ReadAllLines(feed.RequestFile));
        }
    }
}
