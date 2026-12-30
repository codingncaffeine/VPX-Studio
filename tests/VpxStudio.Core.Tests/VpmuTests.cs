using System.Formats.Tar;
using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using VpxStudio.Core.Library;
using VpxStudio.Core.Vpx;
using VpxStudio.Tests.Shared;

namespace VpxStudio.Core.Tests;

public sealed class VpmuTests : IDisposable
{
    /// <summary>What the project's own installer does, as far as the app relies on it.</summary>
    private const string Installer = """
        #!/bin/sh
        while [ $# -gt 0 ]; do
          case "$1" in --vpx-user) user=$2; shift ;; --vpx-app) app=$2; shift ;; --uninstall) out=1 ;; esac
          shift
        done
        if [ -n "$out" ]; then rm -rf "$user/plugins/vpmu" "$user/vpmu-setup"; exit 0; fi
        [ -d "$app" ] || { echo "VPMU setup: no such folder" >&2; exit 1; }
        [ -f "$user/refuse" ] && { echo "VPMU setup: it was refused" >&2; exit 1; }
        mkdir -p "$user/plugins/vpmu" "$user/vpmu-setup"
        printf '[configuration]\nid = "VPMU"\nversion = "1.4.3"\n' > "$user/plugins/vpmu/plugin.cfg"
        printf '\n[Plugin.VPMU]\nEnable = 1\n' >> "$user/VPinballX.ini"
        cp "$0" "$user/vpmu-setup/install.sh"
        """;

    private readonly string _root = Directory.CreateTempSubdirectory("vpxstudio-test-").FullName;

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    private string Program => Path.Combine(_root, "install", "VPinballX_BGFX");
    private string SettingsFile => Path.Combine(_root, "user", "10.9", "VPinballX.ini");
    private string Table => Path.Combine(_root, "Tables", "Sample");
    private string GameFile => Path.Combine(Table, "pinmame", "roms", "smpl_116.zip");

    public VpmuTests()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Program)!);
        Directory.CreateDirectory(Path.GetDirectoryName(SettingsFile)!);
        Directory.CreateDirectory(Table);
        File.WriteAllText(SettingsFile, "[Player]\nX = 1\n");
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private static string Release(string tag, string more = "", string digest = "\"sha256:ABCD\"") => $$"""
        { "tag_name": "{{tag}}", "draft": false, "prerelease": false{{more}}, "assets": [
          { "name": "SHA256SUMS.txt", "size": 1, "digest": "sha256:00", "browser_download_url": "https://files.example/sums" },
          { "name": "VPMU-{{tag}}-linux-aarch64.tar.gz", "size": 1, "digest": {{digest}}, "browser_download_url": "https://files.example/{{tag}}/arm" },
          { "name": "VPMU-{{tag}}-linux-x64.tar.gz", "size": 7, "digest": {{digest}}, "browser_download_url": "https://files.example/{{tag}}/linux" },
          { "name": "VPMU-{{tag}}-windows-x64-setup.exe", "size": 9, "digest": {{digest}}, "browser_download_url": "https://files.example/{{tag}}/windows" } ] }
        """;

    private static VpmuRelease? Pick(VpxPlatform platform, params string[] releases)
    {
        using var page = JsonDocument.Parse($"[{string.Join(',', releases)}]");
        return Vpmu.Pick(page.RootElement, platform);
    }

    private static string Zip(string file, params string[] names)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        using var zip = ZipFile.Open(file, ZipArchiveMode.Create);
        foreach (var name in names)
        {
            zip.CreateEntry(name);
        }

        return file;
    }

    [Fact]
    public void TheNewestVersionWithAFileForThisComputerIsPicked()
    {
        // The page also has parts of the emulator under tags of their own, which are no versions of it.
        string[] page = [Release("python-2.7.18-linux-2"), Release("v1.4.2"), Release("v1.10.0"), Release("v2.0.0", digest: "null"), Release("v3.0.0").Replace("\"prerelease\": false", "\"prerelease\": true")];

        Assert.Equal(new VpmuRelease(new Version(1, 10, 0), new Uri("https://files.example/v1.10.0/linux"), "VPMU-v1.10.0-linux-x64.tar.gz", 7, "abcd"), Pick(VpxPlatform.LinuxX64, page));
        Assert.Equal("VPMU-v1.10.0-windows-x64-setup.exe", Pick(VpxPlatform.WindowsX64, page)!.FileName);
        Assert.Null(Pick(VpxPlatform.Unsupported, page));
        Assert.Null(Pick(VpxPlatform.LinuxX64));
        Assert.NotNull(Vpmu.CardImagesOf("Stern"));
        Assert.Null(Vpmu.CardImagesOf("Eastwick"));
    }

    [Fact]
    public void ItCountsAsInstalledOnlyWhenItIsThereAndSwitchedOn()
    {
        Assert.Null(Vpmu.Installed(Program, SettingsFile));
        var plugin = Path.Combine(Path.GetDirectoryName(SettingsFile)!, "plugins", "vpmu", "plugin.cfg");
        Directory.CreateDirectory(Path.GetDirectoryName(plugin)!);
        File.WriteAllText(plugin, "[configuration]\nid = \"VPMU\"\nversion = \"1.4.3\"\n");
        Assert.Null(Vpmu.Installed(Program, SettingsFile));

        File.AppendAllText(SettingsFile, "\n[Plugin.VPMU]\nEnable = 1\n");
        Assert.Equal(new Version(1, 4, 3), Vpmu.Installed(Program, SettingsFile));

        // Visual Pinball loads the one beside its program before that one.
        var beside = Path.Combine(Path.GetDirectoryName(Program)!, "plugins", "vpmu", "plugin.cfg");
        Directory.CreateDirectory(Path.GetDirectoryName(beside)!);
        File.WriteAllText(beside, "[configuration]\nversion = \"1.2.0\"\n");
        Assert.Equal(new Version(1, 2, 0), Vpmu.Installed(Program, SettingsFile));
        Assert.Null(Vpmu.Installed(Program, null));
    }

    [Fact]
    public async Task ItIsInstalledAndRemovedByItsOwnInstaller()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "The installer in this test is a shell script.");
        var package = Package();
        using var http = new HttpClient(new Answer(package));
        var release = new VpmuRelease(new Version(1, 4, 3), new Uri("https://files.example/vpmu"), "VPMU-v1.4.3-linux-x64.tar.gz", package.Length, Convert.ToHexStringLower(SHA256.HashData(package)));
        var work = Path.Combine(_root, "work");

        var wrong = await Assert.ThrowsAsync<VpxInstallException>(() => Vpmu.InstallAsync(http, release with { Sha256 = "00" }, Program, SettingsFile, work, cancel: Cancel));
        Assert.Equal("The download does not match the checksum VPMU published for it, so it was not installed. Try again.", wrong.Message);
        Assert.Null(Vpmu.Installed(Program, SettingsFile));

        var refusal = Path.Combine(Path.GetDirectoryName(SettingsFile)!, "refuse");
        File.WriteAllText(refusal, "");
        var refused = await Assert.ThrowsAsync<VpxInstallException>(() => Vpmu.InstallAsync(http, release, Program, SettingsFile, work, cancel: Cancel));
        Assert.Equal("VPMU's installer did not finish. it was refused", refused.Message);
        File.Delete(refusal);

        await Vpmu.InstallAsync(http, release, Program, SettingsFile, work, cancel: Cancel);
        Assert.Equal(new Version(1, 4, 3), Vpmu.Installed(Program, SettingsFile));
        Assert.Empty(Directory.GetFileSystemEntries(work));

        await Vpmu.RemoveAsync(SettingsFile, Cancel);
        Assert.Null(Vpmu.Installed(Program, SettingsFile));
        await Assert.ThrowsAsync<VpxInstallException>(() => Vpmu.RemoveAsync(SettingsFile, Cancel));
    }

    [Fact]
    public void AnUpdateForAUsbStickIsToldFromACardImage()
    {
        Assert.True(Vpmu.IsUpdatePackage(Path.Combine(_root, "sample-1_16_0.spk.zip")));
        Assert.True(Vpmu.IsUpdatePackage(Path.Combine(_root, "sample-1_16_0.spk.002.000")));
        Assert.True(Vpmu.IsUpdatePackage(Zip(Path.Combine(_root, "renamed.zip"), "sample-1_16_0.spk.002.000", "sample-1_16_0.spk.002.001")));
        Assert.False(Vpmu.IsUpdatePackage(Zip(Path.Combine(_root, "card.zip"), "sample-1_16_0.Release.8G.sdcard.raw")));
        Assert.False(Vpmu.IsUpdatePackage(Path.Combine(_root, "missing.zip")));
        File.WriteAllText(Path.Combine(_root, "broken.zip"), "no archive");
        Assert.False(Vpmu.IsUpdatePackage(Path.Combine(_root, "broken.zip")));
    }

    [Fact]
    public void ACardImageIsKnownWhateverItIsCalled()
    {
        Assert.True(Vpmu.IsCardImage(Zip(Path.Combine(_root, "smpl_116.zip"), "sample-1_16_0.Release.8G.sdcard.raw")));
        Assert.True(Vpmu.IsCardImage(Zip(Path.Combine(_root, "with a note.zip"), "readme.txt", "sample.img")));
        File.WriteAllText(Path.Combine(_root, "sample-1_16_0.Release.8G.sdcard.raw"), "a card");
        Assert.True(Vpmu.IsCardImage(Path.Combine(_root, "sample-1_16_0.Release.8G.sdcard.raw")));

        // A game file has the machine's own files in it, and one of those may well end the same way.
        Assert.False(Vpmu.IsCardImage(Zip(Path.Combine(_root, "game.zip"), "game", "conagent", "root/lib/a.so", "root/lib/b.so", "root/boot.raw")));
        Assert.False(Vpmu.IsCardImage(Zip(Path.Combine(_root, "update.zip"), "sample-1_16_0.spk.002.000")));
        Assert.False(Vpmu.IsCardImage(Path.Combine(_root, "missing.zip")));
        File.WriteAllText(Path.Combine(_root, "broken.zip"), "no archive");
        Assert.False(Vpmu.IsCardImage(Path.Combine(_root, "broken.zip")));
    }

    [Fact]
    public async Task ACardImageUnderTheGameFilesNameIsReplacedByTheGameFileMadeFromIt()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "The builder in this test is a shell script.");
        var aside = new List<string>();
        Zip(GameFile, "sample-1_16_0.Release.8G.sdcard.raw");
        Builder("smpl_116");

        await Vpmu.MakeGameAsync(SettingsFile, GameFile, "smpl_116", Table, file =>
        {
            // The game file is made before the image goes.
            aside.Add(file);
            Assert.True(Vpmu.IsCardImage(file));
            File.Delete(file);
            return Task.FromResult(true);
        }, Cancel);

        Assert.Equal([GameFile], aside);
        Assert.Equal("made from " + GameFile, File.ReadAllText(GameFile).Trim());
        Assert.Equal([Path.GetDirectoryName(GameFile)!], Directory.GetFileSystemEntries(Path.Combine(Table, "pinmame")));
    }

    [Fact]
    public async Task AGameFileIsMadeFromTheCardImageAndPutInTheTablesFolder()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "The builder in this test is a shell script.");
        var aside = new List<string>();
        Task<bool> SetAside(string file)
        {
            aside.Add(file);
            File.Delete(file);
            return Task.FromResult(true);
        }

        var image = Zip(Path.Combine(_root, "card.sdcard.raw.zip"), "card.sdcard.raw");
        async Task<string> Fails(string software) =>
            (await Assert.ThrowsAsync<VpxInstallException>(() => Vpmu.MakeGameAsync(SettingsFile, software, "smpl_116", Table, SetAside, Cancel))).Message;

        Assert.Equal("VPMU's own program was not found. Install VPMU again from the settings.", await Fails(image));
        Zip(GameFile, "sample-1_16_0.spk.002.000");
        Assert.StartsWith("That file is the update for a USB stick.", await Fails(GameFile), StringComparison.Ordinal);

        // Another model's image gives another file, and what is in the folder stays.
        Builder("smpl_116h");
        Assert.Equal("That software is for smpl_116h, but this table needs smpl_116. Choose the image for the same model and version.", await Fails(image));
        Builder(null);
        Assert.Equal("No game file could be made from that. This is not an SD-card image.", await Fails(image));
        Assert.Empty(aside);
        Assert.True(Vpmu.IsUpdatePackage(GameFile));

        Builder("smpl_116");
        await Vpmu.MakeGameAsync(SettingsFile, image, "smpl_116", Table, SetAside, Cancel);
        Assert.Equal([GameFile], aside);
        Assert.Equal("made from " + image, File.ReadAllText(GameFile).Trim());
        Assert.Equal([Path.GetDirectoryName(GameFile)!], Directory.GetFileSystemEntries(Path.Combine(Table, "pinmame")));
    }

    [Fact]
    public void AMakersUpdateIsKnownByItsVersion()
    {
        Assert.True(Vpmu.UpdateFor("evildead_261030")!.Is("/downloads/2026.10.30.ed"));
        Assert.True(Vpmu.UpdateFor("evildead_261030")!.Is("2026.10.30(1).ed"));
        Assert.True(Vpmu.UpdateFor("scooby_260930")!.Is("v2026.09.30.14.scooby"));
        Assert.True(Vpmu.UpdateFor("tcm_121")!.Is("tcm-1_21.pkg"));
        Assert.False(Vpmu.UpdateFor("evildead_261030")!.Is("2026.07.15.ed"));
        Assert.False(Vpmu.UpdateFor("looney_261016")!.Is("2026.11.24.looney"));
        Assert.True(Vpmu.UpdateFor("looney_261016")!.FetchesPlayer);
        Assert.Equal(!OperatingSystem.IsLinux(), Vpmu.UpdateFor("tcm_121")!.FetchesPlayer);
        Assert.Null(Vpmu.UpdateFor("smpl_116"));
        Assert.Null(Vpmu.UpdateFor("halloween_119"));
        Assert.True(Vpmu.IsLocked("halloween_119"));
        Assert.False(Vpmu.IsLocked("evildead_261030"));

        Assert.True(Vpmu.IsMakerUpdateName("2026.07.15.ed"));
        Assert.True(Vpmu.IsMakerUpdateName("2026.11.24.looney"));
        Assert.False(Vpmu.IsMakerUpdateName("code_H78.pkg"));
        Assert.False(Vpmu.IsMakerUpdateName("notes.ed"));
    }

    [Fact]
    public async Task AnUpdateInTheTablesFolderIsFoundAndMadeIntoTheGameFile()
    {
        ReadyReport Look() => ReadyCheck.Look(null, Assert.Single(TableScanner.Scan(Path.Combine(_root, "Tables"))), RomCatalog.Empty, vpmu: new Version(1, 4, 6));
        TableFile.Write(Path.Combine(Table, "Sample.vpx"), "Const cGameName = \"evildead_261030\"\r\nSet Controller = CreateObject(\"VPMU.Controller\")\r\n");
        var roms = Directory.CreateDirectory(Path.GetDirectoryName(GameFile)!).FullName;
        File.WriteAllText(Path.Combine(roms, "2026.07.15.ed"), "another version");
        Assert.Contains(ReadyIssue.GameFile, Look().Issues);
        Assert.Null(Look().UpdateFile);

        var update = Path.Combine(roms, "2026.10.30.ed");
        File.WriteAllText(update, "the update");
        Assert.Equal(update, Look().UpdateFile);

        Assert.False(OperatingSystem.IsLinux() && Vpmu.LacksSandbox("smpl_116", path: _root));
        Assert.Equal(OperatingSystem.IsLinux(), Vpmu.LacksSandbox("evildead_261030", path: _root));
        File.WriteAllText(Path.Combine(_root, "bwrap"), "");
        Assert.False(Vpmu.LacksSandbox("evildead_261030", path: _root));

        Assert.SkipUnless(OperatingSystem.IsLinux(), "The builder in this test is a shell script.");
        Builder("evildead_261030");
        var wrong = await Assert.ThrowsAsync<VpxInstallException>(() => Vpmu.MakeGameAsync(SettingsFile, Path.Combine(roms, "2026.07.15.ed"), "evildead_261030", Table, _ => Task.FromResult(true), Cancel));
        Assert.Equal("This table needs the maker's update 2026.10.30.ed, and that file is another one.", wrong.Message);
        await Vpmu.MakeGameAsync(SettingsFile, update, "evildead_261030", Table, _ => Task.FromResult(true), Cancel);
        Assert.DoesNotContain(ReadyIssue.GameFile, Look().Issues);
        Assert.Null(Look().UpdateFile);
    }

    [Fact]
    public void ATableForItSaysWhatIsMissing()
    {
        ReadyReport Look(Version? vpmu) => ReadyCheck.Look(null, Assert.Single(TableScanner.Scan(Path.Combine(_root, "Tables"))), RomCatalog.Empty, vpmu: vpmu);
        TableFile.Write(Path.Combine(Table, "Sample.vpx"), "Const cGameName = \"smpl_116\"\r\nSet Controller = CreateObject(\"VPMU.Controller\")\r\n");

        Assert.Equal([ReadyIssue.Emulator, ReadyIssue.GameFile], Look(null).Issues);
        Assert.Equal([ReadyIssue.GameFile], Look(new Version(1, 4, 3)).Issues);
        Assert.False(Look(null).IsUpdatePackage);

        Zip(GameFile, "sample-1_16_0.spk.002.000");
        Assert.Equal([ReadyIssue.GameFile], Look(new Version(1, 4, 3)).Issues);
        Assert.True(Look(null).IsUpdatePackage);

        // The card image itself under the game file's name is no game file either, but one can be made from it.
        File.Delete(GameFile);
        Zip(GameFile, "sample-1_16_0.Release.8G.sdcard.raw");
        Assert.Equal([ReadyIssue.GameFile], Look(new Version(1, 4, 3)).Issues);
        Assert.Equal((true, false), (Look(null).IsCardImage, Look(null).IsUpdatePackage));

        File.Delete(GameFile);
        Zip(GameFile, "game", "conagent");
        Assert.Empty(Look(new Version(1, 4, 3)).Issues);
        Assert.False(Look(null).IsCardImage);
    }

    private void Builder(string? makes)
    {
        var tool = Path.Combine(Path.GetDirectoryName(SettingsFile)!, "vpmu-setup", "vpmu");
        Directory.CreateDirectory(Path.GetDirectoryName(tool)!);
        File.WriteAllText(tool, "#!/bin/sh\n" + (makes is null ? "echo 'Image: card'\necho 'Not built: This is not an SD-card image.'\nexit 1\n" : $"echo \"made from $2\" > \"$4/{makes}.zip\"\n"));
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(tool, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }

    private static byte[] Package()
    {
        using var packed = new MemoryStream();
        using (var gzip = new GZipStream(packed, CompressionLevel.Fastest, leaveOpen: true))
        using (var tar = new TarWriter(gzip))
        {
            tar.WriteEntry(new PaxTarEntry(TarEntryType.RegularFile, "VPMU-v1.4.3-linux-x64/install.sh") { DataStream = new MemoryStream(Encoding.UTF8.GetBytes(Installer.ReplaceLineEndings("\n"))) });
        }

        return packed.ToArray();
    }

    private sealed class Answer(byte[] bytes) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(bytes) });
    }
}
