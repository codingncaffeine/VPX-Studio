using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using VpxStudio.Core.Controls;

namespace VpxStudio.Core.Play;

/// <summary>
/// Plays the sound of an unlocked achievement through the library Visual Pinball plays its own sounds with. As with the
/// controllers, that happens in a process of its own: this program, started again with a word only it knows.
/// </summary>
public static class UnlockSound
{
    private const string Word = "--play-unlock-sound";
    private const uint Audio = 0x10;
    private const uint DefaultOutput = 0xFFFFFFFF;
    private const int Samples16 = 0x8010, Channels = 2, Rate = 48000, HeaderLength = 44;

    /// <summary>Starts the sound and does not wait for it. A computer that can't play it stays silent.</summary>
    /// <param name="volume">From 0 to 100.</param>
    public static void Play(string? program, int volume)
    {
        if (ControllerProcess.LibraryFor(program) is not { } library || Environment.ProcessPath is not { } self)
        {
            return;
        }

        var start = new ProcessStartInfo(self) { UseShellExecute = false, CreateNoWindow = true };
        start.ArgumentList.Add(Word);
        start.ArgumentList.Add(library);
        start.ArgumentList.Add(volume.ToString(CultureInfo.InvariantCulture));
        try
        {
            Process.Start(start)?.Dispose();
        }
        catch (Exception error) when (error is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            // The achievement is unlocked all the same.
        }
    }

    /// <summary>The other side: plays the sound and ends. Null when the program was started for anything else.</summary>
    public static int? Main(string[] args)
    {
        if (args is not [Word, var library, var volume])
        {
            return null;
        }

        try
        {
            using var resource = typeof(UnlockSound).Assembly.GetManifestResourceStream("unlock.wav")!;
            using var copy = new MemoryStream();
            resource.CopyTo(copy);
            PlayThrough(library, Louder(copy.ToArray()[HeaderLength..], int.TryParse(volume, CultureInfo.InvariantCulture, out var percent) ? percent : 80));
            return 0;
        }
        catch (Exception error) when (error is DllNotFoundException or BadImageFormatException or EntryPointNotFoundException or InvalidOperationException)
        {
            Console.Error.WriteLine(error.Message);
            return 3;
        }
    }

    /// <summary>
    /// The sound at a volume from 0 to 100. The recording is quiet and has to be heard over a table, so most of the range makes
    /// it louder. What would go past the loudest a sound can be is rounded off instead of cut.
    /// </summary>
    internal static byte[] Louder(byte[] samples, int volume)
    {
        const double knee = 0.7;
        var gain = volume <= 0 ? 0 : Math.Pow(10, ((Math.Min(volume, 100) * 0.3) - 10) / 20);
        var louder = new byte[samples.Length];
        var from = MemoryMarshal.Cast<byte, short>(samples);
        var to = MemoryMarshal.Cast<byte, short>(louder.AsSpan());
        for (var index = 0; index < from.Length; index++)
        {
            var level = Math.Abs(from[index] / 32768.0) * gain;
            if (level > knee)
            {
                level = knee + ((1 - knee) * Math.Tanh((level - knee) / (1 - knee)));
            }

            to[index] = (short)(Math.Sign(from[index]) * level * 32767);
        }

        return louder;
    }

    private static void PlayThrough(string library, byte[] samples)
    {
        var sdl = new ControllerReader.Library(library);
        sdl.SetHint("SDL_NO_SIGNAL_HANDLERS", "1");
        sdl.SetHint("SDL_APP_NAME", "VPX Studio");
        if (sdl.InitSubSystem(Audio) == 0)
        {
            throw new InvalidOperationException("There is no sound on this computer.");
        }

        var format = new Format { Samples = Samples16, Channels = Channels, Rate = Rate };
        var stream = sdl.Routine<OpenRoutine>("SDL_OpenAudioDeviceStream")(DefaultOutput, ref format, IntPtr.Zero, IntPtr.Zero);
        if (stream == IntPtr.Zero)
        {
            throw new InvalidOperationException("The sound could not be played.");
        }

        sdl.Routine<PutRoutine>("SDL_PutAudioStreamData")(stream, samples, samples.Length);
        sdl.Routine<StreamRoutine>("SDL_FlushAudioStream")(stream);
        sdl.Routine<StreamRoutine>("SDL_ResumeAudioStreamDevice")(stream);
        var queued = sdl.Routine<CountRoutine>("SDL_GetAudioStreamQueued");
        for (var waited = 0; queued(stream) > 0 && waited < 5000; waited += 20)
        {
            Thread.Sleep(20);
        }

        // What has left the queue is still on its way to the speakers.
        Thread.Sleep(250);
        sdl.Routine<ControllerReader.Library.HandleAct>("SDL_DestroyAudioStream")(stream);
        sdl.QuitSubSystem(Audio);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Format
    {
        public int Samples, Channels, Rate;
    }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate IntPtr OpenRoutine(uint device, ref Format format, IntPtr callback, IntPtr data);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate byte PutRoutine(IntPtr stream, byte[] samples, int length);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate byte StreamRoutine(IntPtr stream);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int CountRoutine(IntPtr stream);
}
