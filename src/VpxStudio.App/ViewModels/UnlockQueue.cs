using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using VpxStudio.Core.Play;

namespace VpxStudio.App.ViewModels;

/// <summary>An unlocked achievement as it is shown.</summary>
public sealed class UnlockCard(Achievement achievement, string table)
{
    public string Heading { get; } = achievement.Tier == AchievementTier.Expert ? "EXPERT ACHIEVEMENT UNLOCKED" : "ACHIEVEMENT UNLOCKED";
    public string Name { get; } = achievement.Name;
    public string Text { get; } = achievement.Text;
    public string? Table { get; } = achievement.IsPerTable ? table : null;
    public bool HasTable => Table is not null;
    public bool IsStar { get; } = achievement.Symbol == "star";
    public bool IsCrown { get; } = achievement.Symbol == "crown";
    public bool IsArrow { get; } = achievement.Symbol == "arrow";
    public string? Letters { get; } = achievement.Symbol is "star" or "crown" or "arrow" ? null : achievement.Symbol;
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
            _playSound();
        }
    }
}
