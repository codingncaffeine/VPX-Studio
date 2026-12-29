using System.Buffers.Binary;

namespace VpxStudio.Core.Firmware;

/// <summary>Some bytes of a program, and where they are in the machine's memory.</summary>
/// <param name="IsLoaded">False for bytes that follow in the file and are never loaded, which tells a copy of the file from the running program.</param>
public sealed record ProgramMark(uint Address, byte[] Bytes, bool IsLoaded);

/// <summary>
/// Where a machine that runs its game as an ordinary program keeps the scores while it runs. The emulator gives out the
/// memory of the later ones. For the earlier ones it doesn't, so the plugin looks for the running program by its marks.
/// </summary>
/// <param name="Marks">Empty when the emulator gives out the memory.</param>
public sealed record ProgramMemory(MappedPlay Play, IReadOnlyList<ProgramMark> Marks)
{
    private const int MarkLength = 64, SegmentLength = 32, Loads = 1, Writable = 2, MostPlayers = 4, ScoreLength = 8;
    private const uint Page = 0x1000, FarIn = 0x100000;

    /// <summary>This bit of the game's state is set while no game is on.</summary>
    private const int OverBit = 0x10;

    /// <summary>Later programs don't name their variables: how many play, the game's state, and the first player's score.</summary>
    private static readonly Dictionary<string, (uint Players, uint State, uint Scores)> Known = new(StringComparer.OrdinalIgnoreCase)
    {
        ["dnd_101h"] = (0x78FF10, 0x863CEA, 0x7F96F8),
        ["dpool_116"] = (0x6ADA88, 0x6E7E96, 0x6EE2B8),
        ["dpool_116h"] = (0x6AFEB8, 0x73A6FE, 0x72C180),
        ["godzilla_117"] = (0x783140, 0x7E0172, 0x7E0178),
        ["gotg_115h"] = (0x6006B8, 0x6223D6, 0x6639E8),
        ["iron_118h"] = (0x62478C, 0x65D67A, 0x6342A0),
        ["jpark_116h"] = (0x736C00, 0x73C4CA, 0x771370),
        ["kkong_097h"] = (0x8A18D8, 0x8B87FE, 0x8EC3A0),
        ["rush_119h"] = (0xB650F18, 0xB67C846, 0xB687920),
        ["stle_113h"] = (0x849E68, 0x84E60E, 0x88F768),
        ["swars_131h"] = (0x674234, 0x6BB7FA, 0x6BF1B0),
        ["tmnt_159h"] = (0x648F40, 0x6A5D46, 0x6A3040),
    };

    internal static ProgramMemory? Read(byte[] program, string rom)
    {
        if (Known.TryGetValue(rom, out var known))
        {
            return new ProgramMemory(PlayAt(known.Players, known.State, known.Scores), []);
        }

        uint? players = null, state = null, scores = null;
        foreach (var (name, address, size) in ProgramRecords.Symbols(program))
        {
            // The compiler puts the length of a name before it, for a variable that only one file uses.
            switch (name.StartsWith("_ZL", StringComparison.Ordinal) ? name[3..].TrimStart("0123456789".ToCharArray()) : name)
            {
                case "total_players" when size == 1:
                    players = address;
                    break;
                case "sys_gs_flags" when size == 2:
                    state = address;
                    break;
                case "player_scores" or "player_scores_buffer" when size >= MostPlayers * ScoreLength:
                    scores = address;
                    break;
            }
        }

        return players is { } count && state is { } flags && scores is { } first && MarksOf(program) is { Count: > 0 } marks
            ? new ProgramMemory(PlayAt(count, flags, first), marks) : null;
    }

    private static MappedPlay PlayAt(uint players, uint state, uint scores) => MappedPlay.None with
    {
        Scores = [.. Enumerable.Range(0, MostPlayers).Select(player => new MappedValue("", "", ValueCoding.Whole,
            [.. Enumerable.Range(0, ScoreLength).Select(at => scores + (uint)((player * ScoreLength) + ScoreLength - 1 - at))]))],
        Players = new MappedValue("", "", ValueCoding.Whole, [players]),
        GameOver = new MappedValue("", "", ValueCoding.Flag, [state]) { Mask = OverBit },
    };

    /// <summary>Some code from well inside the program, its first bytes, and what follows in the file after everything that is loaded.</summary>
    private static List<ProgramMark> MarksOf(byte[] program)
    {
        uint Word(int at) => BinaryPrimitives.ReadUInt32LittleEndian(program.AsSpan(at));
        var segments = Enumerable.Range(0, BinaryPrimitives.ReadUInt16LittleEndian(program.AsSpan(44))).Select(index => checked((int)Word(28)) + (index * SegmentLength))
            .Where(at => Word(at) == Loads).Select(at => (Offset: checked((int)Word(at + 4)), Address: Word(at + 8), Length: checked((int)Word(at + 16)), Flags: Word(at + 24))).ToList();
        var code = segments.FirstOrDefault(segment => (segment.Flags & Writable) == 0);
        var data = segments.FirstOrDefault(segment => (segment.Flags & Writable) != 0);
        var marks = new List<ProgramMark>();
        for (var address = (code.Address + Math.Min(FarIn, (uint)code.Length / 2)) & ~(Page - 1); marks.Count == 0 && address + MarkLength <= code.Address + code.Length; address += Page)
        {
            if (address >= code.Address && program.AsSpan(code.Offset + (int)(address - code.Address), MarkLength).ToArray() is var bytes && bytes.Distinct().Count() >= MarkLength / 4)
            {
                marks.Add(new ProgramMark(address, bytes, true));
            }
        }

        if (marks.Count > 0)
        {
            marks.Add(new ProgramMark(code.Address, program[code.Offset..(code.Offset + MarkLength)], true));
            var end = data.Offset + data.Length;
            if (data.Length > 0 && end + MarkLength <= program.Length && program.AsSpan(end, MarkLength).ContainsAnyExcept((byte)0))
            {
                marks.Add(new ProgramMark(data.Address + (uint)data.Length, program[end..(end + MarkLength)], false));
            }
        }

        return marks;
    }
}
