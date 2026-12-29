using System.Text.Json;
using VpxStudio.Core.Play;
using VpxStudio.Core.Settings;

namespace VpxStudio.Core.Online;

/// <summary>The server's word for when a game began.</summary>
public sealed record GameTicket(string Ticket, DateTime Received);

/// <summary>A game that is to be sent.</summary>
/// <param name="Table">The table release in the table list.</param>
/// <param name="Score">Null when only achievements are sent.</param>
/// <param name="Ticket">Null when the server could not be reached as the game began. Its score then stays on this computer.</param>
/// <param name="Recorded">True when a recording of the game was kept, which the server may ask for.</param>
public sealed record GameToSend(string Table, string Rom, long? Score, int Seconds, int? MachineSeconds, string? Ticket, bool Recorded, FairPlay Fair, IReadOnlyList<string> Unlocks);

/// <summary>
/// Sends games to the server once the player has turned that on. What can't be sent now waits in a file and is sent later,
/// also after a restart. It touches the disk: call it from a worker.
/// </summary>
public sealed class ScoreOutbox(OnlineAccount account, SettingsStore settings, ScoreProofs proofs, string path)
{
    /// <summary>The most achievements the server takes at once.</summary>
    private const int MostUnlocks = 60;
    private const int MostWaiting = 200;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly SemaphoreSlim _sending = new(1);
    private int _isWaiting;

    /// <summary>The server takes one result a minute from a player.</summary>
    public TimeSpan Pause { get; set; } = TimeSpan.FromSeconds(65);

    /// <summary>How long to wait when the server can't be reached.</summary>
    public TimeSpan LongPause { get; set; } = TimeSpan.FromMinutes(10);

    public bool IsOn => account.IsSignedIn && settings.Read(current => current.SendScores);

    /// <summary>Asks for the ticket of a game that begins now. Null when nothing is to be sent, or the server can't be reached.</summary>
    public async Task<GameTicket?> BeginAsync(string? table)
    {
        if (table is null || !IsOn)
        {
            return null;
        }

        try
        {
            return new GameTicket(await account.WithKeyAsync(token => account.Server.BeginAsync(token, table)).ConfigureAwait(false), DateTime.UtcNow);
        }
        catch (OnlineException)
        {
            return null;
        }
    }

    /// <summary>What there is to send of a play. Null when it doesn't count online or there is nothing.</summary>
    /// <param name="recorded">The score a recording was kept of, if any.</param>
    /// <param name="unlocks">Every achievement of this table and of the collection, the newest first.</param>
    public static GameToSend? From(FinishedPlay play, string? table, GameTicket? ticket, TimeSpan played, TimeSpan? machine, FairPlay fair, long? recorded, IEnumerable<string> unlocks)
    {
        if (table is null || play.Rom.Length == 0 || play.Result is not { } result || result.Players > 1 || play.RuleChanges.Count > 0)
        {
            return null;
        }

        var score = play.Earlier.Append(result.CanBeHighScore ? result.OwnScore ?? 0 : 0).Max();
        var ids = unlocks.Distinct(StringComparer.Ordinal).Take(MostUnlocks).ToList();
        if (score == 0 && ids.Count == 0)
        {
            return null;
        }

        // The game can't have taken longer than the time since the server gave out the ticket.
        var seconds = (int)(ticket is null ? played : TimeSpan.FromTicks(Math.Min(played.Ticks, (DateTime.UtcNow - ticket.Received).Ticks))).TotalSeconds;
        return new GameToSend(table, play.Rom, score > 0 ? score : null, Math.Max(0, seconds), (int?)machine?.TotalSeconds, ticket?.Ticket, score > 0 && score == recorded, fair, ids);
    }

    /// <summary>Sends a game. Null when it has to wait.</summary>
    public async Task<ResultAnswer?> SendAsync(GameToSend game)
    {
        if (!IsOn)
        {
            return null;
        }

        await _sending.WaitAsync().ConfigureAwait(false);
        try
        {
            Write([.. Read().TakeLast(MostWaiting - 1), game]);
            return await SendWaitingAsync().ConfigureAwait(false) is { } sent && sent.Game == game.Ticket ? sent.Answer : null;
        }
        finally
        {
            _sending.Release();
        }
    }

    /// <summary>Sends what was left waiting.</summary>
    public async Task FlushAsync()
    {
        await _sending.WaitAsync().ConfigureAwait(false);
        try
        {
            if (IsOn)
            {
                await SendWaitingAsync().ConfigureAwait(false);
            }
            else
            {
                // Whoever turned it off, or signed out, doesn't want these to go out later under another account.
                File.Delete(path);
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
        }
        finally
        {
            _sending.Release();
        }
    }

    public int Waiting => Read().Count;

    private async Task<(string? Game, ResultAnswer Answer)?> SendWaitingAsync()
    {
        (string?, ResultAnswer)? last = null;
        while (Read() is { Count: > 0 } waiting)
        {
            var game = waiting[0];
            ResultAnswer answer;
            try
            {
                answer = await account.WithKeyAsync(token => account.Server.SendResultAsync(token, game)).ConfigureAwait(false);
                if (answer.Wants == "recording" && proofs.Find(game.Table) is var (proof, recording) && proof.Score == game.Score)
                {
                    await account.WithKeyAsync(async token =>
                    {
                        await account.Server.SendRecordingAsync(token, game.Table, recording).ConfigureAwait(false);
                        return true;
                    }).ConfigureAwait(false);
                }
            }
            catch (OnlineException error) when (error.IsPassing)
            {
                TryAgainIn(error.Code == "wait" ? Pause : LongPause);
                return null;
            }
            catch (OnlineException error)
            {
                // It will be refused every time.
                answer = new ResultAnswer(null, new ScoreAnswer(false, error.Code, error.Message, null));
            }

            Write(waiting.Skip(1));
            last = (game.Ticket, answer);
        }

        return last;
    }

    private void TryAgainIn(TimeSpan pause)
    {
        if (Interlocked.Exchange(ref _isWaiting, 1) == 0)
        {
            _ = Task.Run(async () =>
            {
                await Task.Delay(pause).ConfigureAwait(false);
                Volatile.Write(ref _isWaiting, 0);
                await FlushAsync().ConfigureAwait(false);
            });
        }
    }

    private IReadOnlyList<GameToSend> Read()
    {
        try
        {
            return File.Exists(path) ? JsonSerializer.Deserialize<List<GameToSend>>(File.ReadAllText(path), Json)?.Where(game => game is { Table: not null, Rom: not null, Fair: not null, Unlocks: not null }).ToList() ?? [] : [];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    private void Write(IEnumerable<GameToSend> games)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        File.WriteAllText(path + ".new", JsonSerializer.Serialize(games, Json));
        File.Move(path + ".new", path, overwrite: true);
    }
}
