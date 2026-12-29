using System.Formats.Tar;
using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using VpxStudio.Core.Updates;

namespace VpxStudio.Core.Tests;

public sealed class AppUpdateTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("vpxstudio-update-").FullName;

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;
    private static string Program => OperatingSystem.IsWindows() ? "vpxstudio.exe" : "vpxstudio";
    private string Folder => Path.Combine(_root, "app");
    private string Lists => Path.Combine(_root, "dpkg");

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private sealed class Host(byte[] body) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(body) });
    }

    private static string Put(string folder, string name, string text)
    {
        var path = Path.Combine(folder, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
        return path;
    }

    private static AppRelease Release(byte[] body, string name, string? sum = null) =>
        new(new Version(1, 2, 0, 0), new Uri("https://github.com/x"), new ReleaseFile(name, new Uri("https://github.com/x/" + name), body.Length, sum ?? Convert.ToHexStringLower(SHA256.HashData(body))));

    /// <summary>A release the way it is packed for this system.</summary>
    private (byte[] Body, string Name) Pack(params (string Name, string Text)[] files)
    {
        var from = Path.Combine(_root, "pack");
        var inner = OperatingSystem.IsWindows() ? from : Path.Combine(from, "VPXStudio-1.2.0");
        foreach (var (name, text) in files)
        {
            Put(inner, name, text);
        }

        using var packed = new MemoryStream();
        if (OperatingSystem.IsWindows())
        {
            ZipFile.CreateFromDirectory(from, packed);
            return (packed.ToArray(), "VPXStudio-1.2.0-win-x64.zip");
        }

        using (var zip = new GZipStream(packed, CompressionLevel.Fastest, leaveOpen: true))
        {
            TarFile.CreateFromDirectory(from, zip, includeBaseDirectory: false);
        }

        return (packed.ToArray(), "VPXStudio-1.2.0-linux-x64.tar.gz");
    }

    [Fact]
    public void HowACopyWasInstalledIsFoundOut()
    {
        Directory.CreateDirectory(Folder);
        Directory.CreateDirectory(Lists);
        AppInstall Find(string folder, string? image = null, string? dir = null) => AppInstall.Find(folder, image, dir, Lists);
        Assert.Equal(new AppInstall(InstallKind.Folder, Folder), Find(Folder + Path.DirectorySeparatorChar));
        Assert.Empty(Directory.GetFileSystemEntries(Folder));
        Assert.Equal(InstallKind.Development, Find(Path.Combine(_root, "src", "bin", "Debug", "net11.0")).Kind);
        Assert.Equal(InstallKind.Development, Find(Path.Combine(_root, "bin", "vpxstudio-dev")).Kind);
        Assert.Equal(InstallKind.ReadOnly, Find(Path.Combine(_root, "missing")).Kind);

        // Variables that were inherited from another AppImage say nothing about this copy.
        var image = Put(Path.Combine(_root, "images"), "Some.AppImage", "x");
        Assert.Equal(new AppInstall(InstallKind.AppImage, image), Find(Path.Combine(_root, "mount", "usr", "lib"), image, Path.Combine(_root, "mount")));
        Assert.Equal(InstallKind.Folder, Find(Folder, image, Path.Combine(_root, "mount")).Kind);
        Assert.Equal(InstallKind.Folder, Find(Folder, image, Path.Combine(_root, "ap")).Kind);
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        // The same folder belongs to Debian's tool or to another one, and only the list tells.
        Assert.Equal(InstallKind.Packaged, Find("/usr/lib/vpx-studio").Kind);
        Put(Lists, "vpx-studio-extras.list", "/usr/lib/vpx-studio/vpxstudio\n");
        Assert.Equal(InstallKind.Packaged, Find("/usr/lib/vpx-studio").Kind);
        Put(Lists, "vpx-studio:amd64.list", "/usr/lib/vpx-studio\n/usr/lib/vpx-studio/vpxstudio\n");
        Assert.Equal(InstallKind.Debian, Find("/usr/lib/vpx-studio").Kind);
    }

    [Fact]
    public void TheFileForThisCopyIsPicked()
    {
        static string Asset(string name, string digest = "sha256:00112233445566778899aabbccddeeff00112233445566778899aabbccddeeff", string at = "https://github.com/codingncaffeine/VPX-Studio/releases/download/v1.2.0/") =>
            $$"""{ "name": "{{name}}", "size": 5, "digest": "{{digest}}", "browser_download_url": "{{at}}{{name}}" }""";
        static AppRelease? Read(InstallKind kind, bool isWindows, params string[] assets)
        {
            using var json = JsonDocument.Parse($$"""{ "tag_name": "v1.2.0", "html_url": "https://github.com/x", "assets": [{{string.Join(",", assets)}}] }""");
            return AppReleases.Read(json.RootElement, kind, isWindows);
        }

        string[] all = [Asset("vpx-studio_1.2.0_amd64.deb"), Asset("VPXStudio-1.2.0-linux-x64.tar.gz"), Asset("VPXStudio-1.2.0-win-x64.zip"), Asset("VPXStudio-1.2.0-x86_64.AppImage")];
        Assert.Equal("VPXStudio-1.2.0-x86_64.AppImage", Read(InstallKind.AppImage, false, all)!.File!.Name);
        Assert.Equal("VPXStudio-1.2.0-linux-x64.tar.gz", Read(InstallKind.Folder, false, all)!.File!.Name);
        Assert.Equal("VPXStudio-1.2.0-win-x64.zip", Read(InstallKind.Folder, true, all)!.File!.Name);
        Assert.Equal("vpx-studio_1.2.0_amd64.deb", Read(InstallKind.Debian, false, all)!.File!.Name);

        // Everyone hears of a new version, also who has to get it some other way.
        Assert.Equal(("1.2.0", null), (Read(InstallKind.Packaged, false, all)!.Name, Read(InstallKind.Packaged, false, all)!.File));
        Assert.Null(Read(InstallKind.AppImage, false, Asset("VPXStudio-1.2.0-x86_64.AppImage", digest: ""))!.File);
        Assert.Null(Read(InstallKind.AppImage, false, Asset("VPXStudio-1.2.0-x86_64.AppImage", at: "https://example.com/"))!.File);
        Assert.True(AppReleases.Whole(new Version(1, 2, 0, 1)) > AppReleases.Whole(new Version(1, 2)));
        Assert.Equal(AppReleases.Whole(new Version(1, 2, 0)), AppReleases.Whole(new Version(1, 2, 0, 0)));
    }

    [Fact]
    public async Task AFolderGetsTheNewFilesAndKeepsWhatIsNotTheApps()
    {
        Put(Folder, Program, "old");
        Put(Folder, "vpxstudio.dll", "old");
        Put(Folder, "mine.txt", "mine");
        var (body, name) = Pack((Program, "new"), ("vpxstudio.dll", "new"), ("vpx-plugin/plugin.cfg", "new"));
        var install = new AppInstall(InstallKind.Folder, Folder);
        var progress = new List<double>();

        // The program is in use while it is replaced.
        using (File.OpenRead(Path.Combine(Folder, "mine.txt")))
        {
            var next = await AppUpdater.InstallAsync(new HttpClient(new Host(body)), Release(body, name), install, _root, new Collect(progress), Cancel);
            Assert.Equal(Path.Combine(Folder, Program), next.FileName);
            Assert.False(next.Environment.ContainsKey("APPIMAGE"));
        }

        Assert.Equal(["new", "new", "new", "mine"], new[] { Program, "vpxstudio.dll", "vpx-plugin/plugin.cfg", "mine.txt" }.Select(one => File.ReadAllText(Path.Combine(Folder, one))));
        Assert.Equal(1, progress[^1]);
        await AppUpdater.CleanUpAsync(install);
        Assert.False(Directory.Exists(Path.Combine(Folder, AppUpdater.WorkFolder)));
    }

    private sealed class Collect(List<double> into) : IProgress<double>
    {
        public void Report(double value) => into.Add(value);
    }

    [Fact]
    public async Task WhateverGoesWrongTheOldVersionStays()
    {
        Put(Folder, Program, "old");
        Put(Folder, "vpxstudio.dll", "old");
        var install = new AppInstall(InstallKind.Folder, Folder);
        var (body, name) = Pack((Program, "new"), ("vpxstudio.dll", "new"));
        async Task Fails(byte[] sent, AppRelease release) =>
            await Assert.ThrowsAsync<AppUpdateException>(() => AppUpdater.InstallAsync(new HttpClient(new Host(sent)), release, install, _root, null, Cancel));

        await Fails(body, Release(body, name, new string('0', 64)));
        await Fails([1, 2, 3], Release([1, 2, 3], name));
        await Fails(body, Release(body, name) with { File = null });
        Directory.Delete(Path.Combine(_root, "pack"), recursive: true);
        var (other, otherName) = Pack(("readme.txt", "nothing"));
        await Fails(other, Release(other, otherName));
        Assert.Equal(["old", "old"], new[] { Program, "vpxstudio.dll" }.Select(one => File.ReadAllText(Path.Combine(Folder, one))));
        Assert.Equal(2, Directory.GetFileSystemEntries(Folder).Length);

        // A folder stands where one of the last files goes, so the first ones are put back.
        var from = Path.Combine(_root, "next");
        foreach (var one in new[] { Program, "vpxstudio.dll", "zz" })
        {
            Put(from, one, "new");
        }

        Put(Folder, "zz/keep", "old");
        Assert.ThrowsAny<IOException>(() => AppUpdater.Swap(from, Folder, Path.Combine(_root, "aside")));
        Assert.Equal(["old", "old", "old"], new[] { Program, "vpxstudio.dll", "zz/keep" }.Select(one => File.ReadAllText(Path.Combine(Folder, one))));
    }

    [Fact]
    public async Task AnAppImageIsReplacedUnderItsOwnName()
    {
        var image = Put(Folder, "Pinball.AppImage", "old");
        byte[] body = [7, 7, 7];
        var release = Release(body, "VPXStudio-1.2.0-x86_64.AppImage");
        var install = new AppInstall(InstallKind.AppImage, image);
        await Assert.ThrowsAsync<AppUpdateException>(() => AppUpdater.InstallAsync(new HttpClient(new Host([1])), release, install, _root, null, Cancel));
        Assert.Equal("old", File.ReadAllText(image));
        var next = await AppUpdater.InstallAsync(new HttpClient(new Host(body)), release, install, _root, null, Cancel);
        Assert.Equal((image, 3L), (next.FileName, new FileInfo(image).Length));
        Assert.Equal([image], Directory.GetFileSystemEntries(Folder));
        if (!OperatingSystem.IsWindows())
        {
            Assert.True(File.GetUnixFileMode(image).HasFlag(UnixFileMode.UserExecute));
        }
    }

    [Fact]
    public void AProgramThatIsRunningCanBeReplaced()
    {
        // A copy of a small program of the system stands in for the app, under the app's name.
        var own = OperatingSystem.IsWindows() ? Path.Combine(Environment.SystemDirectory, "PING.EXE") : "/bin/sleep";
        Directory.CreateDirectory(Folder);
        var program = Path.Combine(Folder, Program);
        File.Copy(own, program);
        using var running = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(program, OperatingSystem.IsWindows() ? "-n 30 127.0.0.1" : "30") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true })!;
        try
        {
            Assert.False(running.WaitForExit(300));
            Put(Path.Combine(_root, "next"), Program, "new");
            AppUpdater.Swap(Path.Combine(_root, "next"), Folder, Path.Combine(_root, "aside"));
            Assert.Equal("new", File.ReadAllText(program));
            Assert.False(running.HasExited);
        }
        finally
        {
            running.Kill();
            running.WaitForExit();
        }
    }
}
