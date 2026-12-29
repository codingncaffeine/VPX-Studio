namespace VpxStudio.Core.Play;

/// <summary>
/// Follows the games on a machine that is switched on. While it starts, a machine shows the last game's score, or fills
/// its memory with test patterns, so a score counts only once a new game has been seen to begin.
/// </summary>
/// <param name="saved">What the machine's file said before it was switched on, or null when there was none.</param>
public sealed class LiveGame(MachineReading? saved)
{
    private MachineReading? _start;
    private bool _begun;
    private bool _wasOver;
    private PlayResult? _last;

    /// <summary>What has been played so far, given what the machine says now. Null before the first game.</summary>
    public PlayResult? See(MachineReading now)
    {
        if (_start is null)
        {
            // What the file does not hold is held against the first look.
            _start = saved is null ? now : saved with { Scores = saved.Scores ?? now.Scores };
        }

        var games = PlayResult.Between(_start with { Scores = null }, now with { Scores = null })?.Games is > 0;

        // A game begins with every score at zero, or with some money on one machine, which only says that a game is on now.
        // While nobody plays, some machines show zeros as well, and say that no game is on.
        if (now.GameOver != true && (games || (_wasOver && now.GameOver == false) || (now.Scores is { } scores && scores.All(score => score == 0))))
        {
            _begun = true;
        }

        _wasOver = now.GameOver == true;

        if (now is { GameOver: true, Scores: null } && _begun && _last is { Scores.Count: > 0, Finished: false })
        {
            // The machine put its scores away before the end of the game was seen.
            return _last = _last with { Finished = true };
        }

        return _begun && PlayResult.Between(_start, now) is { } result ? _last = result : null;
    }
}
