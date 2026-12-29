namespace VpxStudio.Core.Firmware;

/// <summary>Where a few machines without a map of their own keep their scores while they run.</summary>
internal static class KnownMachines
{
    public static MemoryMap? Of(string? program, string rom) => rom.ToLowerInvariant() switch
    {
        // The usual machine with one more digit on its displays. The last one is always a zero and is not stored.
        "frpwr_b7" when MemoryMap.Load(program, "frpwr_l6") is { } usual => usual.Bare(usual.Play with
        {
            Scores = usual.Play.Scores.Select(score => score with { Scale = 10 }).ToList(),
            Counters = [],
            HighScores = [],
        }),
        "dungdrag" => Nines,
        _ => null,
    };

    /// <summary>
    /// Eight digits, the last of which is no part of the score. Once a game is over they are all nines, which is how the end
    /// of a game can be told: nobody scores eighty million here.
    /// </summary>
    private static readonly MemoryMap Nines = MemoryMap.Of([new SavedRegion(0x1000, 0x800, 0, Nibble.Both)], MappedPlay.None with
    {
        Scores = [new MappedValue("", "", ValueCoding.Decimal, [0x87, 0x88, 0x89, 0x8A]) { Step = 10 }],
        GameOver = IsOver,
        HidesScores = IsOver,
    });

    private static MappedValue IsOver => new("", "", ValueCoding.Flag, [0x87]) { Mask = 0x80 };
}
