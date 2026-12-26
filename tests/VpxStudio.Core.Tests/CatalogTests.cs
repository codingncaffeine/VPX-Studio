using VpxStudio.Core.Catalog;

namespace VpxStudio.Core.Tests;

public sealed class CatalogTests
{
    [Fact]
    public void PatchesAreNotListedAsTables()
    {
        var game = new CatalogGame
        {
            Id = "g",
            Name = "Sample Table",
            TableFiles =
            [
                new CatalogFile { Id = "whole", TableFormat = "VPX", UpdatedAt = 1, Features = ["MOD"] },
                new CatalogFile { Id = "patch", TableFormat = "VPX", UpdatedAt = 3, Features = ["MOD", "VPU Patch"] },
                new CatalogFile { Id = "plain", TableFormat = "VPX", UpdatedAt = 2 },
            ],
        };

        Assert.Equal(["plain", "whole"], game.VpxTables().Select(file => file.Id));
    }

    [Fact]
    public async Task LoadsGamesAndIndexesThemByIdAndRom()
    {
        var catalog = await Sample.CatalogAsync();

        Assert.Equal(4, catalog.Games.Count);
        Assert.Equal("Comet Chasers", catalog.Find("g-comet")!.Name);
        Assert.Null(catalog.Find("missing"));
        Assert.Equal(["g-comet"], catalog.GamesWithRom("COMET_L4").Select(game => game.Id));
        Assert.Empty(catalog.GamesWithRom("unknown"));
    }

    [Fact]
    public async Task PreviewIsTheNewestVpxTablePictureThenTheGamePicture()
    {
        var catalog = await Sample.CatalogAsync();

        // The newest file is for another program, so the newest Visual Pinball X file's picture is used.
        Assert.Equal("https://example.org/img/new.webp", catalog.Find("g-comet")!.PreviewUrl());
        Assert.Equal("https://example.org/img/harbor.webp", catalog.Find("g-harbor")!.PreviewUrl());
        Assert.Null(catalog.Find("g-orchard")!.PreviewUrl());
    }

    [Fact]
    public async Task PageUrlSkipsBrokenLinks()
    {
        var catalog = await Sample.CatalogAsync();
        var files = catalog.Find("g-comet")!.VpxTables();

        Assert.Equal(["t2", "t1"], files.Select(file => file.Id));
        Assert.Equal("https://example.org/files/1", files[1].PageUrl());
        Assert.Null(catalog.Find("g-comet2")!.VpxTables()[0].PageUrl());
    }

    [Theory]
    [InlineData("comet_l4", "comet_l4")]
    [InlineData(" Comet_L4.zip ", "comet_l4")]
    [InlineData("comet_l4.", "comet_l4")]
    [InlineData("comet_l4 (custom)", "comet_l4")]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void ARomEntrysNameIsReducedToTheNameTheEmulatorUses(string? listed, string? name)
    {
        Assert.Equal(name, new CatalogFile { Version = listed }.RomName());
    }

    [Theory]
    [InlineData("", 4)]
    [InlineData("comet", 2)]
    [InlineData("COMET return", 1)]
    [InlineData("northwind 1987", 1)]
    [InlineData("harbor and lighthouse", 1)]
    [InlineData("brasswork", 2)]
    [InlineData("ada", 1)]
    [InlineData("zebra", 0)]
    public async Task SearchNeedsEveryWordToBeginAWordOfTheGame(string query, int expected)
    {
        var search = new CatalogSearch(await Sample.CatalogAsync());

        Assert.Equal(expected, search.Find(query).Count);
    }

    [Fact]
    public async Task SearchListsNamesThatStartWithTheQueryFirst()
    {
        var search = new CatalogSearch(await Sample.CatalogAsync());

        // Alphabetically the other game comes first; it only has a word that begins with the query.
        Assert.Equal(["g-orchard", "g-harbor"], search.Find("o").Select(game => game.Id));
    }

    [Fact]
    public async Task MediaIndexFlattensResolutionsAndPairsChecksums()
    {
        var media = await Sample.MediaAsync();

        Assert.Equal(2, media.Count);
        Assert.Equal(new MediaAsset("wheel", "https://example.org/m/comet/wheel.png", "dd"), media.Find("g-comet", "wheel"));
        Assert.Equal(new MediaAsset("4k/table", "https://example.org/m/comet/4k/table.png", "cc"), media.Find("g-comet", "4k/table"));
        Assert.Equal(4, media.For("g-comet").Count);
        Assert.Null(media.Find("g-harbor", "flyer")!.Md5);
        Assert.Empty(media.For("g-orchard"));
    }
}
