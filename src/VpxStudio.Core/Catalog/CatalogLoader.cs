using VpxStudio.Core.Net;

namespace VpxStudio.Core.Catalog;

/// <summary>Brings the local copies of the public databases up to date and loads them.</summary>
public static class CatalogLoader
{
    /// <summary>
    /// Loads the game database, downloading it when the server has a newer one. When the server cannot be
    /// reached, the copy from last time is used; without one, the error is the caller's to show.
    /// </summary>
    public static async Task<GameCatalog> LoadGamesAsync(HttpClient http, string cacheFolder, CancellationToken cancel = default)
    {
        var path = Path.Combine(cacheFolder, CatalogSources.GamesFileName);
        await RefreshOrKeepAsync(http, CatalogSources.Games, path, cancel).ConfigureAwait(false);
        return await GameCatalog.LoadAsync(path, cancel).ConfigureAwait(false);
    }

    public static async Task<MediaIndex> LoadMediaAsync(HttpClient http, string cacheFolder, CancellationToken cancel = default)
    {
        var path = Path.Combine(cacheFolder, CatalogSources.MediaFileName);
        await RefreshOrKeepAsync(http, CatalogSources.Media, path, cancel).ConfigureAwait(false);
        return await MediaIndex.LoadAsync(path, cancel).ConfigureAwait(false);
    }

    public static async Task<MachineFactsIndex> LoadMachinesAsync(HttpClient http, string cacheFolder, CancellationToken cancel = default)
    {
        var path = Path.Combine(cacheFolder, CatalogSources.MachinesFileName);
        await RefreshOrKeepAsync(http, CatalogSources.Machines, path, cancel).ConfigureAwait(false);
        await using var stream = File.OpenRead(path);
        return await MachineFactsIndex.LoadAsync(stream, cancel).ConfigureAwait(false);
    }

    public static async Task<Library.ScriptFixes> LoadScriptFixesAsync(HttpClient http, string cacheFolder, CancellationToken cancel = default)
    {
        var path = Path.Combine(cacheFolder, Library.ScriptFixes.FileName);
        await RefreshOrKeepAsync(http, Library.ScriptFixes.Source, path, cancel).ConfigureAwait(false);
        await using var stream = File.OpenRead(path);
        return await Library.ScriptFixes.LoadAsync(stream, cancel).ConfigureAwait(false);
    }

    private static async Task RefreshOrKeepAsync(HttpClient http, Uri source, string path, CancellationToken cancel)
    {
        try
        {
            await CachedDownload.RefreshAsync(http, source, path, cancel).ConfigureAwait(false);
        }
        catch (Exception error) when (error is HttpRequestException or IOException or TaskCanceledException && !cancel.IsCancellationRequested && File.Exists(path))
        {
            // Offline or the server is down: yesterday's list is better than none.
        }
    }
}
