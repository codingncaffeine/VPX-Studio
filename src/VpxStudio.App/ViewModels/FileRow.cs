using System.Collections.ObjectModel;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using VpxStudio.App.Services;
using VpxStudio.Core.Catalog;
using VpxStudio.Core.Downloads;
using VpxStudio.Core.Install;
using VpxStudio.Core.Sites;

namespace VpxStudio.App.ViewModels;

/// <summary>One of several files a download page offers, for the user to tick.</summary>
public sealed partial class FileChoice(RemoteFile file) : ObservableObject
{
    public RemoteFile File { get; } = file;
    public string Label => File.Label;

    [ObservableProperty]
    public partial bool IsChecked { get; set; }
}

/// <summary>Another place to get a file: a second site that offers it, or a site's own search for it.</summary>
public sealed record OtherPlace(string Text, IAsyncRelayCommand Command);

/// <summary>One file of the selected game: where it is offered, and, for the member sites, a download that installs it.</summary>
public sealed partial class FileRow : ObservableObject
{
    private readonly AppServices _services;
    private readonly CatalogGame _game;
    private readonly InstallKind? _kind;
    private readonly string? _romName;
    private readonly string? _listDetails;
    private TaskCompletionSource<IReadOnlyList<RemoteFile>>? _choice;
    private SettingsTab _fixTab;
    private bool _viaBrowser;
    private Uri? _handOffPage;
    private readonly IReadOnlyList<Uri> _sitePages;
    private string? _folder;

    /// <param name="kind">What the file installs as, or null for a file the app only links to.</param>
    public FileRow(AppServices services, CatalogGame game, string title, string? details, string? url, InstallKind? kind, string? romName = null, IEnumerable<string>? otherUrls = null)
    {
        _services = services;
        _game = game;
        _kind = kind;
        _romName = romName;
        Title = title;
        _listDetails = details;
        Details = details;

        // The list comes from the internet: only ordinary web links are ever opened.
        if (Uri.TryCreate(url, UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp))
        {
            Link = uri;
            LinkText = "Open on " + (uri.Host.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? uri.Host[4..] : uri.Host);
        }

        CanDownload = kind is not null && DownloadService.CanDownload(Link);

        // Every other page the file is offered on is another place to get it, as is a site's own search for a
        // ROM by name: one site's daily limit, or its missing link, need not be the end of it.
        var places = new List<OtherPlace>();
        var pages = new List<Uri>();
        var sites = new HashSet<SiteId>();
        if (Link is not null && KnownSites.ForUrl(Link) is { } first)
        {
            sites.Add(first.Id);
            pages.Add(Link);
        }

        foreach (var other in (otherUrls ?? []).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (!Uri.TryCreate(other, UriKind.Absolute, out var page) || (page.Scheme != Uri.UriSchemeHttps && page.Scheme != Uri.UriSchemeHttp)
                || (Link is not null && page.AbsoluteUri == Link.AbsoluteUri))
            {
                continue;
            }

            if (kind is not null && KnownSites.ForUrl(page) is { } site)
            {
                sites.Add(site.Id);
                pages.Add(page);
                places.Add(new OtherPlace($"Download from {site.Name}", new AsyncRelayCommand(() => DownloadAsync(page))));
            }
            else
            {
                var host = page.Host.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? page.Host[4..] : page.Host;
                places.Add(new OtherPlace($"Open on {host}", new AsyncRelayCommand(() => OpenAndWaitAsync(page))));
            }
        }

        if (kind == InstallKind.Rom && romName is not null)
        {
            foreach (var site in KnownSites.All.Where(site => !sites.Contains(site.Id)))
            {
                if (KnownSites.SearchFor(site, romName) is { } search)
                {
                    places.Add(new OtherPlace($"Look for it on {site.Name}", new AsyncRelayCommand(() => SearchAsync(site, search))));
                }
            }
        }

        // The maker publishes the game code of its newer machines itself. A ROM row that has no link there gets
        // one, after the community's sites: most people go to those first.
        if (kind == InstallKind.Rom && KnownSites.MakerCodePage(game.Manufacturer, game.Year, game.Name) is { } maker
            && !(Link is not null && Link.Host.Equals(maker.Page.Host, StringComparison.OrdinalIgnoreCase))
            && !(otherUrls ?? []).Any(other => Uri.TryCreate(other, UriKind.Absolute, out var there) && there.Host.Equals(maker.Page.Host, StringComparison.OrdinalIgnoreCase)))
        {
            places.Add(new OtherPlace($"Look for it on {maker.Name}'s site", new AsyncRelayCommand(() => OpenAndWaitAsync(maker.Page))));
        }

        OtherPlaces = places;
        _sitePages = pages;
        OpenCommand = new AsyncRelayCommand(() => Link is null ? Task.CompletedTask : CanDownload || _kind is null ? _services.OpenLink(Link) : OpenAndWaitAsync(Link));
        DownloadCommand = new AsyncRelayCommand(() => Link is null ? Task.CompletedTask : _kind == InstallKind.Rom ? DownloadFromAnyAsync() : DownloadAsync(Link));
        ConfirmChoicesCommand = new RelayCommand(() => _choice?.TrySetResult(Choices.Where(choice => choice.IsChecked).Select(choice => choice.File).ToList()));
        CancelChoicesCommand = new RelayCommand(() => _choice?.TrySetResult([]));
        FixCommand = new AsyncRelayCommand(() => _viaBrowser ? HandOffAsync() : _services.OpenSettings(_fixTab));
        ShowFolderCommand = new AsyncRelayCommand(() => _folder is null ? Task.CompletedTask : _services.ShowFolder(_folder));
    }

    public string Title { get; }

    /// <summary>For a ROM: its name, in lower case.</summary>
    public string? RomName => _kind == InstallKind.Rom ? _romName : null;

    /// <summary>What the user's own tables say about this file: "Your table asks for this ROM."</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNote))]
    public partial string? Note { get; set; }

    public bool HasNote => !string.IsNullOrEmpty(Note);

    /// <summary>True when one of the user's tables asks for this ROM.</summary>
    [ObservableProperty]
    public partial bool IsWanted { get; set; }

    /// <summary>True when the ROM is already in a table's folder.</summary>
    [ObservableProperty]
    public partial bool IsPresent { get; set; }

    /// <summary>For a table in the list that the user has: that table.</summary>
    [ObservableProperty]
    public partial LocalTableRow? Mine { get; set; }
    /// <summary>What the list says about the file; for a ROM, the machine and version it is come first.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasDetails))]
    public partial string? Details { get; set; }

    public bool HasDetails => !string.IsNullOrEmpty(Details);

    /// <summary>Puts what the emulator calls a ROM ("Comet Chasers (2.7)") in front of what the list says about it.</summary>
    public void Describe(string? description) =>
        Details = string.Join(" · ", new[] { description, _listDetails }.Where(part => !string.IsNullOrEmpty(part))) is { Length: > 0 } text ? text : null;
    public Uri? Link { get; }
    public string LinkText { get; init; } = "No working link listed";
    public bool HasLink => Link is not null;

    /// <summary>
    /// Whether the row offers the file's page. A ROM's page has nothing to read, so a ROM the app can download
    /// only offers it once a download has failed.
    /// </summary>
    public bool ShowsLink => HasLink && (_kind != InstallKind.Rom || !CanDownload || IsError);

    /// <summary>True when the file is on a site the app can sign in to.</summary>
    public bool CanDownload { get; }

    /// <summary>The other places the file can be had from.</summary>
    public IReadOnlyList<OtherPlace> OtherPlaces { get; }

    public bool HasOtherPlaces => OtherPlaces.Count > 0;

    /// <summary>For a file the app cannot download itself: the first place to look for it in a browser. Null when there is none.</summary>
    public OtherPlace? PlaceToLook => CanDownload ? null : HasLink ? new OtherPlace(LinkText, OpenCommand) : OtherPlaces.Count > 0 ? OtherPlaces[0] : null;

    public IAsyncRelayCommand OpenCommand { get; }
    public IAsyncRelayCommand DownloadCommand { get; }
    public IRelayCommand ConfirmChoicesCommand { get; }
    public IRelayCommand CancelChoicesCommand { get; }
    public IAsyncRelayCommand FixCommand { get; }
    public IAsyncRelayCommand ShowFolderCommand { get; }
    public ObservableCollection<FileChoice> Choices { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasStatus))]
    public partial string? Status { get; set; }

    public bool HasStatus => !string.IsNullOrEmpty(Status);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsLink))]
    public partial bool IsError { get; set; }

    [ObservableProperty]
    public partial bool IsWorking { get; set; }

    [ObservableProperty]
    public partial bool IsIndeterminate { get; set; }

    [ObservableProperty]
    public partial double Progress { get; set; }

    [ObservableProperty]
    public partial bool IsChoosing { get; set; }

    [ObservableProperty]
    public partial bool IsDone { get; set; }

    /// <summary>What the button under a failed download says, when the settings can put it right.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasFix))]
    public partial string? FixText { get; set; }

    public bool HasFix => !string.IsNullOrEmpty(FixText);

    /// <summary>
    /// Opens a page the app cannot download from itself (the maker's own site, say) in the user's browser, and
    /// waits for the file: what the browser fetches is offered for installing, under the name the table asks for.
    /// </summary>
    private async Task OpenAndWaitAsync(Uri page)
    {
        if (_kind is not { } kind)
        {
            await _services.OpenLink(page);
            return;
        }

        FixText = null;
        IsError = false;
        IsDone = false;
        await _services.Arrivals.WatchAsync(_game, page, kind, _romName);
        await _services.OpenLink(page);
        Status = "Opened in your browser. When the file lands in your Downloads folder, VPX Studio offers to install it at the bottom of the window.";
    }

    /// <summary>
    /// Opens a site's search for the ROM in the user's browser and waits for the file, as for any file handed
    /// to the browser.
    /// </summary>
    private async Task SearchAsync(SiteInfo site, Uri search)
    {
        if (_kind is not { } kind)
        {
            return;
        }

        FixText = null;
        IsError = false;
        IsDone = false;
        await _services.Arrivals.WatchAsync(_game, search, kind, _romName);
        await _services.OpenLink(search);
        Status = $"Opened {site.Name}'s search in your browser. When the file lands in your Downloads folder, VPX Studio offers to install it at the bottom of the window.";
    }

    /// <summary>
    /// Downloads a ROM from the first site that hands over a complete one. A site that has reached its daily limit,
    /// no longer has the file, or has one without its sound files is no reason to stop. The sites the
    /// user has a login for are asked first; one that only lets a browser in is the last resort.
    /// </summary>
    private async Task DownloadFromAnyAsync()
    {
        var pages = _sitePages
            .Select(page => (Page: page, Site: KnownSites.ForUrl(page)!))
            .OrderBy(place => place.Site.BrowserOnly ? 2 : _services.Accounts.Username(place.Site) is null ? 1 : 0)
            .ToList();
        var failures = new List<(Uri Page, SiteInfo Site, DownloadException Error)>();
        foreach (var (page, site) in pages.Where(place => !place.Site.BrowserOnly))
        {
            var gone = failures.Select(failure => failure.Site.Name).ToList();
            var error = await TryDownloadAsync(page, gone.Count == 0 ? null : $" It came from {site.Name}, because {string.Join(" and ", gone)} did not {(failures.Any(failure => failure.Error.Problem == DownloadProblem.Incomplete) ? "have a complete copy" : "hand it over")}.");
            if (error is null)
            {
                return;
            }

            failures.Add((page, site, error));
            if (error.Problem == DownloadProblem.NoTablesFolder)
            {
                ShowFailure(page, error);
                return;
            }
        }

        // A site that turned the file down says more than one that was never asked for want of a login. The
        // login is still what the user can do something about, so that is the button they get.
        var noLogin = failures.FirstOrDefault(failure => failure.Error.Problem == DownloadProblem.NeedsLogin);
        var refused = failures.FirstOrDefault(failure => failure.Error.Problem != DownloadProblem.NeedsLogin);
        var browser = pages.FirstOrDefault(place => place.Site.BrowserOnly);
        if (noLogin.Error is null && browser.Page is not null)
        {
            _handOffPage = browser.Page;
            await HandOffAsync();
            if (failures.Count > 0)
            {
                Status = $"{string.Join(" and ", failures.Select(failure => failure.Site.Name))} did not {(failures.Any(failure => failure.Error.Problem == DownloadProblem.Incomplete) ? "have a complete copy" : "hand it over")}, so {browser.Site.Name} is open in your browser. When the file lands in your Downloads folder, VPX Studio offers to install it at the bottom of the window.";
            }
        }
        else if (refused.Error is not null)
        {
            ShowFailure(refused.Page, refused.Error);
            if (noLogin.Error is not null)
            {
                Status = $"{refused.Error.Message} {noLogin.Site.Name} has this ROM too.";
                (FixText, _fixTab, _viaBrowser) = ($"Add your {noLogin.Site.Name} login", SettingsTab.Logins, false);
            }
        }
        else if (noLogin.Error is not null)
        {
            ShowFailure(noLogin.Page, noLogin.Error);
        }
    }

    private async Task DownloadAsync(Uri page)
    {
        if (await TryDownloadAsync(page) is { } error)
        {
            ShowFailure(page, error);
        }
    }

    /// <summary>Downloads and installs the file from one page. Returns what went wrong, or null when nothing did.</summary>
    /// <param name="page">The file's page.</param>
    /// <param name="remark">What to add to the row once the file is installed.</param>
    private async Task<DownloadException?> TryDownloadAsync(Uri page, string? remark = null)
    {
        if (_kind is not { } kind)
        {
            return null;
        }

        _handOffPage = page;
        if (KnownSites.ForUrl(page) is { BrowserOnly: true })
        {
            await HandOffAsync();
            return null;
        }

        IsDone = false;
        IsError = false;
        FixText = null;
        IsWorking = true;
        IsIndeterminate = true;
        Progress = 0;
        Status = "Starting…";
        var request = new DownloadRequest(_game, page, kind, _romName);
        var progress = new UiProgress(Show);
        try
        {
            // The whole download runs on workers; only what it reports comes back to the window.
            var report = await Task.Run(() => _services.Downloads.RunAsync(request, progress, ChooseAsync));
            _folder = report.Folder;

            // A table says in its script which ROM it wants; telling the user now saves a wrong download.
            var tables = report.Installed.Where(path => path.EndsWith(".vpx", StringComparison.OrdinalIgnoreCase)).ToList();
            var roms = kind == InstallKind.Table
                ? await Task.Run(() => tables.Select(VpxStudio.Core.Library.VpxFile.RequiredRom).OfType<string>().Distinct().ToList())
                : [];
            var needsNone = kind == InstallKind.Table && tables.Count > 0 && await Task.Run(() => tables.All(path =>
                VpxStudio.Core.Library.VpxFile.HasScript(path) && VpxStudio.Core.Library.VpxFile.Emulator(path) is null));
            string? main = null;
            var incomplete = kind == InstallKind.Rom && _romName is { } name && await Task.Run(() => _services.LacksSoundAsync(name, report.Folder))
                && (main = await AddMainRomAsync(name, report.Folder, progress)) is null;
            await _services.RefreshLibrary();
            if (incomplete)
            {
                return new DownloadException(DownloadProblem.Incomplete, $"The copy from {KnownSites.ForUrl(page)?.Name ?? page.Host} is missing sound files, so the game will be silent.");
            }

            IsDone = true;
            Status = $"{(report.HasNoTable ? "Saved" : "Installed")} in \"{Path.GetFileName(report.Folder)}\""
                + (report.Kept.Count switch
                {
                    0 => ".",
                    1 => ". One file of your own was kept as it was.",
                    var kept => $". {kept} files of your own were kept as they were.",
                })
                + (roms.Count > 0 ? $" It asks for the ROM file {string.Join(" or ", roms.Select(rom => rom + ".zip"))}." : "")
                + (needsNone ? " It needs no ROM." : "")
                + (report.Remark is { } said ? " " + said : "")
                + (main is null ? "" : $" The sound comes from {main}.zip, which was added beside it.")
                + remark;
            return null;
        }
        catch (OperationCanceledException)
        {
            Status = null;
            return null;
        }
        catch (DownloadException error)
        {
            return error;
        }
        finally
        {
            progress.Stop();
            IsWorking = false;
            IsChoosing = false;
            Choices.Clear();
        }
    }

    /// <summary>
    /// A split ROM has only what differs from the main ROM of its machine, and the emulator takes the rest from that
    /// one when it is in the same folder. Puts it there, and returns its name when the sound is complete with it.
    /// </summary>
    private async Task<string?> AddMainRomAsync(string rom, string folder, IProgress<DownloadStage> progress)
    {
        if (_services.Roms.Find(rom)?.Root is not { } main || main.Equals(rom, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        foreach (var place in _services.RomPages.PlacesFor(main, _services.Listed?.PagesForRom(main) ?? []))
        {
            if (!Uri.TryCreate(place, UriKind.Absolute, out var page) || KnownSites.ForUrl(page) is not { BrowserOnly: false })
            {
                continue;
            }

            try
            {
                var request = new DownloadRequest(_game, page, InstallKind.Rom, main) { Folder = folder };
                await Task.Run(() => _services.Downloads.RunAsync(request, progress, ChooseAsync));
                if (!await Task.Run(() => _services.LacksSoundAsync(rom, folder)))
                {
                    return main;
                }
            }
            catch (DownloadException)
            {
                // The next place may have it.
            }
        }

        return null;
    }

    private void ShowFailure(Uri page, DownloadException error)
    {
        _handOffPage = page;
        IsError = true;
        Status = error.Message + (error.Problem is DownloadProblem.Refused or DownloadProblem.Incomplete && HasOtherPlaces ? " Try another place for it, below." : "");
        _viaBrowser = error.Problem == DownloadProblem.BrowserCheck;
        (FixText, _fixTab) = error.Problem switch
        {
            DownloadProblem.BrowserCheck => ("Get it with your browser", SettingsTab.Logins),
            DownloadProblem.NeedsLogin when error.Site is { } site => ($"Add your {site.Name} login", SettingsTab.Logins),
            DownloadProblem.NoTablesFolder => ("Choose your Tables folder", SettingsTab.VisualPinball),
            _ => (null, SettingsTab.Logins),
        };
    }

    /// <summary>
    /// Opens the file's page in the user's browser. From there on the download is looked after at the bottom of
    /// the window, where it is offered for installing when it lands, also after the app has been closed and
    /// opened again.
    /// </summary>
    private async Task HandOffAsync()
    {
        if ((_handOffPage ?? Link) is not { } page || _kind is not { } kind)
        {
            return;
        }

        FixText = null;
        IsError = false;
        IsDone = false;
        await _services.Arrivals.WatchAsync(_game, page, kind, _romName);
        await _services.OpenLink(page);
        Status = "Handed to your browser. When the file lands in your Downloads folder, VPX Studio offers to install it at the bottom of the window.";
    }

    private void Show(DownloadStage stage)
    {
        switch (stage)
        {
            case DownloadStage.SigningIn signingIn:
                IsIndeterminate = true;
                Status = $"Signing in to {signingIn.Site.Name}…";
                break;
            case DownloadStage.Finding:
                IsIndeterminate = true;
                Status = "Finding the file…";
                break;
            case DownloadStage.Downloading downloading:
                IsIndeterminate = downloading.Total is not > 0;
                Progress = downloading.Total is > 0 ? (double)downloading.Received / downloading.Total.Value : 0;
                Status = downloading.Total is > 0
                    ? $"Downloading {downloading.FileName}: {Megabytes(downloading.Received)} of {Megabytes(downloading.Total.Value)} MB"
                    : $"Downloading {downloading.FileName}: {Megabytes(downloading.Received)} MB";
                break;
            case DownloadStage.Installing installing:
                IsIndeterminate = true;
                Status = $"Installing {installing.FileName}…";
                break;
        }
    }

    /// <summary>Asks which of several files to install. Called from a worker; the question is put on the window's thread.</summary>
    private async Task<IReadOnlyList<RemoteFile>> ChooseAsync(IReadOnlyList<RemoteFile> files)
    {
        var choice = new TaskCompletionSource<IReadOnlyList<RemoteFile>>(TaskCreationOptions.RunContinuationsAsynchronously);
        await Dispatcher.UIThread.InvokeAsync(() =>
        {
            _choice = choice;
            Choices.Clear();
            foreach (var file in files)
            {
                Choices.Add(new FileChoice(file));
            }

            IsWorking = false;
            IsChoosing = true;
            Status = "This page offers several files. Tick the ones to install.";
        });

        var picked = await choice.Task.ConfigureAwait(false);
        await Dispatcher.UIThread.InvokeAsync(() =>
        {
            IsChoosing = false;
            IsWorking = picked.Count > 0;
            IsIndeterminate = true;
        });
        return picked;
    }

    private static string Megabytes(long bytes) => (bytes / 1048576.0).ToString("0.0", System.Globalization.CultureInfo.CurrentCulture);

    /// <summary>Brings a download's reports to the window's thread, and drops any that arrive after it has ended.</summary>
    private sealed class UiProgress(Action<DownloadStage> show) : IProgress<DownloadStage>
    {
        private volatile bool _stopped;

        public void Report(DownloadStage value) => Dispatcher.UIThread.Post(() =>
        {
            if (!_stopped)
            {
                show(value);
            }
        });

        public void Stop() => _stopped = true;
    }
}
