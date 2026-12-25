using System.Net;
using System.Text;

namespace VpxStudio.Core.Sites;

/// <summary>A page or file a site answered with, and the address it ended up at after any redirects.</summary>
public sealed class SiteResponse(HttpResponseMessage message, Uri uri) : IDisposable
{
    public HttpResponseMessage Message { get; } = message;
    public Uri Uri { get; } = uri;

    public void Dispose() => Message.Dispose();
}

/// <summary>
/// Talks to one site the way a browser does: it keeps the site's cookies and follows its redirects.
/// Both are done here rather than by the connection handler, so a stand-in site in a test goes
/// through exactly the same steps as the real one.
/// </summary>
public sealed class SiteHttp : IDisposable
{
    /// <summary>The app says who it is. It does not pretend to be a browser.</summary>
    public static readonly string UserAgent = "VPXStudio/" + (typeof(SiteHttp).Assembly.GetName().Version?.ToString(3) ?? "0");

    private const int MaxRedirects = 10;
    private const int MaxPageBytes = 4 * 1024 * 1024;

    private readonly HttpMessageInvoker _invoker;

    public SiteHttp(HttpMessageHandler? inner = null)
    {
        _invoker = new HttpMessageInvoker(inner ?? new SocketsHttpHandler
        {
            UseCookies = false,
            AllowAutoRedirect = false,
            AutomaticDecompression = DecompressionMethods.All,
            ConnectTimeout = TimeSpan.FromSeconds(20),
        });
    }

    public CookieContainer Cookies { get; private set; } = new();

    /// <summary>Forgets the site's cookies, as a browser does when it is told to sign out everywhere.</summary>
    public void ForgetCookies() => Cookies = new CookieContainer();

    public Task<SiteResponse> GetAsync(Uri uri, Uri? referer, CancellationToken cancel) =>
        SendAsync(HttpMethod.Get, uri, null, referer, cancel);

    public Task<SiteResponse> PostAsync(Uri uri, IReadOnlyList<KeyValuePair<string, string>> form, Uri? referer, CancellationToken cancel) =>
        SendAsync(HttpMethod.Post, uri, form, referer, cancel);

    /// <summary>True when any cookie the site has set matches.</summary>
    public bool HasCookie(Uri site, Func<Cookie, bool> match) => Cookies.GetCookies(site).Any(match);

    /// <summary>Reads a page's text. Pages larger than a few megabytes are cut off: no forum page is that long.</summary>
    public static async Task<string> ReadPageAsync(SiteResponse response, CancellationToken cancel)
    {
        await using var stream = await response.Message.Content.ReadAsStreamAsync(cancel).ConfigureAwait(false);
        using var buffer = new MemoryStream();
        var chunk = new byte[81920];
        int read;
        while (buffer.Length < MaxPageBytes && (read = await stream.ReadAsync(chunk, cancel).ConfigureAwait(false)) > 0)
        {
            buffer.Write(chunk, 0, read);
        }

        var encoding = Encoding.UTF8;
        if (response.Message.Content.Headers.ContentType?.CharSet is { Length: > 0 } charset)
        {
            try
            {
                encoding = Encoding.GetEncoding(charset.Trim('"'));
            }
            catch (ArgumentException)
            {
                // An unknown character set is read as UTF-8.
            }
        }

        return encoding.GetString(buffer.GetBuffer(), 0, (int)buffer.Length);
    }

    public void Dispose() => _invoker.Dispose();

    private async Task<SiteResponse> SendAsync(HttpMethod method, Uri uri, IReadOnlyList<KeyValuePair<string, string>>? form, Uri? referer, CancellationToken cancel)
    {
        for (var hop = 0; ; hop++)
        {
            using var request = new HttpRequestMessage(method, uri);
            request.Headers.UserAgent.ParseAdd(UserAgent);
            request.Headers.Accept.ParseAdd("text/html,application/xhtml+xml,*/*;q=0.8");
            if (referer is not null)
            {
                request.Headers.Referrer = referer;
            }

            var cookies = Cookies.GetCookieHeader(uri);
            if (cookies.Length > 0)
            {
                request.Headers.TryAddWithoutValidation("Cookie", cookies);
            }

            if (form is not null && method == HttpMethod.Post)
            {
                request.Content = new FormUrlEncodedContent(form);
            }

            var response = await _invoker.SendAsync(request, cancel).ConfigureAwait(false);
            if (response.Headers.TryGetValues("Set-Cookie", out var set))
            {
                foreach (var cookie in set)
                {
                    try
                    {
                        Cookies.SetCookies(uri, cookie);
                    }
                    catch (CookieException)
                    {
                        // A cookie the site wrote badly is left out; the rest still count.
                    }
                }
            }

            var status = (int)response.StatusCode;
            if (status is 301 or 302 or 303 or 307 or 308 && response.Headers.Location is { } location && hop < MaxRedirects)
            {
                var next = location.IsAbsoluteUri ? location : new Uri(uri, location);
                response.Dispose();
                if (next.Scheme != Uri.UriSchemeHttps && next.Scheme != Uri.UriSchemeHttp)
                {
                    throw new HttpRequestException($"The site redirected to an address that is not a web page ({next.Scheme}).");
                }

                if (status is 301 or 302 or 303)
                {
                    method = HttpMethod.Get;
                    form = null;
                }

                referer = uri;
                uri = next;
                continue;
            }

            return new SiteResponse(response, uri);
        }
    }
}
