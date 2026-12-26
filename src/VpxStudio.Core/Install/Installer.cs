using SharpCompress.Archives;
using SharpCompress.Readers;

namespace VpxStudio.Core.Install;

public enum InstallKind
{
    Table,
    Rom,
    Backglass,

    /// <summary>Colors for a table's score display.</summary>
    Colors,

    /// <summary>Another set of sounds for a machine's software.</summary>
    Sounds,

    /// <summary>A pack of videos that plays along with a table.</summary>
    Videos,
}

/// <summary>Where a download goes: the table's folder, and the ROM names the game is known to use.</summary>
public sealed record InstallTarget(string TableFolder, IReadOnlyCollection<string> RomNames, string? ExpectedRom = null)
{
    public string RomFolder => Path.Combine(TableFolder, "pinmame", "roms");

    /// <summary>Every ROM name known for the machine, from the table list and the emulator's own list. A download that carries one of these names is that ROM.</summary>
    public IReadOnlyCollection<string> KnownRoms { get; init; } = [];

    /// <summary>The names of the scripts Visual Pinball ships itself. A download's copies of these are left out.</summary>
    public IReadOnlySet<string> CoreScripts { get; init; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

    /// <summary>Reads the names of the scripts in a Visual Pinball install's own scripts folder.</summary>
    public static IReadOnlySet<string> ScriptsOf(string? program)
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            var folder = program is null ? null : Path.Combine(Path.GetDirectoryName(Path.GetFullPath(program))!, "scripts");
            if (folder is not null && Directory.Exists(folder))
            {
                names.UnionWith(Directory.EnumerateFiles(folder, "*.vbs").Select(Path.GetFileName)!);
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException)
        {
        }

        return names;
    }
}

/// <summary>What an install wrote, and which of the user's own files it left alone.</summary>
public sealed record InstallReport(string Folder, IReadOnlyList<string> Installed, IReadOnlyList<string> Kept)
{
    /// <summary>Scripts in the download that Visual Pinball ships itself, and that were therefore left out.</summary>
    public IReadOnlyList<string> LeftOut { get; init; } = [];

    /// <summary>More to tell the user about what was done, in a sentence or two. Null when there is nothing to add.</summary>
    public string? Remark { get; init; }

    /// <summary>True when what was downloaded as a table has no table in it, so that there is nothing new to play.</summary>
    public bool HasNoTable { get; init; }
}

public sealed class InstallException(string message) : Exception(message);

/// <summary>
/// Puts a downloaded file where Visual Pinball looks for it. Archives come from the internet, so every
/// name in them is checked: nothing is ever written outside the table's folder.
/// </summary>
public static partial class Installer
{
    /// <summary>An archive that would unpack to more than this is refused.</summary>
    internal const long MaxBytes = 64L * 1024 * 1024 * 1024;
    internal const int MaxFiles = 50_000;

    private static readonly string[] ArchiveExtensions = [".zip", ".rar", ".7z"];

    private static readonly HashSet<string> CompanionFolders = new(StringComparer.OrdinalIgnoreCase)
    {
        "altsound", "cache", "medias", "music", "pinmame", "pupvideos", "scripts", "serum", "user", "vni",
    };

    private static readonly HashSet<string> Junk = new(StringComparer.OrdinalIgnoreCase) { ".DS_Store", "Thumbs.db", "desktop.ini" };

    public static Task<InstallReport> InstallAsync(string file, InstallKind kind, InstallTarget target, CancellationToken cancel = default) =>
        Task.Run(() => Install(file, kind, target, cancel), cancel);

    private static InstallReport Install(string file, InstallKind kind, InstallTarget target, CancellationToken cancel)
    {
        var installed = new List<string>();
        var kept = new List<string>();
        var leftOut = new List<string>();
        string? remark = null;
        try
        {
            if (kind == InstallKind.Rom)
            {
                remark = InstallRom(file, target, installed, cancel);
            }
            else if (kind == InstallKind.Backglass)
            {
                remark = InstallBackglass(file, target, installed, kept, cancel);
            }
            else if (kind is InstallKind.Colors or InstallKind.Sounds or InstallKind.Videos)
            {
                remark = InstallExtra(file, kind, target, installed, kept, cancel);
            }
            else if (IsArchive(file))
            {
                ExtractTable(file, target, installed, kept, leftOut, cancel);
            }
            else
            {
                var name = SafeSegments(Path.GetFileName(file)) is [var single] ? single : throw new InstallException("The download has no usable file name.");
                CopyInto(file, Path.Combine(target.TableFolder, name), target, installed, kept);
            }
        }
        catch (Exception error) when (error is SharpCompress.Common.SharpCompressException or InvalidDataException or InvalidOperationException or NotSupportedException)
        {
            throw new InstallException($"The download could not be unpacked: {error.Message}");
        }

        if (installed.Count == 0 && kept.Count == 0)
        {
            throw new InstallException("The download had nothing in it to install.");
        }

        var hasNoTable = kind == InstallKind.Table && !installed.Concat(kept).Any(path => path.EndsWith(".vpx", StringComparison.OrdinalIgnoreCase));
        if (hasNoTable)
        {
            remark = installed.Concat(kept).Any(path => path.EndsWith(".dif", StringComparison.OrdinalIgnoreCase))
                ? "It is a patch, not a complete table, so there is nothing new to play yet. It has to be applied to the table it was made for, with a separate program such as VPURemix."
                : "There is no table file in it, so there is nothing new to play.";
        }

        return new InstallReport(target.TableFolder, installed, kept) { LeftOut = leftOut, Remark = remark, HasNoTable = hasNoTable };
    }

    private static void ExtractTable(string file, InstallTarget target, List<string> installed, List<string> kept, List<string> leftOut, CancellationToken cancel)
    {
        using var archive = ArchiveFactory.Open(file, new ReaderOptions());
        var entries = archive.Entries.Where(entry => !entry.IsDirectory && entry.LinkTarget is null).ToList();
        if (entries.Any(entry => entry.IsEncrypted))
        {
            throw new InstallException("The download is protected by a password. Unpack it yourself with the password its author gives.");
        }

        if (entries.Count > MaxFiles || entries.Sum(entry => Math.Max(0, entry.Size)) > MaxBytes)
        {
            throw new InstallException("The download is too large to be a table.");
        }

        var paths = entries
            .Select(entry => (Key: entry.Key ?? "", Segments: SafeSegments(entry.Key)))
            .Where(item => item.Segments is { Length: > 0 } && item.Segments[0] != "__MACOSX" && !Junk.Contains(item.Segments[^1]))
            .ToList();

        // Many archives wrap everything in one folder; the table's own folder takes its place.
        var wrapped = paths.Count > 0
            && paths.All(item => item.Segments!.Length > 1)
            && paths.Select(item => item.Segments![0]).Distinct(StringComparer.OrdinalIgnoreCase).Count() == 1
            && !CompanionFolders.Contains(paths[0].Segments![0]);
        var files = paths.Select(item => (item.Key, Path: wrapped ? item.Segments![1..] : item.Segments!)).ToList();

        var context = Placement.Describe(target, files.Select(file => file.Path));
        var plan = new Dictionary<string, string>(StringComparer.Ordinal);
        var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (key, path) in files)
        {
            if (Placement.Place(path, context) is not { } place)
            {
                leftOut.Add(path[^1]);
                continue;
            }

            // Two files that would land on one name keep the places the archive gave them.
            var destination = Inside(target.TableFolder, Path.Combine([target.TableFolder, .. place]));
            if (!taken.Add(destination))
            {
                destination = Inside(target.TableFolder, Path.Combine([target.TableFolder, .. path]));
                taken.Add(destination);
            }

            plan[key] = destination;
        }

        // Visual Pinball finds a backglass by the table file's name, then by the folder's: a lone backglass
        // beside a lone table is given the table's name unless it already carries one of the two.
        var tables = plan.Where(item => IsAtRoot(target, item.Value, ".vpx")).ToList();
        var backglasses = plan.Where(item => IsAtRoot(target, item.Value, ".directb2s")).ToList();
        if (tables.Count == 1 && backglasses.Count == 1
            && !Path.GetFileNameWithoutExtension(backglasses[0].Value).Equals(Path.GetFileName(Path.GetFullPath(target.TableFolder).TrimEnd(Path.DirectorySeparatorChar)), StringComparison.OrdinalIgnoreCase))
        {
            plan[backglasses[0].Key] = Path.Combine(target.TableFolder, Path.GetFileNameWithoutExtension(tables[0].Value) + ".directb2s");
        }

        long written = 0;
        ForEachFile(archive, cancel, (key, open) =>
        {
            if (!plan.TryGetValue(key, out var destination))
            {
                return;
            }

            if (IsUsersOwn(target, destination) && File.Exists(destination))
            {
                kept.Add(destination);
                return;
            }

            using var source = open();
            written += Write(source, destination, MaxBytes - written, cancel);
            installed.Add(destination);
        });
        UnpackMusic(target, installed, MaxBytes - written, cancel);
    }

    /// <summary>
    /// Unpacks an archive called "Music" that came inside a download into the table's music folder, where the
    /// table's script looks for its tracks, and removes the archive. One that cannot be read is left as it is.
    /// </summary>
    private static void UnpackMusic(InstallTarget target, List<string> installed, long budget, CancellationToken cancel)
    {
        foreach (var nested in installed.Where(IsMusicArchive).ToList())
        {
            var tracks = new List<string>();
            try
            {
                using (var archive = ArchiveFactory.Open(nested, new ReaderOptions()))
                {
                    var files = archive.Entries.Where(entry => !entry.IsDirectory && entry.LinkTarget is null && !entry.IsEncrypted)
                        .Select(entry => (Key: entry.Key ?? "", Segments: SafeSegments(entry.Key)))
                        .Where(item => item.Segments is { Length: > 0 } && item.Segments[0] != "__MACOSX" && !Junk.Contains(item.Segments[^1]))
                        .ToList();
                    if (files.Count == 0 || files.Count > MaxFiles)
                    {
                        continue;
                    }

                    // The tracks may sit in a folder of their own inside the archive; the music folder takes its place.
                    var wrapped = files.All(item => item.Segments!.Length > 1)
                        && files.Select(item => item.Segments![0]).Distinct(StringComparer.OrdinalIgnoreCase).Count() == 1;
                    var plan = files.ToDictionary(
                        item => item.Key,
                        item => Inside(target.TableFolder, Path.Combine([target.TableFolder, "music", .. wrapped ? item.Segments![1..] : item.Segments!])),
                        StringComparer.Ordinal);
                    long written = 0;
                    ForEachFile(archive, cancel, (key, open) =>
                    {
                        if (plan.TryGetValue(key, out var destination))
                        {
                            using var source = open();
                            written += Write(source, destination, budget - written, cancel);
                            tracks.Add(destination);
                        }
                    });
                }

                File.Delete(nested);
                installed.Remove(nested);
                installed.AddRange(tracks);
            }
            catch (Exception error) when (error is SharpCompress.Common.SharpCompressException or InvalidDataException or InvalidOperationException or NotSupportedException or IOException)
            {
                // The archive stays where it is, for the user to unpack by hand.
            }
        }
    }

    private static bool IsMusicArchive(string path)
    {
        var name = Path.GetFileNameWithoutExtension(path);
        return IsArchive(path)
            && (name.Equals("music", StringComparison.OrdinalIgnoreCase)
                || name.StartsWith("music ", StringComparison.OrdinalIgnoreCase)
                || name.StartsWith("music_", StringComparison.OrdinalIgnoreCase)
                || name.StartsWith("music-", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Visits every file in an archive. Archives packed as one stream are read front to back, which is the
    /// only quick way through them; the others are read file by file.
    /// </summary>
    private static void ForEachFile(IArchive archive, CancellationToken cancel, Action<string, Func<Stream>> visit)
    {
        if (archive.IsSolid || archive.Type == SharpCompress.Common.ArchiveType.SevenZip)
        {
            using var reader = archive.ExtractAllEntries();
            while (reader.MoveToNextEntry())
            {
                cancel.ThrowIfCancellationRequested();
                if (!reader.Entry.IsDirectory && reader.Entry.LinkTarget is null && reader.Entry.Key is { } key)
                {
                    visit(key, reader.OpenEntryStream);
                }
            }

            return;
        }

        foreach (var entry in archive.Entries)
        {
            cancel.ThrowIfCancellationRequested();
            if (!entry.IsDirectory && entry.LinkTarget is null && entry.Key is { } key)
            {
                visit(key, entry.OpenEntryStream);
            }
        }
    }

    /// <summary>
    /// Installs a backglass under the name Visual Pinball looks for: the table file's name when the folder holds
    /// one table, the folder's name otherwise (which every table in the folder shares, and which a table added
    /// later will find). A backglass already there under that name is kept beside the new one. When a download
    /// has several, the first becomes the table's and the others are put beside it under their own names.
    /// </summary>
    private static string? InstallBackglass(string file, InstallTarget target, List<string> installed, List<string> kept, CancellationToken cancel)
    {
        const string Extension = ".directb2s";
        var folder = Path.GetFullPath(target.TableFolder).TrimEnd(Path.DirectorySeparatorChar);
        var tables = Directory.Exists(folder)
            ? Directory.GetFiles(folder, "*.vpx", new EnumerationOptions { MatchCasing = MatchCasing.CaseInsensitive })
            : [];
        var name = tables.Length == 1 ? Path.GetFileNameWithoutExtension(tables[0]) : Path.GetFileName(folder);
        var active = Path.Combine(folder, name + Extension);
        var count = 0;
        string? previous = null;

        void Take(string ownName, Func<Stream> open)
        {
            cancel.ThrowIfCancellationRequested();
            string destination;
            if (count++ == 0)
            {
                destination = active;
                if (File.Exists(active))
                {
                    previous = Path.Combine(folder, name + " (previous)" + Extension);
                    File.Move(active, previous, overwrite: true);
                    kept.Add(previous);
                }
            }
            else
            {
                destination = Inside(folder, Path.Combine(folder, ownName));
                if (destination.Equals(active, StringComparison.OrdinalIgnoreCase) || installed.Contains(destination, StringComparer.OrdinalIgnoreCase))
                {
                    destination = Path.Combine(folder, $"{Path.GetFileNameWithoutExtension(ownName)} ({count}){Extension}");
                }
            }

            using var source = open();
            Write(source, destination, MaxBytes, cancel);
            installed.Add(destination);
        }

        if (Path.GetExtension(file).Equals(Extension, StringComparison.OrdinalIgnoreCase))
        {
            Take(Path.GetFileName(file), () => File.OpenRead(file));
        }
        else if (IsArchive(file))
        {
            using var archive = ArchiveFactory.Open(file, new ReaderOptions());
            if (archive.Entries.Any(entry => entry.IsEncrypted))
            {
                throw new InstallException("The download is protected by a password. Unpack it yourself with the password its author gives.");
            }

            // Sorted by name, so the same download always makes the same one the table's.
            var wanted = archive.Entries
                .Where(entry => !entry.IsDirectory && entry.LinkTarget is null)
                .Select(entry => (Key: entry.Key ?? "", Segments: SafeSegments(entry.Key)))
                .Where(item => item.Segments is { Length: > 0 } && item.Segments[0] != "__MACOSX"
                    && Path.GetExtension(item.Segments[^1]).Equals(Extension, StringComparison.OrdinalIgnoreCase))
                .OrderBy(item => item.Segments![^1], StringComparer.OrdinalIgnoreCase)
                .ToList();
            var streams = new Dictionary<string, byte[]>(StringComparer.Ordinal);
            ForEachFile(archive, cancel, (key, open) =>
            {
                if (wanted.Any(item => item.Key == key))
                {
                    using var source = open();
                    using var copy = new MemoryStream();
                    source.CopyTo(copy);
                    streams[key] = copy.ToArray();
                }
            });
            foreach (var item in wanted.Where(item => streams.ContainsKey(item.Key)))
            {
                Take(item.Segments![^1], () => new MemoryStream(streams[item.Key]));
            }
        }

        if (count == 0)
        {
            throw new InstallException("The download has no backglass in it.");
        }

        return string.Join(' ', new[]
        {
            $"The table's backglass is now \"{Path.GetFileName(active)}\".",
            previous is null ? null : $"The one before is kept as \"{Path.GetFileName(previous)}\".",
            count switch { 1 => null, 2 => "The other backglass in the download is beside it.", _ => $"The other {count - 1} backglasses in the download are beside it." },
        }.Where(part => part is not null));
    }

    /// <summary>
    /// Installs a ROM. The emulator finds a ROM by the name of its archive, not by what is inside, so the name
    /// is what has to be right: a download that carries a name known for the machine keeps it, and any other
    /// (a maker's own file name, a browser's "download (3)") is given the name the table asks for.
    /// </summary>
    private static string? InstallRom(string file, InstallTarget target, List<string> installed, CancellationToken cancel)
    {
        var own = Path.GetFileNameWithoutExtension(file).ToLowerInvariant();
        var known = target.RomNames.Concat(target.KnownRoms).Append(target.ExpectedRom).OfType<string>().ToHashSet(StringComparer.OrdinalIgnoreCase);
        var name = known.Contains(own) ? own
            : target.ExpectedRom ?? (LooksLikeRomName(own) ? own : target.RomNames.FirstOrDefault() ?? own);
        if (SafeSegments(name + ".zip") is not [var safe])
        {
            throw new InstallException("The download has no usable file name.");
        }

        var path = Path.Combine(target.RomFolder, safe.ToLowerInvariant());
        var renamed = !own.Equals(name, StringComparison.OrdinalIgnoreCase)
            ? $"It was saved as \"{Path.GetFileName(path)}\", the name the table looks for."
            : null;

        // Game code that comes as a bare file is put in an archive of its own under the ROM's name.
        if (Path.GetExtension(file).Equals(".bin", StringComparison.OrdinalIgnoreCase))
        {
            if (target.ExpectedRom is null)
            {
                throw new InstallException("VPX Studio does not know which ROM this file is, so it cannot name it for the table.");
            }

            Directory.CreateDirectory(target.RomFolder);
            var part = path + ".part";
            try
            {
                using (var zip = System.IO.Compression.ZipFile.Open(part, System.IO.Compression.ZipArchiveMode.Create))
                {
                    cancel.ThrowIfCancellationRequested();
                    System.IO.Compression.ZipFileExtensions.CreateEntryFromFile(zip, file, Path.GetFileName(file));
                }

                File.Move(part, path, overwrite: true);
            }
            finally
            {
                File.Delete(part);
            }

            installed.Add(path);
            return renamed;
        }

        if (!IsArchive(file) && !StartsLikeZip(file))
        {
            throw new InstallException("The download is not a ROM archive Visual Pinball can use.");
        }

        var inner = new List<string>();
        using (var archive = ArchiveFactory.Open(file, new ReaderOptions()))
        {
            if (archive.Entries.Any(entry => entry.IsEncrypted))
            {
                throw new InstallException("The download is protected by a password. Unpack it yourself with the password its author gives.");
            }

            // A download that holds ROM archives is a wrapper around them: each one is taken out as it is.
            long written = 0;
            ForEachFile(archive, cancel, (key, open) =>
            {
                var segments = SafeSegments(key);
                if (segments is not { Length: > 0 } || segments[0] == "__MACOSX" || !Path.GetExtension(segments[^1]).Equals(".zip", StringComparison.OrdinalIgnoreCase))
                {
                    return;
                }

                var destination = Path.Combine(target.RomFolder, segments[^1].ToLowerInvariant());
                using var source = open();
                written += Write(source, destination, MaxBytes - written, cancel);
                inner.Add(destination);
            });
        }

        if (inner.Count > 0)
        {
            installed.AddRange(inner);
            return null;
        }

        if (!StartsLikeZip(file))
        {
            throw new InstallException("The download is not a ROM archive Visual Pinball can use.");
        }

        using var copy = File.OpenRead(file);
        Write(copy, path, MaxBytes, cancel);
        installed.Add(path);
        return renamed;
    }

    private static void CopyInto(string file, string destination, InstallTarget target, List<string> installed, List<string> kept)
    {
        destination = Inside(target.TableFolder, destination);
        if (IsUsersOwn(target, destination) && File.Exists(destination))
        {
            kept.Add(destination);
            return;
        }

        using var source = File.OpenRead(file);
        Write(source, destination, MaxBytes, CancellationToken.None);
        installed.Add(destination);
    }

    /// <summary>Writes beside the destination and renames, so a failed install never leaves half a file under a real name.</summary>
    private static long Write(Stream source, string destination, long budget, CancellationToken cancel)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        var part = destination + ".part";
        long written = 0;
        try
        {
            using (var target = File.Create(part))
            {
                var buffer = new byte[128 * 1024];
                int read;
                while ((read = source.Read(buffer, 0, buffer.Length)) > 0)
                {
                    cancel.ThrowIfCancellationRequested();
                    written += read;
                    if (written > budget)
                    {
                        throw new InstallException("The download is too large to be a table.");
                    }

                    target.Write(buffer, 0, read);
                }
            }

            File.Move(part, destination, overwrite: true);
            return written;
        }
        finally
        {
            File.Delete(part);
        }
    }

    /// <summary>The parts of a path from an archive, or null when the path is one no honest archive would hold.</summary>
    internal static string[]? SafeSegments(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || path.StartsWith('/') || path.StartsWith('\\'))
        {
            return null;
        }

        var segments = new List<string>();
        foreach (var raw in path.Split('/', '\\'))
        {
            var segment = raw.TrimEnd(' ', '.');
            if (raw is "" or ".")
            {
                continue;
            }

            if (raw == ".." || segment.Length == 0 || segment.Contains(':') || segment.Any(char.IsControl))
            {
                return null;
            }

            // Names Windows cannot hold are written with a harmless character in place of the bad one.
            segments.Add(string.Concat(segment.Select(c => c is '<' or '>' or '"' or '|' or '?' or '*' ? '_' : c)));
        }

        return segments.Count > 0 ? [.. segments] : null;
    }

    /// <summary>The destination, after making sure it really is inside the folder.</summary>
    private static string Inside(string folder, string destination)
    {
        var root = Path.GetFullPath(folder).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var full = Path.GetFullPath(destination);
        return full.StartsWith(root, StringComparison.Ordinal)
            ? full
            : throw new InstallException("The download tried to write outside the table's folder, so it was not installed.");
    }

    /// <summary>Settings, scores and saved state are the user's: a download never replaces them.</summary>
    private static bool IsUsersOwn(InstallTarget target, string destination)
    {
        var relative = Path.GetRelativePath(target.TableFolder, destination).Replace('\\', '/');
        return relative.EndsWith(".ini", StringComparison.OrdinalIgnoreCase)
            || relative.StartsWith("user/", StringComparison.OrdinalIgnoreCase)
            || relative.StartsWith("pinmame/nvram/", StringComparison.OrdinalIgnoreCase)
            || relative.StartsWith("pinmame/cfg/", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsAtRoot(InstallTarget target, string destination, string extension) =>
        Path.GetExtension(destination).Equals(extension, StringComparison.OrdinalIgnoreCase)
        && string.Equals(Path.GetDirectoryName(destination), Path.GetFullPath(target.TableFolder).TrimEnd(Path.DirectorySeparatorChar), StringComparison.Ordinal);

    private static bool IsArchive(string file) =>
        ArchiveExtensions.Contains(Path.GetExtension(file), StringComparer.OrdinalIgnoreCase);

    private static bool StartsLikeZip(string file)
    {
        using var stream = File.OpenRead(file);
        Span<byte> magic = stackalloc byte[2];
        return stream.Read(magic) == 2 && magic[0] == 'P' && magic[1] == 'K';
    }

    private static bool LooksLikeRomName(string name) =>
        name.Length is >= 2 and <= 24 && name.All(c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c is '_' or '-');
}
