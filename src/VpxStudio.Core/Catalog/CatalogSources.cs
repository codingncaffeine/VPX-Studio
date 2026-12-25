namespace VpxStudio.Core.Catalog;

/// <summary>Where the public databases are published.</summary>
public static class CatalogSources
{
    public static readonly Uri Games = new("https://virtualpinballspreadsheet.github.io/vps-db/db/vpsdb.json");
    public static readonly Uri Media = new("https://github.com/superhac/vpinmediadb/raw/refs/heads/main/vpinmdb.json");

    public static readonly Uri Machines = new("https://mp-data.sfo3.cdn.digitaloceanspaces.com/opdb-v2.json");

    public const string GamesFileName = "vpsdb.json";
    public const string MediaFileName = "vpinmdb.json";
    public const string MachinesFileName = "opdb-v2.json";
}
