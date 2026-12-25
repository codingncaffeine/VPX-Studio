using VpxStudio.Core.Downloads;
using VpxStudio.Core.Library;
using VpxStudio.Core.Settings;

namespace VpxStudio.Core.Tests;

/// <summary>
/// The parts that talk to Windows itself. The first two change things outside the test's own folder (the
/// password store, the recycle bin), so they run only on a build machine, never on somebody's own computer.
/// </summary>
public sealed class WindowsTests
{
    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    private static bool OnABuildMachine => Environment.GetEnvironmentVariable("CI") is "true" or "1";

    [Fact]
    public async Task APasswordSavedInTheCredentialManagerIsReadBackAndRemoved()
    {
        if (!OperatingSystem.IsWindows() || !OnABuildMachine)
        {
            Assert.Skip("The Credential Manager is part of Windows, and the test writes to it.");
            return;
        }

        var store = new WindowsCredentialStore();
        var site = "test-" + Guid.NewGuid().ToString("N");
        try
        {
            Assert.Null(await store.LoadAsync(site, "sample-user", Cancel));

            Assert.True(await store.SaveAsync(site, "sample-user", "first pass-phrase \u00e9\u00df 123", Cancel));
            Assert.Equal("first pass-phrase \u00e9\u00df 123", await store.LoadAsync(site, "sample-user", Cancel));

            // Saving again replaces what was there, and another account of the same site is kept apart.
            Assert.True(await store.SaveAsync(site, "sample-user", "second", Cancel));
            Assert.Equal("second", await store.LoadAsync(site, "sample-user", Cancel));
            Assert.Null(await store.LoadAsync(site, "other-user", Cancel));
        }
        finally
        {
            await store.DeleteAsync(site, "sample-user", Cancel);
        }

        Assert.Null(await store.LoadAsync(site, "sample-user", Cancel));
    }

    [Fact]
    public async Task AFileAndAFolderMovedToTheRecycleBinAreGoneFromTheirPlace()
    {
        if (!OperatingSystem.IsWindows() || !OnABuildMachine)
        {
            Assert.Skip("The recycle bin is part of Windows, and the test puts things in it.");
            return;
        }

        var root = Directory.CreateTempSubdirectory("vpxstudio-test-").FullName;
        try
        {
            var file = Path.Combine(root, "sample.txt");
            File.WriteAllText(file, "sample");
            var folder = Path.Combine(root, "Comet Chasers (Northwind 1987)");
            Directory.CreateDirectory(Path.Combine(folder, "pinmame", "roms"));
            File.WriteAllText(Path.Combine(folder, "pinmame", "roms", "comet_l4.zip"), "sample");

            Assert.True(Trash.IsAvailable());
            Assert.True(await Trash.MoveAsync(file));
            Assert.False(File.Exists(file));
            Assert.True(await Trash.MoveAsync(folder));
            Assert.False(Directory.Exists(folder));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void TheDownloadsFolderIsTheOneWindowsNames()
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Skip("Windows names the folder itself.");
            return;
        }

        var folder = BrowserHandoff.DownloadsFolder();
        Assert.True(Path.IsPathFullyQualified(folder), folder);
        Assert.StartsWith(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), folder, StringComparison.OrdinalIgnoreCase);
    }
}
