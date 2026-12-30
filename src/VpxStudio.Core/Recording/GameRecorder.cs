using System.Net.Sockets;

namespace VpxStudio.Core.Recording;

/// <summary>What the player has set for recording games.</summary>
/// <param name="Key">The number the key has on every USB keyboard.</param>
/// <param name="MostLines">The most lines the picture may have. A taller one is made smaller.</param>
public sealed record RecordingOptions(string Folder, int Key, int MostLines, RecordingQuality Quality);

public enum RecordingState
{
    Started,
    Stopped,
    Saved,
    Failed,
}

/// <summary>What has just happened to a recording.</summary>
/// <param name="Text">The file once it is saved, or what went wrong.</param>
public sealed record RecordingNews(RecordingState State, string? Text = null);

/// <summary>
/// Records the picture and the sound of a table while it is played, from one press of a key to the next. How that is done
/// is another matter on every system.
/// </summary>
public abstract class GameRecorder : IDisposable
{
    private readonly Lock _writing = new();
    private readonly string? _log;
    private readonly Action<RecordingNews> _tell;

    private protected GameRecorder(RecordingOptions options, string table, Action<RecordingNews> tell, string? log)
    {
        (Options, Table, _tell, _log) = (options, table, tell, log);
        Start();
    }

    private protected RecordingOptions Options { get; }
    private protected string Table { get; }

    /// <summary>True once the game can be recorded. Until then, the key does nothing.</summary>
    public bool IsConnected { get; private protected set; }

    /// <summary>What Visual Pinball has to be started with.</summary>
    public IReadOnlyDictionary<string, string> Variables { get; private protected init; } = new Dictionary<string, string>();

    /// <summary>Why the key had no effect in a game that was never connected.</summary>
    public abstract string WhyNot { get; }

    /// <summary>The folder with the app's own copy of what it records with, or null when it came without one or this system has no use for it.</summary>
    public static string? Source(string appFolder)
    {
        var folder = Path.Combine(appFolder, "vpx-plugin");
        return (OperatingSystem.IsLinux() && LayerRecorder.IsIn(folder)) || (OperatingSystem.IsWindows() && ProgramRecorder.IsIn(folder)) ? folder : null;
    }

    /// <summary>Gets ready to record a table that is about to be started. Null when that can't be done. Call it from a worker.</summary>
    /// <param name="program">Visual Pinball's own file.</param>
    /// <param name="tell">Told what happens, from any thread.</param>
    /// <param name="log">A file for what happened during the last game, for when nothing did.</param>
    public static GameRecorder? Open(string source, string program, RecordingOptions options, string table, Action<RecordingNews> tell, string? log = null)
    {
        try
        {
            return OperatingSystem.IsWindows() ? new ProgramRecorder(source, program, options, table, tell, log) : new LayerRecorder(source, options, table, tell, log);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or SocketException or ArgumentException or System.ComponentModel.Win32Exception)
        {
            return null;
        }
    }

    /// <summary>Finishes what the last recordings left behind when the computer or the app was shut down in the middle of them.</summary>
    public static void Recover(string folder)
    {
        try
        {
            foreach (var video in Directory.Exists(folder) ? Directory.GetFiles(folder, "*" + GameVideo.VideoPart) : [])
            {
                // One that is still growing belongs to a game that is being played.
                if (DateTime.UtcNow - File.GetLastWriteTimeUtc(video) > TimeSpan.FromMinutes(1))
                {
                    GameVideo.Join(video[..^GameVideo.VideoPart.Length]);
                }
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // The parts are still there the next time.
        }
    }

    /// <summary>Call it when the table has been closed. A recording that was still going on ends with it, and all of them are saved then.</summary>
    public abstract Task CompleteAsync();

    /// <summary>Counts as a press of the key, for one that went to another window than the game's.</summary>
    public abstract void Press();

    public abstract void Dispose();

    private protected void Tell(RecordingNews news)
    {
        Note($"{news.State} {news.Text}");
        _tell(news);
    }

    private void Start()
    {
        try
        {
            if (_log is not null)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(_log)!);
                File.WriteAllText(_log, "");
                Note("The table is being started.");
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // A game is recorded without a log as well.
        }
    }

    private protected void Note(string text)
    {
        try
        {
            if (_log is not null)
            {
                lock (_writing)
                {
                    File.AppendAllText(_log, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} {text.Trim()}{Environment.NewLine}");
                }
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
        }
    }

    /// <summary>A file name that is not taken: the table and the time.</summary>
    internal static string NameFor(string folder, string table, DateTime now)
    {
        var name = string.Concat(table.Select(letter => char.IsControl(letter) || "/\\:*?\"<>|".Contains(letter) ? '_' : letter)).Trim(' ', '.');
        var stem = $"{(name.Length > 100 ? name[..100] : name)} {now:yyyy-MM-dd HH-mm-ss}";
        for (var number = 1; ; number++)
        {
            var file = Path.Combine(folder, number == 1 ? $"{stem}.mp4" : $"{stem} ({number}).mp4");
            if (!File.Exists(file) && !File.Exists(file[..^4] + GameVideo.VideoPart))
            {
                return file;
            }
        }
    }
}
