using System.Text.Json;

namespace VpxStudio.Core.Play;

/// <summary>How a score was made, next to the recording of the play it is from.</summary>
/// <param name="FileId">The table release in the table list.</param>
/// <param name="MachineSeconds">How long the machine ran by its own clock. Far less than <paramref name="Seconds"/> for a game in slow motion, or one that was paused.</param>
public sealed record ScoreProof(string FileId, string Rom, long Score, DateTimeOffset Started, int Seconds, int MachineSeconds, FairPlay Fair);

/// <summary>
/// Keeps the recording of the best game on each table, and what it was played with. All of it stays on this computer.
/// It touches the disk: use it from a worker.
/// </summary>
public sealed class ScoreProofs(string folder)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>Keeps the proof of a new best score in place of the one before. False for a table that is not in the table list.</summary>
    public bool Keep(ScoreProof proof, GameRecording recording)
    {
        if (PathOf(proof.FileId) is not { } path)
        {
            return false;
        }

        Directory.CreateDirectory(folder);

        // Without its description a recording is nothing, so that one goes first and comes back last.
        File.Delete(path + ".json");
        File.WriteAllBytes(path + ".zip", recording.Packed);
        File.WriteAllText(path + ".json", JsonSerializer.Serialize(proof, Json));
        return true;
    }

    public (ScoreProof Proof, byte[] Recording)? Find(string fileId)
    {
        try
        {
            return PathOf(fileId) is { } path && File.Exists(path + ".json") && JsonSerializer.Deserialize<ScoreProof>(File.ReadAllText(path + ".json"), Json) is { Fair: not null } proof
                ? (proof, File.ReadAllBytes(path + ".zip"))
                : null;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    /// <summary>The id comes from the table list, and only a plain one becomes the name of a file.</summary>
    private string? PathOf(string fileId) =>
        fileId.Length is > 0 and <= 40 && fileId.All(letter => char.IsAsciiLetterOrDigit(letter) || letter is '-' or '_') ? Path.Combine(folder, fileId) : null;
}
