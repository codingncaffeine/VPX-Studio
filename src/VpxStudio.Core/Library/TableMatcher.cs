using VpxStudio.Core.Catalog;

namespace VpxStudio.Core.Library;

public enum MatchConfidence
{
    /// <summary>Nothing in the catalog resembles the table.</summary>
    None,

    /// <summary>The best candidate is a guess the user should confirm.</summary>
    NeedsReview,

    /// <summary>The name agrees and the year, manufacturer or ROM backs it up.</summary>
    High,
}

/// <summary>A catalog game proposed for a local table, with what the proposal rests on.</summary>
public sealed record TableMatch(CatalogGame Game, double NameSimilarity, bool YearAgrees, bool ManufacturerAgrees, bool RomAgrees)
{
    public double Score =>
        NameSimilarity + (YearAgrees ? 0.15 : 0) + (ManufacturerAgrees ? 0.10 : 0) + (RomAgrees ? 0.30 : 0);

    public MatchConfidence Confidence
    {
        get
        {
            var backing = (YearAgrees ? 1 : 0) + (ManufacturerAgrees ? 1 : 0);
            if (NameSimilarity >= 0.90 || (NameSimilarity >= 0.60 && backing == 2) || (RomAgrees && NameSimilarity >= 0.40))
            {
                return MatchConfidence.High;
            }

            return NameSimilarity >= 0.45 || RomAgrees ? MatchConfidence.NeedsReview : MatchConfidence.None;
        }
    }
}

/// <summary>Finds the catalog game a table on disk most likely is, from its file name and the ROMs beside it.</summary>
public sealed class TableMatcher
{
    private readonly GameCatalog _catalog;
    private readonly List<(CatalogGame Game, string Name, IReadOnlyList<string> Words, string Maker)> _entries;

    public TableMatcher(GameCatalog catalog)
    {
        _catalog = catalog;
        _entries = catalog.Games
            .Select(game => (game, NameNormalizer.Normalize(game.Name), NameNormalizer.Words(game.Name), NameNormalizer.Normalize(game.Manufacturer)))
            .ToList();
    }

    /// <summary>
    /// The game a table is, when that can be said for sure: the one its information file names, else the best
    /// match by name and ROM when that match is a confident one. Null when the table is anybody's guess.
    /// </summary>
    public CatalogGame? GameOf(LocalTable table)
    {
        // What the information file says was chosen by the user (the app writes it on install); a table's own
        // file name can belong to another game altogether, as a retheme's does.
        if (table.GameId is { } id && _catalog.Find(id) is { } named)
        {
            return named;
        }

        return Match(table, 1).FirstOrDefault() is { Confidence: MatchConfidence.High } match ? match.Game : null;
    }

    /// <summary>The best candidates, strongest first. Empty when nothing resembles the table.</summary>
    public IReadOnlyList<TableMatch> Match(LocalTable table, int limit = 3)
    {
        var parsed = TableNameParser.Parse(table.Name);
        var words = NameNormalizer.Words(parsed.Title);
        var name = string.Join(' ', words);
        var maker = parsed.Manufacturer is null ? "" : NameNormalizer.Normalize(parsed.Manufacturer);
        var romGames = table.RomHints.SelectMany(_catalog.GamesWithRom).Select(game => game.Id).ToHashSet(StringComparer.Ordinal);

        return _entries
            .Select(entry => new TableMatch(
                entry.Game,
                Similarity(name, words, entry.Name, entry.Words),
                parsed.Year is { } year && year == entry.Game.Year,
                maker.Length > 0 && entry.Maker.Length > 0 && (entry.Maker.Contains(maker, StringComparison.Ordinal) || maker.Contains(entry.Maker, StringComparison.Ordinal)),
                romGames.Contains(entry.Game.Id)))
            .Where(match => match.Confidence != MatchConfidence.None)
            .OrderByDescending(match => match.Score)
            .ThenBy(match => match.Game.Name, StringComparer.OrdinalIgnoreCase)
            .Take(limit)
            .ToList();
    }

    /// <summary>How well one particular game fits a table, whatever the other games look like.</summary>
    public TableMatch Compare(LocalTable table, CatalogGame game)
    {
        var parsed = TableNameParser.Parse(table.Name);
        var words = NameNormalizer.Words(parsed.Title);
        var maker = parsed.Manufacturer is null ? "" : NameNormalizer.Normalize(parsed.Manufacturer);
        var gameMaker = NameNormalizer.Normalize(game.Manufacturer);
        return new TableMatch(
            game,
            Similarity(string.Join(' ', words), words, NameNormalizer.Normalize(game.Name), NameNormalizer.Words(game.Name)),
            parsed.Year is { } year && year == game.Year,
            maker.Length > 0 && gameMaker.Length > 0 && (gameMaker.Contains(maker, StringComparison.Ordinal) || maker.Contains(gameMaker, StringComparison.Ordinal)),
            table.RomHints.Any(rom => game.RomNames.Contains(rom, StringComparer.OrdinalIgnoreCase)));
    }

    /// <summary>
    /// How alike two normalized titles are, from 0 to 1: the better of their edit distance and their shared words,
    /// so a shortened title still finds its full one.
    /// </summary>
    internal static double Similarity(string a, IReadOnlyList<string> aWords, string b, IReadOnlyList<string> bWords)
    {
        // Table files shorten "Limited Edition" to "LE"; the list spells it out.
        if (aWords.Count > 1 && aWords[^1] == "le" && !bWords.Contains("le"))
        {
            IReadOnlyList<string> spelled = [.. aWords.Take(aWords.Count - 1), "limited", "edition"];
            return Math.Max(Compare(a, aWords, b, bWords), Compare(string.Join(' ', spelled), spelled, b, bWords));
        }

        return Compare(a, aWords, b, bWords);
    }

    private static double Compare(string a, IReadOnlyList<string> aWords, string b, IReadOnlyList<string> bWords)
    {
        if (a.Length == 0 || b.Length == 0)
        {
            return 0;
        }

        if (a == b)
        {
            return 1;
        }

        var edit = 1.0 - (double)EditDistance(a, b) / Math.Max(a.Length, b.Length);
        var aSet = aWords.ToHashSet(StringComparer.Ordinal);
        var bSet = bWords.ToHashSet(StringComparer.Ordinal);
        var shared = aSet.Count(bSet.Contains);
        var dice = 2.0 * shared / (aSet.Count + bSet.Count);

        // Shared words alone never reach a perfect score: only an identical title does.
        return Math.Max(edit, dice * 0.95);
    }

    private static int EditDistance(string a, string b)
    {
        var previous = new int[b.Length + 1];
        var current = new int[b.Length + 1];
        for (var j = 0; j <= b.Length; j++)
        {
            previous[j] = j;
        }

        for (var i = 1; i <= a.Length; i++)
        {
            current[0] = i;
            for (var j = 1; j <= b.Length; j++)
            {
                var cost = a[i - 1] == b[j - 1] ? 0 : 1;
                current[j] = Math.Min(Math.Min(current[j - 1] + 1, previous[j] + 1), previous[j - 1] + cost);
            }

            (previous, current) = (current, previous);
        }

        return previous[b.Length];
    }
}
