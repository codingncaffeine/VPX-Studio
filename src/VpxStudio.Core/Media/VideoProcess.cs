using System.Buffers.Binary;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace VpxStudio.Core.Media;

/// <summary>One picture of a video: four bytes a dot, blue first. The bytes are only good until the call that brought them ends.</summary>
public readonly record struct VideoFrame(int Width, int Height, ReadOnlyMemory<byte> Pixels);

/// <summary>Plays a video over and over, without its sound, until it is disposed.</summary>
public interface IVideoSource : IDisposable
{
    /// <summary>It is time for the next picture. Raised on a worker.</summary>
    event Action<VideoFrame>? Frame;

    void Start();
}

/// <summary>
/// Plays a video with the libraries that come with Visual Pinball. It runs in a process of its own: this program, started again
/// with a word only it knows. A damaged video can't harm the window that way, and an update of Visual Pinball can replace the
/// libraries.
/// </summary>
public sealed class VideoProcess(string folder, string file, int width) : IVideoSource
{
    private const string Word = "--play-video";
    private const int MostDots = 4096;
    private Process? _process;
    private volatile bool _stopped;

    public event Action<VideoFrame>? Frame;

    /// <summary>The folder of a Visual Pinball that has the libraries for videos, or null.</summary>
    public static string? FolderFor(string? program)
    {
        if (string.IsNullOrWhiteSpace(program) || !Environment.Is64BitProcess)
        {
            return null;
        }

        var folder = Path.GetDirectoryName(Path.GetFullPath(program))!;
        return VideoReader.Libraries.All(name => VideoReader.FileOf(folder, name) is not null) ? folder : null;
    }

    public void Start()
    {
        var start = new ProcessStartInfo(Environment.ProcessPath ?? throw new InvalidOperationException("This program's own file could not be found."))
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
        };
        foreach (var argument in new[] { Word, folder, file, width.ToString(CultureInfo.InvariantCulture) })
        {
            start.ArgumentList.Add(argument);
        }

        if (Process.Start(start) is { } process)
        {
            _process = process;
            _ = Task.Factory.StartNew(() =>
            {
                Listen(process.StandardOutput.BaseStream);
                process.Dispose();
            }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
        }
    }

    /// <summary>Reads pictures until the other side ends. After it was stopped they are read but no longer passed on.</summary>
    internal void Listen(Stream output)
    {
        try
        {
            var head = new byte[8];
            var pixels = Array.Empty<byte>();
            while (output.ReadAtLeast(head, head.Length, throwOnEndOfStream: false) == head.Length)
            {
                var (wide, high) = (BinaryPrimitives.ReadInt32LittleEndian(head), BinaryPrimitives.ReadInt32LittleEndian(head.AsSpan(4)));
                if (wide is < 1 or > MostDots || high is < 1 or > MostDots)
                {
                    return;
                }

                if (pixels.Length != wide * high * 4)
                {
                    pixels = new byte[wide * high * 4];
                }

                output.ReadExactly(pixels);
                if (!_stopped)
                {
                    Frame?.Invoke(new VideoFrame(wide, high, pixels));
                }
            }
        }
        catch (Exception error) when (error is IOException or ObjectDisposedException)
        {
            // The other side is gone. The last picture stays.
        }
    }

    public void Dispose()
    {
        // It ends by itself when its input is closed, and the reader above ends with it.
        _stopped = true;
        try
        {
            _process?.StandardInput.Close();
        }
        catch (Exception error) when (error is IOException or InvalidOperationException)
        {
        }

        _process = null;
    }

    /// <summary>The other side: when the program was started to play a video, does so until nobody watches. Null when it was started for anything else.</summary>
    public static int? Main(string[] args)
    {
        if (args is not [Word, var folder, var file, var most] || !int.TryParse(most, CultureInfo.InvariantCulture, out var width))
        {
            return null;
        }

        var ended = new ManualResetEventSlim();
        new Thread(() =>
        {
            while (Console.In.Read() >= 0)
            {
            }

            // A video the library is stuck in doesn't keep the process alive.
            ended.Set();
            Thread.Sleep(2000);
            Environment.Exit(0);
        }) { IsBackground = true }.Start();

        try
        {
            using var reader = new VideoReader(folder, file, width);
            using var output = Console.OpenStandardOutput();
            var head = new byte[8];
            BinaryPrimitives.WriteInt32LittleEndian(head, reader.Width);
            BinaryPrimitives.WriteInt32LittleEndian(head.AsSpan(4), reader.Height);
            var clock = Stopwatch.StartNew();
            var due = TimeSpan.Zero;
            while (!ended.IsSet && reader.Next() is { } pixels)
            {
                // One that came late is shown at once, and the next ones keep their distance to it.
                var wait = due - clock.Elapsed;
                if (wait > TimeSpan.Zero && ended.Wait(wait))
                {
                    break;
                }

                due = (wait > TimeSpan.Zero ? due : clock.Elapsed) + reader.Interval;
                output.Write(head);
                output.Write(pixels);
                output.Flush();
            }

            return 0;
        }
        catch (IOException)
        {
            return 0;
        }
        catch (Exception error) when (error is DllNotFoundException or BadImageFormatException or EntryPointNotFoundException or InvalidOperationException)
        {
            Console.Error.WriteLine(error.Message);
            return 3;
        }
    }
}

/// <summary>Reads the pictures of a video one after the other and begins again at its end. Everything happens on the thread that calls it.</summary>
internal sealed partial class VideoReader : IDisposable
{
    /// <summary>In the order they need each other.</summary>
    public static IReadOnlyList<string> Libraries { get; } = ["avutil", "swresample", "avcodec", "avformat", "swscale"];

    // Where the few fields that have no routine of their own are. They have been there since version 59 of the format library.
    private const int StreamCount = 44, Streams = 48, StreamParameters = 16, PacketStream = 36;
    private const int FrameLines = 64, FrameWidth = 104, FrameHeight = 108, FrameFormat = 116;
    private const int OldestFormat = 59, VideoStream = 0, Bilinear = 2, HighDefinitionColors = 1, StandardColors = 5;

    private readonly Dictionary<string, IntPtr> _libraries = [];
    private readonly HandlesRoutine _readFrame, _sendPacket, _receiveFrame;
    private readonly HandleAct _unrefPacket, _flush;
    private readonly SeekRoutine _seek;
    private readonly ScaleRoutine _scale;
    private readonly int _stream;
    private readonly int _most;
    private readonly byte[] _pixels;
    private readonly IntPtr[] _lines = GC.AllocateArray<IntPtr>(4, pinned: true);
    private readonly int[] _strides = GC.AllocateArray<int>(4, pinned: true);
    private IntPtr _format, _codec, _packet, _frame, _scaler;
    private (int Width, int Height, int Format) _scaledFrom;
    private bool _draining, _first;

    /// <param name="folder">Where the libraries are.</param>
    /// <param name="file">The video.</param>
    /// <param name="most">The most dots its pictures are wide. A wider video is made smaller.</param>
    public VideoReader(string folder, string file, int most)
    {
        foreach (var name in Libraries)
        {
            _libraries[name] = NativeLibrary.Load(FileOf(folder, name) ?? throw new DllNotFoundException($"There is no {name} library."));
        }

        if (Routine<VersionRoutine>("avformat", "avformat_version")() >> 16 < OldestFormat)
        {
            throw new InvalidOperationException("The video libraries are too old.");
        }

        _most = most;
        _readFrame = Routine<HandlesRoutine>("avformat", "av_read_frame");
        _sendPacket = Routine<HandlesRoutine>("avcodec", "avcodec_send_packet");
        _receiveFrame = Routine<HandlesRoutine>("avcodec", "avcodec_receive_frame");
        _unrefPacket = Routine<HandleAct>("avcodec", "av_packet_unref");
        _flush = Routine<HandleAct>("avcodec", "avcodec_flush_buffers");
        _seek = Routine<SeekRoutine>("avformat", "av_seek_frame");
        _scale = Routine<ScaleRoutine>("swscale", "sws_scale");
        Routine<LevelRoutine>("avutil", "av_log_set_level")(-8);

        Check(Routine<OpenRoutine>("avformat", "avformat_open_input")(ref _format, file, IntPtr.Zero, IntPtr.Zero));
        Check(Routine<HandlesRoutine>("avformat", "avformat_find_stream_info")(_format, IntPtr.Zero));
        _stream = Check(Routine<BestRoutine>("avformat", "av_find_best_stream")(_format, VideoStream, -1, -1, out var decoder, 0));
        if (Marshal.ReadInt32(_format, StreamCount) is var count && (count > 64 || _stream >= count))
        {
            throw new InvalidOperationException("The video could not be read.");
        }

        var stream = Marshal.ReadIntPtr(Marshal.ReadIntPtr(_format, Streams), _stream * IntPtr.Size);
        _codec = Routine<HandleRoutine>("avcodec", "avcodec_alloc_context3")(decoder);
        Check(Routine<HandlesRoutine>("avcodec", "avcodec_parameters_to_context")(_codec, Marshal.ReadIntPtr(stream, StreamParameters)));
        Check(Routine<ThreeHandlesRoutine>("avcodec", "avcodec_open2")(_codec, decoder, IntPtr.Zero));
        var rate = Routine<RateRoutine>("avformat", "av_guess_frame_rate")(_format, stream, IntPtr.Zero);
        var each = rate is { Top: > 0, Bottom: > 0 } ? (double)rate.Bottom / rate.Top : 0;
        Interval = TimeSpan.FromSeconds(each is >= 1 / 121d and <= 2 ? each : 1 / 30d);
        _packet = Routine<MakeRoutine>("avcodec", "av_packet_alloc")();
        _frame = Routine<MakeRoutine>("avutil", "av_frame_alloc")();

        // The first picture says how large the video is.
        if (!Decode())
        {
            throw new InvalidOperationException("The video has no pictures.");
        }

        var (wide, high) = (Marshal.ReadInt32(_frame, FrameWidth), Marshal.ReadInt32(_frame, FrameHeight));
        if (wide is < 1 or > 16384 || high is < 1 or > 16384)
        {
            throw new InvalidOperationException("The video could not be read.");
        }

        var by = Math.Min(1, (double)_most / Math.Max(wide, high));
        (Width, Height) = (Math.Max(2, 2 * (int)Math.Round(wide * by / 2)), Math.Max(2, 2 * (int)Math.Round(high * by / 2)));
        _pixels = GC.AllocateArray<byte>(Width * Height * 4, pinned: true);
        _lines[0] = Marshal.UnsafeAddrOfPinnedArrayElement(_pixels, 0);
        _strides[0] = Width * 4;
        _first = true;
    }

    public int Width { get; }
    public int Height { get; }

    /// <summary>The time from one picture to the next.</summary>
    public TimeSpan Interval { get; }

    /// <summary>The library in a folder, whatever its version, or null.</summary>
    public static string? FileOf(string folder, string name)
    {
        try
        {
            return Directory.Exists(folder)
                ? Directory.EnumerateFiles(folder)
                    .Select(file => (File: file, Match: LibraryName().Match(Path.GetFileName(file))))
                    .Where(one => one.Match.Success && one.Match.Groups["name"].Value.Equals(name, StringComparison.OrdinalIgnoreCase))
                    .OrderByDescending(one => int.Parse(one.Match.Groups["version"].Value, CultureInfo.InvariantCulture))
                    .Select(one => one.File).FirstOrDefault()
                : null;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    // libavutil.so.61, avutil64-61.dll or avutil-61.dll, libavutil.61.dylib
    [GeneratedRegex(@"^(?:lib(?<name>[a-z]+)\.so\.(?<version>\d{1,4})|(?<name>[a-z]+)(?:64)?-(?<version>\d{1,4})\.dll|lib(?<name>[a-z]+)\.(?<version>\d{1,4})\.dylib)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex LibraryName();

    /// <summary>The next picture, or null when there is none to be had any more. The bytes are used again for the one after it.</summary>
    public byte[]? Next()
    {
        if (!_first && !Decode())
        {
            // From the start again. One that can't be wound back stops at its last picture.
            if (_seek(_format, _stream, 0, 1) < 0)
            {
                return null;
            }

            _flush(_codec);
            _draining = false;
            if (!Decode())
            {
                return null;
            }
        }

        _first = false;
        var from = (Marshal.ReadInt32(_frame, FrameWidth), Marshal.ReadInt32(_frame, FrameHeight), Marshal.ReadInt32(_frame, FrameFormat));
        if (_scaler == IntPtr.Zero || from != _scaledFrom)
        {
            MakeScaler(from);
        }

        var (lines, strides) = (Marshal.UnsafeAddrOfPinnedArrayElement(_lines, 0), Marshal.UnsafeAddrOfPinnedArrayElement(_strides, 0));
        return _scale(_scaler, _frame, _frame + FrameLines, 0, from.Item2, lines, strides) > 0 ? _pixels : null;
    }

    private void MakeScaler((int Width, int Height, int Format) from)
    {
        FreeScaler();
        var format = Routine<FormatRoutine>("avutil", "av_get_pix_fmt")("bgra");
        _scaler = Routine<ScalerRoutine>("swscale", "sws_getContext")(from.Width, from.Height, from.Format, Width, Height, format, Bilinear, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
        if (_scaler == IntPtr.Zero)
        {
            throw new InvalidOperationException("The video could not be read.");
        }

        // Large videos store their colors in another way than small ones.
        var colors = Routine<ColorsRoutine>("swscale", "sws_getCoefficients")(Math.Min(from.Width, from.Height) >= 720 ? HighDefinitionColors : StandardColors);
        _ = Routine<ColorDetailsRoutine>("swscale", "sws_setColorspaceDetails")(_scaler, colors, 0, colors, 1, 0, 1 << 16, 1 << 16);
        _scaledFrom = from;
    }

    /// <summary>Decodes one picture. False at the end.</summary>
    private bool Decode()
    {
        while (true)
        {
            if (_receiveFrame(_codec, _frame) >= 0)
            {
                return true;
            }

            if (_draining)
            {
                return false;
            }

            if (_readFrame(_format, _packet) < 0)
            {
                // The decoder still has some pictures when the file is at its end.
                _draining = true;
                _ = _sendPacket(_codec, IntPtr.Zero);
                continue;
            }

            if (Marshal.ReadInt32(_packet, PacketStream) == _stream)
            {
                _ = _sendPacket(_codec, _packet);
            }

            _unrefPacket(_packet);
        }
    }

    private static int Check(int result) => result >= 0 ? result : throw new InvalidOperationException("The video could not be read.");

    private T Routine<T>(string library, string name) where T : Delegate => Marshal.GetDelegateForFunctionPointer<T>(NativeLibrary.GetExport(_libraries[library], name));

    private void FreeScaler()
    {
        if (_scaler != IntPtr.Zero)
        {
            Routine<HandleAct>("swscale", "sws_freeContext")(_scaler);
            _scaler = IntPtr.Zero;
        }
    }

    public void Dispose()
    {
        FreeScaler();
        Routine<FreeRoutine>("avutil", "av_frame_free")(ref _frame);
        Routine<FreeRoutine>("avcodec", "av_packet_free")(ref _packet);
        Routine<FreeRoutine>("avcodec", "avcodec_free_context")(ref _codec);
        Routine<FreeRoutine>("avformat", "avformat_close_input")(ref _format);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Ratio
    {
        public int Top, Bottom;
    }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate uint VersionRoutine();

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void LevelRoutine(int level);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int OpenRoutine(ref IntPtr format, [MarshalAs(UnmanagedType.LPUTF8Str)] string file, IntPtr input, IntPtr options);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int HandlesRoutine(IntPtr first, IntPtr second);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int ThreeHandlesRoutine(IntPtr first, IntPtr second, IntPtr third);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int BestRoutine(IntPtr format, int type, int wanted, int related, out IntPtr decoder, int flags);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate Ratio RateRoutine(IntPtr format, IntPtr stream, IntPtr frame);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate IntPtr HandleRoutine(IntPtr handle);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate IntPtr MakeRoutine();

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void HandleAct(IntPtr handle);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void FreeRoutine(ref IntPtr handle);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int SeekRoutine(IntPtr format, int stream, long time, int flags);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int FormatRoutine([MarshalAs(UnmanagedType.LPUTF8Str)] string name);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate IntPtr ScalerRoutine(int width, int height, int format, int toWidth, int toHeight, int toFormat, int flags, IntPtr before, IntPtr after, IntPtr options);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate IntPtr ColorsRoutine(int colors);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int ColorDetailsRoutine(IntPtr scaler, IntPtr from, int fullFrom, IntPtr to, int fullTo, int brightness, int contrast, int saturation);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int ScaleRoutine(IntPtr scaler, IntPtr from, IntPtr strides, int top, int height, IntPtr to, IntPtr toStrides);
}
