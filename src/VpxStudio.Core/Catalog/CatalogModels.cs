using System.Text.Json.Serialization;

namespace VpxStudio.Core.Catalog;

/// <summary>One download location of a catalog file. The catalog only links to pages; it hosts no files.</summary>
public sealed class CatalogUrl
{
    public string? Url { get; init; }
    public bool Broken { get; init; }
}

/// <summary>One entry of a game's file lists: a table, a backglass, a ROM, wheel art and so on.</summary>
public sealed class CatalogFile
{
    public string Id { get; init; } = "";

    /// <summary>The version string. For ROM entries this holds the ROM set name.</summary>
    public string? Version { get; init; }
    public List<string>? Authors { get; init; }
    public List<CatalogUrl>? Urls { get; init; }
    public List<string>? Features { get; init; }
    public string? Comment { get; init; }
    public string? ImgUrl { get; init; }

    /// <summary>For table files: the program the table is made for ("VPX", "FP" and so on).</summary>
    public string? TableFormat { get; init; }
    public long UpdatedAt { get; init; }

    /// <summary>For the colors of a score display: the ROM they are made for.</summary>
    public string? Folder { get; init; }

    /// <summary>For the colors of a score display: the format they come in.</summary>
    public string? Type { get; init; }

    /// <summary>For a tutorial: what it is called, and where it is when it has no list of links.</summary>
    public string? Title { get; init; }
    public string? Url { get; init; }
    public string? YoutubeId { get; init; }
}

/// <summary>One game of the Virtual Pinball Spreadsheet database.</summary>
public sealed class CatalogGame
{
    public string Id { get; init; } = "";
    public string Name { get; init; } = "";
    public string Manufacturer { get; init; } = "";
    public int Year { get; init; }
    public string? Type { get; init; }
    public int? Players { get; init; }
    public List<string>? Theme { get; init; }
    public List<string>? Designers { get; init; }
    public string? IpdbUrl { get; init; }
    public string? ImgUrl { get; init; }
    public long UpdatedAt { get; init; }

    public List<CatalogFile>? TableFiles { get; init; }
    public List<CatalogFile>? B2sFiles { get; init; }
    public List<CatalogFile>? RomFiles { get; init; }
    public List<CatalogFile>? WheelArtFiles { get; init; }
    public List<CatalogFile>? TopperFiles { get; init; }
    public List<CatalogFile>? PupPackFiles { get; init; }
    public List<CatalogFile>? AltColorFiles { get; init; }
    public List<CatalogFile>? AltSoundFiles { get; init; }
    public List<CatalogFile>? MediaPackFiles { get; init; }
    public List<CatalogFile>? PovFiles { get; init; }
    public List<CatalogFile>? RuleFiles { get; init; }
    public List<CatalogFile>? TutorialFiles { get; init; }

    /// <summary>The ROM set names listed for this game, lower case.</summary>
    [JsonIgnore]
    public IEnumerable<string> RomNames =>
        (RomFiles ?? []).Select(file => file.RomName()).OfType<string>();
}
