using VpxStudio.Core.Firmware;

namespace VpxStudio.App.Services;

/// <summary>A machine's first setup that VPX Studio does by itself after its ROM was installed, for the table's page to show.</summary>
/// <param name="tablePath">The table whose machine it is.</param>
/// <param name="kind">The setup it gets.</param>
public sealed class SetupUnderway(string tablePath, SetupKind kind)
{
    private readonly CancellationTokenSource _stop = new();
    private readonly TaskCompletionSource<(bool Done, string? Error)> _ended = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public string TablePath { get; } = tablePath;
    public SetupKind Kind { get; } = kind;
    public DateTime Started { get; } = DateTime.UtcNow;
    public CancellationToken Token => _stop.Token;

    /// <summary>How it ended: done, or not, with words for the player unless the player stopped it.</summary>
    public Task<(bool Done, string? Error)> Ended => _ended.Task;

    /// <summary>Stops it, which leaves the table as it was.</summary>
    public void Stop() => _stop.Cancel();

    public void End(bool done, string? error = null) => _ended.TrySetResult((done, error));
}
