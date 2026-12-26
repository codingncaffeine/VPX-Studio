using VpxStudio.Core.Firmware;
using VpxStudio.Core.Library;
using VpxStudio.Core.Play;

namespace VpxStudio.Core.Tests;

public sealed class KnownCountersTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("vpxstudio-known-").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    /// <summary>The map of a machine that says nothing about counters, and no ROM beside the table.</summary>
    private MemoryMap Map(string rom)
    {
        var maps = Directory.CreateDirectory(Path.Combine(_root, "plugins", "pinmame", "memmaps")).FullName;
        Directory.CreateDirectory(Path.Combine(maps, "platforms"));
        File.WriteAllText(Path.Combine(maps, "index.json"), $$"""{ "{{rom}}": "rom.map.json" }""");
        File.WriteAllText(Path.Combine(maps, "rom.map.json"), """{ "_fileformat": 0.9, "_metadata": { "platform": "sample" } }""");
        File.WriteAllText(Path.Combine(maps, "platforms", "sample.json"), """{ "endian": "big", "memory_layout": [ { "address": "0x0000", "size": "0x2000", "type": "nvram" } ] }""");
        return MemoryMap.For(Path.Combine(_root, "VPinballX_BGFX"), new LocalTable(Path.Combine(_root, "Sample.vpx"), [rom], false, false), rom)!;
    }

    [Fact]
    public void ACounterIsReadFromItsOwnPlace()
    {
        var map = Map("clas1812");
        Assert.Equal(20, map.Play.Counters.Count);
        Assert.Equal(60, map.Play.Counters.SelectMany(one => one.Addresses).Distinct().Count());

        var memory = new byte[map.FileLength];
        (memory[0x466], memory[0x467], memory[0x468]) = (0x01, 0x23, 0x45);
        var reading = MachineReading.From(memory, map)!;
        Assert.Equal(12345, reading.Counters["Audits/ZOMB ROUNDS"]);
        Assert.Equal(12345, reading.Counters.Values.Sum());
    }

    [Fact]
    public void AnotherMachineHasNone() => Assert.Empty(Map("smpl_100").Play.Counters);
}
