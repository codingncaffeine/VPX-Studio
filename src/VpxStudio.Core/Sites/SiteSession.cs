using System.Globalization;

namespace VpxStudio.Core.Sites;

/// <summary>One of several files a page offers, with what the page says about it.</summary>
public sealed record RemoteFile(Uri Uri, string Label);

/// <summary>A file the site has started sending. Dispose it if it is not saved.</summary>
public sealed class OpenDownload(SiteResponse response, string fileName) : IDisposable
{
    internal SiteResponse Response { get; } = response;
    public string FileName { get; } = fileName;
    public long? Length => Response.Message.Content.Headers.ContentLength;

    public void Dispose() => Response.Dispose();
}

/// <summary>What following a file's page led to: the file itself, or a choice between several.</summary>
public sealed record Resolution(OpenDownload? File, IReadOnlyList<RemoteFile> Choices);

public sealed record TransferProgress(long Received, long? Total);

public enum SiteProblem
{
    /// <summary>The site wants the visitor signed in, and we are not (or no longer).</summary>
    NotSignedIn,
    BrowserCheck,

    /// <summary>The page has no download the app can find.</summary>
    NoDownload,

    /// <summary>The site will not let this member have the file just now: a daily limit, or a membership that does not allow it.</summary>
    Refused,
}

public sealed class SiteException(SiteProblem problem, string message) : Exception(message)
{
    public SiteProblem Problem { get; } = problem;
}

/// <summary>A visit to one site: signing in, finding the file behind a page, and saving it.</summary>
public sealed class SiteSession : IDisposable
{
    private const int MaxSteps = 5;

    private readonly SiteDriver _driver;
    private readonly SiteHttp _http;
    private readonly string? _logFolder;

    public SiteSession(SiteInfo site, HttpMessageHandler? inner = null, string? logFolder = null)
    {
        Site = site;
        _driver = SiteDriver.For(site);
        _http = new SiteHttp(inner);
        _logFolder = logFolder;
    }

    public SiteInfo Site { get; }
    public bool IsSignedIn { get; private set; }

    public async Task<SignInResult> SignInAsync(string username, string password, CancellationToken cancel = default)
    {
        IsSignedIn = false;

        // A cookie left over from a visit the site has since ended would look like being signed in.
        _http.ForgetCookies();
        try
        {
            var result = await _driver.SignInAsync(_http, username, password, cancel).ConfigureAwait(false);
            IsSignedIn = result.Ok;
            return result;
        }
        catch (Exception error) when (error is HttpRequestException or IOException || (error is TaskCanceledException && !cancel.IsCancellationRequested))
        {
            return new SignInResult(SignInOutcome.Failed, $"{Site.Name} could not be reached: {error.Message}");
        }
    }

    public void SignOut() => IsSignedIn = false;

    /// <summary>True when the site answers a page with a bot check instead of the page.</summary>
    public async Task<bool> AsksForBrowserCheckAsync(Uri page, CancellationToken cancel = default)
    {
        try
        {
            using var response = await _http.GetAsync(page, null, cancel).ConfigureAwait(false);
            return SiteDriver.IsBrowserCheck(response, await SiteHttp.ReadPageAsync(response, cancel).ConfigureAwait(false));
        }
        catch (Exception error) when (error is HttpRequestException or IOException || (error is TaskCanceledException && !cancel.IsCancellationRequested))
        {
            return false;
        }
    }

    /// <summary>
    /// Follows a file's page to the file. A page with one way forward is followed; a page that offers
    /// several files is handed back as a choice. Each chosen file is resolved the same way.
    /// </summary>
    public async Task<Resolution> ResolveAsync(Uri start, CancellationToken cancel = default)
    {
        var visited = new HashSet<string>(StringComparer.Ordinal);
        var current = start;
        Uri? referer = null;
        for (var step = 0; step < MaxSteps; step++)
        {
            visited.Add(current.AbsoluteUri);
            var response = await _http.GetAsync(current, referer, cancel).ConfigureAwait(false);
            if (IsFile(response))
            {
                return new Resolution(new OpenDownload(response, FileName(response)), []);
            }

            string html;
            using (response)
            {
                html = await SiteHttp.ReadPageAsync(response, cancel).ConfigureAwait(false);
                if (SiteDriver.IsBrowserCheck(response, html))
                {
                    throw new SiteException(SiteProblem.BrowserCheck, $"{Site.Name} asked for a browser check, which only a real browser can pass.");
                }

                visited.Add(response.Uri.AbsoluteUri);
                var links = Html.Links(response.Uri, html)
                    .Where(link => _driver.IsDownloadLink(link.Uri) && !visited.Contains(link.Uri.AbsoluteUri))
                    .DistinctBy(link => link.Uri.AbsoluteUri)
                    .ToList();

                if (links.Count == 0)
                {
                    if (_driver.Refusal(html) is { } reason)
                    {
                        throw new SiteException(SiteProblem.Refused, $"{Site.Name} would not hand over this file. It says: {reason}");
                    }

                    if (_driver.ShowsSignInForm(html))
                    {
                        IsSignedIn = false;
                        throw new SiteException(SiteProblem.NotSignedIn, $"{Site.Name} wants you signed in to download this file.");
                    }

                    Record(response, html, "no download link found");
                    throw new SiteException(SiteProblem.NoDownload, $"VPX Studio could not find the download on this {Site.Name} page. Open the page in your browser instead.");
                }

                if (links.Count > 1)
                {
                    return new Resolution(null, links
                        .Select((link, index) => new RemoteFile(link.Uri, Html.RowText(html, link) ?? $"File {(index + 1).ToString(CultureInfo.InvariantCulture)}"))
                        .ToList());
                }

                referer = response.Uri;
                current = links[0].Uri;
            }
        }

        throw new SiteException(SiteProblem.NoDownload, $"{Site.Name} kept sending VPX Studio to another page instead of the file. Open the page in your browser instead.");
    }

    /// <summary>Saves a started download into a folder and returns the file's path.</summary>
    public static async Task<string> SaveAsync(OpenDownload download, string folder, IProgress<TransferProgress>? progress, CancellationToken cancel = default)
    {
        using (download)
        {
            Directory.CreateDirectory(folder);
            var path = Path.Combine(folder, download.FileName);
            var total = download.Length;
            await using var source = await download.Response.Message.Content.ReadAsStreamAsync(cancel).ConfigureAwait(false);
            await using var target = File.Create(path);
            var buffer = new byte[128 * 1024];
            long received = 0;
            long reported = 0;
            while (true)
            {
                // A download that stops sending is given up on; a slow one is not.
                using var stall = CancellationTokenSource.CreateLinkedTokenSource(cancel);
                stall.CancelAfter(TimeSpan.FromSeconds(90));
                int read;
                try
                {
                    read = await source.ReadAsync(buffer, stall.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (!cancel.IsCancellationRequested)
                {
                    throw new IOException("The download stopped partway through.");
                }

                if (read == 0)
                {
                    break;
                }

                await target.WriteAsync(buffer.AsMemory(0, read), cancel).ConfigureAwait(false);
                received += read;
                if (received - reported >= 512 * 1024)
                {
                    reported = received;
                    progress?.Report(new TransferProgress(received, total));
                }
            }

            if (total is { } expected && received != expected)
            {
                throw new IOException("The download stopped partway through.");
            }

            progress?.Report(new TransferProgress(received, total));
            return path;
        }
    }

    public void Dispose() => _http.Dispose();

    private static bool IsFile(SiteResponse response)
    {
        if (!response.Message.IsSuccessStatusCode)
        {
            return false;
        }

        var headers = response.Message.Content.Headers;
        if (string.Equals(headers.ContentDisposition?.DispositionType, "attachment", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        var type = headers.ContentType?.MediaType ?? "text/html";
        return !type.StartsWith("text/", StringComparison.OrdinalIgnoreCase)
            && !type.Contains("html", StringComparison.OrdinalIgnoreCase)
            && !type.Contains("json", StringComparison.OrdinalIgnoreCase)
            && !type.Contains("xml", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>The name the site gives the file, reduced to a plain file name: it comes from the internet.</summary>
    private static string FileName(SiteResponse response)
    {
        var disposition = response.Message.Content.Headers.ContentDisposition;
        var name = (disposition?.FileNameStar ?? disposition?.FileName ?? "").Trim().Trim('"');
        if (name.Length == 0)
        {
            name = Uri.UnescapeDataString(response.Uri.Segments.LastOrDefault() ?? "").Trim('/');
        }

        name = name.Replace('\\', '/');
        name = name[(name.LastIndexOf('/') + 1)..];
        name = new string(name.Where(c => !char.IsControl(c) && c is not (':' or '*' or '?' or '"' or '<' or '>' or '|')).ToArray()).Trim().Trim('.');
        return name.Length > 0 ? name : "download";
    }

    /// <summary>Keeps the page that could not be read, so the reason can be found afterwards. Nothing leaves the computer.</summary>
    private void Record(SiteResponse response, string html, string reason)
    {
        if (_logFolder is null)
        {
            return;
        }

        try
        {
            Directory.CreateDirectory(_logFolder);
            File.WriteAllText(Path.Combine(_logFolder, $"{Site.Key}-last-page.html"), html);
            File.AppendAllText(
                Path.Combine(_logFolder, "downloads.log"),
                $"{DateTimeOffset.Now:u} {Site.Key}: {reason}; status {(int)response.Message.StatusCode}; type {response.Message.Content.Headers.ContentType?.MediaType}; address {response.Uri.GetLeftPart(UriPartial.Path)}{Environment.NewLine}");
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // The record is a convenience; failing to write it changes nothing for the user.
        }
    }
}
