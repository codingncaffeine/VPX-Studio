using System.Net;
using System.Text.RegularExpressions;

namespace VpxStudio.Core.Sites;

/// <summary>The little that is needed from a forum's pages: form fields, links and readable text.</summary>
internal static partial class Html
{
    [GeneratedRegex(@"<input\b[^>]*>", RegexOptions.IgnoreCase)]
    private static partial Regex InputTag();

    [GeneratedRegex(@"<a\b[^>]*?\bhref\s*=\s*(?:""(?<url>[^""]*)""|'(?<url>[^']*)')[^>]*>", RegexOptions.IgnoreCase)]
    private static partial Regex Anchor();

    [GeneratedRegex(@"<base\b[^>]*?\bhref\s*=\s*(?:""(?<url>[^""]*)""|'(?<url>[^']*)')", RegexOptions.IgnoreCase)]
    private static partial Regex BaseTag();

    [GeneratedRegex(@"<(script|style)\b.*?</\1\s*>", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex Hidden();

    [GeneratedRegex(@"<[^>]+>")]
    private static partial Regex Tag();

    /// <summary>Tags that sit inside a sentence: taking them out must not put a space into it.</summary>
    [GeneratedRegex(@"</?(a|b|i|u|em|strong|span|small|font)\b[^>]*>", RegexOptions.IgnoreCase)]
    private static partial Regex InlineTag();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();

    [GeneratedRegex(@"<(li|tr)\b", RegexOptions.IgnoreCase)]
    private static partial Regex RowStart();

    public sealed record Link(Uri Uri, int Start, int End);

    /// <summary>The value of the form field with the given name, whatever order its attributes come in.</summary>
    public static string? InputValue(string html, string name)
    {
        foreach (Match tag in InputTag().Matches(html))
        {
            if (Attribute(tag.Value, "name") == name)
            {
                return Attribute(tag.Value, "value");
            }
        }

        return null;
    }

    /// <summary>Every web link on the page, made absolute.</summary>
    public static IReadOnlyList<Link> Links(Uri page, string html)
    {
        var root = page;
        var baseTag = BaseTag().Match(html);
        if (baseTag.Success && Uri.TryCreate(page, WebUtility.HtmlDecode(baseTag.Groups["url"].Value), out var declared))
        {
            root = declared;
        }

        var links = new List<Link>();
        foreach (Match anchor in Anchor().Matches(html))
        {
            var href = WebUtility.HtmlDecode(anchor.Groups["url"].Value).Trim();
            if (href.Length == 0 || href.StartsWith('#'))
            {
                continue;
            }

            if (Uri.TryCreate(root, href, out var uri) && (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp))
            {
                var close = html.IndexOf("</a", anchor.Index + anchor.Length, StringComparison.OrdinalIgnoreCase);
                links.Add(new Link(new UriBuilder(uri) { Fragment = "" }.Uri, anchor.Index, close < 0 ? anchor.Index + anchor.Length : close));
            }
        }

        return links;
    }

    /// <summary>The readable text of a piece of a page.</summary>
    public static string Text(string fragment) =>
        Spaces().Replace(WebUtility.HtmlDecode(Tag().Replace(InlineTag().Replace(Hidden().Replace(fragment, " "), ""), " ")), " ").Trim();

    /// <summary>The text of the first element whose class attribute contains the given word.</summary>
    public static string? TextOfClass(string html, string classWord)
    {
        var match = Regex.Match(
            html,
            @"<(?<tag>div|p|span|li)\b[^>]*\bclass\s*=\s*[""'][^""']*" + Regex.Escape(classWord) + @"[^""']*[""'][^>]*>(?<body>.*?)</\k<tag>\s*>",
            RegexOptions.IgnoreCase | RegexOptions.Singleline);
        if (!match.Success)
        {
            return null;
        }

        var text = Text(match.Groups["body"].Value);
        return text.Length > 0 ? text : null;
    }

    /// <summary>
    /// What the page says about a link: the text of the list item or table row the link sits in, which on a
    /// page offering several files carries the file's name and size.
    /// </summary>
    public static string? RowText(string html, Link link)
    {
        var from = Math.Max(0, link.Start - 1500);
        var before = html[from..link.Start];
        var row = RowStart().Matches(before).LastOrDefault();
        if (row is null)
        {
            return null;
        }

        var text = Text(before[row.Index..] + html[link.Start..Math.Min(html.Length, link.End)]);
        return text.Length switch
        {
            0 => null,
            > 110 => text[..110].TrimEnd() + "…",
            _ => text,
        };
    }

    private static string? Attribute(string tag, string name)
    {
        var match = Regex.Match(tag, @"\b" + Regex.Escape(name) + @"\s*=\s*(?:""(?<v>[^""]*)""|'(?<v>[^']*)')", RegexOptions.IgnoreCase);
        return match.Success ? WebUtility.HtmlDecode(match.Groups["v"].Value) : null;
    }
}
