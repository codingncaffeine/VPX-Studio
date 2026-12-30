using System.ComponentModel;
using System.Diagnostics;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Win32;
using VpxStudio.Core.Settings;

namespace VpxStudio.Core.Vpx;

/// <summary>A published version of VPMU and the file of it that fits this computer.</summary>
public sealed record VpmuRelease(Version Version, Uri Download, string FileName, long Size, string Sha256);

/// <summary>
/// VPMU, an emulator for newer machines that Visual Pinball's own emulator does not run. It is a separate project
/// and is installed next to the built-in emulator by its own installer, which can also take it out again.
/// </summary>
public static partial class Vpmu
{
    public const string Name = "VPMU";
    public static readonly Uri GitHub = new("https://api.github.com/repos/VPMUnleashed/vpmu/releases?per_page=20");

    /// <summary>The oldest C library its Linux build runs with.</summary>
    private static readonly Version OldestLibrary = new(2, 38);

    [GeneratedRegex(@"^v(\d+\.\d+\.\d+)$")]
    private static partial Regex Tag();

    [GeneratedRegex(@"^\s*version\s*=\s*""?(\d+\.\d+(\.\d+)?)", RegexOptions.IgnoreCase | RegexOptions.Multiline)]
    private static partial Regex PluginVersion();

    [GeneratedRegex(@"\.spk(\.|$)", RegexOptions.IgnoreCase)]
    private static partial Regex UpdateName();

    [GeneratedRegex(@"\.sdcard(\.|$)|\.(raw|img)$", RegexOptions.IgnoreCase)]
    private static partial Regex ImageName();

    /// <summary>True when a table's script asks for this emulator.</summary>
    public static bool Is(string? emulator) => Name.Equals(emulator, StringComparison.OrdinalIgnoreCase);

    /// <summary>The page where a maker publishes the card images of its machines, or null when none is known.</summary>
    public static Uri? CardImagesOf(string? maker) =>
        maker?.Contains("Stern", StringComparison.OrdinalIgnoreCase) == true ? new Uri("https://www.sternpinball.com/support/sd-cards/") : null;

    /// <summary>Why VPMU can't run on this computer, or null when it can.</summary>
    public static string? WhyNotHere() => VpxReleases.ThisPlatform switch
    {
        VpxPlatform.WindowsX64 => null,
        VpxPlatform.LinuxX64 => LibraryVersion() is { } version && version >= OldestLibrary ? null
            : $"VPMU needs a newer Linux than this one, with version {OldestLibrary} or later of the GNU C library.",
        _ => "VPX Studio can't install VPMU on this kind of computer.",
    };

    /// <summary>The newest version for a kind of computer, or null when there is none.</summary>
    public static async Task<VpmuRelease?> LatestAsync(HttpClient http, VpxPlatform platform, Uri? source = null, CancellationToken cancel = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, source ?? GitHub);
        request.Headers.Accept.ParseAdd("application/vnd.github+json");
        using var response = await http.SendAsync(request, cancel).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        await using var stream = await response.Content.ReadAsStreamAsync(cancel).ConfigureAwait(false);
        using var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancel).ConfigureAwait(false);
        return Pick(document.RootElement, platform);
    }

    /// <summary>The newest finished release that has a file for the platform with a checksum. The page also lists parts of VPMU, under other tags.</summary>
    public static VpmuRelease? Pick(JsonElement releases, VpxPlatform platform)
    {
        var ending = platform switch
        {
            VpxPlatform.LinuxX64 => "-linux-x64.tar.gz",
            VpxPlatform.WindowsX64 => "-windows-x64-setup.exe",
            _ => null,
        };
        if (ending is null || releases.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        var found = new List<VpmuRelease>();
        foreach (var release in releases.EnumerateArray())
        {
            if (Text(release, "tag_name") is not { } tag || Tag().Match(tag) is not { Success: true } match || IsTrue(release, "draft") || IsTrue(release, "prerelease")
                || !release.TryGetProperty("assets", out var assets) || assets.ValueKind != JsonValueKind.Array)
            {
                continue;
            }

            foreach (var asset in assets.EnumerateArray())
            {
                if (Text(asset, "name") is { } name && name.StartsWith("VPMU-", StringComparison.Ordinal) && name.EndsWith(ending, StringComparison.Ordinal) && Path.GetFileName(name) == name
                    && Text(asset, "digest") is { } digest && digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase)
                    && Uri.TryCreate(Text(asset, "browser_download_url"), UriKind.Absolute, out var url) && url.Scheme == Uri.UriSchemeHttps)
                {
                    found.Add(new VpmuRelease(Version.Parse(match.Groups[1].Value), url, name,
                        asset.TryGetProperty("size", out var size) && size.TryGetInt64(out var bytes) ? bytes : 0, digest[7..].ToLowerInvariant()));
                    break;
                }
            }
        }

        return found.MaxBy(release => release.Version);
    }

    /// <summary>The version Visual Pinball has and would load, or null when it has none or it is switched off.</summary>
    /// <param name="settingsFile">Visual Pinball's settings file. VPMU goes in the folder it is in.</param>
    public static Version? Installed(string? program, string? settingsFile)
    {
        try
        {
            if (settingsFile is null || VpxInstall.ReadSettingIn(settingsFile, "Plugin.VPMU", "Enable") != "1")
            {
                return null;
            }

            // Visual Pinball looks beside its program first.
            return new[] { program, settingsFile }.OfType<string>()
                .Select(file => Path.Combine(Path.GetDirectoryName(Path.GetFullPath(file))!, "plugins", "vpmu", "plugin.cfg"))
                .Where(File.Exists)
                .Select(file => PluginVersion().Match(File.ReadAllText(file)))
                .Where(match => match.Success)
                .Select(match => Version.Parse(match.Groups[1].Value))
                .FirstOrDefault();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>
    /// The library that runs the machines, in the VPMU that Visual Pinball has. Null when there is none. A machine can
    /// be run with it without Visual Pinball, the same way as with the built-in emulator's.
    /// </summary>
    public static string? LibraryFor(string? program, string? settingsFile)
    {
        var name = OperatingSystem.IsWindows() ? "vpmu64.dll" : OperatingSystem.IsMacOS() ? "libvpmu.dylib" : "libvpmu.so";
        try
        {
            return Environment.Is64BitProcess
                ? new[] { program, settingsFile }.Where(file => !string.IsNullOrWhiteSpace(file))
                    .Select(file => Path.Combine(Path.GetDirectoryName(Path.GetFullPath(file!))!, "plugins", "vpmu", name)).FirstOrDefault(File.Exists)
                : null;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }
    }

    /// <summary>Downloads a version and has its own installer put it in place. Visual Pinball must not be running.</summary>
    public static async Task InstallAsync(HttpClient http, VpmuRelease release, string program, string settingsFile, string workFolder, IProgress<VpxInstallStage>? progress = null, CancellationToken cancel = default)
    {
        var archive = Path.Combine(workFolder, release.FileName);
        var unpacked = Path.Combine(workFolder, "package");
        try
        {
            Directory.CreateDirectory(workFolder);
            await VerifiedDownload.SaveAsync(http, release.Download, archive, release.Size, release.Sha256, Name,
                (received, total) => progress?.Report(new VpxInstallStage.Downloading(received, total)), cancel).ConfigureAwait(false);

            var user = Path.GetDirectoryName(Path.GetFullPath(settingsFile))!;
            var app = Path.GetDirectoryName(Path.GetFullPath(program))!;
            (int Code, string Said) ran;
            if (OperatingSystem.IsWindows())
            {
                progress?.Report(new VpxInstallStage.Replacing());
                ran = await RunAsync(archive, ["/VERYSILENT", "/SUPPRESSMSGBOXES", "/NORESTART", "/VPXUSER=" + user, "/VPXAPP=" + app], cancel).ConfigureAwait(false);
            }
            else
            {
                progress?.Report(new VpxInstallStage.Unpacking());
                DeleteFolder(unpacked);
                Directory.CreateDirectory(unpacked);
                await Task.Run(() => VpxInstaller.Unpack(archive, unpacked), cancel).ConfigureAwait(false);
                var script = Directory.GetFiles(unpacked, "install.sh", SearchOption.AllDirectories).OrderBy(path => path.Length).FirstOrDefault()
                    ?? throw new VpxInstallException("The download has no installer in it, so VPMU was not installed.");
                progress?.Report(new VpxInstallStage.Replacing());
                ran = await RunAsync("/bin/sh", [script, "--yes", "--vpx-user", user, "--vpx-app", app], cancel).ConfigureAwait(false);
            }

            if (ran.Code != 0 || Installed(program, settingsFile) is null)
            {
                throw new VpxInstallException($"VPMU's installer did not finish. {LastLine(ran.Said)}".TrimEnd());
            }
        }
        catch (Exception error) when (error is HttpRequestException or IOException or UnauthorizedAccessException or InvalidDataException or Win32Exception
            || (error is TaskCanceledException && !cancel.IsCancellationRequested))
        {
            throw new VpxInstallException($"VPMU could not be installed: {error.Message}");
        }
        finally
        {
            File.Delete(archive);
            File.Delete(archive + ".part");
            DeleteFolder(unpacked);
        }
    }

    /// <summary>Has VPMU's own installer take it out again. Game files stay where they are.</summary>
    public static async Task RemoveAsync(string settingsFile, CancellationToken cancel = default)
    {
        try
        {
            (int Code, string Said) ran;
            if (OperatingSystem.IsWindows())
            {
                var uninstaller = WindowsFolder() is { } folder ? Path.Combine(folder, "unins000.exe") : null;
                if (uninstaller is null || !File.Exists(uninstaller))
                {
                    throw new VpxInstallException("VPMU's own uninstaller was not found.");
                }

                ran = await RunAsync(uninstaller, ["/VERYSILENT", "/SUPPRESSMSGBOXES", "/NORESTART"], cancel).ConfigureAwait(false);
            }
            else
            {
                var user = Path.GetDirectoryName(Path.GetFullPath(settingsFile))!;
                var script = Path.Combine(user, "vpmu-setup", "install.sh");
                if (!File.Exists(script))
                {
                    throw new VpxInstallException("This VPMU was put in by hand, so VPX Studio can't remove it.");
                }

                ran = await RunAsync("/bin/sh", [script, "--uninstall", "--vpx-user", user], cancel).ConfigureAwait(false);
            }

            if (ran.Code != 0)
            {
                throw new VpxInstallException($"VPMU could not be removed. {LastLine(ran.Said)}".TrimEnd());
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or Win32Exception)
        {
            throw new VpxInstallException($"VPMU could not be removed: {error.Message}");
        }
    }

    /// <summary>
    /// What VPMU itself says of the game files in the player's tables, by the name of each: "Ready" for one it can run,
    /// and otherwise what is wrong with it in its own words, such as "44 ROMs wrong". Empty when VPMU's program is not there.
    /// </summary>
    public static async Task<IReadOnlyDictionary<string, string>> VerdictsAsync(string? program, string? settingsFile, CancellationToken cancel = default)
    {
        var verdicts = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            if (program is null || settingsFile is null)
            {
                return verdicts;
            }

            var user = Path.GetDirectoryName(Path.GetFullPath(settingsFile))!;
            var tool = OperatingSystem.IsWindows() ? WindowsFolder() is { } folder ? Path.Combine(folder, "VPMU.exe") : null : Path.Combine(user, "vpmu-setup", "vpmu");
            if (tool is null || !File.Exists(tool))
            {
                return verdicts;
            }

            var (code, said) = await RunAsync(tool, ["--games", "--vpx-user", user, "--vpx-app", Path.GetDirectoryName(Path.GetFullPath(program))!], cancel).ConfigureAwait(false);
            if (code != 0)
            {
                return verdicts;
            }

            // A line for each game: its name, the verdict, what it is, and the table's folder when a table has it. Lines that begin with a tab say more about the line before.
            foreach (var line in said.Split('\n').Where(line => line.Length > 0 && line[0] != '\t'))
            {
                if (line.TrimEnd('\r').Split('\t') is [{ Length: > 0 } name, { Length: > 0 } verdict, ..])
                {
                    verdicts[name] = verdict;
                }
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or Win32Exception)
        {
        }

        return verdicts;
    }

    /// <summary>What VPMU says of a game file it can run.</summary>
    public const string ReadyVerdict = "Ready";

    /// <summary>True when a file is the maker's update for a USB stick. It has the game but not the rest of the machine's software, so no game file can be made from it.</summary>
    public static bool IsUpdatePackage(string file)
    {
        if (UpdateName().IsMatch(Path.GetFileName(file)))
        {
            return true;
        }

        try
        {
            if (!Path.GetExtension(file).Equals(".zip", StringComparison.OrdinalIgnoreCase) || !File.Exists(file))
            {
                return false;
            }

            using var zip = ZipFile.OpenRead(file);
            return zip.Entries.Any(entry => UpdateName().IsMatch(entry.Name));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            return false;
        }
    }

    [GeneratedRegex(@"^[a-z0-9]+_(\d+)(\d\d)(h|e)?$", RegexOptions.IgnoreCase)]
    private static partial Regex SetName();

    [GeneratedRegex(@"_(pro|le|premium|home)-(\d+)_(\d+)_\d+", RegexOptions.IgnoreCase)]
    private static partial Regex ImageModel();

    /// <summary>A model of a machine and a version of its software, which together are one game file.</summary>
    /// <param name="Model">"" for the Pro, "h" for the Premium and the Limited Edition, which share their software, "e" for the Home Edition.</param>
    public sealed record GameSoftware(string Model, int Major, int Minor)
    {
        public string ModelName => Model switch { "h" => "Premium/LE", "e" => "Home Edition", _ => "Pro" };

        /// <summary>What the maker puts in the name of this model's card image, or null when that is not known.</summary>
        public string? NameHint => Model switch { "" => "_pro-", "h" => "_le-", _ => null };

        /// <summary>What to get, in a few words, for a list: "Pro game code, version 1.17.0. …".</summary>
        public string Summary => string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{ModelName} game code, version {Major}.{Minor:00}.0. Made from the {ModelName} SD card image")
            + (NameHint is { } hint ? $" (\"{hint}\" is in its file name)" : "") + ", not from the update for a USB stick.";

        /// <summary>The words for it in a sentence: "the Pro model, version 1.17.0".</summary>
        public override string ToString() => string.Create(System.Globalization.CultureInfo.InvariantCulture, $"the {ModelName} model, version {Major}.{Minor:00}.0");
    }

    /// <summary>
    /// The model and version a game file's name stands for, for the machines whose names say so: the ones that have a card
    /// image for each model. Null for any other name.
    /// </summary>
    public static GameSoftware? SoftwareOf(string rom) =>
        Firmware.FirstSetup.GuidedButtons(rom) is not null && SetName().Match(rom) is { Success: true } name
            ? new GameSoftware(name.Groups[3].Value.ToLowerInvariant(), int.Parse(name.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture), int.Parse(name.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture))
            : null;

    /// <summary>The model and version a card image is for, going by the name its maker gave it. Null when the name does not say.</summary>
    public static GameSoftware? SoftwareIn(string image)
    {
        var names = new List<string> { Path.GetFileName(image) };
        try
        {
            if (Path.GetExtension(image).Equals(".zip", StringComparison.OrdinalIgnoreCase) && File.Exists(image))
            {
                using var zip = ZipFile.OpenRead(image);
                names.AddRange(zip.Entries.Take(MostFilesBesideACard + 1).Select(entry => entry.Name));
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            // The file's own name may still say.
        }

        return names.Select(name => ImageModel().Match(name)).FirstOrDefault(match => match.Success) is { } found
            ? new GameSoftware(found.Groups[1].Value.ToLowerInvariant() switch { "pro" => "", "home" => "e", _ => "h" },
                int.Parse(found.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture), int.Parse(found.Groups[3].Value, System.Globalization.CultureInfo.InvariantCulture))
            : null;
    }

    /// <summary>
    /// Gives a table's machine a place to show its screen when the table came without one: the layout file that Visual
    /// Pinball reads beside a table. A layout that is there already is left alone. True when one was written.
    /// </summary>
    public static bool GiveScreenLayout(string tablePath)
    {
        var layout = Path.ChangeExtension(tablePath, ".nix");
        if (File.Exists(layout))
        {
            return false;
        }

        File.WriteAllText(layout, ScreenLayout);
        return true;
    }

    /// <summary>The machine's LCD, which VPMU hands over as its first display, filling the place Visual Pinball gives the score display.</summary>
    private const string ScreenLayout = "# The machine's LCD, which VPMU hands over as its display 0.\n\n- ScoreView\n\tWidth: 1360\n\tHeight: 768\n\tFit: Contain\n\n\tVisuals:\n\t\t- Screen:\n\t\t\tRect: [0,0,1360,768]\n\t\t\tStyle: LCD\n\t\t\tSize: [1360, 768]\n\t\t\tSrc: ctrl://VPMU/display?id=0\n";

    /// <summary>True for the name of a machine's whole SD card, as its maker publishes it.</summary>
    public static bool IsCardImageName(string name) => ImageName().IsMatch(name);

    /// <summary>
    /// True when a file is a machine's whole SD card, on its own or packed in an archive. A game file is made from
    /// that. It is not one itself, whatever its name is.
    /// </summary>
    public static bool IsCardImage(string file)
    {
        try
        {
            if (!File.Exists(file))
            {
                return false;
            }

            if (!Path.GetExtension(file).Equals(".zip", StringComparison.OrdinalIgnoreCase))
            {
                return IsCardImageName(Path.GetFileName(file));
            }

            // A game file is an archive of hundreds of small files. A card comes alone, or with a note beside it.
            using var zip = ZipFile.OpenRead(file);
            return zip.Entries.Count <= MostFilesBesideACard && zip.Entries.Any(entry => IsCardImageName(entry.Name));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            return false;
        }
    }

    /// <summary>An archive with more files than this is not taken for a packed card.</summary>
    public const int MostFilesBesideACard = 4;

    /// <summary>
    /// Makes the game file a table asks for from the maker's software, and puts it in the table's folder.
    /// The software may be the file that has the game file's name now: it is made first and replaced after.
    /// </summary>
    /// <param name="setAside">Takes away a file of that name that is there already. Gives false when it could not.</param>
    public static async Task MakeGameAsync(string settingsFile, string software, string rom, string tableFolder, Func<string, Task<bool>> setAside, CancellationToken cancel = default)
    {
        if (IsUpdatePackage(software))
        {
            throw new VpxInstallException("That file is the update for a USB stick. The table needs the full SD card image, and its name usually ends in .sdcard.raw.zip.");
        }

        if (UpdateFor(rom) is { } update && !update.Is(software))
        {
            throw new VpxInstallException($"This table needs the maker's update {update.Label}, and that file is another one.");
        }

        // The maker's name for an image says which model and version it is, which saves making the wrong game file.
        if (SoftwareOf(rom) is { } wanted && SoftwareIn(software) is { } given && given != wanted)
        {
            throw new VpxInstallException($"That image is for {given}. This table needs the image of {wanted}.");
        }

        var tool = OperatingSystem.IsWindows() ? WindowsFolder() is { } folder ? Path.Combine(folder, "VPMU.exe") : null
            : Path.Combine(Path.GetDirectoryName(Path.GetFullPath(settingsFile))!, "vpmu-setup", "vpmu");
        if (tool is null || !File.Exists(tool))
        {
            throw new VpxInstallException("VPMU's own program was not found. Install VPMU again from the settings.");
        }

        var roms = Path.Combine(tableFolder, "pinmame", "roms");
        var making = Path.Combine(tableFolder, "pinmame", ".vpx-studio-new");
        try
        {
            DeleteFolder(making);
            Directory.CreateDirectory(making);
            var (_, said) = await RunAsync(tool, ["--build", software, "--out", making, .. UpdateFor(rom) is null ? Array.Empty<string>() : ["--download"]], cancel).ConfigureAwait(false);
            var made = Path.Combine(making, rom + ".zip");
            if (!File.Exists(made))
            {
                throw new VpxInstallException(Directory.GetFiles(making, "*.zip") is [var other, ..]
                    ? SoftwareOf(rom) is { } needed && SoftwareOf(Path.GetFileNameWithoutExtension(other)) is { } built
                        ? $"That image is for {built}. This table needs the image of {needed}."
                        : $"That software is for {Path.GetFileNameWithoutExtension(other)}, but this table needs {rom}. Choose the image for the same model and version."
                    : $"No game file could be made from that. {LastLine(said)}".TrimEnd());
            }

            Directory.CreateDirectory(roms);
            var place = Path.Combine(roms, rom + ".zip");
            if (File.Exists(place) && !await setAside(place).ConfigureAwait(false))
            {
                throw new VpxInstallException($"The {rom}.zip that is there now could not be moved to the trash, so nothing was changed.");
            }

            File.Move(made, place);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or Win32Exception)
        {
            throw new VpxInstallException($"The game file could not be made: {error.Message}");
        }
        finally
        {
            DeleteFolder(making);
        }
    }

    private static async Task<(int Code, string Said)> RunAsync(string file, IEnumerable<string> arguments, CancellationToken cancel)
    {
        var start = new ProcessStartInfo(file) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        using var process = Process.Start(start) ?? throw new IOException($"{Path.GetFileName(file)} did not start.");
        process.StandardInput.Close();
        try
        {
            var said = process.StandardOutput.ReadToEndAsync(cancel);
            var errors = process.StandardError.ReadToEndAsync(cancel);
            await process.WaitForExitAsync(cancel).ConfigureAwait(false);
            return (process.ExitCode, await said.ConfigureAwait(false) + await errors.ConfigureAwait(false));
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            throw;
        }
    }

    /// <summary>What a program said last, which is where these put the reason they stopped.</summary>
    private static string LastLine(string said)
    {
        var line = said.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).LastOrDefault() ?? "";
        foreach (var start in new[] { "Not built: ", "VPMU setup: " })
        {
            line = line.StartsWith(start, StringComparison.Ordinal) ? line[start.Length..] : line;
        }

        return line;
    }

    private static void DeleteFolder(string folder)
    {
        if (Directory.Exists(folder))
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    /// <summary>Where its setup put the program on Windows.</summary>
    private static string? WindowsFolder() => OperatingSystem.IsWindows() ? FromRegistry() : null;

    [SupportedOSPlatform("windows")]
    private static string? FromRegistry()
    {
        using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Uninstall\{346FABBE-4FB7-43BF-B145-3C9D53E00803}_is1");
        return key?.GetValue("InstallLocation") as string is { Length: > 0 } folder ? folder : null;
    }

    private static Version? LibraryVersion()
    {
        try
        {
            return Version.TryParse(Marshal.PtrToStringUTF8(GnuLibraryVersion()), out var version) ? version : null;
        }
        catch (Exception error) when (error is EntryPointNotFoundException or DllNotFoundException)
        {
            // Another C library, which VPMU has no build for.
            return null;
        }
    }

    [DllImport("libc", EntryPoint = "gnu_get_libc_version")]
    private static extern nint GnuLibraryVersion();

    private static bool IsTrue(JsonElement element, string property) => element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.True;

    private static string? Text(JsonElement element, string property) =>
        element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
}
