using VpxStudio.Core.Library;

namespace VpxStudio.Core.Tests;

public sealed class DisplayColorsTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("vpxstudio-colors-").FullName;

    private LocalTable Table => new(Path.Combine(_root, "Sample.vpx"), [], false, false) { RequiredRom = "smpl_l1", Emulator = "VPinMAME" };

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private void Put(string name)
    {
        var path = Path.Combine(_root, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, name);
    }

    private string[] Files() => Directory.GetFiles(_root, "*", SearchOption.AllDirectories).Select(file => Path.GetRelativePath(_root, file).Replace('\\', '/')).Order(StringComparer.Ordinal).ToArray();

    [Theory]
    [InlineData("serum/smpl_l1/smpl_l1.cROMc", true)]
    [InlineData("serum/SMPL_L1/Smpl_l1.cromc", true)]
    [InlineData("serum/pinmame/smpl_l1/smpl_l1.cROMc", true)]
    [InlineData("vni/smpl_l1/smpl_l1.pal", true)]
    [InlineData("vni/smpl_l1/pin2dmd.pal", true)]
    [InlineData("pinmame/altcolor/smpl_l1/smpl_l1.cROMc", true)]
    [InlineData("pinmame/altcolor/smpl_l1/pin2dmd.pal", true)]
    [InlineData("serum/smpl_l1/smpl_l1.cRZ", false)]
    public void ColorsAreFoundWhereVisualPinballLooks(string file, bool canLoad)
    {
        Put(file);
        var colors = DisplayColors.Find(Table)!;
        Assert.Equal((canLoad, canLoad), (colors.IsOn, colors.CanLoad));
        colors.Turn(!colors.IsOn);
        Assert.Equal((false, canLoad), (DisplayColors.Find(Table)!.IsOn, DisplayColors.Find(Table)!.CanLoad));
        DisplayColors.Find(Table)!.Turn(true);
        Assert.Equal([file], Files());
    }

    [Theory]
    [InlineData("serum/smpl_l2/smpl_l2.cROMc")]
    [InlineData("serum/smpl_l1/smpl_l2.cROMc")]
    [InlineData("vni/smpl_l1/smpl_l1.vni")]
    [InlineData("vni/smpl_l1/smpl_l1.cROMc")]
    public void WhatVisualPinballWouldNotTakeIsNotColors(string file)
    {
        Put(file);
        Assert.Null(DisplayColors.Find(Table));
    }

    [Fact]
    public void AllOfThemGoOffTogetherAndNothingIsLost()
    {
        Put("serum/smpl_l1/smpl_l1.cROMc");
        Put("vni/smpl_l1/smpl_l1.pal");
        Put("vni/smpl_l1/smpl_l1.vni");
        DisplayColors.Find(Table)!.Turn(false);
        Assert.Equal(["serum/smpl_l1 (off)/smpl_l1.cROMc", "vni/smpl_l1 (off)/smpl_l1.pal", "vni/smpl_l1 (off)/smpl_l1.vni"], Files());

        // New ones that are installed meanwhile are on. Turning them off keeps both.
        Put("serum/smpl_l1/smpl_l1.cROMc");
        Assert.True(DisplayColors.Find(Table)!.IsOn);
        DisplayColors.Find(Table)!.Turn(false);
        DisplayColors.Find(Table)!.Turn(true);
        Assert.Equal(["serum/smpl_l1 (off) (older 1)/smpl_l1.cROMc", "serum/smpl_l1/smpl_l1.cROMc", "vni/smpl_l1/smpl_l1.pal", "vni/smpl_l1/smpl_l1.vni"], Files());
        Assert.Null(DisplayColors.Find(Table with { RequiredRom = null }));
    }
}
