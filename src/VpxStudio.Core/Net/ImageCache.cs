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
        try
        {
            Directory.CreateDirectory(folder);
            var part = path + "." + Guid.NewGuid().ToString("N") + ".part";
            using (var response = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead).ConfigureAwait(false))
            {
                if (!response.IsSuccessStatusCode)
                {
                    return null;
                }

                await using var file = File.Create(part);
                await response.Content.CopyToAsync(file).ConfigureAwait(false);
            }

            File.Move(part, path, overwrite: true);
            return path;
        }
        catch (Exception error) when (error is HttpRequestException or IOException or TaskCanceledException)
        {
            return null;
        }
        finally
        {
            _running.TryRemove(url, out _);
        }
    }
}
