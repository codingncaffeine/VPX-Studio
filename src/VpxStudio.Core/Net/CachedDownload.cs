using System.Net;
using System.Net.Http.Headers;

namespace VpxStudio.Core.Net;

/// <summary>
/// Keeps a local copy of a remote file and asks the server for it again only when it has changed,
/// using the entity tag the server sent with the copy we hold.
/// </summary>
public static class CachedDownload
{
    /// <summary>Returns true when a new copy was written, false when the local copy is still current.</summary>
    public static async Task<bool> RefreshAsync(HttpClient http, Uri source, string targetPath, CancellationToken cancel = default)
    {
        var tagPath = targetPath + ".etag";
        using var request = new HttpRequestMessage(HttpMethod.Get, source);
        if (File.Exists(targetPath) && File.Exists(tagPath))
        {
            var tag = (await File.ReadAllTextAsync(tagPath, cancel).ConfigureAwait(false)).Trim();
            if (EntityTagHeaderValue.TryParse(tag, out var parsed))
            {
                request.Headers.IfNoneMatch.Add(parsed);
            }
        }

        using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancel).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.NotModified)
        {
            return false;
        }

        response.EnsureSuccessStatusCode();
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(targetPath))!);

        // Write beside the target and rename, so a failed download never leaves a half-written file behind.
        var partPath = targetPath + ".part";
        await using (var file = File.Create(partPath))
        {
            await response.Content.CopyToAsync(file, cancel).ConfigureAwait(false);
        }

        File.Move(partPath, targetPath, overwrite: true);
        if (response.Headers.ETag is { } newTag)
        {
            await File.WriteAllTextAsync(tagPath, newTag.ToString(), cancel).ConfigureAwait(false);
        }
        else
        {
            File.Delete(tagPath);
        }

        return true;
    }
}
