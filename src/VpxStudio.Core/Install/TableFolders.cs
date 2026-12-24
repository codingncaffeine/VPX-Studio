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
    public static string Resolve(string tablesRoot, CatalogGame game, TableMatcher matcher)
    {
        foreach (var table in TableScanner.Scan(tablesRoot))
        {
            if (matcher.Compare(table, game).Confidence == MatchConfidence.High
                && matcher.Match(table, 1).FirstOrDefault()?.Game.Id == game.Id)
            {
                return table.Folder;
            }
        }

        return Path.Combine(tablesRoot, StandardName(game));
    }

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
