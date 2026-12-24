using VpxStudio.Core.Catalog;
using VpxStudio.Core.Library;
using VpxStudio.Core.Net;

// vpxstudio-cli scan <tables folder> [--cache <folder>]
// Lists the tables under a folder with the catalog game each one matches. It reads the folder and writes nothing into it.
if (args.Length < 2 || args[0] != "scan")
{
    Console.Error.WriteLine("Usage: vpxstudio-cli scan <tables folder> [--cache <folder>]");
    return 2;
}

var tablesFolder = args[1];
var cacheAt = Array.IndexOf(args, "--cache");
var cache = cacheAt >= 0 && cacheAt + 1 < args.Length
    ? args[cacheAt + 1]
    : Path.Combine(
        Environment.GetEnvironmentVariable("XDG_CACHE_HOME") is { Length: > 0 } xdg ? xdg : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".cache"),
        "vpx-studio");

using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(60) };
http.DefaultRequestHeaders.UserAgent.ParseAdd("vpx-studio/0.0.1");
var gamesPath = Path.Combine(cache, CatalogSources.GamesFileName);
var mediaPath = Path.Combine(cache, CatalogSources.MediaFileName);
foreach (var (source, path) in new[] { (CatalogSources.Games, gamesPath), (CatalogSources.Media, mediaPath) })
{
    try
    {
        await CachedDownload.RefreshAsync(http, source, path);
    }
    catch (HttpRequestException error) when (File.Exists(path))
    {
        Console.Error.WriteLine($"Could not refresh {Path.GetFileName(path)} ({error.Message}); using the copy from last time.");
    }
}

var catalog = await GameCatalog.LoadAsync(gamesPath);
var media = await MediaIndex.LoadAsync(mediaPath);
var matcher = new TableMatcher(catalog);
var tables = TableScanner.Scan(tablesFolder);

int sure = 0, review = 0, none = 0, wheels = 0;
foreach (var table in tables)
{
    var best = matcher.Match(table, 1).FirstOrDefault();
    var mark = best?.Confidence switch { MatchConfidence.High => "ok    ", MatchConfidence.NeedsReview => "review", _ => "none  " };
    _ = best?.Confidence switch { MatchConfidence.High => sure++, MatchConfidence.NeedsReview => review++, _ => none++ };
    var wheel = best is not null && media.Find(best.Game.Id, "wheel") is not null;
    if (wheel)
    {
        wheels++;
    }

    var game = best is null ? "-" : $"{best.Game.Name} ({best.Game.Manufacturer} {best.Game.Year})  score {best.Score:0.00}{(best.RomAgrees ? " rom" : "")}{(wheel ? " wheel" : "")}";
    Console.WriteLine($"{mark} {table.Name}\n         -> {game}");
}

Console.WriteLine($"\n{tables.Count} tables: {sure} matched, {review} to review, {none} unmatched; wheel art available for {wheels}.");
return 0;
