using System.Text.RegularExpressions;

namespace VpxStudio.Core.Sites;

public enum SignInOutcome
{
    SignedIn,

    /// <summary>The site turned the name or password down.</summary>
    Refused,

    /// <summary>The site wants a browser check before it shows anything, which the app cannot do.</summary>
    BrowserCheck,

    /// <summary>The site could not be reached, or its sign-in page is not the one the app knows.</summary>
    Failed,
}

public sealed record SignInResult(SignInOutcome Outcome, string? Message = null)
{
    public bool Ok => Outcome == SignInOutcome.SignedIn;
}

/// <summary>What differs from one kind of forum software to the next: how to sign in, and what a download link looks like.</summary>
internal abstract partial class SiteDriver(SiteInfo site)
{
    public SiteInfo Site { get; } = site;

    protected Uri Home => new($"https://{(Site.Id == SiteId.VpForums ? "www." : "")}{Site.Host}/");

    public abstract Task<SignInResult> SignInAsync(SiteHttp http, string username, string password, CancellationToken cancel);

    /// <summary>True when a link on a file's page (or on a page reached from it) leads on to the file.</summary>
    public abstract bool IsDownloadLink(Uri link);

    /// <summary>True when the page is the site asking the visitor to sign in.</summary>
    public abstract bool ShowsSignInForm(string html);

    /// <summary>
    /// What a page says when the site will not let this member have the file: a daily limit reached, or a
    /// membership that does not allow it. The page has no download link then, and says why in its place.
    /// Returns the site's own words, or null when the page is not such a refusal.
    /// </summary>
    public virtual string? Refusal(string html)
    {
        foreach (var phrase in RefusalPhrases)
        {
            var at = html.IndexOf(phrase, StringComparison.OrdinalIgnoreCase);
            if (at < 0)
            {
                continue;
            }

            // The reason is the sentence or two around the phrase: the text from the element it sits in to
            // the end of the block that holds it.
            var from = html.LastIndexOf('>', at) + 1;
            var until = html.IndexOf("</div", at, StringComparison.OrdinalIgnoreCase);
            var text = Html.Text(html[from..(until < 0 ? Math.Min(html.Length, at + 600) : Math.Min(until, at + 1200))]);
            return text.Length > 400 ? text[..400].TrimEnd() + "…" : text;
        }

        return null;
    }

    private static readonly string[] RefusalPhrases =
    [
        "aren't permitted to download this file",
        "are not permitted to download this file",
        "You may only download",
        "reached your download limit",
        "do not have permission to download",
    ];

    public static SiteDriver For(SiteInfo site) => site.Id switch
    {
        SiteId.VpUniverse => new InvisionDriver(site),
        SiteId.VpForums => new LegacyBoardDriver(site),
        SiteId.PinballNirvana => new XenForoDriver(site),
        _ => throw new ArgumentOutOfRangeException(nameof(site)),
    };

    /// <summary>True when the answer is a bot check page and not the site itself.</summary>
    public static bool IsBrowserCheck(SiteResponse response, string html) =>
        (int)response.Message.StatusCode is 403 or 503
        && ((response.Message.Headers.TryGetValues("cf-mitigated", out var values) && values.Any(value => value.Contains("challenge", StringComparison.OrdinalIgnoreCase)))
            || html.Contains("Just a moment", StringComparison.OrdinalIgnoreCase)
            || html.Contains("challenge-platform", StringComparison.OrdinalIgnoreCase));

    /// <summary>The steps every sign-in shares: fetch the form, send it back filled in, see whether the site let us in.</summary>
    protected async Task<SignInResult> SubmitAsync(
        SiteHttp http,
        Uri formPage,
        Uri postTo,
        string tokenField,
        Func<string, IReadOnlyList<KeyValuePair<string, string>>> fields,
        Func<bool> signedIn,
        string errorClass,
        CancellationToken cancel)
    {
        string token;
        using (var page = await http.GetAsync(formPage, null, cancel).ConfigureAwait(false))
        {
            var html = await SiteHttp.ReadPageAsync(page, cancel).ConfigureAwait(false);
            if (IsBrowserCheck(page, html))
            {
                return new SignInResult(SignInOutcome.BrowserCheck, $"{Site.Name} asked for a browser check, which only a real browser can pass. You do not need a login here: press Download on one of its files and VPX Studio hands it to your browser, then installs it from your Downloads folder.");
            }

            if (Html.InputValue(html, tokenField) is not { Length: > 0 } found)
            {
                return new SignInResult(SignInOutcome.Failed, $"{Site.Name}'s sign-in page is not the one VPX Studio knows (it answered {(int)page.Message.StatusCode}).");
            }

            token = found;
        }

        using var answer = await http.PostAsync(postTo, fields(token), formPage, cancel).ConfigureAwait(false);
        var body = await SiteHttp.ReadPageAsync(answer, cancel).ConfigureAwait(false);
        if (signedIn())
        {
            return new SignInResult(SignInOutcome.SignedIn);
        }

        if (IsBrowserCheck(answer, body))
        {
            return new SignInResult(SignInOutcome.BrowserCheck, $"{Site.Name} asked for a browser check, which only a real browser can pass. You do not need a login here: press Download on one of its files and VPX Studio hands it to your browser, then installs it from your Downloads folder.");
        }

        return new SignInResult(SignInOutcome.Refused, Html.TextOfClass(body, errorClass) ?? $"{Site.Name} did not accept that name and password.");
    }

    protected static KeyValuePair<string, string> Field(string name, string value) => new(name, value);

    /// <summary>The forum software VPUniverse runs.</summary>
    private sealed class InvisionDriver(SiteInfo site) : SiteDriver(site)
    {
        public override Task<SignInResult> SignInAsync(SiteHttp http, string username, string password, CancellationToken cancel)
        {
            var login = new Uri(Home, "login/");
            return SubmitAsync(
                http,
                login,
                login,
                "csrfKey",
                token =>
                [
                    Field("csrfKey", token),
                    Field("ref", login.AbsoluteUri),
                    Field("auth", username),
                    Field("password", password),
                    Field("remember_me", "1"),
                    Field("_processLogin", "usernamepassword"),
                ],
                () => http.HasCookie(Home, cookie => cookie.Name.EndsWith("member_id", StringComparison.Ordinal) && cookie.Value is not ("" or "0")),
                "ipsMessage_error",
                cancel);
        }

        public override bool IsDownloadLink(Uri link) =>
            Site.Owns(link) && link.Query.Contains("do=download", StringComparison.OrdinalIgnoreCase);

        public override bool ShowsSignInForm(string html) =>
            html.Contains("_processLogin", StringComparison.Ordinal);
    }

    /// <summary>The older forum software VPForums runs.</summary>
    private sealed partial class LegacyBoardDriver(SiteInfo site) : SiteDriver(site)
    {
        [GeneratedRegex(@"[?&](section|do)=[a-z_]*download", RegexOptions.IgnoreCase)]
        private static partial Regex DownloadStep();

        public override Task<SignInResult> SignInAsync(SiteHttp http, string username, string password, CancellationToken cancel) =>
            SubmitAsync(
                http,
                new Uri(Home, "index.php?app=core&module=global&section=login"),
                new Uri(Home, "index.php?app=core&module=global&section=login&do=process"),
                "auth_key",
                token =>
                [
                    Field("auth_key", token),
                    Field("referer", Home.AbsoluteUri),
                    Field("ips_username", username),
                    Field("ips_password", password),
                    Field("rememberMe", "1"),
                ],
                () => http.HasCookie(Home, cookie => cookie.Name.EndsWith("member_id", StringComparison.Ordinal) && cookie.Value is not ("" or "0")),
                "error",
                cancel);

        public override bool IsDownloadLink(Uri link) =>
            Site.Owns(link)
            && link.Query.Contains("app=downloads", StringComparison.OrdinalIgnoreCase)
            && DownloadStep().IsMatch(link.Query);

        public override bool ShowsSignInForm(string html) =>
            html.Contains("ips_password", StringComparison.Ordinal);
    }

    /// <summary>The forum software Pinball Nirvana runs.</summary>
    private sealed class XenForoDriver(SiteInfo site) : SiteDriver(site)
    {
        public override Task<SignInResult> SignInAsync(SiteHttp http, string username, string password, CancellationToken cancel) =>
            SubmitAsync(
                http,
                new Uri(Home, "forums/login/"),
                new Uri(Home, "forums/login/login"),
                "_xfToken",
                token =>
                [
                    Field("_xfToken", token),
                    Field("login", username),
                    Field("password", password),
                    Field("remember", "1"),
                    Field("_xfRedirect", new Uri(Home, "forums/").AbsoluteUri),
                ],
                () => http.HasCookie(Home, cookie => cookie.Name.EndsWith("_user", StringComparison.Ordinal) && cookie.Value.Length > 0),
                "blockMessage--error",
                cancel);

        public override bool IsDownloadLink(Uri link) =>
            Site.Owns(link)
            && link.AbsolutePath.Contains("/resources/", StringComparison.OrdinalIgnoreCase)
            && link.AbsolutePath.TrimEnd('/').EndsWith("/download", StringComparison.OrdinalIgnoreCase);

        public override bool ShowsSignInForm(string html) =>
            html.Contains("/login/login", StringComparison.Ordinal) && html.Contains("name=\"password\"", StringComparison.Ordinal);
    }
}
