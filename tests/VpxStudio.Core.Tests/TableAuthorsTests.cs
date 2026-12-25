using VpxStudio.Core.Catalog;

namespace VpxStudio.Core.Tests;

public sealed class TableAuthorsTests
{
    private static CatalogGame Game(string id, params (long Updated, string[] Authors)[] tables) => new()
    {
        Id = id,
        Name = "Sample " + id,
        TableFiles = tables.Select((table, index) => new CatalogFile { Id = id + index, TableFormat = "VPX", UpdatedAt = table.Updated, Authors = [.. table.Authors] }).ToList(),
    };

    [Theory]
    [InlineData("Quillmaker", "quillmaker1")]
    [InlineData("Quill Maker", "QuillMaker")]
    [InlineData("Quill_Maker", "Quíll.Maker")]
    public void SpellingsOfOneNameAreOnePerson(string one, string other) => Assert.Equal(TableAuthors.KeyOf(one), TableAuthors.KeyOf(other));

    [Theory]
    [InlineData("Quillmaker", "Quillmaker72")]
    [InlineData("Quillmaker41", "Quillmaker4")]
    [InlineData("Ann1", "Anna")]
    [InlineData("BB1", "BB")]
    public void NamesThatMayBelongToTwoPeopleStayApart(string one, string other) => Assert.NotEqual(TableAuthors.KeyOf(one), TableAuthors.KeyOf(other));

    [Fact]
    public void EveryoneIsListedOnceUnderTheUsualSpellingWithTheirNumberOfGames()
    {
        var games = new[]
        {
            Game("a", (1, ["Quillmaker1", "tidewater"]), (2, ["Quillmaker1"])),
            Game("b", (1, ["quillmaker"])),
            Game("c", (1, ["Ashby"]), (5, ["tidewater", "Ashby"])),
            Game("d"),
            Game("e", (1, [" "])),
        };
        var authors = new TableAuthors(games);

        Assert.Equal([("Quillmaker1", 2), ("tidewater", 2), ("Ashby", 1)], authors.All.Select(author => (author.Name, author.Games)));
        var quill = authors.Find("QUILLMAKER")!;
        Assert.Equal(["a", "b"], games.Where(game => authors.Made(game, quill)).Select(game => game.Id));
        Assert.Equal("tidewater", authors.LeadOf(games[2])!.Name);
        Assert.Null(authors.LeadOf(games[3]));
        Assert.Null(authors.LeadOf(games[4]));
        Assert.True(TableAuthors.IsAmong(quill, ["someone", "Quill Maker"]));
        Assert.False(TableAuthors.IsAmong(quill, null));
    }

    [Fact]
    public void AFewLettersFindTheNameThatBeginsWithThemFirst()
    {
        var authors = new TableAuthors([Game("a", (1, ["Bequill"])), Game("b", (1, ["Bequill"])), Game("c", (1, ["Quillmaker"]))]);

        Assert.Equal("Quillmaker", authors.Guess("quill")!.Name);
        Assert.Equal("Bequill", authors.Guess("beq")!.Name);
        Assert.Null(authors.Guess("zzz"));
        Assert.Null(authors.Guess("  "));
    }
}
