namespace VpxStudio.Core.Library;

/// <summary>A big file in a table's folder that nothing reads.</summary>
/// <param name="Path">The file.</param>
/// <param name="Size">Its size in bytes.</param>
/// <param name="Why">Why it is taken for a leftover, in words for the player.</param>
public sealed record Leftover(string Path, long Size, string Why);

/// <summary>
/// Finds big files in the table folders that Visual Pinball does not read: archives and disk images left beside a table
/// after their contents were installed, and files among a table's ROMs that are no ROM at all, such as a card image a
/// game file was made from. A ROM the emulator knows is never one of them, whatever the table's script seems to ask
/// for: a script can choose its ROM in ways that can't be read from it. Nothing here is removed; the player decides.
/// </summary>
public static class Leftovers
{
    /// <summary>Smaller files are not worth anyone's attention.</summary>
    public const long Smallest = 20L * 1024 * 1024;

    private static readonly HashSet<string> Packed = new(StringComparer.OrdinalIgnoreCase) { ".zip", ".rar", ".7z", ".iso", ".bin", ".raw", ".img", ".spk" };

    public static IReadOnlyList<Leftover> Find(LocalLibrary library, RomCatalog roms)
    {
        var found = new List<Leftover>();
        foreach (var folder in library.All.GroupBy(table => table.Folder, StringComparer.Ordinal))
        {
            try
            {
                // Beside the table: what is packed is not read from there. A table's own files have other endings.
                found.AddRange(new DirectoryInfo(folder.Key).EnumerateFiles()
                    .Where(file => file.Length >= Smallest && Packed.Contains(file.Extension))
                    .Select(file => new Leftover(file.FullName, file.Length, "An archive or disk image beside the table. Visual Pinball does not read it from there.")));

                // Among the ROMs: a file is kept when a table asks for it, when such a ROM takes files from it, and when
                // the emulator knows a ROM of that name. Without the emulator's list nobody can tell, and nothing is said.
                // Nothing is said either when a table here names no ROM: it has its ROMs for a reason that can't be seen.
                var kept = folder.Select(table => table.RequiredRom).OfType<string>().SelectMany(rom => roms.ParentsOf(rom).Append(rom)).ToHashSet(StringComparer.OrdinalIgnoreCase);
                var among = new DirectoryInfo(Path.Combine(folder.Key, "pinmame", "roms"));
                if (among.Exists && roms.Count > 0 && folder.All(table => table.ScriptRead && table.RequiredRom is not null))
                {
                    found.AddRange(among.EnumerateFiles()
                        .Where(file => file.Length >= Smallest && !kept.Contains(Stem(file.Name)) && roms.Find(Stem(file.Name)) is null)
                        .Select(file => new Leftover(file.FullName, file.Length, "A file among the ROMs that is not a ROM the emulator knows, and that no table in this folder asks for.")));
                }
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                // A folder that can't be read has nothing to offer.
            }
        }

        return found.OrderByDescending(one => one.Size).ToList();
    }

    /// <summary>A file's name up to its first ending: "game_100" for "game_100.zip (1)".</summary>
    private static string Stem(string name) => name.IndexOf('.') is > 0 and var dot ? name[..dot] : name;
}
