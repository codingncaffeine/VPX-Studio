namespace VpxStudio.Core.Library;

/// <summary>One table file found on disk, with what sits beside it.</summary>
public sealed record LocalTable(string TablePath, IReadOnlyList<string> RomNames, bool HasWheel, bool HasInfoFile)
{
    public string Folder => Path.GetDirectoryName(TablePath)!;
    public string FileName => Path.GetFileName(TablePath);
    public string Name => Path.GetFileNameWithoutExtension(TablePath);
}

/// <summary>Finds the tables under a Tables folder laid out one folder per table.</summary>
public static class TableScanner
{
    /// <summary>Folders that hold a table's companion files, never tables of their own.</summary>
    private static readonly HashSet<string> CompanionFolders = new(StringComparer.OrdinalIgnoreCase)
    {
        "cache", "autosave", "medias", "music", "pinmame", "pupvideos", "altsound", "scripts", "serum", "vni", "user",
    };

    private static readonly EnumerationOptions AnyCase = new() { MatchCasing = MatchCasing.CaseInsensitive, IgnoreInaccessible = true };

    public static IReadOnlyList<LocalTable> Scan(string root)
    {
        var tables = new List<LocalTable>();
        if (Directory.Exists(root))
        {
            Visit(root, tables);
        }

        tables.Sort((a, b) => string.Compare(a.TablePath, b.TablePath, StringComparison.OrdinalIgnoreCase));
        return tables;
    }

    private static void Visit(string folder, List<LocalTable> tables)
    {
        var files = Directory.GetFiles(folder, "*.vpx", AnyCase);
        if (files.Length > 0)
        {
            var roms = RomNames(folder);
            foreach (var file in files)
            {
                tables.Add(new LocalTable(file, roms, HasMedia(folder, file, "Wheel"), HasInfo(folder, file)));
            }
        }

        foreach (var child in Directory.GetDirectories(folder, "*", AnyCase))
        {
            if (!CompanionFolders.Contains(Path.GetFileName(child)))
            {
                Visit(child, tables);
            }
        }
    }

    private static IReadOnlyList<string> RomNames(string folder)
    {
        var roms = Path.Combine(folder, "pinmame", "roms");
        if (!Directory.Exists(roms))
        {
            return [];
        }

        return Directory.GetFiles(roms, "*.zip", AnyCase)
            .Select(path => Path.GetFileNameWithoutExtension(path).ToLowerInvariant())
            .Order(StringComparer.Ordinal)
            .ToList();
    }

    /// <summary>A companion file is named after the table file or after the folder that holds it.</summary>
    private static IEnumerable<string> CompanionNames(string folder, string tableFile) =>
        new[] { Path.GetFileNameWithoutExtension(tableFile), Path.GetFileName(folder) }.Distinct(StringComparer.OrdinalIgnoreCase);

    private static bool HasInfo(string folder, string tableFile) =>
        CompanionNames(folder, tableFile).Any(name => File.Exists(Path.Combine(folder, name + ".info")));

    private static bool HasMedia(string folder, string tableFile, string type)
    {
        var medias = Path.Combine(folder, "medias");
        if (!Directory.Exists(medias))
        {
            return false;
        }

        return CompanionNames(folder, tableFile)
            .Any(name => Directory.GetFiles(medias, $"({type}) {name}.*", AnyCase).Length > 0);
    }
}
