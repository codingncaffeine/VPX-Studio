namespace VpxStudio.Core.Play;

/// <summary>A score to beat.</summary>
/// <param name="Place">Its place on the machine's own list, or null when it is only the player's own best.</param>
/// <param name="Initials">Who made it, or null when that is not known.</param>
/// <param name="Goal">The name of the goal it stands for, or null when someone made it.</param>
public sealed record ScoreToBeat(long Score, int? Place, string? Initials, bool IsOwnBest, string? Goal = null)
{
    /// <summary>Whose online score it is. The place is one on the online board then. Null for a score on this computer.</summary>
    public OnlineRival? Online { get; init; }
}

/// <summary>Another player online.</summary>
public sealed record OnlineRival(int? Avatar, bool IsFriend);

/// <summary>How a game stands against the score that comes next.</summary>
/// <param name="Progress">The way from the score before it, from 0 to 1.</param>
public sealed record ChaseNews(ScoreToBeat Target, long Score, double Progress, int Game)
{
    public bool IsBeaten => Score > Target.Score;

    /// <summary>How close the game is, in steps: 1 from halfway, 2 from three quarters of the way, 3 when it is almost there. Each step is told once.</summary>
    public int Step => ScoreChase.StepOf(Progress);
}

/// <summary>
/// Tells when a game comes close to one of the scores that can be beaten on a machine, and when it goes past it. The
/// scores are the ones from before the game, from the player's own best up.
/// </summary>
public sealed class ScoreChase
{
    /// <summary>
    /// How much of the way to the next score has to be behind the player before there is anything to say, and before
    /// there is something to say again: a chase is told about a few times as it gets closer, not once.
    /// </summary>
    private static readonly double[] Steps = [0.5, 0.75, 0.9];

    internal static int StepOf(double progress) => Steps.Count(step => progress >= step);

    private readonly List<ListedScore> _list;
    private readonly IReadOnlyList<ScoreToBeat> _goals;
    private List<ScoreToBeat> _targets;
    private IReadOnlyList<ScoreToBeat> _rivals = [];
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

        targets = [.. targets.Concat(_goals.Where(goal => !(goal.Score < _ownBest))).DistinctBy(target => target.Score)];

        // An online score next to one on this computer would only say the same thing again. A friend is the better news,
        // and any player is better than a factory score, but the player's own best and a goal stay.
        foreach (var rival in _rivals.OrderByDescending(rival => rival.Online!.IsFriend))
        {
            var near = targets.Where(target => Math.Abs(target.Score - rival.Score) <= rival.Score / 100).ToList();
            var stays = near.Where(target => target.IsOwnBest || target.Goal is not null || target.Online is not null).ToList();
            if (rival.Online!.IsFriend ? stays.All(target => target.Score != rival.Score) : stays.Count == 0)
            {
                targets.RemoveAll(target => near.Contains(target) && !stays.Contains(target));
                targets.Add(rival);
            }
        }

        // What the player has beaten before is no news in another game: only their own best is left to beat, and what is above it.
        return [.. targets.Where(target => !(target.Score < _ownBest)).OrderBy(target => target.Score)];
    }

    /// <summary>Adds online scores to beat. They can come in when a game is already on, and what is behind it then is not news.</summary>
    public void Add(IReadOnlyList<ScoreToBeat> rivals)
    {
        _rivals = rivals;
        _targets = Targets();
        _beaten = _targets.Count(target => target.Score < _last);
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
            _rivals = _rivals.Where(rival => rival.Score >= _last).ToList();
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
        return progress >= Steps[0] ? new ChaseNews(_targets[beaten], score, progress, _game) : null;
    }
}
