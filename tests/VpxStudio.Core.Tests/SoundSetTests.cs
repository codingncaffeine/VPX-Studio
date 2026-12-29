using System.IO.Compression;
using VpxStudio.Core.Install;
using VpxStudio.Core.Library;
using VpxStudio.Tests.Shared;

namespace VpxStudio.Core.Tests;

public sealed class SoundSetTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("vpxstudio-sounds-").FullName;

    private LocalTable Table => new(Path.Combine(_root, "Sample.vpx"), [], false, false) { RequiredRom = "smpl_l1", Emulator = "VPinMAME", HardwareScript = "wpc.vbs" };
    private string Place => Path.Combine(_root, "altsound");

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private void Put(string name, string text = "x")
    {
        var path = Path.Combine(_root, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }

    [Fact]
    public void ASetIsTurnedOffAndOnWithoutLosingAnything()
    {
        Assert.Null(SoundSet.Find(Table));
        Directory.CreateDirectory(Path.Combine(Place, "smpl_l1"));
        Assert.Null(SoundSet.Find(Table));
        Put("altsound/SMPL_L1x/altsound.csv");
        Put("altsound/smpl_l1/altsound.csv", "first");
        var set = SoundSet.Find(Table)!;
        Assert.True(set.IsOn);

        set = set.Turn(false);
        Assert.Equal(set, SoundSet.Find(Table));
        Assert.False(Directory.Exists(Path.Combine(Place, "smpl_l1")));

        // Another one was installed meanwhile. Turning that off keeps both.
        Put("altsound/smpl_l1/altsound.csv", "second");
        Assert.True(SoundSet.Find(Table)!.IsOn);
        set = SoundSet.Find(Table)!.Turn(false);
        Assert.Equal("second", File.ReadAllText(Path.Combine(set.Folder, "altsound.csv")));
        Assert.Equal("first", File.ReadAllText(Path.Combine(Place, "smpl_l1 (off) (older 1)", "altsound.csv")));
        Assert.Equal("second", File.ReadAllText(Path.Combine(set.Turn(true).Folder, "altsound.csv")));
        Assert.Null(SoundSet.Find(Table with { Emulator = "VPMU.Controller" }));
    }

    [Fact]
    public void ASetThatIsMuffledPlaysAtItsOwnLoudness()
    {
        Put("altsound/smpl_l1/altsound.csv");
        Put("altsound/smpl_l1/altsound.ini", "; rom_volume_ctrl : words\r\n[system]\r\nrom_volume_ctrl = 1\r\ncmd_skip_count = 0\r\n");
        var set = SoundSet.Find(Table)!;
        Assert.True(set.IsMuffled("wpc.vbs"));
        Assert.False(set.IsMuffled("sega.vbs"));
        Assert.False(set.IsMuffled(null));
        Assert.Contains(ReadyIssue.SoftSoundSet, ReadyCheck.Look(null, Table, RomCatalog.Empty).Issues);
        set.PlayAtFull();
        Assert.False(set.IsMuffled("wpc.vbs"));
        Assert.Equal("; rom_volume_ctrl : words\r\n[system]\r\nrom_volume_ctrl = 0\r\ncmd_skip_count = 0\r\n", File.ReadAllText(Path.Combine(set.Folder, "altsound.ini")));

        // Before the first start there is no such file yet.
        File.Delete(Path.Combine(set.Folder, "altsound.ini"));
        Assert.True(set.IsMuffled("wpc.vbs"));
        set.PlayAtFull();
        Assert.False(set.IsMuffled("wpc.vbs"));
        Assert.DoesNotContain(ReadyIssue.SoftSoundSet, ReadyCheck.Look(null, Table, RomCatalog.Empty).Issues);
    }

    [Theory]
    [InlineData("wpc.vbs", true)]
    [InlineData("sega.vbs", false)]
    public async Task ANewSetIsSetUpForTheMachineItIsFor(string hardware, bool isSetUp)
    {
        TableFile.Write(Table.TablePath, TableFile.ScriptFor("smpl_l1").Replace("de.vbs", hardware, StringComparison.Ordinal));
        var zip = Path.Combine(_root, "set.zip");
        using (var archive = ZipFile.Open(zip, ZipArchiveMode.Create))
        {
            foreach (var name in new[] { "any/altsound.csv", "any/a.ogg" })
            {
                using var into = new StreamWriter(archive.CreateEntry(name).Open());
                into.Write("x");
            }
        }

        await Installer.InstallAsync(zip, InstallKind.Sounds, new InstallTarget(_root, [], "smpl_l1"), TestContext.Current.CancellationToken);
        Assert.Equal(isSetUp, File.Exists(Path.Combine(Place, "smpl_l1", "altsound.ini")));
    }

    [Fact]
    public void TheVolumeIsTheOneOfTheSoundThatPlays()
    {
        Put("Sample.ini", "[Player]\nAudioSource.PinMAME.Gain = 1.5\n");
        Assert.Equal(150, TableSound.Read(Table).Machine);
        Put("altsound/smpl_l1/altsound.csv");
        Assert.Null(TableSound.Read(Table).Machine);
        TableSound.Save(Table, new TableSound(180, null));
        Assert.Equal(180, TableSound.Read(Table).Machine);
        SoundSet.Find(Table)!.Turn(false);
        Assert.Equal(150, TableSound.Read(Table).Machine);
        Assert.Contains("AudioSource.AltSound.Gain = 1.8", File.ReadAllText(Path.Combine(_root, "Sample.ini")).Replace("Gain=", "Gain = ", StringComparison.Ordinal));
    }
}
