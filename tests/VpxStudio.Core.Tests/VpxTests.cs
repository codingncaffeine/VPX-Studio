using System.Formats.Tar;
using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using VpxStudio.Core.Vpx;

namespace VpxStudio.Core.Tests;

public sealed class VpxTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("vpxstudio-test-").FullName;

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    /// <summary>A release page with one file per release for each system, in the form the real one answers in.</summary>
    private static JsonElement Releases(params (string Tag, string Name, bool Prerelease)[] releases)
    {
        var json = new StringBuilder("[");
        foreach (var (tag, name, prerelease) in releases)
        {
            var version = tag.TrimStart('v');
            json.Append(json.Length > 1 ? "," : "").Append($$"""
                { "tag_name": "{{tag}}", "name": "{{name}}", "prerelease": {{(prerelease ? "true" : "false")}}, "draft": false, "assets": [
                  { "name": "VPinballX-Legacy_GL-{{version}}-windows-x64-Release.zip", "size": 1, "browser_download_url": "https://files.example/{{tag}}/legacy.zip" },
                  { "name": "VPinballX-{{version}}-windows-x64-Release.zip", "size": 118, "digest": "sha256:ABCD", "browser_download_url": "https://files.example/{{tag}}/windows.zip" },
                  { "name": "VPinballX-{{version}}-macos-arm64-Release.dmg", "size": 1, "browser_download_url": "https://files.example/{{tag}}/mac.dmg" },
                  { "name": "VPinballX-{{version}}-linux-x64-Release.tar.gz", "size": 101, "digest": "sha256:0123ef", "browser_download_url": "https://files.example/{{tag}}/linux.tar.gz" } ] }
                """);
        }

        return JsonDocument.Parse(json.Append(']').ToString()).RootElement;
    }

    [Fact]
    public void VersionsAreReadFromTagsAndOrderedByNumberThenRevision()
    {
        var older = VpxVersion.FromTag("v10.9.0-7328-01908a0fb")!;
        var newer = VpxVersion.FromTag("v10.9.0-7482-60138bc76")!;
        var next = VpxVersion.FromTag("10.10.0-12")!;

        Assert.Equal(new VpxVersion(new Version(10, 9, 0), 7328), older);
        Assert.Equal("10.9.0 build 7482", newer.Display);
        Assert.True(newer.CompareTo(older) > 0);
        Assert.True(next.CompareTo(newer) > 0);
        Assert.Equal(0, older.CompareTo(VpxVersion.FromTag("v10.9.0-7328-ffffffff")));
        Assert.Null(VpxVersion.FromTag("10.7.4"));
        Assert.Null(VpxVersion.FromTag(null));
    }

    [Fact]
    public void TheVersionIsReadOutOfTheProgramFileWithoutRunningIt()
    {
        // The text sits across the edge of what is read in one go.
        var program = Path.Combine(_root, "VPinballX_BGFX");
        using (var file = File.Create(program))
        {
            file.Write(new byte[(1024 * 1024) - 20]);
            file.Write(Encoding.ASCII.GetBytes("\0Starting VPX - \0v10.9.0 Beta (Rev. 7328 (01908a0fb), linux BGFX 64bits)\0"));
            file.Write(new byte[5000]);
        }

        File.WriteAllText(Path.Combine(_root, "other"), "v1.2 is not a version of this program");

        Assert.Equal(new VpxVersion(new Version(10, 9, 0), 7328), VpxVersion.FromProgram(program));
        Assert.Null(VpxVersion.FromProgram(Path.Combine(_root, "other")));
        Assert.Null(VpxVersion.FromProgram(Path.Combine(_root, "missing")));
    }

    [Fact]
    public void WhileAVersionOnlyHasCandidatesTheNewestCandidateIsOffered()
    {
        var page = Releases(
            ("v10.9.0-7477-aaaaaaa", "Visual Pinball X 10.9.0 Release Candidate 3", true),
            ("v10.9.0-7482-bbbbbbb", "Visual Pinball X 10.9.0 Release Candidate 4", true),
            ("v10.8.0-2051-ccccccc", "Visual Pinball X 10.8.0", false));

        var linux = VpxReleases.Pick(page, VpxPlatform.LinuxX64)!;
        var windows = VpxReleases.Pick(page, VpxPlatform.WindowsX64)!;

        Assert.Equal("Visual Pinball X 10.9.0 Release Candidate 4", linux.Name);
        Assert.Equal(7482, linux.Version.Revision);
        Assert.Equal(new Uri("https://files.example/v10.9.0-7482-bbbbbbb/linux.tar.gz"), linux.Download);
        Assert.Equal("0123ef", linux.Sha256);
        Assert.Equal(101, linux.Size);
        Assert.True(linux.Prerelease);
        Assert.Equal(new Uri("https://files.example/v10.9.0-7482-bbbbbbb/windows.zip"), windows.Download);
        Assert.Equal("abcd", windows.Sha256);
        Assert.Null(VpxReleases.Pick(page, VpxPlatform.Unsupported));
    }

    [Fact]
    public void OnceAVersionIsFinishedCandidatesOfTheNextOneAreNotOffered()
    {
        var page = Releases(
            ("v10.10.0-8000-ddddddd", "Visual Pinball X 10.10.0 Beta 1", true),
            ("v10.9.0-7600-eeeeeee", "Visual Pinball X 10.9.0", false),
            ("v10.9.0-7482-bbbbbbb", "Visual Pinball X 10.9.0 Release Candidate 4", true));

        Assert.Equal("Visual Pinball X 10.9.0", VpxReleases.Pick(page, VpxPlatform.LinuxX64)!.Name);
        Assert.Null(VpxReleases.Pick(Releases(("v10.8.0-2051-ccccccc", "Visual Pinball X 10.8.0", false)), VpxPlatform.LinuxX64));
    }

    /// <summary>A release archive in the shape of the real one: files at the top, a program, a link, folders.</summary>
    private static byte[] ReleaseArchive(string marker)
    {
        using var stream = new MemoryStream();
        using (var gzip = new GZipStream(stream, CompressionMode.Compress, leaveOpen: true))
        using (var tar = new TarWriter(gzip, TarEntryFormat.Pax))
        {
            void Add(string name, string content, bool executable = false)
            {
                var entry = new PaxTarEntry(TarEntryType.RegularFile, name)
                {
                    DataStream = new MemoryStream(Encoding.UTF8.GetBytes(content)),
                    Mode = executable ? UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute : UnixFileMode.UserRead | UnixFileMode.UserWrite,
                };
                tar.WriteEntry(entry);
            }

            Add("./VPinballX_BGFX", "program " + marker, executable: true);
            Add("./libthing.so.1", "library " + marker);
            tar.WriteEntry(new PaxTarEntry(TarEntryType.SymbolicLink, "./libthing.so") { LinkName = "libthing.so.1" });
            Add("./scripts/core.vbs", "script " + marker);
            Add("./assets/frontend/base/layout.yaml", "layout " + marker);
            Add("./Tables/example.vpx", "an example the release must never put over the user's");
        }

        return stream.ToArray();
    }

    private sealed class FileHost(byte[] bytes) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(bytes) });
    }

    private static VpxRelease Release(byte[] archive, int revision, string? sha256 = null) => new(
        new VpxVersion(new Version(10, 9, 0), revision),
        "Visual Pinball X 10.9.0",
        false,
        new Uri("https://files.example/release.tar.gz"),
        "VPinballX-10.9.0-linux-x64-Release.tar.gz",
        archive.Length,
        sha256 ?? Convert.ToHexStringLower(SHA256.HashData(archive)));

    private Task<string> InstallAsync(byte[] archive, string folder, int revision = 1, string? sha256 = null) =>
        VpxInstaller.InstallAsync(new HttpClient(new FileHost(archive)), Release(archive, revision, sha256), folder, Path.Combine(_root, "work"), null, Cancel);

    private IEnumerable<string> FilesUnder(string folder) =>
        Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).Select(path => Path.GetRelativePath(folder, path).Replace('\\', '/')).Order(StringComparer.Ordinal);

    [Fact]
    public async Task ANewInstallUnpacksTheReleaseAndMakesATablesFolder()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "The stand-in release is the Linux one.");
        var folder = Path.Combine(_root, "Visual Pinball");

        var program = await InstallAsync(ReleaseArchive("one"), folder);

        Assert.Equal(Path.Combine(folder, "VPinballX_BGFX"), program);
        Assert.True(VpxStudio.Core.Settings.VpxInstall.IsProgram(program), "The program is not marked as one.");
        Assert.Equal("libthing.so.1", new FileInfo(Path.Combine(folder, "libthing.so")).LinkTarget);
        Assert.Equal(
            ["Tables/example.vpx", "VPinballX_BGFX", "assets/frontend/base/layout.yaml", "libthing.so", "libthing.so.1", "scripts/core.vbs"],
            FilesUnder(folder));
        Assert.Empty(Directory.EnumerateFileSystemEntries(Path.Combine(_root, "work")));
    }

    [Fact]
    public async Task AnUpdateReplacesTheProgramsFilesKeepsTheOldOnesAsideAndLeavesTheUsersAlone()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "The stand-in release is the Linux one.");
        var folder = Path.Combine(_root, "Visual Pinball");
        await InstallAsync(ReleaseArchive("one"), folder);
        File.WriteAllText(Path.Combine(folder, "Tables", "example.vpx"), "the user's own table");
        Directory.CreateDirectory(Path.Combine(folder, "Tables", "Mine", "pinmame", "roms"));
        File.WriteAllText(Path.Combine(folder, "Tables", "Mine", "mine.vpx"), "mine");
        File.WriteAllText(Path.Combine(folder, "my notes.txt"), "notes");
        File.WriteAllText(Path.Combine(folder, "scripts", "my-own.vbs"), "a script the user added");

        var program = await InstallAsync(ReleaseArchive("two"), folder, revision: 2);

        Assert.Equal("program two", File.ReadAllText(program));
        Assert.Equal("script two", File.ReadAllText(Path.Combine(folder, "scripts", "core.vbs")));
        Assert.Equal("library two", File.ReadAllText(Path.Combine(folder, "libthing.so")));
        Assert.Equal("the user's own table", File.ReadAllText(Path.Combine(folder, "Tables", "example.vpx")));
        Assert.Equal("mine", File.ReadAllText(Path.Combine(folder, "Tables", "Mine", "mine.vpx")));
        Assert.Equal("notes", File.ReadAllText(Path.Combine(folder, "my notes.txt")));

        // The version before is whole in its own folder, the user's added script with it.
        var previous = Path.Combine(folder, VpxInstaller.PreviousFolder);
        Assert.Equal("program one", File.ReadAllText(Path.Combine(previous, "VPinballX_BGFX")));
        Assert.Equal("a script the user added", File.ReadAllText(Path.Combine(previous, "scripts", "my-own.vbs")));
        Assert.False(Directory.Exists(Path.Combine(previous, "Tables")));

        // The update after that keeps only the one before it.
        await InstallAsync(ReleaseArchive("three"), folder, revision: 3);
        Assert.Equal("program two", File.ReadAllText(Path.Combine(previous, "VPinballX_BGFX")));
        Assert.Equal("program three", File.ReadAllText(program));
    }

    [Fact]
    public async Task ADownloadThatDoesNotMatchItsChecksumIsNotInstalled()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "The stand-in release is the Linux one.");
        var folder = Path.Combine(_root, "Visual Pinball");
        await InstallAsync(ReleaseArchive("one"), folder);

        var error = await Assert.ThrowsAsync<VpxInstallException>(() => InstallAsync(ReleaseArchive("tampered"), folder, 2, new string('0', 64)));

        Assert.StartsWith("The download does not match the checksum", error.Message);
        Assert.Equal("program one", File.ReadAllText(Path.Combine(folder, "VPinballX_BGFX")));
        Assert.False(Directory.Exists(Path.Combine(folder, VpxInstaller.PreviousFolder)));
        Assert.Empty(Directory.EnumerateFileSystemEntries(Path.Combine(_root, "work")));
    }

    [Fact]
    public async Task AFolderWithOtherThingsInItIsNotInstalledInto()
    {
        var folder = Directory.CreateDirectory(Path.Combine(_root, "Documents")).FullName;
        File.WriteAllText(Path.Combine(folder, "taxes.ods"), "not ours");

        var error = await Assert.ThrowsAsync<VpxInstallException>(() => InstallAsync(ReleaseArchive("one"), folder));

        Assert.StartsWith("That folder has other things in it.", error.Message);
        Assert.Equal(["taxes.ods"], FilesUnder(folder));
        Assert.Null(VpxInstaller.WhyNotHere(Path.Combine(_root, "new folder")));
        Assert.Null(VpxInstaller.WhyNotHere(Directory.CreateDirectory(Path.Combine(_root, "empty")).FullName));
        Assert.Equal("Give the folder's full path.", VpxInstaller.WhyNotHere("relative/folder"));
        Assert.Equal("That is a file, not a folder.", VpxInstaller.WhyNotHere(Path.Combine(folder, "taxes.ods")));
    }

    [Fact]
    public async Task AnArchiveWithNoProgramForThisComputerIsRefused()
    {
        using var stream = new MemoryStream();
        using (var gzip = new GZipStream(stream, CompressionMode.Compress, leaveOpen: true))
        using (var tar = new TarWriter(gzip, TarEntryFormat.Pax))
        {
            tar.WriteEntry(new PaxTarEntry(TarEntryType.RegularFile, "./readme.txt") { DataStream = new MemoryStream(Encoding.UTF8.GetBytes("nothing to run")) });
        }

        var folder = Path.Combine(_root, "Visual Pinball");
        var error = await Assert.ThrowsAsync<VpxInstallException>(() => InstallAsync(stream.ToArray(), folder));

        Assert.Equal("The download has no Visual Pinball program for this computer in it.", error.Message);
        Assert.False(Directory.Exists(folder) && Directory.EnumerateFileSystemEntries(folder).Any());
    }
}
