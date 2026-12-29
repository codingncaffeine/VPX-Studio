using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using VpxStudio.Core.Online;
using VpxStudio.Core.Play;

namespace VpxStudio.App.ViewModels;

/// <summary>What the app says after a game: the score, how it compares, and what the player did.</summary>
public sealed partial class PlayCard : ObservableObject
{
    private const int MostFeats = 8;
    private const string LeftEarly = "You left before the game was over, so this score doesn't go on your list.";
    private const string OtherRules = "This score doesn't go on your list, and achievements were off, because the rules were changed.";

    public PlayCard(FinishedPlay play)
    {
        var result = play.Result ?? throw new ArgumentException("There is nothing to tell about this play.", nameof(play));
        var scores = result.Scores;
        Heading = result.Games > 1 ? "LAST GAME" : "YOUR GAME";
        Score = scores.Count switch
        {
            0 => null,
            1 => Number(scores[0]),
            _ => string.Join("\n", scores.Select((score, index) => $"Player {index + 1}: {Number(score)}")),
        };
        IsBest = play.IsBest;
        Comparison = scores.Count switch
        {
            0 when result.Finished == false => "This machine only saves a score once the game is over.",
            0 when result.Games > 1 || result.Finished == true => "This machine only saves its scores added together, so VPX Studio can't tell them apart after several games in a row or a game with several players.",
            0 => "VPX Studio couldn't read a score for this game.",
            > 1 => null,
            _ when play.RuleChanges.Count > 0 => OtherRules,
            _ when !result.CanBeHighScore => play.BestEarlier is { } earlier && !(earlier <= play.BestBefore)
                ? $"Your new high score is {Number(earlier)}, from an earlier game." : LeftEarly,
            _ when IsBest && play.BestBefore is { } old => $"You beat your best score of {Number(old)}.",
            _ when IsBest && play.BestEarlier is { } old => $"You beat your best score of {Number(old)}.",
            _ when IsBest => "It's the first score on your list for this table.",
            _ when play.BestEarlier is { } better && better > scores[0] && !(better <= play.BestBefore) => $"Your new high score is {Number(better)}, from an earlier game.",
            _ when Math.Max(play.BestBefore ?? 0, play.BestEarlier ?? 0) is > 0 and var best => $"Number {play.Rank} on your list. Your best score is {Number(best)}.",
            _ => null,
        };

        Unlocked = play.Unlocked.Count == 0 ? "" : "Unlocked: " + string.Join(", ", play.Unlocked.Select(one => one.Name));
        var feats = PlayCounters.Feats(result);
        Feats = string.Join("\n", feats.Take(MostFeats).Select(feat => $"{feat.Name}: {feat.Count.ToString("N0", CultureInfo.CurrentCulture)}"));
        Notes = string.Join(" ", new[]
        {
            result.Games is > 1 and var games ? $"You played {games} games. " + (scores.Count > 0 && play.Earlier.Count == 0 ? "The machine only keeps the score of the last one." : "") : null,
            result.Finished == false && Comparison != LeftEarly ? "You left before the game was over." : null,
            play.RuleChanges.Count > 0 ? (Comparison == OtherRules ? "" : "Achievements were off because the rules were changed. ") + UnlockCard.Tell(play.RuleChanges) : null,
        }.Where(note => note is not null)).Trim();
    }

    public string Heading { get; }
    public string? Score { get; }
    public bool HasScore => Score is not null;
    public string? Comparison { get; }
    public bool HasComparison => Comparison is not null;
    public bool IsBest { get; }
    public string Unlocked { get; }
    public bool HasUnlocked => Unlocked.Length > 0;
    public string Feats { get; }
    public bool HasFeats => Feats.Length > 0;
    public string Notes { get; }
    public bool HasNotes => Notes.Length > 0;

    /// <summary>What became of the score online. Null when it wasn't sent.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasOnline))]
    public partial string? Online { get; set; }

    public bool HasOnline => Online is not null;

    /// <summary>The server's answer in a sentence. Null when only achievements were sent.</summary>
    public static string? Tell(ResultAnswer? answer) => answer switch
    {
        null => "Your score will be sent as soon as the server can take it.",
        { Score: null } => null,
        { Score: { Counted: false, Message: var why } } => $"Your score isn't online. {why}",
        { Score.Places: { } places } when places.GetValueOrDefault("all") is { } best => best switch
        {
            { State: "checking" } => "Your score was sent. Others will see it once it has been checked.",
            { State: not null } => "Your score was sent.",
            { Place: { } place } => string.Create(CultureInfo.CurrentCulture, $"Your score was sent. Your best is {(best.About ? "about " : "")}number {place:N0} among all players."),
            _ => "Your score was sent.",
        },
        _ => "Your score was sent.",
    };

    private static string Number(long value) => value.ToString("N0", CultureInfo.CurrentCulture);
}
