using VpxStudio.Core.Library;

namespace VpxStudio.Core.Firmware;

/// <summary>A rule that is not what the maker set it to, in words.</summary>
public sealed record RuleChange(string Name, string Value, string Factory);

/// <summary>
/// Whether a table's machine plays by the rules it left the factory with. Achievements are only for games that do. The
/// volume, the price of a game and the like are not rules: they make a game no easier.
/// </summary>
public sealed class MachineRules
{
    /// <summary>What a game has when nothing says how many balls the maker gave it.</summary>
    private const int UsualBalls = 3;
    private const string Balls = "Balls per game";

    private static readonly HashSet<string> BasicRules = new(StringComparer.Ordinal) { Balls, "Ball saver", "How hard the game is", "Tilt warnings" };

    /// <summary>Of the prizes only those that give more to play with. The replay scores move by themselves.</summary>
    private static readonly HashSet<string> PrizeRules = new(StringComparer.Ordinal)
    {
        "Bonus ball", "Buying one more ball", "Consolation ball", "Most balls you can buy", "Most extra balls", "Most extra balls won on one ball", "Novelty mode",
        "Prize for a replay", "Prize for a special", "Prize for reaching the replay score", "Remember a lit extra ball", "Share of games that win an extra ball",
        "Time to collect an extra ball or special",
    };

    private static readonly HashSet<string> NoRules = new(StringComparer.Ordinal)
    {
        "End an abandoned game", "Family-friendly language", "Hour the game's clock starts at", "Launch the ball automatically", "Launch the ball with a flipper button",
        "Let players start a competition game", "Look for lost balls", "Pause the game when the coin door opens", "Restart with the Start button", "Team scores",
    };

    private MachineRules(string? rom, IReadOnlyList<RuleChange> changes, IReadOnlyList<WatchedRule> watched)
    {
        Rom = rom;
        Changes = changes;
        Watched = watched;
    }

    public string? Rom { get; }

    /// <summary>Empty when every rule that can be checked is the maker's.</summary>
    public IReadOnlyList<RuleChange> Changes { get; }

    /// <summary>The rules that can be followed while the machine runs.</summary>
    internal IReadOnlyList<WatchedRule> Watched { get; }

    /// <summary>Reads the rules a table's machine has saved. Nothing is changed. It touches the disk: call it from a worker.</summary>
    /// <param name="rom">The ROM the table runs, when that is another one than its script names first.</param>
    public static MachineRules Read(string? program, LocalTable table, string? rom = null)
    {
        rom ??= table.RequiredRom;
        return rom is null ? new(null, [], []) : Check(rom, MachineSettings.Load(program, table with { RequiredRom = rom }).Settings?.Settings ?? []);
    }

    private static MachineRules Check(string rom, IReadOnlyList<MachineSetting> settings)
    {
        var changes = new List<RuleChange>();
        var watched = new List<WatchedRule>();
        foreach (var setting in settings.Where(IsRule))
        {
            if (setting.Factory is { } factory && setting.Allows(factory))
            {
                if (setting.Value != factory)
                {
                    changes.Add(ChangeOf(setting, setting.Value));
                }

                if (setting.Mapped is { } mapped)
                {
                    watched.Add(new WatchedRule(setting, mapped));
                }
            }
            else if (setting.Name == Balls && BallsIn(setting.Show(setting.Value)) is { } balls && balls != UsualBalls)
            {
                changes.Add(new RuleChange(setting.Name, setting.Show(setting.Value), UsualBalls.ToString(System.Globalization.CultureInfo.InvariantCulture)));
            }
        }

        return new(rom, changes, watched);
    }

    internal static bool IsRule(MachineSetting setting) => setting.Topic switch
    {
        SettingTopic.Basics => BasicRules.Contains(setting.Name),
        SettingTopic.Awards => PrizeRules.Contains(setting.Name),

        // The counts of a ticket machine change by themselves.
        SettingTopic.Rules => !NoRules.Contains(setting.Name) && !setting.MakersLabel.StartsWith("TICKETS", StringComparison.OrdinalIgnoreCase),
        _ => false,
    };

    internal static RuleChange ChangeOf(MachineSetting setting, long value) => new(setting.Name, setting.Show(value), setting.Show(setting.Factory!.Value));

    private static int? BallsIn(string shown) => int.TryParse(shown.Split(' ')[0], out var balls) ? balls : null;
}

/// <summary>A rule and where the machine keeps it.</summary>
internal sealed class WatchedRule(MachineSetting setting, MappedSetting mapped)
{
    public MachineSetting Setting { get; } = setting;

    public MappedValue Place { get; } = new(mapped.Group, mapped.Label, mapped.Decimal ? ValueCoding.Decimal : ValueCoding.Whole,
        [.. Enumerable.Range(0, mapped.Length).Select(index => mapped.Start + (uint)(mapped.BigEndian ? index : mapped.Length - 1 - index))]);
}
