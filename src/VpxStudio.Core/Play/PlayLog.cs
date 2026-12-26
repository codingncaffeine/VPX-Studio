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

    /// <summary>The scores of the finished games for one player before the last one, when the table was followed while it was played.</summary>
    public IReadOnlyList<long>? Earlier { get; init; }

    /// <summary>Every score that is known to be the player's own and from a game that was played to its end by the maker's rules, in the order they were made.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public IEnumerable<long> OwnScores => ChangedRules ? [] : (Earlier ?? []).Concat(Scores is [var last] && Finished != false ? [last] : []).Where(score => score > 0);

    /// <summary>True when the machine's rules were not the maker's. Such a play counts toward no achievement, and its scores are not on the player's list.</summary>
    public bool ChangedRules { get; init; }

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
    public static long? BestOf(IEnumerable<PlayRecord> plays, string table, string? fileId) => HighScores.Of(plays, table, fileId).FirstOrDefault()?.Score;
}
