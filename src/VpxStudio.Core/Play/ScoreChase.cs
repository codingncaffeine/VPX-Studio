namespace VpxStudio.Core.Play;

/// <summary>A score to beat.</summary>
/// <param name="Place">Its place on the machine's own list, or null when it is only the player's own best.</param>
/// <param name="Initials">Who made it, or null when that is not known.</param>
/// <param name="Goal">The name of the goal it stands for, or null when someone made it.</param>
public sealed record ScoreToBeat(long Score, int? Place, string? Initials, bool IsOwnBest, string? Goal = null);

/// <summary>How a game stands against the score that comes next.</summary>
/// <param name="Progress">The way from the score before it, from 0 to 1.</param>
public sealed record ChaseNews(ScoreToBeat Target, long Score, double Progress, int Game)
{
    public bool IsBeaten => Score > Target.Score;
}

/// <summary>
/// Tells when a game comes close to one of the scores that can be beaten on a machine, and when it goes past it. The
/// scores are the ones from before the game.
/// </summary>
public sealed class ScoreChase
{
    /// <summary>How much of the way to the next score has to be behind the player before there is anything to say.</summary>
    private const double Close = 0.75;

    private readonly List<ListedScore> _list;
    private readonly IReadOnlyList<ScoreToBeat> _goals;
    private List<ScoreToBeat> _targets;
    private long? _ownBest;
    private long _last;
    private int _beaten;
    private int _game;
    private bool? _finished;

    /// <param name="goals">Achievements of the machine, some of them for a score.</param>
    public ScoreChase(IReadOnlyList<ListedScore> list, long? ownBest, IReadOnlyList<Achievement>? goals = null)
    {
        // A goal is reached by the score itself, and one point less has to be beaten for that.
        _goals = (goals ?? []).Where(goal => goal.Goal?.Score > ownBest || (goal.Goal?.Score is not null && ownBest is null))
            .Select(goal => new ScoreToBeat(goal.Target - 1, null, null, false, goal.Name)).ToList();
        _list = [.. list];
        _ownBest = ownBest;
        _targets = Targets();
    }

    private List<ScoreToBeat> Targets()
    {
        // A score that is on the list more than once is beaten once. The player's own best is often on it.
        var targets = _list.Select((place, index) => new ScoreToBeat(place.Score, index + 1, place.Initials, place.Score == _ownBest)).DistinctBy(target => target.Score).ToList();
        if (_ownBest is > 0 and var best && !targets.Any(target => target.IsOwnBest))
        {
            targets.Add(new ScoreToBeat(best, null, null, true));
        }

        return [.. targets.Concat(_goals.Where(goal => !(goal.Score < _ownBest))).DistinctBy(target => target.Score).OrderBy(target => target.Score)];
    }

    /// <summary>Another game begins, and the score of the last one is one to beat now if that game was finished.</summary>
    private void StartOver(bool isFinished)
    {
        if (_last > 0)
        {
            _game++;
        }

        if (_last > 0 && isFinished)
        {
            _ownBest = Math.Max(_ownBest ?? 0, _last);
            if (PlayResult.PlaceOn(_list.Select(place => place.Score).ToList(), _last) is { } place)
            {
                _list.Insert(place - 1, new ListedScore(_last, null));
                _list.RemoveAt(_list.Count - 1);
            }

            _targets = Targets();
        }

        (_last, _beaten) = (0, 0);
    }

    /// <summary>What there is to say about a game with this score. Null between games, and while the next score is far away.</summary>
    /// <param name="finished">True when the game is over, false while it is on, and null when that can't be told.</param>
    public ChaseNews? See(long? now, bool? finished = null)
    {
        if (now is not > 0 || now < _last)
        {
            StartOver(_finished != false || finished == true);
        }

        if (now is not > 0)
        {
            return null;
        }

        _finished = finished;
        var score = _last = now.Value;
        var beaten = _targets.Count(target => target.Score < score);
        if (beaten > _beaten)
        {
            _beaten = beaten;
            return new ChaseNews(_targets[beaten - 1], score, 1, _game);
        }

        if (beaten == _targets.Count)
        {
            return null;
        }

        var from = beaten == 0 ? 0 : _targets[beaten - 1].Score;
        var progress = (double)(score - from) / (_targets[beaten].Score - from);
        return progress >= Close ? new ChaseNews(_targets[beaten], score, progress, _game) : null;
    }
}
