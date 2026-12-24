namespace VpxStudio.Core.Install;

/// <summary>
/// Decides where each file of a table download belongs inside the table's folder. Visual Pinball looks for a
/// table's companions beside the table file and in folders with fixed, lower-case names, so files are placed
/// by what they are and not by whatever folders the archive's author happened to use.
/// </summary>
internal static class Placement
{
    /// <summary>Folder names in an archive that say what their contents are, and the folder Visual Pinball reads them from.</summary>
    private static readonly Dictionary<string, string> Anchors = new(StringComparer.OrdinalIgnoreCase)
    {
        ["music"] = "music",
        ["altsound"] = "altsound",
        ["pupvideos"] = "pupvideos",
        ["pinmame"] = "pinmame",
        ["scripts"] = "scripts",
        ["serum"] = "serum",
        ["vni"] = "vni",
        ["medias"] = "medias",
        ["altcolor"] = "pinmame/altcolor",
        ["nvram"] = "pinmame/nvram",
        ["roms"] = "pinmame/roms",
        ["rom"] = "pinmame/roms",
    };

    private static readonly HashSet<string> PinmameFolders = new(StringComparer.OrdinalIgnoreCase) { "roms", "nvram", "cfg", "memmaps", "gamedefs", "altcolor" };

    private static readonly HashSet<string> SerumFiles = new(StringComparer.OrdinalIgnoreCase) { ".crz", ".cromc" };

    private static readonly HashSet<string> VniFiles = new(StringComparer.OrdinalIgnoreCase) { ".pal", ".vni", ".pac" };

    /// <summary>What is known about the archive as a whole.</summary>
    public sealed record Context(InstallTarget Target, IReadOnlySet<string> TableNames, IReadOnlySet<string> TableFolders);

    public static Context Describe(InstallTarget target, IEnumerable<string[]> files)
    {
        var tables = files.Where(file => HasExtension(file[^1], ".vpx")).ToList();
        return new Context(
            target,
            tables.Select(file => Path.GetFileNameWithoutExtension(file[^1])).ToHashSet(StringComparer.OrdinalIgnoreCase),
            tables.Select(file => string.Join('/', file[..^1])).ToHashSet(StringComparer.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Where a file goes, as the parts of a path inside the table's folder, or null when it is left out.
    /// </summary>
    /// <param name="file">The file's path in the archive, without a folder that wraps the whole archive.</param>
    public static string[]? Place(string[] file, Context context)
    {
        var name = file[^1];
        var extension = Path.GetExtension(name);
        var stem = Path.GetFileNameWithoutExtension(name);
        var rom = context.Target.ExpectedRom ?? context.Target.RomNames.FirstOrDefault();

        // Content for a DMD library keeps its folder: the table's script names it.
        for (var i = 0; i < file.Length - 1; i++)
        {
            if (file[i].EndsWith(".UltraDMD", StringComparison.OrdinalIgnoreCase) || file[i].EndsWith(".FlexDMD", StringComparison.OrdinalIgnoreCase))
            {
                return file[i..];
            }
        }

        for (var i = 0; i < file.Length - 1; i++)
        {
            if (!Anchors.TryGetValue(file[i], out var folder))
            {
                continue;
            }

            var rest = file[(i + 1)..];
            if (folder == "pinmame/roms")
            {
                // A folder called "ROM" holds the ROM archives; anything else in it is a note for the reader.
                return HasExtension(name, ".zip") ? ["pinmame", "roms", name.ToLowerInvariant()] : [name];
            }

            if (folder == "scripts" && IsCoreScript(name, context))
            {
                return null;
            }

            if (folder == "pinmame" && rest.Length > 1 && PinmameFolders.Contains(rest[0]))
            {
                rest = [rest[0].ToLowerInvariant(), .. rest[1..]];
            }

            return [.. folder.Split('/'), .. rest];
        }

        if (HasExtension(name, ".vpx") || HasExtension(name, ".directb2s"))
        {
            return [name];
        }

        if (HasExtension(name, ".zip") && context.Target.RomNames.Contains(stem, StringComparer.OrdinalIgnoreCase))
        {
            return ["pinmame", "roms", name.ToLowerInvariant()];
        }

        if (HasExtension(name, ".nv"))
        {
            return ["pinmame", "nvram", name];
        }

        if (HasExtension(name, ".vbs"))
        {
            // A script named after the table replaces the table's own. Any other script is an extra the table
            // loads, unless Visual Pinball ships that script itself: an old copy would shadow the current one.
            return context.TableNames.Contains(stem) ? [name] : IsCoreScript(name, context) ? null : ["scripts", name];
        }

        if (rom is not null && SerumFiles.Contains(extension))
        {
            return ["serum", rom, name];
        }

        if (rom is not null && VniFiles.Contains(extension))
        {
            return ["vni", rom, name];
        }

        // What sits beside a table in the archive sits beside it on disk; the rest keeps its place.
        return context.TableFolders.Contains(string.Join('/', file[..^1])) ? [name] : file;
    }

    private static bool IsCoreScript(string name, Context context) =>
        HasExtension(name, ".vbs") && context.Target.CoreScripts.Contains(name);

    private static bool HasExtension(string name, string extension) =>
        Path.GetExtension(name).Equals(extension, StringComparison.OrdinalIgnoreCase);
}
