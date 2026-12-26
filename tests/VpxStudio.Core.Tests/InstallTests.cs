using VpxStudio.Core.Catalog;
using VpxStudio.Core.Install;
using VpxStudio.Core.Library;
using VpxStudio.Core.Settings;
using VpxStudio.Tests.Shared;

namespace VpxStudio.Core.Tests;

public sealed class InstallTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("vpxstudio-test-").FullName;

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    private string Tables => Path.Combine(_root, "Tables");

    private InstallTarget Target => new(Path.Combine(Tables, "Comet Chasers (Northwind 1987)"), ["comet_l4", "comet_l3"], "comet_l4");

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private string Download(string name, byte[] bytes)
    {
        var path = Path.Combine(_root, "work", name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, bytes);
        return path;
    }

    private IEnumerable<string> FilesUnder(string folder) =>
        Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).Select(path => Path.GetRelativePath(folder, path).Replace('\\', '/')).Order(StringComparer.Ordinal);

    [Theory]
    [InlineData("comet.vpx", null)]
    [InlineData("comet.dif", "It is a patch, not a complete table")]
    [InlineData("comet.txt", "There is no table file in it")]
    public async Task ADownloadWithoutATableInItSaysSo(string name, string? remark)
    {
        var archive = Download("comet.zip", StandInSite.Zip((name, StandInSite.Bytes("something")), ("comet.ini", StandInSite.Bytes("settings"))));

        var report = await Installer.InstallAsync(archive, InstallKind.Table, Target, Cancel);

        Assert.Equal(remark is not null, report.HasNoTable);
        Assert.StartsWith(remark ?? "", report.Remark ?? "");
        Assert.Equal(remark is null, report.Remark is null);
    }

    [Fact]
    public async Task ATableArchiveIsUnpackedIntoTheTablesFolderWithItsRomInTheRomFolder()
    {
        var archive = Download("Comet Chasers 2.0.zip", StandInSite.Zip(
            ("Comet Chasers 2.0/Comet Chasers (Northwind 1987) 2.0.vpx", StandInSite.Bytes("table")),
            ("Comet Chasers 2.0/Comet Chasers (Northwind 1987).directb2s", StandInSite.Bytes("backglass")),
            ("Comet Chasers 2.0/music/theme.ogg", StandInSite.Bytes("music")),
            ("Comet Chasers 2.0/Comet_L4.zip", StandInSite.Zip(("u6.rom", StandInSite.Bytes("chip")))),
            ("Comet Chasers 2.0/extras.zip", StandInSite.Bytes("not a rom")),
            ("Comet Chasers 2.0/.DS_Store", StandInSite.Bytes("junk")),
            ("__MACOSX/Comet Chasers 2.0/._table", StandInSite.Bytes("junk"))));

        var report = await Installer.InstallAsync(archive, InstallKind.Table, Target, Cancel);

        Assert.Equal(Target.TableFolder, report.Folder);
        Assert.Equal(
            [
                "Comet Chasers (Northwind 1987) 2.0.vpx",
                "Comet Chasers (Northwind 1987).directb2s",
                "extras.zip",
                "music/theme.ogg",
                "pinmame/roms/comet_l4.zip",
            ],
            FilesUnder(Target.TableFolder));
        Assert.Equal("table", File.ReadAllText(Path.Combine(Target.TableFolder, "Comet Chasers (Northwind 1987) 2.0.vpx")));
        Assert.Equal(5, report.Installed.Count);
        Assert.Empty(report.Kept);
    }

    [Fact]
    public async Task FilesArePlacedByWhatTheyAreWhateverFoldersTheArchiveUses()
    {
        var target = Target with { CoreScripts = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "core.vbs", "controller.vbs" } };
        var archive = Download("pack.zip", StandInSite.Zip(
            ("Pack/Tables/Comet Chasers 2.0.vpx", StandInSite.Bytes("table")),
            ("Pack/Tables/Comet Chasers 2.0.vbs", StandInSite.Bytes("the table's own script")),
            ("Pack/Tables/table notes.txt", StandInSite.Bytes("notes")),
            ("Pack/Backglass/Comet BG.directb2s", StandInSite.Bytes("backglass")),
            ("Pack/Music/Comet/theme.ogg", StandInSite.Bytes("music")),
            ("Pack/ROM/Comet_L4.zip", StandInSite.Zip(("u6.rom", StandInSite.Bytes("chip")))),
            ("Pack/ROM/readme.txt", StandInSite.Bytes("about the rom")),
            ("Pack/Scripts/core.vbs", StandInSite.Bytes("an old copy")),
            ("Pack/Scripts/comet_extras.vbs", StandInSite.Bytes("extra")),
            ("Pack/controller.vbs", StandInSite.Bytes("an old copy")),
            ("Pack/helper.vbs", StandInSite.Bytes("extra")),
            ("Pack/Comet.UltraDMD/intro.gif", StandInSite.Bytes("dmd")),
            ("Pack/PinMAME/NVRAM/comet_l4.nv", StandInSite.Bytes("nvram")),
            ("Pack/AltColor/comet_l4/comet.pal", StandInSite.Bytes("colors")),
            ("Pack/comet.cRZ", StandInSite.Bytes("colors")),
            ("Pack/Docs/rules.pdf", StandInSite.Bytes("rules"))));

        var report = await Installer.InstallAsync(archive, InstallKind.Table, target, Cancel);

        Assert.Equal(
            [
                "Comet Chasers 2.0.directb2s",
                "Comet Chasers 2.0.vbs",
                "Comet Chasers 2.0.vpx",
                "Comet.UltraDMD/intro.gif",
                "Docs/rules.pdf",
                "music/Comet/theme.ogg",
                "pinmame/altcolor/comet_l4/comet.pal",
                "pinmame/nvram/comet_l4.nv",
                "pinmame/roms/comet_l4.zip",
                "readme.txt",
                "scripts/comet_extras.vbs",
                "scripts/helper.vbs",
                "serum/comet_l4/comet.cRZ",
                "table notes.txt",
            ],
            FilesUnder(target.TableFolder));
        Assert.Equal(["core.vbs", "controller.vbs"], report.LeftOut);
        Assert.Equal("backglass", File.ReadAllText(Path.Combine(target.TableFolder, "Comet Chasers 2.0.directb2s")));
    }

    [Theory]
    [InlineData("Music.zip", "")]
    [InlineData("music files.zip", "Music/")]
    [InlineData("Extras/MUSIC.zip", "Tracks/")]
    public async Task AMusicArchiveInsideADownloadIsUnpackedIntoTheMusicFolder(string nestedName, string folderInside)
    {
        var music = StandInSite.Zip(
            (folderInside + "Comet - 0.mp3", StandInSite.Bytes("zero")),
            (folderInside + "Comet - 1.mp3", StandInSite.Bytes("one")),
            ("__MACOSX/._Comet - 0.mp3", StandInSite.Bytes("junk")));
        var archive = Download("table.zip", StandInSite.Zip(("Comet Chasers.vpx", StandInSite.Bytes("table")), (nestedName, music)));

        var report = await Installer.InstallAsync(archive, InstallKind.Table, Target, Cancel);

        Assert.Equal(["Comet Chasers.vpx", "music/Comet - 0.mp3", "music/Comet - 1.mp3"], FilesUnder(Target.TableFolder));
        Assert.Equal("one", File.ReadAllText(Path.Combine(Target.TableFolder, "music", "Comet - 1.mp3")));
        Assert.Equal(3, report.Installed.Count);
        Assert.All(report.Installed, path => Assert.True(File.Exists(path), path));
    }

    [Fact]
    public async Task AMusicArchiveThatCannotBeReadIsLeftForTheUserAndOtherArchivesAreLeftAlone()
    {
        var archive = Download("table.zip", StandInSite.Zip(
            ("Comet Chasers.vpx", StandInSite.Bytes("table")),
            ("Music.zip", StandInSite.Bytes("PK but not really an archive")),
            ("Musical Extras.zip", StandInSite.Zip(("a.txt", StandInSite.Bytes("a"))))));

        await Installer.InstallAsync(archive, InstallKind.Table, Target, Cancel);

        Assert.Equal(["Comet Chasers.vpx", "Music.zip", "Musical Extras.zip"], FilesUnder(Target.TableFolder));
    }

    private void PutTable(params string[] names)
    {
        Directory.CreateDirectory(Target.TableFolder);
        foreach (var name in names)
        {
            File.WriteAllText(Path.Combine(Target.TableFolder, name), "table");
        }
    }

    [Fact]
    public async Task ABackglassIsNamedAfterTheTableSoThatItIsFound()
    {
        PutTable("Comet Chasers 2.0 (mod).vpx");
        var file = Download("Comet BG by somebody.directb2s", StandInSite.Bytes("backglass"));

        var report = await Installer.InstallAsync(file, InstallKind.Backglass, Target, Cancel);

        Assert.Equal(["Comet Chasers 2.0 (mod).directb2s", "Comet Chasers 2.0 (mod).vpx"], FilesUnder(Target.TableFolder));
        Assert.Equal("backglass", File.ReadAllText(Path.Combine(Target.TableFolder, "Comet Chasers 2.0 (mod).directb2s")));
        Assert.Equal("The table's backglass is now \"Comet Chasers 2.0 (mod).directb2s\".", report.Remark);
    }

    [Fact]
    public async Task WithSeveralTablesOrNoneYetTheBackglassTakesTheFoldersName()
    {
        var archive = Download("backglass.zip", StandInSite.Zip(("Pack/Comet BG.directb2s", StandInSite.Bytes("backglass")), ("Pack/readme.txt", StandInSite.Bytes("notes"))));

        // No table yet: a table added later finds the backglass by the folder's name.
        await Installer.InstallAsync(archive, InstallKind.Backglass, Target, Cancel);
        Assert.Equal(["Comet Chasers (Northwind 1987).directb2s"], FilesUnder(Target.TableFolder));

        // Two tables share the one named after the folder; the one that was there is kept beside the new one.
        PutTable("Comet Chasers 1.0.vpx", "Comet Chasers 2.0.vpx");
        File.WriteAllText(Path.Combine(Target.TableFolder, "Comet Chasers (Northwind 1987).directb2s"), "the old one");
        var report = await Installer.InstallAsync(archive, InstallKind.Backglass, Target, Cancel);

        Assert.Equal(
            ["Comet Chasers (Northwind 1987) (previous).directb2s", "Comet Chasers (Northwind 1987).directb2s", "Comet Chasers 1.0.vpx", "Comet Chasers 2.0.vpx"],
            FilesUnder(Target.TableFolder));
        Assert.Equal("the old one", File.ReadAllText(Path.Combine(Target.TableFolder, "Comet Chasers (Northwind 1987) (previous).directb2s")));
        Assert.Equal("backglass", File.ReadAllText(Path.Combine(Target.TableFolder, "Comet Chasers (Northwind 1987).directb2s")));
        Assert.Equal(
            "The table's backglass is now \"Comet Chasers (Northwind 1987).directb2s\". The one before is kept as \"Comet Chasers (Northwind 1987) (previous).directb2s\".",
            report.Remark);
    }

    [Fact]
    public async Task WhenADownloadHasSeveralBackglassesTheFirstBecomesTheTablesAndTheOthersSitBesideIt()
    {
        PutTable("Comet.vpx");
        var archive = Download("backglasses.zip", StandInSite.Zip(
            ("Comet (3 screens).directb2s", StandInSite.Bytes("three")),
            ("Comet (2 screens).directb2s", StandInSite.Bytes("two")),
            ("Comet.directb2s", StandInSite.Bytes("plain"))));

        var report = await Installer.InstallAsync(archive, InstallKind.Backglass, Target, Cancel);

        Assert.Equal(["Comet (3 screens).directb2s", "Comet (3).directb2s", "Comet.directb2s", "Comet.vpx"], FilesUnder(Target.TableFolder));
        Assert.Equal("two", File.ReadAllText(Path.Combine(Target.TableFolder, "Comet.directb2s")));
        Assert.Equal("The table's backglass is now \"Comet.directb2s\". The other 2 backglasses in the download are beside it.", report.Remark);
    }

    [Fact]
    public async Task ADownloadWithNoBackglassInItIsRefused()
    {
        PutTable("Comet.vpx");
        File.WriteAllText(Path.Combine(Target.TableFolder, "Comet.directb2s"), "mine");
        var archive = Download("pictures.zip", StandInSite.Zip(("preview.png", StandInSite.Bytes("picture"))));

        var error = await Assert.ThrowsAsync<InstallException>(() => Installer.InstallAsync(archive, InstallKind.Backglass, Target, Cancel));

        Assert.Equal("The download has no backglass in it.", error.Message);
        Assert.Equal("mine", File.ReadAllText(Path.Combine(Target.TableFolder, "Comet.directb2s")));
        await Assert.ThrowsAsync<InstallException>(() => Installer.InstallAsync(Download("notes.txt", StandInSite.Bytes("x")), InstallKind.Backglass, Target, Cancel));
    }

    [Fact]
    public async Task SeveralBackglassesKeepTheirOwnNames()
    {
        var archive = Download("pack.zip", StandInSite.Zip(
            ("Comet Chasers 2.0.vpx", StandInSite.Bytes("table")),
            ("Comet (full).directb2s", StandInSite.Bytes("one")),
            ("Comet (grill).directb2s", StandInSite.Bytes("two"))));

        await Installer.InstallAsync(archive, InstallKind.Table, Target, Cancel);

        Assert.Equal(["Comet (full).directb2s", "Comet (grill).directb2s", "Comet Chasers 2.0.vpx"], FilesUnder(Target.TableFolder));
    }

    [Fact]
    public async Task AnArchiveThatTriesToWriteOutsideTheFolderOnlyGetsItsHonestFilesInstalled()
    {
        var archive = Download("table.zip", StandInSite.Zip(
            ("table.vpx", StandInSite.Bytes("table")),
            ("../../escaped.txt", StandInSite.Bytes("bad")),
            ("/etc/escaped.txt", StandInSite.Bytes("bad")),
            ("notes/../../escaped.txt", StandInSite.Bytes("bad")),
            ("C:\\escaped.txt", StandInSite.Bytes("bad"))));

        await Installer.InstallAsync(archive, InstallKind.Table, Target, Cancel);

        Assert.Equal(["table.vpx"], FilesUnder(Target.TableFolder));
        Assert.DoesNotContain(Directory.EnumerateFiles(_root, "*", SearchOption.AllDirectories), path => path.Contains("escaped", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ACompanionFolderAtTheTopOfAnArchiveIsKeptAsAFolder()
    {
        var archive = Download("music.zip", StandInSite.Zip(("music/one.ogg", StandInSite.Bytes("1")), ("music/two.ogg", StandInSite.Bytes("2"))));

        await Installer.InstallAsync(archive, InstallKind.Table, Target, Cancel);

        Assert.Equal(["music/one.ogg", "music/two.ogg"], FilesUnder(Target.TableFolder));
    }

    [Fact]
    public async Task TheUsersSettingsAndScoresAreNeverReplaced()
    {
        Directory.CreateDirectory(Path.Combine(Target.TableFolder, "user"));
        File.WriteAllText(Path.Combine(Target.TableFolder, "table.ini"), "mine");
        File.WriteAllText(Path.Combine(Target.TableFolder, "user", "VPReg.ini"), "my scores");
        File.WriteAllText(Path.Combine(Target.TableFolder, "table.vpx"), "old table");
        var archive = Download("table.zip", StandInSite.Zip(
            ("table.vpx", StandInSite.Bytes("new table")),
            ("table.ini", StandInSite.Bytes("theirs")),
            ("user/VPReg.ini", StandInSite.Bytes("their scores")),
            ("other.ini", StandInSite.Bytes("new settings"))));

        var report = await Installer.InstallAsync(archive, InstallKind.Table, Target, Cancel);

        Assert.Equal("mine", File.ReadAllText(Path.Combine(Target.TableFolder, "table.ini")));
        Assert.Equal("my scores", File.ReadAllText(Path.Combine(Target.TableFolder, "user", "VPReg.ini")));
        Assert.Equal("new table", File.ReadAllText(Path.Combine(Target.TableFolder, "table.vpx")));
        Assert.Equal("new settings", File.ReadAllText(Path.Combine(Target.TableFolder, "other.ini")));
        Assert.Equal(2, report.Kept.Count);
        Assert.Equal(2, report.Installed.Count);
    }

    [Fact]
    public async Task ATableThatIsNotAnArchiveIsCopiedAsItIs()
    {
        var file = Download("Comet Chasers (Northwind 1987) 2.0.vpx", StandInSite.Bytes("table"));

        await Installer.InstallAsync(file, InstallKind.Table, Target, Cancel);

        Assert.Equal(["Comet Chasers (Northwind 1987) 2.0.vpx"], FilesUnder(Target.TableFolder));
    }

    [Theory]
    [InlineData("comet_l3.zip", "comet_l3.zip")]
    [InlineData("COMET_L3.ZIP", "comet_l3.zip")]
    [InlineData("Comet Chasers ROM (L-4).zip", "comet_l4.zip")]
    public async Task ARomIsKeptZippedUnderItsRomName(string downloaded, string installed)
    {
        var rom = Download(downloaded, StandInSite.Zip(("u6.rom", StandInSite.Bytes("chip")), ("readme.txt", StandInSite.Bytes("notes"))));

        var report = await Installer.InstallAsync(rom, InstallKind.Rom, Target, Cancel);

        Assert.Equal(["pinmame/roms/" + installed], FilesUnder(Target.TableFolder));
        Assert.Equal(File.ReadAllBytes(rom), File.ReadAllBytes(report.Installed[0]));
    }

    [Fact]
    public async Task ARomUnderAMakersOwnFileNameIsSavedUnderTheNameTheTableAsksFor()
    {
        var target = Target with { KnownRoms = ["comet_l4", "comet_l3", "comet_p1"], ExpectedRom = "comet_l4" };
        var rom = Download("CC_V1-80.zip", StandInSite.Zip(("CC_V1-80.bin", StandInSite.Bytes("game code")), ("readme.txt", StandInSite.Bytes("notes"))));

        var report = await Installer.InstallAsync(rom, InstallKind.Rom, target, Cancel);

        Assert.Equal(["pinmame/roms/comet_l4.zip"], FilesUnder(target.TableFolder));
        Assert.Equal(File.ReadAllBytes(rom), File.ReadAllBytes(report.Installed[0]));
        Assert.Equal("It was saved as \"comet_l4.zip\", the name the table looks for.", report.Remark);

        // A download that carries another name known for the machine is that ROM, and keeps its name.
        var other = Download("Comet_P1.zip", StandInSite.Zip(("u6.rom", StandInSite.Bytes("prototype"))));
        var second = await Installer.InstallAsync(other, InstallKind.Rom, target, Cancel);
        Assert.Equal(["pinmame/roms/comet_l4.zip", "pinmame/roms/comet_p1.zip"], FilesUnder(target.TableFolder));
        Assert.Null(second.Remark);
    }

    [Fact]
    public async Task GameCodeThatComesAsABareFileIsPutInAnArchiveUnderTheRomsName()
    {
        var target = Target with { ExpectedRom = "comet_l4" };
        var code = Download("CC_V1-80.bin", StandInSite.Bytes("game code"));

        var report = await Installer.InstallAsync(code, InstallKind.Rom, target, Cancel);

        var installed = Path.Combine(target.RomFolder, "comet_l4.zip");
        Assert.Equal([installed], report.Installed);
        using (var zip = System.IO.Compression.ZipFile.OpenRead(installed))
        {
            var entry = Assert.Single(zip.Entries);
            Assert.Equal("CC_V1-80.bin", entry.Name);
            using var reader = new StreamReader(entry.Open());
            Assert.Equal("game code", reader.ReadToEnd());
        }

        Assert.Equal("It was saved as \"comet_l4.zip\", the name the table looks for.", report.Remark);

        // Without knowing which ROM it is, the file cannot be named, and nothing is written.
        var unknown = new InstallTarget(Path.Combine(Tables, "Unknown"), []);
        await Assert.ThrowsAsync<InstallException>(() => Installer.InstallAsync(code, InstallKind.Rom, unknown, Cancel));
        Assert.False(Directory.Exists(unknown.RomFolder) && Directory.EnumerateFiles(unknown.RomFolder).Any());
    }

    [Fact]
    public async Task ADownloadThatWrapsRomArchivesHasEachOneTakenOut()
    {
        var inner = StandInSite.Zip(("u6.rom", StandInSite.Bytes("chip")));
        var rom = Download("Comet Chasers ROMs.zip", StandInSite.Zip(("roms/Comet_L4.zip", inner), ("roms/comet_l3.zip", inner), ("readme.txt", StandInSite.Bytes("notes"))));

        await Installer.InstallAsync(rom, InstallKind.Rom, Target, Cancel);

        Assert.Equal(["pinmame/roms/comet_l3.zip", "pinmame/roms/comet_l4.zip"], FilesUnder(Target.TableFolder));
        Assert.Equal(inner, File.ReadAllBytes(Path.Combine(Target.RomFolder, "comet_l4.zip")));
    }

    [Fact]
    public async Task ARomDownloadThatIsNotAnArchiveIsRefused()
    {
        // A bare game code file is accepted; a file that is neither that nor an archive is not.
        var file = Download("comet_l4.txt", StandInSite.Bytes("not an archive"));

        var error = await Assert.ThrowsAsync<InstallException>(() => Installer.InstallAsync(file, InstallKind.Rom, Target, Cancel));

        Assert.Equal("The download is not a ROM archive Visual Pinball can use.", error.Message);
        Assert.False(Directory.Exists(Target.TableFolder));
    }

    [Fact]
    public async Task ADamagedArchiveIsReportedAndLeavesNothingHalfWritten()
    {
        var file = Download("table.zip", StandInSite.Bytes("PK this is not really a zip"));

        await Assert.ThrowsAsync<InstallException>(() => Installer.InstallAsync(file, InstallKind.Table, Target, Cancel));

        Assert.False(Directory.Exists(Target.TableFolder) && Directory.EnumerateFiles(Target.TableFolder, "*", SearchOption.AllDirectories).Any());
    }

    [Fact]
    public async Task AGamesFilesGoToTheFolderTheUserAlreadyHasForIt()
    {
        var catalog = await Sample.CatalogAsync();
        var matcher = new TableMatcher(catalog);
        Directory.CreateDirectory(Path.Combine(Tables, "comet"));
        File.WriteAllBytes(Path.Combine(Tables, "comet", "Comet Chasers (Northwind 1987) v1.vpx"), []);
        Directory.CreateDirectory(Path.Combine(Tables, "the sequel"));
        File.WriteAllBytes(Path.Combine(Tables, "the sequel", "Comet Chasers II The Return (Northwind 1991).vpx"), []);

        Assert.Equal(Path.Combine(Tables, "comet"), TableFolders.Resolve(Tables, catalog.Find("g-comet")!, matcher));
        Assert.Equal(Path.Combine(Tables, "the sequel"), TableFolders.Resolve(Tables, catalog.Find("g-comet2")!, matcher));
        Assert.Equal(Path.Combine(Tables, "Orchard Fever (Original 2020)"), TableFolders.Resolve(Tables, catalog.Find("g-orchard")!, matcher));
    }

    [Fact]
    public void ANewFolderIsNamedAfterTheGameWithoutCharactersAFolderCannotHold()
    {
        Assert.Equal("AB CD Live (Northwind 2013)", TableFolders.StandardName(new CatalogGame { Id = "x", Name = "AB/CD: Live?", Manufacturer = "Northwind", Year = 2013 }));
        Assert.Equal("Plain", TableFolders.StandardName(new CatalogGame { Id = "x", Name = "Plain...", Manufacturer = "", Year = 0 }));
    }

    [Fact]
    public void SettingsSurviveARestartAndABrokenFileGivesTheDefaults()
    {
        var path = Path.Combine(_root, "config", "settings.json");
        var store = SettingsStore.Load(path);
        store.Update(settings =>
        {
            settings.TablesFolder = "/somewhere/Tables";
            settings.Usernames["vpuniverse"] = "member";
        });

        var again = SettingsStore.Load(path);
        Assert.Equal("/somewhere/Tables", again.Current.TablesFolder);
        Assert.Equal("member", again.Current.Usernames["vpuniverse"]);
        Assert.DoesNotContain("secret", File.ReadAllText(path));

        File.WriteAllText(path, "{ not json");
        Assert.Null(SettingsStore.Load(path).Current.TablesFolder);
    }

    [Fact]
    public void TheTablesFolderIsReadFromTheNewestVisualPinballSettings()
    {
        var older = Directory.CreateDirectory(Path.Combine(_root, "old tables")).FullName;
        var newer = Directory.CreateDirectory(Path.Combine(_root, "new tables")).FullName;
        var settings = Path.Combine(_root, "VPinballX");
        Directory.CreateDirectory(Path.Combine(settings, "10.9"));
        Directory.CreateDirectory(Path.Combine(settings, "10.10"));
        File.WriteAllText(Path.Combine(settings, "10.9", "VPinballX.ini"), $"[Frontend]\nTableFolders = {older}\n");
        File.WriteAllText(Path.Combine(settings, "10.10", "VPinballX.ini"), $"[Player]\nTableFolders = /wrong/section\n\n[Frontend]\n; TableFolders = /commented/out\nTableFolders = /gone/away;{newer}\nTheme = \n");

        Assert.Equal(newer, VpxInstall.DetectTablesFolder(settings));

        // Other settings are read from the same file: an empty value means the default, here "off".
        Assert.Null(VpxInstall.ReadSetting("Frontend", "Theme", settings));
        Assert.Equal("/wrong/section", VpxInstall.ReadSetting("player", "tablefolders", settings));
        Assert.Equal(BackglassDisplay.Off, VpxInstall.BackglassDisplay(settings));
        File.AppendAllText(Path.Combine(settings, "10.10", "VPinballX.ini"), "\n[Backglass]\n; BackglassOutput = 1\nBackglassOutput = 2\n");
        Assert.Equal(BackglassDisplay.InPlayfield, VpxInstall.BackglassDisplay(settings));
        Assert.Equal(BackglassDisplay.Off, VpxInstall.BackglassDisplay(Path.Combine(_root, "missing")));
        Assert.Null(VpxInstall.DetectTablesFolder(Path.Combine(_root, "missing")));
    }
}
