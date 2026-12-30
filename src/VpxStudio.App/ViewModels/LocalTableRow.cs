using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using VpxStudio.App.Services;
using VpxStudio.Core.Firmware;
using VpxStudio.Core.Catalog;
using VpxStudio.Core.Library;
using VpxStudio.Core.Online;
using VpxStudio.Core.Play;
using VpxStudio.Core.Recording;
using VpxStudio.Core.Settings;
using VpxStudio.Core.Vpx;

namespace VpxStudio.App.ViewModels;

/// <summary>One thing to look at before playing, with the button that fixes it when there is one.</summary>
public sealed record ReadyItem(string Text, string? FixText, IAsyncRelayCommand? FixCommand)
{
    public bool HasFix => FixCommand is not null;

    /// <summary>Opens the page where the user finds what the fix needs, when there is one.</summary>
    public IAsyncRelayCommand? PageCommand { get; init; }

    public bool HasPage => PageCommand is not null;
}

/// <summary>One of the player's own best scores on a table.</summary>
public sealed class HighScoreRow(int place, HighScore score, DateTimeOffset now)
{
    public string Place { get; } = place.ToString(System.Globalization.CultureInfo.CurrentCulture);
    public string Score { get; } = score.Score.ToString("N0", System.Globalization.CultureInfo.CurrentCulture);
    public string When { get; } = PlayedText.When(score.At, now);
    public bool IsFirst { get; } = place == 1;
}

/// <summary>A table on this computer, with the button that plays it.</summary>
public sealed partial class LocalTableRow : ObservableObject
{
    private readonly AppServices _services;
    private LocalTable _table;

    public LocalTableRow(AppServices services, LocalTable table)
    {
        _services = services;
        _table = table;
        Setup = new MachineSetup(services) { Done = () => _services.RefreshLibrary() };
        PlayCommand = new AsyncRelayCommand(PlayAsync);
        PutAwayCommand = new RelayCommand(() => LastGame = null);
        FixCommand = new AsyncRelayCommand(() => _services.OpenSettings(SettingsTab.VisualPinball));
        ShowFolderCommand = new AsyncRelayCommand(() => _services.ShowFolder(_table.Folder));
        PreferencesCommand = new AsyncRelayCommand(async () =>
        {
            await _services.OpenPreferences(_table);
            await _services.RefreshLibrary();
        });
        MatchCommand = new AsyncRelayCommand(() => _services.OpenMatch([_table]));
        NotesCommand = new RelayCommand(() => ShowsNotes = !ShowsNotes);
        FavoriteCommand = new AsyncRelayCommand(ToggleFavoriteAsync);
        PrimaryCommand = new AsyncRelayCommand(MakePrimaryAsync);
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

    /// <summary>What happened in the game that was just played, until the user puts it away or plays again.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasLastGame))]
    public partial PlayCard? LastGame { get; set; }

    public bool HasLastGame => LastGame is not null;
    public IRelayCommand PutAwayCommand { get; }

    private static readonly TimeSpan LiveInterval = TimeSpan.FromMilliseconds(150);

    public string TablePath => _table.TablePath;
    public string Name => _table.Name;
    /// <summary>Where the table is, and whether it has a backglass beside it.</summary>
    [ObservableProperty]
    public partial string Folder { get; set; } = "";

    /// <summary>Says where the table is and whether it has a backglass. Called again when the folder has been read again.</summary>
    public void ShowFiles(LocalTable table, BackglassDisplay display)
    {
        _table = table;
        _ = Setup.CheckAsync(table);
        _ = ShowSoundSetAsync();
        _ = ShowDisplayColorsAsync();
        IsFavorite = table.IsFavorite;
        VersionText = _services.Library.VersionOf(table.TablePath) is { IsNewer: true } version
            ? $"A newer version is out: {version.File.Version}" + (version.File.Authors is [var author, ..] ? $" by {author}" : "") + $". You have {version.Installed}."
            : null;
        Folder = $"In \"{Path.GetFileName(table.Folder)}\"" + (table.HasBackglass ? ", with a backglass file" : ", no backglass file yet");

        // Visual Pinball has no key that shows a backglass: it is a display that is on or off in its settings, and
        // off until the user turns it on. A table whose backglass would not show says so; otherwise nothing is added.
        BackglassOff = table.HasBackglass && display == BackglassDisplay.Off;
        BackglassHint = BackglassOff
            ? "The backglass will not show yet: Visual Pinball's backglass display is turned off. To turn it on, open the in-game menu while playing (F12), then Display Settings, then Backglass Display."
            : null;
    }

    /// <summary>The sound set of the table's machine, or null when it has none.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSoundSet), nameof(SoundSetText))]
    public partial SoundSet? SoundSet { get; private set; }

    public bool HasSoundSet => SoundSet is not null;
    public string SoundSetText => SoundSet is { IsOn: true } ? "Turn off sound set" : "Turn on sound set";

    private async Task ShowSoundSetAsync()
    {
        var table = _table;
        var found = await Task.Run(() => VpxStudio.Core.Library.SoundSet.Find(table));
        if (table == _table)
        {
            SoundSet = found;
        }
    }

    [RelayCommand]
    private async Task SwitchSoundSetAsync()
    {
        try
        {
            SoundSet = await Task.Run(() => _services.SwitchSoundSet(_table));
            (IsError, Status) = (false, SoundSet is { IsOn: true } ? "The sound set is on. It plays from the next time you start the table."
                : "The sound set is off, and the machine's own sound is back. You can turn it on again at any time.");
            await _services.RefreshLibrary();
        }
        catch (InvalidOperationException error)
        {
            (IsError, Status) = (true, error.Message);
        }
    }

    /// <summary>The colors that were added for the machine's score display, or null when there are none.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasDisplayColors), nameof(DisplayColorsText), nameof(HasOldColors))]
    public partial DisplayColors? DisplayColors { get; private set; }

    public bool HasDisplayColors => DisplayColors is { CanLoad: true };
    public string DisplayColorsText => DisplayColors is { IsOn: true } ? "Turn off display colors" : "Turn on display colors";

    /// <summary>True when the only colors there are can't be loaded, so there is nothing to turn on or off.</summary>
    public bool HasOldColors => DisplayColors is { CanLoad: false };

    private async Task ShowDisplayColorsAsync()
    {
        var table = _table;
        var found = await Task.Run(() => VpxStudio.Core.Library.DisplayColors.Find(table));
        if (table == _table)
        {
            DisplayColors = found;
        }
    }

    [RelayCommand]
    private async Task SwitchDisplayColorsAsync()
    {
        try
        {
            DisplayColors = await Task.Run(() => _services.SwitchDisplayColors(_table));
            (IsError, Status) = (false, DisplayColors is { IsOn: true } ? "The display colors are on. They show from the next time you start the table."
                : "The display colors are off, and the score display looks the way the machine made it. You can turn them on again at any time.");
        }
        catch (InvalidOperationException error)
        {
            (IsError, Status) = (true, error.Message);
            await ShowDisplayColorsAsync();
        }
    }

    /// <summary>Says that a newer version of the table is out, when there is one.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasVersionText))]
    public partial string? VersionText { get; set; }

    public bool HasVersionText => VersionText is not null;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FavoriteText))]
    public partial bool IsFavorite { get; set; }

    public string FavoriteText => IsFavorite ? "★ Favorite" : "☆ Favorite";

    /// <summary>Marks the table as a favorite, or takes the mark away. It is kept in the file beside the table that other frontends read too.</summary>
    public IAsyncRelayCommand FavoriteCommand { get; }

    /// <summary>True for the primary one of several tables of the game.</summary>
    [ObservableProperty]
    public partial bool IsPrimary { get; set; }

    /// <summary>True when another table of the game is the primary one.</summary>
    [ObservableProperty]
    public partial bool OffersPrimary { get; set; }

    /// <summary>Makes this the primary table of its game: the page shows it first, with its pictures, video and authors.</summary>
    public IAsyncRelayCommand PrimaryCommand { get; }

    private Task MakePrimaryAsync()
    {
        var (path, game, now) = (_table.TablePath, _services.Library.GameOf(_table.TablePath), _services.Now());
        return ChangeInfoAsync(() => TableInfoFile.SetPrimary(path, game, now));
    }

    public IRelayCommand NotesCommand { get; }

    /// <summary>Asks which game the table is.</summary>
    public IAsyncRelayCommand MatchCommand { get; }

    private Task ToggleFavoriteAsync()
    {
        var (path, favorite) = (_table.TablePath, !IsFavorite);
        var game = _services.Library.GameOf(path);
        return ChangeInfoAsync(() => TableInfoFile.SetFavorite(path, game, favorite));
    }

    /// <summary>Changes what is kept in the file beside the table, and shows it.</summary>
    private async Task ChangeInfoAsync(Action change)
    {
        try
        {
            await Task.Run(change);
            IsError = false;
            Status = null;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            IsError = true;
            Status = $"This could not be saved beside the table: {error.Message}";
            return;
        }

        await _services.RefreshLibrary();
    }

    /// <summary>What the table's own file says about it, a line for each thing.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasAbout))]
    public partial IReadOnlyList<FactRow> About { get; set; } = [];

    public bool HasAbout => About.Count > 0;

    /// <summary>The description and the rules its author wrote into it. They can be long, so they are opened on request.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNotes))]
    public partial IReadOnlyList<FactRow> Notes { get; set; } = [];

    public bool HasNotes => Notes.Count > 0;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NotesText))]
    public partial bool ShowsNotes { get; set; }

    public string NotesText => ShowsNotes ? "Hide the author's notes" : "Show the author's notes";

    private (string Path, DateTime Written)? _aboutFor;

    /// <summary>Reads what the table's file says about itself, unless that was read before.</summary>
    public async Task ShowAboutAsync()
    {
        var path = _table.TablePath;
        var (details, written) = await Task.Run(() =>
        {
            var stamp = File.GetLastWriteTimeUtc(path);
            return (_aboutFor == (path, stamp) ? null : VpxFile.ReadDetails(path), stamp);
        });
        if (details is null)
        {
            return;
        }

        _aboutFor = (path, written);
        var culture = System.Globalization.CultureInfo.CurrentCulture;
        var about = new List<FactRow> { new("File", _table.FileName) };
        void Add(List<FactRow> to, string label, string? text)
        {
            if (!string.IsNullOrWhiteSpace(text))
            {
                to.Add(new FactRow(label, text));
            }
        }

        Add(about, "Size", details.Bytes > 0 ? Size(details.Bytes) : null);
        Add(about, "Author", details.Author);
        Add(about, "Release", details.Released);
        Add(about, "Last saved", details.Saved?.ToString("D", culture));
        Add(about, "About it", details.Blurb);
        About = about;
        var notes = new List<FactRow>();
        Add(notes, "Description", details.Description);
        Add(notes, "Rules", details.Rules);
        Notes = notes;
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

    /// <summary>How many of the player's own scores are shown.</summary>
    private const int MostScores = 5;

    /// <summary>The player's own best scores on the table. Empty until a game with a score has been played.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasHighScores))]
    public partial IReadOnlyList<HighScoreRow> HighScores { get; set; } = [];

    public bool HasHighScores => HighScores.Count > 0;

    /// <summary>Shows the player's own best scores. Called again when the folder has been read again.</summary>
    public async Task ShowScoresAsync()
    {
        var table = _table;
        var scores = await Task.Run(() => _services.ScoresOf(table));
        var now = _services.Now();
        HighScores = scores.Take(MostScores).Select((score, index) => new HighScoreRow(index + 1, score, now)).ToList();
    }

    /// <summary>What the table's own script says about its ROM, and whether that ROM is in the folder.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasRomText))]
    public partial string? RomText { get; set; }

    public bool HasRomText => !string.IsNullOrEmpty(RomText);

    /// <summary>True when the table asks for a ROM that is not in its folder.</summary>
    [ObservableProperty]
    public partial bool RomMissing { get; set; }

    /// <summary>The ROM the table asks for, as the list of ROMs has it: a download that is started here is followed there too, and the other way around.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(OffersRom), nameof(PlaceForRom), nameof(HasPlaceForRom))]
    public partial FileRow? RomFile { get; set; }

    partial void OnRomFileChanged(FileRow? value) => ShowReady(_report);

    /// <summary>True when the ROM the table asks for is in its folder.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(OffersRom), nameof(PlaceForRom), nameof(HasPlaceForRom))]
    public partial bool RomInstalled { get; set; }

    public bool OffersRom => !RomInstalled && RomFile is { CanDownload: true };

    /// <summary>Where to look for a ROM that the app cannot download itself.</summary>
    public OtherPlace? PlaceForRom => RomInstalled ? null : RomFile?.PlaceToLook;

    public bool HasPlaceForRom => PlaceForRom is not null;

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

        if (Vpmu.Is(table.Emulator))
        {
            // The check before playing says what VPMU needs. Which model's software the table is made for is worth knowing at any time.
            (RomMissing, RomText) = (false, Vpmu.SoftwareOf(rom) is { } software ? $"Needs the {software.ModelName} game code, version {software.Major}.{software.Minor:00}.0 (the game file {rom}.zip)." : null);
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

    /// <summary>"Ready to play", or that there is something to look at first. Null until the table has been looked over.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasReadyText))]
    public partial string? ReadyText { get; set; }

    public bool HasReadyText => ReadyText is not null;

    /// <summary>True when nothing was found that would spoil a game.</summary>
    [ObservableProperty]
    public partial bool IsReady { get; set; }

    /// <summary>What would spoil a game and is not said elsewhere on the row, with a button where the app can fix it.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<ReadyItem> ReadyItems { get; set; } = [];

    private ReadyReport? _report;

    /// <summary>Who made the machine.</summary>
    public string? Maker { get; set; }

    /// <summary>Says what was found when the table was looked over.</summary>
    public void ShowReady(ReadyReport? report)
    {
        _report = report;
        IsReady = report is { Issues.Count: 0 };
        ReadyText = report?.Issues.Count switch
        {
            null => null,
            0 => "Ready to play",
            1 => "Look at this before you play",
            var count => $"Look at these {count} things before you play",
        };

        var items = new List<ReadyItem>();
        foreach (var issue in report?.Issues ?? [])
        {
            switch (issue)
            {
                case ReadyIssue.Rom when report!.OtherRom is { } rom:
                    items.Add(Item($"{rom}.zip is a ROM for the same machine. VPX Studio can make the table use it by putting a corrected script beside the table. The table's own file stays as it is.",
                        $"Use {rom}.zip", "The table uses the ROM in its folder now.", _ => TableScript.UseRom(_table.TablePath, rom, _services.Now())));
                    break;
                case ReadyIssue.MisreadChip:
                    items.Add(Item($"{_table.RequiredRom}.zip has an old copy of a chip with one wrong byte in it. The emulator no longer accepts that copy, so the machine won't start. VPX Studio can add a corrected copy to the ROM file.",
                        "Correct the chip", "The ROM has the corrected chip now.", _ =>
                        {
                            _services.CorrectRom(_table.RequiredRom!, _table.Folder);
                        }));
                    break;
                case ReadyIssue.NoSound or ReadyIssue.WontStart:
                    var get = RomFile is { CanDownload: true } file ? file.DownloadCommand : RomFile?.PlaceToLook?.Command;
                    items.Add(new ReadyItem(issue == ReadyIssue.WontStart && report!.FailedFirstRun
                            ? "VPX Studio started this machine once without a window, and it did not start. Its ROM may be damaged, or made for another version of the emulator."
                            : issue == ReadyIssue.WontStart
                            ? $"{_table.RequiredRom}.zip has the right name, but the emulator can't use it because files in it are missing or are the wrong version. The machine won't start."
                            : $"{_table.RequiredRom}.zip is missing sound files, so the game will be silent. Some sites leave files out of a ROM or split it into parts. A complete copy has the sound too.",
                        get is null ? null : "Get a complete copy", get));
                    break;
                case ReadyIssue.Emulator when Vpmu.Is(_table.Emulator):
                    items.Add(new ReadyItem("This table runs on VPMU, a free emulator for newer machines that Visual Pinball doesn't come with. VPX Studio can download it and add it to Visual Pinball.",
                        "Install VPMU", new AsyncRelayCommand(() => InstallAsync("Starting the download…", async (progress, _) =>
                        {
                            var version = await _services.InstallNewestVpmuAsync(progress);
                            return $"VPMU {version} is installed.";
                        }))));
                    break;
                case ReadyIssue.Sandbox:
                    items.Add(new ReadyItem("VPMU runs this game inside bubblewrap, which isn't installed on this computer. You'll find it in your system's software manager under the name bubblewrap.", null, null));
                    break;
                case ReadyIssue.GameFile when report!.UpdateFile is { } update:
                    var from = _table.RequiredRom!;
                    items.Add(new ReadyItem($"\"{Path.GetFileName(update)}\" in this table's folder is the maker's update. VPMU can't run the game from the update itself, but VPX Studio can make the game file, {from}.zip, from it."
                        + (Vpmu.UpdateFor(from)?.FetchesPlayer == true ? AppServices.FetchesPlayer : ""),
                        "Make the game file", new AsyncRelayCommand(() => MakeGameAsync(from, update))));
                    break;
                case ReadyIssue.GameFile when Vpmu.UpdateFor(_table.RequiredRom!) is { } needs:
                    var asked = _table.RequiredRom!;
                    items.Add(new ReadyItem((report!.GameFileVerdict is { } said ? $"VPMU has looked into {asked}.zip and can't run it. It says: \"{said}\". " : $"VPMU needs a game file called {asked}.zip. ")
                        + $"VPX Studio can make it from the maker's update {needs.Label}, which is on the maker's website. It has to be exactly that version. "
                        + "Once it is in your Downloads folder, VPX Studio offers to make the game file from it at the bottom of the window."
                        + (needs.FetchesPlayer ? AppServices.FetchesPlayer : ""),
                        "Choose the update…", new AsyncRelayCommand(() => MakeGameAsync(asked, null)))
                    {
                        PageCommand = new AsyncRelayCommand(() => OpenCardImagesAsync(needs.Page, asked)),
                    });
                    break;
                case ReadyIssue.GameFile when Vpmu.IsLocked(_table.RequiredRom!):
                    items.Add(new ReadyItem($"VPMU needs a game file called {_table.RequiredRom}.zip. The maker's update for this game is encrypted, so VPX Studio can't make the game file from it. If you have the key, open VPMU's own program and use \"Add a game\", which asks you for it.", null, null));
                    break;
                case ReadyIssue.GameFile when report!.IsCardImage:
                    var named = _table.RequiredRom!;
                    items.Add(new ReadyItem($"{named}.zip is the machine's SD card image under the game file's name. VPMU can't run a game from the image itself, but VPX Studio can make the game file from it.",
                        "Make the game file", new AsyncRelayCommand(() => MakeGameAsync(named, Path.Combine(_table.Folder, "pinmame", "roms", named + ".zip")))));
                    break;
                case ReadyIssue.GameFile when report!.GameFileVerdict is { } verdict:
                    var checkedFile = _table.RequiredRom!;
                    items.Add(new ReadyItem($"VPMU has looked into {checkedFile}.zip and can't run it. It says: \"{verdict}\". Make the game file again from the machine's SD card image"
                        + (Vpmu.SoftwareOf(checkedFile) is { } needed ? $", the one of {needed}." : "."),
                        "Choose the card image…", new AsyncRelayCommand(() => MakeGameAsync(checkedFile, null)))
                    {
                        PageCommand = Vpmu.CardImagesOf(Maker) is { } images ? new AsyncRelayCommand(() => OpenCardImagesAsync(images, checkedFile)) : null,
                    });
                    break;
                case ReadyIssue.GameFile:
                    var wanted = _table.RequiredRom!;
                    var model = Vpmu.SoftwareOf(wanted);
                    items.Add(new ReadyItem((model is null ? "" : $"Get the SD card image of {model}"
                                + (model.NameHint is { } hint ? $". Its file name has \"{hint}\" in it. " : ". ")
                                + "Another model's image, or another version's, makes a different game file. ")
                        + (report!.IsUpdatePackage
                            ? $"{wanted}.zip is the maker's update for a USB stick, and VPMU can't run a game from that. "
                            : $"VPMU needs a game file called {wanted}.zip. ")
                        + "VPX Studio can make it from the machine's full SD card image, which you can get from the maker's website. Its name usually ends in .sdcard.raw.zip. "
                        + "Once it is in your Downloads folder, VPX Studio offers to make the game file from it at the bottom of the window.",
                        "Choose the card image…", new AsyncRelayCommand(() => MakeGameAsync(wanted, null)))
                    {
                        PageCommand = Vpmu.CardImagesOf(Maker) is { } page ? new AsyncRelayCommand(() => OpenCardImagesAsync(page, wanted)) : null,
                    });
                    break;
                case ReadyIssue.Emulator:
                    items.Add(new ReadyItem($"This table needs the {_table.Emulator} emulator, which Visual Pinball doesn't have on this computer. The machine will not start.", null, null));
                    break;
                case ReadyIssue.SeveralCoins:
                    items.Add(Item($"One credit takes {report!.Coins} coins, so the first coin seems to do nothing.",
                        "Make it one coin", "One coin buys a credit now.", program => Change(program, machine => machine.OneCoinForCredit())));
                    break;
                case ReadyIssue.Quiet:
                    items.Add(Item(report!.Silent ? "The machine's volume is at zero, so it makes no sound." : "The machine's volume is so low that you may not hear it.",
                        "Turn it up", "The volume is turned up.", program => Change(program, machine => machine.AudibleVolume())));
                    break;
                case ReadyIssue.SoftSound:
                    items.Add(Item($"The emulator plays this machine's sound at {report!.SoundAt}% of what it could, so it is much quieter than your other tables. Machines of its age had a volume knob inside and no setting for it.",
                        "Turn it up", "The machine's sound is turned up. You can change it under Preferences, on the Volume page.", _ => TableSound.TurnUp(_table)));
                    break;
                case ReadyIssue.SoftSoundSet:
                    items.Add(Item("Visual Pinball plays this table's sound set at a quarter of its volume, because it misreads the volume that the machine sends.",
                        "Play it at full volume", "The sound set plays at full volume now. You can change it under Preferences, on the Volume page.", _ => VpxStudio.Core.Library.SoundSet.Find(_table)?.PlayAtFull()));
                    break;
                case ReadyIssue.ScriptFix when report!.Fix is { } fix:
                    items.Add(Item("This table's script is known to have trouble outside Windows, and a corrected one is published. VPX Studio can put it beside the table. The table's own file stays as it is.",
                        "Get the corrected script", "The table uses the corrected script now.", _ => _services.InstallScriptFix(_table.TablePath, fix)));
                    break;
                case ReadyIssue.OldScript:
                    items.Add(Item("The corrected script beside this table was made for another version of it, and Visual Pinball would run it in place of the new one.",
                        "Remove the old script", "The table runs its own script again.", _ => TableScript.RemoveOurs(_table.TablePath)));
                    break;
                default:
                    // The ROM and the first setup have lines of their own on the row.
                    break;
            }
        }

        ReadyItems = items;
    }

    /// <summary>Makes the table's game file from a card image or an update: the one given, or one the user chooses.</summary>
    private async Task MakeGameAsync(string rom, string? image)
    {
        if ((image ?? await _services.PickGameSoftware()) is not { Length: > 0 } software)
        {
            return;
        }

        var (making, made, folder) = ($"Making {rom}.zip from \"{Path.GetFileName(software)}\". This can take a few minutes…", $"{rom}.zip is made and is in the table's folder.", _table.Folder);
        await InstallAsync(making, async (progress, say) =>
        {
            await _services.MakeGameFileAsync(software, rom, folder, progress, () => say.Report(making));
            return made;
        });

        // A new machine opens its own setup and starts no game until that is saved, so that is done along with it.
        if (!IsError)
        {
            var starting = new Progress<bool>(_ => Status = "Saving the machine's first-time setup. This takes about a minute…");
            if (await Task.Run(() => _services.SetUpAfterRomAsync(rom, folder, starting)))
            {
                Status = made + AppServices.OwnSetupToo;
                await _services.RefreshLibrary();
            }
            else if (Status != made)
            {
                Status = made;
            }
        }
    }

    /// <summary>Opens the maker's page of card images, and waits for the one the user downloads there.</summary>
    private async Task OpenCardImagesAsync(Uri page, string rom)
    {
        if (_services.Library.GameOf(_table.TablePath) is { } game)
        {
            await _services.Arrivals.WatchAsync(game, page, VpxStudio.Core.Install.InstallKind.Rom, rom);
        }

        await _services.OpenLink(page);
    }

    /// <summary>Installs something the table needs, says how it goes, and looks the table over again.</summary>
    /// <param name="starting">What is said until the work reports for itself.</param>
    /// <param name="work">The work, given where to report an install's stages and where to say anything else. It gives what is said when it is done.</param>
    private async Task InstallAsync(string starting, Func<IProgress<VpxInstallStage>, IProgress<string>, Task<string>> work)
    {
        NeedsProgram = false;
        IsError = false;
        if (!_services.TryBeginWork($"working on the files of \"{_table.Name}\""))
        {
            IsError = true;
            Status = _services.WhyBusy("Visual Pinball is running. Close it first.");
            return;
        }

        Status = starting;
        var working = true;
        var progress = new Progress<VpxInstallStage>(stage => Status = working ? VpmuViewModel.Describe(stage) : Status);
        var say = new Progress<string>(text => Status = working ? text : Status);
        try
        {
            var done = await Task.Run(() => _services.IsVisualPinballRunning() ? throw new VpxInstallException("Visual Pinball is running. Close it first.") : work(progress, say));
            working = false;
            Status = done;
        }
        catch (VpxInstallException error)
        {
            working = false;
            IsError = true;
            Status = error.Message;
        }
        finally
        {
            _services.EndPlaying();
        }

        await _services.RefreshLibrary();
    }

    private void Change(string? program, Func<MachineSettings, IReadOnlyDictionary<string, long>> wanted)
    {
        var machine = MachineSettings.Load(program, _table).Settings ?? throw new InvalidOperationException("The machine's settings could not be read.");
        machine.Save(wanted(machine), _services.Now());
    }

    private ReadyItem Item(string text, string fix, string done, Action<string?> work) => Item(text, fix, done, program =>
    {
        work(program);
        return Task.CompletedTask;
    });

    private ReadyItem Item(string text, string fix, string done, Func<string?, Task> work) => new(text, fix, new AsyncRelayCommand(() => FixAsync(done, work)));

    /// <summary>Makes one change to the table's files while Visual Pinball is closed, and looks the table over again.</summary>
    private async Task FixAsync(string done, Func<string?, Task> work)
    {
        IsError = false;
        NeedsProgram = false;
        Status = null;
        if (!_services.TryBeginWork($"working on the files of \"{_table.Name}\""))
        {
            IsError = true;
            Status = _services.WhyBusy("Visual Pinball is running. Close it first.");
            return;
        }

        try
        {
            var program = _services.Settings.Read(settings => settings.VisualPinballPath);
            var closed = await Task.Run(async () =>
            {
                if (_services.IsVisualPinballRunning())
                {
                    return false;
                }

                await work(program);
                return true;
            });
            IsError = !closed;
            Status = closed ? done : "Visual Pinball is running. Close it first.";
        }
        catch (Exception error) when (error is InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            IsError = true;
            Status = error is InvalidOperationException ? error.Message : $"The table's files could not be changed: {error.Message}";
        }
        finally
        {
            _services.EndPlaying();
        }

        await _services.RefreshLibrary();
    }

    public IAsyncRelayCommand PlayCommand { get; }
    public IAsyncRelayCommand FixCommand { get; }
    public IAsyncRelayCommand ShowFolderCommand { get; }
    public IAsyncRelayCommand PreferencesCommand { get; }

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
        if (!_services.TryBeginWork($"removing \"{_table.Name}\""))
        {
            IsError = true;
            Status = _services.WhyBusy("Visual Pinball is running. Close it before removing a table.");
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

    private LiveFeed? OpenFeed(string program, MachineRules rules)
    {
        if (_services.PrepareLive() is not null || _services.Settings.Read(settings => settings.ShowLive) != true)
        {
            return null;
        }

        try
        {
            return LiveFeed.Open(program, _table, Path.Combine(_services.WorkFolder, "live"), rules, rom => MachineGoals.Of(rom).SelectMany(goal => goal.Goal!.Pictures), records: GameRecording.Prepare(_table));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>Gets ready to record the game, if the player has chosen a key for that.</summary>
    private GameRecorder? OpenRecorder(string program, Action<RecordingNews> tell)
    {
        if (_services.Settings.Read(settings => settings.RecordingKey) is not { } key || _services.FindRecorder() is not { } source)
        {
            return null;
        }

        var folder = _services.RecordingFolder;
        _ = Task.Run(() => GameRecorder.Recover(folder));
        var options = _services.Settings.Read(settings => new RecordingOptions(folder, key, settings.RecordingLines, settings.RecordingQuality));
        return GameRecorder.Open(source, program, options, _table.Name, tell, _services.RecordingLog);
    }

    /// <summary>Shows what is unlocked while the table is played, until it is closed.</summary>
    private async Task FollowAsync(Task playing, PlaySession session, LiveFeed? feed, CatalogGame? game, string? release)
    {
        if (_services.Settings.Read(settings => settings.ShowLive) != true)
        {
            return;
        }

        var tellsChase = !_services.Settings.Read(settings => settings.HideChase);
        var wheel = VpxStudio.Core.Media.TableArt.Find(_table, VpxStudio.Core.Media.TableArt.Wheel);
        ChaseNews? chase = null;

        // Without scores of the player's own going online there is no place to take from anyone.
        var rivals = tellsChase && release is not null && _services.Outbox.IsOn ? _services.Online.RivalsAsync(release) : null;
        var saidOff = false;
        while (!playing.IsCompleted)
        {
            try
            {
                if (rivals is { IsCompletedSuccessfully: true })
                {
                    (session.Rivals, rivals) = (rivals.Result, null);
                }

                var reading = feed?.Read();
                var unlocked = session.Look(reading, _services.Plays, _services.UnlockLog, game, _services.Now());

                // It is said once the machine runs. Before that, the table is still loading.
                if (!saidOff && reading is not null && session.RuleChanges.Count > 0)
                {
                    saidOff = true;
                    var card = new UnlockCard(session.RuleChanges);
                    Avalonia.Threading.Dispatcher.UIThread.Post(() => _services.Unlocks.Show([card]));
                }

                if (unlocked.Count > 0)
                {
                    var cards = unlocked.Select(one => new UnlockCard(one, game?.Name ?? _table.Name, wheel)).ToList();
                    Avalonia.Threading.Dispatcher.UIThread.Post(() => _services.Unlocks.Show(cards));
                }

                if (tellsChase && session.Chase != chase)
                {
                    var news = chase = session.Chase;
                    Avalonia.Threading.Dispatcher.UIThread.Post(() => _services.Chase.Show(news));
                }
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                // What could not be kept is unlocked when the table is closed.
            }

            await Task.WhenAny(playing, Task.Delay(LiveInterval));
        }

        Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            _services.Unlocks.Clear();
            _services.Chase.Clear();
        });
    }

    /// <summary>Nobody waits for this: the card says what became of the score once that is known.</summary>
    private async Task SendAsync(GameToSend game, PlayCard? card)
    {
        try
        {
            var answer = await Task.Run(() => _services.Outbox.SendAsync(game));
            card?.Online = game.Score is null ? null : PlayCard.Tell(answer);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // The score is on the player's own list all the same.
        }
    }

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
            Status = _services.WhyBusy("Visual Pinball is already running. Close it to play another table.");
            return;
        }

        Status = "Playing. Close Visual Pinball to come back here.";
        LastGame = null;
        _services.Unlocks.Clear();
        var started = DateTime.UtcNow;
        RecordingNews? recorded = null;
        try
        {
            var game = _services.Library.GameOf(_table.TablePath);
            FinishedPlay? finished = null;
            GameToSend? toSend = null;

            var release = _services.ReleaseOf(_table);
            var exitCode = await Task.Run(async () =>
            {
                var session = PlaySession.Begin(program!, _table, _services.Now());
                // With an information file beside the table, Visual Pinball counts every play of it from now on.
                TableInfoFile.EnsureExists(_table.TablePath, game);
                using var feed = OpenFeed(program!, session.Rules);
                var controls = _services.FindControlsFile();
                var aids = FairPlay.AidsOf(_table.TablePath, controls);
                var ticket = _services.Outbox.BeginAsync(release);
                using var recorder = OpenRecorder(program!, news =>
                {
                    recorded = news.State is RecordingState.Saved or RecordingState.Failed ? news : recorded;
                    Avalonia.Threading.Dispatcher.UIThread.Post(() => _services.Recording.Show(news));
                });
                _services.Recorder = recorder;
                var variables = recorder?.Variables;
                if (_services.PrepareDisplay(program!, _table) is { } hides)
                {
                    variables = new Dictionary<string, string>(variables ?? new Dictionary<string, string>()) { [TableDisplays.Variable] = hides };
                }

                var playing = _services.PlayTable(program!, _table.TablePath, feed?.RequestFile, variables);

                // The table's file is read while the table is played, so that nobody has to wait for it.
                var reading = Task.Run(() => FairPlay.Read(_table.TablePath, controls));
                await FollowAsync(playing, session, feed, game, release);
                var code = await playing;

                // How loud the machine was is kept for evening out the tables. The emulator's levels are the ones it ran with.
                if (VpxStudio.Core.Library.SoundSet.Find(_table) is not { IsOn: true } && feed?.Sound() is var (ran, heard))
                {
                    _services.Loudness.Add(ran, heard, EvenVolume.TimesOf(_table, ran));
                }

                var played = DateTime.UtcNow - started;
                var recording = GameRecording.Collect(_table);
                if (code == 0 || played >= TimeSpan.FromSeconds(5))
                {
                    TableInfoFile.RecordPlay(_table.TablePath, _services.Now() - played, played);
                }

                try
                {
                    finished = session.End(_services.Plays, _services.UnlockLog, game, _services.Now());
                    if (recording is not null && release is { } fileId && finished is { IsBest: true, Result.OwnScore: { } score } && await reading is { } fair)
                    {
                        fair = fair with { Aids = [.. fair.Aids.Union(aids).Union(FairPlay.AidsOf(_table.TablePath, controls)).Order()] };
                        _services.Proofs.Keep(new ScoreProof(fileId, recording.Rom, score, _services.Now() - played, (int)played.TotalSeconds, (int)recording.Length.TotalSeconds, fair), recording);
                    }

                    if (_services.Outbox.IsOn && finished is not null && await reading is { } how)
                    {
                        how = how with { Aids = [.. how.Aids.Union(aids).Union(FairPlay.AidsOf(_table.TablePath, controls)).Order()] };
                        toSend = ScoreOutbox.From(finished, release, await ticket, played, recording?.Length, how, release is null ? null : _services.Proofs.Find(release)?.Proof.Score, _services.UnlockLog.Read()
                            .Where(unlock => unlock.Table == _table.TablePath || (game is not null && unlock.GameId == game.Id) || unlock.Achievement.StartsWith("all-", StringComparison.Ordinal))
                            .OrderByDescending(unlock => unlock.At).Select(unlock => unlock.Achievement));
                    }
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException)
                {
                    // The game was played all the same; only its result is lost.
                }

                _services.Recorder = null;
                if (recorder is not null)
                {
                    await recorder.CompleteAsync();
                    Avalonia.Threading.Dispatcher.UIThread.Post(_services.Recording.Clear);
                    if (!recorder.IsConnected && played >= TimeSpan.FromSeconds(10))
                    {
                        recorded = new RecordingNews(RecordingState.Failed, $"Your recording key had no effect in this game, because {recorder.WhyNot}.");
                    }
                }

                return code;
            });

            // A program that is gone again within moments did not get as far as the table.
            var failed = exitCode != 0 && DateTime.UtcNow - started < TimeSpan.FromSeconds(5);
            IsError = failed;
            Status = failed ? $"Visual Pinball closed right away (exit code {exitCode})."
                : recorded is { State: RecordingState.Saved, Text: { } file } ? $"Your recording is saved as {file}"
                : recorded?.Text;
            LastGame = finished?.Result is null ? null : new PlayCard(finished);
            if (toSend is not null)
            {
                _ = SendAsync(toSend, LastGame);
            }
            else if (release is null && finished is { Result: { CanBeHighScore: true, OwnScore: > 0 }, RuleChanges.Count: 0 } && _services.Outbox.IsOn)
            {
                LastGame?.Online = "This score stays on this computer, because VPX Studio can't tell which release of the table you have.";
            }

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
