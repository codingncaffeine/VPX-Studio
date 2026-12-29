using System.Collections.ObjectModel;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using VpxStudio.App.Services;

namespace VpxStudio.App.ViewModels;

/// <summary>A game without a backglass file, and where one can be had.</summary>
public sealed record BackglassRow(string Game, string Where);

/// <summary>The page of the maintenance window for the backglasses the player's tables lack.</summary>
public sealed partial class BackglassesViewModel : ObservableObject
{
    private readonly AppServices _services;

    public BackglassesViewModel(AppServices services)
    {
        _services = services;
        StartCommand = new AsyncRelayCommand(() => _services.Backglasses.StartAsync(), () => !IsRunning && CanFetch);
        StopCommand = new RelayCommand(() => _services.Backglasses.Stop());
        _services.Backglasses.Changed += () => Dispatcher.UIThread.Post(Show);
        Show();
    }

    public ObservableCollection<BackglassRow> Rows { get; } = [];
    public IAsyncRelayCommand StartCommand { get; }
    public IRelayCommand StopCommand { get; }
    public int MostPerDay => BackglassQueue.MostPerDay;

    [ObservableProperty]
    public partial string Summary { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasStatus))]
    public partial string Status { get; set; } = "";

    public bool HasStatus => Status.Length > 0;

    [ObservableProperty]
    public partial bool IsError { get; set; }

    [ObservableProperty]
    public partial bool IsRunning { get; set; }

    /// <summary>True when a site the app can sign in to has a backglass for at least one of them.</summary>
    [ObservableProperty]
    public partial bool CanFetch { get; set; }

    /// <summary>How many the queue fetches in a day at most.</summary>
    public decimal? PerDay
    {
        get => _services.Backglasses.PerDay;
        set
        {
            if (value is { } number && (int)number != _services.Backglasses.PerDay)
            {
                _services.Backglasses.PerDay = (int)number;
                OnPropertyChanged();
            }
        }
    }

    /// <summary>Shows how things stand now: after the folder was read again, and whenever the queue has something to say.</summary>
    public void Show()
    {
        var queue = _services.Backglasses;
        var missing = queue.Missing();
        var there = missing.Count(one => one.Page is not null);
        Rows.Clear();
        foreach (var one in missing)
        {
            Rows.Add(new BackglassRow(one.Game.Name, one.Page is { } page ? "On " + (Core.Sites.KnownSites.ForUrl(page)?.Name ?? page.Host) : "Not on a site VPX Studio can fetch from"));
        }

        Summary = missing.Count == 0 ? "Every table of yours has a backglass file."
            : (missing.Count == 1 ? "1 of your tables has no backglass file" : $"{missing.Count} of your tables have no backglass file")
              + (there == 0 ? ", and the sites VPX Studio can sign in to have none for it."
                  : $". The sites VPX Studio can sign in to have one for {(there == missing.Count ? "all of them" : there.ToString(System.Globalization.CultureInfo.CurrentCulture))}. "
                    + "The site most of them are on hands out only a few files a day, so they are fetched a few a day, and the rest of the day's files stay free for tables.");
        (Status, IsError, IsRunning, CanFetch) = (queue.Status, queue.IsError, queue.IsRunning, there > 0);
        StartCommand.NotifyCanExecuteChanged();
    }
}

/// <summary>The window for looking after all tables at once. Each of its pages has a model of its own.</summary>
public sealed class MaintenanceViewModel(AppServices services)
{
    public FixAllViewModel FixAll { get; } = new(services);
    public BackglassesViewModel Backglasses { get; } = new(services);
}
