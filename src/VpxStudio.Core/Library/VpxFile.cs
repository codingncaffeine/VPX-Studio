using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace VpxStudio.Core.Library;

/// <summary>What a table's file says about itself, in its author's words.</summary>
/// <param name="Bytes">The size of the file.</param>
/// <param name="Saved">When the author last saved it.</param>
public sealed record TableDetails(long Bytes, DateTime? Saved, string? Author, string? Released, string? Blurb, string? Description, string? Rules);

/// <summary>What was found in a table's script, and the size and date of the files it was found in, which tell whether it still holds.</summary>
internal sealed record ReadTable(string Path, long Length, DateTime Written, string? Beside, long BesideLength, DateTime BesideWritten, string? Rom, string? Emulator, string? HardwareScript, bool HasScript, string? Checksum, string? ScoreName);

/// <summary>
/// Reads what is needed from a table file without running anything: the table's script, and from it the
/// name of the ROM the table asks for. A table file is a compound file (the format old Office documents
/// use) with the script inside its game data. Table files come from the internet, so every size and link
/// in one is checked before it is followed.
/// </summary>
public static partial class VpxFile
{
    private const uint EndOfChain = 0xFFFFFFFE;
    private const uint MaxRegular = 0xFFFFFFFA;
    private const int MaxScriptBytes = 32 * 1024 * 1024;

    private static readonly ConcurrentDictionary<string, ReadTable> Known = new(StringComparer.Ordinal);

    /// <summary>The script names its ROM in a line like: Const cGameName = "abc_123"</summary>
    [GeneratedRegex(@"\bcGameName\s*=\s*""(?<rom>[A-Za-z0-9_\-]{2,32})""", RegexOptions.IgnoreCase)]
    private static partial Regex NamedConstant();

    /// <summary>Some scripts hand the name straight to the controller: .GameName = "abc_123". A score display's name does not count.</summary>
    [GeneratedRegex(@"(?:(?<=\bController)|(?<!\w))\.GameName\s*=\s*""(?<rom>[A-Za-z0-9_\-]{2,32})""", RegexOptions.IgnoreCase)]
    private static partial Regex DirectAssignment();

    [GeneratedRegex(@"\bSet\s+(?<name>\w+)\s*=\s*CreateObject\s*\(\s*""\w+\.Controller""\s*\)", RegexOptions.IgnoreCase)]
    private static partial Regex ControllerName();

    [GeneratedRegex(@"\b(?<name>\w+)\.GameName\s*=\s*""(?<rom>[A-Za-z0-9_\-]{2,32})""", RegexOptions.IgnoreCase)]
    private static partial Regex AnyAssignment();

    /// <summary>
    /// The ROM the table's script asks for, in lower case, or null when the table names none (a table with no
    /// ROM, or a script that works the name out some other way). The answer is remembered until the file changes.
    /// </summary>
    public static string? RequiredRom(string tablePath) => Describe(tablePath).Rom;

    /// <summary>
    /// The emulator the table's script creates its controller from ("VPinMAME" for the one built into Visual
    /// Pinball), or null for a table that emulates nothing.
    /// </summary>
    public static string? Emulator(string tablePath) => Describe(tablePath).Emulator;

    /// <summary>The name the table's script saves its high scores under, or null when it saves none.</summary>
    public static string? ScoreName(string tablePath) => Describe(tablePath).ScoreName;

    /// <summary>True when the table's script could be read, so that "it names no ROM" is a finding and not a blank.</summary>
    public static bool HasScript(string tablePath) => Describe(tablePath).HasScript;

    /// <summary>
    /// The hardware script the table's script loads ("wpc.vbs"), which says what electronics the machine has, or
    /// null for a table that loads none.
    /// </summary>
    public static string? HardwareScript(string tablePath) => Describe(tablePath).HardwareScript;

    /// <summary>The checksum of the script inside the table's own file, or null when it cannot be read or a script beside the table is used.</summary>
    public static string? ScriptChecksum(string tablePath) => Describe(tablePath).Checksum;

    /// <summary>What is known about these tables' scripts, to be kept until the next start.</summary>
    internal static List<ReadTable> Remembered(IEnumerable<string> tablePaths) => tablePaths.Select(path => Known.GetValueOrDefault(path)).OfType<ReadTable>().ToList();

    /// <summary>Takes back what was kept. Each table's file is still checked for changes, but only a changed one is opened.</summary>
    internal static void Remember(IEnumerable<ReadTable> read)
    {
        foreach (var one in read.Where(one => one?.Path is not null))
        {
            Known.TryAdd(one.Path, one);
        }
    }

    private static (string? Rom, string? Emulator, string? HardwareScript, bool HasScript, string? Checksum, string? ScoreName) Describe(string tablePath)
    {
        try
        {
            var info = new FileInfo(tablePath);
            if (!info.Exists)
            {
                return (null, null, null, false, null, null);
            }

            // A script beside the table is the one that runs, so it is the one that is read.
            var beside = TableScript.Beside(tablePath);
            var besideInfo = beside is null ? null : new FileInfo(beside);
            var besideLength = besideInfo?.Length ?? 0;
            var besideWritten = besideInfo?.LastWriteTimeUtc ?? default;
            if (Known.TryGetValue(tablePath, out var known) && known.Length == info.Length && known.Written == info.LastWriteTimeUtc
                && known.Beside == beside && known.BesideLength == besideLength && known.BesideWritten == besideWritten)
            {
                return (known.Rom, known.Emulator, known.HardwareScript, known.HasScript, known.Checksum, known.ScoreName);
            }

            var script = TableScript.InUse(tablePath);
            var rom = script is null ? null : RomIn(script);
            var emulator = script is null ? null : EmulatorIn(script);
            var hardware = script is null ? null : HardwareScriptIn(script);
            var scores = script is null ? null : OwnScores.NameIn(script);
            var checksum = script is null || beside is not null ? null : TableScript.Checksum(Encoding.Latin1.GetBytes(script));
            Known[tablePath] = new ReadTable(tablePath, info.Length, info.LastWriteTimeUtc, beside, besideLength, besideWritten, rom, emulator, hardware, script is not null, checksum, scores);
            return (rom, emulator, hardware, script is not null, checksum, scores);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return (null, null, null, false, null, null);
        }
    }

    /// <summary>
    /// The hardware script a table's script loads, in lower case, ignoring lines that are commented out. The
    /// usual helper is given it by name: LoadVPM "01560000", "wpc.vbs", 3.26
    /// </summary>
    public static string? HardwareScriptIn(string script)
    {
        foreach (Match match in HardwareLoad().Matches(script))
        {
            if (IsLive(script, match))
            {
                return match.Groups["file"].Value.ToLowerInvariant();
            }
        }

        return null;
    }

    [GeneratedRegex(@"\bLoadVPM(ALT)?\b[ \t(]*""[^""\r\n]*""[ \t]*,[ \t]*""(?<file>[\w\-. ]{1,40}\.vbs)""", RegexOptions.IgnoreCase)]
    private static partial Regex HardwareLoad();

    /// <summary>The emulator a script creates its controller from, or null when it creates none.</summary>
    public static string? EmulatorIn(string script)
    {
        foreach (Match match in Emulator().Matches(script))
        {
            if (IsLive(script, match))
            {
                // The usual helper loads the emulator built into Visual Pinball.
                return match.Groups["name"].Success ? match.Groups["name"].Value : "VPinMAME";
            }
        }

        return null;
    }

    /// <summary>
    /// A script that emulates a real machine creates a controller for it, whichever emulator that is, or loads
    /// one through the usual helper.
    /// </summary>
    [GeneratedRegex(@"CreateObject\s*\(\s*""(?<name>\w+)\.Controller""\s*\)|\bLoadVPM(ALT)?\b", RegexOptions.IgnoreCase)]
    private static partial Regex Emulator();

    /// <summary>
    /// The ROM name a script asks for, ignoring lines that are commented out. A script that does not load the
    /// emulator asks for none: original tables use the same name for other things, such as their score display.
    /// </summary>
    public static string? RomIn(string script)
    {
        if (!Emulator().Matches(script).Any(match => IsLive(script, match)))
        {
            return null;
        }

        return RomNames(script).FirstOrDefault()?.Value.ToLowerInvariant();
    }

    /// <summary>The places where a script names its ROM, the surest first.</summary>
    private static IEnumerable<Group> RomNames(string script)
    {
        // A script may call its controller anything. What it creates one as is its name.
        var controllers = ControllerName().Matches(script).Where(match => IsLive(script, match)).Select(match => match.Groups["name"].Value).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return NamedConstant().Matches(script).Concat(DirectAssignment().Matches(script))
            .Concat(AnyAssignment().Matches(script).Where(match => controllers.Contains(match.Groups["name"].Value)))
            .Where(match => IsLive(script, match)).Select(match => match.Groups["rom"]);
    }

    /// <summary>A script that asks for another ROM wherever it names the one it asks for now, or null when it names none.</summary>
    internal static string? WithRom(string script, string rom)
    {
        if (RomIn(script) is not { } now)
        {
            return null;
        }

        var places = RomNames(script).DistinctBy(name => name.Index)
            .Where(name => name.Value.Equals(now, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(name => name.Index).ToList();
        foreach (var place in places)
        {
            script = string.Concat(script.AsSpan(0, place.Index), rom, script.AsSpan(place.Index + place.Length));
        }

        return script;
    }

    /// <summary>False when an apostrophe earlier on the line makes the match a comment: authors leave other ROMs that way.</summary>
    private static bool IsLive(string script, Match match)
    {
        var lineStart = script.LastIndexOfAny(['\n', '\r'], match.Index) + 1;
        return !script.AsSpan(lineStart, match.Index - lineStart).Contains('\'');
    }

    /// <summary>What a table's file says about itself. Empty for a file that says nothing or cannot be read.</summary>
    public static TableDetails ReadDetails(string tablePath)
    {
        try
        {
            using var file = File.OpenRead(tablePath);
            string? Read(string name) =>
                ReadStream(file, name) is { Length: < MostDetailBytes } data && PictureLink().Replace(Encoding.Unicode.GetString(data), "").Trim('\0', ' ', '\r', '\n', '\t') is { Length: > 0 } text ? text : null;

            // The program writes the date as "Thu Jun 11 22:09:31 2026".
            var saved = Read("TableSaveDate") is { } date
                && DateTime.TryParseExact(date, ["ddd MMM d HH:mm:ss yyyy", "ddd MMM  d HH:mm:ss yyyy"], CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces, out var at) ? at : (DateTime?)null;
            return new TableDetails(file.Length, saved, Read("AuthorName"), Read("ReleaseDate"), Read("TableBlurb"), Read("TableDescription"), Read("TableRules"));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException or EndOfStreamException
            or ArgumentException or IndexOutOfRangeException or OverflowException)
        {
            return new TableDetails(0, null, null, null, null, null, null);
        }
    }

    private const int MostDetailBytes = 256 * 1024;

    /// <summary>A link to a picture inside the table, which some authors have in place of the rules: ![Rules](card)</summary>
    [GeneratedRegex(@"!\[[^\]\r\n]*\]\([^)\r\n]*\)", RegexOptions.CultureInvariant)]
    private static partial Regex PictureLink();

    /// <summary>The script inside the table's own file, or null when the file is not a table this can read.</summary>
    public static string? ReadScript(string tablePath)
    {
        try
        {
            using var file = File.OpenRead(tablePath);
            return ReadStream(file, "GameData") is { } data && ScriptIn(data) is { } script ? Encoding.Latin1.GetString(script) : null;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException or EndOfStreamException
            or ArgumentException or IndexOutOfRangeException or OverflowException)
        {
            // Whatever is wrong with the file, it is not a table whose script can be read.
            return null;
        }
    }

    /// <summary>
    /// Finds the script in the game data, which is a run of records: a length, a four-letter tag, the data.
    /// The script's record is the one tagged CODE, and its text follows with a length of its own.
    /// </summary>
    private static byte[]? ScriptIn(byte[] data)
    {
        var position = 0;
        while (position + 8 <= data.Length)
        {
            var length = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(position));
            if (length < 4 || length > data.Length - position - 4)
            {
                break;
            }

            if (data.AsSpan(position + 4, 4).SequenceEqual("CODE"u8))
            {
                return TextAt(data, position + 8);
            }

            position += 4 + length;
        }

        // A record this does not understand ended the walk: look for the tag itself.
        var found = data.AsSpan().IndexOf("CODE"u8);
        return found < 0 ? null : TextAt(data, found + 4);
    }

    private static byte[]? TextAt(byte[] data, int position)
    {
        if (position + 4 > data.Length)
        {
            return null;
        }

        var length = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(position));
        return length <= 0 || length > data.Length - position - 4 ? null : data.AsSpan(position + 4, length).ToArray();
    }

    /// <summary>The parts a table is made of, each as the file has it. None when the file is not a table this can read.</summary>
    internal static IReadOnlyList<byte[]> ReadItems(string tablePath)
    {
        try
        {
            using var file = File.OpenRead(tablePath);
            return ReadStreams(file, name => name.StartsWith("GameItem", StringComparison.Ordinal), single: false).Where(item => item.Length >= 4).ToList();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException or EndOfStreamException
            or ArgumentException or IndexOutOfRangeException or OverflowException)
        {
            return [];
        }
    }

    /// <summary>Reads one named stream out of a compound file.</summary>
    private static byte[]? ReadStream(Stream file, string name) => ReadStreams(file, one => one == name, single: true).FirstOrDefault();

    /// <summary>Reads streams out of a compound file: the first one with a name that is wanted, or all of them.</summary>
    private static List<byte[]> ReadStreams(Stream file, Func<string, bool> isWanted, bool single)
    {
        var header = new byte[512];
        file.Position = 0;
        file.ReadExactly(header);
        if (!header.AsSpan(0, 8).SequenceEqual(new byte[] { 0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1 }))
        {
            return [];
        }

        var sectorShift = BinaryPrimitives.ReadUInt16LittleEndian(header.AsSpan(30));
        var miniShift = BinaryPrimitives.ReadUInt16LittleEndian(header.AsSpan(32));
        if (sectorShift is not (9 or 12) || miniShift != 6)
        {
            return [];
        }

        var sectorSize = 1 << sectorShift;
        var sectors = (file.Length / sectorSize) + 1;
        var fatSectorCount = BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(44));
        var directoryStart = BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(48));
        var miniCutoff = BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(56));
        var miniFatStart = BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(60));
        var difatStart = BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(68));
        if (fatSectorCount > sectors)
        {
            return [];
        }

        byte[] Sector(uint number)
        {
            if (number > MaxRegular || number >= sectors)
            {
                throw new InvalidDataException();
            }

            var sector = new byte[sectorSize];
            file.Position = (number + 1L) * sectorSize;
            file.ReadExactly(sector);
            return sector;
        }

        // The table of which sector follows which is itself spread over sectors, listed in the header and beyond.
        var fatSectors = new List<uint>();
        for (var i = 0; i < 109 && fatSectors.Count < fatSectorCount; i++)
        {
            fatSectors.Add(BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(76 + (i * 4))));
        }

        for (var next = difatStart; next <= MaxRegular && fatSectors.Count < fatSectorCount;)
        {
            var more = Sector(next);
            for (var i = 0; i < (sectorSize / 4) - 1 && fatSectors.Count < fatSectorCount; i++)
            {
                fatSectors.Add(BinaryPrimitives.ReadUInt32LittleEndian(more.AsSpan(i * 4)));
            }

            next = BinaryPrimitives.ReadUInt32LittleEndian(more.AsSpan(sectorSize - 4));
        }

        // A big table has thousands of these sectors, spread all over the file, and only a few matter here: each is
        // read when it is first asked for.
        var perSector = sectorSize / 4;
        var fatLength = fatSectors.Count * perSector;
        var fatRead = new byte[]?[fatSectors.Count];
        uint After(uint sector)
        {
            var part = fatRead[sector / perSector] ??= Sector(fatSectors[(int)(sector / perSector)]);
            return BinaryPrimitives.ReadUInt32LittleEndian(part.AsSpan((int)(sector % perSector) * 4));
        }

        byte[] Chain(uint start, long size)
        {
            if (size < 0 || size > MaxScriptBytes * 4L)
            {
                throw new InvalidDataException();
            }

            var result = new byte[size];
            var written = 0L;
            var steps = 0;
            for (var next = start; written < size; next = After(next))
            {
                if (next >= fatLength || ++steps > fatLength)
                {
                    throw new InvalidDataException();
                }

                var sector = Sector(next);
                var take = (int)Math.Min(sectorSize, size - written);
                sector.AsSpan(0, take).CopyTo(result.AsSpan((int)written));
                written += take;
            }

            return result;
        }

        // The directory: one 128-byte entry per storage and stream.
        var directory = new List<byte>();
        var directorySteps = 0;
        for (var next = directoryStart; next <= MaxRegular; next = After(next))
        {
            if (next >= fatLength || ++directorySteps > fatLength)
            {
                return [];
            }

            directory.AddRange(Sector(next));
        }

        var entries = directory.ToArray();
        (uint Start, long Size)? root = null;
        var wanted = new List<(uint Start, long Size)>();
        for (var offset = 0; offset + 128 <= entries.Length; offset += 128)
        {
            var entry = entries.AsSpan(offset, 128);
            var nameBytes = BinaryPrimitives.ReadUInt16LittleEndian(entry[64..]);
            if (nameBytes is < 2 or > 64)
            {
                continue;
            }

            var entryName = Encoding.Unicode.GetString(entry[..(nameBytes - 2)]);
            var type = entry[66];
            var start = BinaryPrimitives.ReadUInt32LittleEndian(entry[116..]);
            var size = (long)BinaryPrimitives.ReadUInt64LittleEndian(entry[120..]);
            if (sectorShift == 9)
            {
                size &= 0xFFFFFFFF;
            }

            if (type == 5)
            {
                root = (start, size);
            }
            else if (type == 2 && (!single || wanted.Count == 0) && isWanted(entryName))
            {
                wanted.Add((start, size));
            }
        }

        byte[]? mini = null;
        var miniFat = new List<uint>();
        var read = new List<byte[]>();
        foreach (var stream in wanted)
        {
            if (stream.Size <= 0 || stream.Size > MaxScriptBytes * 4L)
            {
                continue;
            }

            if (stream.Size >= miniCutoff)
            {
                read.Add(Chain(stream.Start, stream.Size));
                continue;
            }

            // A small stream lives in 64-byte pieces inside the root entry's own stream.
            if (mini is null)
            {
                if (root is not { } container || container.Size <= 0)
                {
                    return read;
                }

                mini = Chain(container.Start, container.Size);
                var miniFatSteps = 0;
                for (var next = miniFatStart; next <= MaxRegular; next = After(next))
                {
                    if (next >= fatLength || ++miniFatSteps > fatLength)
                    {
                        return read;
                    }

                    var sector = Sector(next);
                    for (var j = 0; j < sectorSize / 4; j++)
                    {
                        miniFat.Add(BinaryPrimitives.ReadUInt32LittleEndian(sector.AsSpan(j * 4)));
                    }
                }
            }

            if (Small(stream.Start, stream.Size, mini, miniFat) is { } small)
            {
                read.Add(small);
            }
        }

        return read;
    }

    private static byte[]? Small(uint start, long size, byte[] mini, List<uint> miniFat)
    {
        var small = new byte[size];
        var done = 0;
        var steps = 0;
        for (var next = start; done < small.Length; next = miniFat[(int)next])
        {
            if (next >= miniFat.Count || ++steps > miniFat.Count)
            {
                return null;
            }

            var take = (int)Math.Min(64, small.Length - done);
            if ((next * 64L) + take > mini.Length)
            {
                return null;
            }

            mini.AsSpan((int)(next * 64), take).CopyTo(small.AsSpan(done));
            done += take;
        }

        return small;
    }
}
