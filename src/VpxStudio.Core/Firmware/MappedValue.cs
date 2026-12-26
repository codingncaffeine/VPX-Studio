namespace VpxStudio.Core.Firmware;

public enum ValueCoding
{
    /// <summary>Two decimal digits in each byte.</summary>
    Decimal,
    Whole,
    Flag,

    /// <summary>Set with the switches on the machine's circuit board.</summary>
    Switches,
}

/// <summary>
/// Something a machine keeps count of, such as a score or how often a feature was started, and where it is stored.
/// Unlike a setting it is only ever read. The addresses run from the digits that count the most to the ones that
/// count the least.
/// </summary>
public sealed record MappedValue(string Group, string Label, ValueCoding Coding, IReadOnlyList<uint> Addresses)
{
    /// <summary>The bits of each byte that count.</summary>
    public int Mask { get; init; } = 255;

    /// <summary>Which half of each byte counts, for a value with one digit in each.</summary>
    public Nibble Half { get; init; }

    public long Scale { get; init; } = 1;
    public long Offset { get; init; }

    /// <summary>True for a flag that is set when the machine has a zero there.</summary>
    public bool Inverted { get; init; }

    /// <summary>True for a counter that starts at zero in every game.</summary>
    public bool IsPerGame { get; init; }

    /// <summary>What each position of the switches stands for.</summary>
    public IReadOnlyList<long> Choices { get; init; } = [];
}

/// <summary>A place on a machine's high score list: the score, and each letter of who made it when the machine keeps that.</summary>
public sealed record MappedPlace(MappedValue Score, IReadOnlyList<MappedValue> Letters);

/// <summary>What a machine's map says about its games: the last one's scores, and what the machine counts.</summary>
public sealed record MappedPlay(
    IReadOnlyList<MappedValue> Scores,
    IReadOnlyList<MappedValue> FinalScores,
    MappedValue? Players,
    MappedValue? GameOver,
    MappedValue? Balls,
    IReadOnlyList<MappedValue> Counters,
    IReadOnlyList<MappedPlace> HighScores)
{
    public static MappedPlay None { get; } = new([], [], null, null, null, [], []);
}
