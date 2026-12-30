using CommunityToolkit.Mvvm.ComponentModel;
using VpxStudio.App.Services;
using VpxStudio.Core.Library;

namespace VpxStudio.App.ViewModels;

/// <summary>One of the ways a table can show the score.</summary>
public sealed partial class DisplayChoice(ScoreDisplay shown, string title, string about, bool isPossible, Action<DisplayChoice> choose) : ObservableObject
{
    public ScoreDisplay Shown { get; } = shown;
    public string Title { get; } = title;
    public string About { get; } = about;
    public bool IsPossible { get; } = isPossible;

    [ObservableProperty]
    public partial bool IsChosen { get; set; }

    partial void OnIsChosenChanged(bool value)
    {
        if (value)
        {
            choose(this);
        }
    }
}

/// <summary>Which score display one table shows, for its page in the table's preferences. A choice is saved by itself.</summary>
public sealed partial class TableDisplayViewModel(AppServices services, LocalTable table) : ObservableObject
{
    private ScoreDisplay _saved;
    private bool _showing;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasChoice))]
    public partial IReadOnlyList<DisplayChoice> Choices { get; private set; } = [];

    /// <summary>False for a table with no panel to turn off.</summary>
    public bool HasChoice => Choices.Count > 0;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasStatus))]
    public partial string? Status { get; private set; }

    public bool HasStatus => !string.IsNullOrEmpty(Status);

    [ObservableProperty]
    public partial bool IsError { get; private set; }

    public async Task LoadAsync()
    {
        var program = services.Settings.Read(settings => settings.VisualPinballPath);
        var (displays, canHide) = await Task.Run(() => (TableDisplays.Read(table, services.FindControlsFile()), services.CanHideDisplays(program)));
        List<DisplayChoice> choices = [];
        if (displays.HasPanel && displays.Own.Count > 0)
        {
            choices =
            [
                new(ScoreDisplay.Both, "Both", "Show Visual Pinball's score panel and the table's own display.", true, Choose),
                new(ScoreDisplay.Panel, "Visual Pinball's score panel", canHide
                    ? "Hide the display that the table draws. This works when you start the table from VPX Studio, and the table's file isn't changed."
                    : "Hide the display that the table draws. This needs a newer version of Visual Pinball.", canHide || displays.Shown == ScoreDisplay.Panel, Choose),
                new(ScoreDisplay.Table, "The table's own display", "Turn off Visual Pinball's score panel for this table.", true, Choose),
            ];
        }
        else if (displays.HasPanel && (table.Emulator is not null || table.RequiredRom is not null))
        {
            choices =
            [
                new(ScoreDisplay.Both, "Show Visual Pinball's score panel", "VPX Studio didn't find a score display that this table draws itself, so the panel may be the only one.", true, Choose),
                new(ScoreDisplay.Table, "Hide Visual Pinball's score panel", "Choose this if you can see the score twice anyway.", true, Choose),
            ];
        }

        _saved = displays.Shown;
        Choices = choices;
        Mark();
    }

    /// <summary>Shows what is saved as the one that is chosen.</summary>
    private void Mark()
    {
        _showing = true;
        foreach (var choice in Choices)
        {
            choice.IsChosen = choice.Shown == _saved;
        }

        _showing = false;
    }

    private void Choose(DisplayChoice choice)
    {
        if (!_showing && choice.Shown != _saved)
        {
            _ = SaveAsync(choice.Shown);
        }
    }

    private async Task SaveAsync(ScoreDisplay shown)
    {
        try
        {
            // Visual Pinball writes the table's settings file when a table closes, and would put back what it had.
            var saved = await Task.Run(() =>
            {
                if (services.IsVisualPinballRunning())
                {
                    return false;
                }

                TableDisplays.Save(table, shown);
                return true;
            });
            if (saved)
            {
                _saved = shown;
            }

            (IsError, Status) = saved
                ? (false, "Saved. It counts from the next time you start the table.")
                : (true, "Visual Pinball is running. Close it first, then choose again.");
        }
        catch (Exception error) when (error is InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            (IsError, Status) = (true, error is InvalidOperationException ? error.Message : $"The choice could not be saved: {error.Message}");
        }

        Mark();
    }
}
