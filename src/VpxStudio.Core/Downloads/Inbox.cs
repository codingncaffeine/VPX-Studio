using SharpCompress.Archives;
using SharpCompress.Readers;
using VpxStudio.Core.Catalog;
using VpxStudio.Core.Install;
using VpxStudio.Core.Library;
using VpxStudio.Core.Vpx;

namespace VpxStudio.Core.Downloads;

/// <summary>A file in the Downloads folder that the app knows what to do with.</summary>
/// <param name="Path">The file.</param>
/// <param name="Kind">What it installs as.</param>
/// <param name="Game">The game it is for.</param>
/// <param name="RomName">For a ROM: its name.</param>
/// <param name="AlreadyInstalled">True when what it holds is in the game's folder already, so only the download is left over.</param>
public sealed record InboxItem(string Path, InstallKind Kind, CatalogGame Game, string? RomName, bool AlreadyInstalled);

/// <summary>
/// Looks at a file in the Downloads folder and says what it is: a table, a backglass or a ROM, and for which
/// game. This is what lets the app pick up a download it was not watching for: one fetched while the app was
/// closed, or fetched by hand. A file is only claimed when its game is beyond doubt; anything else is left alone.
/// </summary>
public static class Inbox
{
    private static readonly string[] Archives = [".zip", ".rar", ".7z"];

    public static InboxItem? Recognize(string file, GameCatalog catalog, TableMatcher matcher, LocalLibrary library)
    {
        try
        {
            var info = new FileInfo(file);
            if (!info.Exists || info.Length == 0)
            {
                return null;
            }

            var extension = info.Extension;
            if (extension.Equals(".vpx", StringComparison.OrdinalIgnoreCase))
            {
                // A table that is on this computer already says for itself which game it is.
                if (Owner(library, info.Name, info.Length) is { } owner)
                {
                    return new InboxItem(file, InstallKind.Table, owner, null, true);
                }

                return GameNamed(matcher, info.Name) is { } game ? new InboxItem(file, InstallKind.Table, game, null, false) : null;
            }

            if (extension.Equals(".directb2s", StringComparison.OrdinalIgnoreCase))
            {
                return GameNamed(matcher, info.Name) is { } game
                    ? new InboxItem(file, InstallKind.Backglass, game, null, HasSameSize(library, game, "*.directb2s", info.Length))
                    : null;
            }

            if (Vpmu.IsMakerUpdateName(info.Name))
            {
                return Update(info, library);
            }

            if (!Archives.Contains(extension, StringComparer.OrdinalIgnoreCase))
            {
                return null;
            }

            var inside = Contents(file);
            if (inside is null)
            {
                return null;
            }

            var tables = inside.Where(entry => entry.Name.EndsWith(".vpx", StringComparison.OrdinalIgnoreCase)).ToList();
            if (tables.Count > 0)
            {
                // The archive's own name usually says which game it is; when it does not, the table inside does.
                var owners = tables.Select(table => Owner(library, table.Name, table.Size)).ToList();
                if (owners.All(owner => owner is not null))
                {
                    return new InboxItem(file, InstallKind.Table, owners[0]!, null, true);
                }

                var game = GameNamed(matcher, info.Name) ?? tables.Select(table => GameNamed(matcher, table.Name)).FirstOrDefault(found => found is not null);
                return game is null ? null : new InboxItem(file, InstallKind.Table, game, null, false);
            }

            var backglasses = inside.Where(entry => entry.Name.EndsWith(".directb2s", StringComparison.OrdinalIgnoreCase)).ToList();
            if (backglasses.Count > 0)
            {
                var game = GameNamed(matcher, info.Name) ?? backglasses.Select(entry => GameNamed(matcher, entry.Name)).FirstOrDefault(found => found is not null);
                return game is null
                    ? null
                    : new InboxItem(file, InstallKind.Backglass, game, null, backglasses.All(entry => HasSameSize(library, game, "*.directb2s", entry.Size)));
            }

            if (!extension.Equals(".zip", StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            return Rom(info, catalog, library)
                ?? (inside.Count <= Vpmu.MostFilesBesideACard && inside.Any(entry => Vpmu.IsCardImageName(entry.Name)) ? CardImage(info, library) : null);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>
    /// A ROM is known by its file name. It is for the table of the user's that asks for it; failing that, for
    /// the one game the list gives that ROM to. A name that several games share and none of the user's tables
    /// asks for is nobody's for sure, and is left alone.
    /// </summary>
    private static InboxItem? Rom(FileInfo info, GameCatalog catalog, LocalLibrary library)
    {
        var name = Path.GetFileNameWithoutExtension(info.Name).ToLowerInvariant();
        var asking = library.Tables
            .Where(table => string.Equals(table.RequiredRom, name, StringComparison.OrdinalIgnoreCase))
            .OrderBy(table => table.HasRequiredRom)
            .FirstOrDefault();
        var game = asking is not null ? library.GameOf(asking.TablePath) : null;
        if (game is null)
        {
            var listed = catalog.GamesWithRom(name);
            game = listed.Count == 1 ? listed[0] : listed.FirstOrDefault(candidate => library.Has(candidate.Id) && listed.Count(other => library.Has(other.Id)) == 1);
        }

        if (game is null)
        {
            return null;
        }

        var installed = library.For(game.Id).Any(table =>
            new FileInfo(Path.Combine(table.Folder, "pinmame", "roms", name + ".zip")) is { Exists: true } there && there.Length == info.Length);
        return new InboxItem(info.FullName, InstallKind.Rom, game, name, installed);
    }

    /// <summary>
    /// A machine's SD card image carries the maker's name for the machine, not the name a table asks for. It is for the
    /// table of the user's that runs on VPMU and still lacks its game file: the one whose game is named in the file's
    /// name when there are several, and nobody's when that does not settle it.
    /// </summary>
    private static InboxItem? CardImage(FileInfo info, LocalLibrary library)
    {
        var lacking = library.Tables
            .Where(table => Vpmu.Is(table.Emulator) && table.RequiredRom is { } rom
                && (!table.HasRequiredRom || Path.Combine(table.Folder, "pinmame", "roms", rom + ".zip") is var named && (Vpmu.IsUpdatePackage(named) || Vpmu.IsCardImage(named))))
            .Select(table => (Table: table, Game: library.GameOf(table.TablePath)))
            .Where(found => found.Game is not null)
            .DistinctBy(found => (found.Game!.Id, found.Table.RequiredRom))
            .ToList();
        var name = Letters(info.Name);
        var named = lacking.Where(found => NameNormalizer.Words(found.Game!.Name).Any(word => word.Length > 3 && name.Contains(Letters(word), StringComparison.Ordinal))).ToList();
        return (named.Count == 1 ? named : lacking) is [var only] ? new InboxItem(info.FullName, InstallKind.Rom, only.Game!, only.Table.RequiredRom, false) : null;
    }

    /// <summary>A maker's update is for the user's table whose game file is made from that very version.</summary>
    private static InboxItem? Update(FileInfo info, LocalLibrary library)
    {
        var table = library.Tables
            .Where(table => Vpmu.Is(table.Emulator) && table.RequiredRom is { } rom && Vpmu.UpdateFor(rom)?.Is(info.Name) == true)
            .OrderBy(table => table.HasRequiredRom).FirstOrDefault();
        return table is not null && library.GameOf(table.TablePath) is { } game ? new InboxItem(info.FullName, InstallKind.Rom, game, table.RequiredRom, table.HasRequiredRom) : null;
    }

    private static string Letters(string text) => new(text.Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray());

    private static CatalogGame? GameNamed(TableMatcher matcher, string fileName)
    {
        // "Table (Maker 1996)_mod.vpx.zip": the name without its last extension, and without a second one.
        var name = Path.GetFileNameWithoutExtension(fileName);
        if (Path.GetExtension(name).Equals(".vpx", StringComparison.OrdinalIgnoreCase))
        {
            name = Path.GetFileNameWithoutExtension(name);
        }

        return matcher.GameOf(new LocalTable(Path.Combine(Path.GetTempPath(), name + ".vpx"), [], false, false));
    }

    /// <summary>The game of the table on this computer that is this very file (same name, same size), whichever game that is.</summary>
    private static CatalogGame? Owner(LocalLibrary library, string name, long size)
    {
        var fileName = Path.GetFileName(name);
        foreach (var table in library.Tables)
        {
            if (table.FileName.Equals(fileName, StringComparison.OrdinalIgnoreCase) && new FileInfo(table.TablePath) is { Exists: true } there && there.Length == size)
            {
                return library.GameOf(table.TablePath);
            }
        }

        return null;
    }

    private static bool HasSameSize(LocalLibrary library, CatalogGame game, string pattern, long size) =>
        library.For(game.Id).Select(table => table.Folder).Distinct(StringComparer.Ordinal)
            .Any(folder => Directory.Exists(folder) && new DirectoryInfo(folder).EnumerateFiles(pattern).Any(there => there.Length == size));

    /// <summary>The names and sizes of the files in an archive, or null when it cannot be read.</summary>
    private static List<(string Name, long Size)>? Contents(string file)
    {
        try
        {
            using var archive = ArchiveFactory.Open(file, new ReaderOptions());
            return archive.Entries
                .Where(entry => !entry.IsDirectory && entry.Key is not null)
                .Take(Installer.MaxFiles)
                .Select(entry => (Path.GetFileName(entry.Key!.Replace('\\', '/')), entry.Size))
                .ToList();
        }
        catch (Exception error) when (error is SharpCompress.Common.SharpCompressException or InvalidDataException or InvalidOperationException or NotSupportedException or IOException)
        {
            return null;
        }
    }
}
