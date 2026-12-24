using System.Text.Json;
using VpxStudio.Core.Install;

namespace VpxStudio.Core.Downloads;

/// <summary>
/// A file the user was sent to their browser to fetch and that has not been installed yet. It is kept on disk,
/// so that closing the app in between loses nothing: the next start picks the wait up where it stopped.
/// </summary>
public sealed class PendingRecord
{
    /// <summary>The game the file is for, by the table list's id.</summary>
    public string GameId { get; set; } = "";

    /// <summary>The page the file is offered on.</summary>
    public string Page { get; set; } = "";

    public InstallKind Kind { get; set; }

    /// <summary>For a ROM: its name.</summary>
    public string? RomName { get; set; }

    public DateTimeOffset Started { get; set; }

    /// <summary>The names of the files that were in the Downloads folder already. Only a file that is not among them can be the one.</summary>
    public List<string> Seen { get; set; } = [];

    /// <summary>The names of files the user said were not the one.</summary>
    public List<string> Rejected { get; set; } = [];
}

/// <summary>What is remembered between runs about downloads the browser fetches.</summary>
public sealed class PendingState
{
    /// <summary>The files still waited for.</summary>
    public List<PendingRecord> Waits { get; set; } = [];

    /// <summary>Files in the Downloads folder the user said to leave alone, as "name|size".</summary>
    public List<string> Dismissed { get; set; } = [];
}

public static class PendingStore
{
    /// <summary>A wait older than this is given up on: the user has long moved on.</summary>
    public static readonly TimeSpan Patience = TimeSpan.FromDays(7);

    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    /// <summary>Reads what is still worth keeping. A missing or unreadable file gives nothing.</summary>
    public static PendingState Load(string path, DateTimeOffset now)
    {
        try
        {
            if (File.Exists(path) && JsonSerializer.Deserialize<PendingState>(File.ReadAllText(path), Options) is { } state)
            {
                state.Dismissed = (state.Dismissed ?? []).Where(entry => !string.IsNullOrEmpty(entry)).TakeLast(2000).ToList();
                state.Waits = (state.Waits ?? [])
                    .Where(record => record is not null && record.GameId.Length > 0 && now - record.Started < Patience
                        && Uri.TryCreate(record.Page, UriKind.Absolute, out var page) && (page.Scheme == Uri.UriSchemeHttps || page.Scheme == Uri.UriSchemeHttp))
                    .Select(record =>
                    {
                        record.Seen ??= [];
                        record.Rejected ??= [];
                        return record;
                    })
                    .ToList();
                return state;
            }
        }
        catch (Exception error) when (error is JsonException or IOException or UnauthorizedAccessException)
        {
        }

        return new PendingState();
    }

    public static void Save(string path, PendingState state)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
            if (state.Waits.Count == 0 && state.Dismissed.Count == 0)
            {
                File.Delete(path);
                return;
            }

            var part = path + ".part";
            File.WriteAllText(part, JsonSerializer.Serialize(state, Options));
            File.Move(part, path, overwrite: true);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // Everything still works for this run; only the memory of it across a restart is lost.
        }
    }
}
