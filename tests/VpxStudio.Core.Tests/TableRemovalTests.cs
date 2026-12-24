using VpxStudio.Core.Library;

namespace VpxStudio.Core.Tests;

public sealed class TableRemovalTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("vpxstudio-test-").FullName;

    private string Tables => Path.Combine(_root, "Tables");

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private string Put(params string[] parts)
    {
        var path = Path.Combine([Tables, .. parts]);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "12345");
        return path;
    }

    private LocalTable Table(string path) => TableScanner.Scan(Tables).Single(table => table.TablePath == path);

    private IEnumerable<string> Left() =>
        Directory.EnumerateFiles(_root, "*", SearchOption.AllDirectories).Select(path => Path.GetRelativePath(_root, path).Replace('\\', '/')).Order(StringComparer.Ordinal);

    [Fact]
    public async Task ATableWithItsFolderToItselfTakesTheFolderWithIt()
    {
        var table = Put("Comet", "Comet Chasers.vpx");
        Put("Comet", "Comet Chasers.directb2s");
        Put("Comet", "pinmame", "roms", "comet_l4.zip");
        Put("Comet", "pinmame", "nvram", "comet_l4.nv");
        Put("Comet", "user", "VPReg.ini");
        Put("Comet", "cache", "Comet Chasers", "left behind.vpx");
        Put("Other", "Other.vpx");

        var plan = TableRemoval.Plan(Tables, Table(table));

        Assert.True(plan.WholeFolder);
        Assert.Equal([Path.Combine(Tables, "Comet")], plan.Paths);
        Assert.Equal(6, plan.Files);
        Assert.Equal(30, plan.Bytes);

        Assert.Null(await TableRemoval.RemoveAsync(Tables, plan, TableRemoval.DeleteForGoodAsync));
        Assert.Equal(["Tables/Other/Other.vpx"], Left());
    }

    [Fact]
    public async Task ATableThatSharesItsFolderOnlyTakesWhatIsNamedAfterIt()
    {
        var table = Put("Comet", "Comet Chasers 2.0.vpx");
        Put("Comet", "Comet Chasers 2.0.directb2s");
        Put("Comet", "comet chasers 2.0.ini");
        Put("Comet", "medias", "(Wheel) Comet Chasers 2.0.png");
        Put("Comet", "medias", "(Wheel) Comet Chasers 1.0.png");
        Put("Comet", "cache", "Comet Chasers 2.0", "textures.bin");
        Put("Comet", "Comet Chasers 1.0.vpx");
        Put("Comet", "Comet Chasers 1.0.directb2s");
        Put("Comet", "pinmame", "roms", "comet_l4.zip");
        Put("Comet", "notes.txt");

        var plan = TableRemoval.Plan(Tables, Table(table));

        Assert.False(plan.WholeFolder);
        Assert.Equal(5, plan.Files);
        Assert.Null(await TableRemoval.RemoveAsync(Tables, plan, TableRemoval.DeleteForGoodAsync));
        Assert.Equal(
            [
                "Tables/Comet/Comet Chasers 1.0.directb2s",
                "Tables/Comet/Comet Chasers 1.0.vpx",
                "Tables/Comet/medias/(Wheel) Comet Chasers 1.0.png",
                "Tables/Comet/notes.txt",
                "Tables/Comet/pinmame/roms/comet_l4.zip",
            ],
            Left());
    }

    [Fact]
    public async Task ATableWithOtherTablesInFoldersBelowItDoesNotTakeThemAlong()
    {
        var table = Put("Collection", "Top.vpx");
        Put("Collection", "Deeper", "Deeper.vpx");

        var plan = TableRemoval.Plan(Tables, Table(table));

        Assert.False(plan.WholeFolder);
        Assert.Null(await TableRemoval.RemoveAsync(Tables, plan, TableRemoval.DeleteForGoodAsync));
        Assert.Equal(["Tables/Collection/Deeper/Deeper.vpx"], Left());
    }

    [Fact]
    public async Task ATableLyingLooseInTheTablesFolderNeverTakesTheTablesFolder()
    {
        var table = Put("Loose.vpx");
        Put("Loose.directb2s");
        Put("Comet", "Comet.vpx");

        var plan = TableRemoval.Plan(Tables, Table(table));

        Assert.False(plan.WholeFolder);
        Assert.DoesNotContain(Tables, plan.Paths);
        Assert.Null(await TableRemoval.RemoveAsync(Tables, plan, TableRemoval.DeleteForGoodAsync));
        Assert.Equal(["Tables/Comet/Comet.vpx"], Left());
    }

    [Fact]
    public async Task NothingOutsideTheTablesFolderIsEverRemoved()
    {
        var outside = Path.Combine(_root, "Elsewhere", "Mine.vpx");
        Directory.CreateDirectory(Path.GetDirectoryName(outside)!);
        File.WriteAllText(outside, "mine");
        var inside = Put("Comet", "Comet.vpx");

        var error = Assert.Throws<InvalidOperationException>(() => TableRemoval.Plan(Tables, new LocalTable(outside, [], false, false)));
        Assert.Equal("This table is not in your Tables folder anymore.", error.Message);
        Assert.Throws<InvalidOperationException>(() => TableRemoval.Plan(Tables, new LocalTable(Path.Combine(Tables, "Gone", "Gone.vpx"), [], false, false)));

        // A plan that was tampered with, or made for another folder, stops at the first path that is not inside.
        foreach (var bad in new[] { Path.Combine(_root, "Elsewhere"), Tables, Tables + Path.DirectorySeparatorChar, Path.Combine(Tables, "Comet", "..", "..", "Elsewhere") })
        {
            var plan = new RemovalPlan([bad, Path.GetDirectoryName(inside)!], true, bad, 1, 1);
            Assert.Equal(bad, await TableRemoval.RemoveAsync(Tables, plan, TableRemoval.DeleteForGoodAsync));
        }

        Assert.Equal(["Elsewhere/Mine.vpx", "Tables/Comet/Comet.vpx"], Left());
    }

    [Fact]
    public async Task ALinkIsRemovedAsALinkAndWhatItPointsToIsLeftAlone()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Making links needs special rights on Windows.");
        var kept = Path.Combine(_root, "Elsewhere");
        Directory.CreateDirectory(kept);
        File.WriteAllText(Path.Combine(kept, "music.ogg"), "kept");
        var table = Put("Comet", "Comet.vpx");
        Directory.CreateSymbolicLink(Path.Combine(Tables, "Comet", "music"), kept);
        File.CreateSymbolicLink(Path.Combine(Tables, "Comet", "notes.txt"), Path.Combine(kept, "music.ogg"));

        Assert.Null(await TableRemoval.RemoveAsync(Tables, TableRemoval.Plan(Tables, Table(table)), TableRemoval.DeleteForGoodAsync));

        Assert.False(Directory.Exists(Path.Combine(Tables, "Comet")));
        Assert.Equal("kept", File.ReadAllText(Path.Combine(kept, "music.ogg")));

        // A folder that is itself a link goes the same way.
        Directory.CreateSymbolicLink(Path.Combine(Tables, "Linked"), kept);
        Assert.True(await TableRemoval.DeleteForGoodAsync(Path.Combine(Tables, "Linked")));
        Assert.False(Directory.Exists(Path.Combine(Tables, "Linked")));
        Assert.Equal("kept", File.ReadAllText(Path.Combine(kept, "music.ogg")));
    }

    [Fact]
    public async Task WhenOnePathCannotBeTakenTheRestStay()
    {
        var table = Put("Comet", "Comet 2.0.vpx");
        Put("Comet", "Comet 2.0.directb2s");
        Put("Comet", "Comet 1.0.vpx");
        var plan = TableRemoval.Plan(Tables, Table(table));

        var stuck = await TableRemoval.RemoveAsync(Tables, plan, _ => Task.FromResult(false));

        Assert.Equal(table, stuck);
        Assert.Equal(3, Left().Count());
    }
}
