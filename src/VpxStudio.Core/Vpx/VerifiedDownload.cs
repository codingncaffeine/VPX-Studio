using System.Security.Cryptography;

namespace VpxStudio.Core.Vpx;

/// <summary>Downloads a file of a release and compares it with the checksum its release page gives.</summary>
internal static class VerifiedDownload
{
    /// <param name="publisher">Who published the file, for the message when it does not match.</param>
    /// <param name="progress">Told how much has arrived, and how much there is.</param>
    public static async Task SaveAsync(HttpClient http, Uri from, string file, long size, string? sha256, string publisher, Action<long, long>? progress, CancellationToken cancel)
    {
        using var response = await http.GetAsync(from, HttpCompletionOption.ResponseHeadersRead, cancel).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        var total = response.Content.Headers.ContentLength ?? size;
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        await using (var source = await response.Content.ReadAsStreamAsync(cancel).ConfigureAwait(false))
        await using (var target = File.Create(file + ".part"))
        {
            var buffer = new byte[256 * 1024];
            long received = 0;
            long reported = 0;
            int read;
            while ((read = await source.ReadAsync(buffer, cancel).ConfigureAwait(false)) > 0)
            {
                hash.AppendData(buffer, 0, read);
                await target.WriteAsync(buffer.AsMemory(0, read), cancel).ConfigureAwait(false);
                received += read;
                if (received - reported >= 1024 * 1024)
                {
                    reported = received;
                    progress?.Invoke(received, total);
                }
            }

            progress?.Invoke(received, total);
        }

        // The release page publishes each file's checksum: a download that does not match is not used.
        if (sha256 is not null && !Convert.ToHexStringLower(hash.GetHashAndReset()).Equals(sha256, StringComparison.OrdinalIgnoreCase))
        {
            throw new VpxInstallException($"The download does not match the checksum {publisher} published for it, so it was not installed. Try again.");
        }

        File.Move(file + ".part", file, overwrite: true);
    }
}
