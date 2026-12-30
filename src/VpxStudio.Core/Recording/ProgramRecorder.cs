using System.Diagnostics;
using System.Globalization;
using System.Text;

namespace VpxStudio.Core.Recording;

/// <summary>
/// The recorder for Windows. A small program beside Visual Pinball captures the game's window and its sound, follows the
/// key and makes the video, and this tells it when. The two talk in lines of text, which plugin/vpxstudio-record.cpp lists.
/// </summary>
internal sealed class ProgramRecorder : GameRecorder
{
    private const string Program = "vpxstudio-record.exe";

    private readonly Lock _gate = new();
    private readonly Process _process;
    private readonly Task _following;
    private bool _isWanted;
    private int _stopping;

    public ProgramRecorder(string source, string program, RecordingOptions options, string table, Action<RecordingNews> tell, string? log) : base(options, table, tell, log)
    {
        var start = new ProcessStartInfo(Path.Combine(source, Program))
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true,
            StandardInputEncoding = new UTF8Encoding(false), StandardOutputEncoding = Encoding.UTF8,
        };
        foreach (var argument in (string[])[program, Text(options.Key), Text(options.MostLines), Text((int)options.Quality)])
        {
            start.ArgumentList.Add(argument);
        }

        _process = Process.Start(start) ?? throw new IOException("The recorder did not start.");
        _following = Task.Factory.StartNew(Follow, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);

        static string Text(int number) => number.ToString(CultureInfo.InvariantCulture);
    }

    public override string WhyNot => "the recorder didn't find the game's window";

    public static bool IsIn(string folder) => File.Exists(Path.Combine(folder, Program));

    public override void Press()
    {
        if (IsConnected)
        {
            Note("The key was pressed in VPX Studio's own window.");
            Turn();
        }
    }

    public override async Task CompleteAsync()
    {
        // The end of its input tells it to finish, in case it is still waiting for a game.
        lock (_gate)
        {
            try
            {
                _process.StandardInput.Close();
            }
            catch (IOException)
            {
                // It has ended already.
            }
        }

        await _following.ConfigureAwait(false);
        Note(IsConnected ? "The table was closed." : "The table was closed, and the game's window was never found.");
    }

    public override void Dispose() => _process.Dispose();

    private void Follow()
    {
        try
        {
            while (_process.StandardOutput.ReadLine() is { } line)
            {
                var tab = line.IndexOf('\t');
                var (what, text) = tab < 0 ? (line, "") : (line[..tab], line[(tab + 1)..]);
                switch (what)
                {
                    case "ready":
                        IsConnected = true;
                        Note($"The game's window can be recorded. The key is {Options.Key}.");
                        break;
                    case "key":
                        Note("The key was pressed.");
                        Turn();
                        break;
                    case "started":
                        Tell(new RecordingNews(RecordingState.Started));
                        break;
                    case "stopped":
                        lock (_gate)
                        {
                            // One that nobody stopped ended with its window.
                            _isWanted = _stopping > 0 && _isWanted;
                            _stopping = Math.Max(0, _stopping - 1);
                        }

                        Tell(new RecordingNews(RecordingState.Stopped));
                        break;
                    case "saved":
                        Tell(new RecordingNews(RecordingState.Saved, text));
                        break;
                    case "failed":
                        lock (_gate)
                        {
                            (_isWanted, _stopping) = (false, 0);
                        }

                        Tell(new RecordingNews(RecordingState.Failed, text));
                        break;
                    default:
                        Note(text);
                        break;
                }
            }
        }
        catch (Exception error) when (error is IOException or ObjectDisposedException or InvalidOperationException)
        {
            // It is gone.
        }

        lock (_gate)
        {
            if (!_isWanted)
            {
                return;
            }

            _isWanted = false;
        }

        // Every recording it finishes is reported, so this one was cut off.
        if (_process.HasExited && _process.ExitCode != 0)
        {
            Tell(new RecordingNews(RecordingState.Failed, "The recording was lost, because the recorder ended by itself."));
        }
    }

    private void Turn()
    {
        try
        {
            lock (_gate)
            {
                if (_isWanted)
                {
                    _stopping++;
                    _process.StandardInput.Write("stop\n");
                }
                else
                {
                    Directory.CreateDirectory(Options.Folder);
                    _process.StandardInput.Write($"start\t{Path.GetFullPath(NameFor(Options.Folder, Table, DateTime.Now))}\n");
                }

                _process.StandardInput.Flush();
                _isWanted = !_isWanted;
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ObjectDisposedException)
        {
            Tell(new RecordingNews(RecordingState.Failed, $"The recording could not be written to {Options.Folder}."));
        }
    }
}
