using VpxStudio.Core.Catalog;
using VpxStudio.Core.Firmware;
using VpxStudio.Core.Library;

namespace VpxStudio.Core.Play;

/// <summary>A play that is over, the best score from before it, and what it unlocked.</summary>
/// <param name="Result">What the machine tells about it. Null when it tells nothing and only the time is known.</param>
public sealed record FinishedPlay(PlayResult? Result, string Rom, long? BestBefore, IReadOnlyList<Achievement> Unlocked)
{
    public bool IsBest => RuleChanges.Count == 0 && Result is { CanBeHighScore: true, OwnScore: > 0 and var score } && !(score <= BestBefore) && !(score <= BestEarlier);

    /// <summary>The scores of the finished games before the last one, as far as they are known.</summary>
    public IReadOnlyList<long> Earlier { get; init; } = [];

    /// <summary>The best of them.</summary>
    public long? BestEarlier => Earlier.Count > 0 ? Earlier.Max() : null;

    /// <summary>The place of the last game's score on the player's own list, 1 being the top. Null without a score, and for a game that was left before its end or had other rules.</summary>
    public int? Rank { get; init; }

    /// <summary>The rules that were not the maker's, which is why the play counts toward no achievement and its scores are not on the player's list.</summary>
    public IReadOnlyList<RuleChange> RuleChanges { get; init; } = [];
}

/// <summary>
/// Follows one play of a table. The emulator writes the machine's memory when a table is closed, so what happened
/// is the difference between the files from before and after. The files are only read.
/// </summary>
public sealed class PlaySession
{
    /// <summary>How long a table that tells nothing has to be open to count as played.</summary>
    private static readonly TimeSpan Played = TimeSpan.FromMinutes(1);

    private readonly string _program;
    private readonly LocalTable _table;
    private readonly DateTimeOffset _started;
    private readonly Dictionary<string, byte[]> _before;
    private readonly List<Achievement> _unlocked = [];
    private readonly IReadOnlyList<ListedScore>? _ownBefore;
    private string? _rom;
    private bool _isSilent;
    private readonly Func<string?, IReadOnlyList<Achievement>> _goalsOf;
    private IReadOnlyList<Achievement> _goals = [];
    private GoalWatch _watch = new([]);
    private MachineReading? _saved;
    private IReadOnlyList<ListedScore>? _list;
    private LiveGame _live;
    private readonly EarlierGames _earlier = new();
    private PlayResult? _lastLive;
    private ScoreChase? _chase;
    private (IReadOnlyList<PlayRecord> Plays, List<Unlock> Unlocks)? _history;

    private PlaySession(string program, LocalTable table, DateTimeOffset started, Dictionary<string, byte[]> before, Func<string?, IReadOnlyList<Achievement>> goalsOf)
    {
        _goalsOf = goalsOf;
        _program = program;
        _table = table;
        _started = started;
        _before = before;
        _ownBefore = OwnScores.Read(table);
        Follow(table.RequiredRom);
    }

    /// <summary>Goes by a ROM's machine from now on.</summary>
    [System.Diagnostics.CodeAnalysis.MemberNotNull(nameof(_live), nameof(Rules))]
    private void Follow(string? rom)
    {
        var map = rom is null ? null : MemoryMap.For(_program, _table, rom);
        _rom = rom;
        _isSilent = map is not { IsFileOnly: false };
        Rules = MachineRules.Read(_program, _table, rom);

        // Another ROM's settings say nothing about this one.
        RuleChanges = Rules.Changes;
        _saved = map is not null && _before.TryGetValue(rom!, out var file) ? MachineReading.From(file, map) : null;
        _list = _saved?.List;
        _live = new LiveGame(_saved);
        _goals = _goalsOf(rom);
        _watch = new GoalWatch(_goals);
    }

    /// <summary>The machine's rules as they were saved before the table was started.</summary>
    public MachineRules Rules { get; private set; }

    /// <summary>The rules that are not the maker's, or were not at some time since the start. With any of them nothing is unlocked.</summary>
    public IReadOnlyList<RuleChange> RuleChanges { get; private set; } = [];

    private void Note(IReadOnlyList<RuleChange> changes)
    {
        if (changes.Any(change => RuleChanges.All(known => known.Name != change.Name)))
        {
            RuleChanges = [.. RuleChanges, .. changes.Where(change => RuleChanges.All(known => known.Name != change.Name))];
        }
    }

    /// <summary>Remembers the machine's memory as it is. Call it right before the table is started.</summary>
    public static PlaySession Begin(string program, LocalTable table, DateTimeOffset now, Func<string?, IReadOnlyList<Achievement>>? goalsOf = null) =>
        new(program, table, now, ReadFiles(table), goalsOf ?? MachineGoals.Of);

    /// <summary>
    /// Unlocks what has been earned while the table is still being played, and gives it. Call it every now and then, with
    /// what the machine says when that is known.
    /// </summary>
    public IReadOnlyList<Achievement> Look(MachineReading? now, PlayLog log, UnlockLog unlocks, CatalogGame? game, DateTimeOffset time)
    {
        IReadOnlyList<Achievement> reached = [];
        if (now is not null)
        {
            if (now.Rom is { } running && !running.Equals(_rom, StringComparison.OrdinalIgnoreCase))
            {
                // The table chose another ROM than the one its script names first.
                Follow(running);
            }

            _lastLive = _live.See(now) ?? _lastLive;
            _earlier.See(now.Players, _lastLive, now.GameOver == true);
            reached = _watch.See(now, _lastLive);

            // Before the first game on a table nothing is saved, and the machine writes its list when it is switched on.
            if (_list is null && now.GameOver != true && _lastLive is not null)
            {
                _list = now.List;
            }

            // While a machine starts, its memory can hold anything.
            if (now.GameOver == false || (now.GameOver is null && _lastLive is not null))
            {
                Note(now.RuleChanges);
            }
        }

        if (_lastLive is null && !(_isSilent && time - _started >= Played))
        {
            return [];
        }

        // Only this session adds to the two files while it lasts.
        _history ??= (log.Read(), [.. unlocks.Read()]);

        // Until the machine says how many are playing, a score can be anyone's.
        var own = now?.Players is null or 1 ? _lastLive?.OwnScore : null;
        if (now is not null)
        {
            if (_chase is null)
            {
                _chase = new ScoreChase(_list ?? [], PlayLog.BestOf(_history.Value.Plays, _table.TablePath, _table.InstalledFile?.Id), _goals);
                _chase.Add(Rivals);
            }

            // A score that will not count is nothing to cheer for.
            var news = _chase.See(own, now.GameOver);
            Chase = RuleChanges.Count > 0 ? null : news;
        }

        var play = Record(_lastLive, _rom ?? "", PlayResult.PlaceOn(Scores(_list), _lastLive is { CanBeHighScore: true } ? own : null), game, time);
        IReadOnlyList<Achievement> earned = [.. Achievements.Earned([.. _history.Value.Plays, play], _history.Value.Unlocks), .. Achievements.New(reached, play, _history.Value.Unlocks)];
        var kept = earned.Select(one => new Unlock(one.Id, play.Table, play.GameId, time)).ToList();
        unlocks.Add(kept);
        _history.Value.Unlocks.AddRange(kept);
        _unlocked.AddRange(earned);
        return earned;
    }

    /// <summary>Online scores to chase as well, once they are known. Set it from where <see cref="Look"/> is called.</summary>
    public IReadOnlyList<ScoreToBeat> Rivals
    {
        get;
        set
        {
            field = value;
            _chase?.Add(value);
        }
    } = [];

    /// <summary>How the game stands against the scores to beat, as of the last look.</summary>
    public ChaseNews? Chase { get; private set; }

    private PlayRecord Record(PlayResult? result, string rom, int? place, CatalogGame? game, DateTimeOffset now, IReadOnlyList<long>? earlier = null) =>
        new(_table.TablePath, _table.GameId ?? game?.Id, _table.InstalledFile?.Id, rom, _started, (int)Math.Max(0, (now - _started).TotalSeconds),
            result?.Scores ?? [], result?.Games, result?.Finished, result?.Balls, result?.Counted ?? new Dictionary<string, long>())
        {
            Place = place,
            ChangedRules = RuleChanges.Count > 0,
            Earlier = (earlier ?? _earlier.Scores) is { Count: > 0 } scores ? [.. scores] : null,
            Maker = game?.Manufacturer,
            Year = game?.Year,
        };

    /// <summary>
    /// Works out what happened, adds it to the log and unlocks what it earned. Null when no game was played. Many tables
    /// can't tell, because they have no machine in them or one whose memory can't be read; they count as played after a minute.
    /// </summary>
    public FinishedPlay? End(PlayLog log, UnlockLog unlocks, CatalogGame? game, DateTimeOffset now)
    {
        // A table can have the memory of several ROMs beside it. The one that was played is the one that changed.
        var files = ReadFiles(_table);
        var changed = files
            .Where(file => !_before.TryGetValue(file.Key, out var old) || !old.AsSpan().SequenceEqual(file.Value))
            .OrderByDescending(file => string.Equals(file.Key, _rom, StringComparison.OrdinalIgnoreCase));
        foreach (var (rom, bytes) in changed)
        {
            if (MemoryMap.For(_program, _table, rom) is not { } map || MachineReading.From(bytes, map) is not { } after)
            {
                continue;
            }

            var before = _before.TryGetValue(rom, out var old) ? MachineReading.From(old, map) : null;
            if (PlayResult.Between(before, after) is not { } result)
            {
                continue;
            }

            if (result.Scores.Count == 0 && _lastLive is { Scores.Count: > 0 } seen)
            {
                // It counted the game but does not save the score, which was seen while the table was played.
                result = result with { Scores = seen.Scores, Finished = seen.Finished };
            }
            else if (result is { Finished: null, Scores.Count: > 0 })
            {
                // The file doesn't say whether the game was over, and the machine did while it ran.
                result = result with { Finished = _lastLive?.Finished };
            }

            return Keep(result, rom, before?.HighScores ?? (rom.Equals(_rom, StringComparison.OrdinalIgnoreCase) && _list is { Count: > 0 } ? Scores(_list) : ListBefore(after, result.OwnScore)));
        }

        // Some machines never save their scores, but were seen to have one.
        if (_lastLive is not null)
        {
            return Keep(_lastLive, _rom ?? "", Scores(_list));
        }

        // A table without a machine that says anything can keep a high score list itself. Only what came onto it during this play counts.
        if (OwnScores.New(_ownBefore, OwnScores.Read(_table)) is { Count: > 0 } made)
        {
            var known = Scores(_ownBefore);
            return Keep(new PlayResult([made[0]], null, true, null, new Dictionary<string, long>()), "", known, MachineGoals.OfOwn(_table), made.Skip(1));
        }

        var tells = files.Any(file => MemoryMap.For(_program, _table, file.Key) is { } map && MachineReading.From(file.Value, map) is { } reading && PlayResult.CanTell(reading));
        return tells || now - _started < Played ? null : Keep(null, "", []);

        FinishedPlay Keep(PlayResult? result, string rom, IReadOnlyList<long> list, IReadOnlyList<Achievement>? own = null, IEnumerable<long>? others = null)
        {
            // They can have been changed during the play.
            Note(MachineRules.Read(_program, _table, rom.Length > 0 ? rom : null).Changes);
            var earlier = (others ?? _earlier.Scores).ToList();
            if (result is { Scores.Count: 0 } && earlier.Count > 0 && _earlier.HasLastEnded)
            {
                // The machine cleared the score when its last game was over.
                result = result with { Scores = [earlier[^1]] };
                earlier.RemoveAt(earlier.Count - 1);
            }
            else if (result?.OwnScore is { } last && earlier.Count > 0 && (earlier[^1] == last || (_earlier.HasLastEnded && _earlier.Ended >= result.Games)))
            {
                // The last game's score can have been cleared before the table was closed. It is not another game's.
                earlier.RemoveAt(earlier.Count - 1);
            }

            var score = RuleChanges.Count == 0 && result is { CanBeHighScore: true } ? result.OwnScore : null;
            var place = PlayResult.PlaceOn(list, score);
            var fileId = _table.InstalledFile?.Id;
            var plays = log.Read();
            var best = PlayLog.BestOf(plays, _table.TablePath, fileId);
            var play = Record(result, rom, place, game, now, earlier);
            log.Add(play);
            var known = unlocks.Read();
            IReadOnlyList<Achievement> earned = [.. Achievements.Earned([.. plays, play], known), .. Achievements.New(GoalWatch.Told(own ?? (rom.Equals(_rom, StringComparison.OrdinalIgnoreCase) ? _goals : _goalsOf(rom)), result, earlier), play, known)];
            unlocks.Add(earned.Select(one => new Unlock(one.Id, play.Table, play.GameId, now)));
            var ranked = score is > 0 ? HighScores.Of([.. plays, play], _table.TablePath, fileId).Count(one => one.Score > score) + 1 : (int?)null;
            return new FinishedPlay(result, rom, best, [.. _unlocked, .. earned]) { Earlier = earlier, Rank = ranked, RuleChanges = RuleChanges };
        }
    }

    private static IReadOnlyList<long> Scores(IReadOnlyList<ListedScore>? list) => list?.Select(place => place.Score).ToList() ?? [];

    /// <summary>
    /// The machine's list as it was before the first game, when all there is was saved after it. A score that made the list
    /// pushed the lowest one off, and that one was no higher than what is the lowest now.
    /// </summary>
    private static IReadOnlyList<long> ListBefore(MachineReading after, long? own)
    {
        var list = after.HighScores.ToList();
        if (own is { } score && list.Remove(score))
        {
            list.Add(Math.Min(score - 1, list.Count > 0 ? list[^1] : 0));
        }

        return list;
    }

    /// <summary>What the machines of a table have saved, by the name of their ROM.</summary>
    internal static Dictionary<string, byte[]> ReadFiles(LocalTable table)
    {
        var files = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        var folder = Path.Combine(table.Folder, "pinmame", "nvram");
        try
        {
            if (Directory.Exists(folder))
            {
                foreach (var file in Directory.EnumerateFiles(folder, "*.nv").Where(file => new FileInfo(file).Length < 1024 * 1024))
                {
                    files[Path.GetFileNameWithoutExtension(file)] = File.ReadAllBytes(file);
                }
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // Without the files there is nothing to say after the game, and no reason not to play.
        }

        return files;
    }
}
