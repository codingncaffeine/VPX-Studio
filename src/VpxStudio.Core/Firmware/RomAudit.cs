using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;

namespace VpxStudio.Core.Firmware;

/// <summary>A ROM to look at, and the folder the emulator reads it from (the one with "roms" in it).</summary>
/// <param name="Machine">The ROM that this one is a variant of, or its own name.</param>
public sealed record RomPlace(string Rom, string Folder, string Machine);

/// <summary>
/// Finds the sound files each ROM lacks, in the order the ROMs were given. Null when the emulator could not be asked.
/// </summary>
public delegate Task<IReadOnlyList<IReadOnlyList<string>>?> RomAuditor(string library, IReadOnlyList<RomPlace> roms, CancellationToken cancel);

/// <summary>
/// Asks the emulator which sound files a ROM lacks. Some sites split a ROM: the file for one version has only what
/// differs from another version, which it needs beside it. The emulator then runs the game without any sound.
/// The emulator's library is only ever loaded in a process of its own.
/// </summary>
public static class RomAudit
{
    internal const string Word = "--audit-roms";
    private const uint SoundOnly = 0x20;
    private const int NotFound = 4, NotAvailable = 8;

    public static async Task<IReadOnlyList<IReadOnlyList<string>>?> RunAsync(string library, IReadOnlyList<RomPlace> roms, CancellationToken cancel)
    {
        var lacking = new IReadOnlyList<string>[roms.Count];
        foreach (var round in Rounds(roms))
        {
            if (await AskAsync(library, round.Select(index => roms[index]).ToList(), cancel).ConfigureAwait(false) is not { } answers)
            {
                return null;
            }

            foreach (var (index, answer) in round.Zip(answers))
            {
                lacking[index] = answer;
            }
        }

        return lacking;
    }

    /// <summary>
    /// The numbers of the ROMs to ask about together. The emulator remembers an archive by its name for as long as it
    /// runs, so a machine's ROMs in two folders are never asked about in the same process: both would get the answer
    /// for the first.
    /// </summary>
    internal static IReadOnlyList<IReadOnlyList<int>> Rounds(IReadOnlyList<RomPlace> roms)
    {
        var rounds = new List<(Dictionary<string, string> Folders, List<int> Roms)>();
        for (var index = 0; index < roms.Count; index++)
        {
            var rom = roms[index];
            var round = rounds.FirstOrDefault(round => !round.Folders.TryGetValue(rom.Machine, out var folder) || folder == rom.Folder);
            if (round.Roms is null)
            {
                rounds.Add(round = (new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase), []));
            }

            round.Folders[rom.Machine] = rom.Folder;
            round.Roms.Add(index);
        }

        return rounds.Select(round => round.Roms).ToList();
    }

    private static async Task<IReadOnlyList<IReadOnlyList<string>>?> AskAsync(string library, IReadOnlyList<RomPlace> roms, CancellationToken cancel)
    {
        var start = new ProcessStartInfo(Environment.ProcessPath ?? throw new InvalidOperationException("This program's own file could not be found."))
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardInputEncoding = new UTF8Encoding(false),
            StandardOutputEncoding = Encoding.UTF8,
        };
        start.ArgumentList.Add(Word);
        start.ArgumentList.Add(library);
        using var process = Process.Start(start);
        if (process is null)
        {
            return null;
        }

        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        limit.CancelAfter(TimeSpan.FromSeconds(60));
        try
        {
            var output = process.StandardOutput.ReadToEndAsync(limit.Token);
            var errors = process.StandardError.ReadToEndAsync(limit.Token);
            foreach (var rom in roms)
            {
                await process.StandardInput.WriteLineAsync($"{rom.Rom}\t{Path.GetFullPath(rom.Folder)}".AsMemory(), limit.Token).ConfigureAwait(false);
            }

            process.StandardInput.Close();
            var lines = await output.ConfigureAwait(false);
            await errors.ConfigureAwait(false);
            await process.WaitForExitAsync(limit.Token).ConfigureAwait(false);
            return process.ExitCode == 0 ? Parse(lines, roms.Count) : null;
        }
        catch (Exception error) when (error is OperationCanceledException or IOException)
        {
            cancel.ThrowIfCancellationRequested();
            return null;
        }
        finally
        {
            if (!process.HasExited)
            {
                process.Kill();
                await process.WaitForExitAsync(CancellationToken.None).ConfigureAwait(false);
            }
        }
    }

    /// <summary>Reads what the other process wrote: the number of a ROM and the name of a file it lacks per line, then "done".</summary>
    internal static IReadOnlyList<IReadOnlyList<string>>? Parse(string output, int count)
    {
        var missing = Enumerable.Range(0, count).Select(_ => new List<string>()).ToList();
        var done = false;
        foreach (var line in output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            // The emulator may write lines of its own.
            var parts = line.Split('\t');
            if (parts is ["lacks", var number, var name] && int.TryParse(number, NumberStyles.None, CultureInfo.InvariantCulture, out var index) && index < count)
            {
                missing[index].Add(name);
            }

            done |= line == "done";
        }

        return done ? missing : null;
    }

    /// <summary>The other side: reads the ROMs from the input and writes down what they lack.</summary>
    internal static int Answer(string library)
    {
        var handle = NativeLibrary.Load(library);
        T Routine<T>(string name) where T : Delegate => Marshal.GetDelegateForFunctionPointer<T>(NativeLibrary.GetExport(handle, name));
        var list = Routine<ListRoms>("PinmameGetGameRoms");
        var audit = Routine<AuditRom>("PinmameAuditGameRom");

        using var input = new StreamReader(Console.OpenStandardInput(), new UTF8Encoding(false));
        using var output = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false));
        for (var index = 0; input.ReadLine() is { } line; index++)
        {
            if (line.Split('\t') is not [var rom, var folder] || !MachineProcess.Configure(handle, folder))
            {
                continue;
            }

            var files = new List<RomFile>();
            RomFound found = (file, _) => files.Add(Marshal.PtrToStructure<RomFile>(file));
            _ = list(rom, found, IntPtr.Zero);
            foreach (var file in files.Where(file => (file.Flags & SoundOnly) != 0))
            {
                var checkedFile = file;
                if (Marshal.PtrToStringUTF8(file.Name) is { Length: > 0 } name && audit(rom, name, 0, ref checkedFile) == 0 && checkedFile.State is NotFound or NotAvailable)
                {
                    output.Write($"lacks\t{index.ToString(CultureInfo.InvariantCulture)}\t{name}\n");
                }
            }

            GC.KeepAlive(found);
        }

        output.Write("done\n");
        return 0;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RomFile
    {
        public IntPtr Name;
        public uint Flags;
        public uint ExpectedLength;
        public uint ExpectedChecksum;
        public uint Length;
        public uint Checksum;
        public int State;
    }

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void RomFound(IntPtr file, IntPtr user);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int ListRoms([MarshalAs(UnmanagedType.LPUTF8Str)] string game, RomFound found, IntPtr user);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int AuditRom([MarshalAs(UnmanagedType.LPUTF8Str)] string game, [MarshalAs(UnmanagedType.LPUTF8Str)] string file, int strict, ref RomFile result);
}
