using System.Text.RegularExpressions;
using VpxStudio.Core.Library;

namespace VpxStudio.Core.Vpx;

/// <summary>
/// The machines whose maker publishes the whole game as an update that is one file. A game file is made straight from
/// that, and there is no card image to get.
/// </summary>
public static partial class Vpmu
{
    private static readonly Uri UpdatesPage = new("https://www.spookypinball.com/game-support/");

    /// <summary>The ending of a dated update, for each family of game file names: the names end in the same date.</summary>
    private static readonly Dictionary<string, string> DatedUpdates = new(StringComparer.OrdinalIgnoreCase)
    {
        ["evildead"] = "ed", ["scooby"] = "scooby", ["beetlejuice"] = "beetlejuice", ["looney"] = "looney",
    };

    /// <summary>The one whose update has a version number in its name in place of a date.</summary>
    private const string NumberedUpdate = "tcm";

    /// <summary>The one whose player is not in its update on Linux either.</summary>
    private const string NeedsPlayer = "looney";

    /// <summary>The families whose update is encrypted. VPMU asks its user for the key.</summary>
    private static readonly HashSet<string> LockedUpdates = new(StringComparer.OrdinalIgnoreCase)
    {
        "halloween", "ultraman", "acnc", "rickmorty", "houdini", "hotwheels", "okto", "lov", "tank", "labyrinth", "dune", "winchester",
    };

    [GeneratedRegex(@"^([a-z]+)_(\d\d)(\d\d)(\d\d)$", RegexOptions.IgnoreCase)]
    private static partial Regex DatedSet();

    [GeneratedRegex(@"^tcm_(\d)(\d\d)$", RegexOptions.IgnoreCase)]
    private static partial Regex NumberedSet();

    // A browser adds "(1)" to the name of a second copy.
    [GeneratedRegex(@"^(v?\d{4}\.\d\d\.\d\d(\.\d+)?( ?\(\d+\))?\.(ed|scooby|beetlejuice|looney)|tcm-\d+_\d+( ?\(\d+\))?\.pkg)$", RegexOptions.IgnoreCase)]
    private static partial Regex UpdateFile();

    /// <summary>The maker's update that a game file is made from.</summary>
    /// <param name="Label">What to look for: the file's name, or the part of it that is known.</param>
    /// <param name="Page">Where the maker publishes it.</param>
    public sealed record MakerUpdate(string Label, Uri Page)
    {
        /// <summary>What the name of the file looks like.</summary>
        public required Regex Name { get; init; }

        /// <summary>True when VPMU has to download the player the game runs on.</summary>
        public bool FetchesPlayer { get; init; }

        public bool Is(string file) => Name.IsMatch(Path.GetFileName(file));
    }

    /// <summary>The update a game file is made from, or null when it is made from something else or the name is not known.</summary>
    public static MakerUpdate? UpdateFor(string rom)
    {
        MakerUpdate Update(string label, string name, bool fetches) => new(label, UpdatesPage)
        {
            Name = new Regex("^" + name + "$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant),
            FetchesPlayer = fetches || !OperatingSystem.IsLinux(),
        };

        const string copy = @"( ?\(\d+\))?\.";
        if (DatedSet().Match(rom) is { Success: true } dated && DatedUpdates.TryGetValue(dated.Groups[1].Value, out var ending))
        {
            var date = $"20{dated.Groups[2].Value}.{dated.Groups[3].Value}.{dated.Groups[4].Value}";
            return Update($"{date}.{ending}", "v?" + Regex.Escape(date) + @"(\.\d+)?" + copy + ending, dated.Groups[1].Value.Equals(NeedsPlayer, StringComparison.OrdinalIgnoreCase));
        }

        if (NumberedSet().Match(rom) is { Success: true } numbered)
        {
            var version = $"{NumberedUpdate}-{numbered.Groups[1].Value}_{numbered.Groups[2].Value}";
            return Update(version + ".pkg", version + copy + "pkg", fetches: false);
        }

        return null;
    }

    /// <summary>True when a game file is made from an update that is encrypted, which takes a key that only its owner has.</summary>
    public static bool IsLocked(string rom) => LockedUpdates.Contains(rom.Split('_')[0]);

    /// <summary>True for the name of any update that a game file can be made from, whichever machine and version it is.</summary>
    public static bool IsMakerUpdateName(string file) => UpdateFile().IsMatch(Path.GetFileName(file));

    /// <summary>True when a game file can be made from a file: a card image, or a maker's update.</summary>
    public static bool CanMakeFrom(string file) => IsMakerUpdateName(file) || IsCardImage(file);

    /// <summary>The update for a table's game file, when the player has put it in the table's folder as it is.</summary>
    public static string? UpdateIn(LocalTable table)
    {
        if (table.RequiredRom is not { } rom || UpdateFor(rom) is not { } update)
        {
            return null;
        }

        return new[] { Path.Combine(table.Folder, "pinmame", "roms"), table.Folder }.Where(Directory.Exists)
            .SelectMany(folder => Directory.EnumerateFiles(folder)).Where(update.Is).Order(StringComparer.Ordinal).FirstOrDefault();
    }

    /// <summary>True when VPMU runs a game in bubblewrap, and this Linux doesn't have it.</summary>
    public static bool LacksSandbox(string rom, string? path = null) =>
        OperatingSystem.IsLinux() && (UpdateFor(rom) is not null || IsLocked(rom))
        && !(path ?? Environment.GetEnvironmentVariable("PATH") ?? "").Split(':', StringSplitOptions.RemoveEmptyEntries).Any(folder => File.Exists(Path.Combine(folder, "bwrap")));
}
