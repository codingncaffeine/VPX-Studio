namespace VpxStudio.Core.Play;

/// <summary>One of the player's own scores on a table.</summary>
public sealed record HighScore(long Score, DateTimeOffset At);

/// <summary>
/// The player's own high score list of a table. It is made from the games that were played, so it starts empty, and it is
/// there for machines that keep no list themselves.
/// </summary>
public static class HighScores
{
    /// <summary>The scores on a table, wherever its file is now, the best one first. Of two equal ones the older is first.</summary>
    public static IReadOnlyList<HighScore> Of(IEnumerable<PlayRecord> plays, string table, string? fileId) => plays
        .Where(play => play.Table == table || (fileId is not null && play.FileId == fileId))
        .SelectMany(play => play.OwnScores.Select(score => new HighScore(score, play.Started)))
        .OrderByDescending(score => score.Score)
        .ThenBy(score => score.At)
        .ToList();
}

/// <summary>
/// Notes the scores of the games before the last one, while a table is being played. A machine only keeps the last game's
/// score, and an earlier one can be the better one.
/// </summary>
public sealed class EarlierGames
{
    private readonly List<long> _scores = [];
    private long _now;
    private bool? _finished;

    public IReadOnlyList<long> Scores => _scores;

    /// <summary>How many games have ended, with the ones that were left early.</summary>
    public int Ended { get; private set; }

    /// <summary>True when the last of the scores is from the last game that ended.</summary>
    public bool HasLastEnded { get; private set; }

    /// <summary>
    /// Takes what is known of the game that is on. A score that goes down belongs to the next game, and the one before it is
    /// noted unless that game was left before its end.
    /// </summary>
    /// <param name="isOver">True when the machine says that no game is on.</param>
    public void See(int? players, PlayResult? live, bool isOver = false)
    {
        if (players > 1 || live is { Players: > 1 })
        {
            // More than one is playing, so the scores can be anyone's.
            _now = 0;
            return;
        }

        var score = live?.OwnScore ?? 0;
        if (score < _now)
        {
            Ended++;
            HasLastEnded = _finished != false || isOver;
            if (HasLastEnded)
            {
                _scores.Add(_now);
            }
        }

        (_now, _finished) = (score, live?.Finished);
    }
}
