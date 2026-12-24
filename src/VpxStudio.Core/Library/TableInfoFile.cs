using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using VpxStudio.Core.Catalog;

namespace VpxStudio.Core.Library;

/// <summary>When a table was last played, for how long in all, and how many times. Each is null when nothing says.</summary>
public sealed record TableStats(DateTimeOffset? LastPlayed, TimeSpan? PlayTime, int? Plays)
{
    public static TableStats None { get; } = new(null, null, null);
}

/// <summary>
/// A table's information file: a small JSON file beside the table that frontends share. Visual Pinball itself
/// keeps a "VPX" section in it up to date (plays, last run, time played) whenever the file exists, whoever
/// started the table, but never creates the file. The "User" section is the frontend's; this app records the
/// plays it starts there. Everything else in the file is left exactly as it was found.
/// </summary>
public static class TableInfoFile
{
    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true };

    /// <summary>The information file of a table: the one named after the table file, else the one named after its folder.</summary>
    public static string PathFor(string tablePath)
    {
        var folder = Path.GetDirectoryName(tablePath)!;
        var own = Path.Combine(folder, Path.GetFileNameWithoutExtension(tablePath) + ".info");
        var shared = Path.Combine(folder, Path.GetFileName(folder) + ".info");
        return File.Exists(own) || !File.Exists(shared) ? own : shared;
    }

    /// <summary>
    /// What is known about the table's plays, from its information file and from the stamp Visual Pinball leaves
    /// in the table's cache folder each time it is played.
    /// </summary>
    public static TableStats ReadStats(string tablePath)
    {
        DateTimeOffset? last = null;
        long seconds = 0;
        long plays = 0;
        try
        {
            if (Load(PathFor(tablePath)) is { } info)
            {
                foreach (var (section, count) in new[] { ("VPX", "RunCount"), ("User", "StartCount") })
                {
                    if (info[section] is not JsonObject values)
                    {
                        continue;
                    }

                    if (Text(values, "LastRun") is { } run
                        && DateTimeOffset.TryParse(run, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var when)
                        && (last is null || when > last))
                    {
                        last = when;
                    }

                    seconds = Math.Max(seconds, Number(values, "RunTime"));
                    plays = Math.Max(plays, Number(values, count));
                }
            }

            // "1797350098": the moment of the last play, in seconds since 1970.
            var stamp = Path.Combine(Path.GetDirectoryName(tablePath)!, "cache", Path.GetFileNameWithoutExtension(tablePath), "last_played");
            if (File.Exists(stamp)
                && long.TryParse(File.ReadAllText(stamp).Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var unix)
                && unix is > 0 and < 32_503_680_000
                && DateTimeOffset.FromUnixTimeSeconds(unix) is var stamped && (last is null || stamped > last))
            {
                last = stamped;
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
        }

        return new TableStats(last, seconds > 0 ? TimeSpan.FromSeconds(seconds) : null, plays > 0 ? (int)Math.Min(plays, int.MaxValue) : null);
    }

    /// <summary>
    /// The game the table's information file says it is, by the table list's id for it, or null when the file
    /// does not say. The app writes it when it installs a table, so it is what the user chose, whatever the
    /// table's own file happens to be called.
    /// </summary>
    public static string? ReadGameId(string tablePath)
    {
        try
        {
            return Load(PathFor(tablePath)) is { } info && info["Info"] is JsonObject about && Text(about, "VPSId") is { Length: > 0 } id ? id : null;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>
    /// Makes the table's information file if it has none, with what the list says about the game. From then on
    /// Visual Pinball records every play of the table in it. An existing file is never replaced.
    /// </summary>
    public static bool EnsureExists(string tablePath, CatalogGame? game)
    {
        var path = PathFor(tablePath);
        try
        {
            if (File.Exists(path) || !File.Exists(tablePath))
            {
                return false;
            }

            var info = new JsonObject { ["Title"] = game?.Name ?? Path.GetFileNameWithoutExtension(tablePath) };
            if (game is not null)
            {
                if (game.Manufacturer.Length > 0)
                {
                    info["Manufacturer"] = game.Manufacturer;
                }

                if (game.Year > 0)
                {
                    info["Year"] = game.Year;
                }

                info["VPSId"] = game.Id;
                if (game.IpdbUrl is { } ipdb && ipdb.LastIndexOf("id=", StringComparison.OrdinalIgnoreCase) is >= 0 and var at
                    && new string(ipdb[(at + 3)..].TakeWhile(char.IsAsciiDigit).ToArray()) is { Length: > 0 } number)
                {
                    info["IPDBId"] = number;
                }
            }

            Save(path, new JsonObject { ["Info"] = info, ["User"] = new JsonObject(), ["VPX"] = new JsonObject() });
            return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>
    /// Notes a play this app started in the file's "User" section. A file that cannot be read as an information
    /// file is left untouched, as Visual Pinball leaves it.
    /// </summary>
    public static void RecordPlay(string tablePath, DateTimeOffset started, TimeSpan duration)
    {
        var path = PathFor(tablePath);
        try
        {
            if (Load(path) is not { } info)
            {
                return;
            }

            if (info["User"] is not JsonObject user)
            {
                info["User"] = user = new JsonObject();
            }

            user["LastRun"] = started.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture);
            user["StartCount"] = Number(user, "StartCount") + 1;
            // Counted in whole seconds, the shortest play as one.
            user["RunTime"] = Number(user, "RunTime") + Math.Max(1, (long)Math.Round(duration.TotalSeconds));
            Save(path, info);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
        }
    }

    private static JsonObject? Load(string path)
    {
        if (!File.Exists(path))
        {
            return null;
        }

        try
        {
            var text = File.ReadAllText(path);
            return text.Trim().Length == 0
                ? new JsonObject()
                : JsonNode.Parse(text, documentOptions: new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true }) as JsonObject;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>Written beside the file and renamed, so a failed write never costs the file.</summary>
    private static void Save(string path, JsonObject info)
    {
        var part = path + ".part";
        File.WriteAllText(part, info.ToJsonString(Indented));
        File.Move(part, path, overwrite: true);
    }

    private static string? Text(JsonObject values, string name) =>
        values[name] is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;

    private static long Number(JsonObject values, string name) =>
        values[name] is JsonValue value && value.TryGetValue<double>(out var number) && number is >= 0 and < 1e15 ? (long)number : 0;
}
