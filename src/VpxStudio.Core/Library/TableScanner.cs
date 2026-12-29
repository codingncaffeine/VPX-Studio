namespace VpxStudio.Core.Library;

/// <summary>One table file found on disk, with what sits beside it.</summary>
public sealed record LocalTable(string TablePath, IReadOnlyList<string> RomNames, bool HasWheel, bool HasInfoFile)
{
    /// <summary>The ROM the table's own script asks for, in lower case. Null when it names none or was not read.</summary>
    public string? RequiredRom { get; init; }

    /// <summary>The name the table's script saves a high score list of its own under. Null when it keeps none.</summary>
    public string? ScoreName { get; init; }

    /// <summary>The emulator the table's script uses ("VPinMAME" for the one built into Visual Pinball). Null when it emulates nothing.</summary>
    public string? Emulator { get; init; }

    /// <summary>The hardware script the table's script loads, which says what electronics the machine has.</summary>
    public string? HardwareScript { get; init; }

    /// <summary>The game the table's information file says it is, by the table list's id. Null when it does not say.</summary>
    public string? GameId { get; init; }

    /// <summary>The entry of the table list the app installed the table from. Null for a table that came some other way.</summary>
    public InstalledFile? InstalledFile { get; init; }

    /// <summary>True when the user marked the table as a favorite.</summary>
    public bool IsFavorite { get; init; }

    /// <summary>When the user made it the primary one of several tables of a game. Null when they never did.</summary>
    public DateTimeOffset? PrimarySince { get; init; }

    /// <summary>True when a backglass file sits beside the table under the table's name or its folder's.</summary>
    public bool HasBackglass { get; init; }

    /// <summary>True when the table's script could be read.</summary>
    public bool ScriptRead { get; init; }

    /// <summary>When the table was last played, for how long and how often.</summary>
    public TableStats Stats { get; init; } = TableStats.None;

    /// <summary>True when the table asks for a ROM and that ROM is in its folder.</summary>
    public bool HasRequiredRom => RequiredRom is not null && RomNames.Contains(RequiredRom, StringComparer.OrdinalIgnoreCase);

    /// <summary>Every ROM name that says which game this is: the one the script asks for and the ones in the folder.</summary>
    public IEnumerable<string> RomHints => RequiredRom is null ? RomNames : RomNames.Append(RequiredRom);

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
        // A folder that cannot be read, or that goes away while it is read (a drive unplugged), is passed over:
        // the scan gives what it could reach and never fails for the rest.
        string[] files;
        string[] children;
        try
        {
            files = Directory.GetFiles(folder, "*.vpx", AnyCase);
            children = Directory.GetDirectories(folder, "*", AnyCase);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return;
        }

        if (files.Length > 0)
        {
            try
            {
                var roms = RomNames(folder);
                foreach (var file in files)
                {
                    tables.Add(new LocalTable(file, roms, HasMedia(folder, file, "Wheel"), HasInfo(folder, file)) { RequiredRom = VpxFile.RequiredRom(file), ScoreName = VpxFile.ScoreName(file), Emulator = VpxFile.Emulator(file), HardwareScript = VpxFile.HardwareScript(file), ScriptRead = VpxFile.HasScript(file), Stats = TableInfoFile.ReadStats(file), GameId = TableInfoFile.ReadGameId(file), InstalledFile = TableInfoFile.ReadInstalled(file), IsFavorite = TableInfoFile.IsFavorite(file), PrimarySince = TableInfoFile.ReadPrimary(file), HasBackglass = HasBackglassFile(folder, file) });
                }
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
            }
        }

        foreach (var child in children)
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

    private static bool HasBackglassFile(string folder, string tableFile) =>
        CompanionNames(folder, tableFile).Any(name => Directory.GetFiles(folder, name + ".directb2s", AnyCase).Length > 0);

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
