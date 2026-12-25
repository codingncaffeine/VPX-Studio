using VpxStudio.Core.Firmware;
using VpxStudio.Core.Library;
using VpxStudio.Tests.Shared;

namespace VpxStudio.Core.Tests;

public sealed class ReadyCheckTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 12, 25, 18, 30, 0, TimeSpan.Zero);

    private readonly string _root = Directory.CreateTempSubdirectory("vpxstudio-test-").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private string Program => Path.Combine(_root, "install", "VPinballX_BGFX");
    private string TablePath => Path.Combine(_root, "Tables", "Sample", "Sample.vpx");
    private string Beside => Path.ChangeExtension(TablePath, ".vbs");
    private string MemoryPath => Path.Combine(Path.GetDirectoryName(TablePath)!, "pinmame", "nvram", StandInMachine.Rom + ".nv");

    private void Put(string script, params string[] roms)
    {
        TableFile.Write(TablePath, script);
        var folder = Path.Combine(Path.GetDirectoryName(TablePath)!, "pinmame", "roms");
        Directory.CreateDirectory(folder);
        foreach (var rom in roms)
        {
            File.WriteAllBytes(Path.Combine(folder, rom + ".zip"), []);
        }
    }

    private void PutMemory(Action<byte[]>? change = null)
    {
        StandInMachine.WriteMaps(Program);
        var memory = StandInMachine.Memory();
        change?.Invoke(memory);
        Directory.CreateDirectory(Path.GetDirectoryName(MemoryPath)!);
        File.WriteAllBytes(MemoryPath, memory);
    }

    private RomCatalog Roms()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(RomCatalog.PathFor(Program))!);
        File.WriteAllText(RomCatalog.PathFor(Program), """
            { "drivers": [
              { "id": "smpl_100", "description": "Sample (1.00)", "manufacturer": "Eastwick", "root_driver": "smpl_200" },
              { "id": "smpl_200", "description": "Sample (2.00)", "manufacturer": "Eastwick", "root_driver": "smpl_200" },
              { "id": "other_1", "description": "Other (1.00)", "manufacturer": "Eastwick", "root_driver": "other_1" }
            ] }
            """);
        return RomCatalog.Load(Program);
    }

    private LocalTable Table() => Assert.Single(TableScanner.Scan(Path.Combine(_root, "Tables")));

    private ReadyReport Look() => ReadyCheck.Look(Program, Table(), Roms());

    [Fact]
    public void ATableWithItsRomAndSensibleSettingsIsReady()
    {
        Put(StandInMachine.Script(), StandInMachine.Rom);
        Assert.Empty(Look().Issues);

        PutMemory();
        Assert.Empty(Look().Issues);
    }

    [Theory]
    [InlineData("smpl_100", "smpl_200", "smpl_200")]
    [InlineData("smpl", "smpl_100", "smpl_100")]
    [InlineData("smpl_100", "other_1", null)]
    [InlineData("smpl", "other_1", null)]
    [InlineData("smpl_100", null, null)]
    public void AnotherRomIsOfferedOnlyWhenItBelongsToTheSameMachine(string asked, string? there, string? offered)
    {
        Put(TableFile.ScriptFor(asked), there is null ? [] : [there]);

        var report = Look();

        Assert.Equal([ReadyIssue.Rom], report.Issues);
        Assert.Equal(offered, report.OtherRom);
    }

    [Fact]
    public void AScriptBesideTheTableMakesItUseTheOtherRom()
    {
        var script = TableFile.ScriptFor("smpl") + "' high scores of \"smpl\", caf\u00E9\r\nController.GameName = \"SMPL\"\r\n";
        Put(script, "smpl_200");
        var own = File.ReadAllBytes(TablePath);

        TableScript.UseRom(TablePath, "smpl_200", Now);

        Assert.Equal("smpl_200", Table().RequiredRom);
        Assert.Empty(Look().Issues);
        Assert.Equal(own, File.ReadAllBytes(TablePath));
        var written = File.ReadAllText(Beside, System.Text.Encoding.Latin1);
        Assert.StartsWith(script.Replace("Const cGameName = \"smpl\"", "Const cGameName = \"smpl_200\"").Replace("\"SMPL\"", "\"smpl_200\""), written);
        Assert.Contains("' Const cGameName = \"an_older_rom\"", written);
        Assert.Equal(["Sample.vbs", "Sample.vpx"], Directory.GetFiles(Path.GetDirectoryName(TablePath)!).Select(Path.GetFileName).Order());
    }

    [Fact]
    public void AScriptMadeForAnotherVersionOfTheTableIsReportedAndCanBeRemoved()
    {
        Put(TableFile.ScriptFor("smpl"), "smpl_200");
        TableScript.UseRom(TablePath, "smpl_200", Now);
        Assert.False(TableScript.IsOutdated(TablePath));

        // The table is replaced by a newer one that names its ROM properly.
        Put(TableFile.ScriptFor("smpl_200") + "' version 2\r\n", "smpl_200");
        Assert.Equal([ReadyIssue.OldScript], Look().Issues);

        TableScript.RemoveOurs(TablePath);
        Assert.False(File.Exists(Beside));
        Assert.Empty(Look().Issues);
    }

    [Fact]
    public void SomebodyElsesScriptIsCopiedBeforeItIsChangedAndNeverRemoved()
    {
        Put(TableFile.ScriptFor("smpl_100"), "smpl_200");
        var theirs = TableFile.ScriptFor("smpl") + "' corrected by hand\r\n";
        File.WriteAllText(Beside, theirs);
        Assert.Equal("smpl", Table().RequiredRom);
        TableScript.RemoveOurs(TablePath);
        Assert.False(TableScript.IsOutdated(TablePath));
        Assert.Equal(theirs, File.ReadAllText(Beside));

        TableScript.UseRom(TablePath, "smpl_200", Now);

        Assert.Equal("smpl_200", Table().RequiredRom);
        Assert.Contains("' corrected by hand", File.ReadAllText(Beside));
        Assert.Equal(theirs, File.ReadAllText(Path.Combine(Path.GetDirectoryName(TablePath)!, "before-changes", "Sample 2026-12-25 18.30.00.vbs")));
    }

    [Theory]
    [InlineData("user", "Sample.vbs")]
    [InlineData("scripts", "sample.VBS")]
    [InlineData(".", "SAMPLE.vbs")]
    public void TheScriptIsFoundWhereVisualPinballLooksForIt(string folder, string name)
    {
        Put(TableFile.ScriptFor("smpl_100"), "smpl_200");
        var path = Path.Combine(Path.GetDirectoryName(TablePath)!, folder, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, TableFile.ScriptFor("smpl_200"));

        Assert.Equal("smpl_200", Table().RequiredRom);
    }

    [Fact]
    public void ATableThatNamesNoRomIsLeftAlone()
    {
        Put("Sub Table_Init\r\nEnd Sub\r\n");

        Assert.Throws<InvalidOperationException>(() => TableScript.UseRom(TablePath, "smpl_200", Now));

        Assert.False(File.Exists(Beside));
        Assert.Empty(Look().Issues);
    }

    [Fact]
    public void AnEmulatorThatIsNotThereIsReportedInPlaceOfTheRom()
    {
        Put("Set Controller = CreateObject(\"Wozzle.Controller\")\r\nConst cGameName = \"smpl_100\"\r\n");

        Assert.Equal([ReadyIssue.Emulator], Look().Issues);
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(5, false)]
    public void AVolumeNobodyHearsIsReportedAndTurnedUp(byte volume, bool silent)
    {
        Put(StandInMachine.Script(), StandInMachine.Rom);
        PutMemory(memory => (memory[0], memory[1]) = (volume, (byte)~volume));

        var report = Look();
        Assert.Equal([ReadyIssue.Quiet], report.Issues);
        Assert.Equal(silent, report.Silent);

        var machine = MachineSettings.Load(Program, Table()).Settings!;
        machine.Save(machine.AudibleVolume(), Now);
        Assert.Equal(40, File.ReadAllBytes(MemoryPath)[0]);
        Assert.Empty(Look().Issues);
    }

    [Fact]
    public void SeveralCoinsForACreditAreReportedAndMadeOne()
    {
        Put(StandInMachine.Script(withForm: true), StandInMachine.Rom);
        PutMemory();
        MachineSetting Slot(MachineSettings settings) => settings.Settings.Single(setting => setting.Name == "Left coin slot" && setting.Options.Any(option => option.Text == "4 coins for 1 credit"));
        var machine = MachineSettings.Load(Program, Table()).Settings!;
        machine.Save(new Dictionary<string, long> { [Slot(machine).Id] = Slot(machine).Options.Single(option => option.Text == "4 coins for 1 credit").Value }, Now);

        var report = Look();
        Assert.Equal([ReadyIssue.SeveralCoins], report.Issues);
        Assert.Equal(4, report.Coins);

        machine = MachineSettings.Load(Program, Table()).Settings!;
        machine.Save(machine.OneCoinForCredit(), Now);
        Assert.Empty(Look().Issues);
        machine = MachineSettings.Load(Program, Table()).Settings!;
        Assert.Equal("1 coin for 1 credit", Slot(machine).Show(Slot(machine).Value));
    }
}
