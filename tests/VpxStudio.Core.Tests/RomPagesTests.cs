using VpxStudio.Core.Sites;

namespace VpxStudio.Core.Tests;

public sealed class RomPagesTests
{
    private const string PinballNirvana = "https://pinballnirvana.com/forums/resources/";
    private const string VpUniverse = "https://vpuniverse.com/files/file/";
    private const string VpForums = "https://www.vpforums.org/index.php?app=downloads&showfile=9";

    private static RomPages Sample() => RomPages.Read(new StringReader("# a comment line\nsmpl_a 11 21\nsmpl_b - 22\nsmpl_c 13 -\nbroken 5\n"));

    [Fact]
    public void ARomHasAPageOnEachSiteThatOffersIt()
    {
        var pages = Sample();

        Assert.Equal(3, pages.Count);
        Assert.Equal([PinballNirvana + "11/", VpUniverse + "21-rom/"], pages.For("SMPL_A"));
        Assert.Equal([VpUniverse + "22-rom/"], pages.For("smpl_b"));
        Assert.Equal([PinballNirvana + "13/"], pages.For("smpl_c"));
        Assert.Empty(pages.For("unknown"));
    }

    [Fact]
    public void TheSiteWithRoomForManyDownloadsComesFirstAndTheBrowsersSiteAfterTheOthers() =>
        Assert.Equal(
            [PinballNirvana + "11/", VpUniverse + "21-rom/", VpForums, "https://roms.example/a"],
            Sample().PlacesFor("smpl_a", ["https://roms.example/a", VpForums]));

    [Fact]
    public void ALinkInTheTableListIsUsedInPlaceOfTheNumberedPageOnThatSite() =>
        Assert.Equal(
            [PinballNirvana + "11/", VpUniverse + "99-sample/"],
            Sample().PlacesFor("smpl_a", [VpUniverse + "99-sample/", VpUniverse + "99-sample/"]));

    [Fact]
    public void ARomNobodyIsKnownToOfferHasNoPlaces() => Assert.Empty(Sample().PlacesFor("unknown", []));

    [Fact]
    public void TheListThatComesWithTheAppIsWholeAndEveryLineOfItCanBeUsed()
    {
        using var text = new StreamReader(typeof(RomPages).Assembly.GetManifestResourceStream("RomPages.txt")!);
        var lines = text.ReadToEnd().Split('\n', StringSplitOptions.RemoveEmptyEntries).Where(line => !line.StartsWith('#')).ToList();

        Assert.True(lines.Count > 2000);
        Assert.Equal(lines.Count, RomPages.BuiltIn.Count);
        Assert.All(lines, line =>
        {
            Assert.Matches(@"^[a-z0-9_]+ (\d+|-) (\d+|-)\r?$", line);
            Assert.NotEmpty(RomPages.BuiltIn.For(line.Split(' ')[0]));
        });
    }
}
