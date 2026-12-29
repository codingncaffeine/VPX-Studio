using SharpCompress.Archives;
using SharpCompress.Readers;

namespace VpxStudio.Core.Install;

public static partial class Installer
{
    private static readonly string[] SoundLists = ["altsound.csv", "g-sound.csv"];
    private static readonly string[] SoundFolders = ["jingle", "music", "single", "sfx", "voice"];
    private static readonly string[] VideoLists = ["screens.pup", "playlists.pup", "triggers.pup", "displays.pup"];

    /// <summary>
    /// Installs what is made for the software a table runs: colors for its score display, another set of sounds,
    /// or videos. Visual Pinball looks for each in a folder of its own, under the name of the ROM.
    /// </summary>
    private static string? InstallExtra(string file, InstallKind kind, InstallTarget target, List<string> installed, List<string> kept, CancellationToken cancel)
    {
        var rom = SafeSegments(target.ExpectedRom?.ToLowerInvariant()) is [var single] ? single : null;
        if (!IsArchive(file))
        {
            var own = SafeSegments(Path.GetFileName(file)) is [var name] ? name : throw new InstallException("The download has no usable file name.");
            var (only, said) = PlanExtra(kind, [(own, [own])], rom);
            var destination = Inside(target.TableFolder, Path.Combine([target.TableFolder, .. only[own]]));
            using var source = File.OpenRead(file);
            Write(source, destination, MaxBytes, cancel);
            installed.Add(destination);
            return said;
        }

        using var archive = ArchiveFactory.Open(file, new ReaderOptions());
        var entries = archive.Entries.Where(entry => !entry.IsDirectory && entry.LinkTarget is null).ToList();
        if (entries.Any(entry => entry.IsEncrypted))
        {
            throw new InstallException("The download is protected by a password. Unpack it yourself with the password its author gives.");
        }

        if (entries.Count > MaxFiles || entries.Sum(entry => Math.Max(0, entry.Size)) > MaxBytes)
        {
            throw new InstallException("The download is too large to be for a table.");
        }

        var files = entries.Select(entry => (Key: entry.Key ?? "", Path: SafeSegments(entry.Key)))
            .Where(item => item.Path is { Length: > 0 } && item.Path[0] != "__MACOSX" && !Junk.Contains(item.Path[^1]))
            .Select(item => (item.Key, item.Path!)).DistinctBy(item => item.Key).ToList();
        var (plan, remark) = PlanExtra(kind, files, rom);
        long written = 0;
        ForEachFile(archive, cancel, (key, open) =>
        {
            if (!plan.TryGetValue(key, out var place))
            {
                return;
            }

            var destination = Inside(target.TableFolder, Path.Combine([target.TableFolder, .. place]));
            if (IsUsersOwn(target, destination) && File.Exists(destination))
            {
                kept.Add(destination);
                return;
            }

            using var source = open();
            written += Write(source, destination, MaxBytes - written, cancel);
            installed.Add(destination);
        });
        if (kind == InstallKind.Sounds && rom is not null && Library.SoundSet.Find(target.TableFolder, rom) is { } set
            && Directory.EnumerateFiles(target.TableFolder, "*.vpx").Any(table => set.IsMuffled(Library.VpxFile.HardwareScript(table))))
        {
            set.PlayAtFull();
        }

        return remark;
    }

    /// <summary>Says where each file goes, by its name in the archive, and what to tell the user about it.</summary>
    internal static (Dictionary<string, string[]> Plan, string? Remark) PlanExtra(InstallKind kind, IReadOnlyList<(string Key, string[] Path)> files, string? rom)
    {
        if (rom is null && kind != InstallKind.Videos)
        {
            throw new InstallException("This table runs no ROM that VPX Studio can name, so there is no place to put this.");
        }

        return kind switch
        {
            InstallKind.Colors => Colors(files, rom!),
            InstallKind.Sounds => (Under(files, Root(files, SoundLists, SoundFolders) ?? throw new InstallException("The download has no sound set in it that Visual Pinball can use."), ["altsound", rom!]), null),
            _ => Videos(files, rom),
        };
    }

    private static (Dictionary<string, string[]>, string?) Colors(IReadOnlyList<(string Key, string[] Path)> files, string rom)
    {
        var plan = new Dictionary<string, string[]>(StringComparer.Ordinal);
        foreach (var kind in files.GroupBy(file => Path.GetExtension(file.Path[^1]).ToLowerInvariant()))
        {
            var folder = kind.Key switch { ".cromc" or ".crz" => "serum", ".pal" or ".vni" => "vni", _ => null };
            if (folder is null)
            {
                continue;
            }

            // Visual Pinball looks for the ROM's name. Where a download has several, the one with that name is used.
            var pick = kind.Count() == 1 ? kind.First() : kind.FirstOrDefault(file => Path.GetFileNameWithoutExtension(file.Path[^1]).Equals(rom, StringComparison.OrdinalIgnoreCase));
            foreach (var file in kind)
            {
                plan[file.Key] = [folder, rom, file.Key == pick.Key ? rom + Path.GetExtension(file.Path[^1]) : file.Path[^1]];
            }
        }

        bool Has(string extension) => files.Any(file => Path.GetExtension(file.Path[^1]).Equals(extension, StringComparison.OrdinalIgnoreCase));
        if (plan.Count == 0)
        {
            throw new InstallException(Has(".pac")
                ? "The download only has a .pac file, which Visual Pinball 10.9 does not read."
                : "The download has no colors in it that Visual Pinball can use.");
        }

        return (plan, Has(".crz") && !Has(".cromc")
            ? "Visual Pinball 10.9 loads these colors from a .cROMc file, and the download has the older .cRZ kind, so they may not show."
            : null);
    }

    private static (Dictionary<string, string[]>, string?) Videos(IReadOnlyList<(string Key, string[] Path)> files, string? rom)
    {
        var root = Root(files, VideoLists, []) ?? throw new InstallException("The download has no video pack in it that Visual Pinball can use.");

        // A pack's folder carries the name the table asks for, which is not always the ROM's.
        var name = root.Length > 0 && !root[^1].Equals("pupvideos", StringComparison.OrdinalIgnoreCase) ? root[^1]
            : rom ?? throw new InstallException("The download does not say which folder its videos belong in. Unpack it yourself, following its author's instructions.");
        return (Under(files, root, ["pupvideos", name]), null);
    }

    /// <summary>The folder nearest the top of an archive that holds one of the files, or else at least two of the folders. Empty for the top itself.</summary>
    private static string[]? Root(IReadOnlyList<(string Key, string[] Path)> files, string[] marks, string[] folders)
    {
        var marked = files.Where(file => marks.Contains(file.Path[^1], StringComparer.OrdinalIgnoreCase)).Select(file => file.Path[..^1]).OrderBy(path => path.Length).FirstOrDefault();
        return marked ?? files.SelectMany(file => Enumerable.Range(0, file.Path.Length - 1).Select(at => (Parent: file.Path[..at], Folder: file.Path[at].ToLowerInvariant())))
            .Where(item => folders.Contains(item.Folder))
            .GroupBy(item => string.Join('/', item.Parent), StringComparer.OrdinalIgnoreCase)
            .Where(group => group.Select(item => item.Folder).Distinct().Count() > 1)
            .OrderBy(group => group.First().Parent.Length).FirstOrDefault()?.First().Parent;
    }

    private static Dictionary<string, string[]> Under(IReadOnlyList<(string Key, string[] Path)> files, string[] root, string[] folder) =>
        files.Where(file => file.Path.Length > root.Length && file.Path.Take(root.Length).SequenceEqual(root, StringComparer.OrdinalIgnoreCase))
            .ToDictionary(file => file.Key, file => (string[])[.. folder, .. file.Path[root.Length..]], StringComparer.Ordinal);
}
