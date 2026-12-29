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

    private MemoryMap Map(bool romHasBook = true, bool mapHasBlock = true)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Program)!);
        StandInMenu.WriteMaps(Program, withBook: mapHasBlock);
        StandInMenu.WriteArchive(Path.Combine(_root, "table", "pinmame", "roms", StandInMenu.Rom + ".zip"), withBook: romHasBook);
        return MemoryMap.For(Program, Table, StandInMenu.Rom)!;
    }

    [Fact]
    public void TheMachinesOwnCountsAreReadByTheNamesItsRomHasForThem()
    {
        var map = Map();
        var labels = map.Play.Counters.Select(counter => counter.Label).ToList();

        // Everything that is kept, in the list's order. The first is worked out, the two times share a place, and one is not used.
        Assert.Equal(StandInMenu.Book.Except(["TOTAL EARNINGS", "BALL TIME", "GAME TIME", "NOT USED"]), labels);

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

        // A list, but the map knows no block of the length the ROM's table asks for.
        Assert.Empty(Map(mapHasBlock: false).Play.Counters);

        // No ROM beside the table.
        File.Delete(Path.Combine(_root, "table", "pinmame", "roms", StandInMenu.Rom + ".zip"));
        Assert.Empty(MemoryMap.For(Program, Table, StandInMenu.Rom)!.Play.Counters);
    }
}
