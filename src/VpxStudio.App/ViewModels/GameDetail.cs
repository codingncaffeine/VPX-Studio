using System.Globalization;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using VpxStudio.App.Services;
using VpxStudio.Core.Catalog;
using VpxStudio.Core.Install;

namespace VpxStudio.App.ViewModels;

/// <summary>The files of one kind for the selected game.</summary>
public sealed partial class FileSection(string title, IEnumerable<FileRow> files) : ObservableObject
{
    public string Title { get; } = title;
    public System.Collections.ObjectModel.ObservableCollection<FileRow> Files { get; } = new(files);

    /// <summary>A line under the files, when there is more to say about them.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNote))]
    public partial string? Note { get; set; }

    public bool HasNote => !string.IsNullOrEmpty(Note);
}

/// <summary>One tip about the software inside the selected game's machine, with its steps numbered.</summary>
public sealed class TipRow(VpxStudio.Core.Library.FirmwareTip tip)
{
    public string Title { get; } = tip.Title;
    public string Text { get; } = tip.Text;
    public IReadOnlyList<TipStep> Steps { get; } = tip.Steps.Select((step, index) => new TipStep((index + 1).ToString(CultureInfo.InvariantCulture) + ".", step)).ToList();
    public bool HasSteps => Steps.Count > 0;

    /// <summary>True for a tip to act on before a first game.</summary>
    public bool BeforePlaying { get; } = tip.BeforePlaying;
}

public sealed record TipStep(string Number, string Text);

/// <summary>One thing that is known about a game or a table.</summary>
public sealed record FactRow(string Label, string Text);

/// <summary>The selected game: a large picture, its facts and its files.</summary>
public sealed partial class GameDetail : ObservableObject
{
    private const int MostPictures = 16;
    private const int MostLinks = 14;
    private const string TablesTitle = "Tables";
    private const string BackglassesTitle = "Backglasses";
    private const string RomsTitle = "ROMs";

    /// <summary>How many of the emulator's ROMs are listed for a game the table list has none for.</summary>
    private const int EmulatorRomsShown = 8;

    private readonly List<FileRow> _listedRoms;
    private readonly Dictionary<string, FileRow> _emulatorRoms = new(StringComparer.OrdinalIgnoreCase);
    private FileSection? _roms;

    /// <param name="game">The game to show.</param>
    /// <param name="services">The app's services.</param>
    /// <param name="first">A small picture to show until the large one is there.</param>
    public GameDetail(CatalogGame game, AppServices services, Bitmap? first = null)
    {
        _services = services;
        Game = game;
        Title = game.Name;
        Subtitle = string.Join(" · ", new[]
        {
            game.Manufacturer,
            game.Year > 0 ? game.Year.ToString(CultureInfo.InvariantCulture) : null,
            TypeName(game.Type),
            game.Players is > 0 ? (game.Players == 1 ? "1 player" : $"{game.Players} players") : null,
        }.Where(part => !string.IsNullOrWhiteSpace(part)));
        Designers = game.Designers is { Count: > 0 } designers ? "Designed by " + string.Join(", ", designers) : null;

        var sections = new List<FileSection>();
        Add(sections, TablesTitle, game.VpxTables(), file => _tableRows[file.Id] =
            new FileRow(services, game, file.Version is { Length: > 0 } version ? "Version " + version : "Table", Details(file), file.PageUrl(), InstallKind.Table)
            {
                // The table list marks tables that need no ROM, and ones whose download brings its ROM along.
                Note = Has(file, "no ROM") ? "Needs no ROM, the table list says."
                    : Has(file, "incl. ROM") ? "Its ROM comes with the download, the table list says."
                    : null,
            });
        // One row per ROM, however many entries the list has for it: every page it is linked on, in this game
        // or another, is a place to get it.
        var roms = Newest(game.RomFiles)
            .GroupBy(file => file.RomName() ?? file.Id, StringComparer.OrdinalIgnoreCase)
            .Select(group => group.FirstOrDefault(file => file.PageUrl() is not null) ?? group.First())
            .ToList();
        Add(sections, RomsTitle, roms, file =>
        {
            // The places the app can download from itself come first, the rest follow as other places.
            var linked = (file.Urls ?? []).Where(url => !url.Broken && !string.IsNullOrWhiteSpace(url.Url)).Select(url => url.Url!);
            var elsewhere = file.RomName() is { } name ? services.Listed?.PagesForRom(name) ?? [] : [];
            var pages = services.RomPages.PlacesFor(file.RomName() ?? "", elsewhere.Concat(linked));
            return new FileRow(
                services,
                game,
                file.RomName() is { } rom ? rom + ".zip" : "ROM",
                Details(file),
                pages.FirstOrDefault(),
                InstallKind.Rom,
                file.RomName(),
                pages.Skip(1));
        });
        Add(sections, BackglassesTitle, Newest(game.B2sFiles), file =>
            new FileRow(services, game, file.Version is { Length: > 0 } version ? "Version " + version : "Backglass", Details(file), file.PageUrl(), InstallKind.Backglass));
        // What goes with the software a table runs, each in a folder Visual Pinball reads it from.
        Add(sections, "Colors for the score display", Newest(game.AltColorFiles), file =>
            new FileRow(services, game, file.Folder is { Length: > 0 } made ? $"Made for {made.ToLowerInvariant()}.zip" : "Colors", Joined(VersionOf(file), file.Type, Details(file)), file.PageUrl(), InstallKind.Colors, file.Folder));
        Add(sections, "Other sounds", Newest(game.AltSoundFiles), file =>
            new FileRow(services, game, "Sound set", Joined(VersionOf(file), Details(file)), file.PageUrl(), InstallKind.Sounds));
        Add(sections, "Video packs", Newest(game.PupPackFiles), file =>
            new FileRow(services, game, "PuP pack", Joined(VersionOf(file), Details(file)), file.PageUrl(), InstallKind.Videos));
        Add(sections, "View files", Newest(game.PovFiles), file =>
            new FileRow(services, game, "View file", Joined(VersionOf(file), Details(file)), file.PageUrl(), null) { Note = file.Comment });
        _listedRoms = sections.FirstOrDefault(section => section.Title == RomsTitle)?.Files.Where(file => file.RomName is not null).ToList() ?? [];
        _roms = sections.FirstOrDefault(section => section.Title == RomsTitle);
        Sections = new System.Collections.ObjectModel.ObservableCollection<FileSection>(sections);
        ShowInstalled(services, services.Library.For(game.Id));

        OffersManual = services.ScreenScraper.IsAvailable && !game.Manufacturer.Trim().Equals("Original", StringComparison.OrdinalIgnoreCase);
        ManualCommand = new AsyncRelayCommand(() => OpenManualAsync(services));
        _ = ShowFactsAsync(services);

        Pictures = PicturesOf(game, services.Thumbnails, Show);
        NextPictureCommand = new RelayCommand(() => Turn(1));
        PreviousPictureCommand = new RelayCommand(() => Turn(-1));
        _thumbnails = services.Thumbnails;
        Preview = first;
        if (Pictures.Count > 0)
        {
            Show(Pictures[0]);
        }
    }

    private readonly Dictionary<string, FileRow> _tableRows = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string?> _tableNotes = new(StringComparer.Ordinal);

    /// <summary>Says on each table in the list whether the user has it, and in which version.</summary>
    private void ShowVersions(AppServices services, IReadOnlyList<VpxStudio.Core.Library.LocalTable> tables)
    {
        var mine = tables.Select(table => services.Library.VersionOf(table.TablePath)).OfType<VpxStudio.Core.Library.TableVersion>().ToLookup(version => version.File.Id);
        foreach (var (id, row) in _tableRows)
        {
            _tableNotes.TryAdd(id, row.Note);
            var version = mine[id].OrderBy(one => one.IsNewer).FirstOrDefault();
            row.IsPresent = version is { IsNewer: false };
            row.Mine = version is null ? null : Installed.FirstOrDefault(own => services.Library.VersionOf(own.TablePath) == version);
            row.IsWanted = version is { IsNewer: true };
            row.Note = Joined(version switch
            {
                null => null,
                { IsNewer: true } => $"This is newer than the one you have ({version.Installed}).",
                { IsCertain: true } => "You have this one.",
                _ => "This looks like the one you have.",
            }, _tableNotes[id]);
        }
    }

    /// <summary>What is known about the game, a line for each thing: from the table list, and for a real machine from the machines' database too.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasGameFacts))]
    public partial IReadOnlyList<FactRow> GameFacts { get; set; } = [];

    /// <summary>Pages with rules, tutorials and more.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<OtherPlace> GameLinks { get; set; } = [];

    [ObservableProperty]
    public partial string FactsSource { get; set; } = "";

    public bool HasGameFacts => GameFacts.Count > 0;

    private async Task ShowFactsAsync(AppServices services)
    {
        ShowFacts(services, null);
        if (Game.IpdbNumber() is null)
        {
            return;
        }

        try
        {
            if ((await services.MachinesAsync()).For(Game) is { } machine)
            {
                ShowFacts(services, machine);
            }
        }
        catch (Exception error) when (error is HttpRequestException or IOException or UnauthorizedAccessException or System.Text.Json.JsonException or OperationCanceledException)
        {
            // The page does with what the table list says.
        }
    }

    /// <summary>Gets the machine's manual when it is not on this computer yet, and opens it.</summary>
    public IAsyncRelayCommand ManualCommand { get; }

    /// <summary>True for a real machine, when there is a place to get its manual from.</summary>
    public bool OffersManual { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasManualStatus))]
    public partial string? ManualStatus { get; set; }

    public bool HasManualStatus => !string.IsNullOrEmpty(ManualStatus);

    private async Task OpenManualAsync(AppServices services)
    {
        ManualStatus = "Looking for the manual…";
        var tables = services.Library.For(Game.Id);
        try
        {
            var path = await Task.Run(() => services.Manuals.Find(Game, tables));
            if (path is null && services.ScreenScraper.Username is null)
            {
                ManualStatus = "Manuals come from ScreenScraper. Add your ScreenScraper login in Settings to get them.";
                await services.OpenSettings(SettingsTab.Logins);
                return;
            }

            path ??= await Task.Run(() => services.Manuals.GetAsync(Game, tables));
            ManualStatus = path is null ? "ScreenScraper has no manual for this machine." : null;
            if (path is not null)
            {
                await services.OpenFile(path);
            }
        }
        catch (Exception error) when (error is VpxStudio.Core.Media.ScreenScraperException or IOException or UnauthorizedAccessException)
        {
            ManualStatus = error is VpxStudio.Core.Media.ScreenScraperException ? error.Message : $"The manual could not be saved: {error.Message}";
        }
    }

    private void ShowFacts(AppServices services, MachineFacts? machine)
    {
        var rows = new List<FactRow>();
        void Add(string label, string? text)
        {
            if (!string.IsNullOrWhiteSpace(text))
            {
                rows.Add(new FactRow(label, text));
            }
        }

        var original = Game.Manufacturer.Trim().Equals("Original", StringComparison.OrdinalIgnoreCase);
        Add("Maker", original ? null : Game.Manufacturer);
        Add("Made", machine?.Made?.ToString("MMMM yyyy", CultureInfo.CurrentCulture) ?? (Game.Year > 0 ? Game.Year.ToString(CultureInfo.InvariantCulture) : null));
        Add("Kind", original ? "Original table, never built as a machine" : TypeName(Game.Type));
        Add("Players", Game.Players is > 0 ? Game.Players.Value.ToString(CultureInfo.CurrentCulture) : null);
        Add("Theme", Game.Theme is { Count: > 0 } theme ? string.Join(", ", theme) : null);
        Add("Score", machine?.Display);
        if (machine is null || machine.People.All(role => role.Role != "Design"))
        {
            Add("Design", Game.Designers is { Count: > 0 } designers ? string.Join(", ", designers) : null);
        }

        foreach (var (role, names) in machine?.People ?? [])
        {
            Add(role, names);
        }

        Add("Features", machine is { Features.Count: > 0 } ? string.Join(", ", machine.Features) : null);
        GameFacts = rows;
        FactsSource = machine is null ? "From the Virtual Pinball Spreadsheet." : "From the Virtual Pinball Spreadsheet and the Open Pinball Database.";

        var links = new List<(string Title, string? Page)>();
        links.AddRange((machine?.Links ?? []).Select(link => (link.Title, (string?)link.Page.AbsoluteUri)));
        links.AddRange((Game.TutorialFiles ?? []).Select(file => (file.Title?.Trim() is { Length: > 0 } title ? title : "Tutorial",
            file.PageUrl() ?? file.Url ?? (file.YoutubeId is { Length: > 0 } video ? "https://www.youtube.com/watch?v=" + Uri.EscapeDataString(video) : null))));
        links.AddRange((Game.RuleFiles ?? []).Select(file => ("Rule card" + (file.Authors is [var by, ..] ? " by " + by : ""), file.PageUrl())));
        links.Add(("Internet Pinball Database", Game.IpdbNumber() is null ? null : Game.IpdbUrl));
        GameLinks = links
            .Where(link => Uri.TryCreate(link.Page, UriKind.Absolute, out var page) && (page.Scheme == Uri.UriSchemeHttps || page.Scheme == Uri.UriSchemeHttp))
            .DistinctBy(link => link.Page, StringComparer.OrdinalIgnoreCase).Take(MostLinks)
            .Select(link => new OtherPlace(link.Title, new AsyncRelayCommand(() => services.OpenLink(new Uri(link.Page!))))).ToList();
    }

    private readonly Thumbnails _thumbnails;
    private TablePicture? _current;

    /// <summary>Every picture the table list has of the game: its tables', newest first, then its backglasses'.</summary>
    public IReadOnlyList<TablePicture> Pictures { get; }
    public bool HasSeveralPictures => Pictures.Count > 1;
    public IRelayCommand NextPictureCommand { get; }
    public IRelayCommand PreviousPictureCommand { get; }

    /// <summary>What the large picture is of.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShownCaption))]
    public partial string? PictureCaption { get; set; }

    /// <summary>True when there is no picture to show or to wait for.</summary>
    [ObservableProperty]
    public partial bool HasNoPicture { get; set; } = true;

    private void Show(TablePicture picture)
    {
        if (_current == picture)
        {
            return;
        }

        _current?.IsCurrent = false;
        _current = picture;
        picture.IsCurrent = true;
        PictureCaption = picture.Caption;
        HasNoPicture = false;
        IsLoadingPreview = true;
        _ = PlayClipAsync();

        // The one before stays until this one is ready, unless another is picked in the meantime.
        _ = Task.Run(async () =>
        {
            var bitmap = await _thumbnails.DecodeAsync(picture.Url).ConfigureAwait(false);
            if (bitmap is not null && Backdrop is null)
            {
                Light(bitmap);
            }

            Dispatcher.UIThread.Post(() =>
            {
                if (_current != picture)
                {
                    return;
                }

                Preview = bitmap;
                HasNoPicture = bitmap is null;
                IsLoadingPreview = false;
            });
        });
    }

    private void Turn(int by)
    {
        if (_current is not null && Pictures.Count > 1)
        {
            Show(Pictures[(Pictures.ToList().IndexOf(_current) + by + Pictures.Count) % Pictures.Count]);
        }
    }

    private static List<TablePicture> PicturesOf(CatalogGame game, Thumbnails thumbnails, Action<TablePicture> show)
    {
        static string Caption(CatalogFile file, string what) =>
            (file.Version is { Length: > 0 } version ? $"{what} {version}" : what) + (file.Authors is { Count: > 0 } authors ? " by " + string.Join(", ", authors) : "");

        var found = game.VpxTables().Select(file => (file.ImgUrl, Caption(file, "Table"))).Append((game.ImgUrl, game.Name))
            .Concat(Newest(game.B2sFiles).Select(file => (file.ImgUrl, Caption(file, "Backglass"))));
        return found.Where(one => !string.IsNullOrEmpty(one.ImgUrl)).DistinctBy(one => one.ImgUrl, StringComparer.Ordinal).Take(MostPictures)
            .Select(one => new TablePicture(one.ImgUrl!, one.Item2, thumbnails, show)).ToList();
    }

    public CatalogGame Game { get; }
    public string Title { get; }
    public string Subtitle { get; }
    public string? Designers { get; }

    /// <summary>The maker, year, kind, players and designers on one line.</summary>
    public string Facts => Designers is null ? Subtitle : $"{Subtitle} · {Designers}";
    public System.Collections.ObjectModel.ObservableCollection<FileSection> Sections { get; }

    /// <summary>The user's own tables of this game, each with its play button.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasInstalled), nameof(IsOnAchievements), nameof(IsOnBoard), nameof(IsOnTable), nameof(ShowsInstalled))]
    public partial IReadOnlyList<LocalTableRow> Installed { get; set; } = [];

    public bool HasInstalled => Installed.Count > 0;

    /// <summary>What to know about the software inside this game's machine before playing it.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasTips))]
    public partial IReadOnlyList<TipRow> Tips { get; set; } = [];

    public bool HasTips => Tips.Count > 0;

    /// <summary>Which machines the tips are for.</summary>
    [ObservableProperty]
    public partial string? TipsFor { get; set; }

    private VpxStudio.Core.Library.MachineHardware? _hardware;
    private bool _tipsShown;
    private IReadOnlyList<VpxStudio.Core.Library.LocalTable> _tables = [];
    private IReadOnlyList<string> _romNames = [];

    private void ShowTips(VpxStudio.Core.Library.MachineHardware? hardware)
    {
        if (_tipsShown && hardware == _hardware)
        {
            return;
        }

        _tipsShown = true;
        _hardware = hardware;
        TipsFor = hardware is { } known ? $"For {VpxStudio.Core.Library.FirmwareTips.NameOf(known)} machines" : null;
        Tips = hardware is { } some ? VpxStudio.Core.Library.FirmwareTips.For(some).Select(tip => new TipRow(tip)).ToList() : [];
    }

    /// <summary>Shows what was found when the tables were looked over: what would spoil a game, and what kind of machine it is.</summary>
    public void ShowReady(AppServices services)
    {
        foreach (var row in Installed)
        {
            row.ShowReady(services.Ready.GetValueOrDefault(row.TablePath));
        }

        var fromRom = _tables.Select(table => services.Ready.GetValueOrDefault(table.TablePath)?.Hardware).FirstOrDefault(hardware => hardware is not null);
        ShowTips(VpxStudio.Core.Library.FirmwareTips.HardwareOf(Game, _tables, services.Roms, _romNames, fromRom));
    }

    /// <summary>Shows the tables found for this game, keeping the rows of tables that are still there (one may be playing).</summary>
    public void ShowInstalled(AppServices services, IReadOnlyList<VpxStudio.Core.Library.LocalTable> tables)
    {
        var known = Installed.ToDictionary(row => row.TablePath, StringComparer.Ordinal);
        var emulator = services.Roms;
        Installed = tables.Select(table =>
        {
            var row = known.TryGetValue(table.TablePath, out var kept) ? kept : new LocalTableRow(services, table);
            row.Maker = Game.Manufacturer;
            row.ShowRom(table, emulator);
            row.ShowStats(table);
            _ = row.ShowScoresAsync();
            row.ShowFiles(table, services.BackglassDisplay);
            _ = row.ShowAboutAsync();
            return row;
        }).ToList();

        foreach (var (index, row) in Installed.Index())
        {
            (row.IsPrimary, row.OffersPrimary) = (index == 0 && Installed.Count > 1, index > 0);
        }

        _ = ReadAchievementsAsync(services, tables);
        ShowBoard(services, tables);
        ShowVersions(services, tables);
        ShowLook(tables);
        var wanted = tables.Select(table => table.RequiredRom).OfType<string>().ToHashSet(StringComparer.OrdinalIgnoreCase);
        var present = tables.SelectMany(table => table.RomNames).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var listed = _listedRoms.Select(file => file.RomName!).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var machine = emulator.For(Game, listed.Concat(wanted));
        _tables = tables;
        _romNames = wanted.Concat(listed).ToList();
        ShowReady(services);

        // The table list has no download for some ROMs (it leaves out most of one maker's). Those are named
        // all the same: the ROM a table of the user's asks for, and, for a game the list has no ROM for at
        // all, the ROMs the emulator knows for the machine.
        var extra = wanted.Where(rom => !listed.Contains(rom)).ToList();
        if (listed.Count == 0)
        {
            extra.AddRange(machine.Select(set => set.Id).Where(id => !extra.Contains(id, StringComparer.OrdinalIgnoreCase)).Take(EmulatorRomsShown - Math.Min(extra.Count, EmulatorRomsShown)));
        }

        foreach (var gone in _emulatorRoms.Keys.Where(name => !extra.Contains(name, StringComparer.OrdinalIgnoreCase)).ToList())
        {
            _roms?.Files.Remove(_emulatorRoms[gone]);
            _emulatorRoms.Remove(gone);
        }

        foreach (var rom in extra.Where(rom => !_emulatorRoms.ContainsKey(rom)))
        {
            if (_roms is null)
            {
                Sections.Insert(Sections.Count(section => section.Title == TablesTitle), _roms = new FileSection(RomsTitle, []));
            }

            // Another game in the list may link it all the same, or one of the sites may be known to have it.
            var pages = services.RomPages.PlacesFor(rom, services.Listed?.PagesForRom(rom) ?? []);
            var row = pages.Count > 0
                ? new FileRow(services, Game, rom + ".zip", null, pages[0], InstallKind.Rom, rom, pages.Skip(1))
                : new FileRow(services, Game, rom + ".zip", null, null, InstallKind.Rom, rom)
                {
                    LinkText = VpxStudio.Core.Vpx.Vpmu.UpdateFor(rom) is not null ? "VPX Studio makes this file from the maker's update." : VpxStudio.Core.Vpx.Vpmu.SoftwareOf(rom) is null ? "The table list has no download for this ROM." : "VPX Studio makes this file from the maker's SD card image.",
                };
            _emulatorRoms[rom] = row;
            _roms.Files.Add(row);
        }

        // The table's own card has the button for its ROM too, so that nobody has to look for it in the list.
        foreach (var (row, table) in Installed.Zip(tables))
        {
            // VPMU's game files are made here and not downloaded, and the row says so itself.
            var downloads = !VpxStudio.Core.Vpx.Vpmu.Is(table.Emulator);
            row.RomInstalled = downloads && table.HasRequiredRom;
            row.RomFile = !downloads ? null : _roms?.Files.FirstOrDefault(file => file.RomName is { } name && name.Equals(table.RequiredRom, StringComparison.OrdinalIgnoreCase));
        }

        // With no ROM to name and no table of the user's to read one from, the section says so in words: an
        // empty space would look like something the app failed to find.
        var nothingKnown = listed.Count == 0 && _emulatorRoms.Count == 0 && tables.Count == 0;
        if (nothingKnown)
        {
            if (_roms is null)
            {
                Sections.Insert(Sections.Count(section => section.Title == TablesTitle), _roms = new FileSection(RomsTitle, []));
            }

            var files = Game.VpxTables();
            _roms.Note = files.Count > 0 && files.All(file => Has(file, "no ROM"))
                ? "The table list says the tables of this game need no ROM."
                : "Not known yet. The table list names no ROM for this game. Once you download a table, VPX Studio reads the ROM file it asks for from the table itself and shows it here.";
            return;
        }

        if (_roms is { Files.Count: 0 })
        {
            Sections.Remove(_roms);
            _roms = null;
        }

        if (_roms is null)
        {
            return;
        }

        var more = listed.Count == 0 ? machine.Count(set => !_emulatorRoms.ContainsKey(set.Id)) : 0;
        _roms.Note = more switch
        {
            0 => null,
            1 => "The emulator knows one more version of this ROM.",
            _ => $"The emulator knows {more} more versions of this ROM.",
        };

        // Each ROM says what the emulator calls it, whether one of the user's tables asks for it, and whether
        // it is already there; the ones asked for come first.
        foreach (var file in _roms.Files.Where(file => file.RomName is not null))
        {
            file.Describe(emulator.Find(file.RomName!)?.Description ?? VpxStudio.Core.Vpx.Vpmu.SoftwareOf(file.RomName!)?.Summary
                ?? (VpxStudio.Core.Vpx.Vpmu.UpdateFor(file.RomName!) is { } update ? $"Made from the maker's update {update.Label}." : null));
            file.IsWanted = wanted.Contains(file.RomName!);
            file.IsPresent = present.Contains(file.RomName!);
            file.Note = (file.IsWanted, file.IsPresent) switch
            {
                (true, true) => "Your table asks for this ROM, and you have it.",
                (true, false) => "Your table asks for this ROM.",
                (false, true) => "This ROM is in your table's folder.",
                _ => null,
            };
        }

        var first = 0;
        foreach (var file in _roms.Files.Where(file => file.IsWanted).ToList())
        {
            _roms.Files.Move(_roms.Files.IndexOf(file), first++);
        }
    }


    [ObservableProperty]
    public partial Bitmap? Preview { get; set; }

    [ObservableProperty]
    public partial bool IsLoadingPreview { get; set; }

    private static string? VersionOf(CatalogFile file) => file.Version is { Length: > 0 } version ? "Version " + version : null;

    private static string? Joined(params ReadOnlySpan<string?> parts)
    {
        var text = new List<string>();
        foreach (var part in parts)
        {
            if (!string.IsNullOrWhiteSpace(part))
            {
                text.Add(part);
            }
        }

        return text.Count > 0 ? string.Join(" · ", text) : null;
    }

    private static bool Has(CatalogFile file, string feature) =>
        (file.Features ?? []).Contains(feature, StringComparer.OrdinalIgnoreCase);

    private static IReadOnlyList<CatalogFile> Newest(List<CatalogFile>? files) =>
        (files ?? []).OrderByDescending(file => file.UpdatedAt).ToList();

    private static void Add(List<FileSection> sections, string title, IReadOnlyList<CatalogFile> files, Func<CatalogFile, FileRow> row)
    {
        if (files.Count > 0)
        {
            sections.Add(new FileSection(title, files.Select(row)));
        }
    }

    private static string? Details(CatalogFile file)
    {
        var parts = new List<string>();
        if (file.Authors is { Count: > 0 } authors)
        {
            parts.Add("by " + string.Join(", ", authors));
        }

        if (file.UpdatedAt > 0)
        {
            parts.Add("updated " + DateTimeOffset.FromUnixTimeMilliseconds(file.UpdatedAt).ToString("MMM yyyy", CultureInfo.CurrentCulture));
        }

        if (file.Features is { Count: > 0 } features)
        {
            parts.Add(string.Join(", ", features));
        }

        return parts.Count > 0 ? string.Join(" · ", parts) : null;
    }

    private static string? TypeName(string? type) => type switch
    {
        "SS" => "Solid state",
        "EM" => "Electromechanical",
        "PM" => "Pure mechanical",
        _ => null,
    };
}
