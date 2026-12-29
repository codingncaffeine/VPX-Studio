using System.Globalization;
using VpxStudio.Core.Library;
using VpxStudio.Core.Media;
using VpxStudio.Core.Play;

namespace VpxStudio.App.ViewModels;

/// <summary>What stands in the middle of an achievement's badge.</summary>
/// <param name="wheel">The file with the logo of the table, which stands on what only this table has.</param>
public sealed class BadgeFace(Achievement achievement, string? wheel = null)
{
    public string? Wheel { get; } = achievement.Goal is null ? null : wheel;

    /// <summary>A whole badge of its own, for what every table has and for the collection.</summary>
    public string? Own { get; } = achievement.Goal is null ? $"avares://vpxstudio/Assets/Goals/{achievement.Id}.webp" : null;

    public bool IsStar { get; } = achievement.Symbol == "star";
    public bool IsCrown { get; } = achievement.Symbol == "crown";
    public string? Letters { get; } = achievement.Symbol is "star" or "crown" ? null : achievement.Symbol;
}

/// <summary>An achievement of a table, with how far the player is.</summary>
/// <param name="seesSwitches">False while the plugin is off, so that nothing can be seen of the table itself.</param>
public sealed class AchievementCard(AchievementProgress progress, DateTimeOffset now, bool seesSwitches = true, string? wheel = null)
{
    public const string NeedsLive = "Turn on \"Show achievements while I play\" in Settings to unlock this";

    public BadgeFace Face { get; } = new(progress.Achievement, wheel);
    public string Name { get; } = progress.Achievement.Name;
    public string Text { get; } = progress.Achievement.Text;
    public bool IsExpert { get; } = progress.Achievement.Tier == AchievementTier.Expert;
    public bool IsUnlocked { get; } = progress.UnlockedAt is not null;
    public double Part { get; } = progress.Part;

    /// <summary>One step is either done or not, so there is nothing to show on the way.</summary>
    public bool HasProgress { get; } = progress is { UnlockedAt: null, Achievement: { Target: > 1, Measure: not Measure.Goal } };

    public string State { get; } = progress switch
    {
        { UnlockedAt: { } at } => "Unlocked " + PlayedText.When(at, now),
        { Achievement: { Target: > 1, Measure: not Measure.Goal } } => string.Create(CultureInfo.CurrentCulture, $"{(int)progress.Reached} of {progress.Achievement.Target}"),
        { Achievement.Goal.NeedsLive: true } when !seesSwitches => NeedsLive,
        _ => "Locked",
    };
}

/// <summary>A score on the machine's own list.</summary>
public sealed class ScoreToBeatRow(int place, ListedScore score, long? best)
{
    public string Place { get; } = place.ToString(CultureInfo.CurrentCulture);
    public string Score { get; } = score.Score.ToString("N0", CultureInfo.CurrentCulture);
    public string Initials { get; } = score.Initials ?? "";
    public bool IsBeaten { get; } = best > score.Score;

    /// <summary>The player's own best score, which the machine put on its list.</summary>
    public bool IsOwn { get; } = best == score.Score;

    public string State => IsOwn ? "Your best" : IsBeaten ? "✓ Beaten" : "";
}

/// <summary>The scores on one of the user's tables: the machine's own, and the player's.</summary>
public sealed class TableScores
{
    /// <summary>How many of the player's own scores are listed.</summary>
    public const int MostScores = 50;

    /// <param name="name">The table's name when the game has several, or null.</param>
    /// <param name="machine">The machine's own list, or null when it has saved nothing yet.</param>
    public TableScores(string? name, IReadOnlyList<ListedScore>? machine, IReadOnlyList<HighScore> own, DateTimeOffset now)
    {
        Name = name;
        ToBeat = (machine ?? []).Select((score, index) => new ScoreToBeatRow(index + 1, score, own.Count > 0 ? own[0].Score : null)).ToList();
        ToBeatNote = machine is null ? "The machine's scores show up here after your first game."
            : machine.Count == 0 ? "VPX Studio can't read a high score list from this table, so your own best score is the one to beat." : null;
        Own = own.Take(MostScores).Select((score, index) => new HighScoreRow(index + 1, score, now)).ToList();
        OwnNote = own.Count == 0 ? "Your scores show up here once you've finished a game." : own.Count > MostScores ? $"Your best {MostScores} of {own.Count:N0} scores." : null;
    }

    public string? Name { get; }
    public bool HasName => Name is not null;
    public IReadOnlyList<ScoreToBeatRow> ToBeat { get; }
    public string? ToBeatNote { get; }
    public bool HasToBeatNote => ToBeatNote is not null;
    public IReadOnlyList<HighScoreRow> Own { get; }
    public string? OwnNote { get; }
    public bool HasOwnNote => OwnNote is not null;
}

/// <summary>The achievements tab of a game's page.</summary>
public sealed class TableAchievements
{
    private TableAchievements(IReadOnlyList<AchievementCard> cards, IReadOnlyList<TableScores> scores)
    {
        Cards = cards;
        Scores = scores;
    }

    public IReadOnlyList<AchievementCard> Cards { get; }
    public IReadOnlyList<TableScores> Scores { get; }
    public int Unlocked => Cards.Count(card => card.IsUnlocked);
    public double Part => (double)Unlocked / Cards.Count;
    public string Summary => $"{Unlocked} of {Cards.Count} unlocked";

    /// <summary>Puts the tab together. It touches the disk: call it from a worker.</summary>
    public static TableAchievements? Read(Services.AppServices services, IReadOnlyList<LocalTable> tables, string gameId)
    {
        try
        {
            var plays = services.Plays.Read();
            var now = services.Now();
            var program = services.Settings.Read(settings => settings.VisualPinballPath);
            var live = services.Settings.Read(settings => settings.ShowLive) == true;
            var lists = tables.Select(table => TableProgress.MachineList(program, table, plays)).ToList();

            var progress = TableProgress.Read(program, tables, gameId, plays, services.UnlockLog.Read(), lists.Any(list => list is not { Count: 0 }));
            var wheel = tables.Select(table => TableArt.Find(table, TableArt.Wheel)).FirstOrDefault(path => path is not null);
            return new TableAchievements(
                progress.Select(one => new AchievementCard(one, now, live, wheel)).ToList(),
                tables.Select((table, index) => new TableScores(
                    tables.Count > 1 ? table.Name : null,
                    lists[index],
                    HighScores.Of(plays, table.TablePath, table.InstalledFile?.Id),
                    now)).ToList());
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
