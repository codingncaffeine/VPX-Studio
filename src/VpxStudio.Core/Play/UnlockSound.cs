using System.Diagnostics;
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
    public static void Play(string? program)
    {
        if (ControllerProcess.LibraryFor(program) is not { } library || Environment.ProcessPath is not { } self)
        {
            return;
        }

        var start = new ProcessStartInfo(self) { UseShellExecute = false, CreateNoWindow = true };
        start.ArgumentList.Add(Word);
        start.ArgumentList.Add(library);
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
        if (args is not [Word, var library])
        {
            return null;
        }

        try
        {
            using var resource = typeof(UnlockSound).Assembly.GetManifestResourceStream("unlock.wav")!;
            using var copy = new MemoryStream();
            resource.CopyTo(copy);
            PlayThrough(library, copy.ToArray()[HeaderLength..]);
            return 0;
        }
        catch (Exception error) when (error is DllNotFoundException or BadImageFormatException or EntryPointNotFoundException or InvalidOperationException)
        {
            Console.Error.WriteLine(error.Message);
            return 3;
        }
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
