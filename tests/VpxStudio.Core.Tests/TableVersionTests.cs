using System.Text;
using System.Text.Json.Nodes;
using VpxStudio.Core.Catalog;
using VpxStudio.Core.Library;
using VpxStudio.Tests.Shared;

namespace VpxStudio.Core.Tests;

public sealed class TableVersionTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("vpxstudio-version-").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private static readonly CatalogGame Game = Load("""
        [ { "id": "g1", "name": "Sample Table", "manufacturer": "Eastwick", "year": 1973, "ipdbUrl": "https://machines.example/machine.cgi?id=77",
            "tableFiles": [
              { "id": "a", "version": "3.1", "tableFormat": "VPX", "authors": ["Quill1", "brasswork"], "urls": [ { "url": "https://tables.example/3" } ] },
              { "id": "b", "version": "1.4", "tableFormat": "VPX", "authors": ["brasswork"] },
              { "id": "c", "version": "2.0-1.0", "tableFormat": "VPX", "authors": ["tidewater"] },
              { "id": "d", "version": "7.0", "tableFormat": "VPX", "authors": ["harbor", "Quill1"] },
              { "id": "e", "version": "7.5", "tableFormat": "VPX", "authors": ["harbor"] },
              { "id": "f", "version": "9.0", "tableFormat": "FP", "authors": ["orchard"] } ] } ]
        """).Games.Single();

    private static GameCatalog Load(string json) => GameCatalog.LoadAsync(new MemoryStream(Encoding.UTF8.GetBytes(json))).GetAwaiter().GetResult();

    private string Table(string name, string folder = "Sample Folder")
    {
        var path = Path.Combine(_root, folder, name + ".vpx");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, []);
        return path;
    }

    [Theory]
    [InlineData("Sample Table (Eastwick 1973)_Quill(MOD)3.1", "a", "3.1", false)]
    [InlineData("Sample Table (Eastwick 1973)_Quill(MOD)3.0", "a", "3.0", true)]
    [InlineData("Sample Table (Eastwick 1973)_Quill(MOD)3.2", "a", "3.2", false)]
    [InlineData("042 Sample Table (Eastwick 1973) 1.3 Brasswork - Team", "b", "1.3", true)]
    [InlineData("Sample Table (Eastwick 1973) v1.4", "b", "1.4", false)]
    [InlineData("Sample Table_VPX_3.1", "a", "3.1", false)]
    // Nobody is named and no version is the same: it could be any of them.
    [InlineData("Sample Table (Eastwick 1973) v1.3", null, null, false)]
    // The one named made two tables, so only the same version tells which one it is.
    [InlineData("Sample Table (Eastwick 1973) harbor 7.0", "d", "7.0", false)]
    [InlineData("Sample Table (Eastwick 1973) harbor 6.0", null, null, false)]
    // A version that isn't plain numbers can't be called newer.
    [InlineData("Sample Table (Eastwick 1973) tidewater 1.0", "c", "1.0", false)]
    [InlineData("Sample Table (Eastwick 1973)", null, null, false)]
    [InlineData("Sample Table (Eastwick 1973) orchard 8.0", null, null, false)]
    public void AFileNameTellsWhichVersionATableIs(string name, string? entry, string? version, bool newer)
    {
        var found = TableVersions.Of(new LocalTable(Path.Combine(_root, name + ".vpx"), [], false, false), Game);

        Assert.Equal((entry, version, newer), (found?.File.Id, found?.Installed, found?.IsNewer ?? false));
        Assert.NotEqual(true, found?.IsCertain);
    }

    [Theory]
    [InlineData("3.1", "3.1.0", 0)]
    [InlineData("v3.10", "3.9", 1)]
    [InlineData("1.0", "1.0.1", -1)]
    [InlineData("1.0a", "1.0", null)]
    [InlineData(null, "1.0", null)]
    public void VersionsAreComparedNumberByNumber(string? a, string? b, int? order) => Assert.Equal(order, TableVersions.Compare(a, b));

    [Fact]
    public void WhatWasInstalledIsWrittenDownAndGoesBeforeTheFileName()
    {
        var path = Table("Sample Table (Eastwick 1973)_Quill(MOD)3.1");
        TableInfoFile.SetInstalled(path, Game, new CatalogFile { Id = "b", Version = "1.2" });

        var table = TableScanner.Scan(_root).Single();
        var found = TableVersions.Of(table, Game)!;

        Assert.Equal(new InstalledFile("b", "1.2"), table.InstalledFile);
        Assert.Equal(("b", "1.2", true, true), (found.File.Id, found.Installed, found.IsNewer, found.IsCertain));

        // An entry that is gone from the list says nothing.
        TableInfoFile.SetInstalled(path, Game, new CatalogFile { Id = "gone", Version = "1.2" });
        Assert.Null(TableVersions.Of(TableScanner.Scan(_root).Single(), Game));
    }

    [Fact]
    public async Task TheTableMadePrimaryLastComesFirst()
    {
        var names = new[] { "Sample Table (Eastwick 1973) A", "Sample Table (Eastwick 1973) B", "Sample Table (Eastwick 1973) C" };
        var paths = names.Select(name => Table(name)).ToList();
        var matcher = new TableMatcher(await GameCatalog.LoadAsync(new MemoryStream("""
            [ { "id": "g1", "name": "Sample Table", "manufacturer": "Eastwick", "year": 1973, "updatedAt": 1, "tableFiles": [ { "id": "a", "tableFormat": "VPX", "updatedAt": 1 } ] } ]
            """u8.ToArray()), TestContext.Current.CancellationToken));
        List<string> Order() => LocalLibrary.Scan(_root, matcher).For("g1").Select(table => table.Name).ToList();
        Assert.Equal(names, Order());

        var now = new DateTimeOffset(2026, 3, 1, 12, 0, 0, TimeSpan.FromHours(-7));
        TableInfoFile.SetPrimary(paths[2], Game, now);
        Assert.Equal([names[2], names[0], names[1]], Order());
        TableInfoFile.SetPrimary(paths[1], Game, now.AddSeconds(1));
        Assert.Equal([names[1], names[2], names[0]], Order());

        // Installing a newer version over it doesn't undo the choice.
        TableInfoFile.SetInstalled(paths[1], Game, new CatalogFile { Id = "b", Version = "1.2" });
        Assert.Equal(names[1], Order()[0]);
        Assert.Equal(new InstalledFile("b", "1.2"), TableInfoFile.ReadInstalled(paths[1]));
    }

    [Fact]
    public void ChoosingAGameReplacesWhatTheFileSaidAndKeepsTheRest()
    {
        var path = Table("something odd");
        var info = Path.ChangeExtension(path, ".info");
        File.WriteAllText(info, """{ "Info": { "VPSId": "other", "Title": "Other", "Year": 1999, "Description": "Mine" }, "User": { "Rating": 8 }, "VPX": { "RunCount": 4 } }""");

        TableInfoFile.SetGame(path, Game);

        var after = JsonNode.Parse(File.ReadAllText(info))!;
        Assert.Equal(("g1", "Sample Table", 1973, "77", "Mine"), ((string)after["Info"]!["VPSId"]!, (string)after["Info"]!["Title"]!, (int)after["Info"]!["Year"]!, (string)after["Info"]!["IPDBId"]!, (string)after["Info"]!["Description"]!));
        Assert.Equal((8, 4), ((int)after["User"]!["Rating"]!, (int)after["VPX"]!["RunCount"]!));
        Assert.Equal("g1", TableInfoFile.ReadGameId(path));
    }

    [Fact]
    public void ATableThatSharesItsInformationFileGetsOneOfItsOwn()
    {
        var (first, second) = (Table("one"), Table("two"));
        var shared = Path.Combine(_root, "Sample Folder", "Sample Folder.info");
        const string text = """{ "Info": { "VPSId": "other" }, "VPX": { "RunCount": 4 } }""";
        File.WriteAllText(shared, text);

        TableInfoFile.SetGame(first, Game);
        TableInfoFile.SetFavorite(second, null, true);

        Assert.Equal(text, File.ReadAllText(shared));
        Assert.Equal(("g1", "other"), (TableInfoFile.ReadGameId(first), TableInfoFile.ReadGameId(second)));
        Assert.Equal((false, true), (TableInfoFile.IsFavorite(first), TableInfoFile.IsFavorite(second)));
        Assert.Equal(4, TableInfoFile.ReadStats(first).Plays);
    }

    [Fact]
    public void AFileThatIsNoInformationFileIsNotOverwritten()
    {
        var path = Table("one");
        var info = Path.ChangeExtension(path, ".info");
        File.WriteAllText(info, "my own notes");

        Assert.Throws<IOException>(() => TableInfoFile.SetFavorite(path, Game, true));
        Assert.Equal("my own notes", File.ReadAllText(info));
    }

    [Theory]
    [InlineData(512)]
    [InlineData(4096)]
    public void ATableSaysWhoMadeItAndHowItIsPlayed(int sectorSize)
    {
        var path = Path.Combine(_root, "told.vpx");
        File.WriteAllBytes(path, TableFile.Bytes("' script", sectorSize, 6000,
            ("AuthorName", "quillmaker"), ("ReleaseDate", "Spring 2024"), ("TableSaveDate", "Thu Jun 11 22:09:31 2026"), ("TableBlurb", " A sample. \0"), ("TableDescription", "![Rules](rulescard)\r\n"), ("TableRules", new string('x', 5000))));

        var details = VpxFile.ReadDetails(path);

        Assert.Equal(new TableDetails(new FileInfo(path).Length, new DateTime(2026, 6, 11, 22, 9, 31), "quillmaker", "Spring 2024", "A sample.", null, new string('x', 5000)), details);
        Assert.Equal(new TableDetails(0, null, null, null, null, null, null), VpxFile.ReadDetails(Path.Combine(_root, "missing.vpx")));
    }

    [Fact]
    public async Task ARealMachineIsFoundByItsNumber()
    {
        const string json = """
            { "entries": [
              { "entryType": "machineGroup", "ipdbId": null, "name": "Sample" },
              { "entryType": "alias", "ipdbId": 77, "display": "lcd" },
              { "entryType": "machine", "ipdbId": 77, "manufactureDate": "1973-05-01", "display": "reels", "features": [ "Two levels", { "name": "Magnet" }, 5 ],
                "people": [ { "name": "Bo Marsh", "role": "art", "index": 2 }, { "name": "Cy Hale", "role": "art", "index": 1 }, { "name": "Ada Fields", "role": "design", "index": 0 }, { "role": "music" } ],
                "pinballRulesUrl": "https://rules.example/sample", "bobsGuideUrl": "file:///etc/passwd", "pinballCardsUrl": null } ] }
            """;
        var facts = (await MachineFactsIndex.LoadAsync(new MemoryStream(Encoding.UTF8.GetBytes(json)), TestContext.Current.CancellationToken)).For(Game)!;

        Assert.Equal((new DateOnly(1973, 5, 1), "Score reels"), (facts.Made, facts.Display));
        Assert.Equal([("Design", "Ada Fields"), ("Art", "Cy Hale, Bo Marsh")], facts.People);
        Assert.Equal(["Two levels", "Magnet"], facts.Features);
        Assert.Equal([new MachineLink("Its rules", new Uri("https://rules.example/sample"))], facts.Links);
    }
}
