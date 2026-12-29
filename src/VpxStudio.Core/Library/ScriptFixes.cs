using System.Text;
using System.Text.Json;

namespace VpxStudio.Core.Library;

/// <summary>A corrected script for a table: where it is published, and its checksum.</summary>
public sealed record ScriptFix(Uri Source, string Sha256);

/// <summary>
/// The public list of corrected scripts for tables whose own script does not run outside Windows. A table is
/// known by the checksum of its script, so a fix is only ever offered for the very script it was made from.
/// </summary>
public sealed class ScriptFixes
{
    public static readonly Uri Source = new("https://raw.githubusercontent.com/jsm174/vpx-standalone-scripts/master/hashes.json");
    public const string FileName = "script-fixes.json";
    private const int MostBytes = 16 * 1024 * 1024;

    private readonly Dictionary<string, ScriptFix> _byScript;

    private ScriptFixes(Dictionary<string, ScriptFix> byScript) => _byScript = byScript;

    public static ScriptFixes Empty { get; } = new([]);

    public int Count => _byScript.Count;

    public static async Task<ScriptFixes> LoadAsync(Stream json, CancellationToken cancel = default)
    {
        using var document = await JsonDocument.ParseAsync(json, cancellationToken: cancel).ConfigureAwait(false);
        var fixes = new Dictionary<string, ScriptFix>(StringComparer.OrdinalIgnoreCase);
        if (document.RootElement.ValueKind == JsonValueKind.Array)
        {
            foreach (var entry in document.RootElement.EnumerateArray())
            {
                if (Text(entry, "sha256") is { Length: 64 } script && entry.TryGetProperty("patched", out var patched)
                    && Text(patched, "sha256") is { Length: 64 } sha && Uri.TryCreate(Text(patched, "url"), UriKind.Absolute, out var source)
                    && source.Scheme == Uri.UriSchemeHttps && source.Host.Equals(Source.Host, StringComparison.OrdinalIgnoreCase))
                {
                    fixes.TryAdd(script, new ScriptFix(source, sha));
                }
            }
        }

        return new ScriptFixes(fixes);
    }

    /// <summary>The fix for a table, or null when none is listed or a script beside the table is used already.</summary>
    public ScriptFix? For(LocalTable table) =>
        _byScript.Count > 0 && TableScript.Beside(table.TablePath) is null && VpxFile.ScriptChecksum(table.TablePath) is { } script
            ? _byScript.GetValueOrDefault(script)
            : null;

    /// <summary>
    /// Downloads a corrected script and puts it beside its table. The table's own file is not changed. Throws
    /// <see cref="InvalidOperationException"/>, with words for the player, when that does not work out.
    /// </summary>
    public static async Task InstallAsync(HttpClient http, string tablePath, ScriptFix fix, CancellationToken cancel = default)
    {
        byte[] script;
        try
        {
            using var answer = await http.GetAsync(fix.Source, HttpCompletionOption.ResponseHeadersRead, cancel).ConfigureAwait(false);
            answer.EnsureSuccessStatusCode();
            if (answer.Content.Headers.ContentLength > MostBytes)
            {
                throw new InvalidOperationException("The corrected script is not what the list says it is, so it was not used.");
            }

            script = await answer.Content.ReadAsByteArrayAsync(cancel).ConfigureAwait(false);
        }
        catch (Exception error) when (error is HttpRequestException or IOException or TaskCanceledException && !cancel.IsCancellationRequested)
        {
            throw new InvalidOperationException("The corrected script could not be downloaded. Try again later.");
        }

        // The list goes by files with the line ends of Windows, and they can be sent with others.
        if (!IsListed(script))
        {
            script = Encoding.Latin1.GetBytes(Encoding.Latin1.GetString(script).Replace("\r\n", "\n", StringComparison.Ordinal).Replace("\n", "\r\n", StringComparison.Ordinal));
        }

        if (!IsListed(script))
        {
            throw new InvalidOperationException("The corrected script is not what the list says it is, so it was not used.");
        }

        if (TableScript.Beside(tablePath) is not null || VpxFile.ReadScript(tablePath) is not { } own)
        {
            throw new InvalidOperationException("There is a script beside the table already, so nothing was changed.");
        }

        TableScript.Write(Path.ChangeExtension(tablePath, ".vbs"), script, Encoding.Latin1.GetBytes(own));

        bool IsListed(byte[] bytes) => TableScript.Checksum(bytes).Equals(fix.Sha256, StringComparison.OrdinalIgnoreCase);
    }

    private static string? Text(JsonElement from, string name) =>
        from.ValueKind == JsonValueKind.Object && from.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
}
