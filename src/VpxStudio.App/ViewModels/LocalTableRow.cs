using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using VpxStudio.App.Services;
using VpxStudio.Core.Library;
using VpxStudio.Core.Settings;

namespace VpxStudio.App.ViewModels;

/// <summary>A table on this computer, with the button that plays it.</summary>
public sealed partial class LocalTableRow : ObservableObject
{
    private readonly AppServices _services;
    private readonly LocalTable _table;

    public LocalTableRow(AppServices services, LocalTable table)
    {
        _services = services;
        _table = table;
        Setup = new MachineSetup(services) { Done = () => _services.RefreshLibrary() };
        PlayCommand = new AsyncRelayCommand(PlayAsync);
        FixCommand = new AsyncRelayCommand(() => _services.OpenSettings(SettingsTab.VisualPinball));
        ShowFolderCommand = new AsyncRelayCommand(() => _services.ShowFolder(_table.Folder));
        PreferencesCommand = new AsyncRelayCommand(() => _services.OpenPreferences(_table));
        AskRemoveCommand = new AsyncRelayCommand(AskRemoveAsync);
        ConfirmRemoveCommand = new AsyncRelayCommand(() => RemoveAsync(forGood: !_services.TrashAvailable));
        DeleteForGoodCommand = new AsyncRelayCommand(() => RemoveAsync(forGood: true));
        KeepCommand = new RelayCommand(() =>
        {
            IsConfirmingRemove = false;
            CanDeleteForGood = false;
        });
    }

    /// <summary>The offer to set the table's machine up, for one that takes no coins before that.</summary>
    public MachineSetup Setup { get; }

    public string TablePath => _table.TablePath;
    public string Name => _table.Name;
    /// <summary>Where the table is, and whether it has a backglass beside it.</summary>
    [ObservableProperty]
    public partial string Folder { get; set; } = "";

    /// <summary>Says where the table is and whether it has a backglass. Called again when the folder has been read again.</summary>
    public void ShowFiles(LocalTable table, BackglassDisplay display)
    {
        _ = Setup.CheckAsync(table);
        Folder = $"In \"{Path.GetFileName(table.Folder)}\"" + (table.HasBackglass ? ", with a backglass" : ", no backglass yet");

        // Visual Pinball has no key that shows a backglass: it is a display that is on or off in its settings, and
        // off until the user turns it on. A table whose backglass would not show says so; otherwise nothing is added.
        BackglassOff = table.HasBackglass && display == BackglassDisplay.Off;
        BackglassHint = BackglassOff
            ? "The backglass will not show yet: Visual Pinball's backglass display is turned off. To turn it on, open the in-game menu while playing (F12), then Display Settings, then Backglass Display."
            : null;
    }

    /// <summary>For a table whose backglass Visual Pinball is not set to show: that it will not show, and where to turn it on.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasBackglassHint))]
    public partial string? BackglassHint { get; set; }

    public bool HasBackglassHint => !string.IsNullOrEmpty(BackglassHint);

    /// <summary>True when the table has a backglass that Visual Pinball is not set to show.</summary>
    [ObservableProperty]
    public partial bool BackglassOff { get; set; }

    /// <summary>When the table was last played, for how long in all, and how many times.</summary>
    [ObservableProperty]
    public partial string Played { get; set; } = "";

    /// <summary>Shows the table's play history. Called again when the folder has been read again.</summary>
    public void ShowStats(LocalTable table) => Played = PlayedText.Long(table.Stats, _services.Now());

    /// <summary>What the table's own script says about its ROM, and whether that ROM is in the folder.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasRomText))]
    public partial string? RomText { get; set; }

    public bool HasRomText => !string.IsNullOrEmpty(RomText);

    /// <summary>True when the table asks for a ROM that is not in its folder.</summary>
    [ObservableProperty]
    public partial bool RomMissing { get; set; }

    /// <summary>Says which ROM file the table asks for. Called again when the folder has been read again.</summary>
    public void ShowRom(LocalTable table, RomCatalog emulator)
    {
        if (table.RequiredRom is not { } rom)
        {
            // No name is an answer too, when the script was read: the table needs no ROM, or chooses one itself.
            RomMissing = false;
            RomText = !table.ScriptRead ? null
                : table.Emulator is null ? "Needs no ROM. Its script runs the game itself, without an emulator."
                : "Uses a ROM, but its script picks the name from the table's own options, so it cannot be read here."
                  + (table.RomNames.Count > 0 ? $" Its folder has {string.Join(", ", table.RomNames.Select(name => name + ".zip"))}." : "");
            return;
        }

        var text = table.HasRequiredRom
            ? $"Asks for the ROM file {rom}.zip, which is in its folder."
            : $"Asks for the ROM file {rom}.zip, which is not in its folder."
              + (table.RomNames.Count > 0 ? $" The folder has {string.Join(", ", table.RomNames.Select(name => name + ".zip"))}." : "");
        var missing = !table.HasRequiredRom;
        var builtIn = table.Emulator is null || table.Emulator.Equals("VPinMAME", StringComparison.OrdinalIgnoreCase);

        // A script can name a ROM the emulator has never heard of, usually an old short name: no file will satisfy it.
        if (builtIn && emulator.Count > 0 && emulator.Find(rom) is null)
        {
            var like = emulator.NamedLike(rom).Take(3).Select(set => set.Id + ".zip").ToList();
            text += like.Count > 0
                ? $" The emulator knows no ROM by that name; this machine's are called {string.Join(", ", like)}."
                : " The emulator knows no ROM by that name.";
            missing = true;
        }

        if (!builtIn)
        {
            text += $" It runs on the {table.Emulator} emulator, not the one built into Visual Pinball.";
        }

        RomText = text;
        RomMissing = missing;
    }

    public IAsyncRelayCommand PlayCommand { get; }
    public IAsyncRelayCommand FixCommand { get; }
    public IAsyncRelayCommand ShowFolderCommand { get; }
    public IAsyncRelayCommand PreferencesCommand { get; }

    /// <summary>True for a table that runs a real machine's software, which has settings of its own.</summary>
    public bool HasMachine => _table.RequiredRom is not null && (_table.Emulator is null || _table.Emulator.Equals("VPinMAME", StringComparison.OrdinalIgnoreCase));

    public IAsyncRelayCommand AskRemoveCommand { get; }
    public IAsyncRelayCommand ConfirmRemoveCommand { get; }
    public IAsyncRelayCommand DeleteForGoodCommand { get; }
    public IRelayCommand KeepCommand { get; }

    /// <summary>True while the row asks whether the table should really go.</summary>
    [ObservableProperty]
    public partial bool IsConfirmingRemove { get; set; }

    /// <summary>What exactly would be removed, in words.</summary>
    [ObservableProperty]
    public partial string? RemovePrompt { get; set; }

    /// <summary>True after the trash refused the table, when deleting it for good is the only way left.</summary>
    [ObservableProperty]
    public partial bool CanDeleteForGood { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasStatus))]
    public partial string? Status { get; set; }

    public bool HasStatus => !string.IsNullOrEmpty(Status);

    [ObservableProperty]
    public partial bool IsError { get; set; }

    /// <summary>True when the settings need the Visual Pinball program before anything can be played.</summary>
    [ObservableProperty]
    public partial bool NeedsProgram { get; set; }

    private RemovalPlan? _removal;

    /// <summary>Works out what removing the table takes away and asks, in those words, whether to go ahead.</summary>
    private async Task AskRemoveAsync()
    {
        IsError = false;
        NeedsProgram = false;
        CanDeleteForGood = false;
        var root = _services.Settings.Read(settings => settings.TablesFolder);
        try
        {
            if (string.IsNullOrWhiteSpace(root))
            {
                throw new InvalidOperationException("This table is not in your Tables folder anymore.");
            }

            var plan = await Task.Run(() => TableRemoval.Plan(root, _table));
            _removal = plan;
            var where = _services.TrashAvailable ? "to the trash" : "for good: this system has no trash VPX Studio can use";
            var amount = $"{plan.Files} {(plan.Files == 1 ? "file" : "files")}, {Size(plan.Bytes)}";
            RemovePrompt = plan.WholeFolder
                ? $"Remove this table? The whole folder \"{Path.GetFileName(plan.Folder)}\" goes {where} ({amount}): the table, the ROMs in it, and your settings and scores for it."
                : $"Remove this table? Its file and the files named after it go {where} ({amount}). The folder holds other tables, so its ROMs and everything else stay.";
            Status = null;
            IsConfirmingRemove = true;
        }
        catch (Exception error) when (error is InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            IsError = true;
            Status = error is InvalidOperationException ? error.Message : $"The table's folder could not be read: {error.Message}";
        }
    }

    private async Task RemoveAsync(bool forGood)
    {
        var root = _services.Settings.Read(settings => settings.TablesFolder);
        if (_removal is not { } plan || string.IsNullOrWhiteSpace(root))
        {
            return;
        }

        IsConfirmingRemove = false;
        CanDeleteForGood = false;
        IsError = false;
        if (!_services.TryBeginPlaying())
        {
            IsError = true;
            Status = "Visual Pinball is running. Close it before removing a table.";
            return;
        }

        try
        {
            Status = "Removing…";
            var stuck = await Task.Run(() => TableRemoval.RemoveAsync(root, plan, forGood ? TableRemoval.DeleteForGoodAsync : _services.MoveToTrash));
            if (stuck is null)
            {
                Status = null;
                await _services.RefreshLibrary();
                return;
            }

            IsError = true;
            Status = forGood
                ? $"\"{Path.GetFileName(stuck)}\" could not be deleted. It may be open in another program."
                : $"\"{Path.GetFileName(stuck)}\" could not be moved to the trash. Nothing else was removed.";
            CanDeleteForGood = !forGood;
            await _services.RefreshLibrary();
        }
        finally
        {
            _services.EndPlaying();
        }
    }

    private static string Size(long bytes) => bytes switch
    {
        >= 1024L * 1024 * 1024 => $"{bytes / (1024.0 * 1024 * 1024):0.0} GB",
        >= 1024 * 1024 => $"{bytes / (1024.0 * 1024):0} MB",
        _ => $"{Math.Max(1, bytes / 1024)} KB",
    };

    private async Task PlayAsync()
    {
        IsError = false;
        NeedsProgram = false;
        var program = _services.Settings.Read(settings => settings.VisualPinballPath);
        if (!await Task.Run(() => program is not null && VpxInstall.IsProgram(program)))
        {
            IsError = true;
            NeedsProgram = true;
            Status = string.IsNullOrWhiteSpace(program)
                ? "Choose your Visual Pinball program first."
                : "The Visual Pinball program set in the settings is not there anymore.";
            return;
        }

        if (!_services.TryBeginPlaying())
        {
            IsError = true;
            Status = "Visual Pinball is already running. Close it to play another table.";
            return;
        }

        Status = "Playing. Close Visual Pinball to come back here.";
        var started = DateTime.UtcNow;
        try
        {
            var game = _services.Library.GameOf(_table.TablePath);
            var exitCode = await Task.Run(async () =>
            {
                // With an information file beside the table, Visual Pinball counts every play of it from now on.
                TableInfoFile.EnsureExists(_table.TablePath, game);
                var code = await _services.PlayTable(program!, _table.TablePath);
                var played = DateTime.UtcNow - started;
                if (code == 0 || played >= TimeSpan.FromSeconds(5))
                {
                    TableInfoFile.RecordPlay(_table.TablePath, _services.Now() - played, played);
                }

                return code;
            });

            // A program that is gone again within moments did not get as far as the table.
            var failed = exitCode != 0 && DateTime.UtcNow - started < TimeSpan.FromSeconds(5);
            IsError = failed;
            Status = failed ? $"Visual Pinball closed right away (exit code {exitCode})." : null;
            await _services.RefreshLibrary();
        }
        catch (InvalidOperationException error)
        {
            IsError = true;
            Status = error.Message;
        }
        finally
        {
            _services.EndPlaying();
        }
    }
}
