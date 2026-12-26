using System.Text;
using System.Text.Json;

namespace VpxStudio.Core.Play;

/// <summary>One time a table was played, as it is kept.</summary>
public sealed record PlayRecord(
    string Table,
    string? GameId,
    string? FileId,
    string Rom,
    DateTimeOffset Started,
    int Seconds,
    IReadOnlyList<long> Scores,
    int? Games,
    bool? Finished,
    int? Balls,
    IReadOnlyDictionary<string, long> Counted);

/// <summary>Keeps every play in a file, one line for each. It touches the disk: call it from a worker.</summary>
public sealed class PlayLog(string path)
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);
    private readonly Lock _gate = new();

    public IReadOnlyList<PlayRecord> Read()
    {
        lock (_gate)
        {
            if (!File.Exists(path))
            {
                return [];
            }

            var plays = new List<PlayRecord>();
            foreach (var line in File.ReadLines(path))
            {
                try
                {
                    if (JsonSerializer.Deserialize<PlayRecord>(line, Options) is { Table: not null, Scores: not null, Counted: not null } play)
                    {
                        plays.Add(play);
                    }
                }
                catch (JsonException)
                {
                    // A line that was cut off costs that one play, not the others.
                }
            }

            return plays;
        }
    }

    public void Add(PlayRecord play)
    {
        lock (_gate)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
            using var file = new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.Read);
            var line = JsonSerializer.Serialize(play, Options) + "\n";
            if (file.Length > 0)
            {
                // The line before may have been cut off.
                file.Seek(-1, SeekOrigin.End);
                if (file.ReadByte() != '\n')
                {
                    line = "\n" + line;
                }
            }

            file.Seek(0, SeekOrigin.End);
            file.Write(Encoding.UTF8.GetBytes(line));
        }
    }

    /// <summary>The player's best score so far on a table, wherever its file is now. Null when there is none.</summary>
    public static long? BestOf(IEnumerable<PlayRecord> plays, string table, string? fileId) => plays
        .Where(play => play.Table == table || (fileId is not null && play.FileId == fileId))
        .Where(play => play.Scores is [> 0])
        .Max(play => (long?)play.Scores[0]);
}
