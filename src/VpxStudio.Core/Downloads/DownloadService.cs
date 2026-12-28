using VpxStudio.Core.Catalog;
using VpxStudio.Core.Install;
using VpxStudio.Core.Library;
using VpxStudio.Core.Settings;
using VpxStudio.Core.Sites;

namespace VpxStudio.Core.Downloads;

public sealed record DownloadRequest(CatalogGame Game, Uri Page, InstallKind Kind, string? RomName = null)
{
    /// <summary>The table's folder the file belongs in, when that is known. Otherwise it is found by the game and the ROM.</summary>
    public string? Folder { get; init; }
}

/// <summary>Where a download has got to, for the window to show.</summary>
public abstract record DownloadStage
{
    public sealed record SigningIn(SiteInfo Site) : DownloadStage;

    public sealed record Finding : DownloadStage;

    public sealed record Downloading(string FileName, long Received, long? Total) : DownloadStage;

    public sealed record Installing(string FileName) : DownloadStage;
}

public enum DownloadProblem
{
    /// <summary>No Tables folder is set, or the one set is gone.</summary>
    NoTablesFolder,

    /// <summary>No login is saved for the site, or the site turned it down.</summary>
    NeedsLogin,

    /// <summary>The site only lets a real browser in: the file has to be handed to the user's browser.</summary>
    BrowserCheck,

    /// <summary>The site will not hand the file over just now (a daily limit, a membership that does not allow it): another place may.</summary>
    Refused,

    /// <summary>What the site handed over was installed, but leaves out files the game needs: another place may have all of them.</summary>
    Incomplete,

    /// <summary>The site, the download or the install failed; the message says how.</summary>
    Failed,
}

public sealed class DownloadException(DownloadProblem problem, string message, SiteInfo? site = null) : Exception(message)
{
    public DownloadProblem Problem { get; } = problem;
    public SiteInfo? Site { get; } = site;
}

/// <summary>Takes a file from its page on a member site to its place under the Tables folder.</summary>
public sealed class DownloadService(SiteAccounts accounts, SettingsStore settings, Func<TableMatcher?> matcher, string workFolder, Func<CatalogGame, IReadOnlyCollection<string>>? knownRoms = null)
{
    /// <summary>True when the link is on a site the app can sign in to.</summary>
    public static bool CanDownload(Uri? page) => page is not null && KnownSites.ForUrl(page) is not null;

    private static string BrowserOnly(SiteInfo site) =>
        $"{site.Name} only lets a real browser in, so VPX Studio cannot fetch this itself.";

    /// <summary>Installs a file the user downloaded with their browser, from a page when that is known. The file is left where it is.</summary>
    public async Task<InstallReport> InstallFileAsync(CatalogGame game, InstallKind kind, string? romName, string file, CancellationToken cancel = default, Uri? page = null)
    {
        var request = new DownloadRequest(game, page ?? new Uri("file://" + Path.GetFullPath(file)), kind, romName);
        var tables = settings.Read(current => current.TablesFolder);
        if (string.IsNullOrWhiteSpace(tables) || !Directory.Exists(tables))
        {
            throw new DownloadException(DownloadProblem.NoTablesFolder, "Choose your Tables folder first, so VPX Studio knows where to install.");
        }

        try
        {
            var target = await Task.Run(() => TargetFor(request, tables), cancel).ConfigureAwait(false);
            var report = await Installer.InstallAsync(file, request.Kind, target, cancel).ConfigureAwait(false);
            var shared = await Task.Run(() => WithOtherFolders(request, tables, report.Installed), cancel).ConfigureAwait(false);
            return report with { Installed = WithInformationFiles(request, shared) };
        }
        catch (InstallException error)
        {
            throw new DownloadException(DownloadProblem.Failed, error.Message);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            throw new DownloadException(DownloadProblem.Failed, $"The file could not be installed: {error.Message}");
        }
    }

    /// <summary>
    /// Copies a ROM that was just installed to the game's other tables that ask for it and don't have it. Each
    /// table reads its ROM from its own folder, and one download is enough for all of them.
    /// </summary>
    private IReadOnlyList<string> WithOtherFolders(DownloadRequest request, string tables, IReadOnlyList<string> installed)
    {
        if (request is not { Kind: InstallKind.Rom, RomName: { } rom } || matcher() is not { } known
            || installed.FirstOrDefault(path => Path.GetFileName(path).Equals(rom + ".zip", StringComparison.OrdinalIgnoreCase)) is not { } file)
        {
            return installed;
        }

        var all = installed.ToList();
        foreach (var folder in TableFolders.Missing(tables, request.Game, known, rom))
        {
            try
            {
                var copy = Path.Combine(Directory.CreateDirectory(Path.Combine(folder, "pinmame", "roms")).FullName, Path.GetFileName(file));
                File.Copy(file, copy);
                all.Add(copy);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                // The first table has its ROM all the same, and this one still says that its own is missing.
            }
        }

        return all;
    }

    /// <summary>
    /// Gives each table that was just installed its information file, when it has none. With that file beside
    /// it, Visual Pinball counts the table's plays from the first one, whoever starts it.
    /// </summary>
    private static List<string> WithInformationFiles(DownloadRequest request, IReadOnlyList<string> installed)
    {
        var all = installed.ToList();
        if (request.Kind == InstallKind.Table)
        {
            foreach (var table in installed.Where(path => path.EndsWith(".vpx", StringComparison.OrdinalIgnoreCase)))
            {
                if (TableInfoFile.EnsureExists(table, request.Game))
                {
                    all.Add(TableInfoFile.PathFor(table));
                }

                // Which version this is gets written down too, so that the app can tell when a newer one is out.
                if (request.Game.TableOn(request.Page.OriginalString) is { } listed)
                {
                    try
                    {
                        TableInfoFile.SetInstalled(table, request.Game, listed);
                    }
                    catch (Exception error) when (error is IOException or UnauthorizedAccessException)
                    {
                        // The table is installed all the same.
                    }
                }
            }
        }

        return all;
    }

    /// <summary>The folder of the game's table that a ROM belongs to: the one that asks for it, when the game has several.</summary>
    public string FolderFor(CatalogGame game, string? rom)
    {
        var tables = settings.Read(current => current.TablesFolder);
        if (string.IsNullOrWhiteSpace(tables) || !Directory.Exists(tables))
        {
            throw new DownloadException(DownloadProblem.NoTablesFolder, "Choose your Tables folder first, so VPX Studio knows where to install.");
        }

        return FolderFor(tables, game, rom);
    }

    private string FolderFor(string tables, CatalogGame game, string? rom) =>
        matcher() is { } known ? TableFolders.Resolve(tables, game, known, rom) : Path.Combine(tables, TableFolders.StandardName(game));

    private InstallTarget TargetFor(DownloadRequest request, string tables)
    {
        var folder = request.Folder ?? FolderFor(tables, request.Game, request.Kind == InstallKind.Rom ? request.RomName : null);
        var rom = request.RomName;
        if (request.Kind is InstallKind.Colors or InstallKind.Sounds or InstallKind.Videos)
        {
            // These go by the ROM the user's own table runs, which may be another version than the one they were made for.
            var own = Directory.Exists(folder)
                ? Directory.GetFiles(folder, "*.vpx", new EnumerationOptions { MatchCasing = MatchCasing.CaseInsensitive }).Order(StringComparer.OrdinalIgnoreCase).ToList()
                : [];
            if (own.Count == 0)
            {
                throw new DownloadException(DownloadProblem.Failed, "Install the table first. This goes into the table's folder.");
            }

            rom = own.Select(VpxFile.RequiredRom).FirstOrDefault(name => name is not null) ?? rom;
        }

        return new InstallTarget(folder, request.Game.RomNames.ToList(), rom)
        {
            CoreScripts = InstallTarget.ScriptsOf(settings.Read(current => current.VisualPinballPath)),
            KnownRoms = knownRoms?.Invoke(request.Game) ?? [],
        };
    }

    /// <param name="choose">Asked when the page offers several files; returns the ones to install (none cancels).</param>
    public async Task<InstallReport> RunAsync(
        DownloadRequest request,
        IProgress<DownloadStage>? progress,
        Func<IReadOnlyList<RemoteFile>, Task<IReadOnlyList<RemoteFile>>> choose,
        CancellationToken cancel = default)
    {
        var tables = settings.Read(current => current.TablesFolder);
        if (string.IsNullOrWhiteSpace(tables) || !Directory.Exists(tables))
        {
            throw new DownloadException(DownloadProblem.NoTablesFolder, "Choose your Tables folder first, so VPX Studio knows where to install.");
        }

        var site = KnownSites.ForUrl(request.Page)
            ?? throw new DownloadException(DownloadProblem.Failed, "VPX Studio cannot download from this site. Open the page in your browser instead.");
        if (site.BrowserOnly)
        {
            throw new DownloadException(DownloadProblem.BrowserCheck, BrowserOnly(site), site);
        }

        var work = Path.Combine(workFolder, Guid.NewGuid().ToString("N"));
        var downloads = new List<OpenDownload>();
        try
        {
            if (!accounts.IsSignedIn(site))
            {
                progress?.Report(new DownloadStage.SigningIn(site));
            }

            var session = await accounts.SignedInAsync(site, cancel: cancel).ConfigureAwait(false);
            progress?.Report(new DownloadStage.Finding());
            Resolution resolution;
            try
            {
                resolution = await session.ResolveAsync(request.Page, cancel).ConfigureAwait(false);
            }
            catch (SiteException error) when (error.Problem == SiteProblem.NotSignedIn)
            {
                // The site has ended the visit since we signed in: sign in once more and ask again.
                session = await accounts.SignedInAsync(site, again: true, cancel).ConfigureAwait(false);
                resolution = await session.ResolveAsync(request.Page, cancel).ConfigureAwait(false);
            }

            if (resolution.File is { } single)
            {
                downloads.Add(single);
            }
            else
            {
                var picked = await choose(resolution.Choices).ConfigureAwait(false);
                if (picked.Count == 0)
                {
                    throw new OperationCanceledException();
                }

                foreach (var file in picked)
                {
                    var next = await session.ResolveAsync(file.Uri, cancel).ConfigureAwait(false);
                    downloads.Add(next.File ?? throw new DownloadException(
                        DownloadProblem.Failed,
                        $"VPX Studio could not get \"{file.Label}\" from {site.Name}. Open the page in your browser instead.",
                        site));
                }
            }

            var target = await Task.Run(() => TargetFor(request, tables), cancel).ConfigureAwait(false);

            var installed = new List<string>();
            var kept = new List<string>();
            var leftOut = new List<string>();
            string? remark = null;
            foreach (var download in downloads.ToList())
            {
                var name = download.FileName;
                var transfer = new Progress<TransferProgress>(state => progress?.Report(new DownloadStage.Downloading(name, state.Received, state.Total)));
                progress?.Report(new DownloadStage.Downloading(name, 0, download.Length));
                downloads.Remove(download);
                var path = await SiteSession.SaveAsync(download, work, transfer, cancel).ConfigureAwait(false);
                progress?.Report(new DownloadStage.Installing(name));
                var report = await Installer.InstallAsync(path, request.Kind, target, cancel).ConfigureAwait(false);
                installed.AddRange(report.Installed);
                kept.AddRange(report.Kept);
                leftOut.AddRange(report.LeftOut);
                remark = report.Remark ?? remark;
                File.Delete(path);
            }

            var shared = await Task.Run(() => WithOtherFolders(request, tables, installed), cancel).ConfigureAwait(false);
            return new InstallReport(target.TableFolder, WithInformationFiles(request, shared), kept) { LeftOut = leftOut, Remark = remark };
        }
        catch (AccountException error)
        {
            // A site behind a bot check cannot be signed in to at all: asking for a login would send the user in circles.
            if (error.Problem == AccountProblem.BrowserCheck
                || (error.Problem == AccountProblem.NoLogin && await accounts.AsksForBrowserCheckAsync(site, request.Page, cancel).ConfigureAwait(false)))
            {
                throw new DownloadException(DownloadProblem.BrowserCheck, BrowserOnly(site), site);
            }

            throw new DownloadException(
                error.Problem is AccountProblem.NoLogin or AccountProblem.Refused ? DownloadProblem.NeedsLogin : DownloadProblem.Failed,
                error.Message,
                error.Site);
        }
        catch (SiteException error) when (error.Problem == SiteProblem.BrowserCheck)
        {
            throw new DownloadException(DownloadProblem.BrowserCheck, BrowserOnly(site), site);
        }
        catch (SiteException error) when (error.Problem == SiteProblem.Refused)
        {
            throw new DownloadException(DownloadProblem.Refused, error.Message, site);
        }
        catch (SiteException error)
        {
            throw new DownloadException(error.Problem == SiteProblem.NotSignedIn ? DownloadProblem.NeedsLogin : DownloadProblem.Failed, error.Message, site);
        }
        catch (InstallException error)
        {
            throw new DownloadException(DownloadProblem.Failed, error.Message, site);
        }
        catch (Exception error) when (error is HttpRequestException or IOException or UnauthorizedAccessException || (error is TaskCanceledException && !cancel.IsCancellationRequested))
        {
            throw new DownloadException(DownloadProblem.Failed, $"The download did not finish: {error.Message}", site);
        }
        finally
        {
            foreach (var download in downloads)
            {
                download.Dispose();
            }

            try
            {
                if (Directory.Exists(work))
                {
                    Directory.Delete(work, recursive: true);
                }
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                // Leftovers in the cache are cleared the next time the folder is used.
            }
        }
    }
}
