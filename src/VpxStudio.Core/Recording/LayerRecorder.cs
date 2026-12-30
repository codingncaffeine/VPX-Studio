using System.Buffers.Binary;
using System.Diagnostics;
using System.Net.Sockets;

namespace VpxStudio.Core.Recording;

/// <summary>
/// The recorder for Linux. A small library that Visual Pinball loads with its graphics hands over the frames and tells of
/// the key, and ffmpeg makes the video.
/// </summary>
internal sealed class LayerRecorder : GameRecorder
{
    private const string Library = "vpxstudio-record.so", Manifest = "vpxstudio-record.json", Layer = "VK_LAYER_VPXSTUDIO_record";
    private const int FramesPerSecond = 60, HeaderLength = 32, LargestFrame = 4096 * 4320 * 3 / 2;
    private const uint Frame = 0x31585056, KeyPress = 0x32585056, KeyboardState = 0x33585056;
    private const int SocketLevel = 1, PeerCredentials = 17;

    private readonly string _folder;
    private readonly Socket _listener;
    private readonly Task _following;
    private readonly List<Task> _saving = [];
    private Socket? _game;
    private GameVideo? _video;
    private bool _isWanted, _isTold, _nvenc;
    private long _asked;
    private int _processId;
    private byte[] _buffer = [];

    public LayerRecorder(string source, RecordingOptions options, string table, Action<RecordingNews> tell, string? log) : base(options, table, tell, log)
    {
        // A folder of the user's own, so that nobody else can connect.
        _folder = Directory.CreateTempSubdirectory("vpxstudio-").FullName;
        var address = Path.Combine(_folder, "record");
        _listener = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        _listener.Bind(new UnixDomainSocketEndPoint(address));
        _listener.Listen(1);
        var layers = Environment.GetEnvironmentVariable("VK_INSTANCE_LAYERS");
        var folders = Environment.GetEnvironmentVariable("VK_ADD_LAYER_PATH");
        Variables = new Dictionary<string, string>
        {
            ["VPXSTUDIO_RECORD"] = address,
            ["VK_ADD_LAYER_PATH"] = string.IsNullOrEmpty(folders) ? source : source + ":" + folders,
            ["VK_INSTANCE_LAYERS"] = string.IsNullOrEmpty(layers) ? Layer : Layer + ":" + layers,
        };
        _following = Task.Factory.StartNew(Follow, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
    }

    public override string WhyNot => "Visual Pinball didn't load the recorder";

    public static bool IsIn(string folder) => File.Exists(Path.Combine(folder, Library)) && File.Exists(Path.Combine(folder, Manifest));

    public override async Task CompleteAsync()
    {
        // The game's end of the connection is closed by now. Without one there never was a connection, and nobody waits for it any longer.
        _listener.Dispose();
        await _following.ConfigureAwait(false);
        await Task.WhenAll(_saving).ConfigureAwait(false);
        Note(IsConnected ? "The table was closed." : "The table was closed, and Visual Pinball never loaded the recorder.");
    }

    public override void Dispose()
    {
        _listener.Dispose();
        _game?.Dispose();
        try
        {
            Directory.Delete(_folder, recursive: true);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // It is empty but for the address.
        }
    }

    public override void Press()
    {
        if (IsConnected)
        {
            Note("The key was pressed in VPX Studio's own window.");
            Order(uint.MaxValue);
        }
    }

    private void Follow()
    {
        try
        {
            _nvenc = VideoEncoder.HasNvenc();
            _game = _listener.Accept();
            _processId = ProcessOf(_game);
            IsConnected = true;
            Note($"Visual Pinball is ready to be recorded (process {_processId}). The key is {Options.Key}.");
            Order(isOn: false);
            var header = new byte[HeaderLength];
            while (Fill(header, HeaderLength))
            {
                var kind = BinaryPrimitives.ReadUInt32LittleEndian(header);
                var (width, height, length) = (Number(4), Number(8), Number(12));
                if (kind == KeyPress)
                {
                    Turn(canRecord: width != 0);
                }
                else if (kind == KeyboardState)
                {
                    Note($"Keyboard: {((width & 1) != 0 ? "found" : "not found")}, {((width & 2) != 0 ? "followed" : "not followed")}, "
                        + $"{((width & 4) != 0 ? "the game has it" : "another window has it")}, {((width & 8) != 0 ? "keys arrive" : "no key yet")}.");
                }
                else if (kind == Frame && width > 0 && height > 0 && length == (long)width * height * 3 / 2 && length <= LargestFrame)
                {
                    if (_buffer.Length != length)
                    {
                        _buffer = new byte[length];
                    }

                    if (!Fill(_buffer, length))
                    {
                        break;
                    }

                    if (_isWanted)
                    {
                        Take(width, height, BinaryPrimitives.ReadInt64LittleEndian(header.AsSpan(16)));
                    }
                }
                else
                {
                    break;
                }

                int Number(int at) => (int)Math.Min(BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(at)), int.MaxValue);
            }
        }
        catch (Exception error) when (error is SocketException or ObjectDisposedException)
        {
            // The game was closed, or never connected because it doesn't draw with Vulkan.
        }

        End();
    }

    private void Turn(bool canRecord)
    {
        Note($"The key was pressed. The picture can {(canRecord ? "" : "not ")}be recorded.");
        if (_isWanted)
        {
            Order(isOn: false);
            End();
        }
        else if (!canRecord)
        {
            Tell(new RecordingNews(RecordingState.Failed, "This game can't be recorded, because its picture is in a format VPX Studio doesn't know."));
        }
        else if (VideoEncoder.Find("ffmpeg") is null)
        {
            Tell(new RecordingNews(RecordingState.Failed, "Recording needs ffmpeg, which isn't installed."));
        }
        else
        {
            _asked = Stopwatch.GetTimestamp();
            _isWanted = true;
            Order(isOn: true);
        }
    }

    private void Take(int width, int height, long time)
    {
        try
        {
            if (_video is { } old && (old.Width != width || old.Height != height))
            {
                // The window has another size now, which goes into a file of its own.
                Save(old);
                _asked = Stopwatch.GetTimestamp();
            }

            if (_video is null)
            {
                Directory.CreateDirectory(Options.Folder);
                _video = GameVideo.Begin(NameFor(Options.Folder, Table, DateTime.Now), width, height, FramesPerSecond, Options.Quality, _nvenc, _asked, _processId)
                    ?? throw new IOException("ffmpeg could not be started.");
                Note($"The picture is {width} x {height}, and {_video.Sounds} of the game's sounds are recorded with it.");
                if (!_isTold)
                {
                    _isTold = true;
                    Tell(new RecordingNews(RecordingState.Started));
                }
            }

            _buffer = _video.Add(_buffer, time);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            _video?.Abandon();
            _video = null;
            if (_nvenc && error is IOException && Directory.Exists(Options.Folder))
            {
                // The card would not do it after all. The processor begins again from the same moment, so the length stays right.
                VideoEncoder.GiveUpNvenc();
                _nvenc = false;
                return;
            }

            Order(isOn: false);
            _isWanted = _isTold = false;
            Tell(new RecordingNews(RecordingState.Failed, $"The recording could not be written to {Options.Folder}."));
        }
    }

    private void End()
    {
        _isWanted = _isTold = false;
        if (_video is { } video)
        {
            Tell(new RecordingNews(RecordingState.Stopped));
            Save(video);
        }
    }

    private void Save(GameVideo video)
    {
        _video = null;
        video.Stop(Stopwatch.GetTimestamp());
        _saving.Add(Task.Run(() =>
        {
            try
            {
                Tell(new RecordingNews(RecordingState.Saved, video.Finish()));
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidOperationException)
            {
                Tell(new RecordingNews(RecordingState.Failed, $"The recording could not be saved: {error.Message}"));
            }
        }));
    }

    private void Order(bool isOn) => Order(isOn ? (uint)FramesPerSecond : 0);

    private void Order(uint rate)
    {
        var order = new byte[12];
        BinaryPrimitives.WriteUInt32LittleEndian(order, rate);
        BinaryPrimitives.WriteInt32LittleEndian(order.AsSpan(4), Options.MostLines);
        BinaryPrimitives.WriteInt32LittleEndian(order.AsSpan(8), Options.Key);
        try
        {
            _game!.Send(order);
        }
        catch (Exception error) when (error is SocketException or ObjectDisposedException)
        {
            // The game is gone, which the next read says as well.
        }
    }

    private bool Fill(byte[] bytes, int length)
    {
        for (var at = 0; at < length;)
        {
            if (_game!.Receive(bytes, at, length - at, SocketFlags.None) is > 0 and var read)
            {
                at += read;
            }
            else
            {
                return false;
            }
        }

        return true;
    }

    private static int ProcessOf(Socket game)
    {
        var credentials = new byte[12];
        game.GetRawSocketOption(SocketLevel, PeerCredentials, credentials);
        return BitConverter.ToInt32(credentials);
    }
}
