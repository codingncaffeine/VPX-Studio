using VpxStudio.Core.Install;
using VpxStudio.Tests.Shared;

namespace VpxStudio.Core.Tests;

public sealed class ExtrasInstallTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("vpxstudio-extras-").FullName;

    private string Table => Path.Combine(_root, "table");

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private async Task<(string[] Files, InstallReport Report)> Install(InstallKind kind, string? rom, string name, params string[] files)
    {
        var download = Path.Combine(_root, name);
        File.WriteAllBytes(download, files.Length == 0 ? StandInSite.Bytes(name) : StandInSite.Zip(files.Select(file => (file, StandInSite.Bytes(file))).ToArray()));
        var report = await Installer.InstallAsync(download, kind, new InstallTarget(Table, [], rom), TestContext.Current.CancellationToken);
        return (Directory.EnumerateFiles(Table, "*", SearchOption.AllDirectories).Select(path => Path.GetRelativePath(Table, path).Replace('\\', '/')).Order(StringComparer.Ordinal).ToArray(), report);
    }

    [Fact]
    public async Task ColorsGoUnderTheNameOfTheRom()
    {
        var (files, report) = await Install(InstallKind.Colors, "Smpl_100", "colors.zip", "Pack/some name.cROMc", "Pack/readme.txt", "Pack/pin.pal", "Pack/pin.vni", "Pack/pin.pac");

        Assert.Equal(["serum/smpl_100/smpl_100.cROMc", "vni/smpl_100/smpl_100.pal", "vni/smpl_100/smpl_100.vni"], files);
        Assert.Null(report.Remark);
    }

    [Fact]
    public async Task AFileOfColorsThatComesAloneIsNamedForTheRomToo()
    {
        var (files, report) = await Install(InstallKind.Colors, "smpl_100", "smpl_090.cRZ");

        Assert.Equal(["serum/smpl_100/smpl_100.cRZ"], files);
        Assert.Contains("may not show", report.Remark!, StringComparison.Ordinal);
    }

    [Fact]
    public async Task OfSeveralColorFilesTheOneWithTheRomsNameIsUsed()
    {
        var (files, _) = await Install(InstallKind.Colors, "smpl_100", "colors.zip", "smpl_090.cROMc", "SMPL_100.cROMc");
        Assert.Equal(["serum/smpl_100/smpl_090.cROMc", "serum/smpl_100/smpl_100.cROMc"], files);
    }

    [Theory]
    [InlineData("altsound.csv")]
    [InlineData("jingle/a.ogg")]
    public async Task ASoundSetIsFoundWhereverItIsInTheDownload(string mark)
    {
        var (files, _) = await Install(InstallKind.Sounds, "smpl_100", "sounds.zip", "notes.txt", "Pack v1/other_rom/" + mark, "Pack v1/other_rom/music/b.ogg");
        Assert.Equal(new[] { "altsound/smpl_100/" + mark, "altsound/smpl_100/music/b.ogg" }.Order(StringComparer.Ordinal), files);
    }

    [Theory]
    [InlineData("Pack/pupvideos/sampletable/", "sampletable")]
    [InlineData("sampletable/", "sampletable")]
    [InlineData("pupvideos/", "smpl_100")]
    [InlineData("", "smpl_100")]
    public async Task AVideoPackKeepsTheNameOfItsFolder(string inside, string name)
    {
        var (files, _) = await Install(InstallKind.Videos, "smpl_100", "videos.zip", inside + "screens.pup", inside + "Intro/a.mp4");
        Assert.Equal([$"pupvideos/{name}/Intro/a.mp4", $"pupvideos/{name}/screens.pup"], files);
    }

    [Theory]
    [InlineData(InstallKind.Colors, "smpl_100", "a.pac", ".pac")]
    [InlineData(InstallKind.Colors, "smpl_100", "a.txt", "no colors")]
    [InlineData(InstallKind.Colors, null, "a.cROMc", "no ROM")]
    [InlineData(InstallKind.Sounds, "smpl_100", "music/a.ogg", "no sound set")]
    [InlineData(InstallKind.Videos, "smpl_100", "a.mp4", "no video pack")]
    [InlineData(InstallKind.Videos, null, "screens.pup", "which folder")]
    public async Task WhatCannotBeUsedIsRefusedWithTheReason(InstallKind kind, string? rom, string file, string reason)
    {
        var error = await Assert.ThrowsAsync<InstallException>(() => Install(kind, rom, "download.zip", file));
        Assert.Contains(reason, error.Message, StringComparison.Ordinal);
        Assert.False(Directory.Exists(Table));
    }
}
