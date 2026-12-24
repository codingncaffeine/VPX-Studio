using System.Globalization;
using System.Text;

namespace VpxStudio.Core.Library;

/// <summary>Reduces a title to lower-case words, so that punctuation, accents and articles do not get in the way of a comparison.</summary>
public static class NameNormalizer
{
    private static readonly HashSet<string> Articles = new(StringComparer.Ordinal) { "the", "a", "an" };

    public static string Normalize(string text) => string.Join(' ', Words(text));

    public static IReadOnlyList<string> Words(string text)
    {
        var plain = new StringBuilder(text.Length);
        foreach (var c in text.Normalize(NormalizationForm.FormKD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark)
            {
                continue;
            }

            if (c == '&')
            {
                plain.Append(" and ");
            }
            else if (c == '\'' || c == '\u2019')
            {
                // An apostrophe joins its word: "bros'" and "bros" compare equal.
            }
            else if (char.IsAsciiLetterOrDigit(c))
            {
                plain.Append(char.ToLowerInvariant(c));
            }
            else
            {
                plain.Append(' ');
            }
        }

        return plain.ToString()
            .Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Where(word => !Articles.Contains(word))
            .ToList();
    }
}
