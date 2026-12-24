using VpxStudio.Core.Library;
using VpxStudio.Core.Settings;

namespace VpxStudio.Core.Tests;

public sealed class PlayTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("vpxstudio-test-").FullName;

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private string File_(string name, string content = "", bool executable = false)
    {
        var path = Path.Combine(_root, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
        if (executable && !OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        return path;
    }

    [Fact]
    public async Task TheLibraryGroupsTheUsersTablesByGameAndSetsAsideWhatItCannotPlace()
    {
        var matcher = new TableMatcher(await Sample.CatalogAsync());
        var tables = Path.Combine(_root, "Tables");
        File_(Path.Combine("Tables", "comet", "Comet Chasers (Northwind 1987) v1.vpx"));
        File_(Path.Combine("Tables", "comet", "Comet Chasers (Northwind 1987) v2.vpx"));
        File_(Path.Combine("Tables", "orchard", "Orchard Fever (Original 2020).vpx"));
        File_(Path.Combine("Tables", "odd", "Zebra Parade.vpx"));

        var library = LocalLibrary.Scan(tables, matcher);

        Assert.Equal(2, library.GameCount);
        Assert.Equal(["Comet Chasers (Northwind 1987) v1", "Comet Chasers (Northwind 1987) v2"], library.For("g-comet").Select(table => table.Name));
        Assert.True(library.Has("g-orchard"));
        Assert.False(library.Has("g-comet2"));
        Assert.Empty(library.For("g-comet2"));
        Assert.Equal(["Zebra Parade"], library.Unmatched.Select(table => table.Name));
        Assert.Equal(0, LocalLibrary.Scan(null, matcher).GameCount);
        Assert.Equal(0, LocalLibrary.Scan(Path.Combine(_root, "missing"), matcher).GameCount);
    }

    [Fact]
    public void TheProgramIsFoundBesideTheTablesFolder()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Programs are told apart by their permissions here.");
        var tables = Directory.CreateDirectory(Path.Combine(_root, "Tables")).FullName;
        Assert.Null(VpxInstall.DetectProgram(tables));

        File_("VPinballX.ini", "settings", executable: true);
        File_("VPinballX_notes", "not marked as a program");
        var plain = File_("VPinballX_GL", "#!/bin/sh\n", executable: true);
        Assert.Equal(plain, VpxInstall.DetectProgram(tables));

        var preferred = File_("VPinballX_BGFX", "#!/bin/sh\n", executable: true);
        Assert.Equal(preferred, VpxInstall.DetectProgram(tables + Path.DirectorySeparatorChar));
        Assert.True(VpxInstall.IsProgram(preferred));
        Assert.False(VpxInstall.IsProgram(Path.Combine(_root, "VPinballX_notes")));
        Assert.False(VpxInstall.IsProgram(Path.Combine(_root, "missing")));
        Assert.Null(VpxInstall.DetectProgram(null));
    }

    [Fact]
    public async Task PlayingStartsTheProgramInItsOwnFolderOnTheTableAndWaitsForItToClose()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "The stand-in program is a shell script.");
        var record = Path.Combine(_root, "record.txt");
        var program = File_(Path.Combine("install", "VPinballX_BGFX"), $"#!/bin/sh\nprintf '%s|%s|%s' \"$PWD\" \"$1\" \"$2\" > '{record}'\nexit 3\n", executable: true);
        var table = Path.Combine(_root, "Tables", "A Table With Spaces", "Comet Chasers (Northwind 1987).vpx");

        var exitCode = await TableLauncher.PlayAsync(program, table, Cancel);

        Assert.Equal(3, exitCode);
        Assert.Equal($"{Path.Combine(_root, "install")}|-Play|{table}", File.ReadAllText(record));
    }

    [Fact]
    public async Task AProgramThatCannotBeStartedIsReportedInWords()
    {
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => TableLauncher.PlayAsync(Path.Combine(_root, "missing"), "table.vpx", Cancel));

        Assert.StartsWith("Visual Pinball could not be started:", error.Message);
    }
}
