using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace VpxStudio.Core.Vpx;

/// <summary>A Visual Pinball build: its version number and the revision that tells two builds of one version apart.</summary>
public sealed partial record VpxVersion(Version Number, int Revision) : IComparable<VpxVersion>
{
    [GeneratedRegex(@"^v?(?<number>\d+\.\d+\.\d+)-(?<revision>\d+)(-[0-9a-f]+)?$", RegexOptions.IgnoreCase)]
    private static partial Regex Tag();

    [GeneratedRegex(@"v(?<number>\d+\.\d+\.\d+)[^\r\n(]{0,24}\(Rev\. (?<revision>\d+) ")]
    private static partial Regex Banner();

    public string Display => $"{Number} build {Revision.ToString(CultureInfo.InvariantCulture)}";

    public int CompareTo(VpxVersion? other) =>
        other is null ? 1 : Number.CompareTo(other.Number) is not 0 and var byNumber ? byNumber : Revision.CompareTo(other.Revision);

    /// <summary>Reads a release tag such as "v10.9.0-7482-60138bc76".</summary>
    public static VpxVersion? FromTag(string? tag)
    {
        var match = Tag().Match(tag ?? "");
        return match.Success ? Build(match) : null;
    }

    /// <summary>
    /// Reads the version a Visual Pinball program carries inside it, without running it: the program's own
    /// version switch opens a message box. Null when the file is not a Visual Pinball this recognizes.
    /// </summary>
    public static VpxVersion? FromProgram(string path)
    {
        try
        {
            using var stream = File.OpenRead(path);
            var buffer = new byte[1024 * 1024];
            var carry = "";
            int read;
            while ((read = stream.Read(buffer, 0, buffer.Length)) > 0)
            {
                // Latin-1 keeps every byte as one character, so the text is found wherever it sits in the file.
                var text = carry + Encoding.Latin1.GetString(buffer, 0, read);
                var match = Banner().Match(text);
                if (match.Success)
                {
                    return Build(match);
                }

                carry = text.Length > 128 ? text[^128..] : text;
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
        }

        return null;
    }

    private static VpxVersion Build(Match match) =>
        new(Version.Parse(match.Groups["number"].Value), int.Parse(match.Groups["revision"].Value, CultureInfo.InvariantCulture));
}
