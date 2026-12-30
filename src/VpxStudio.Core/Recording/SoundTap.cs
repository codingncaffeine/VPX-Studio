using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;

namespace VpxStudio.Core.Recording;

/// <summary>
/// Records one of the sounds a program is playing, and nothing else that can be heard, through the sound server's own
/// tools. What it writes is as long as the time that went by: where nothing came, there is silence.
/// </summary>
internal sealed partial class SoundTap
{
    private const int Rate = 48000, FrameBytes = 4;

    /// <summary>What has come later than this was not merely on its way.</summary>
    private const long MostLate = Rate / 10;

    private readonly Process _process;
    private readonly Thread _reader;
    private readonly long _start;
    private long _written;

    private SoundTap(Process process, string path, long start)
    {
        (_process, Path, _start) = (process, path, start);
        _reader = new Thread(Read) { IsBackground = true, Name = "Recorded sound" };
        _reader.Start();
    }

    public string Path { get; }

    /// <summary>Records everything a process is playing right now, each sound into a file of its own.</summary>
    /// <param name="start">When the recording began, on the clock of <see cref="Stopwatch"/>.</param>
    public static IReadOnlyList<SoundTap> Open(int processId, Func<int, string> pathOf, long start)
    {
        var taps = new List<SoundTap>();
        foreach (var stream in StreamsOf(List("sink-inputs"), List("clients"), processId))
        {
            var number = stream.ToString(CultureInfo.InvariantCulture);
            if (Launch("parec", ["--monitor-stream=" + number, "--raw", "--format=s16le", "--rate=48000", "--channels=2", "--latency-msec=30"]) is { } process)
            {
                taps.Add(new SoundTap(process, pathOf(taps.Count + 1), start));
            }
        }

        return taps;
    }

    /// <summary>Ends it. The file is as long as the recording then.</summary>
    public void Stop(long end)
    {
        try
        {
            _process.Kill();
        }
        catch (Exception error) when (error is InvalidOperationException or Win32Exception)
        {
            // It ended by itself, as it does when the game closes.
        }

        _reader.Join(TimeSpan.FromSeconds(3));
        _process.Dispose();
        try
        {
            using var file = new FileStream(Path, FileMode.OpenOrCreate, FileAccess.Write);
            file.SetLength(FramesAt(end) * FrameBytes);
        }
        catch (IOException)
        {
            // The sound is a little shorter or longer than the picture then.
        }
    }

    /// <summary>
    /// The numbers of the sounds a process is playing, from what the sound server lists. A program that plays through
    /// PipeWire itself is named only by the client its sound belongs to, and not by the sound.
    /// </summary>
    internal static IReadOnlyList<int> StreamsOf(string sounds, string clients, int processId)
    {
        var process = string.Create(CultureInfo.InvariantCulture, $"application.process.id = \"{processId}\"");
        var own = Entries(clients).Where(client => client.Lines.Contains(process)).Select(client => $"Client: {client.Number}").ToHashSet(StringComparer.Ordinal);
        return Entries(sounds).Where(sound => sound.Lines.Contains(process) || sound.Lines.Overlaps(own)).Select(sound => sound.Number).ToList();
    }

    private static List<(int Number, HashSet<string> Lines)> Entries(string list)
    {
        var entries = new List<(int Number, HashSet<string> Lines)>();
        foreach (var line in list.Split('\n'))
        {
            if (FirstLine().Match(line) is { Success: true } first)
            {
                entries.Add((int.Parse(first.Groups[1].Value, CultureInfo.InvariantCulture), new(StringComparer.Ordinal)));
            }
            else if (entries.Count > 0)
            {
                entries[^1].Lines.Add(line.Trim());
            }
        }

        return entries;
    }

    /// <summary>How much silence belongs before a piece of sound that has just come in.</summary>
    internal static long Missing(long framesByClock, long written, int framesNow) =>
        framesByClock - framesNow - written is > MostLate and var gap ? gap : written == 0 ? Math.Max(0, framesByClock - framesNow) : 0;

    private long FramesAt(long time) => (long)((time - _start) / (double)Stopwatch.Frequency * Rate);

    private void Read()
    {
        try
        {
            using var file = new FileStream(Path, FileMode.Create, FileAccess.Write, FileShare.Read);
            var from = _process.StandardOutput.BaseStream;
            var bytes = new byte[16384];
            var kept = 0;
            for (int read; (read = from.Read(bytes, kept, bytes.Length - kept)) > 0;)
            {
                var whole = (kept + read) / FrameBytes * FrameBytes;
                if (Missing(FramesAt(Stopwatch.GetTimestamp()), _written, whole / FrameBytes) is > 0 and var gap)
                {
                    // The file is made longer, and what is skipped in it is zero.
                    file.Seek(gap * FrameBytes, SeekOrigin.Current);
                    _written += gap;
                }

                file.Write(bytes, 0, whole);
                _written += whole / FrameBytes;
                kept = kept + read - whole;
                bytes.AsSpan(whole, kept).CopyTo(bytes);
            }
        }
        catch (IOException)
        {
            // The disk is full, or the tool is gone. The picture is recorded all the same.
        }
    }

    private static string List(string what)
    {
        using var process = Launch("pactl", ["list", what]);
        if (process is null)
        {
            return "";
        }

        var text = process.StandardOutput.ReadToEndAsync();
        if (!process.WaitForExit(TimeSpan.FromSeconds(3)))
        {
            process.Kill();
        }

        return text.Wait(TimeSpan.FromSeconds(1)) ? text.Result : "";
    }

    private static Process? Launch(string name, IReadOnlyList<string> arguments)
    {
        if (VideoEncoder.Find(name) is not { } program)
        {
            return null;
        }

        var start = new ProcessStartInfo(program) { UseShellExecute = false, RedirectStandardOutput = true };

        // The list is read by its words.
        start.Environment["LC_ALL"] = "C";
        foreach (var argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        try
        {
            return Process.Start(start);
        }
        catch (Win32Exception)
        {
            return null;
        }
    }

    [GeneratedRegex(@"^(?:Sink Input|Client) #(\d+)")]
    private static partial Regex FirstLine();
}
