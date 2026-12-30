using System.ComponentModel;
using System.Diagnostics;

namespace VpxStudio.Core.Library;

/// <summary>Starts a table in Visual Pinball.</summary>
public static class TableLauncher
{
    /// <summary>
    /// Starts Visual Pinball on a table and waits until it is closed. Returns the program's exit code.
    /// The program runs from its own folder, where it looks for its libraries and assets.
    /// </summary>
    /// <param name="liveRequest">The file that tells the plugin in Visual Pinball what to read, if anything.</param>
    /// <param name="variables">What else to start it with.</param>
    public static async Task<int> PlayAsync(string program, string tablePath, string? liveRequest = null, IReadOnlyDictionary<string, string>? variables = null, CancellationToken cancel = default)
    {
        var start = new ProcessStartInfo(program)
        {
            WorkingDirectory = Path.GetDirectoryName(Path.GetFullPath(program))!,
            UseShellExecute = false,
        };
        start.ArgumentList.Add("-Play");
        start.ArgumentList.Add(tablePath);
        if (liveRequest is not null)
        {
            start.Environment[Play.LiveFeed.Variable] = liveRequest;
        }

        foreach (var (name, value) in variables ?? new Dictionary<string, string>())
        {
            start.Environment[name] = value;
        }

        try
        {
            using var process = Process.Start(start) ?? throw new InvalidOperationException("Visual Pinball did not start.");
            await process.WaitForExitAsync(cancel).ConfigureAwait(false);
            return process.ExitCode;
        }
        catch (Win32Exception error)
        {
            throw new InvalidOperationException($"Visual Pinball could not be started: {error.Message}", error);
        }
    }

    /// <summary>True while any Visual Pinball is open, whoever started it.</summary>
    public static bool IsAnyRunning()
    {
        var found = false;
        foreach (var process in Process.GetProcesses())
        {
            using (process)
            {
                try
                {
                    found |= process.ProcessName.StartsWith("VPinballX", StringComparison.OrdinalIgnoreCase);
                }
                catch (InvalidOperationException)
                {
                    // It ended while the list was being read.
                }
            }
        }

        return found;
    }
}
