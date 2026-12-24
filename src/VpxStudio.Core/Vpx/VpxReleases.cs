using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace VpxStudio.Core.Vpx;

/// <summary>The kinds of computer Visual Pinball publishes a build for that the app can install.</summary>
public enum VpxPlatform
{
    Unsupported,
    LinuxX64,
    WindowsX64,
}

/// <summary>A published Visual Pinball build and the file of it that fits this computer.</summary>
public sealed record VpxRelease(VpxVersion Version, string Name, bool Prerelease, Uri Download, string FileName, long Size, string? Sha256);

/// <summary>Asks Visual Pinball's own release page which build is the newest.</summary>
public sealed partial class VpxReleases(HttpClient http, Uri? source = null)
{
    public static readonly Uri GitHub = new("https://api.github.com/repos/vpinball/vpinball/releases?per_page=30");

    /// <summary>The first version that has one build for every system with the frontend and plugins included.</summary>
    private static readonly Version Oldest = new(10, 9, 0);

    [GeneratedRegex(@"^VPinballX-\d[\w.\-]*-linux-x64-Release\.tar\.gz$")]
    private static partial Regex LinuxFile();

    [GeneratedRegex(@"^VPinballX-\d[\w.\-]*-windows-x64-Release\.zip$")]
    private static partial Regex WindowsFile();

    public static VpxPlatform ThisPlatform =>
        RuntimeInformation.ProcessArchitecture != Architecture.X64 ? VpxPlatform.Unsupported
        : OperatingSystem.IsLinux() ? VpxPlatform.LinuxX64
        : OperatingSystem.IsWindows() ? VpxPlatform.WindowsX64
        : VpxPlatform.Unsupported;

    /// <summary>The newest build for this computer, or null when there is none.</summary>
    public async Task<VpxRelease?> LatestAsync(VpxPlatform platform, CancellationToken cancel = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, source ?? GitHub);
        request.Headers.Accept.ParseAdd("application/vnd.github+json");
        using var response = await http.SendAsync(request, cancel).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        await using var stream = await response.Content.ReadAsStreamAsync(cancel).ConfigureAwait(false);
        using var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancel).ConfigureAwait(false);
        return Pick(document.RootElement, platform);
    }

    /// <summary>
    /// The newest finished release, or, while a version has only betas and release candidates, the newest of those.
    /// </summary>
    public static VpxRelease? Pick(JsonElement releases, VpxPlatform platform)
    {
        var file = platform switch
        {
            VpxPlatform.LinuxX64 => LinuxFile(),
            VpxPlatform.WindowsX64 => WindowsFile(),
            _ => null,
        };
        if (file is null || releases.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        var found = new List<VpxRelease>();
        foreach (var release in releases.EnumerateArray())
        {
            if (Text(release, "tag_name") is not { } tag || VpxVersion.FromTag(tag) is not { } version || version.Number < Oldest
                || (release.TryGetProperty("draft", out var draft) && draft.ValueKind == JsonValueKind.True)
                || !release.TryGetProperty("assets", out var assets) || assets.ValueKind != JsonValueKind.Array)
            {
                continue;
            }

            foreach (var asset in assets.EnumerateArray())
            {
                if (Text(asset, "name") is { } name && file.IsMatch(name)
                    && Uri.TryCreate(Text(asset, "browser_download_url"), UriKind.Absolute, out var url) && url.Scheme == Uri.UriSchemeHttps)
                {
                    var digest = Text(asset, "digest");
                    found.Add(new VpxRelease(
                        version,
                        Text(release, "name") is { Length: > 0 } title ? title : "Visual Pinball X " + version.Display,
                        release.TryGetProperty("prerelease", out var pre) && pre.ValueKind == JsonValueKind.True,
                        url,
                        name,
                        asset.TryGetProperty("size", out var size) && size.TryGetInt64(out var bytes) ? bytes : 0,
                        digest is not null && digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase) ? digest[7..].ToLowerInvariant() : null));
                    break;
                }
            }
        }

        return found.Where(release => !release.Prerelease).MaxBy(release => release.Version)
            ?? found.MaxBy(release => release.Version);
    }

    private static string? Text(JsonElement element, string property) =>
        element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
}
