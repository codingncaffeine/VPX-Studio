using VpxStudio.Core.Firmware;

namespace VpxStudio.Core.Library;

/// <summary>The electronics a machine was built on. Machines that share them share their menus, keys and first-run habits.</summary>
public enum MachineHardware
{
    GottliebSystem1,
    GottliebSystem80,
    GottliebSystem3,

    /// <summary>The kind before it, in a machine whose menu names the button to push for each part and has no list to move through.</summary>
    GottliebSystem3Buttons,
    WilliamsEarly,
    WilliamsSystem11,
    Wpc,
    BallyEarly,
    Bally6803,
    DataEast,
    Whitestar,
    Sam,
    Spike,

    /// <summary>A newer machine of the maker that built the two kinds before it, when which of them it is isn't known: they share their buttons.</summary>
    SternModern,
    Capcom,
}

/// <summary>
/// One thing worth knowing about a machine's own software: a line or two, and the steps to take when there
/// are any. A tip the player has to act on before a first game says so.
/// </summary>
public sealed record FirmwareTip(string Title, string Text, IReadOnlyList<string> Steps, bool BeforePlaying = false);

/// <summary>
/// What a player has to know about the software inside a machine before the table plays as expected: memory
/// that must be set up once, volume that starts low, a coin door that cuts the flippers' power. The advice
/// goes by the machine's electronics, which a table's script names exactly and a maker and year name roughly.
/// Keys are the ones Visual Pinball uses until the player changes them.
/// </summary>
public static class FirmwareTips
{
    private static readonly FirmwareTip OwnFirstSetup = new(
        "The first start",
        "The machines of the last few years open a screen called Guided Setup the first time they run, and start no game until it has been saved. \"Set up this table\" does that for you. To do it by hand, follow these steps.",
        [
            "Start the table and wait until Guided Setup is on the machine's screen. That takes about half a minute.",
            "Press End to open the coin door.",
            "Press 8. \"Save & Exit\" at the bottom is marked now.",
            "Press 0 to save.",
            "Press End to close the coin door.",
        ],
        BeforePlaying: true);

    private static readonly FirmwareTip OwnVolumeKeys = new(
        "Volume",
        "These machines had a volume knob, so there's no volume setting inside them. Use Visual Pinball's own volume keys: minus (-) and equals (=).",
        []);

    private static readonly FirmwareTip SecondStart = new(
        "If it won't take coins",
        "Some machines set up their memory the first time they run. Close the table and start it again.",
        []);

    private static readonly FirmwareTip CoinsPerCredit = new(
        "If a coin gives no credit",
        "These machines set their prices with switches on the circuit board, not in a menu, and a table can start out asking for several coins per credit. Press the coin key (5) a few more times: four coins is the most it asks for. To change it for good, open Visual Pinball's in-game menu (F12), find the table's DIP options, and set each coin chute to 1/1, which is one coin for one credit.",
        [],
        BeforePlaying: true);

    private static readonly FirmwareTip AdvanceMenu = new(
        "The machine's menu",
        "Press 8 to step through the machine's tests and settings. Press 7 to switch between stepping forward and backward.",
        []);

    private static readonly FirmwareTip QuietAtFirst = new(
        "Turn the volume up",
        "These tables often start out very quiet. While the table is waiting for a game, press 9 to turn the volume up and 8 to turn it down.",
        []);

    private static readonly FirmwareTip FourButtonMenu = new(
        "The machine's menu",
        "Press 0 to open the menu and to select, 8 and 9 to move through it, and 7 to go back.",
        []);

    private static readonly Dictionary<MachineHardware, (string Name, FirmwareTip[] Tips)> Known = new()
    {
        [MachineHardware.GottliebSystem3] = ("Gottlieb System 3",
        [
            new FirmwareTip(
                "Before your first game",
                "These machines won't take coins until their memory has been set up, once for each table. Press \"Set up this table\" beside a table you have, and VPX Studio does it for you. If you would rather do it yourself, these are the steps.",
                [
                    "Start the table and press 7 to open the machine's menu.",
                    "If the display asks you to push a button and shows no list, press the left flipper (Left Shift) once and Start (1) twice, and then go to the last step.",
                    "Press the left flipper (Left Shift) until Game Adjustments is highlighted, then press the right flipper (Right Shift) to select it.",
                    "Press Start (1) to load the factory settings, then press Start again to choose English.",
                    "Close the table completely and start it again.",
                ],
                BeforePlaying: true),
            OwnVolumeKeys,
        ]),
        [MachineHardware.GottliebSystem3Buttons] = ("Gottlieb System 3",
        [
            new FirmwareTip(
                "Before your first game",
                "This machine won't take coins until its memory has been set up, once for each table. Press \"Set up this table\" beside a table you have, and VPX Studio does it for you. If you'd like to set up the table manually instead, follow these steps.",
                [
                    "Start the table, wait for the score display to light up, and press 7 to open the machine's menu.",
                    "Press the left flipper (Left Shift) once. The display now switches between \"Push test button for game adjustments\" and \"Credit button loads factory settings\".",
                    "Press Start (1) once. The display says \"Credit button loads English\".",
                    "Press Start (1) again. The display says \"Factory settings loaded\" for a moment, and then \"First replay level\".",
                    "Close the table completely and start it again. Coins now buy credits.",
                ],
                BeforePlaying: true),
            OwnVolumeKeys,
        ]),
        [MachineHardware.GottliebSystem80] = ("Gottlieb System 80", [CoinsPerCredit, SecondStart, OwnVolumeKeys]),
        [MachineHardware.GottliebSystem1] = ("Gottlieb System 1", [CoinsPerCredit, SecondStart, OwnVolumeKeys]),
        [MachineHardware.Bally6803] = ("Bally 6803",
        [
            new FirmwareTip(
                "If it won't take coins",
                "These machines often refuse coins until their memory has been set up. Close the table and start it once more. If it still takes no coins, the community sites offer a ready-made memory file (an .nv file) for these machines. It goes in the table's pinmame/nvram folder.",
                [],
                BeforePlaying: true),
        ]),
        [MachineHardware.BallyEarly] = ("early Bally and Stern solid-state",
        [
            new FirmwareTip(
                "Balls per game and other settings",
                "These machines have no settings menu. Balls per game, free play and the like are switches on the circuit board. Visual Pinball shows them in its in-game menu (F12), with the table's options. If a coin gives no credit, the coins per credit setting is there too.",
                []),
        ]),
        [MachineHardware.WilliamsEarly] = ("Williams System 3 to 7", [SecondStart, AdvanceMenu]),
        [MachineHardware.WilliamsSystem11] = ("Williams System 9 and 11", [SecondStart, AdvanceMenu]),
        [MachineHardware.Wpc] = ("Williams WPC",
        [
            new FirmwareTip(
                "The first start",
                "The display says \"Factory Settings Restored\" the first time a table runs. That's normal: the machine has just set up its memory.",
                []),
            new FirmwareTip(
                "Volume",
                "While the table is waiting for a game, press 9 to turn the volume up and 8 to turn it down. If nothing happens, press End to open the coin door and try again.",
                []),
            new FirmwareTip(
                "If the flippers are dead",
                "The later machines cut the power to the flippers while the coin door is open. Press End to close it.",
                []),
            FourButtonMenu,
        ]),
        [MachineHardware.DataEast] = ("Data East and early Sega",
        [
            new FirmwareTip(
                "The machine's menu",
                "Press 7 to open the menu and to step through it. Press 8 to switch between stepping forward and backward, and Start (1) to change a setting.",
                []),
            new FirmwareTip(
                "Volume",
                "Most of these machines had a volume knob, so there's no setting for it. Use Visual Pinball's own volume keys: minus (-) and equals (=). A few of the later ones have a volume setting in their menu.",
                []),
        ]),
        [MachineHardware.Whitestar] = ("Sega and Stern Whitestar",
        [
            new FirmwareTip(
                "Volume",
                "While the table is waiting for a game, press 8 or 9 to change the volume.",
                []),
            new FirmwareTip(
                "The machine's menu",
                "Press 7 to open the menu and to select. Press 8 and 9 to move through it.",
                []),
        ]),
        [MachineHardware.Sam] = ("Stern S.A.M.",
        [
            QuietAtFirst,
            FourButtonMenu,
        ]),
        [MachineHardware.Spike] = ("Stern SPIKE",
        [
            QuietAtFirst,
            new FirmwareTip(
                "If the flippers are dead",
                "The coin door has to be closed for the flippers to get power. Press End to close it.",
                []),
            FourButtonMenu,
        ]),
        [MachineHardware.SternModern] = ("newer Stern", [OwnFirstSetup, QuietAtFirst, FourButtonMenu]),
        [MachineHardware.Capcom] = ("Capcom",
        [
            new FirmwareTip(
                "The machine's menu",
                "Press 7 to open the menu. The flipper buttons move through it, Start (1) selects, and 7 closes it again. The volume is under Set Volume.",
                []),
        ]),
    };

    /// <summary>The scripts Visual Pinball ships for each kind of electronics; a table's script loads one of them by name.</summary>
    private static readonly Dictionary<string, MachineHardware> Scripts = new(StringComparer.OrdinalIgnoreCase)
    {
        ["gts1.vbs"] = MachineHardware.GottliebSystem1,
        ["sys80.vbs"] = MachineHardware.GottliebSystem80,
        ["gts3.vbs"] = MachineHardware.GottliebSystem3,
        ["s4.vbs"] = MachineHardware.WilliamsEarly,
        ["s6.vbs"] = MachineHardware.WilliamsEarly,
        ["s7.vbs"] = MachineHardware.WilliamsEarly,
        ["s11.vbs"] = MachineHardware.WilliamsSystem11,
        ["wpc.vbs"] = MachineHardware.Wpc,
        ["bally.vbs"] = MachineHardware.BallyEarly,
        ["stern.vbs"] = MachineHardware.BallyEarly,
        ["6803.vbs"] = MachineHardware.Bally6803,
        ["de.vbs"] = MachineHardware.DataEast,
        ["de2.vbs"] = MachineHardware.DataEast,
        ["sega.vbs"] = MachineHardware.Whitestar,
        ["sega2.vbs"] = MachineHardware.Whitestar,
        ["sam.vbs"] = MachineHardware.Sam,
        ["spike1.vbs"] = MachineHardware.Spike,
        ["spike2.vbs"] = MachineHardware.Spike,
        ["capcom.vbs"] = MachineHardware.Capcom,
    };

    /// <summary>What the electronics are called.</summary>
    public static string NameOf(MachineHardware hardware) => Known[hardware].Name;

    /// <summary>The tips for one kind of electronics, the ones to act on before a first game first.</summary>
    public static IReadOnlyList<FirmwareTip> For(MachineHardware hardware) =>
        Known[hardware].Tips.OrderByDescending(tip => tip.BeforePlaying).ToList();

    /// <summary>The electronics a table's script is written for, going by the hardware script it loads. Null when that script is not one of the known ones.</summary>
    public static MachineHardware? FromScript(string? hardwareScript) =>
        hardwareScript is not null && Scripts.TryGetValue(Path.GetFileName(hardwareScript.Trim()), out var hardware) ? hardware : null;

    /// <summary>
    /// The electronics of the machine whose ROM a table runs, going by the map of the machine's memory. It is for a
    /// table with a hardware script of its own, and only some machines can be told this way. Null for all others.
    /// </summary>
    public static MachineHardware? FromRom(string? program, LocalTable table)
    {
        if (table.RequiredRom is not { } rom || table.Emulator is null || MemoryMap.Load(program, rom) is not { } map || !FirstSetup.IsFor(map))
        {
            return null;
        }

        // The machines with a list to move through keep their settings higher up in the memory than the others.
        return map.BallsAt < 0xD00 ? MachineHardware.GottliebSystem3Buttons : MachineHardware.GottliebSystem3;
    }

    /// <summary>
    /// The electronics of a game's machine. A table of the player's own answers first: its script loads the
    /// hardware script for them, and a table that emulates no machine has no firmware to give tips about.
    /// Without one, the game's maker and year answer, and for a game with neither (a new table built around an
    /// older machine's ROM) the maker and year of the ROM it uses.
    /// </summary>
    /// <param name="game">The game.</param>
    /// <param name="tables">The player's tables of it.</param>
    /// <param name="roms">The ROMs the emulator knows.</param>
    /// <param name="romNames">The ROMs the game's tables use.</param>
    /// <param name="fromRom">What <see cref="FromRom"/> says about those tables. It counts when none of them loads a hardware script that is known.</param>
    public static MachineHardware? HardwareOf(VpxStudio.Core.Catalog.CatalogGame game, IEnumerable<LocalTable> tables, RomCatalog roms, IEnumerable<string> romNames, MachineHardware? fromRom = null)
    {
        var read = tables.Where(table => table.ScriptRead).ToList();
        if (read.Count > 0)
        {
            if (read.All(table => table.Emulator is null))
            {
                return null;
            }

            var loaded = read.Select(table => table.HardwareScript).OfType<string>().ToList();
            if (loaded.Count > 0)
            {
                return loaded.Select(FromScript).FirstOrDefault(hardware => hardware is not null) ?? fromRom;
            }
        }

        if (FromMaker(game.Manufacturer, game.Year, game.Type) is { } built)
        {
            return built;
        }

        if (game.Type is "EM" or "PM")
        {
            return null;
        }

        foreach (var name in romNames)
        {
            // A variant of a ROM can be years newer than the machine; the ROM it is a variant of carries the machine's year.
            if (roms.Find(name) is { } set && (roms.Find(set.Root) ?? set) is var first && FromMaker(first.Manufacturer, first.Year, null) is { } donor)
            {
                return donor;
            }
        }

        return null;
    }

    /// <summary>
    /// The electronics of a machine, going by who built it and when. A maker used one design for years at a
    /// time, so most years give one answer; in a year when a maker built on two designs the answer is null,
    /// because a tip for the wrong machine is worse than none. A machine with no electronics has none either.
    /// </summary>
    public static MachineHardware? FromMaker(string? manufacturer, int year, string? type)
    {
        if (string.IsNullOrWhiteSpace(manufacturer) || type is "EM" or "PM")
        {
            return null;
        }

        bool Is(string name) => manufacturer.Contains(name, StringComparison.OrdinalIgnoreCase);

        if (Is("Gottlieb") || Is("Premier") || Is("Mylstar"))
        {
            return year switch
            {
                >= 1977 and <= 1979 => MachineHardware.GottliebSystem1,
                >= 1981 and <= 1988 => MachineHardware.GottliebSystem80,
                >= 1990 and <= 1996 => MachineHardware.GottliebSystem3,
                _ => null,
            };
        }

        if (Is("Data East"))
        {
            return year is >= 1987 and <= 1995 ? MachineHardware.DataEast : null;
        }

        if (Is("Sega"))
        {
            return year switch
            {
                1994 => MachineHardware.DataEast,
                >= 1996 and <= 1999 => MachineHardware.Whitestar,
                _ => null,
            };
        }

        if (Is("Stern"))
        {
            return year switch
            {
                >= 1977 and <= 1984 => MachineHardware.BallyEarly,
                >= 1999 and <= 2005 => MachineHardware.Whitestar,
                >= 2006 and <= 2014 => MachineHardware.Sam,
                >= 2015 => MachineHardware.SternModern,
                _ => null,
            };
        }

        if (Is("Capcom"))
        {
            return year is >= 1995 and <= 1997 ? MachineHardware.Capcom : null;
        }

        if (Is("Williams"))
        {
            return year switch
            {
                >= 1977 and <= 1983 => MachineHardware.WilliamsEarly,
                >= 1985 and <= 1989 => MachineHardware.WilliamsSystem11,
                >= 1991 and <= 1998 => MachineHardware.Wpc,
                _ => null,
            };
        }

        if (Is("Bally") || Is("Midway"))
        {
            return year switch
            {
                >= 1977 and <= 1984 => MachineHardware.BallyEarly,
                >= 1986 and <= 1988 => MachineHardware.Bally6803,
                >= 1991 and <= 1998 => MachineHardware.Wpc,
                _ => null,
            };
        }

        return null;
    }
}
