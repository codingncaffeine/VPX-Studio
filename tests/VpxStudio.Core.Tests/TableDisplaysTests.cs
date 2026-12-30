using VpxStudio.Core.Firmware;
using VpxStudio.Core.Library;
using VpxStudio.Tests.Shared;

namespace VpxStudio.Core.Tests;

public sealed class TableDisplaysTests : IDisposable
{
    private const int TextBox = 4, Light = 7, Flasher = 20;
    private readonly string _folder = Directory.CreateTempSubdirectory("vpxstudio-test-").FullName;

    private string TablePath => Path.Combine(_folder, "Sample.vpx");
    private string TableSettings => Path.ChangeExtension(TablePath, ".ini");
    private string Settings => Path.Combine(_folder, "VPinballX.ini");
    private LocalTable Table => new(TablePath, [], false, false) { RequiredRom = "sample", Emulator = "VPinMAME" };

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private void Write(string script, params byte[][] parts) => File.WriteAllBytes(TablePath, TableFile.WithParts(script, parts));

    [Fact]
    public void TheDisplayATableDrawsIsFoundInItsParts()
    {
        Write("",
            TableFile.Part(TextBox, "DesktopDMD", ("IDMD", 1)),
            TableFile.Part(TextBox, "ScoreText", ("TEXT", "dmd")),
            TableFile.Part(TextBox, "Hint", ("TEXT", "Press start"), ("IDMD", 0)),
            TableFile.Part(Flasher, "Screen", ("RDMD", 1)),
            TableFile.Part(Flasher, "Glow", ("RDMD", 0)),
            // A menu that is drawn like a display, and a screen that is a part of the playfield.
            TableFile.Part(Flasher, "OptionDMDFlasher", ("IDMD", 1)),
            TableFile.Part(Flasher, "Movie", ("RDMD", 2)),
            TableFile.Part(Flasher, "VR_DMD", ("RDMD", 2)));
        Assert.Equal(["DesktopDMD", "ScoreText", "Screen", "VR_DMD"], TableDisplays.OwnOf(TablePath));
    }

    [Fact]
    public void DigitsMadeOfLightsAreFoundOnlyOnTheBackdrop()
    {
        var parts = Enumerable.Range(0, 7).SelectMany(index => new[]
        {
            TableFile.Part(Light, $"a{index}", ("BGLS", 1)), TableFile.Part(Light, $"p{index}", ("BGLS", 0)),
        });
        Write("Dim Digits(2)\r\nDigits(0) = Array(a0, a1, a2, a3, a4, a5, a6)\r\nDigits(1)=Array(p0,p1,p2,p3,p4,p5,p6)\r\n' Digits(2)=Array(a0)\r\n", [.. parts]);
        Assert.Equal(["a0", "a1", "a2", "a3", "a4", "a5", "a6"], TableDisplays.OwnOf(TablePath));
    }

    [Fact]
    public void AFileThatIsNoTableHasNoDisplay()
    {
        Assert.Empty(TableDisplays.OwnOf(TablePath));
        File.WriteAllText(TablePath, "not a table");
        Assert.Empty(TableDisplays.OwnOf(TablePath));
    }

    [Fact]
    public void AChoiceIsKeptBesideTheTableAndCanBeTakenBack()
    {
        Write("", TableFile.Part(TextBox, "DesktopDMD", ("IDMD", 1)));
        File.WriteAllText(Settings, "[ScoreView]\nScoreViewOutput = 2\n");
        const string before = "[Player]\nSoundVolume = 80\n";
        File.WriteAllText(TableSettings, before);
        var read = TableDisplays.Read(Table, Settings);
        Assert.True(read.HasPanel);
        Assert.Equal(ScoreDisplay.Both, read.Shown);

        TableDisplays.Save(Table, ScoreDisplay.Table);
        Assert.Equal("0", TableSetting("ScoreView", "ScoreViewOutput"));
        Assert.Equal(ScoreDisplay.Table, TableDisplays.Read(Table, Settings).Shown);

        TableDisplays.Save(Table, ScoreDisplay.Panel);
        Assert.Null(TableSetting("ScoreView", "ScoreViewOutput"));
        Assert.True(TableDisplays.HidesTableDisplay(Table));
        Assert.Equal(ScoreDisplay.Panel, TableDisplays.Read(Table, Settings).Shown);

        TableDisplays.Save(Table, ScoreDisplay.Both);
        Assert.Equal(ScoreDisplay.Both, TableDisplays.Read(Table, Settings).Shown);
        Assert.StartsWith(before, File.ReadAllText(TableSettings));
        Assert.Equal("80", TableSetting("Player", "SoundVolume"));
    }

    [Fact]
    public void APanelSetUpForOneTableStaysAsItIs()
    {
        File.WriteAllText(TableSettings, "[ScoreView]\nScoreViewOutput = 1\n");
        Assert.True(TableDisplays.Read(Table, null).HasPanel);
        TableDisplays.Save(Table, ScoreDisplay.Panel);
        Assert.Equal("1", TableSetting("ScoreView", "ScoreViewOutput"));
    }

    [Fact]
    public void WithoutThePanelThereIsNothingToTurnOff()
    {
        Assert.False(TableDisplays.Read(Table, null).HasPanel);
        File.WriteAllText(Settings, "[ScoreView]\nScoreViewOutput = 0\n");
        Assert.False(TableDisplays.Read(Table, Settings).HasPanel);
    }

    [Fact]
    public void ATableWithAnOldCameraFileIsLeftAlone()
    {
        File.WriteAllText(Path.ChangeExtension(TablePath, ".pov"), "");
        Assert.Throws<InvalidOperationException>(() => TableDisplays.Save(Table, ScoreDisplay.Table));
        TableDisplays.Save(Table, ScoreDisplay.Both);
        Assert.False(File.Exists(TableSettings));
    }

    [Fact]
    public void TheScriptNamesEveryPart() =>
        Assert.Equal("Sub VpxStudioHide()\n  Dim part\n  On Error Resume Next\n  a0.Visible = False\n  Set part = [My DMD]\n  part.Visible = False\nEnd Sub\n", TableDisplays.ScriptFor(["a0", "My DMD"]));

    private string? TableSetting(string section, string key) => VpxStudio.Core.Settings.VpxInstall.ReadSettingIn(TableSettings, section, key);
}
