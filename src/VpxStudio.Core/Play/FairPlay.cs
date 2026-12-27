using System.Security.Cryptography;
using VpxStudio.Core.Firmware;
using VpxStudio.Core.Library;

namespace VpxStudio.Core.Play;

/// <summary>Something in Visual Pinball that makes a game easier than it is for everyone else.</summary>
public enum PlayAid
{
    /// <summary>The ball can be moved with the mouse.</summary>
    BallControl,

    /// <summary>New balls can be thrown onto the table.</summary>
    ThrownBalls,

    /// <summary>The player has physics of their own, which tables that ask for them use. Most tables do not, so this alone proves nothing.</summary>
    OwnPhysics,
}

/// <summary>
/// What a table is played with: the checksums of its file and of the script beside it, and the aids that are switched on.
/// Only the table and Visual Pinball's own settings are read, never anything else on the computer.
/// </summary>
/// <param name="Table">The checksum of the table's file.</param>
/// <param name="Script">The checksum of the script beside it, or null when there is none.</param>
public sealed record FairPlay(string Table, string? Script, IReadOnlyList<PlayAid> Aids)
{
    /// <summary>Reads all of it. Null when the table can't be read. A table can be hundreds of megabytes: call it from a worker.</summary>
    /// <param name="settingsFile">Visual Pinball's settings file, or null when it has none.</param>
    public static FairPlay? Read(string tablePath, string? settingsFile)
    {
        try
        {
            var beside = TableScript.Beside(tablePath);
            return new FairPlay(ChecksumOf(tablePath), beside is null ? null : ChecksumOf(beside), AidsOf(tablePath, settingsFile));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>The aids that are switched on for a table.</summary>
    public static IReadOnlyList<PlayAid> AidsOf(string tablePath, string? settingsFile) => AidsIn([settingsFile, TableOptions.PathFor(tablePath)]);

    private static string ChecksumOf(string path)
    {
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 1 << 20);
        return Convert.ToHexStringLower(SHA256.HashData(file));
    }

    /// <summary>Reads the settings files in their order: what a later one sets counts.</summary>
    private static List<PlayAid> AidsIn(IEnumerable<string?> files)
    {
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in files.Where(File.Exists))
        {
            var section = "";
            foreach (var line in File.ReadLines(file!).Select(line => line.Trim()))
            {
                if (line.StartsWith('['))
                {
                    section = line.Trim('[', ']', ' ');
                }
                else if (!line.StartsWith(';') && line.IndexOf('=') is > 0 and var at && line[(at + 1)..].Trim() is { Length: > 0 } value)
                {
                    // An empty value stands for the usual one.
                    values[$"{section}/{line[..at].Trim()}"] = value;
                }
            }
        }

        var aids = new List<PlayAid>();
        if (IsOn("Editor/BallControlAlwaysOn"))
        {
            aids.Add(PlayAid.BallControl);
        }

        if (IsOn("Editor/ThrowBallsAlwaysOn"))
        {
            aids.Add(PlayAid.ThrownBalls);
        }

        if (values.Keys.Any(key => key.StartsWith("Player/FlipperPhysics", StringComparison.OrdinalIgnoreCase) || key.StartsWith("Player/TablePhysics", StringComparison.OrdinalIgnoreCase)))
        {
            aids.Add(PlayAid.OwnPhysics);
        }

        return aids;

        bool IsOn(string key) => values.TryGetValue(key, out var value) && value is not ("0" or "false");
    }
}
