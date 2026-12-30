using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using VpxStudio.App.Services;

namespace VpxStudio.App.ViewModels;

/// <summary>One line of the list: a table, what will be done for it, and how that went.</summary>
public sealed partial class FixRow(PlannedFix fix) : ObservableObject
{
    public PlannedFix Fix { get; } = fix;
    public string Table => Fix.Table.Name;
    public string What => Fix.What;

    /// <summary>Empty while it waits, then "Working…", "Done", or why it did not work.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasState))]
    public partial string State { get; set; } = "";

    public bool HasState => State.Length > 0;

    [ObservableProperty]
    public partial bool IsDone { get; set; }

    [ObservableProperty]
    public partial bool IsError { get; set; }
}

/// <summary>
/// The window that puts right, on all tables at once, what takes one press on each table's own page. It shows what it
/// is about to do first, and nothing happens before the player says so.
/// </summary>
public sealed partial class FixAllViewModel : ObservableObject
{
    private readonly AppServices _services;
    private CancellationTokenSource? _running;

    public FixAllViewModel(AppServices services)
    {
        _services = services;
        foreach (var fix in TableFixes.Plan(services.Library, services.Ready))
        {
            Rows.Add(new FixRow(fix));
        }

        StartCommand = new AsyncRelayCommand(StartAsync, () => !IsRunning && Rows.Any(row => !row.IsDone));
        StopCommand = new RelayCommand(() => _running?.Cancel());
        Summary = Rows.Count == 0 ? "There is nothing to put right." : Count(Rows.Count) + " on " + Tables(Rows.Select(row => row.Fix.Table.TablePath).Distinct().Count())
            + ". Each one is what a press on the table's own page would do, and the files as they were are kept.";
    }

    public ObservableCollection<FixRow> Rows { get; } = [];
    public IAsyncRelayCommand StartCommand { get; }
    public IRelayCommand StopCommand { get; }

    [ObservableProperty]
    public partial string Summary { get; set; }

    [ObservableProperty]
    public partial bool IsRunning { get; set; }

    [ObservableProperty]
    public partial bool IsError { get; set; }

    private static string Count(int things) => things == 1 ? "1 thing to put right" : $"{things} things to put right";

    private static string Tables(int tables) => tables == 1 ? "1 table" : $"{tables} tables";

    private async Task StartAsync()
    {
        IsError = false;
        if (!_services.TryBeginWork("putting things right on your tables"))
        {
            (IsError, Summary) = (true, _services.WhyBusy("A table is running. Close it first."));
            return;
        }

        using var running = new CancellationTokenSource();
        _running = running;
        IsRunning = true;
        StartCommand.NotifyCanExecuteChanged();
        var (done, failed) = (0, 0);
        try
        {
            if (await Task.Run(_services.IsVisualPinballRunning))
            {
                (IsError, Summary) = (true, "Visual Pinball is running. Close it first.");
                return;
            }

            foreach (var row in Rows.Where(row => !row.IsDone).ToList())
            {
                if (running.IsCancellationRequested)
                {
                    break;
                }

                (row.IsError, row.State) = (false, "Working…");
                try
                {
                    await Task.Run(() => TableFixes.ApplyAsync(_services, row.Fix, running.Token), CancellationToken.None);
                    (row.IsDone, row.State) = (true, "Done");
                    done++;
                }
                catch (OperationCanceledException)
                {
                    row.State = "";
                }
                catch (InvalidOperationException error)
                {
                    (row.IsError, row.State) = (true, error.Message);
                    failed++;
                }
            }

            Summary = (done == 1 ? "1 thing was put right" : $"{done} things were put right")
                + (failed == 0 ? "." : failed == 1 ? ", and 1 could not be. Its line says why." : $", and {failed} could not be. Their lines say why.")
                + (running.IsCancellationRequested ? " The rest was left as it is." : "");
        }
        finally
        {
            _running = null;
            IsRunning = false;
            _services.EndPlaying();
            StartCommand.NotifyCanExecuteChanged();
        }

        await _services.RefreshLibrary();
    }
}
