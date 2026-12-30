using VpxStudio.Core.Firmware;
using VpxStudio.Core.Vpx;

namespace VpxStudio.Core.Library;

/// <summary>Something that would spoil a game on a table.</summary>
public enum ReadyIssue
{
    /// <summary>The table asks for a ROM that is not in its folder, or that the emulator does not know.</summary>
    Rom,

    /// <summary>The ROM lacks its sound files, and the emulator runs the game without any sound.</summary>
    NoSound,

    /// <summary>The ROM lacks files, or has wrong ones, and the emulator does not start the machine.</summary>
    WontStart,

    /// <summary>The machine does not start because of a chip with a byte that was read wrong, which can be corrected.</summary>
    MisreadChip,

    /// <summary>The table runs on an emulator that Visual Pinball does not have here.</summary>
    Emulator,

    /// <summary>The table runs on VPMU, and its game file is missing or is something that VPMU can't use.</summary>
    GameFile,

    /// <summary>VPMU runs the game in a program that this Linux doesn't have.</summary>
    Sandbox,

    /// <summary>The machine takes no coins until it has been set up.</summary>
    NotSetUp,

    /// <summary>One credit takes several coins, so the first coin seems to do nothing.</summary>
    SeveralCoins,

    /// <summary>The machine's volume is at nothing, or so low that it can hardly be heard.</summary>
    Quiet,

    /// <summary>The emulator plays the machine's sound far below what it could, and the machine has no volume setting of its own.</summary>
    SoftSound,

    /// <summary>The table's sound set plays far too softly.</summary>
    SoftSoundSet,

    /// <summary>A corrected script lies beside the table that was made for another version of it.</summary>
    OldScript,

    /// <summary>The table's script is known not to run on this system, and a corrected one is published.</summary>
    ScriptFix,
}

/// <summary>What was found when a table was looked over.</summary>
/// <param name="Issues">What would spoil a game. Empty when nothing was found.</param>
public sealed record ReadyReport(IReadOnlyList<ReadyIssue> Issues)
{
    /// <summary>A ROM in the table's folder, for the same machine, that the table could be made to use.</summary>
    public string? OtherRom { get; init; }

    /// <summary>How many coins one credit takes, when that is more than one.</summary>
    public int Coins { get; init; }

    /// <summary>The corrected script that is published for the table.</summary>
    public ScriptFix? Fix { get; init; }

    /// <summary>The kind of machine the table's ROM is for, when the ROM tells.</summary>
    public MachineHardware? Hardware { get; init; }

    /// <summary>True when the file with the game's name is the maker's update for a USB stick, which can't be played.</summary>
    public bool IsUpdatePackage { get; init; }

    /// <summary>True when the file with the game's name is the machine's whole SD card, which a game file can be made from.</summary>
    public bool IsCardImage { get; init; }

    /// <summary>The maker's update in the table's folder that the missing game file can be made from.</summary>
    public string? UpdateFile { get; init; }

    /// <summary>How much of what it could give the machine's sound is at, in percent, when that is half or less.</summary>
    public int SoundAt { get; init; }

    /// <summary>What VPMU says is wrong with the table's game file, in its own words, when it can't run it.</summary>
    public string? GameFileVerdict { get; init; }

    /// <summary>True when the machine did not start in a run without a window, which is all that is known about why.</summary>
    public bool FailedFirstRun { get; init; }

    /// <summary>True when the volume is at nothing at all.</summary>
    public bool Silent { get; init; }
}

/// <summary>Looks a table over for what would spoil a game. It reads files and changes nothing.</summary>
public static class ReadyCheck
{
    private const string BuiltIn = "VPinMAME";

    /// <summary>
    /// The tables whose ROMs are not complete, by the table's path. The emulator is asked about all of them at
    /// once, so this is done before the tables are looked over one by one.
    /// </summary>
    public static async Task<IReadOnlyDictionary<string, RomState>> IncompleteRomsAsync(string? program, IEnumerable<LocalTable> tables, RomCatalog roms, RomAuditor audit, CancellationToken cancel = default)
    {
        var asked = tables.Where(table => table.HasRequiredRom && (table.Emulator is null || table.Emulator.Equals(BuiltIn, StringComparison.OrdinalIgnoreCase))).ToList();
        if (asked.Count == 0 || MachineProcess.LibraryFor(program) is not { } library)
        {
            return new Dictionary<string, RomState>();
        }

        var states = await audit(library, asked.Select(table => new RomPlace(table.RequiredRom!, Path.Combine(table.Folder, "pinmame"), roms.ParentsOf(table.RequiredRom!).LastOrDefault() ?? table.RequiredRom!)).ToList(), cancel).ConfigureAwait(false);
        return asked.Zip(states ?? []).Where(pair => pair.Second != RomState.Complete).ToDictionary(pair => pair.First.TablePath, pair => pair.Second, StringComparer.Ordinal);
    }

    public static ReadyReport Look(string? program, LocalTable table, RomCatalog roms, ScriptFixes? fixes = null, IReadOnlyDictionary<string, RomState>? incomplete = null, RomRepair? repair = null, Version? vpmu = null, string? vpmuLibrary = null,
        IReadOnlyDictionary<string, string>? vpmuVerdicts = null, IReadOnlySet<string>? didNotStart = null)
    {
        var fix = fixes?.For(table);
        var issues = new List<ReadyIssue>();
        string? other = null;
        var (coins, silent) = (0, false);
        var builtIn = table.Emulator is null || table.Emulator.Equals(BuiltIn, StringComparison.OrdinalIgnoreCase);
        var (update, image) = (false, false);
        string? verdict = null, updateFile = null;
        if (Vpmu.Is(table.Emulator))
        {
            if (vpmu is null)
            {
                issues.Add(ReadyIssue.Emulator);
            }

            var named = Path.Combine(table.Folder, "pinmame", "roms", table.RequiredRom + ".zip");
            update = table.HasRequiredRom && Vpmu.IsUpdatePackage(named);
            image = table.HasRequiredRom && !update && Vpmu.IsCardImage(named);
            if (table.RequiredRom is not null && (update || image || !table.HasRequiredRom))
            {
                issues.Add(ReadyIssue.GameFile);
            }
            else if (table.RequiredRom is { } set && vpmuVerdicts is not null && vpmuVerdicts.TryGetValue(set, out var said) && !said.Equals(Vpmu.ReadyVerdict, StringComparison.OrdinalIgnoreCase))
            {
                // VPMU has looked into the file itself, which no check of names can match.
                verdict = said;
                issues.Add(ReadyIssue.GameFile);
            }

            try
            {
                updateFile = issues.Contains(ReadyIssue.GameFile) ? Vpmu.UpdateIn(table) : null;
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
            }

            if (table.RequiredRom is { } sandboxed && Vpmu.LacksSandbox(sandboxed))
            {
                issues.Add(ReadyIssue.Sandbox);
            }
        }
        else if (!builtIn && !HasEmulator(table.Emulator!))
        {
            issues.Add(ReadyIssue.Emulator);
        }
        else if (table.RequiredRom is { } rom)
        {
            var unknown = builtIn && roms.Count > 0 && roms.Find(rom) is null;
            if (unknown || !table.HasRequiredRom)
            {
                issues.Add(ReadyIssue.Rom);
                other = builtIn ? OtherRom(table, rom, roms) : null;
            }
        }

        if (incomplete is not null && incomplete.TryGetValue(table.TablePath, out var state))
        {
            issues.Add(state == RomState.Silent ? ReadyIssue.NoSound
                : (repair ?? RomRepair.BuiltIn).CanRepair(table.Folder, [table.RequiredRom!, .. roms.ParentsOf(table.RequiredRom!)]) ? ReadyIssue.MisreadChip
                : ReadyIssue.WontStart);
        }

        // A machine that did not start when it was run without a window won't start with one either.
        var failed = didNotStart?.Contains(table.TablePath) == true && !issues.Contains(ReadyIssue.WontStart) && !issues.Contains(ReadyIssue.MisreadChip) && !issues.Contains(ReadyIssue.Rom);
        if (failed)
        {
            issues.Add(ReadyIssue.WontStart);
        }

        if (fix is not null)
        {
            issues.Add(ReadyIssue.ScriptFix);
        }

        try
        {
            if (TableScript.IsOutdated(table.TablePath))
            {
                issues.Add(ReadyIssue.OldScript);
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
        }

        if (FirstSetup.IsNeeded(program, table, vpmu is null ? null : vpmuLibrary))
        {
            issues.Add(ReadyIssue.NotSetUp);
        }
        else if (MachineSettings.Load(program, table).Settings is { } machine)
        {
            coins = machine.CoinsForCredit;
            if (coins > 1)
            {
                issues.Add(ReadyIssue.SeveralCoins);
            }

            if (machine.Volume is { } volume && volume.Value <= volume.Minimum + ((volume.Maximum - volume.Minimum) / 8))
            {
                silent = volume.Value <= volume.Minimum;
                issues.Add(ReadyIssue.Quiet);
            }
        }

        var soft = 0;
        try
        {
            if (TableSound.LeftSoftAt(table) is { } at)
            {
                soft = at;
                issues.Add(ReadyIssue.SoftSound);
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
        }

        if (SoundSet.Find(table)?.IsMuffled(table.HardwareScript) == true)
        {
            issues.Add(ReadyIssue.SoftSoundSet);
        }

        return new ReadyReport(issues) { GameFileVerdict = verdict, FailedFirstRun = failed, SoundAt = soft, IsUpdatePackage = update, IsCardImage = image, UpdateFile = updateFile, OtherRom = other, Fix = fix, Coins = coins > 1 ? coins : 0, Silent = silent, Hardware = FirmwareTips.FromRom(program, table) };
    }

    /// <summary>
    /// True when an emulator other than the built-in one and VPMU can be there. On Windows it is a program of its own that
    /// registers itself; on other systems Visual Pinball has only the one it comes with.
    /// </summary>
    private static bool HasEmulator(string name) => OperatingSystem.IsWindows() && Type.GetTypeFromProgID(name + ".Controller") is not null;

    /// <summary>
    /// A ROM in the folder that belongs to the machine the table asks for: another version of it, or, when the
    /// emulator does not know the name the table uses, the one whose name begins with it.
    /// </summary>
    private static string? OtherRom(LocalTable table, string rom, RomCatalog roms)
    {
        var there = table.RomNames.Where(name => !name.Equals(rom, StringComparison.OrdinalIgnoreCase)).Select(roms.Find).OfType<RomSet>();
        var same = roms.Find(rom) is { } wanted
            ? there.Where(set => set.Root.Equals(wanted.Root, StringComparison.OrdinalIgnoreCase))
            : there.Where(set => set.Id.StartsWith(rom + "_", StringComparison.OrdinalIgnoreCase));
        return same.Select(set => set.Id).OrderDescending(StringComparer.OrdinalIgnoreCase).FirstOrDefault();
    }
}
