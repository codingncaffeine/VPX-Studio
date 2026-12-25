using VpxStudio.Core.Library;

namespace VpxStudio.Core.Media;

/// <summary>
/// The pictures and videos that belong to a table: files in the "medias" folder beside it, named "(Type) name.png" after the
/// table or its folder. Other front ends read and write the same files. Everything here touches the disk: call it from a worker.
/// </summary>
public static class TableArt
{
    public const string Wheel = "Wheel", Playfield = "Playfield", Backglass = "Backglass";

    public static IReadOnlyList<string> Types { get; } = [Wheel, Playfield, Backglass];

    private static readonly string[] Pictures = [".png", ".apng", ".jpg", ".jpeg", ".webp", ".gif"];

    private static readonly string[] Videos = [".mp4", ".mkv", ".webm", ".avi", ".mov", ".mpg", ".mpeg", ".m4v", ".f4v", ".wmv", ".flv"];

    /// <summary>The table's picture of a type, or null when it has none.</summary>
    public static string? Find(LocalTable table, string type) => Find(table, type, Pictures);

    /// <summary>The table's video of a type, or null when it has none.</summary>
    public static string? FindVideo(LocalTable table, string type) => Find(table, type, Videos);

    private static string? Find(LocalTable table, string type, string[] extensions)
    {
        try
        {
            var folder = FolderOf(table);
            if (!Directory.Exists(folder))
            {
                return null;
            }

            // The table's own name goes before the folder's, which several tables can share.
            var files = Directory.EnumerateFiles(folder).Where(file => extensions.Contains(Path.GetExtension(file), StringComparer.OrdinalIgnoreCase)).ToList();
            return new[] { table.Name, Path.GetFileName(table.Folder) }
                .Select(name => files.FirstOrDefault(file => Path.GetFileNameWithoutExtension(file).Equals($"({type}) {name}", StringComparison.OrdinalIgnoreCase)))
                .FirstOrDefault(file => file is not null);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>The types a table has no picture of.</summary>
    public static IReadOnlyList<string> Missing(LocalTable table) => Types.Where(type => Find(table, type) is null).ToList();

    /// <summary>Puts a picture beside a table. One that is there already stays as it is; false when these bytes are no picture.</summary>
    public static bool Save(LocalTable table, string type, byte[] picture)
    {
        if (ExtensionOf(picture) is not { } extension)
        {
            return false;
        }

        return Write(table, type, picture, extension, Pictures);
    }

    /// <summary>Puts a video beside a table. One that is there already stays as it is; false when these bytes are no video.</summary>
    public static bool SaveVideo(LocalTable table, string type, byte[] video)
    {
        if (video.Length < 12 || !video.AsSpan(4).StartsWith("ftyp"u8))
        {
            return false;
        }

        return Write(table, type, video, ".mp4", Videos);
    }

    /// <summary>False when the table is gone by now: its folder must not come back.</summary>
    private static bool Write(LocalTable table, string type, byte[] bytes, string extension, string[] sameKind)
    {
        if (!File.Exists(table.TablePath))
        {
            return false;
        }

        if (Find(table, type, sameKind) is not null)
        {
            return true;
        }

        var folder = FolderOf(table);
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, $"({type}) {table.Name}{extension}");
        var part = path + ".part";
        try
        {
            File.WriteAllBytes(part, bytes);
            File.Move(part, path, overwrite: false);
        }
        finally
        {
            File.Delete(part);
        }

        return true;
    }

    private static string FolderOf(LocalTable table) => Path.Combine(table.Folder, "medias");

    /// <summary>What kind of picture the bytes are, by how they begin, whatever the address they came from was called.</summary>
    private static string? ExtensionOf(ReadOnlySpan<byte> bytes) =>
        bytes.Length > 8 && bytes[0] == 0x89 && bytes[1..].StartsWith("PNG"u8) ? ".png"
        : bytes.Length > 3 && bytes[0] == 0xFF && bytes[1] == 0xD8 && bytes[2] == 0xFF ? ".jpg"
        : bytes.Length > 12 && bytes.StartsWith("RIFF"u8) && bytes[8..].StartsWith("WEBP"u8) ? ".webp"
        : bytes.StartsWith("GIF8"u8) ? ".gif"
        : null;
}
