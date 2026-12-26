using System.IO.Compression;
using System.Security.Cryptography;

namespace VpxStudio.Core.Firmware;

/// <summary>A chip that was long passed around with one byte read wrong. The emulator only accepts the right copy.</summary>
/// <param name="Name">What the emulator calls the right copy.</param>
/// <param name="Misread">The checksum of the copy with the wrong byte.</param>
/// <param name="Sha1">The SHA-1 of the right copy, in lowercase.</param>
/// <param name="Was">The wrong byte.</param>
/// <param name="Is">What it should have been.</param>
public sealed record MisreadChip(string Name, int Length, uint Misread, string Sha1, byte Was, byte Is);

/// <summary>
/// Corrects chips that are known to have one wrong byte. The corrected chip is worked out from the user's own copy and
/// only used when its SHA-1 is that of the right one. It is added to the ROM's archive, and nothing is taken out.
/// </summary>
public sealed class RomRepair(IReadOnlyList<MisreadChip> chips)
{
    /// <summary>The system chip that a whole generation of machines shares.</summary>
    public static RomRepair BuiltIn { get; } = new([new("A1752CF.bin", 2048, 0xe0d4b405, "febca18fb6f96037ca82e515dd161dfcb0e4c776", 0x09, 0x08)]);

    /// <summary>True when one of the ROMs in a table's folder has a chip that can be corrected and was not yet.</summary>
    public bool CanRepair(string tableFolder, IEnumerable<string> roms) =>
        Archives(tableFolder, roms).Any(path => Corrections(path).Count > 0);

    /// <summary>Adds the corrected chips to the ROMs in a table's folder. True when there were any.</summary>
    public bool Repair(string tableFolder, IEnumerable<string> roms)
    {
        var repaired = false;
        foreach (var path in Archives(tableFolder, roms))
        {
            var corrections = Corrections(path);
            if (corrections.Count == 0)
            {
                continue;
            }

            // The archive is only replaced once the new one is complete.
            var draft = path + ".vpxstudio-new";
            try
            {
                File.Copy(path, draft, overwrite: true);
                using (var archive = ZipFile.Open(draft, ZipArchiveMode.Update))
                {
                    foreach (var (chip, bytes) in corrections)
                    {
                        archive.Entries.FirstOrDefault(entry => entry.FullName.Equals(chip.Name, StringComparison.OrdinalIgnoreCase))?.Delete();
                        using var file = archive.CreateEntry(chip.Name).Open();
                        file.Write(bytes);
                    }
                }

                File.Move(draft, path, overwrite: true);
            }
            finally
            {
                File.Delete(draft);
            }

            repaired = true;
        }

        return repaired;
    }

    private static IEnumerable<string> Archives(string tableFolder, IEnumerable<string> roms)
    {
        var folder = Path.Combine(tableFolder, "pinmame", "roms");
        var names = roms.Select(rom => rom + ".zip").ToHashSet(StringComparer.OrdinalIgnoreCase);
        return Directory.Exists(folder) ? Directory.GetFiles(folder).Where(path => names.Contains(Path.GetFileName(path))) : [];
    }

    private List<(MisreadChip Chip, byte[] Bytes)> Corrections(string path)
    {
        var found = new List<(MisreadChip, byte[])>();
        try
        {
            using var archive = ZipFile.OpenRead(path);
            foreach (var chip in chips)
            {
                var copies = archive.Entries.Where(entry => entry.Length == chip.Length).ToList();
                if (copies.Find(entry => entry.Crc32 == chip.Misread) is { } entry
                    && !copies.Any(copy => IsRight(chip, Read(copy)))
                    && Read(entry) is var misread
                    && Correct(chip, misread))
                {
                    found.Add((chip, misread));
                }
            }
        }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            // An archive that can't be read can't be corrected either.
        }

        return found;
    }

    private static bool Correct(MisreadChip chip, byte[] bytes)
    {
        for (var index = 0; index < bytes.Length; index++)
        {
            if (bytes[index] != chip.Was)
            {
                continue;
            }

            bytes[index] = chip.Is;
            if (IsRight(chip, bytes))
            {
                return true;
            }

            bytes[index] = chip.Was;
        }

        return false;
    }

    private static bool IsRight(MisreadChip chip, byte[] bytes) => Convert.ToHexStringLower(SHA1.HashData(bytes)) == chip.Sha1;

    private static byte[] Read(ZipArchiveEntry entry)
    {
        using var from = entry.Open();
        using var to = new MemoryStream();
        from.CopyTo(to);
        return to.ToArray();
    }
}
