using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Web;
using VpxStudio.Core.Sites;

namespace VpxStudio.Tests.Shared;

/// <summary>
/// A stand-in for one of the member sites, speaking the same forum software's pages: a sign-in form with a
/// hidden token, a cookie for members, file pages whose download link only works when signed in.
/// The member is "member" with the password "secret".
/// </summary>
public sealed class StandInSite(SiteInfo site) : HttpMessageHandler
{
    public const string Member = "member";
    public const string Password = "secret";

    private readonly Lock _gate = new();
    private string _session = "s1";

    /// <summary>The files behind each file page, by the page's number.</summary>
    public Dictionary<int, List<(string Name, byte[] Bytes)>> Files { get; } = [];

    /// <summary>When set, every answer is a bot check page.</summary>
    public bool BrowserCheck { get; set; }

    /// <summary>When set, the member has used up the day's downloads: file pages say so where the download button would be.</summary>
    public bool DailyLimitReached { get; set; }

    /// <summary>When set, the file is sent under this name, whatever it is called.</summary>
    public string? SendAs { get; set; }

    public int SignIns { get; private set; }
    public int Requests { get; private set; }
    public List<string> UserAgents { get; } = [];

    /// <summary>The address of a file's page, as the table list would link to it.</summary>
    public Uri Page(int id) => site.Id switch
    {
        SiteId.VpUniverse => new Uri($"https://vpuniverse.com/files/file/{id}-sample/"),
        SiteId.VpForums => new Uri($"https://www.vpforums.org/index.php?app=downloads&showfile={id}"),
        _ => new Uri($"https://pinballnirvana.com/forums/resources/sample.{id}/"),
    };

    /// <summary>Ends every member's visit, as a site does after a while.</summary>
    public void EndSessions()
    {
        lock (_gate)
        {
            _session = "s" + Guid.NewGuid().ToString("N")[..6];
        }
    }

    public static byte[] Zip(params (string Name, byte[] Bytes)[] entries)
    {
        using var stream = new MemoryStream();
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var (name, bytes) in entries)
            {
                using var entry = zip.CreateEntry(name).Open();
                entry.Write(bytes);
            }
        }

        return stream.ToArray();
    }

    public static byte[] Bytes(string text) => Encoding.UTF8.GetBytes(text);

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
    {
        var form = request.Content is null ? [] : HttpUtility.ParseQueryString(await request.Content.ReadAsStringAsync(cancel));
        lock (_gate)
        {
            Requests++;
            UserAgents.Add(request.Headers.UserAgent.ToString());
            if (BrowserCheck)
            {
                var check = Page(HttpStatusCode.Forbidden, "<html><title>Just a moment...</title><body>Checking your browser</body></html>");
                check.Headers.Add("cf-mitigated", "challenge");
                return check;
            }

            var uri = request.RequestUri!;
            var query = HttpUtility.ParseQueryString(uri.Query);
            var cookies = request.Headers.TryGetValues("Cookie", out var sent) ? string.Join("; ", sent) : "";
            return site.Id switch
            {
                SiteId.VpUniverse => Invision(request.Method, uri, query, form, cookies.Contains($"ips4_member_id={_session}", StringComparison.Ordinal)),
                SiteId.VpForums => Legacy(request.Method, uri, query, form, cookies.Contains($"member_id={_session}", StringComparison.Ordinal)),
                _ => XenForo(request.Method, uri, form, cookies.Contains($"xf_user={_session}", StringComparison.Ordinal)),
            };
        }
    }

    private HttpResponseMessage Invision(HttpMethod method, Uri uri, System.Collections.Specialized.NameValueCollection query, System.Collections.Specialized.NameValueCollection form, bool member)
    {
        const string LoginForm = """<form method="post"><input type="hidden" name="csrfKey" value="k1"><input name="auth"><input name="password" type="password"><button name="_processLogin" value="usernamepassword">Sign In</button></form>""";
        if (uri.AbsolutePath == "/login/")
        {
            if (method == HttpMethod.Get)
            {
                return Page(HttpStatusCode.OK, LoginForm);
            }

            return form["csrfKey"] == "k1" && form["auth"] == Member && form["password"] == Password && form["_processLogin"] == "usernamepassword"
                ? SignedIn("/", $"ips4_member_id={_session}; path=/; secure; HttpOnly")
                : Page(HttpStatusCode.OK, """<div class="ipsMessage ipsMessage_error">The display name or password was <b>incorrect</b>.</div>""" + LoginForm);
        }

        if (uri.AbsolutePath == "/")
        {
            return Page(HttpStatusCode.OK, "<h1>Home</h1>");
        }

        if (!uri.AbsolutePath.StartsWith("/files/file/", StringComparison.Ordinal) || !TryId(uri.AbsolutePath.Split('/')[3].Split('-')[0], out var files))
        {
            return Page(HttpStatusCode.NotFound, "<h1>Not found</h1>");
        }

        var self = uri.GetLeftPart(UriPartial.Path);
        if (member && DailyLimitReached)
        {
            // The page as the real site sends it then: no download button, and two lines saying why.
            return Page(HttpStatusCode.OK, """
                <h1>Sample</h1><div class='btnList'><ul class="ipsToolList"><li><a href='/forums/topic/1-sample/' class='ipsButton'>Get Support</a></li>
                <li><span class="ipsType_light"><i class="fa fa-info-circle"></i> Sorry, you aren't permitted to download this file.</span></li></ul>
                <span>You may only download 25 files per day. You will be able to download this file after 12/25/26 10:04  AM.</span></div>
                <div class='stats'>1,204 downloads</div><p>About this file</p>
                """);
        }

        if (query["do"] != "download")
        {
            var button = $"""<a href="{self}?do=download&amp;csrfKey=k1" class="ipsButton">Download this file</a>""";
            return Page(HttpStatusCode.OK, files.Count == 0 ? "<h1>Sample</h1><p>This file is no longer offered.</p>" : $"<h1>Sample</h1>{button}<p>About this file</p>{button}<a href=\"/files/\">More files</a>");
        }

        if (!member)
        {
            return Redirect("/login/");
        }

        if (files.Count > 1 && query["r"] is null)
        {
            var rows = files.Select((file, index) =>
                $"""<li class="ipsDataItem"><span class="ipsType_break">{file.Name}</span> <span>{file.Bytes.Length} bytes</span> <a href="{self}?do=download&amp;r={index + 1}&amp;confirm=1&amp;t=1&amp;csrfKey=k1" class="ipsButton">Download</a></li>""");
            return Page(HttpStatusCode.OK, $"<h1>Download File</h1><ul>{string.Concat(rows)}</ul>");
        }

        return Attachment(files[query["r"] is { } r ? int.Parse(r, System.Globalization.CultureInfo.InvariantCulture) - 1 : 0]);
    }

    private HttpResponseMessage Legacy(HttpMethod method, Uri uri, System.Collections.Specialized.NameValueCollection query, System.Collections.Specialized.NameValueCollection form, bool member)
    {
        const string Head = """<html><head><base href="https://www.vpforums.org/" /></head><body>""";
        const string LoginForm = """<form action='index.php?app=core&amp;module=global&amp;section=login&amp;do=process' method='post'><input type='hidden' name='auth_key' value='a1' /><input name='ips_username' /><input name='ips_password' type='password' /></form>""";
        if (query["section"] == "login")
        {
            if (method == HttpMethod.Get)
            {
                return Page(HttpStatusCode.OK, Head + LoginForm);
            }

            return query["do"] == "process" && form["auth_key"] == "a1" && form["ips_username"] == Member && form["ips_password"] == Password
                ? SignedIn("/", $"member_id={_session}; path=/", "pass_hash=abc; path=/")
                : Page(HttpStatusCode.OK, Head + "<p class='message error'>Username or password incorrect.</p>" + LoginForm);
        }

        if (query["app"] != "downloads")
        {
            return Page(HttpStatusCode.OK, Head + "<h1>Home</h1>");
        }

        if (query["showfile"] is { } shown)
        {
            return TryId(shown, out _)
                ? Page(HttpStatusCode.OK, Head + $"<h1>Sample</h1><a href='index.php?app=downloads&amp;module=display&amp;section=download&amp;do=confirm_download&amp;id={shown}' class='download_button'>Download</a>")
                : Page(HttpStatusCode.NotFound, Head + "<h1>Not found</h1>");
        }

        if (!member)
        {
            return Page(HttpStatusCode.OK, Head + "<p>You must sign in to download.</p>" + LoginForm);
        }

        if (!TryId(query["id"] ?? "", out var files))
        {
            return Page(HttpStatusCode.NotFound, Head + "<h1>Not found</h1>");
        }

        return query["do"] == "confirm_download"
            ? Page(HttpStatusCode.OK, Head + $"<table><tr><td>{files[0].Name}</td><td><a href='https://www.vpforums.org/index.php?app=downloads&amp;module=display&amp;section=download&amp;do=do_download&amp;id={query["id"]}&amp;hash=h1'>Download</a></td></tr></table>")
            : Attachment(files[0]);
    }

    private HttpResponseMessage XenForo(HttpMethod method, Uri uri, System.Collections.Specialized.NameValueCollection form, bool member)
    {
        const string LoginForm = """<form action="/forums/login/login" method="post"><input name="login" /><input name="password" type="password" /><input type="hidden" name="_xfToken" value="t1" /></form>""";
        var path = uri.AbsolutePath;
        if (path == "/forums/login/")
        {
            return Page(HttpStatusCode.OK, LoginForm);
        }

        if (path == "/forums/login/login" && method == HttpMethod.Post)
        {
            return form["_xfToken"] == "t1" && form["login"] == Member && form["password"] == Password
                ? SignedIn("/forums/", $"xf_user={_session}; path=/; secure; HttpOnly", "xf_session=zzz; path=/")
                : Page(HttpStatusCode.OK, """<div class="blockMessage blockMessage--error blockMessage--iconic">Incorrect password. Please try again.</div>""" + LoginForm);
        }

        if (!path.StartsWith("/forums/resources/", StringComparison.Ordinal))
        {
            return Page(HttpStatusCode.OK, "<h1>Forums</h1>");
        }

        var slug = path.Split('/')[3];
        if (!TryId(slug[(slug.LastIndexOf('.') + 1)..], out var files))
        {
            return Page(HttpStatusCode.NotFound, "<h1>Not found</h1>");
        }

        if (!path.TrimEnd('/').EndsWith("/download", StringComparison.Ordinal))
        {
            return Page(HttpStatusCode.OK, $"""<h1>Sample</h1><a href="/forums/resources/{slug}/download" class="button--cta button">Download</a>""");
        }

        return member ? Attachment(files[0]) : Page(HttpStatusCode.Forbidden, "<p>You must be logged in to do that.</p>" + LoginForm);
    }

    private bool TryId(string text, out List<(string Name, byte[] Bytes)> files)
    {
        files = [];
        return int.TryParse(text, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var id) && Files.TryGetValue(id, out files!);
    }

    private HttpResponseMessage SignedIn(string to, params string[] cookies)
    {
        SignIns++;
        var response = Redirect(to);
        foreach (var cookie in cookies)
        {
            response.Headers.TryAddWithoutValidation("Set-Cookie", cookie);
        }

        return response;
    }

    private static HttpResponseMessage Redirect(string to)
    {
        var response = new HttpResponseMessage(HttpStatusCode.Found);
        response.Headers.Location = new Uri(to, UriKind.Relative);
        return response;
    }

    private static HttpResponseMessage Page(HttpStatusCode status, string html) =>
        new(status) { Content = new StringContent(html, Encoding.UTF8, "text/html") };

    private HttpResponseMessage Attachment((string Name, byte[] Bytes) file)
    {
        var content = new ByteArrayContent(file.Bytes);
        content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        content.Headers.TryAddWithoutValidation("Content-Disposition", $"attachment; filename=\"{SendAs ?? file.Name}\"");
        return new HttpResponseMessage(HttpStatusCode.OK) { Content = content };
    }
}
