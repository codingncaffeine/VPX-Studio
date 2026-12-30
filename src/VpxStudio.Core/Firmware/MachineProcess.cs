using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;

namespace VpxStudio.Core.Firmware;

/// <summary>Something done to a machine while it runs: a wait, a button or coin switch pressed, a switch set, or a byte of its memory read.</summary>
public sealed record MachineStep(string What, int First, int Second = 0)
{
    public static MachineStep Wait(int milliseconds) => new("wait", milliseconds);

    /// <summary>A switch closed for a moment, and the time the machine gets to answer before the next step.</summary>
    public static MachineStep Press(int number, int then) => new("press", number, then);

    /// <summary>A switch closed (1) or opened (0), and left that way.</summary>
    public static MachineStep Set(int number, int state) => new("set", number, state);
    public static MachineStep Read(uint address) => new("read", (int)address);

    public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"{What}:{First}:{Second}");

    public static MachineStep? Parse(string text)
    {
        var parts = text.Split(':');
        return parts is ["wait" or "press" or "set" or "read", var first, var second]
            && int.TryParse(first, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var one)
            && int.TryParse(second, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var two) ? new MachineStep(parts[0], one, two) : null;
    }
}

/// <summary>Runs a ROM through some steps and returns the bytes that were read, or null when it did not get through them.</summary>
/// <param name="library">The emulator's library in the Visual Pinball install.</param>
/// <param name="rom">The ROM's name.</param>
/// <param name="folder">A folder of its own with the ROM in "roms". The machine's memory is saved in "nvram".</param>
/// <param name="steps">What to do, in order.</param>
/// <param name="cancel">Stops the machine.</param>
public delegate Task<IReadOnlyList<int>?> MachineRunner(string library, string rom, string folder, IReadOnlyList<MachineStep> steps, CancellationToken cancel);

/// <summary>
/// Runs a machine's ROM in Visual Pinball's own emulator, without a window and without sound. The emulator is a
/// native library, so it runs in a process of its own: this program, started again with a word only it knows.
/// Whatever happens in there, the window is not affected.
/// </summary>
public static class MachineProcess
{
    private const string Word = "--run-machine";
    private const int ConfigTextAt = 8, TextSize = 512, CallbackCount = 12;

    /// <summary>Where the emulator's library is in a Visual Pinball install, or null when it has none this program can load.</summary>
    public static string? LibraryFor(string? program)
    {
        if (string.IsNullOrWhiteSpace(program) || !Environment.Is64BitProcess)
        {
            return null;
        }

        var folder = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(program))!, "plugins", "pinmame");
        var library = Path.Combine(folder, OperatingSystem.IsWindows() ? "pinmame64.dll" : OperatingSystem.IsMacOS() ? "libpinmame.dylib" : "libpinmame.so");
        return File.Exists(library) ? library : null;
    }

    /// <summary>Starts this program again to run a machine, and waits for it.</summary>
    public static async Task<IReadOnlyList<int>?> RunAsync(string library, string rom, string folder, IReadOnlyList<MachineStep> steps, CancellationToken cancel)
    {
        var start = new ProcessStartInfo(Environment.ProcessPath ?? throw new InvalidOperationException("This program's own file could not be found."))
        {
            WorkingDirectory = folder,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (var argument in new[] { Word, library, rom, folder }.Concat(steps.Select(step => step.ToString())))
        {
            start.ArgumentList.Add(argument);
        }

        if (OperatingSystem.IsLinux())
        {
            // An emulator written in C++ brings the C++ library along, and that library wants room which this program has
            // long given away by the time the emulator is loaded. Loaded from the start, it has that room.
            start.Environment["LD_PRELOAD"] = string.Join(' ', new[] { "libstdc++.so.6", Environment.GetEnvironmentVariable("LD_PRELOAD") }.Where(part => !string.IsNullOrWhiteSpace(part)));
        }

        using var process = Process.Start(start);
        if (process is null)
        {
            return null;
        }

        // The machine runs in its own time. A process that takes much longer than its steps is stuck.
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        limit.CancelAfter(TimeSpan.FromMilliseconds(steps.Sum(step => (long)(step.What == "wait" ? step.First : step.What == "press" ? step.Second + PressTime : 0)) + 30_000));
        try
        {
            var errors = process.StandardError.ReadToEndAsync(limit.Token);
            var output = await process.StandardOutput.ReadToEndAsync(limit.Token).ConfigureAwait(false);
            await process.WaitForExitAsync(limit.Token).ConfigureAwait(false);
            await errors.ConfigureAwait(false);
            var read = output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Where(line => line.StartsWith("read ", StringComparison.Ordinal)).Select(line => int.Parse(line.AsSpan(5), NumberStyles.None, CultureInfo.InvariantCulture)).ToList();
            return process.ExitCode == 0 && read.Count == steps.Count(step => step.What == "read") ? read : null;
        }
        catch (OperationCanceledException)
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

    private const int PressTime = 110;

    /// <summary>The other side: when the program was started to run a machine, does so. Null when it was started for anything else.</summary>
    public static int? Main(string[] args)
    {
        if (args is [RomAudit.Word, var emulator])
        {
            try
            {
                return RomAudit.Answer(emulator);
            }
            catch (Exception error) when (error is DllNotFoundException or BadImageFormatException or EntryPointNotFoundException)
            {
                Console.Error.WriteLine(error.Message);
                return 3;
            }
        }

        if (args is not [Word, var library, var rom, var folder, .. var rest])
        {
            return null;
        }

        var steps = rest.Select(MachineStep.Parse).ToList();
        if (steps.Contains(null))
        {
            return 2;
        }

        // When the program that asked is gone, its end of this is closed, and there is nobody left to run for.
        new Thread(() =>
        {
            while (Console.In.Read() >= 0)
            {
            }

            // The emulator still runs on threads of its own, and an orderly exit would take its memory away under them.
            Process.GetCurrentProcess().Kill();
        }) { IsBackground = true }.Start();

        try
        {
            return Run(library, rom, folder, steps!);
        }
        catch (Exception error) when (error is DllNotFoundException or BadImageFormatException or EntryPointNotFoundException)
        {
            Console.Error.WriteLine(error.Message);
            return 3;
        }
    }

    /// <summary>Tells the emulator which folder to work in, for asking it about ROMs. False when the folder's name is too long for it.</summary>
    internal static bool Configure(IntPtr library, string folder)
    {
        var path = Encoding.UTF8.GetBytes(Path.TrimEndingDirectorySeparator(folder) + Path.DirectorySeparatorChar);
        if (path.Length >= TextSize)
        {
            return false;
        }

        var config = new byte[ConfigTextAt + TextSize + (CallbackCount * IntPtr.Size)];
        BitConverter.TryWriteBytes(config.AsSpan(4), 48_000);
        path.CopyTo(config, ConfigTextAt);
        var memory = Marshal.AllocHGlobal(config.Length);
        Marshal.Copy(config, 0, memory, config.Length);
        Marshal.GetDelegateForFunctionPointer<SetConfig>(NativeLibrary.GetExport(library, "PinmameSetConfig"))(memory);

        // Never freed: whether the emulator keeps a copy is its own business, and this process ends in a moment.
        return true;
    }

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void StateChanged(int state, IntPtr user);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int AudioStarts(IntPtr about, IntPtr user);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int AudioArrives(IntPtr samples, int count, IntPtr user);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int IsKeyDown(int key, IntPtr user);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void SetConfig(IntPtr config);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void SetFlag(int value);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int RunRom([MarshalAs(UnmanagedType.LPUTF8Str)] string name);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void SetSwitch(int number, int state);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int ReadByte(uint address, out byte value);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int Ask();

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void Act();

    private static int Run(string library, string rom, string folder, IReadOnlyList<MachineStep> steps)
    {
        var handle = NativeLibrary.Load(library);
        T Routine<T>(string name) where T : Delegate => Marshal.GetDelegateForFunctionPointer<T>(NativeLibrary.GetExport(handle, name));
        var isRunning = Routine<Ask>("PinmameIsRunning");
        var setSwitch = Routine<SetSwitch>("PinmameSetSwitch");
        var readByte = Routine<ReadByte>("PinmameReadMainCPUByte");
        var stop = Routine<Act>("PinmameStop");

        // The sound is taken and dropped: the samples a frame holds are what the emulator goes by.
        var state = 0;
        StateChanged changed = (now, _) => Volatile.Write(ref state, now);
        AudioStarts audio = (about, _) => Marshal.ReadInt32(about, 24);
        AudioArrives samples = (_, count, _) => count;
        IsKeyDown key = (_, _) => 0;

        var path = Encoding.UTF8.GetBytes(Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder)) + Path.DirectorySeparatorChar);
        if (path.Length >= TextSize)
        {
            return 2;
        }

        // 16-bit sound, 48,000 samples a second, the folder, then twelve routines of which these four are needed.
        var config = new byte[ConfigTextAt + TextSize + (CallbackCount * IntPtr.Size)];
        BitConverter.TryWriteBytes(config.AsSpan(4), 48_000);
        path.CopyTo(config, ConfigTextAt);
        foreach (var (index, routine) in new (int, Delegate)[] { (0, changed), (3, audio), (4, samples), (9, key) })
        {
            BitConverter.TryWriteBytes(config.AsSpan(ConfigTextAt + TextSize + (index * IntPtr.Size)), Marshal.GetFunctionPointerForDelegate(routine).ToInt64());
        }

        var memory = Marshal.AllocHGlobal(config.Length);
        Marshal.Copy(config, 0, memory, config.Length);
        Routine<SetConfig>("PinmameSetConfig")(memory);
        Routine<SetFlag>("PinmameSetHandleKeyboard")(0);
        Routine<SetFlag>("PinmameSetHandleMechanics")(0);
        Routine<SetFlag>("PinmameSetCheat")(0);
        if (Routine<RunRom>("PinmameRun")(rom) != 0)
        {
            return 1;
        }

        foreach (var step in steps)
        {
            switch (step.What)
            {
                case "wait":
                    Thread.Sleep(step.First);
                    break;
                case "press":
                    setSwitch(step.First, 1);
                    Thread.Sleep(PressTime);
                    setSwitch(step.First, 0);
                    Thread.Sleep(step.Second);
                    break;
                case "set":
                    setSwitch(step.First, step.Second);
                    break;
                default:
                    if (Volatile.Read(ref state) == 0 || readByte((uint)step.First, out var value) == 0)
                    {
                        return 1;
                    }

                    Console.Out.WriteLine("read " + value.ToString(CultureInfo.InvariantCulture));
                    break;
            }
        }

        // The memory is saved while the machine stops.
        stop();
        for (var tries = 0; tries < 200 && isRunning() != 0; tries++)
        {
            Thread.Sleep(50);
        }

        var stopped = isRunning() == 0;
        Console.Out.Flush();
        GC.KeepAlive((changed, audio, samples, key));
        return stopped ? 0 : 1;
    }
}
