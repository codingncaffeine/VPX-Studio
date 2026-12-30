using System.Diagnostics;

namespace VpxStudio.Core.Recording;

/// <summary>
/// One recording while it is made: frames go to ffmpeg as they come, and the sound into files beside it. Each frame has its
/// place by the time it was shown, so the video runs as fast as the game did, whatever was left out.
/// </summary>
internal sealed class GameVideo
{
    public const string VideoPart = ".part.mkv", SoundPart = ".part.s16";
    private const string Joined = ".part.mp4";

    private readonly Process _encoder;
    private readonly Task<string> _said;
    private readonly Stream _input;
    private readonly string _stem;
    private readonly int _rate;
    private readonly long _start;
    private readonly IReadOnlyList<SoundTap> _sounds;
    private byte[] _last;
    private bool _hasLast;
    private long _next;

    private GameVideo(Process encoder, string stem, int width, int height, int rate, long start, IReadOnlyList<SoundTap> sounds)
    {
        (_encoder, _stem, Width, Height, _rate, _start, _sounds) = (encoder, stem, width, height, rate, start, sounds);
        _said = encoder.StandardError.ReadToEndAsync();
        _input = encoder.StandardInput.BaseStream;
        _last = new byte[width * height * 3 / 2];
    }

    public int Width { get; }
    public int Height { get; }

    /// <summary>How many sounds of the game are recorded.</summary>
    public int Sounds => _sounds.Count;

    /// <summary>Null when ffmpeg can't be started.</summary>
    public static GameVideo? Begin(string file, int width, int height, int rate, RecordingQuality quality, bool nvenc, long start, int processId)
    {
        var stem = Path.Combine(Path.GetDirectoryName(file)!, Path.GetFileNameWithoutExtension(file));
        return VideoEncoder.Start(VideoEncoder.LiveArguments(width, height, rate, quality, nvenc, stem + VideoPart), takesInput: true) is { } encoder
            ? new GameVideo(encoder, stem, width, height, rate, start, SoundTap.Open(processId, index => $"{stem}.{index}{SoundPart}", start)) : null;
    }

    /// <summary>Takes a frame and gives back a buffer for the next one.</summary>
    /// <exception cref="IOException">The encoder has ended.</exception>
    public byte[] Add(byte[] frame, long time)
    {
        var slot = SlotOf(time);

        // Up to one early is the unevenness of the game's own frames.
        if (slot == _next - 1)
        {
            slot = _next;
        }

        if (slot < _next)
        {
            return frame;
        }

        Repeat(_hasLast ? _last : frame, slot);
        _input.Write(frame);
        _next++;
        _hasLast = true;
        (_last, var free) = (frame, _last);
        return free;
    }

    /// <summary>Ends the picture and the sound at a time. What is left to do is <see cref="Finish"/>.</summary>
    public void Stop(long end)
    {
        foreach (var sound in _sounds)
        {
            sound.Stop(end);
        }

        try
        {
            if (_hasLast)
            {
                Repeat(_last, SlotOf(end));
            }

            _input.Dispose();
        }
        catch (IOException)
        {
            // It ended before. What it has made is used.
        }
    }

    /// <summary>Waits for the encoder and puts the file together. Gives the file, or throws with what went wrong.</summary>
    public string Finish()
    {
        if (!_encoder.WaitForExit(TimeSpan.FromMinutes(2)))
        {
            _encoder.Kill();
        }

        _encoder.Dispose();
        return Join(_stem) ?? throw new InvalidOperationException(_said.IsCompletedSuccessfully && _said.Result.Trim() is { Length: > 0 } said ? said.Split('\n')[^1] : "ffmpeg could not make the video.");
    }

    /// <summary>Drops everything that was made.</summary>
    public void Abandon()
    {
        Stop(_start);
        if (!_encoder.WaitForExit(TimeSpan.FromSeconds(5)))
        {
            _encoder.Kill();
        }

        _encoder.Dispose();
        foreach (var part in PartsOf(_stem))
        {
            File.Delete(part);
        }
    }

    /// <summary>Puts the picture and the sounds of a recording together and removes the parts. Null when that didn't work; then they stay.</summary>
    internal static string? Join(string stem)
    {
        var video = stem + VideoPart;
        if (!File.Exists(video) || new FileInfo(video).Length == 0)
        {
            return null;
        }

        var parts = PartsOf(stem);
        var sounds = parts.Where(part => part.EndsWith(SoundPart, StringComparison.Ordinal) && new FileInfo(part).Length > 0).Order(StringComparer.Ordinal).ToList();
        var made = stem + Joined;
        if (VideoEncoder.Run(VideoEncoder.JoinArguments(video, sounds, made), TimeSpan.FromMinutes(10)) is not null)
        {
            File.Delete(made);
            return null;
        }

        var file = stem + ".mp4";
        File.Move(made, file, overwrite: true);
        foreach (var part in parts)
        {
            File.Delete(part);
        }

        return file;
    }

    private static List<string> PartsOf(string stem)
    {
        var name = Path.GetFileName(stem);
        return Directory.EnumerateFiles(Path.GetDirectoryName(stem)!)
            .Where(file => Path.GetFileName(file) is var one && one.StartsWith(name + ".", StringComparison.Ordinal)
                && (one == name + VideoPart || one.EndsWith(SoundPart, StringComparison.Ordinal))).ToList();
    }

    private void Repeat(byte[] frame, long until)
    {
        for (; _next < until; _next++)
        {
            _input.Write(frame);
        }
    }

    private long SlotOf(long time) => (long)Math.Round((time - _start) * (double)_rate / Stopwatch.Frequency);
}
