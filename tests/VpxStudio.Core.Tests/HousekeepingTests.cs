using System.IO.Compression;
using VpxStudio.Core.Library;
using VpxStudio.Tests.Shared;

namespace VpxStudio.Core.Tests;

/// <summary>Looking after a collection: the big files nothing reads, and backups of what can't be downloaded again.</summary>
public sealed class HousekeepingTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 12, 28, 9, 30, 0, TimeSpan.Zero);
    private readonly string _root = Directory.CreateTempSubdirectory("vpxstudio-test-").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private string Tables => Path.Combine(_root, "Tables");
    private string Folder => Path.Combine(Tables, "Comet Chasers (Northwind 1987)");

    /// <summary>A file of a size, without writing that much.</summary>
    private static void Put(string path, long megabytes)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var file = File.Create(path);
        file.SetLength(megabytes * 1024 * 1024);
    }

    private async Task<LocalLibrary> LibraryAsync()
    {
        TableFile.Write(Path.Combine(Folder, "Comet Chasers (Northwind 1987) v2.vpx"), StandInMachine.Script());
        return LocalLibrary.Scan(Tables, new TableMatcher(await Sample.CatalogAsync()));
    }

    [Fact]
    public async Task OnlyBigFilesThatNothingReadsAreLeftovers()
    {
        Put(Path.Combine(Folder, "Music.rar"), 25);
        Put(Path.Combine(Folder, "small notes.zip"), 1);
        Put(Path.Combine(Folder, "Comet Chasers (Northwind 1987) v2.directb2s"), 40);
        Put(Path.Combine(Folder, "pinmame", "roms", StandInMachine.Rom + ".zip"), 30);
        Put(Path.Combine(Folder, "pinmame", "roms", "comet_pro-1_00_0.sdcard.raw.zip"), 60);
        Put(Path.Combine(Folder, "pinmame", "roms", "other_100.zip"), 2);

        // A ROM the emulator knows stays, though no table here names it: a script can choose its ROM in ways nobody can read.
        Put(Path.Combine(Folder, "pinmame", "roms", "other_1.zip"), 25);
        var program = Path.Combine(_root, "install", "VPinballX_BGFX");
        Directory.CreateDirectory(Path.GetDirectoryName(RomCatalog.PathFor(program))!);
        File.WriteAllText(RomCatalog.PathFor(program), $$"""
            { "drivers": [
              { "id": "{{StandInMachine.Rom}}", "description": "Sample (1.00)", "manufacturer": "Eastwick", "root_driver": "{{StandInMachine.Rom}}" },
              { "id": "other_1", "description": "Other (1.00)", "manufacturer": "Eastwick", "root_driver": "other_1" }
            ] }
            """);
        Put(Path.Combine(Folder, "medias", "video.zip"), 90);

        // A table the list has no game for is looked after like any other.
        TableFile.Write(Path.Combine(Tables, "Homemade", "Homemade.vpx"), "' no machine");
        Put(Path.Combine(Tables, "Homemade", "Sounds.7z"), 22);

        // A table that names no ROM and has some all the same keeps them all.
        Put(Path.Combine(Tables, "Homemade", "pinmame", "roms", "own_machine.zip"), 40);

        var library = await LibraryAsync();
        var found = Leftovers.Find(library, RomCatalog.Load(program));

        // The card image among the ROMs and the archive beside the table, the biggest first. The ROM the table asks for,
        // the backglass, what is small and what lies in the table's other folders are not anyone's leftovers.
        Assert.Equal(["comet_pro-1_00_0.sdcard.raw.zip", "Music.rar", "Sounds.7z"], found.Select(one => Path.GetFileName(one.Path)));
        Assert.Equal(60L * 1024 * 1024, found[0].Size);
        Assert.StartsWith("A file among the ROMs", found[0].Why, StringComparison.Ordinal);
        Assert.StartsWith("An archive or disk image beside the table", found[1].Why, StringComparison.Ordinal);

        // Without the emulator's list nobody can tell a ROM from a leftover, so nothing among the ROMs is named.
        Assert.Equal(["Music.rar", "Sounds.7z"], Leftovers.Find(library, RomCatalog.Empty).Select(one => Path.GetFileName(one.Path)));
    }

    [Fact]
    public async Task ABackupKeepsScoresAndSettingsAndPutsThemBack()
    {
        var memory = Path.Combine(Folder, "pinmame", "nvram", StandInMachine.Rom + ".nv");
        var levels = Path.Combine(Folder, "pinmame", "cfg", StandInMachine.Rom + ".cfg");
        var options = Path.Combine(Folder, "Comet Chasers (Northwind 1987) v2.ini");
        foreach (var (file, text) in new[] { (memory, "high scores"), (levels, "levels"), (options, "[Player]\nSoundVolume = 40\n") })
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file, text);
        }

        Put(Path.Combine(Folder, "pinmame", "roms", StandInMachine.Rom + ".zip"), 1);

        // A table the list has no game for has settings worth keeping too.
        TableFile.Write(Path.Combine(Tables, "Homemade", "Homemade.vpx"), "' no machine");
        var homemade = Path.Combine(Tables, "Homemade", "Homemade.ini");
        File.WriteAllText(homemade, "[Player]\nSoundVolume = 70\n");
        var library = await LibraryAsync();
        var backups = Path.Combine(_root, "backups");
        Assert.Empty(TableBackup.List(backups));

        var made = TableBackup.Create(library, backups, Now)!;
        Assert.Equal((2, Now), (made.Tables, made.Made));
        using (var zip = ZipFile.OpenRead(made.Path))
        {
            // What can be downloaded again is not in it.
            Assert.Equal(
                ["Comet Chasers (Northwind 1987)/Comet Chasers (Northwind 1987) v2.ini", $"Comet Chasers (Northwind 1987)/pinmame/cfg/{StandInMachine.Rom}.cfg", $"Comet Chasers (Northwind 1987)/pinmame/nvram/{StandInMachine.Rom}.nv", "Homemade/Homemade.ini"],
                zip.Entries.Select(entry => entry.FullName).Order(StringComparer.Ordinal));
        }

        var listed = Assert.Single(TableBackup.List(backups));
        Assert.Equal((made.Path, 2), (listed.Path, listed.Tables));

        // Scores are lost and a setting is changed. The backup puts both back, and leaves alone what it never had.
        File.WriteAllText(memory, "wiped");
        File.WriteAllText(homemade, "changed");
        File.Delete(options);
        File.WriteAllText(Path.Combine(Folder, "pinmame", "nvram", "another.nv"), "kept");
        Assert.Equal(2, TableBackup.Restore(made.Path, library));
        Assert.Equal("high scores", File.ReadAllText(memory));
        Assert.Equal("[Player]\nSoundVolume = 70\n", File.ReadAllText(homemade));
        Assert.Equal("[Player]\nSoundVolume = 40\n", File.ReadAllText(options));
        Assert.Equal("kept", File.ReadAllText(Path.Combine(Folder, "pinmame", "nvram", "another.nv")));
    }

    [Fact]
    public async Task ABackupOnlyWritesWhereBackupsComeFrom()
    {
        Put(Path.Combine(Folder, "pinmame", "roms", StandInMachine.Rom + ".zip"), 1);
        var library = await LibraryAsync();
        var archive = Path.Combine(_root, "tables 2026-12-28 09.30.00.zip");
        using (var zip = ZipFile.Open(archive, ZipArchiveMode.Create))
        {
            foreach (var name in new[]
            {
                "Comet Chasers (Northwind 1987)/pinmame/nvram/ok.nv", "Comet Chasers (Northwind 1987)/pinmame/roms/planted.zip", "Comet Chasers (Northwind 1987)/script.vbs",
                "Comet Chasers (Northwind 1987)/pinmame/nvram/../../escaped.nv", "A Table That Is Gone/pinmame/nvram/gone.nv", "../outside.ini",
            })
            {
                using var entry = new StreamWriter(zip.CreateEntry(name).Open());
                entry.Write("x");
            }
        }

        Assert.Equal(1, TableBackup.Restore(archive, library));
        Assert.Equal(
            ["Comet Chasers (Northwind 1987) v2.vpx", Path.Combine("pinmame", "nvram", "ok.nv"), Path.Combine("pinmame", "roms", StandInMachine.Rom + ".zip")],
            Directory.GetFiles(Folder, "*", SearchOption.AllDirectories).Select(file => Path.GetRelativePath(Folder, file)).Order(StringComparer.Ordinal));
        Assert.False(File.Exists(Path.Combine(_root, "outside.ini")));
        Assert.False(Directory.Exists(Path.Combine(Tables, "A Table That Is Gone")));

        // With no table that has anything to keep, no archive is made.
        Directory.Delete(Path.Combine(Folder, "pinmame", "nvram"), recursive: true);
        Assert.Null(TableBackup.Create(library, Path.Combine(_root, "none"), Now));
        Assert.Empty(Directory.GetFiles(Path.Combine(_root, "none")));
    }
}
