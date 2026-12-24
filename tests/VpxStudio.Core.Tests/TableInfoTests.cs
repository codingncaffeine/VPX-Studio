using System.Text.Json.Nodes;
using VpxStudio.Core.Catalog;
using VpxStudio.Core.Library;

namespace VpxStudio.Core.Tests;

public sealed class TableInfoTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("vpxstudio-test-").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private string Table(string folder = "Comet", string name = "Comet Chasers 2.0.vpx")
    {
        var path = Path.Combine(_root, folder, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, []);
        return path;
    }

    private static string Info(string table) => Path.ChangeExtension(table, ".info");

    [Fact]
    public void ATableNobodyHasPlayedHasNoHistory()
    {
        Assert.Equal(TableStats.None, TableInfoFile.ReadStats(Table()));
    }

    [Fact]
    public void TheStampVisualPinballLeavesSaysWhenATableWasLastPlayed()
    {
        var table = Table();
        var cache = Directory.CreateDirectory(Path.Combine(_root, "Comet", "cache", "Comet Chasers 2.0")).FullName;
        File.WriteAllText(Path.Combine(cache, "last_played"), "1797350098");

        var stats = TableInfoFile.ReadStats(table);

        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(1797350098), stats.LastPlayed);
        Assert.Null(stats.PlayTime);
        Assert.Null(stats.Plays);

        File.WriteAllText(Path.Combine(cache, "last_played"), "not a number");
        Assert.Null(TableInfoFile.ReadStats(table).LastPlayed);
    }

    [Fact]
    public void WhatVisualPinballCountsInTheInformationFileIsRead()
    {
        var table = Table();
        File.WriteAllText(Info(table), """
            {
            	"Info": { "Title": "Comet Chasers" },
            	"User": { "Rating": 8, "LastRun": "2026-12-01T10:00:00Z", "StartCount": 2, "RunTime": 600 },
            	"VPX": { "Version": "2.0", "LastRun": "2026-12-22T18:30:00Z", "RunCount": 4, "RunTime": 3900 }
            }
            """);
        Directory.CreateDirectory(Path.Combine(_root, "Comet", "cache", "Comet Chasers 2.0"));
        File.WriteAllText(Path.Combine(_root, "Comet", "cache", "Comet Chasers 2.0", "last_played"), "1000000000");

        var stats = TableInfoFile.ReadStats(table);

        // The latest of the moments, and the larger of each count: the two sections count the same plays.
        Assert.Equal(new DateTimeOffset(2026, 12, 22, 18, 30, 0, TimeSpan.Zero), stats.LastPlayed);
        Assert.Equal(TimeSpan.FromSeconds(3900), stats.PlayTime);
        Assert.Equal(4, stats.Plays);
    }

    [Fact]
    public void AFileNamedAfterTheFolderIsUsedWhenTheTableHasNoneOfItsOwn()
    {
        var table = Table();
        var shared = Path.Combine(_root, "Comet", "Comet.info");
        File.WriteAllText(shared, """{ "VPX": { "RunCount": 7 } }""");

        Assert.Equal(shared, TableInfoFile.PathFor(table));
        Assert.Equal(7, TableInfoFile.ReadStats(table).Plays);

        File.WriteAllText(Info(table), """{ "VPX": { "RunCount": 1 } }""");
        Assert.Equal(Info(table), TableInfoFile.PathFor(table));
        Assert.Equal(1, TableInfoFile.ReadStats(table).Plays);
    }

    [Theory]
    [InlineData("{ not json")]
    [InlineData("[1, 2, 3]")]
    [InlineData("""{ "VPX": "soon", "User": 5 }""")]
    [InlineData("""{ "VPX": { "LastRun": 12, "RunCount": "many", "RunTime": -5 } }""")]
    public void AnInformationFileThatMakesNoSenseGivesNoHistoryAndIsLeftAsItIs(string content)
    {
        var table = Table();
        File.WriteAllText(Info(table), content);

        Assert.Equal(TableStats.None, TableInfoFile.ReadStats(table));
        if (!content.StartsWith("{ \"", StringComparison.Ordinal))
        {
            TableInfoFile.RecordPlay(table, DateTimeOffset.UtcNow, TimeSpan.FromMinutes(5));
            Assert.Equal(content, File.ReadAllText(Info(table)));
        }
    }

    [Fact]
    public void TheFileIsMadeOnceWithWhatTheListSaysAndNeverReplaced()
    {
        var table = Table();
        var game = new CatalogGame { Id = "g-comet", Name = "Comet Chasers", Manufacturer = "Northwind", Year = 1987, IpdbUrl = "https://www.ipdb.org/machine.cgi?id=2297" };

        Assert.True(TableInfoFile.EnsureExists(table, game));

        var info = JsonNode.Parse(File.ReadAllText(Info(table)))!;
        Assert.Equal("Comet Chasers", (string?)info["Info"]!["Title"]);
        Assert.Equal("Northwind", (string?)info["Info"]!["Manufacturer"]);
        Assert.Equal(1987, (int?)info["Info"]!["Year"]);
        Assert.Equal("g-comet", (string?)info["Info"]!["VPSId"]);
        Assert.Equal("2297", (string?)info["Info"]!["IPDBId"]);
        Assert.NotNull(info["VPX"]);

        File.WriteAllText(Info(table), """{ "Info": { "Title": "My own title" } }""");
        Assert.False(TableInfoFile.EnsureExists(table, game));
        Assert.Contains("My own title", File.ReadAllText(Info(table)));

        // A table the list does not know still gets a file, named after itself.
        var unknown = Table("Odd", "Zebra Parade.vpx");
        Assert.True(TableInfoFile.EnsureExists(unknown, null));
        Assert.Equal("Zebra Parade", (string?)JsonNode.Parse(File.ReadAllText(Info(unknown)))!["Info"]!["Title"]);
        Assert.False(TableInfoFile.EnsureExists(Path.Combine(_root, "Odd", "missing.vpx"), null));
    }

    [Fact]
    public void RecordingAPlayAddsToTheUsersCountsAndKeepsEverythingElse()
    {
        var table = Table();
        File.WriteAllText(Info(table), """
            {
              "Info": { "Title": "Comet Chasers", "Something a frontend added": [1, 2] },
              "User": { "Rating": 8, "StartCount": 2, "RunTime": 600, "Tags": ["favorite"] },
              "VPX": { "RunCount": 4, "RunTime": 3900 },
              "Another section": { "kept": true }
            }
            """);

        TableInfoFile.RecordPlay(table, new DateTimeOffset(2026, 12, 24, 13, 0, 0, TimeSpan.FromHours(-5)), TimeSpan.FromSeconds(125.9));

        var info = JsonNode.Parse(File.ReadAllText(Info(table)))!;
        Assert.Equal("2026-12-24T18:00:00Z", (string?)info["User"]!["LastRun"]);
        Assert.Equal(3, (int?)info["User"]!["StartCount"]);
        Assert.Equal(726, (int?)info["User"]!["RunTime"]);
        Assert.Equal(8, (int?)info["User"]!["Rating"]);
        Assert.Equal("favorite", (string?)info["User"]!["Tags"]![0]);
        Assert.Equal(4, (int?)info["VPX"]!["RunCount"]);
        Assert.Equal(2, info["Info"]!["Something a frontend added"]!.AsArray().Count);
        Assert.True((bool?)info["Another section"]!["kept"]);

        // No file, no record: the app makes the file before a play, and never by recording one.
        var other = Table("Other", "Other.vpx");
        TableInfoFile.RecordPlay(other, DateTimeOffset.UtcNow, TimeSpan.FromMinutes(1));
        Assert.False(File.Exists(Info(other)));
    }

    [Fact]
    public void ScanningCarriesEachTablesHistory()
    {
        var table = Table();
        File.WriteAllText(Info(table), """{ "VPX": { "LastRun": "2026-12-22T18:30:00Z", "RunCount": 4, "RunTime": 3900 } }""");
        Table("Other", "Other.vpx");

        var tables = TableScanner.Scan(_root);

        Assert.Equal(4, tables[0].Stats.Plays);
        Assert.Equal(TableStats.None, tables[1].Stats);
    }
}
