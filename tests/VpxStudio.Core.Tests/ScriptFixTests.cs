using System.Net;
using System.Security.Cryptography;
using System.Text;
using VpxStudio.Core.Library;
using VpxStudio.Tests.Shared;

namespace VpxStudio.Core.Tests;

public sealed class ScriptFixTests : IDisposable
{
    private const string Address = "https://raw.githubusercontent.com/someone/scripts/fixed.vbs";
    private static readonly string Script = TableFile.ScriptFor("smpl_100");
    private static readonly byte[] Fixed = Encoding.UTF8.GetBytes(Script + "' corrected\r\n");

    private readonly string _root = Directory.CreateTempSubdirectory("vpxstudio-fix-").FullName;

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private static string Sum(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));

    private string Table(string script)
    {
        var path = Path.Combine(_root, "sample", "Sample Table.vpx");
        TableFile.Write(path, script);
        return path;
    }

    private static Task<ScriptFixes> List(string address = Address, string? script = null) => ScriptFixes.LoadAsync(new MemoryStream(Encoding.UTF8.GetBytes($$"""
        [ { "file": "a.vbs", "sha256": "", "patched": { "sha256": "{{Sum(Fixed)}}", "url": "{{address}}" } },
          { "file": "b.vbs", "sha256": "{{Sum(Encoding.Latin1.GetBytes(script ?? Script))}}", "patched": { "sha256": "{{Sum(Fixed)}}", "url": "{{address}}" } },
          { "file": "c.vbs", "sha256": "{{Sum(Encoding.Latin1.GetBytes(script ?? Script))}}", "patched": { "sha256": "{{Sum([])}}", "url": "{{address}}2" } },
          { "file": "d.vbs", "sha256": "{{new string('0', 64)}}" } ]
        """)), Cancel);

    private sealed class Host(byte[]? body) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(body is null ? new HttpResponseMessage(HttpStatusCode.NotFound) : new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(body) });
    }

    private LocalTable Scanned() => TableScanner.Scan(_root).Single();

    [Fact]
    public async Task AFixIsOfferedForTheScriptItWasMadeFromAndPutBesideTheTable()
    {
        var path = Table(Script);
        var before = File.ReadAllBytes(path);
        var fixes = await List();
        Assert.Equal(1, fixes.Count);
        var fix = ReadyCheck.Look(null, Scanned(), RomCatalog.Empty, fixes).Fix;
        Assert.Equal(new ScriptFix(new Uri(Address), Sum(Fixed)), fix);

        await ScriptFixes.InstallAsync(new HttpClient(new Host(Fixed)), path, fix!, Cancel);

        Assert.Equal(before, File.ReadAllBytes(path));
        Assert.StartsWith(Encoding.UTF8.GetString(Fixed), File.ReadAllText(Path.ChangeExtension(path, ".vbs")), StringComparison.Ordinal);
        Assert.False(TableScript.IsOutdated(path));
        Assert.DoesNotContain(ReadyIssue.ScriptFix, ReadyCheck.Look(null, Scanned(), RomCatalog.Empty, fixes).Issues);

        // Another ROM chosen afterwards goes on top of the correction.
        TableScript.UseRom(path, "smpl_200", DateTimeOffset.Now);
        var script = File.ReadAllText(Path.ChangeExtension(path, ".vbs"));
        Assert.Contains("' corrected", script, StringComparison.Ordinal);
        Assert.Equal("smpl_200", VpxFile.RequiredRom(path));
        Assert.Equal(2, script.Split("' Written by VPX Studio").Length);
        Assert.False(TableScript.IsOutdated(path));
    }

    [Fact]
    public async Task AnotherScriptOrAnAddressElsewhereGetsNoFix()
    {
        Table(Script + "' changed by its author\r\n");
        Assert.Null((await List()).For(Scanned()));
        Assert.Equal(0, (await List("https://scripts.example/fixed.vbs")).Count);
        Assert.Equal(0, (await List("http://raw.githubusercontent.com/fixed.vbs")).Count);
    }

    [Theory]
    [InlineData("something else")]
    [InlineData(null)]
    public async Task ADownloadThatIsNotTheFixChangesNothing(string? body)
    {
        var path = Table(Script);
        var http = new HttpClient(new Host(body is null ? null : Encoding.UTF8.GetBytes(body)));

        await Assert.ThrowsAsync<InvalidOperationException>(() => ScriptFixes.InstallAsync(http, path, new ScriptFix(new Uri(Address), Sum(Fixed)), Cancel));

        Assert.Equal([path], Directory.GetFiles(Path.GetDirectoryName(path)!));
    }

    [Fact]
    public async Task AFixIsUsedWhateverLineEndsItIsSentWith()
    {
        // One of these letters is a line end in some alphabets, and has to stay as it is.
        var listed = Encoding.Latin1.GetBytes(Script + "' corrected \u0085 \u00e9\r\n");
        var sent = Encoding.Latin1.GetBytes(Encoding.Latin1.GetString(listed).Replace("\r\n", "\n", StringComparison.Ordinal));
        Assert.NotEqual(listed.Length, sent.Length);
        var path = Table(Script);
        await ScriptFixes.InstallAsync(new HttpClient(new Host(sent)), path, new ScriptFix(new Uri(Address), Sum(listed)), Cancel);
        Assert.StartsWith(Encoding.Latin1.GetString(listed), Encoding.Latin1.GetString(File.ReadAllBytes(Path.ChangeExtension(path, ".vbs"))), StringComparison.Ordinal);
    }
}
