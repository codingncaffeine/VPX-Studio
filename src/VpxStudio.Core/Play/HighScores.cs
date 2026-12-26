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

    public IReadOnlyList<long> Scores => _scores;

    /// <summary>Takes what is known of the game that is on. A score that goes down belongs to the next game.</summary>
    public void See(int? players, PlayResult? live)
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
            _scores.Add(_now);
        }

        _now = score;
    }
}
