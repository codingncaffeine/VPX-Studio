using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;

namespace VpxStudio.Core.Recording;

/// <summary>How good a recording looks, and so how large it gets. The numbers are in the settings file.</summary>
public enum RecordingQuality
{
    High = 0,
    Smaller = 1,
}

/// <summary>The ffmpeg program of this computer, which makes the video file.</summary>
public static class VideoEncoder
{
    private static readonly Lock Gate = new();
    private static bool? _hasNvenc;

    /// <summary>A program on the search path, or null.</summary>
    public static string? Find(string name) =>
        (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Select(folder => Path.Combine(folder, name)).FirstOrDefault(File.Exists);

    /// <summary>True when an NVIDIA card can do the work. Trying it takes a moment the first time: call it from a worker.</summary>
    public static bool HasNvenc()
    {
        lock (Gate)
        {
            return _hasNvenc ??= Run(["-f", "lavfi", "-i", "color=s=256x256:d=0.1", "-c:v", "h264_nvenc", "-f", "null", "-"], TimeSpan.FromSeconds(10)) is null;
        }
    }

    /// <summary>The processor does the work from now on, because the card failed at it.</summary>
    public static void GiveUpNvenc()
    {
        lock (Gate)
        {
            _hasNvenc = false;
        }
    }

    internal static IReadOnlyList<string> LiveArguments(int width, int height, int rate, RecordingQuality quality, bool nvenc, string output)
    {
        var level = (nvenc, quality) switch { (true, RecordingQuality.High) => "20", (true, _) => "28", (false, RecordingQuality.High) => "17", _ => "24" };
        string[] codec = nvenc
            ? ["-c:v", "h264_nvenc", "-preset", "p5", "-tune", "hq", "-rc", "vbr", "-cq", level, "-b:v", "0"]
            : ["-c:v", "libx264", "-preset", "veryfast", "-crf", level];
        return
        [
            "-f", "rawvideo", "-pixel_format", "nv12", "-video_size", string.Create(CultureInfo.InvariantCulture, $"{width}x{height}"), "-framerate", rate.ToString(CultureInfo.InvariantCulture),
            "-color_range", "tv", "-colorspace", "bt709", "-i", "-", .. codec, "-pix_fmt", "yuv420p",
            "-color_range", "tv", "-colorspace", "bt709", "-color_primaries", "bt709", "-color_trc", "bt709", "-an", output,
        ];
    }

    /// <summary>Puts the picture and the sounds into the file the player gets.</summary>
    internal static IReadOnlyList<string> JoinArguments(string video, IReadOnlyList<string> sounds, string output)
    {
        List<string> all = ["-i", video];
        foreach (var sound in sounds)
        {
            all.AddRange(["-f", "s16le", "-ar", "48000", "-ac", "2", "-i", sound]);
        }

        if (sounds.Count > 1)
        {
            all.AddRange(["-filter_complex", string.Concat(Enumerable.Range(1, sounds.Count).Select(index => $"[{index}:a]")) + $"amix=inputs={sounds.Count}:normalize=0[a]", "-map", "0:v", "-map", "[a]"]);
        }
        else if (sounds.Count == 1)
        {
            all.AddRange(["-map", "0:v", "-map", "1:a"]);
        }

        all.AddRange(["-c:v", "copy", "-c:a", "aac", "-b:a", "192k", "-movflags", "+faststart", "-f", "mp4", output]);
        return all;
    }

    internal static Process? Start(IReadOnlyList<string> arguments, bool takesInput)
    {
        if (Find("ffmpeg") is not { } program)
        {
            return null;
        }

        var start = new ProcessStartInfo(program) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardError = true };
        foreach (var argument in (string[])["-y", "-hide_banner", "-loglevel", "error", .. arguments])
        {
            start.ArgumentList.Add(argument);
        }

        try
        {
            var process = Process.Start(start);
            if (!takesInput)
            {
                process?.StandardInput.Close();
            }

            return process;
        }
        catch (Win32Exception)
        {
            return null;
        }
    }

    /// <summary>Runs ffmpeg to its end. Null when it went well, and otherwise what it said.</summary>
    internal static string? Run(IReadOnlyList<string> arguments, TimeSpan most)
    {
        using var process = Start(arguments, takesInput: false);
        if (process is null)
        {
            return "ffmpeg is not installed.";
        }

        var said = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(most))
        {
            process.Kill();
            return "ffmpeg did not finish.";
        }

        return process.ExitCode == 0 ? null : said.Result.Trim() is { Length: > 0 } text ? text : $"ffmpeg ended with code {process.ExitCode}.";
    }
}
