using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace VpxStudio.Core.Library;

/// <summary>The system's trash, where what is removed can still be brought back.</summary>
public static class Trash
{
    /// <summary>True when this system has a trash the app can put things in.</summary>
    public static bool IsAvailable()
    {
        if (OperatingSystem.IsWindows())
        {
            return true;
        }

        return OperatingSystem.IsLinux() && Tool() is not null;
    }

    /// <summary>Moves a file or folder to the trash. False when the system would not take it.</summary>
    public static async Task<bool> MoveAsync(string path)
    {
        if (OperatingSystem.IsWindows())
        {
            return Recycle(path);
        }

        if (!OperatingSystem.IsLinux() || Tool() is not { } tool)
        {
            return false;
        }

        // The desktop's own tools know where the trash of each drive is.
        var start = new ProcessStartInfo(tool) { UseShellExecute = false, RedirectStandardError = true, RedirectStandardOutput = true };
        foreach (var argument in tool.EndsWith("gio", StringComparison.Ordinal) ? new[] { "trash", path } : ["--noninteractive", "move", path, "trash:/"])
        {
            start.ArgumentList.Add(argument);
        }

        try
        {
            using var process = Process.Start(start);
            if (process is null)
            {
                return false;
            }

            using var patience = new CancellationTokenSource(TimeSpan.FromMinutes(2));
            try
            {
                await process.WaitForExitAsync(patience.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                process.Kill(entireProcessTree: true);
                return false;
            }

            return process.ExitCode == 0 && !File.Exists(path) && !Directory.Exists(path);
        }
        catch (Exception error) when (error is Win32Exception or InvalidOperationException)
        {
            return false;
        }
    }

    private static string? Tool()
    {
        foreach (var name in new[] { "gio", "kioclient6", "kioclient5" })
        {
            foreach (var folder in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(':', StringSplitOptions.RemoveEmptyEntries))
            {
                var candidate = Path.Combine(folder, name);
                if (File.Exists(candidate))
                {
                    return candidate;
                }
            }
        }

        return null;
    }

    [SupportedOSPlatform("windows")]
    private static bool Recycle(string path)
    {
        // The list of paths ends with two nulls.
        var operation = new ShellFileOperation
        {
            Function = 3,
            From = path + "\0\0",
            Flags = 0x0040 | 0x0010 | 0x0004 | 0x0400,
        };
        return SHFileOperation(ref operation) == 0 && !operation.Aborted;
    }

    [DllImport("shell32.dll", EntryPoint = "SHFileOperationW", CharSet = CharSet.Unicode)]
    private static extern int SHFileOperation(ref ShellFileOperation operation);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ShellFileOperation
    {
        public IntPtr Window;
        public uint Function;
        [MarshalAs(UnmanagedType.LPWStr)]
        public string From;
        [MarshalAs(UnmanagedType.LPWStr)]
        public string? To;
        public ushort Flags;
        [MarshalAs(UnmanagedType.Bool)]
        public bool Aborted;
        public IntPtr NameMappings;
        [MarshalAs(UnmanagedType.LPWStr)]
        public string? ProgressTitle;
    }
}
