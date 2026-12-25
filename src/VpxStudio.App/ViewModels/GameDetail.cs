using System.Globalization;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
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

/// <summary>The selected game: a large picture, its facts and its files.</summary>
public sealed partial class GameDetail : ObservableObject
{
    private const int PreviewWidth = 640;
    private const string RomsTitle = "ROMs";

    /// <summary>How many of the emulator's ROMs are listed for a game the table list has none for.</summary>
    private const int EmulatorRomsShown = 8;

    private readonly List<FileRow> _listedRoms;
    private readonly Dictionary<string, FileRow> _emulatorRoms = new(StringComparer.OrdinalIgnoreCase);
    private FileSection? _roms;

    public GameDetail(CatalogGame game, AppServices services)
    {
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
        Add(sections, "Tables", game.VpxTables(), file =>
            new FileRow(services, game, file.Version is { Length: > 0 } version ? "Version " + version : "Table", Details(file), file.PageUrl(), InstallKind.Table)
            {
                // The table list marks tables that need no ROM, and ones whose download brings its ROM along.
                Note = Has(file, "no ROM") ? "Needs no ROM, the table list says."
                    : Has(file, "incl. ROM") ? "Its ROM comes with the download, the table list says."
                    : null,
            });
        Add(sections, "Backglasses", Newest(game.B2sFiles), file =>
            new FileRow(services, game, file.Version is { Length: > 0 } version ? "Version " + version : "Backglass", Details(file), file.PageUrl(), InstallKind.Backglass));
        // One row per ROM, however many entries the list has for it: every page it is linked on, in this game
        // or another, is a place to get it.
        var roms = Newest(game.RomFiles)
            .GroupBy(file => file.RomName() ?? file.Id, StringComparer.OrdinalIgnoreCase)
            .Select(group => group.FirstOrDefault(file => file.PageUrl() is not null) ?? group.First())
            .ToList();
        Add(sections, RomsTitle, roms, file =>
        {
            // The place the app can download from itself comes first, the rest follow as other places.
            var pages = (file.RomName() is { } name ? services.Listed?.PagesForRom(name) : null)
                ?.Concat((file.Urls ?? []).Where(url => !url.Broken && !string.IsNullOrWhiteSpace(url.Url)).Select(url => url.Url!))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(Preference)
                .ToList()
                ?? (file.PageUrl() is { } only ? [only] : []);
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
        _listedRoms = sections.FirstOrDefault(section => section.Title == RomsTitle)?.Files.Where(file => file.RomName is not null).ToList() ?? [];
        _roms = sections.FirstOrDefault(section => section.Title == RomsTitle);
        Sections = new System.Collections.ObjectModel.ObservableCollection<FileSection>(sections);
        ShowInstalled(services, services.Library.For(game.Id));

        if (game.PreviewUrl() is { } url)
        {
            IsLoadingPreview = true;
            _ = Task.Run(async () =>
            {
                var bitmap = await services.Thumbnails.DecodeAsync(url, PreviewWidth).ConfigureAwait(false);
                Dispatcher.UIThread.Post(() =>
                {
                    Preview = bitmap;
                    IsLoadingPreview = false;
                });
            });
        }
    }

    public CatalogGame Game { get; }
    public string Title { get; }
    public string Subtitle { get; }
    public string? Designers { get; }
    public bool HasDesigners => Designers is not null;
    public System.Collections.ObjectModel.ObservableCollection<FileSection> Sections { get; }

    /// <summary>The user's own tables of this game, each with its play button.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasInstalled))]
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

    /// <summary>Shows the tables found for this game, keeping the rows of tables that are still there (one may be playing).</summary>
    public void ShowInstalled(AppServices services, IReadOnlyList<VpxStudio.Core.Library.LocalTable> tables)
    {
        var known = Installed.ToDictionary(row => row.TablePath, StringComparer.Ordinal);
        var emulator = services.Roms;
        Installed = tables.Select(table =>
        {
            var row = known.TryGetValue(table.TablePath, out var kept) ? kept : new LocalTableRow(services, table);
            row.ShowRom(table, emulator);
            row.ShowStats(table);
            row.ShowFiles(table, services.BackglassDisplay);
            return row;
        }).ToList();

        var wanted = tables.Select(table => table.RequiredRom).OfType<string>().ToHashSet(StringComparer.OrdinalIgnoreCase);
        var present = tables.SelectMany(table => table.RomNames).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var listed = _listedRoms.Select(file => file.RomName!).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var machine = emulator.For(Game, listed.Concat(wanted));
        ShowTips(VpxStudio.Core.Library.FirmwareTips.HardwareOf(Game, tables, emulator, wanted.Concat(listed)));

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
                Sections.Add(_roms = new FileSection(RomsTitle, []));
            }

            var row = new FileRow(services, Game, rom + ".zip", null, null, InstallKind.Rom, rom) { LinkText = "The table list has no download for this ROM." };
            _emulatorRoms[rom] = row;
            _roms.Files.Add(row);
        }

        // With no ROM to name and no table of the user's to read one from, the section says so in words: an
        // empty space would look like something the app failed to find.
        var nothingKnown = listed.Count == 0 && _emulatorRoms.Count == 0 && tables.Count == 0;
        if (nothingKnown)
        {
            if (_roms is null)
            {
                Sections.Add(_roms = new FileSection(RomsTitle, []));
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
            file.Describe(emulator.Find(file.RomName!)?.Description);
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

    /// <summary>
    /// Where a page stands among the places a file can be had from: the sites the app downloads from itself
    /// first, then the one it hands to the browser, then anywhere else.
    /// </summary>
    private static int Preference(string page) =>
        !Uri.TryCreate(page, UriKind.Absolute, out var uri) ? 9 : VpxStudio.Core.Sites.KnownSites.ForUrl(uri)?.Id switch
        {
            VpxStudio.Core.Sites.SiteId.VpUniverse => 0,
            VpxStudio.Core.Sites.SiteId.PinballNirvana => 1,
            VpxStudio.Core.Sites.SiteId.VpForums => 2,
            _ => 3,
        };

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
