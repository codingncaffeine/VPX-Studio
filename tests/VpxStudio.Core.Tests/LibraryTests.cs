using VpxStudio.Core.Library;

namespace VpxStudio.Core.Tests;

public sealed class LibraryTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("vpxstudio-test-").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private string Touch(params string[] parts)
    {
        var path = Path.Combine([_root, .. parts]);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, []);
        return path;
    }

    [Theory]
    [InlineData("Comet Chasers (Northwind 1987) v1.3 [mod]", "Comet Chasers", "Northwind", 1987)]
    [InlineData("Comet Chasers  (Northwind 1987)-R2.6 [FS]", "Comet Chasers", "Northwind", 1987)]
    [InlineData("Comet Chasers (1987)", "Comet Chasers", null, 1987)]
    [InlineData("Comet Chasers 1987", "Comet Chasers", null, 1987)]
    [InlineData("Comet_Chasers_VPX_2.1", "Comet Chasers", null, null)]
    [InlineData("Comet Chasers (Northwind ) 1.1", "Comet Chasers", null, null)]
    [InlineData("Comet Chasers 0.96", "Comet Chasers", null, null)]
    [InlineData("1987", "1987", null, null)]
    public void ParsesTableFileNames(string file, string title, string? maker, int? year)
    {
        Assert.Equal(new ParsedTableName(title, maker, year), TableNameParser.Parse(file));
    }

    [Fact]
    public void NormalizingDropsPunctuationAccentsAndArticles()
    {
        Assert.Equal("adventures of harbor and lighthouse", NameNormalizer.Normalize("The Adventures of Harbor & Lighthouse!"));
        Assert.Equal("cafe bros", NameNormalizer.Normalize("Café Bros'"));
    }

    [Fact]
    public void ScanFindsTablesWithTheirRomsAndCompanions()
    {
        Touch("Comet", "Comet Chasers (Northwind 1987).VPX");
        Touch("Comet", "pinmame", "roms", "Comet_L4.zip");
        Touch("Comet", "medias", "(wheel) Comet.png");
        Touch("Comet", "Comet Chasers (Northwind 1987).info");
        Touch("Comet", "cache", "Comet Chasers (Northwind 1987)", "stray.vpx");
        Touch("Shelf", "Deep", "Orchard Fever.vpx");
        Touch("Notes", "readme.txt");

        var tables = TableScanner.Scan(_root);

        Assert.Equal(2, tables.Count);
        Assert.Equal("Comet Chasers (Northwind 1987)", tables[0].Name);
        Assert.Equal(["comet_l4"], tables[0].RomNames);
        Assert.True(tables[0].HasWheel);
        Assert.True(tables[0].HasInfoFile);
        Assert.Equal("Orchard Fever", tables[1].Name);
        Assert.Empty(tables[1].RomNames);
        Assert.False(tables[1].HasWheel);
        Assert.False(tables[1].HasInfoFile);
        Assert.Empty(TableScanner.Scan(Path.Combine(_root, "missing")));
    }

    [Fact]
    public void AFolderThatCannotBeReadIsPassedOverAndTheRestIsStillFound()
    {
        if (OperatingSystem.IsWindows())
        {
            Assert.Skip("Folders are closed off with permissions here.");
            return;
        }

        Touch("Open", "Open.vpx");
        Touch("Closed", "Closed.vpx");
        var closed = Path.Combine(_root, "Closed");
        File.SetUnixFileMode(closed, UnixFileMode.None);
        try
        {
            Assert.SkipWhen(Directory.Exists(closed) && CanList(closed), "This user can read every folder.");

            Assert.Equal(["Open"], TableScanner.Scan(_root).Select(table => table.Name));
        }
        finally
        {
            File.SetUnixFileMode(closed, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        // A path that is a file, not a folder, gives no tables and no error.
        Assert.Empty(TableScanner.Scan(Path.Combine(_root, "Open", "Open.vpx")));
    }

    private static bool CanList(string folder)
    {
        try
        {
            return Directory.GetFiles(folder).Length >= 0;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
    }

    [Fact]
    public async Task MatchesByNameYearAndManufacturer()
    {
        var matcher = new TableMatcher(await Sample.CatalogAsync());

        var matches = matcher.Match(new LocalTable("/t/Comet Chasers (Northwind 1987) v2.vpx", [], false, false));

        Assert.Equal("g-comet", matches[0].Game.Id);
        Assert.Equal(MatchConfidence.High, matches[0].Confidence);
        Assert.True(matches[0].YearAgrees && matches[0].ManufacturerAgrees && !matches[0].RomAgrees);
    }

    [Fact]
    public async Task TheRomDecidesBetweenGamesWithSimilarNames()
    {
        var matcher = new TableMatcher(await Sample.CatalogAsync());

        var matches = matcher.Match(new LocalTable("/t/Comet Chasers 2.vpx", ["comet2_a1"], false, false));

        Assert.Equal("g-comet2", matches[0].Game.Id);
        Assert.Equal(MatchConfidence.High, matches[0].Confidence);
        Assert.Equal("g-comet", matches[1].Game.Id);
    }

    [Fact]
    public async Task AStrayRomOfAnotherGameDoesNotOverrideAnExactName()
    {
        var matcher = new TableMatcher(await Sample.CatalogAsync());

        var matches = matcher.Match(new LocalTable("/t/Comet Chasers (Northwind 1987).vpx", ["comet2_a1", "comet_l4"], false, false));

        Assert.Equal("g-comet", matches[0].Game.Id);
        Assert.Equal(MatchConfidence.High, matches[0].Confidence);
    }

    [Fact]
    public async Task AShortenedTitleFindsItsGameThroughTheRom()
    {
        var matcher = new TableMatcher(await Sample.CatalogAsync());

        var matches = matcher.Match(new LocalTable("/t/Harbor & Lighthouse 0.96.vpx", ["harbor_320"], false, false));

        Assert.Equal("g-harbor", matches[0].Game.Id);
        Assert.Equal(MatchConfidence.High, matches[0].Confidence);
    }

    [Fact]
    public async Task ALooseResemblanceIsLeftForTheUserToConfirm()
    {
        var matcher = new TableMatcher(await Sample.CatalogAsync());

        var matches = matcher.Match(new LocalTable("/t/Orchard Feverish Nights.vpx", [], false, false));

        Assert.Equal("g-orchard", matches[0].Game.Id);
        Assert.Equal(MatchConfidence.NeedsReview, matches[0].Confidence);
    }

    [Fact]
    public void AnEditionShortenedInAFileNameIsReadAsTheListSpellsIt()
    {
        var games = new VpxStudio.Core.Catalog.GameCatalog(
        [
            new VpxStudio.Core.Catalog.CatalogGame { Id = "pro", Name = "Harbor Lights (Pro)", Manufacturer = "Eastwick", Year = 2014 },
            new VpxStudio.Core.Catalog.CatalogGame { Id = "le", Name = "Harbor Lights (Limited Edition)", Manufacturer = "Eastwick", Year = 2014 },
        ]);
        var matcher = new TableMatcher(games);

        Assert.Equal("le", matcher.GameOf(new LocalTable("/t/Harbor Lights LE (Eastwick 2014) mod 4.0.vpx", [], false, false))!.Id);
        Assert.Equal("pro", matcher.GameOf(new LocalTable("/t/Harbor Lights Pro (Eastwick 2014).vpx", [], false, false))!.Id);
    }

    [Fact]
    public async Task AnUnknownTableMatchesNothing()
    {
        var matcher = new TableMatcher(await Sample.CatalogAsync());

        Assert.Empty(matcher.Match(new LocalTable("/t/Zebra Parade.vpx", [], false, false)));
    }
}
