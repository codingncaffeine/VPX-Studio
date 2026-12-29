using VpxStudio.Core.Firmware;
using VpxStudio.Core.Library;
using VpxStudio.Core.Play;
using VpxStudio.Tests.Shared;

namespace VpxStudio.Core.Tests;

/// <summary>What a machine of this kind keeps count of, read from its ROM: the names, and where each count is.</summary>
public sealed class GottliebBookTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("vpxstudio-book-").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private string Program => Path.Combine(_root, "install", "VPinballX_BGFX");
    private LocalTable Table => new(Path.Combine(_root, "table", "Sample.vpx"), [StandInMenu.Rom], false, false) { RequiredRom = StandInMenu.Rom };

    private MemoryMap Map(bool romHasBook = true, bool mapHasBlock = true, bool romHasStart = false)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Program)!);
        StandInMenu.WriteMaps(Program, withBook: mapHasBlock);
        StandInMenu.WriteArchive(Path.Combine(_root, "table", "pinmame", "roms", StandInMenu.Rom + ".zip"), withBook: romHasBook, withStart: romHasStart);
        return MemoryMap.For(Program, Table, StandInMenu.Rom)!;
    }

    [Fact]
    public void TheMachinesOwnCountsAreReadByTheNamesItsRomHasForThem()
    {
        var map = Map();
        var labels = map.Play.Counters.Select(counter => counter.Label).ToList();

        // Everything that is kept, in the list's order. The first is worked out, two share a place, and one is not used.
        Assert.Equal(StandInMenu.Book.Except(["TOTAL EARNINGS", "GAME TIME", "TOTAL EXTRA BALLS", "NOT USED"]), labels);

        // Each count is three bytes at the place the ROM's table says, two digits in a byte.
        var memory = new byte[map.FileLength];
        void Put(string name, byte high, byte middle, byte low) => new[] { high, middle, low }.CopyTo(memory, StandInMenu.BookPlace(name));
        Put("TOTAL PLAYS", 0x00, 0x00, 0x07);
        Put("WOZZLES WON", 0x00, 0x12, 0x34);
        Put("3 WOZZLES", 0x00, 0x00, 0x02);
        Assert.Equal(StandInMenu.BookAt, StandInMenu.BookPlace("TOTAL PLAYS"));
        Assert.Equal(StandInMenu.BookAt + StandInMenu.BookLength - 4, StandInMenu.BookPlace("3 WOZZLES"));
        var reading = MachineReading.From(memory, map)!;
        Assert.Equal((7, 1234, 2), (reading.Counters["Audits/TOTAL PLAYS"], reading.Counters["Audits/WOZZLES WON"], reading.Counters["Audits/3 WOZZLES"]));
        Assert.Equal(7 + 1234 + 2, reading.Counters.Values.Sum());
    }

    [Fact]
    public void NothingIsGuessedWhenTheRomOrTheMapSaysTooLittle()
    {
        // No list in the ROM.
        Assert.Empty(Map(romHasBook: false).Play.Counters);

        // A list, but neither the program nor the map says where its counts begin.
        Assert.Empty(Map(mapHasBlock: false).Play.Counters);

        // The program's own routine is enough, whatever the map leaves out.
        var read = Map(mapHasBlock: false, romHasStart: true).Play.Counters;
        Assert.Equal(StandInMenu.Book.Count - 4, read.Count);
        Assert.Equal((uint)StandInMenu.BookPlace("WOZZLES WON"), read.Single(counter => counter.Label == "WOZZLES WON").Addresses[0]);

        // No ROM beside the table.
        File.Delete(Path.Combine(_root, "table", "pinmame", "roms", StandInMenu.Rom + ".zip"));
        Assert.Empty(MemoryMap.For(Program, Table, StandInMenu.Rom)!.Play.Counters);
    }

    /// <summary>
    /// Real ROMs, when VPXSTUDIO_PROGRAM names a Visual Pinball with maps and VPXSTUDIO_ROMS a folder that has them: the places
    /// agree with the ones that were found by hand for two machines, and with what a game on copies of two others moved.
    /// </summary>
    [Fact]
    public void RealRomsReadAsTheyWereSeenToCount()
    {
        var program = Environment.GetEnvironmentVariable("VPXSTUDIO_PROGRAM");
        var roms = Environment.GetEnvironmentVariable("VPXSTUDIO_ROMS") is { Length: > 0 } folder ? Path.Combine(folder, "pinmame", "roms") : null;
        string? Archive(string rom) => roms is not null && File.Exists(Path.Combine(roms, rom + ".zip")) ? Path.Combine(roms, rom + ".zip") : null;
        Assert.SkipWhen(program is null || new[] { "smb3", "smbmush", "sfight2", "stargat4", "wipeout" }.Any(rom => Archive(rom) is null), "The real ROMs are not here.");

        Dictionary<string, uint> Read(string rom) => GottliebBook.ReadCounters(Archive(rom)!, MemoryMap.Load(program!, rom)!).ToDictionary(counter => counter.Label, counter => counter.Addresses[0]);
        foreach (var rom in new[] { "smb3", "smbmush" })
        {
            var read = Read(rom);
            var places = read.Values.ToHashSet();
            Assert.All(KnownCounters.Of(rom), known => Assert.Contains(known.Addresses[0], places));
        }

        Assert.Equal(0x478u, Read("smb3")["MULTIBALL"]);
        Assert.Equal((0x927u, 0x9DBu), (Read("sfight2")["SERVICE CREDITS"], Read("sfight2")["12 DEFEATS"]));
        Assert.Equal((0x82Au, 0x82Du, 0x8F3u), (Read("stargat4")["TOTAL PLAYS PAID"], Read("stargat4")["CHUTE 1 COINS (L)"], Read("stargat4")["GLIDERCRAFT ABORT"]));

        // A machine whose map gives another block than the program uses is read by the program's word.
        Assert.True(Read("wipeout").Count > 60);
    }
}
