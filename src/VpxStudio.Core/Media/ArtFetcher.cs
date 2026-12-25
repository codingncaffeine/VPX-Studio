using System.Security.Cryptography;
using System.Text.Json;
using VpxStudio.Core.Catalog;
using VpxStudio.Core.Library;

namespace VpxStudio.Core.Media;

/// <summary>How far the pictures are: the tables done, out of how many, and the one just done.</summary>
public sealed record ArtProgress(int Done, int Total, LocalTable Table);

/// <summary>What came of it.</summary>
/// <param name="Added">The tables that got at least one picture.</param>
/// <param name="Without">The tables that still have no wheel, because no source has one.</param>
/// <param name="Failed">The tables whose pictures could not be downloaded or written.</param>
/// <param name="Problem">Why ScreenScraper was left out, when it was.</param>
/// <param name="Videos">The tables that got a video.</param>
public sealed record ArtResult(int Added, int Without, int Failed, string? Problem, int Videos = 0);

/// <summary>Downloads the pictures tables don't have yet and puts them beside the tables. It never replaces one that is there.</summary>
/// <param name="halfTurn">Turns a picture upside down. Null when it can't be read. Without it, pictures that need it are left out.</param>
public sealed class ArtFetcher(HttpClient http, Func<CancellationToken, Task<MediaIndex>> loadIndex, ScreenScraperAccount? scraper = null, Func<byte[], byte[]?>? halfTurn = null)
{
    private const int AtOnce = 4;
    private const string VideoKind = "1k/table_video", Video = "Video";
    private const int MostBytes = 40 * 1024 * 1024;

    private MediaIndex? _index;

    /// <summary>The paths of the tables that have no video of the playfield although one can be downloaded. None when the list can't be had.</summary>
    public async Task<IReadOnlySet<string>> LackingVideoAsync(IReadOnlyList<(LocalTable Table, CatalogGame Game)> tables, CancellationToken cancel = default)
    {
        try
        {
            var index = _index ??= await loadIndex(cancel).ConfigureAwait(false);
            return tables.Where(one => VideoFor(index, one.Table, one.Game) is not null).Select(one => one.Table.TablePath).ToHashSet(StringComparer.Ordinal);
        }
        catch (Exception error) when (error is HttpRequestException or IOException or JsonException || (error is TaskCanceledException && !cancel.IsCancellationRequested))
        {
            return new HashSet<string>();
        }
    }

    private static MediaAsset? VideoFor(MediaIndex index, LocalTable table, CatalogGame game) =>
        index.Find(game.Id, VideoKind) is { } asset && TableArt.FindVideo(table, TableArt.Playfield) is null ? asset : null;

    /// <param name="videos">True to download the videos of the playfields too.</param>
    /// <param name="log">The tables ScreenScraper needn't be asked for again. Null to ask for all of them.</param>
    public async Task<ArtResult> FetchAsync(IReadOnlyList<(LocalTable Table, CatalogGame Game)> tables, IProgress<ArtProgress>? progress = null, bool videos = false, ArtLog? log = null, CancellationToken cancel = default)
    {
        MediaIndex index;
        try
        {
            index = _index ??= await loadIndex(cancel).ConfigureAwait(false);
        }
        catch (Exception error) when (error is HttpRequestException or IOException or JsonException || (error is TaskCanceledException && !cancel.IsCancellationRequested))
        {
            throw new InvalidOperationException("The list of pictures could not be downloaded. Check your internet connection and try again.", error);
        }

        var works = tables.Select(one => new Work(one.Table, one.Game)).ToList();
        var done = 0;
        string? problem = null;
        await Parallel.ForEachAsync(works, new ParallelOptions { MaxDegreeOfParallelism = AtOnce, CancellationToken = cancel }, async (work, stop) =>
        {
            work.Missing.AddRange(TableArt.Missing(work.Table));
            foreach (var type in work.Missing.ToList())
            {
                if (index.Find(work.Game.Id, KindOf(type)) is { } asset)
                {
                    await TakeAsync(work, type, asset, stop).ConfigureAwait(false);
                }
            }

            if (videos && VideoFor(index, work.Table, work.Game) is { } video)
            {
                await TakeAsync(work, Video, video, stop).ConfigureAwait(false);
            }

            if (work.Missing.Count == 0)
            {
                Report(work);
            }
        }).ConfigureAwait(false);

        // What is still missing is looked for at ScreenScraper, as many tables at once as the account may have requests running:
        // a table never has more than one, whether that is a search or a picture.
        var left = works.Where(work => work.Missing.Count > 0).ToList();
        var asked = left.Where(work => log?.MayAsk(work.Table.TablePath) != false).ToHashSet();
        var allowed = 0;
        if (scraper is not null && asked.Count > 0)
        {
            try
            {
                allowed = await scraper.AllowedAtOnceAsync(cancel).ConfigureAwait(false);
            }
            catch (ScreenScraperException error)
            {
                problem = error.Message;
            }
        }

        await Parallel.ForEachAsync(left, new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, allowed), CancellationToken = cancel }, async (work, stop) =>
        {
            if (allowed > 0 && asked.Contains(work) && Volatile.Read(ref problem) is null)
            {
                try
                {
                    foreach (var (type, asset) in await scraper!.FindAsync(work.Game, stop).ConfigureAwait(false))
                    {
                        if (work.Missing.Contains(type))
                        {
                            await TakeAsync(work, type, asset, stop).ConfigureAwait(false);
                        }
                    }

                    if (work.Missing.Count > 0 && work.Broke.Count == 0)
                    {
                        log?.Add(work.Table.TablePath);
                    }
                }
                catch (ScreenScraperException error)
                {
                    Volatile.Write(ref problem, error.Message);
                }
            }

            Report(work);
        }).ConfigureAwait(false);

        log?.Save();
        return new ArtResult(
            works.Count(work => work.GotAny),
            works.Count(work => work.Missing.Contains(TableArt.Wheel) && !work.Broke.Contains(TableArt.Wheel)),
            works.Count(work => work.Broke.Count > 0),
            problem,
            works.Count(work => work.GotVideo));

        void Report(Work work) => progress?.Report(new ArtProgress(Interlocked.Increment(ref done), works.Count, work.Table));
    }

    /// <summary>One table's pictures, worked on by one task at a time.</summary>
    private sealed class Work(LocalTable table, CatalogGame game)
    {
        public LocalTable Table { get; } = table;
        public CatalogGame Game { get; } = game;
        public List<string> Missing { get; } = [];

        /// <summary>The types a source has but which could not be had from it.</summary>
        public HashSet<string> Broke { get; } = [];
        public bool GotAny { get; set; }
        public bool GotVideo { get; set; }
    }

    private async Task TakeAsync(Work work, string type, MediaAsset asset, CancellationToken cancel)
    {
        try
        {
            var bytes = await DownloadAsync(asset, cancel).ConfigureAwait(false);
            if (type == Video)
            {
                work.GotVideo = bytes is not null && TableArt.SaveVideo(work.Table, TableArt.Playfield, bytes);
                if (work.GotVideo)
                {
                    work.GotAny = true;
                    return;
                }
            }
            else if (bytes is { } picture
                && (asset.Kind == ScreenScraper.PlayfieldKind ? halfTurn?.Invoke(picture) : picture) is { } upright && TableArt.Save(work.Table, type, upright))
            {
                work.Missing.Remove(type);
                work.Broke.Remove(type);
                work.GotAny = true;
                return;
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
        }

        work.Broke.Add(type);
    }

    private static string KindOf(string type) => type switch
    {
        TableArt.Wheel => "wheel",
        TableArt.Playfield => "1k/table",
        _ => "1k/bg",
    };

    /// <summary>The picture, or null when it could not be had or is not the one that was announced.</summary>
    private async Task<byte[]?> DownloadAsync(MediaAsset asset, CancellationToken cancel)
    {
        try
        {
            using var response = await PatientGet.SendAsync(http, asset.Url, cancel).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode || response.Content.Headers.ContentLength > MostBytes)
            {
                return null;
            }

            var bytes = await response.Content.ReadAsByteArrayAsync(cancel).ConfigureAwait(false);
            return asset.Md5 is { Length: > 0 } sum && !Convert.ToHexString(MD5.HashData(bytes)).Equals(sum, StringComparison.OrdinalIgnoreCase) ? null : bytes;
        }
        catch (Exception error) when (error is HttpRequestException or IOException || (error is TaskCanceledException && !cancel.IsCancellationRequested))
        {
            return null;
        }
    }
}
