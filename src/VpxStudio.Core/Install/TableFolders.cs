using System.Globalization;
using VpxStudio.Core.Catalog;
using VpxStudio.Core.Library;

namespace VpxStudio.Core.Install;

/// <summary>Decides which folder under Tables a game's files belong in.</summary>
public static class TableFolders
{
    /// <summary>
    /// The folder of the table the user already has for this game, so a ROM lands beside its table whatever
    /// the folder is called. Without one, the folder is named the way the community names them.
    /// </summary>
    /// <param name="tablesRoot">The Tables folder.</param>
    /// <param name="game">The game the file is for.</param>
    /// <param name="matcher">Says which game a table is.</param>
    /// <param name="rom">For a ROM: its name. With several tables of the game, it goes to one that asks for it.</param>
    public static string Resolve(string tablesRoot, CatalogGame game, TableMatcher matcher, string? rom = null)
    {
        var tables = TableScanner.Scan(tablesRoot).Where(table => matcher.GameOf(table)?.Id == game.Id).ToList();
        var asking = rom is null ? [] : tables.Where(table => rom.Equals(table.RequiredRom, StringComparison.OrdinalIgnoreCase)).ToList();
        return (asking.FirstOrDefault(table => !table.HasRequiredRom) ?? asking.FirstOrDefault() ?? tables.FirstOrDefault())?.Folder
            ?? Path.Combine(tablesRoot, StandardName(game));
    }

    /// <summary>The folders of the game's tables that ask for a ROM and don't have it.</summary>
    public static IReadOnlyList<string> Missing(string tablesRoot, CatalogGame game, TableMatcher matcher, string rom) =>
        TableScanner.Scan(tablesRoot)
            .Where(table => rom.Equals(table.RequiredRom, StringComparison.OrdinalIgnoreCase) && !table.HasRequiredRom && matcher.GameOf(table)?.Id == game.Id)
            .Select(table => table.Folder).Distinct(StringComparer.Ordinal).ToList();

    /// <summary>"Title (Manufacturer Year)", with the characters a folder name cannot hold left out.</summary>
    public static string StandardName(CatalogGame game)
    {
        var maker = string.Join(' ', new[] { game.Manufacturer, game.Year > 0 ? game.Year.ToString(CultureInfo.InvariantCulture) : "" }
            .Where(part => !string.IsNullOrWhiteSpace(part)));
        var name = maker.Length > 0 ? $"{game.Name} ({maker})" : game.Name;
        var clean = string.Concat(name.Select(c => c is '/' or '\\' or ':' or '*' or '?' or '"' or '<' or '>' or '|' || char.IsControl(c) ? ' ' : c));
        clean = string.Join(' ', clean.Split(' ', StringSplitOptions.RemoveEmptyEntries)).TrimEnd('.', ' ');
        return clean.Length > 0 ? clean : "Table " + game.Id;
    }
}
