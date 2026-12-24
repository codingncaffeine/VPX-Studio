using VpxStudio.Core.Sites;
using VpxStudio.Tests.Shared;

namespace VpxStudio.Core.Tests;

public sealed class SiteTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("vpxstudio-test-").FullName;

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    public static TheoryData<SiteId> EverySite => [SiteId.VpUniverse, SiteId.VpForums, SiteId.PinballNirvana];

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private (StandInSite Site, SiteSession Session) Visit(SiteId id)
    {
        var info = KnownSites.All.Single(site => site.Id == id);
        var site = new StandInSite(info);
        site.Files[7] = [("sample_l4.zip", StandInSite.Bytes("rom bytes"))];
        return (site, new SiteSession(info, site, Path.Combine(_root, "logs")));
    }

    [Theory]
    [MemberData(nameof(EverySite))]
    public async Task SigningInWithTheRightLoginWorksAndSaysWhoIsAsking(SiteId id)
    {
        var (site, session) = Visit(id);

        var result = await session.SignInAsync(StandInSite.Member, StandInSite.Password, Cancel);

        Assert.Equal(SignInOutcome.SignedIn, result.Outcome);
        Assert.True(session.IsSignedIn);
        Assert.Equal(1, site.SignIns);
        Assert.All(site.UserAgents, agent => Assert.Equal(SiteHttp.UserAgent, agent));
    }

    [Theory]
    [InlineData(SiteId.VpUniverse, "The display name or password was incorrect.")]
    [InlineData(SiteId.VpForums, "Username or password incorrect.")]
    [InlineData(SiteId.PinballNirvana, "Incorrect password. Please try again.")]
    public async Task AWrongPasswordIsRefusedInTheSitesOwnWords(SiteId id, string message)
    {
        var (_, session) = Visit(id);

        var result = await session.SignInAsync(StandInSite.Member, "wrong", Cancel);

        Assert.Equal(SignInOutcome.Refused, result.Outcome);
        Assert.Equal(message, result.Message);
        Assert.False(session.IsSignedIn);
    }

    [Theory]
    [MemberData(nameof(EverySite))]
    public async Task AFilesPageLeadsToTheFileOnceSignedIn(SiteId id)
    {
        var (site, session) = Visit(id);
        await session.SignInAsync(StandInSite.Member, StandInSite.Password, Cancel);

        var resolution = await session.ResolveAsync(site.Page(7), Cancel);

        Assert.NotNull(resolution.File);
        Assert.Equal("sample_l4.zip", resolution.File.FileName);
        var path = await SiteSession.SaveAsync(resolution.File, Path.Combine(_root, "work"), null, Cancel);
        Assert.Equal("rom bytes", File.ReadAllText(path));
    }

    [Theory]
    [MemberData(nameof(EverySite))]
    public async Task WithoutSigningInTheSiteAsksForIt(SiteId id)
    {
        var (site, session) = Visit(id);

        var error = await Assert.ThrowsAsync<SiteException>(() => session.ResolveAsync(site.Page(7), Cancel));

        Assert.Equal(SiteProblem.NotSignedIn, error.Problem);
    }

    [Theory]
    [MemberData(nameof(EverySite))]
    public async Task ABrowserCheckIsReportedAsOne(SiteId id)
    {
        var (site, session) = Visit(id);
        site.BrowserCheck = true;

        var result = await session.SignInAsync(StandInSite.Member, StandInSite.Password, Cancel);
        var error = await Assert.ThrowsAsync<SiteException>(() => session.ResolveAsync(site.Page(7), Cancel));

        Assert.Equal(SignInOutcome.BrowserCheck, result.Outcome);
        Assert.Contains("browser check", result.Message);
        Assert.Equal(SiteProblem.BrowserCheck, error.Problem);
    }

    [Fact]
    public async Task APageOfferingSeveralFilesGivesAChoiceWithTheFilesNames()
    {
        var (site, session) = Visit(SiteId.VpUniverse);
        site.Files[9] = [("Sample Table 1.0.zip", StandInSite.Bytes("one")), ("Sample Table 1.0 VR.zip", StandInSite.Bytes("two"))];
        await session.SignInAsync(StandInSite.Member, StandInSite.Password, Cancel);

        var resolution = await session.ResolveAsync(site.Page(9), Cancel);

        Assert.Null(resolution.File);
        Assert.Equal(["Sample Table 1.0.zip 3 bytes Download", "Sample Table 1.0 VR.zip 3 bytes Download"], resolution.Choices.Select(choice => choice.Label));

        var second = await session.ResolveAsync(resolution.Choices[1].Uri, Cancel);
        Assert.Equal("Sample Table 1.0 VR.zip", second.File!.FileName);
        Assert.Equal("two", File.ReadAllText(await SiteSession.SaveAsync(second.File, Path.Combine(_root, "work"), null, Cancel)));
    }

    [Fact]
    public async Task APageWithNoDownloadSaysSoAndKeepsThePageForLookingAt()
    {
        var (site, session) = Visit(SiteId.VpUniverse);
        site.Files[3] = [];
        await session.SignInAsync(StandInSite.Member, StandInSite.Password, Cancel);

        var error = await Assert.ThrowsAsync<SiteException>(() => session.ResolveAsync(site.Page(3), Cancel));

        Assert.Equal(SiteProblem.NoDownload, error.Problem);
        Assert.Contains("no longer offered", File.ReadAllText(Path.Combine(_root, "logs", "vpuniverse-last-page.html")));
        Assert.Contains("no download link found; status 200; type text/html; address https://vpuniverse.com/files/file/3-sample/", File.ReadAllText(Path.Combine(_root, "logs", "downloads.log")));
    }

    [Fact]
    public async Task ADailyLimitIsReportedInTheSitesOwnWords()
    {
        var (site, session) = Visit(SiteId.VpUniverse);
        await session.SignInAsync(StandInSite.Member, StandInSite.Password, Cancel);
        site.DailyLimitReached = true;

        var error = await Assert.ThrowsAsync<SiteException>(() => session.ResolveAsync(site.Page(7), Cancel));

        Assert.Equal(SiteProblem.Refused, error.Problem);
        Assert.Equal(
            "VPUniverse would not hand over this file. It says: Sorry, you aren't permitted to download this file. You may only download 25 files per day. You will be able to download this file after 12/25/26 10:04 AM.",
            error.Message);

        // The next day the same page has its button again.
        site.DailyLimitReached = false;
        Assert.NotNull((await session.ResolveAsync(site.Page(7), Cancel)).File);
    }

    [Theory]
    [InlineData("../../outside.zip", "outside.zip")]
    [InlineData("C:\\Users\\me\\table?.zip", "table.zip")]
    [InlineData("..", "download")]
    public async Task AFileNameFromTheSiteIsReducedToAPlainName(string sent, string saved)
    {
        var (site, session) = Visit(SiteId.VpUniverse);
        site.SendAs = sent;
        await session.SignInAsync(StandInSite.Member, StandInSite.Password, Cancel);

        var resolution = await session.ResolveAsync(site.Page(7), Cancel);
        var path = await SiteSession.SaveAsync(resolution.File!, Path.Combine(_root, "work"), null, Cancel);

        Assert.Equal(Path.Combine(_root, "work", saved), path);
    }

    [Fact]
    public void LinksAreMatchedToTheirSites()
    {
        Assert.Equal(KnownSites.VpForums, KnownSites.ForUrl(new Uri("https://www.vpforums.org/index.php?app=downloads&showfile=1")));
        Assert.Equal(KnownSites.VpUniverse, KnownSites.ForUrl(new Uri("https://vpuniverse.com/files/file/1-x/")));
        Assert.Equal(KnownSites.PinballNirvana, KnownSites.ForUrl(new Uri("https://pinballnirvana.com/forums/resources/x.1/")));
        Assert.Null(KnownSites.ForUrl(new Uri("https://notvpuniverse.com/files/file/1-x/")));
        Assert.Null(KnownSites.ForUrl(new Uri("https://example.org/")));
    }
}
