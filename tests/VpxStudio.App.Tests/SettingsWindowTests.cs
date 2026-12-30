using Avalonia.Controls;
using Avalonia.Headless;
using VpxStudio.App.Services;
using VpxStudio.App.Views;
using VpxStudio.Core.Sites;
using VpxStudio.Tests.Shared;

namespace VpxStudio.App.Tests;

public sealed class SettingsWindowTests
{
    /// <summary>The panels that hold a site's login, in order. The tab has other panels too.</summary>
    private static List<Border> Panels(SettingsWindow window) =>
        window.Shown<Border>("panel").Where(panel => panel.Shown<Button>("accent").Any(button => button.Content as string == "Sign in")).ToList();

    private static void Type(SettingsWindow window, TextBox box, string text)
    {
        box.Focus();
        box.SelectAll();
        window.KeyTextInput(text);
        Ui.Pump(0.05);
    }

    private static string Status(Border panel) => panel.Shown<TextBlock>("status").Single().Text ?? "";

    [Fact]
    public Task TheLoginsTabListsEverySiteAndSaysWherePasswordsAreKept() => Ui.Run(() =>
    {
        using var rig = new Rig(_ => Task.FromResult(Rig.Catalog(1)));
        var window = rig.OpenSettings();

        Assert.Equal(0, window.FindControl<TabControl>("Tabs")!.SelectedIndex);
        Assert.Equal(["Logins", "Visual Pinball", "Achievements", "Recording", "VPX Studio"], window.All<TabItem>().Select(tab => tab.Header as string));
        var texts = window.ShownTexts();
        Assert.Contains("VPUniverse", texts);
        Assert.DoesNotContain("VPForums", texts);
        Assert.Contains("Pinball Nirvana", texts);
        Assert.Equal(3, Panels(window).Count);
        Assert.Contains("ScreenScraper", texts);
        Assert.All(Panels(window), panel => Assert.Equal("Not set up.", Status(panel)));
        Assert.StartsWith("No system password store was found", window.FindControl<TextBlock>("SecretsNote")!.Text);
    });

    [Fact]
    public Task SigningInSavesTheLoginAndAWrongPasswordIsExplainedInTheSitesWords() => Ui.Run(() =>
    {
        using var rig = new Rig(_ => Task.FromResult(Rig.Catalog(1)));
        var window = rig.OpenSettings();
        var panel = Panels(window)[0];
        var boxes = panel.Shown<TextBox>("field");
        var signIn = panel.Shown<Button>("accent").Single();

        Type(window, boxes[0], StandInSite.Member);
        Type(window, boxes[1], "wrong");
        Ui.Click(window, signIn);
        Assert.True(Ui.PumpUntil(() => Status(panel) == "The display name or password was incorrect."), Status(panel));
        Assert.Contains("error", panel.Shown<TextBlock>("status").Single().Classes);
        Assert.Null(rig.Services.Accounts.Username(KnownSites.VpUniverse));

        Type(window, boxes[1], StandInSite.Password);
        Ui.Click(window, signIn);
        Assert.True(Ui.PumpUntil(() => Status(panel) == "Signed in. Your login is saved."), Status(panel));
        Assert.Equal(StandInSite.Member, rig.Services.Accounts.Username(KnownSites.VpUniverse));
        Assert.True(rig.Services.Accounts.IsSignedIn(KnownSites.VpUniverse));

        // The password is not left on screen, and the box says it is kept.
        Assert.Equal("", boxes[1].Text);
        Assert.Equal("Saved. Type a new one to change it.", boxes[1].PlaceholderText);

        // The other sites are untouched.
        Assert.Equal("Not set up.", Status(Panels(window)[1]));

        Ui.Click(window, panel.Shown<Button>("link").Single(button => button.Content as string == "Remove"));
        Assert.True(Ui.PumpUntil(() => Status(panel) == "Login removed."), Status(panel));
        Assert.Equal("", boxes[0].Text);
        Assert.Null(rig.Services.Accounts.Username(KnownSites.VpUniverse));
        Assert.False(rig.Services.Accounts.IsSignedIn(KnownSites.VpUniverse));
    });

    [Fact]
    public Task AScreenScraperLoginIsCheckedAndSaysHowMuchTheAccountMayDoAtOnce() => Ui.Run(() =>
    {
        using var rig = new Rig(_ => Task.FromResult(Rig.Catalog(1)));
        rig.Host.Answer = uri => uri.Host != "www.screenscraper.fr" ? null
            : uri.Query.Contains("sspassword=right", StringComparison.Ordinal)
                ? new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new StringContent("""{ "response": { "ssuser": { "maxthreads": "6" } } }""") }
                : new HttpResponseMessage(System.Net.HttpStatusCode.Forbidden) { Content = new StringContent("Erreur de login : Verifier les identifiants utilisateurs !") };
        var window = rig.OpenSettings();
        var panel = Panels(window)[2];
        var boxes = panel.Shown<TextBox>("field");
        var signIn = panel.Shown<Button>("accent").Single();

        Type(window, boxes[0], "ada");
        Type(window, boxes[1], "wrong");
        Ui.Click(window, signIn);
        Assert.True(Ui.PumpUntil(() => Status(panel) == "ScreenScraper did not accept that member name and password."), Status(panel));

        Type(window, boxes[1], "right");
        Ui.Click(window, signIn);
        Assert.True(Ui.PumpUntil(() => Status(panel) == "Signed in. Your login is saved. Your account can download 6 things at once, and VPX Studio will."), Status(panel));
        MachineSettingsWindowTests.Picture(window, "login");
        Assert.DoesNotContain("right", File.ReadAllText(rig.SettingsFile), StringComparison.Ordinal);
    });

    [Fact]
    public Task ASavedLoginShowsWhenTheSettingsAreOpenedAgain() => Ui.Run(() =>
    {
        using var rig = new Rig(_ => Task.FromResult(Rig.Catalog(1)));
        rig.LogIn(KnownSites.PinballNirvana);

        var window = rig.OpenSettings();

        var panel = Panels(window)[1];
        Assert.Equal(StandInSite.Member, panel.Shown<TextBox>("field")[0].Text);
        Assert.Equal("", panel.Shown<TextBox>("field")[1].Text);
        Assert.Equal("Signed in.", Status(panel));
    });

    [Fact]
    public Task ABrowserCheckIsExplainedInsteadOfBlamingThePassword() => Ui.Run(() =>
    {
        using var rig = new Rig(_ => Task.FromResult(Rig.Catalog(1)));
        rig.Sites[SiteId.PinballNirvana].BrowserCheck = true;
        var window = rig.OpenSettings();
        var panel = Panels(window)[1];

        Type(window, panel.Shown<TextBox>("field")[0], StandInSite.Member);
        Type(window, panel.Shown<TextBox>("field")[1], StandInSite.Password);
        Ui.Click(window, panel.Shown<Button>("accent").Single());

        Assert.True(Ui.PumpUntil(() => Status(panel).StartsWith("Pinball Nirvana asked for a browser check", StringComparison.Ordinal)), Status(panel));
        Assert.Null(rig.Services.Accounts.Username(KnownSites.PinballNirvana));
    });

    [Fact]
    public Task TheVisualPinballTabShowsTheTablesFolderAndSaysWhenATypedOneDoesNotExist() => Ui.Run(() =>
    {
        using var rig = new Rig(_ => Task.FromResult(Rig.Catalog(1)));
        var window = rig.OpenSettings(SettingsTab.VisualPinball);

        Assert.Equal(1, window.FindControl<TabControl>("Tabs")!.SelectedIndex);
        var box = window.FindControl<TextBox>("TablesFolderBox")!;
        var note = window.FindControl<TextBlock>("FolderNote")!;
        Assert.Equal(rig.Tables, box.Text);
        Assert.True(Ui.PumpUntil(() => note.Text == "Downloads are installed here, each table in a folder of its own."), note.Text);

        Type(window, box, Path.Combine(rig.Tables, "nowhere"));
        Assert.True(Ui.PumpUntil(() => note.Text == "This folder does not exist."), note.Text);
        Assert.Contains("error", note.Classes);
        Assert.True(Ui.PumpUntil(() => rig.Settings.Read(settings => settings.TablesFolder) == Path.Combine(rig.Tables, "nowhere")));
    });
}

public sealed class DownloadsFolderSettingTests
{
    [Fact]
    public Task TheWatchedFolderIsTheSystemsUnlessAnotherIsChosen() => Ui.Run(() =>
    {
        using var rig = new Rig(_ => Task.FromResult(Rig.Catalog(1)));
        var window = rig.OpenSettings();
        var box = window.FindControl<TextBox>("DownloadsBox")!;
        var note = window.FindControl<TextBlock>("DownloadsNote")!;

        Assert.Equal("", box.Text);
        Assert.True(Ui.PumpUntil(() => note.Text == $"Left empty, VPX Studio watches your system's Downloads folder: {rig.Downloads}"), note.Text);
        Assert.Equal(rig.Downloads, rig.Services.DownloadsFolder());

        var other = Directory.CreateDirectory(Path.Combine(rig.Tables, "..", "Saved by my browser")).FullName;
        box.Focus();
        Avalonia.Headless.HeadlessWindowExtensions.KeyTextInput(window, other);
        Assert.True(Ui.PumpUntil(() => note.Text == "VPX Studio watches this folder when a site hands a download to your browser."), note.Text);
        Assert.True(Ui.PumpUntil(() => rig.Services.DownloadsFolder() == other));

        box.Text = Path.Combine(other, "missing");
        Assert.True(Ui.PumpUntil(() => note.Text == "This folder does not exist."), note.Text);
        Assert.Contains("error", note.Classes);

        box.Text = "";
        Assert.True(Ui.PumpUntil(() => rig.Services.DownloadsFolder() == rig.Downloads));
    });
}

public sealed class StartupTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("vpxstudio-uitest-").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Fact]
    public void AProfileSetAsideKeepsToItsOwnFolderAndAwayFromTheSystemsPasswords()
    {
        var paths = new AppPaths(Path.Combine(_root, "config"), Path.Combine(_root, "cache")) { Isolated = true };

        var services = Program.BuildServices(paths);
        using var accounts = services.Accounts;

        // Nothing is taken from the Visual Pinball install on this computer, and no keyring is asked.
        Assert.Null(services.Settings.Current.TablesFolder);
        Assert.False(accounts.Secrets.Remembers);
        Assert.All(KnownSites.All, site => Assert.Null(accounts.Username(site)));

        services.Settings.Update(settings => settings.TablesFolder = "/somewhere");
        Assert.Equal("/somewhere", Program.BuildServices(paths).Settings.Current.TablesFolder);
        Assert.Equal([Path.Combine(_root, "config")], Directory.GetDirectories(_root));
    }
}
