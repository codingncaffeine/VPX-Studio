using System.Security.Cryptography;
using System.Text;

namespace VpxStudio.Core.Library;

/// <summary>
/// The script beside a table. Visual Pinball runs a script file named after the table in place of the one inside
/// it, so a table can be corrected without changing the table's own file.
/// </summary>
public static class TableScript
{
    /// <summary>Ends a script this app wrote. The checksum is of the table's own script, which tells when the table has changed since.</summary>
    private const string Mark = "' Written by VPX Studio from the table's own script ";

    private static readonly EnumerationOptions AnyCase = new() { MatchCasing = MatchCasing.CaseInsensitive, IgnoreInaccessible = true };

    /// <summary>The script file Visual Pinball runs in place of the table's own, in the order it looks, or null when there is none.</summary>
    public static string? Beside(string tablePath)
    {
        var folder = Path.GetDirectoryName(Path.GetFullPath(tablePath))!;
        var name = Path.GetFileNameWithoutExtension(tablePath) + ".vbs";
        return Find(folder, name) ?? Find(Path.Combine(folder, "user"), name) ?? Find(Path.Combine(folder, "scripts"), name)
            ?? Find(folder, Path.GetFileName(folder) + ".vbs");
    }

    private static string? Find(string folder, string name) => !Directory.Exists(folder) ? null
        : Directory.EnumerateFiles(folder, "*.vbs", AnyCase).FirstOrDefault(path => Path.GetFileName(path).Equals(name, StringComparison.OrdinalIgnoreCase));

    /// <summary>The script Visual Pinball runs for a table: the one beside it, else its own. Null when neither can be read.</summary>
    public static string? InUse(string tablePath) => Beside(tablePath) is { } beside ? Text(File.ReadAllBytes(beside)) : VpxFile.ReadScript(tablePath);

    /// <summary>
    /// True when the script beside the table was written by this app for another version of the table, which it
    /// would now hold back.
    /// </summary>
    public static bool IsOutdated(string tablePath)
    {
        if (Beside(tablePath) is not { } beside || SourceOf(File.ReadAllBytes(beside)) is not { } source)
        {
            return false;
        }

        return VpxFile.ReadScript(tablePath) is { } own && !source.Equals(Checksum(Encoding.Latin1.GetBytes(own)), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Makes a table ask for another ROM, through a script beside it. The table's file stays as it is, and a script
    /// somebody else put there is copied first. Throws <see cref="InvalidOperationException"/>, with words for the player.
    /// </summary>
    public static void UseRom(string tablePath, string rom, DateTimeOffset now)
    {
        var beside = Beside(tablePath);
        var own = VpxFile.ReadScript(tablePath) is { } read ? Encoding.Latin1.GetBytes(read) : null;
        var ours = beside is not null && SourceOf(File.ReadAllBytes(beside)) is not null;

        // A script the app put there may be a corrected one, so the change goes on top of it, unless it is for an older version of the table.
        var script = beside is null || IsOutdated(tablePath) ? own : WithoutMark(File.ReadAllBytes(beside));
        if (script is null || own is null || VpxFile.WithRom(Encoding.Latin1.GetString(script), rom) is not { } changed)
        {
            throw new InvalidOperationException("The table's script could not be changed: the place where it names its ROM was not found.");
        }

        if (beside is not null && !ours)
        {
            Keep(beside, now);
        }

        Write(beside ?? Path.ChangeExtension(tablePath, ".vbs"), Encoding.Latin1.GetBytes(changed), own);
    }

    /// <summary>Takes away the script this app wrote beside a table, so that the table runs its own again.</summary>
    public static void RemoveOurs(string tablePath)
    {
        if (Beside(tablePath) is { } beside && SourceOf(File.ReadAllBytes(beside)) is not null)
        {
            File.Delete(beside);
        }
    }

    internal static void Write(string path, byte[] script, byte[] own)
    {
        var part = path + ".part";
        using (var file = File.Create(part))
        {
            file.Write(script);
            file.Write(Encoding.ASCII.GetBytes($"\r\n{Mark}{Checksum(own)}\r\n"));
        }

        File.Move(part, path, overwrite: true);
    }

    internal static void Keep(string path, DateTimeOffset now)
    {
        var copies = Path.Combine(Path.GetDirectoryName(path)!, "before-changes");
        Directory.CreateDirectory(copies);
        File.Copy(path, Path.Combine(copies, $"{Path.GetFileNameWithoutExtension(path)} {now.ToString("yyyy-MM-dd HH.mm.ss", System.Globalization.CultureInfo.InvariantCulture)}.vbs"), overwrite: true);
    }

    internal static string Checksum(byte[] script) => Convert.ToHexStringLower(SHA256.HashData(script));

    private static byte[] WithoutMark(byte[] script)
    {
        var at = Encoding.Latin1.GetString(script).LastIndexOf("\r\n" + Mark, StringComparison.Ordinal);
        return at < 0 ? script : script[..at];
    }

    /// <summary>The checksum in the mark at the end of a script this app wrote, or null for anybody else's.</summary>
    private static string? SourceOf(byte[] script)
    {
        var end = Encoding.Latin1.GetString(script.AsSpan(Math.Max(0, script.Length - 200)));
        var at = end.LastIndexOf(Mark, StringComparison.Ordinal);
        return at < 0 ? null : end[(at + Mark.Length)..].Trim();
    }

    private static string Text(byte[] script)
    {
        try
        {
            return new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(script).TrimStart('\uFEFF');
        }
        catch (DecoderFallbackException)
        {
            return Encoding.Latin1.GetString(script);
        }
    }
}
