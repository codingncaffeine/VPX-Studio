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
    IReadOnlyDictionary<string, long> Counted)
{
    /// <summary>The place the player's score would take on the list the machine had before the game, 1 being the top. Null when it takes none.</summary>
    public int? Place { get; init; }

    public string? Maker { get; init; }
    public int? Year { get; init; }
}

/// <summary>Keeps every play in a file, one line for each. It touches the disk: call it from a worker.</summary>
public sealed class PlayLog(string path)
{
    private readonly LineFile<PlayRecord> _file = new(path, play => play is { Table: not null, Scores: not null, Counted: not null });

    public IReadOnlyList<PlayRecord> Read() => _file.Read();

    public void Add(PlayRecord play) => _file.Add([play]);

    /// <summary>The player's best score so far on a table, wherever its file is now. Null when there is none.</summary>
    public static long? BestOf(IEnumerable<PlayRecord> plays, string table, string? fileId) => plays
        .Where(play => play.Table == table || (fileId is not null && play.FileId == fileId))
        .Where(play => play.Scores is [> 0])
        .Max(play => (long?)play.Scores[0]);
}
