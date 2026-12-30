using System.Buffers.Binary;
using System.Diagnostics;
using System.Net.Sockets;
using VpxStudio.Core.Recording;

namespace VpxStudio.Core.Tests;

public sealed class RecordingTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("vpxstudio-test-").FullName;
    private readonly string _log = Path.Combine(Path.GetTempPath(), $"vpxstudio-recording-{Guid.NewGuid():N}.log");

    public void Dispose()
    {
        Directory.Delete(_folder, recursive: true);
        File.Delete(_log);
    }

    [Fact]
    public void OnlyTheGamesOwnSoundsAreRecorded()
    {
        const string list = "Sink Input #58\n\tDriver: PipeWire\n\tProperties:\n\t\tapplication.name = \"Game\"\n\t\tapplication.process.id = \"41\"\n\nSink Input #61\n\tProperties:\n\t\tapplication.process.id = \"412\"\n\nSink Input #70\n\tProperties:\n\t\tapplication.process.id = \"41\"\n";
        Assert.Equal([58, 70], SoundTap.StreamsOf(list, "", 41));
        Assert.Equal([61], SoundTap.StreamsOf(list, "", 412));
        Assert.Empty(SoundTap.StreamsOf(list, "", 4));
        Assert.Empty(SoundTap.StreamsOf("", "", 41));

        // A program that plays through PipeWire itself: only the client says which process it is.
        const string sounds = "Sink Input #59\n\tDriver: PipeWire\n\tClient: 58\n\tProperties:\n\t\tnode.name = \"Game\"\n\nSink Input #63\n\tClient: 5\n";
        const string clients = "Client #5\n\tProperties:\n\t\tapplication.process.id = \"412\"\n\nClient #58\n\tProperties:\n\t\tapplication.process.id = \"41\"\n";
        Assert.Equal([59], SoundTap.StreamsOf(sounds, clients, 41));
        Assert.Equal([63], SoundTap.StreamsOf(sounds, clients, 412));
        Assert.Empty(SoundTap.StreamsOf(sounds, clients, 58));
    }

    [Fact]
    public void SilenceFillsWhatNeverCame()
    {
        // The first piece goes to where it belongs, however little is missing.
        Assert.Equal(900, SoundTap.Missing(1000, 0, 100));
        Assert.Equal(0, SoundTap.Missing(50, 0, 100));

        // After that, small unevenness is left alone and a real gap is not.
        Assert.Equal(0, SoundTap.Missing(5000, 4000, 500));
        Assert.Equal(43500, SoundTap.Missing(48000, 4000, 500));
    }

    [Fact]
    public void ARecordingIsNamedAfterItsTableAndReplacesNone()
    {
        var now = new DateTime(2026, 5, 4, 13, 2, 1);
        var first = GameRecorder.NameFor(_folder, "Night: Shift / Two?", now);
        Assert.Equal(Path.Combine(_folder, "Night_ Shift _ Two_ 2026-05-04 13-02-01.mp4"), first);
        File.WriteAllText(first, "");
        Assert.Equal(Path.Combine(_folder, "Night_ Shift _ Two_ 2026-05-04 13-02-01 (2).mp4"), GameRecorder.NameFor(_folder, "Night: Shift / Two?", now));
    }

    [Fact]
    public async Task TheKeyStartsAndStopsARecordingThatRunsAsLongAsTheGameDid()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux() && VideoEncoder.Find("ffmpeg") is not null && VideoEncoder.Find("ffprobe") is not null, "Needs ffmpeg on Linux.");
        var news = new List<RecordingNews>();
        using var recorder = GameRecorder.Open("/nowhere", "/nowhere/game", new RecordingOptions(_folder, 67, 1080, RecordingQuality.High), "Night Shift", one => { lock (news) { news.Add(one); } }, _log)!;
        Assert.False(recorder.IsConnected);
        using (var game = Connect(recorder))
        {
            Assert.Equal((0, 1080, 67), Order(game));

            // A press that went to another window is handed to the game, which answers as if it had been its own.
            await Until(() => recorder.IsConnected);
            recorder.Press();
            Assert.Equal(-1, Order(game).Rate);

            // What is known about the keyboard is only written down.
            Send(game, 0x33585056, 3, 0, []);
            await Until(() => File.ReadAllText(_log).Contains("another window has it, no key yet", StringComparison.Ordinal));

            // A picture that can't be recorded is said to be one.
            Send(game, 0x32585056, 0, 0, []);
            await Until(() => news.Count == 1);
            Assert.Equal(RecordingState.Failed, news[0].State);

            Send(game, 0x32585056, 1, 0, []);
            Assert.Equal(60, Order(game).Rate);

            // Only every fourth frame gets through, for a second.
            var clock = Stopwatch.StartNew();
            while (clock.ElapsedMilliseconds < 1000)
            {
                Send(game, 0x31585056, 64, 48, new byte[64 * 48 * 3 / 2]);
                await Task.Delay(64, TestContext.Current.CancellationToken);
            }

            Send(game, 0x32585056, 1, 0, []);
            Assert.Equal(0, Order(game).Rate);
        }

        await recorder.CompleteAsync();
        Assert.Equal([RecordingState.Failed, RecordingState.Started, RecordingState.Stopped, RecordingState.Saved], news.Select(one => one.State));
        Assert.True(recorder.IsConnected);
        Assert.Contains("The key was pressed. The picture can not be recorded.", File.ReadAllText(_log));
        Assert.EndsWith("The table was closed.", File.ReadAllText(_log).TrimEnd());
        Assert.Equal(news[^1].Text, Assert.Single(Directory.GetFiles(_folder)));
        Assert.InRange(await Seconds(news[^1].Text!), 0.95, 1.5);
    }

    [Fact]
    public async Task AGameThatNeverLoadedTheRecorderIsWrittenDown()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Linux only.");
        using var recorder = GameRecorder.Open("/nowhere", "/nowhere/game", new RecordingOptions(_folder, 67, 1080, RecordingQuality.High), "Night Shift", _ => { }, _log)!;
        await recorder.CompleteAsync();
        Assert.False(recorder.IsConnected);
        Assert.EndsWith("Visual Pinball never loaded the recorder.", File.ReadAllText(_log).TrimEnd());
    }

    [Fact]
    public async Task ARecordingThatWasCutOffIsFinishedLater()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux() && VideoEncoder.Find("ffmpeg") is not null && VideoEncoder.Find("ffprobe") is not null, "Needs ffmpeg on Linux.");
        var part = Path.Combine(_folder, "Night Shift.part.mkv");
        Assert.Null(VideoEncoder.Run(["-f", "lavfi", "-i", "testsrc=s=64x48:r=60:d=1", part], TimeSpan.FromSeconds(20)));
        File.WriteAllBytes(Path.Combine(_folder, "Night Shift.1.part.s16"), new byte[48000 * 4]);

        // It can still be growing.
        GameRecorder.Recover(_folder);
        Assert.True(File.Exists(part));

        File.SetLastWriteTimeUtc(part, DateTime.UtcNow.AddMinutes(-5));
        GameRecorder.Recover(_folder);
        var file = Assert.Single(Directory.GetFiles(_folder));
        Assert.Equal("Night Shift.mp4", Path.GetFileName(file));
        Assert.InRange(await Seconds(file), 0.9, 1.1);
    }

    /// <summary>With the recorder and tests/RecordedGame.c, which the CI builds: neither is part of a plain build.</summary>
    [Fact]
    public async Task OnWindowsAGameIsRecordedFromOutside()
    {
        var folder = Environment.GetEnvironmentVariable("VPXSTUDIO_RECORDER");
        Assert.SkipUnless(OperatingSystem.IsWindows() && folder is not null, "Needs the recorder and a game on Windows.");
        var videos = Environment.GetEnvironmentVariable("VPXSTUDIO_RECORDINGS") ?? _folder;
        var program = Path.Combine(folder, "RecordedGame.exe");
        var news = new List<RecordingNews>();
        using var recorder = GameRecorder.Open(folder, program, new RecordingOptions(videos, 66, 1080, RecordingQuality.High), "Night Shift", one => { lock (news) { news.Add(one); } }, _log)!;
        Assert.False(recorder.IsConnected);
        using (var game = Process.Start(new ProcessStartInfo(program) { UseShellExecute = false })!)
        {
            await game.WaitForExitAsync(TestContext.Current.CancellationToken);
        }

        await recorder.CompleteAsync();
        var log = File.ReadAllText(_log);
        TestContext.Current.SendDiagnosticMessage(log);
        File.WriteAllText(Path.Combine(videos, "log.txt"), log);
        Assert.True(news.Select(one => one.State).SequenceEqual(
            [RecordingState.Started, RecordingState.Stopped, RecordingState.Saved, RecordingState.Started, RecordingState.Stopped, RecordingState.Saved]), log);
        Assert.Contains("The picture is 640 x 360", log, StringComparison.Ordinal);

        // How soon a recording begins depends on the computer. The file has to be as long as the recording was.
        var lengths = System.Text.RegularExpressions.Regex.Matches(log, @"([0-9.]+) seconds, ").Select(match => double.Parse(match.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture)).ToList();
        Assert.Equal(2, lengths.Count);
        Assert.InRange(lengths[0], 3, 5.5);
        Assert.InRange(lengths[1], 1, 3.5);
        Assert.Equal(lengths[0], SecondsOf(news[2].Text!), 0.15);
        Assert.Equal(lengths[1], SecondsOf(news[5].Text!), 0.15);
    }

    [Fact]
    public async Task ARecorderThatFindsNoGameEndsWithIt()
    {
        var folder = Environment.GetEnvironmentVariable("VPXSTUDIO_RECORDER");
        Assert.SkipUnless(OperatingSystem.IsWindows() && folder is not null, "Needs the recorder on Windows.");
        using var recorder = GameRecorder.Open(folder, "nowhere.exe", new RecordingOptions(_folder, 66, 1080, RecordingQuality.High), "Night Shift", _ => { }, _log)!;
        await recorder.CompleteAsync();
        Assert.False(recorder.IsConnected);
        Assert.EndsWith("the game's window was never found.", File.ReadAllText(_log).TrimEnd());
    }

    /// <summary>The length in an MP4 file's own header.</summary>
    private static double SecondsOf(string file)
    {
        var bytes = File.ReadAllBytes(file);
        var at = bytes.AsSpan().LastIndexOf("mvhd"u8) + 4;
        var isLong = bytes[at] == 1;
        var scale = BinaryPrimitives.ReadUInt32BigEndian(bytes.AsSpan(at + (isLong ? 20 : 12)));
        return (isLong ? BinaryPrimitives.ReadUInt64BigEndian(bytes.AsSpan(at + 24)) : BinaryPrimitives.ReadUInt32BigEndian(bytes.AsSpan(at + 16))) / (double)scale;
    }

    private static async Task Until(Func<bool> isSo)
    {
        for (var tries = 0; tries < 500 && !isSo(); tries++)
        {
            await Task.Delay(20, TestContext.Current.CancellationToken);
        }
    }

    private static async Task<double> Seconds(string file)
    {
        using var process = Process.Start(new ProcessStartInfo("ffprobe", ["-v", "error", "-show_entries", "format=duration", "-of", "csv=p=0", file]) { RedirectStandardOutput = true })!;
        return double.Parse(await process.StandardOutput.ReadToEndAsync(TestContext.Current.CancellationToken), System.Globalization.CultureInfo.InvariantCulture);
    }

    private static Socket Connect(GameRecorder recorder)
    {
        var socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified) { ReceiveTimeout = 20000 };
        socket.Connect(new UnixDomainSocketEndPoint(recorder.Variables["VPXSTUDIO_RECORD"]));
        return socket;
    }

    private static (int Rate, int Lines, int Key) Order(Socket game)
    {
        var order = new byte[12];
        for (var at = 0; at < order.Length;)
        {
            at += game.Receive(order, at, order.Length - at, SocketFlags.None) is > 0 and var read ? read : throw new EndOfStreamException();
        }

        return (BitConverter.ToInt32(order), BitConverter.ToInt32(order, 4), BitConverter.ToInt32(order, 8));
    }

    private static void Send(Socket game, uint kind, int width, int height, byte[] bytes)
    {
        var header = new byte[32];
        BinaryPrimitives.WriteUInt32LittleEndian(header, kind);
        BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(4), width);
        BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(8), height);
        BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(12), bytes.Length);
        BinaryPrimitives.WriteInt64LittleEndian(header.AsSpan(16), Stopwatch.GetTimestamp());
        game.Send(header);
        if (bytes.Length > 0)
        {
            game.Send(bytes);
        }
    }
}
