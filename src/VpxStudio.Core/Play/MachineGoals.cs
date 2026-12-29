using System.Text.Json;
using System.Text.RegularExpressions;
using VpxStudio.Core.Firmware;
using VpxStudio.Core.Library;

namespace VpxStudio.Core.Play;

/// <summary>What has to happen in one game. A goal for a score has nothing else. The others can be told in more than one way, and the first that gets there counts.</summary>
/// <param name="Counters">Labels of the machine's own counters, which are added up.</param>
/// <param name="Switches">Switches on the table, by number. Every time one of them closes counts.</param>
/// <param name="Pictures">What the machine shows on its display, as the sums the plugin makes. Each time one of them comes up counts.</param>
/// <param name="Score">A score to reach in a game that is played to its end.</param>
public sealed record Goal(IReadOnlyList<string> Counters, IReadOnlyList<int> Switches, IReadOnlyList<ulong> Pictures, long? Score)
{
    /// <summary>Switches that all have to close, each of them as often as the target says. Hitting one of them again does not stand in for another.</summary>
    public IReadOnlyList<int> Each { get; init; } = [];

    /// <summary>True when only the plugin can tell that it was reached: the machine keeps no count that could be read afterward.</summary>
    public bool NeedsLive => Counters.Count == 0 && Score is null;
}

/// <summary>The achievements that were written for certain machines.</summary>
public static class MachineGoals
{
    private sealed record GoalSet(string Key, IReadOnlyList<string> Roms, IReadOnlyList<GoalText> Goals);

    private sealed record GoalText(string Id, string Name, string Text, AchievementTier Tier, string Symbol, long Target = 1)
    {
        public IReadOnlyList<string>? Counters { get; init; }
        public IReadOnlyList<int>? Switches { get; init; }
        public IReadOnlyList<int>? Each { get; init; }
        public IReadOnlyList<string>? Pictures { get; init; }
        public long? Score { get; init; }
    }

    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web) { Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter(JsonNamingPolicy.CamelCase) } };

    private static readonly Lazy<IReadOnlyList<(IReadOnlyList<string> Roms, IReadOnlyList<Achievement> Goals)>> Sets = new(() =>
    {
        using var file = typeof(MachineGoals).Assembly.GetManifestResourceStream("Goals.json")!;
        return Read(file);
    });

    internal static IReadOnlyList<(IReadOnlyList<string> Roms, IReadOnlyList<Achievement> Goals)> All => Sets.Value;

    internal static IReadOnlyList<(IReadOnlyList<string> Roms, IReadOnlyList<Achievement> Goals)> Read(Stream file) =>
        JsonSerializer.Deserialize<List<GoalSet>>(file, Options)!.Select(set => (set.Roms, (IReadOnlyList<Achievement>)set.Goals.Select(goal => new Achievement(
            $"{set.Key}:{goal.Id}", goal.Name, goal.Text, goal.Tier, Measure.Goal, goal.Score ?? goal.Target, goal.Symbol)
        {
            Goal = new Goal(goal.Counters ?? [], goal.Switches ?? [], (goal.Pictures ?? []).Select(sum => Convert.ToUInt64(sum, 16)).ToList(), goal.Score) { Each = goal.Each ?? [] },
        }).ToList())).ToList();

    /// <summary>The goals for a ROM's machine. Every version of its ROM has the same ones, but for a few early ones that count too little.</summary>
    public static IReadOnlyList<Achievement> Of(string? rom) => rom is null ? [] : All.FirstOrDefault(set => set.Roms.Any(name => IsIt(name, rom)) && !set.Roms.Any(name => name[0] == '!' && IsIt(name[1..], rom))).Goals ?? [];

    /// <summary>The goals of a table that its own ROM can count. It may read the ROM archive: call it from a worker.</summary>
    public static IReadOnlyList<Achievement> For(string? program, LocalTable table, string? rom) =>
        Of(rom) is { Count: > 0 } goals && CountedBy(MemoryMap.For(program, table, rom!), goals) is { Count: > 0 } counted ? counted : OfOwn(table);

    /// <summary>The goals of a table that keeps its scores itself. They are listed under its name, after "own:".</summary>
    public static IReadOnlyList<Achievement> OfOwn(LocalTable table) => table.ScoreName is { } name ? Of("own:" + name) : [];

    /// <summary>Leaves out goals that only counters tell of when this version of the machine has none of them.</summary>
    internal static IReadOnlyList<Achievement> CountedBy(MemoryMap? map, IReadOnlyList<Achievement> goals)
    {
        if (map is null)
        {
            return goals;
        }

        var labels = map.Play.Counters.Select(counter => counter.Label).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return goals.Where(one => one.Goal is not { Counters.Count: > 0, Switches.Count: 0, Each.Count: 0, Pictures.Count: 0 } goal || goal.Counters.Any(labels.Contains)).ToList();
    }

    private static bool IsIt(string name, string rom) => name.EndsWith('*')
        ? rom.StartsWith(name[..^1], StringComparison.OrdinalIgnoreCase)
        : rom.Equals(name, StringComparison.OrdinalIgnoreCase);
}

/// <summary>
/// Follows the goals of a machine from game to game while it is being played. Everything is counted from the start of each
/// game, and only in games for one player, because in others it can't be told whose shot it was.
/// </summary>
public sealed partial class GoalWatch(IReadOnlyList<Achievement> goals)
{
    private MachineReading? _last;
    private MachineReading? _start;
    private MachineReading? _end;
    private MachineReading? _zero;
    private Dictionary<string, long> _from = [];
    private long _score;

    /// <summary>Gives the goals that are reached in the game that is on, or in the one that has just ended.</summary>
    /// <param name="live">What is known of the game, or null while none has been played.</param>
    public IReadOnlyList<Achievement> See(MachineReading now, PlayResult? live)
    {
        var last = _last;
        _last = now;
        if (goals.Count == 0 || live is null)
        {
            // Some machines only show that a game is on by its first points, and the shot that scored them belongs to it.
            _zero = now.GameOver != true && now.Scores is { Count: > 0 } shown && shown.All(one => one == 0) ? _zero ?? now : null;
            return [];
        }

        var score = now.Scores is { Count: > 0 } scores ? scores[0] : 0;
        if (now.GameOver == true)
        {
            // What the machine shows while it waits for the next game is not part of this one.
            _end ??= now;
        }
        else if (_start is null || _end is not null || score < _score || GamesOf(now) > GamesOf(last))
        {
            (_start, _end) = (last ?? now, null);
            _start = _start with { Switches = (_zero ?? _start).Switches };
            _zero = null;
            _from = new Dictionary<string, long>(_start.Counters, StringComparer.Ordinal);
        }

        // A counter that starts over in each game may still show the game before when this one begins.
        foreach (var key in now.PerGame.Where(key => now.Counters.GetValueOrDefault(key) < _from.GetValueOrDefault(key)))
        {
            _from[key] = now.Counters.GetValueOrDefault(key);
        }

        _score = score;
        if (_start is not { } start || now.Players > 1 || live.Players > 1)
        {
            return [];
        }

        return goals.Where(goal => goal.Goal is { } what && Reached(what) >= goal.Target).ToList();

        long Reached(Goal goal)
        {
            if (goal.Score is not null)
            {
                return now.GameOver == true && live.CanBeHighScore ? live.OwnScore ?? 0 : 0;
            }

            // Many machines add to their counters only once the last ball is in play, or when the game is over. What is seen on
            // the table or the display comes sooner. It is the same thing seen twice, so the ways are not added up.
            var until = _end ?? now;
            return new[]
            {
                CountedSince(goal, now),
                goal.Switches.Sum(Closed),
                goal.Each.Count == 0 ? 0 : goal.Each.Min(Closed),
                goal.Pictures.Sum(picture => Math.Max(0, until.Pictures.GetValueOrDefault(picture) - start.Pictures.GetValueOrDefault(picture))),
            }.Max();

            int Closed(int number) => Math.Max(0, until.Switches.GetValueOrDefault(number) - start.Switches.GetValueOrDefault(number));
        }
    }

    /// <summary>What can be told from the machine's files alone, or from a table's last game once it is closed.</summary>
    public static IReadOnlyList<Achievement> Told(IReadOnlyList<Achievement> goals, PlayResult? result, IReadOnlyList<long> earlier)
    {
        if (result is null || result.Players > 1)
        {
            return [];
        }

        // Some machines keep no scores, but count their games by how many played.
        var alone = !result.Counted.Keys.Any(key => SeveralPlayers().IsMatch(key));
        var best = earlier.Append(result.CanBeHighScore ? result.OwnScore ?? 0 : 0).Max();
        return goals.Where(one => one.Goal is { } goal && (goal.Score is { } score
            ? best >= score
            : goal.Counters.Count > 0 && alone && result.Counted.Where(count => Is(goal, count.Key) && (result.Games == 1 || result.LastGame.Contains(count.Key))).Sum(count => count.Value) >= one.Target)).ToList();
    }

    [GeneratedRegex(@"\b(two|three|four|[2-6])[- ]players? games|\bgames [2-6] players?", RegexOptions.IgnoreCase)]
    private static partial Regex SeveralPlayers();

    private long CountedSince(Goal goal, MachineReading now) => goal.Counters.Count == 0 ? 0
        : now.Counters.Where(count => Is(goal, count.Key)).Sum(count => _from.TryGetValue(count.Key, out var old) ? Math.Max(0, count.Value - old) : 0);

    private static bool Is(Goal goal, string key) => goal.Counters.Contains(key[(key.IndexOf('/', StringComparison.Ordinal) + 1)..], StringComparer.OrdinalIgnoreCase);

    private static long GamesOf(MachineReading? reading) => reading?.Counters.FirstOrDefault(count => count.Key.EndsWith("/games started", StringComparison.OrdinalIgnoreCase)).Value ?? long.MaxValue;
}
