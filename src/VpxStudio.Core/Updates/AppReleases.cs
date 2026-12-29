using System.Text.Json;

namespace VpxStudio.Core.Updates;

/// <summary>A published version of VPX Studio.</summary>
/// <param name="Page">What is new in it.</param>
/// <param name="File">The file for this copy, or null when it can't be updated from here.</param>
public sealed record AppRelease(Version Version, Uri Page, ReleaseFile? File)
{
    public string Name => Version.Revision > 0 ? Version.ToString(4) : Version.ToString(3);
}

public sealed record ReleaseFile(string Name, Uri Source, long Size, string Sha256);

/// <summary>Asks VPX Studio's own release page for the newest version.</summary>
public sealed class AppReleases(HttpClient http, Uri? source = null)
{
    public static readonly Uri GitHub = new("https://api.github.com/repos/codingncaffeine/VPX-Studio/releases/latest");

    private const string Files = "/codingncaffeine/VPX-Studio/releases/download/";

    public async Task<AppRelease?> LatestAsync(InstallKind kind, CancellationToken cancel = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, source ?? GitHub);
        request.Headers.Accept.ParseAdd("application/vnd.github+json");
        using var response = await http.SendAsync(request, cancel).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        await using var stream = await response.Content.ReadAsStreamAsync(cancel).ConfigureAwait(false);
        using var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancel).ConfigureAwait(false);
        return Read(document.RootElement, kind, OperatingSystem.IsWindows(), source is not null);
    }

    /// <param name="isTest">True for a stand-in for the release page, whose files can come from anywhere.</param>
    internal static AppRelease? Read(JsonElement release, InstallKind kind, bool isWindows, bool isTest = false)
    {
        if (Text(release, "tag_name") is not { } tag || !Version.TryParse(tag.TrimStart('v', 'V'), out var version)
            || !Uri.TryCreate(Text(release, "html_url"), UriKind.Absolute, out var page) || page.Scheme != Uri.UriSchemeHttps)
        {
            return null;
        }

        ReleaseFile? file = null;
        if (release.TryGetProperty("assets", out var assets) && assets.ValueKind == JsonValueKind.Array)
        {
            foreach (var asset in assets.EnumerateArray())
            {
                // Without a checksum there is no telling whether it came through whole, and it is not used.
                if (Text(asset, "name") is { } name && Fits(name, kind, isWindows)
                    && Text(asset, "digest") is { Length: 71 } digest && digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase)
                    && Uri.TryCreate(Text(asset, "browser_download_url"), UriKind.Absolute, out var from)
                    && (isTest || (from.Scheme == Uri.UriSchemeHttps && from.Host == "github.com" && from.AbsolutePath.StartsWith(Files, StringComparison.OrdinalIgnoreCase))))
                {
                    file = new ReleaseFile(name, from, asset.TryGetProperty("size", out var size) && size.TryGetInt64(out var bytes) ? bytes : 0, digest[7..].ToLowerInvariant());
                    break;
                }
            }
        }

        return new AppRelease(Whole(version), page, file);
    }

    /// <summary>A part that is left out counts as zero, so that 1.2.0 is no newer than 1.2.</summary>
    public static Version Whole(Version version) => new(version.Major, version.Minor, Math.Max(version.Build, 0), Math.Max(version.Revision, 0));

    /// <summary>The names the release files have had from the start. They must not change.</summary>
    private static bool Fits(string name, InstallKind kind, bool isWindows) => !name.Contains('/') && !name.Contains('\\') && kind switch
    {
        InstallKind.AppImage => name.StartsWith("VPXStudio-", StringComparison.Ordinal) && name.EndsWith("-x86_64.AppImage", StringComparison.Ordinal),
        InstallKind.Folder => name.StartsWith("VPXStudio-", StringComparison.Ordinal) && name.EndsWith(isWindows ? "-win-x64.zip" : "-linux-x64.tar.gz", StringComparison.Ordinal),
        InstallKind.Debian => name.StartsWith("vpx-studio_", StringComparison.Ordinal) && name.EndsWith("_amd64.deb", StringComparison.Ordinal),
        _ => false,
    };

    private static string? Text(JsonElement from, string name) =>
        from.ValueKind == JsonValueKind.Object && from.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
}
