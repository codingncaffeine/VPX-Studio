using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;

namespace VpxStudio.Core.Net;

/// <summary>Downloads pictures once and serves them from a folder afterwards. Safe to call from any thread.</summary>
public sealed class ImageCache(HttpClient http, string folder)
{
    private readonly ConcurrentDictionary<string, Task<string?>> _running = new(StringComparer.Ordinal);

    /// <summary>The local path of the picture, downloading it first when needed. Null when it cannot be had.</summary>
    public Task<string?> GetAsync(string url, CancellationToken cancel = default)
    {
        var path = PathFor(url);
        if (File.Exists(path))
        {
            return Task.FromResult<string?>(path);
        }

        // One download per picture, however many callers ask; a caller that gives up does not cancel it for the others.
        return _running.GetOrAdd(url, _ => DownloadAsync(url, path)).WaitAsync(cancel);
    }

    public string PathFor(string url)
    {
        var hash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(url)))[..32];
        var extension = Path.GetExtension(new Uri(url).AbsolutePath);
        return Path.Combine(folder, hash + (extension.Length is > 0 and <= 5 ? extension.ToLowerInvariant() : ""));
    }

    private async Task<string?> DownloadAsync(string url, string path)
    {
        // The entry for this download is in the list before the end of it takes it out again.
        await Task.Yield();
        var part = path + "." + Guid.NewGuid().ToString("N") + ".part";
        try
        {
            // Another download can have finished between the caller's look at the folder and this one.
            if (File.Exists(path))
            {
                return path;
            }

            Directory.CreateDirectory(folder);
            using (var response = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead).ConfigureAwait(false))
            {
                if (!response.IsSuccessStatusCode)
                {
                    return null;
                }

                await using var file = File.Create(part);
                await response.Content.CopyToAsync(file).ConfigureAwait(false);
            }

            // One that is there already may be open, and Windows does not let an open file be replaced.
            if (!File.Exists(path))
            {
                File.Move(part, path);
            }

            return path;
        }
        catch (Exception error) when (error is HttpRequestException or IOException or TaskCanceledException)
        {
            return File.Exists(path) ? path : null;
        }
        finally
        {
            RemovePart(part);
            _running.TryRemove(url, out _);
        }
    }

    private static void RemovePart(string part)
    {
        try
        {
            File.Delete(part);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // What is left of a download does no harm.
        }
    }
}
