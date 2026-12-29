using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using VpxStudio.Core.Firmware;
using VpxStudio.Core.Play;

namespace VpxStudio.App.ViewModels;

/// <summary>An unlocked achievement as it is shown, or word that nothing will be unlocked in this game.</summary>
public sealed class UnlockCard
{
    public UnlockCard(Achievement achievement, string table, string? wheel = null)
    {
        Heading = achievement.Tier == AchievementTier.Expert ? "EXPERT ACHIEVEMENT UNLOCKED" : "ACHIEVEMENT UNLOCKED";
        Name = achievement.Name;
        Text = achievement.Text;
        Table = achievement.IsPerTable ? table : null;
        Face = new(achievement, wheel);
    }

    public UnlockCard(IReadOnlyList<RuleChange> changes)
    {
        Heading = "ACHIEVEMENTS ARE OFF";
        Name = "The rules were changed";
        Text = Tell(changes) + " Your score won't go on your list, either.";
    }

    public string Heading { get; }
    public string Name { get; }
    public string Text { get; }
    public string? Table { get; }
    public bool HasTable => Table is not null;

    /// <summary>Null when nothing was unlocked.</summary>
    public BadgeFace? Face { get; }
    public bool HasFace => Face is not null;

    /// <summary>Which rules are not the maker's, in a sentence for each of the first two.</summary>
    public static string Tell(IReadOnlyList<RuleChange> changes) =>
        string.Join(" ", changes.Take(2).Select(change => $"\"{change.Name}\" is set to {change.Value} instead of {change.Factory}."))
        + (changes.Count > 2 ? $" {changes.Count - 2} more {(changes.Count == 3 ? "rule was" : "rules were")} changed, too." : "");
}

/// <summary>Shows the achievements that were just unlocked one after the other, each with its sound.</summary>
public sealed partial class UnlockQueue : ObservableObject
{
    private readonly Queue<UnlockCard> _waiting = new();
    private readonly Action _playSound;
    private readonly DispatcherTimer _timer;

    public UnlockQueue(Action playSound)
    {
        _playSound = playSound;
        _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(6) };
        _timer.Tick += (_, _) => Next();
        NextCommand = new RelayCommand(Next);
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsShowing))]
    public partial UnlockCard? Current { get; private set; }

    public bool IsShowing => Current is not null;
    public IRelayCommand NextCommand { get; }

    public void Show(IEnumerable<UnlockCard> cards)
    {
        foreach (var card in cards)
        {
            _waiting.Enqueue(card);
        }

        if (Current is null)
        {
            Next();
        }
    }

    /// <summary>Puts them all away, also those that were not shown yet.</summary>
    public void Clear()
    {
        _waiting.Clear();
        Next();
    }

    private void Next()
    {
        _timer.Stop();
        Current = _waiting.TryDequeue(out var card) ? card : null;
        if (card is not null)
        {
            _timer.Start();
            if (card.HasFace)
            {
                _playSound();
            }
        }
    }
}
