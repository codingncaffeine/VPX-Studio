using System.Text.Json;
using Avalonia.Threading;
using VpxStudio.Core.Downloads;
using VpxStudio.Core.Install;
using VpxStudio.Core.Library;
using VpxStudio.Core.Sites;

namespace VpxStudio.App.Services;

/// <summary>
/// Fetches the backglasses the player's tables lack, one after another and only so many a day: the site most of them
/// are on hands out few files a day, and those are wanted for tables too. What was asked for is remembered, so the
/// queue goes on the next day and the next time the app is opened, until nothing is left that a site has.
/// </summary>
public sealed class BackglassQueue(AppServices services, string stateFile)
{
    public const int UsualPerDay = 10, MostPerDay = 100;
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web) { WriteIndented = true };
    private readonly Lock _gate = new();
    private State _state = Load(stateFile);
    private CancellationTokenSource? _running;

    /// <summary>Raised whenever what the queue has to say changes. It may come from any thread.</summary>
    public event Action? Changed;

    public bool IsRunning => _running is not null;

    /// <summary>True when the player started the queue and it has not finished: it goes on by itself.</summary>
    public bool IsWanted => _state.Wanted;

    /// <summary>How it is going, in words. Empty before it has been started.</summary>
    public string Status { get; private set; } = "";

    public bool IsError { get; private set; }

    public int PerDay
    {
        get => Math.Clamp(_state.PerDay, 1, MostPerDay);
        set
        {
            _state.PerDay = Math.Clamp(value, 1, MostPerDay);
            Save();
        }
    }

    /// <summary>The games still without a backglass, the ones this could not get left out of the count of what it will fetch.</summary>
    public IReadOnlyList<MissingBackglass> Missing() => MissingBackglasses.Find(services.Library);

    /// <summary>How many it has fetched today.</summary>
    public int Today => _state.Day == Day() ? _state.Today : 0;

    /// <summary>Starts the queue, or goes on with it. It runs until the day's number is reached, a site refuses, or nothing is left.</summary>
    public Task StartAsync()
    {
        lock (_gate)
        {
            if (_running is not null)
            {
                return Task.CompletedTask;
            }

            _running = new CancellationTokenSource();
        }

        _state.Wanted = true;
        Save();
        return Task.Run(RunAsync);
    }

    /// <summary>Goes on with a queue the player started earlier. Does nothing when there is none.</summary>
    public Task ResumeAsync() => _state.Wanted ? StartAsync() : Task.CompletedTask;

    /// <summary>Stops after the file that is being fetched, and does not go on by itself anymore.</summary>
    public void Stop()
    {
        _state.Wanted = false;
        Save();
        _running?.Cancel();
        Say("Stopped. What was fetched stays.", false);
    }

    private string Day() => services.Now().ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);

    private async Task RunAsync()
    {
        var cancel = _running!.Token;
        var fetched = new HashSet<string>(StringComparer.Ordinal);
        try
        {
            while (!cancel.IsCancellationRequested)
            {
                if (_state.Day != Day())
                {
                    (_state.Day, _state.Today) = (Day(), 0);
                }

                var left = Missing().Where(one => one.Page is not null && !fetched.Contains(one.Folder) && !_state.Failed.Contains(one.Game.Id)).ToList();
                if (left.Count == 0)
                {
                    _state.Wanted = false;
                    Say(fetched.Count == 0 ? "There is nothing left that a site has a backglass for." : "Done. Every backglass the sites have is in place.", false);
                    break;
                }

                if (_state.Today >= PerDay)
                {
                    Say($"Today's {PerDay} are in. It goes on tomorrow, by itself, when VPX Studio is open.", false);
                    break;
                }

                var next = left[0];
                Say($"Getting the backglass for {next.Game.Name}. {left.Count} to go.", false);
                try
                {
                    await services.Downloads.RunAsync(new DownloadRequest(next.Game, next.Page!, InstallKind.Backglass) { Folder = next.Folder }, null,
                        choices => Task.FromResult<IReadOnlyList<RemoteFile>>(choices.Where(file => file.Label.Contains(".directb2s", StringComparison.OrdinalIgnoreCase)).DefaultIfEmpty(choices[0]).Take(1).ToList()), cancel).ConfigureAwait(false);
                    fetched.Add(next.Folder);
                    _state.Today++;
                    Save();
                }
                catch (DownloadException error) when (error.Problem == DownloadProblem.Refused)
                {
                    // The site has handed out all it does for today, whatever this queue's own number is.
                    _state.Today = PerDay;
                    Say($"{error.Message} It goes on tomorrow, by itself, when VPX Studio is open.", false);
                    break;
                }
                catch (DownloadException error) when (error.Problem is DownloadProblem.NeedsLogin or DownloadProblem.BrowserCheck or DownloadProblem.NoTablesFolder)
                {
                    _state.Wanted = false;
                    Say(error.Message, true);
                    break;
                }
                catch (DownloadException)
                {
                    // This one is left out from now on: another one may well work.
                    _state.Failed.Add(next.Game.Id);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
            }
        }
        finally
        {
            Save();
            lock (_gate)
            {
                _running?.Dispose();
                _running = null;
            }

            if (fetched.Count > 0)
            {
                await Dispatcher.UIThread.InvokeAsync(() => services.RefreshLibrary());
            }

            Changed?.Invoke();
        }
    }

    private void Say(string status, bool isError)
    {
        (Status, IsError) = (status, isError);
        Changed?.Invoke();
    }

    private void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(stateFile)!);
            File.WriteAllText(stateFile, JsonSerializer.Serialize(_state, Options));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // It still runs now, and is only not remembered.
        }
    }

    private static State Load(string file)
    {
        try
        {
            return File.Exists(file) && JsonSerializer.Deserialize<State>(File.ReadAllText(file), Options) is { } state ? state : new State();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            return new State();
        }
    }

    private sealed class State
    {
        public bool Wanted { get; set; }
        public int PerDay { get; set; } = UsualPerDay;
        public string Day { get; set; } = "";
        public int Today { get; set; }
        public HashSet<string> Failed { get; set; } = [];
    }
}
