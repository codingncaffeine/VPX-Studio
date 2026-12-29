namespace VpxStudio.Core.Library;

/// <summary>
/// The colors that were added for a machine's score display. Visual Pinball looks for them in several folders, and goes on
/// to the next when one has none, so all of them are turned off and on together. Tables in the same folder that run the
/// same ROM share them. It touches the disk: use it from a worker.
/// </summary>
/// <param name="Folders">The folders that are turned off or on.</param>
/// <param name="CanLoad">False when all there is are files of an older kind, which Visual Pinball does not load.</param>
public sealed record DisplayColors(IReadOnlyList<string> Folders, bool IsOn, bool CanLoad)
{
    private static readonly EnumerationOptions AnyCase = new() { MatchCasing = MatchCasing.CaseInsensitive, IgnoreInaccessible = true };

    /// <summary>The colors for a table's machine, or null when it has none.</summary>
    public static DisplayColors? Find(LocalTable table)
    {
        if (table.RequiredRom is not { } rom)
        {
            return null;
        }

        try
        {
            string[] serum = [rom + ".cROMc"], vni = [rom + ".pal", "pin2dmd.pal"], old = [rom + ".cRZ", rom + ".cROM"];
            (string Place, string[] Files)[] places =
            [
                (Path.Combine("serum", "pinmame"), serum), ("serum", serum),
                (Path.Combine("vni", "pinmame"), vni), ("vni", vni),
                (Path.Combine("pinmame", "altcolor"), [.. serum, .. vni]),
            ];
            List<string> With(string name, Func<string[], string[]> wanted) => places
                .Select(place => (Path: Path.Combine(table.Folder, place.Place), place.Files)).Where(place => Directory.Exists(place.Path))
                .SelectMany(place => Directory.EnumerateDirectories(place.Path, name, AnyCase)
                    .Where(folder => wanted(place.Files).Any(file => Directory.EnumerateFiles(folder, file, AnyCase).Any()))).ToList();

            return With(rom, files => files) is { Count: > 0 } on ? new DisplayColors(on, true, true)
                : With(rom + FolderSwitch.Off, files => files) is { Count: > 0 } off ? new DisplayColors(off, false, true)
                : With(rom, _ => old) is { Count: > 0 } unread ? new DisplayColors(unread, false, false)
                : null;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>Turns them on or off. Visual Pinball must not be running.</summary>
    public void Turn(bool on)
    {
        if (!CanLoad || on == IsOn)
        {
            return;
        }

        foreach (var folder in Folders)
        {
            FolderSwitch.Turn(folder, on);
        }
    }
}
