using VpxStudio.Core.Library;
using VpxStudio.Tests.Shared;

namespace VpxStudio.Core.Tests;

/// <summary>How loud machines were in real games, and what makes the tables alike.</summary>
public sealed class EvenVolumeTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("vpxstudio-test-").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private string Tables => Path.Combine(_root, "Tables");
    private LoudnessLog Log => new(Path.Combine(_root, "data", "loudness.json"));

    private string Add(string folder, string rom)
    {
        var path = Path.Combine(Tables, folder, folder + ".vpx");
        TableFile.Write(path, StandInMachine.Script().Replace(StandInMachine.Rom, rom, StringComparison.Ordinal));
        return path;
    }

    private async Task<LocalLibrary> LibraryAsync() => LocalLibrary.Scan(Tables, new TableMatcher(await Sample.CatalogAsync()));

    [Theory]
    [InlineData("sound 05714 013613 001130.", 0.5714, 0.13613, 113.0)]
    [InlineData("sound 00000 000000 000000.", 0.0, 0.0, 0.0)]
    public void TheLineThePluginWritesIsRead(string line, double peak, double level, double seconds) =>
        Assert.Equal(new HeardSound(peak, level, seconds), HeardSound.Parse(line));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("sound 05714 013613 001130")]
    [InlineData("sound 05714 013613 0011.")]
    [InlineData("sound 0571x 013613 001130.")]
    [InlineData("41:3 .")]
    public void ALineThatIsNotAllThereIsNotRead(string? line) => Assert.Null(HeardSound.Parse(line));

    [Fact]
    public void WhatWasHeardIsKeptAsTheEmulatorStartsTheMachine()
    {
        // The game was played with the emulator's levels at five times what it starts them at.
        Log.Add("soft_100", new HeardSound(0.6, 0.15, 100), times: 5);
        var kept = Log.Of("SOFT_100")!;
        Assert.Equal((0.12, 0.03, 100.0), (Math.Round(kept.Peak, 6), Math.Round(kept.Level, 6), kept.Seconds));

        // A second game counts by how long it had sound, and the highest level stays the highest.
        Log.Add("soft_100", new HeardSound(0.1, 0.06, 300), times: 1);
        kept = Log.Of("soft_100")!;
        Assert.Equal((0.12, 400.0), (Math.Round(kept.Peak, 6), kept.Seconds));
        Assert.Equal(Math.Sqrt(((0.03 * 0.03 * 100) + (0.06 * 0.06 * 300)) / 400), kept.Level, 9);

        // A few seconds of sound say nothing, and neither does silence.
        Log.Add("brief_100", new HeardSound(0.5, 0.1, 4), times: 1);
        Log.Add("mute_100", new HeardSound(0, 0, 60), times: 1);
        Assert.Null(Log.Of("brief_100"));
        Assert.Null(Log.Of("mute_100"));
        Assert.Null(Log.Of("never_100"));
    }

    [Fact]
    public async Task TablesThatStandOutAreSetToTheMiddleOne()
    {
        var soft = Add("Soft One", "soft_100");
        Add("Middle One", "mid_100");
        Add("Other One", "other_100");
        var loud = Add("Loud One", "loud_100");
        var sharp = Add("Sharp One", "sharp_100");
        Add("Brief One", "brief_100");
        Add("Unheard One", "never_100");
        var log = Log;
        log.Add("soft_100", new HeardSound(0.2, 0.04, 120), 1);
        log.Add("mid_100", new HeardSound(0.5, 0.10, 120), 1);
        log.Add("other_100", new HeardSound(0.5, 0.10, 120), 1);
        log.Add("loud_100", new HeardSound(0.9, 0.21, 120), 1);

        // Soft too, but its loudest moment is so high that it can only go up a little.
        log.Add("sharp_100", new HeardSound(0.7, 0.045, 120), 1);

        // Not heard for long enough to be judged.
        log.Add("brief_100", new HeardSound(0.9, 0.5, 12), 1);
        var library = await LibraryAsync();

        var advice = EvenVolume.Advise(library, log, settingsFile: null);

        // The middle one of the five is at 0.10, and the one furthest from it comes first. Twice as loud is as far as it
        // goes without the emulator's own levels, and a loudest moment of 0.7 leaves room for 140 percent.
        Assert.Equal(["Soft One", "Sharp One", "Loud One"], advice.Take(3).Select(one => one.Table.Name));
        Assert.Equal([(100, 200, true), (100, 140, true), (100, 50, true), (100, 100, false), (100, 100, false)], advice.Select(one => (one.Now, one.Suggested, one.Changes)));
        Assert.True(advice[0].Decibels < -7 && advice[2].Decibels > 6 && advice[3].Decibels == 0);

        foreach (var one in advice.Where(one => one.Changes))
        {
            EvenVolume.Apply(one);
        }

        Assert.Contains("AudioSource.PinMAME.Gain = 2", File.ReadAllText(Path.ChangeExtension(soft, ".ini")), StringComparison.Ordinal);
        Assert.Contains("AudioSource.PinMAME.Gain = 0.5", File.ReadAllText(Path.ChangeExtension(loud, ".ini")), StringComparison.Ordinal);
        Assert.Contains("AudioSource.PinMAME.Gain = 1.4", File.ReadAllText(Path.ChangeExtension(sharp, ".ini")), StringComparison.Ordinal);

        // Set that way, nothing is left to change: the one that is still soft is as high as it can go.
        Assert.DoesNotContain(EvenVolume.Advise(await LibraryAsync(), log, settingsFile: null), one => one.Changes);
    }

    [Fact]
    public async Task OneTableAloneHasNothingToBeComparedWith()
    {
        Add("Only One", "only_100");
        var log = Log;
        log.Add("only_100", new HeardSound(0.5, 0.1, 120), 1);
        Assert.Empty(EvenVolume.Advise(await LibraryAsync(), log, settingsFile: null));
    }
}
