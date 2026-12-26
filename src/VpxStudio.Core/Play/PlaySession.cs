using VpxStudio.Core.Firmware;
using VpxStudio.Core.Library;

namespace VpxStudio.Core.Play;

/// <summary>A play that is over, and the best score from before it.</summary>
public sealed record FinishedPlay(PlayResult Result, string Rom, long? BestBefore)
{
    public bool IsBest => Result.OwnScore is > 0 and var score && (BestBefore is not { } best || score > best);
}

/// <summary>
/// Follows one play of a table. The emulator writes the machine's memory when a table is closed, so what happened
/// is the difference between the files from before and after. The files are only read.
/// </summary>
public sealed class PlaySession
{
    private readonly string _program;
    private readonly LocalTable _table;
    private readonly DateTimeOffset _started;
    private readonly Dictionary<string, byte[]> _before;

    private PlaySession(string program, LocalTable table, DateTimeOffset started, Dictionary<string, byte[]> before)
    {
        _program = program;
        _table = table;
        _started = started;
        _before = before;
    }

    /// <summary>Remembers the machine's memory as it is. Call it right before the table is started.</summary>
    public static PlaySession Begin(string program, LocalTable table, DateTimeOffset now) => new(program, table, now, ReadFiles(table));

    /// <summary>Works out what happened and adds it to the log. Null when no game was played or the machine can't be read.</summary>
    public FinishedPlay? End(PlayLog log, DateTimeOffset now)
    {
        // A table can have the memory of several ROMs beside it. The one that was played is the one that changed.
        var changed = ReadFiles(_table)
            .Where(file => !_before.TryGetValue(file.Key, out var old) || !old.AsSpan().SequenceEqual(file.Value))
            .OrderByDescending(file => string.Equals(file.Key, _table.RequiredRom, StringComparison.OrdinalIgnoreCase));
        foreach (var (rom, bytes) in changed)
        {
            if (MemoryMap.Load(_program, rom) is not { } map || MachineReading.From(bytes, map) is not { } after)
            {
                continue;
            }

            var before = _before.TryGetValue(rom, out var old) ? MachineReading.From(old, map) : null;
            if (PlayResult.Between(before, after) is not { } result)
            {
                continue;
            }

            var fileId = _table.InstalledFile?.Id;
            var best = PlayLog.BestOf(log.Read(), _table.TablePath, fileId);
            log.Add(new PlayRecord(_table.TablePath, _table.GameId, fileId, rom, _started, (int)Math.Max(0, (now - _started).TotalSeconds),
                result.Scores, result.Games, result.Finished, result.Balls, result.Counted));
            return new FinishedPlay(result, rom, best);
        }

        return null;
    }

    private static Dictionary<string, byte[]> ReadFiles(LocalTable table)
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
