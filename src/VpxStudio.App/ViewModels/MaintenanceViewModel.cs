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
    public LeftoversViewModel Leftovers { get; } = new(services);
    public BackupsViewModel Backups { get; } = new(services);
    public EvenVolumeViewModel EvenVolume { get; } = new(services);
}

/// <summary>A big file that nothing uses, with a box to say whether it goes.</summary>
public sealed partial class LeftoverRow(VpxStudio.Core.Library.Leftover leftover, Action changed) : ObservableObject
{
    public VpxStudio.Core.Library.Leftover Leftover { get; } = leftover;
    public string Name => Path.GetFileName(Leftover.Path);
    public string Where => $"{MaintenanceText.Size(Leftover.Size)} · in \"{Path.GetFileName(Leftover.Path.Contains(Path.Combine("pinmame", "roms"), StringComparison.Ordinal) ? Path.GetFullPath(Path.Combine(Leftover.Path, "..", "..", "..")) : Path.GetDirectoryName(Leftover.Path)!)}\" · {Leftover.Why}";

    [ObservableProperty]
    public partial bool IsChosen { get; set; } = true;

    partial void OnIsChosenChanged(bool value) => changed();
}

/// <summary>The page of the maintenance window for big files in the table folders that nothing reads.</summary>
public sealed partial class LeftoversViewModel : ObservableObject
{
    private readonly AppServices _services;

    public LeftoversViewModel(AppServices services)
    {
        _services = services;
        TrashCommand = new AsyncRelayCommand(TrashAsync, () => _services.TrashAvailable && Rows.Any(row => row.IsChosen));
        _ = LookAsync();
    }

    public ObservableCollection<LeftoverRow> Rows { get; } = [];
    public IAsyncRelayCommand TrashCommand { get; }

    [ObservableProperty]
    public partial string Summary { get; set; } = "Looking through the table folders…";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasStatus))]
    public partial string Status { get; set; } = "";

    public bool HasStatus => Status.Length > 0;

    [ObservableProperty]
    public partial bool IsError { get; set; }

    /// <summary>What the button says: how much the chosen files take.</summary>
    [ObservableProperty]
    public partial string TrashText { get; set; } = "Move to the trash";

    public async Task LookAsync()
    {
        var (library, roms) = (_services.Library, _services.Roms);
        var found = await Task.Run(() => VpxStudio.Core.Library.Leftovers.Find(library, roms));
        Rows.Clear();
        foreach (var one in found)
        {
            Rows.Add(new LeftoverRow(one, Count));
        }

        Summary = found.Count == 0 ? "Nothing big is left over in your table folders."
            : (found.Count == 1 ? "1 big file" : $"{found.Count} big files") + $" in your table folders that Visual Pinball does not read, {MaintenanceText.Size(found.Sum(one => one.Size))} in all. "
              + "Look them over: a file you put there on purpose is yours to keep. What you leave checked goes to the trash, not away for good."
              + (_services.TrashAvailable ? "" : " This system has no trash that VPX Studio can use, so remove them yourself.");
        Count();
    }

    private void Count()
    {
        var chosen = Rows.Where(row => row.IsChosen).ToList();
        TrashText = chosen.Count == 0 ? "Move to the trash" : $"Move {MaintenanceText.Size(chosen.Sum(row => row.Leftover.Size))} to the trash";
        TrashCommand.NotifyCanExecuteChanged();
    }

    private async Task TrashAsync()
    {
        var (moved, kept) = (0, 0);
        foreach (var row in Rows.Where(row => row.IsChosen).ToList())
        {
            if (await Task.Run(() => _services.MoveToTrash(row.Leftover.Path)))
            {
                moved++;
            }
            else
            {
                kept++;
            }
        }

        await LookAsync();
        (IsError, Status) = (kept > 0, (moved == 1 ? "1 file was moved to the trash" : $"{moved} files were moved to the trash")
            + (kept == 0 ? "." : kept == 1 ? ", and 1 could not be moved." : $", and {kept} could not be moved."));
        await _services.RefreshLibrary();
    }
}

/// <summary>A backup, with the button that puts it back.</summary>
public sealed class BackupRow(VpxStudio.Core.Library.BackupInfo backup, Func<VpxStudio.Core.Library.BackupInfo, Task> restore)
{
    public string When { get; } = backup.Made.ToString("f", System.Globalization.CultureInfo.CurrentCulture);
    public string Details { get; } = (backup.Tables == 1 ? "1 table" : $"{backup.Tables} tables") + " · " + MaintenanceText.Size(backup.Size);
    public IAsyncRelayCommand RestoreCommand { get; } = new AsyncRelayCommand(() => restore(backup));
}

/// <summary>The page of the maintenance window for backups of every table's scores and settings.</summary>
public sealed partial class BackupsViewModel : ObservableObject
{
    private readonly AppServices _services;

    public BackupsViewModel(AppServices services)
    {
        _services = services;
        CreateCommand = new AsyncRelayCommand(CreateAsync);
        ShowFolderCommand = new AsyncRelayCommand(() => _services.ShowFolder(Directory.CreateDirectory(_services.BackupsFolder).FullName));
        _ = ShowAsync();
    }

    public ObservableCollection<BackupRow> Rows { get; } = [];
    public IAsyncRelayCommand CreateCommand { get; }
    public IAsyncRelayCommand ShowFolderCommand { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasStatus))]
    public partial string Status { get; set; } = "";

    public bool HasStatus => Status.Length > 0;

    [ObservableProperty]
    public partial bool IsError { get; set; }

    private async Task ShowAsync()
    {
        var folder = _services.BackupsFolder;
        var found = await Task.Run(() => VpxStudio.Core.Library.TableBackup.List(folder));
        Rows.Clear();
        foreach (var one in found)
        {
            Rows.Add(new BackupRow(one, RestoreAsync));
        }
    }

    private async Task<VpxStudio.Core.Library.BackupInfo?> MakeAsync()
    {
        var (library, folder, now) = (_services.Library, _services.BackupsFolder, _services.Now());
        return await Task.Run(() => VpxStudio.Core.Library.TableBackup.Create(library, folder, now));
    }

    private async Task CreateAsync()
    {
        try
        {
            var made = await MakeAsync();
            (IsError, Status) = (false, made is null ? "There is nothing to back up yet: no table has been played or changed."
                : $"Backed up the scores and settings of {(made.Tables == 1 ? "1 table" : $"{made.Tables} tables")}.");
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            (IsError, Status) = (true, $"The backup could not be made: {error.Message}");
        }

        await ShowAsync();
    }

    private async Task RestoreAsync(VpxStudio.Core.Library.BackupInfo backup)
    {
        if (!_services.TryBeginWork("putting a backup back"))
        {
            (IsError, Status) = (true, _services.WhyBusy("A table is running. Close it first."));
            return;
        }

        try
        {
            if (await Task.Run(_services.IsVisualPinballRunning))
            {
                (IsError, Status) = (true, "Visual Pinball is running. Close it first: a machine writes its memory when it is turned off, and would undo this.");
                return;
            }

            // How things are now is kept first, so that putting a backup back can be undone the same way.
            await MakeAsync();
            var library = _services.Library;
            var tables = await Task.Run(() => VpxStudio.Core.Library.TableBackup.Restore(backup.Path, library));
            (IsError, Status) = (false, $"Put back the scores and settings of {(tables == 1 ? "1 table" : $"{tables} tables")}. How they were before is in the backup made just now.");
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            (IsError, Status) = (true, $"The backup could not be put back: {error.Message}");
        }
        finally
        {
            _services.EndPlaying();
        }

        await ShowAsync();
        await _services.RefreshLibrary();
    }
}

/// <summary>Words the pages of the maintenance window share.</summary>
internal static class MaintenanceText
{
    /// <summary>A size the way a person says it: "18.6 GB", "312 MB".</summary>
    public static string Size(long bytes) => bytes >= 1L << 30
        ? (bytes / (double)(1L << 30)).ToString("0.0", System.Globalization.CultureInfo.CurrentCulture) + " GB"
        : Math.Max(1, bytes >> 20).ToString(System.Globalization.CultureInfo.CurrentCulture) + " MB";
}

/// <summary>A table whose machine has been heard, and what would make it as loud as the others.</summary>
public sealed partial class VolumeRow(VpxStudio.Core.Library.VolumeAdvice advice) : ObservableObject
{
    public VpxStudio.Core.Library.VolumeAdvice Advice { get; } = advice;
    public string Name => Advice.Table.Name;

    /// <summary>How it compares, in the words a listener would use.</summary>
    public string How { get; } = Math.Abs(advice.Decibels) < VpxStudio.Core.Library.EvenVolume.Noticeable ? "About as loud as most"
        : $"{(Math.Abs(advice.Decibels) >= 6 ? "Much " : Math.Abs(advice.Decibels) >= 3 ? "Clearly " : "A little ")}{(advice.Decibels > 0 ? "louder" : "softer")} than most";

    /// <summary>What would be done about it.</summary>
    [ObservableProperty]
    public partial string What { get; set; } = advice.Changes ? $"{advice.Now}% → {advice.Suggested}%" : $"{advice.Now}%";

    [ObservableProperty]
    public partial bool IsError { get; set; }
}

/// <summary>The page of the maintenance window that makes the tables alike in loudness.</summary>
public sealed partial class EvenVolumeViewModel : ObservableObject
{
    private readonly AppServices _services;

    public EvenVolumeViewModel(AppServices services)
    {
        _services = services;
        ApplyCommand = new AsyncRelayCommand(ApplyAsync, () => Rows.Any(row => row.Advice.Changes));
        _ = ShowAsync();
    }

    public ObservableCollection<VolumeRow> Rows { get; } = [];
    public IAsyncRelayCommand ApplyCommand { get; }

    [ObservableProperty]
    public partial string Summary { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasStatus))]
    public partial string Status { get; set; } = "";

    public bool HasStatus => Status.Length > 0;

    [ObservableProperty]
    public partial bool IsError { get; set; }

    private async Task ShowAsync()
    {
        var (library, log, settings) = (_services.Library, _services.Loudness, _services.FindControlsFile());
        var advice = await Task.Run(() => VpxStudio.Core.Library.EvenVolume.Advise(library, log, settings));
        Rows.Clear();
        foreach (var one in advice)
        {
            Rows.Add(new VolumeRow(one));
        }

        var listens = _services.Settings.Read(settings => settings.ShowLive) == true;
        var changes = advice.Count(one => one.Changes);
        Summary = "How loud a machine is gets measured while you play its table, from the music, speech and effects of your own games. "
            + (advice.Count == 0
                ? "Once two of your tables have been played for a while, they are compared here."
                : (advice.Count == 1 ? "1 table has" : $"{advice.Count} tables have") + " been measured so far, and "
                    + (changes == 0 ? "they are about as loud as each other." : changes == 1 ? "1 of them stands out." : $"{changes} of them stand out.")
                    + " The others are measured the next time you play them.")
            + (listens ? "" : " This needs \"Show achievements while I play\" in the settings, which is off.");
        ApplyCommand.NotifyCanExecuteChanged();
    }

    private async Task ApplyAsync()
    {
        if (!_services.TryBeginWork("changing the volume of your tables"))
        {
            (IsError, Status) = (true, _services.WhyBusy("A table is running. Close it first."));
            return;
        }

        var (done, failed) = (0, 0);
        try
        {
            if (await Task.Run(_services.IsVisualPinballRunning))
            {
                (IsError, Status) = (true, "Visual Pinball is running. Close it first: a machine writes its levels when it is turned off, and would undo this.");
                return;
            }

            foreach (var row in Rows.Where(row => row.Advice.Changes).ToList())
            {
                try
                {
                    await Task.Run(() => VpxStudio.Core.Library.EvenVolume.Apply(row.Advice));
                    done++;
                }
                catch (Exception error) when (error is InvalidOperationException or IOException or UnauthorizedAccessException)
                {
                    (row.IsError, row.What) = (true, error.Message);
                    failed++;
                }
            }
        }
        finally
        {
            _services.EndPlaying();
        }

        var kept = Rows.Where(row => row.IsError).ToList();
        await ShowAsync();
        foreach (var row in kept)
        {
            if (Rows.FirstOrDefault(now => now.Advice.Table.TablePath == row.Advice.Table.TablePath) is { } now)
            {
                (now.IsError, now.What) = (true, row.What);
            }
        }

        (IsError, Status) = (failed > 0, (done == 1 ? "1 table was set" : $"{done} tables were set")
            + (failed == 0 ? ". You can change any of them in a table's Preferences." : failed == 1 ? ", and 1 could not be. Its line says why." : $", and {failed} could not be. Their lines say why."));
    }
}
