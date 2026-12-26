using System.IO.Compression;
using VpxStudio.Core.Firmware;
using VpxStudio.Tests.Shared;

namespace VpxStudio.Core.Tests;

public sealed class RomRepairTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("vpxstudio-repair").FullName;
    private readonly RomRepair _repair = new([StandInSite.SampleChip]);

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private string Write(string rom, params (string Name, byte[] Bytes)[] entries)
    {
        var path = Path.Combine(_folder, "pinmame", "roms", rom);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, StandInSite.Zip(entries));
        return path;
    }

    private static Dictionary<string, byte[]> Entries(string path)
    {
        using var zip = ZipFile.OpenRead(path);
        return zip.Entries.ToDictionary(entry => entry.FullName, entry =>
        {
            using var from = entry.Open();
            using var to = new MemoryStream();
            from.CopyTo(to);
            return to.ToArray();
        });
    }

    [Fact]
    public void TheCorrectedChipIsAddedAndNothingIsTakenOut()
    {
        var path = Write("Smpl.zip", ("u5.bin", StandInSite.MisreadBytes), ("game.cpu", [7, 7]));
        Assert.True(_repair.CanRepair(_folder, ["smpl"]));
        Assert.True(_repair.Repair(_folder, ["smpl"]));

        var entries = Entries(path);
        Assert.Equal(["corrected.u5", "game.cpu", "u5.bin"], entries.Keys.Order());
        Assert.Equal([9, 1, 8, 2], entries["corrected.u5"]);
        Assert.Equal(StandInSite.MisreadBytes, entries["u5.bin"]);
        Assert.Equal([7, 7], entries["game.cpu"]);
        Assert.Equal([path], Directory.GetFiles(Path.GetDirectoryName(path)!));

        // Once is enough.
        Assert.False(_repair.CanRepair(_folder, ["smpl"]));
        Assert.False(_repair.Repair(_folder, ["smpl"]));
    }

    [Fact]
    public void AnythingElseIsLeftAlone()
    {
        var other = Write("other.zip", ("u5.bin", [9, 1, 9, 3]));
        var right = Write("right.zip", ("u5.bin", StandInSite.MisreadBytes), ("fine.bin", [9, 1, 8, 2]));
        var broken = Path.Combine(Path.GetDirectoryName(other)!, "broken.zip");
        File.WriteAllBytes(broken, [1, 2, 3]);
        Write("unasked.zip", ("u5.bin", StandInSite.MisreadBytes));
        var before = new[] { other, right, broken }.Select(File.ReadAllBytes).ToList();

        Assert.False(_repair.Repair(_folder, ["other", "right", "broken", "absent"]));
        Assert.Equal(before, new[] { other, right, broken }.Select(File.ReadAllBytes));
        Assert.False(_repair.CanRepair(Path.Combine(_folder, "nowhere"), ["other"]));
    }
}
