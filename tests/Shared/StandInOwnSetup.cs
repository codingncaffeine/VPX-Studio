using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;

namespace VpxStudio.Tests.Shared;

/// <summary>
/// A made-up machine of the kind that runs on VPMU and opens a setup of its own while its memory is new. Its memory is
/// saved as the machine's own files, among them numbered copies of its settings.
/// </summary>
internal static class StandInOwnSetup
{
    /// <summary>A name of a machine whose buttons are known.</summary>
    public const string Rom = "dpool_116";

    /// <summary>How long a copy of the settings is, and where the setting for the saved setup and the volume are in it.</summary>
    public const int CopyLength = 256, Setting = 96, Volume = 128;

    /// <summary>A copy of the machine's settings: a volume, and the setting that says whether its setup was saved.</summary>
    public static byte[] Copy(byte saved, byte volume = 13)
    {
        var copy = new byte[CopyLength];
        "NFI2"u8.CopyTo(copy);
        copy[56] = (byte)(saved + volume);
        (copy[Setting], copy[Setting + 8], copy[Setting + 12]) = (saved, saved, (byte)~saved);
        (copy[Volume], copy[Volume + 8], copy[Volume + 12]) = (volume, volume, (byte)~volume);
        return copy;
    }

    /// <summary>The machine's memory as the emulator saves it, with these copies of its settings, the oldest first.</summary>
    public static byte[] Memory(params byte[][] copies)
    {
        using var memory = new MemoryStream();
        memory.Write("S1ST"u8);
        memory.Write(new byte[9]);
        void Put(string name, byte[] holds)
        {
            var header = new byte[7 + name.Length];
            header[0] = 1;
            BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(1), (ushort)name.Length);
            Encoding.ASCII.GetBytes(name).CopyTo(header, 3);
            BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(3 + name.Length), holds.Length);
            memory.Write(header);
            memory.Write(holds);
        }

        for (var number = 0; number < copies.Length; number++)
        {
            Put($"/data/nv/sample/LKRAM/{number:x8}", copies[number]);
            Put($"/data/nv/sample/LKRAM/{number:x8}.crc32", [1, 2, 3, 4]);
        }

        Put("/data/nv/sample/NVM/00000000", new byte[40]);
        return memory.ToArray();
    }

    /// <summary>What a machine has after its very first start, before anyone has saved anything.</summary>
    public static byte[] New() => Memory(Copy(0, 0), Copy(0, 12), Copy(0));

    /// <summary>Writes a game file whose program has such a setup, or has none.</summary>
    public static void WriteGameFile(string archive, bool withSetup = true)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(archive)!);
        File.Delete(archive);
        using var zip = ZipFile.Open(archive, ZipArchiveMode.Create);
        using var game = zip.CreateEntry("game").Open();
        game.Write(Encoding.ASCII.GetBytes("\u007fELF....GAME VOLUME\0" + (withSetup ? "GUIDED SETUP COMPLETED\0" : "") + "FREE PLAY\0"));
    }
}
