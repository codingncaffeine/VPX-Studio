using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;

namespace VpxStudio.Core.Settings;

/// <summary>Where passwords are kept: the system's own password store, never a file of the app's.</summary>
public interface ISecretStore
{
    /// <summary>Where the passwords are, in words for the user ("the desktop keyring").</summary>
    string Description { get; }

    /// <summary>False when passwords only last until the app closes.</summary>
    bool Remembers { get; }

    Task<bool> SaveAsync(string site, string username, string password, CancellationToken cancel = default);

    Task<string?> LoadAsync(string site, string username, CancellationToken cancel = default);

    Task DeleteAsync(string site, string username, CancellationToken cancel = default);
}

public static class SecretStores
{
    /// <summary>The system's password store where there is one, else memory for this run.</summary>
    public static ISecretStore ForThisSystem()
    {
        if (OperatingSystem.IsWindows())
        {
            return new WindowsCredentialStore();
        }

        return SecretToolStore.IsAvailable() ? new SecretToolStore() : new InMemorySecretStore();
    }
}

/// <summary>Used when the system has no password store, and by tests and isolated profiles.</summary>
public sealed class InMemorySecretStore : ISecretStore
{
    private readonly Dictionary<(string, string), string> _secrets = [];

    public string Description => "memory, until VPX Studio closes";
    public bool Remembers => false;

    public Task<bool> SaveAsync(string site, string username, string password, CancellationToken cancel = default)
    {
        lock (_secrets)
        {
            _secrets[(site, username)] = password;
        }

        return Task.FromResult(true);
    }

    public Task<string?> LoadAsync(string site, string username, CancellationToken cancel = default)
    {
        lock (_secrets)
        {
            return Task.FromResult(_secrets.GetValueOrDefault((site, username)));
        }
    }

    public Task DeleteAsync(string site, string username, CancellationToken cancel = default)
    {
        lock (_secrets)
        {
            _secrets.Remove((site, username));
        }

        return Task.CompletedTask;
    }
}

/// <summary>
/// The Linux desktop's keyring, through libsecret's own <c>secret-tool</c>. It ships wherever the keyring
/// service does and handles the differences between the desktops' keyrings.
/// </summary>
public sealed class SecretToolStore : ISecretStore
{
    private const string Tool = "secret-tool";

    /// <summary>A keyring that never answers must not hang the app.</summary>
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(10);

    public string Description => "the desktop keyring";
    public bool Remembers => true;

    public static bool IsAvailable()
    {
        try
        {
            using var process = Process.Start(new ProcessStartInfo(Tool, "--help")
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
            });
            if (process is null)
            {
                return false;
            }

            if (!process.WaitForExit(3000))
            {
                process.Kill(entireProcessTree: true);
            }

            return true;
        }
        catch (Exception error) when (error is Win32Exception or InvalidOperationException)
        {
            return false;
        }
    }

    public async Task<bool> SaveAsync(string site, string username, string password, CancellationToken cancel = default) =>
        (await RunAsync(["store", "--label", $"VPX Studio: {site} ({username})", .. Attributes(site, username)], password, cancel).ConfigureAwait(false)).Ok;

    public async Task<string?> LoadAsync(string site, string username, CancellationToken cancel = default)
    {
        var (ok, output) = await RunAsync(["lookup", .. Attributes(site, username)], null, cancel).ConfigureAwait(false);
        return ok && output.Length > 0 ? output : null;
    }

    public Task DeleteAsync(string site, string username, CancellationToken cancel = default) =>
        RunAsync(["clear", .. Attributes(site, username)], null, cancel);

    private static string[] Attributes(string site, string username) => ["application", "vpx-studio", "site", site, "account", username];

    private static async Task<(bool Ok, string Output)> RunAsync(string[] arguments, string? input, CancellationToken cancel)
    {
        var start = new ProcessStartInfo(Tool)
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        foreach (var argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        try
        {
            using var process = Process.Start(start);
            if (process is null)
            {
                return (false, "");
            }

            // The password goes in on standard input, so it never shows up in the process list.
            if (input is not null)
            {
                await process.StandardInput.WriteAsync(input).ConfigureAwait(false);
            }

            process.StandardInput.Close();
            using var patience = CancellationTokenSource.CreateLinkedTokenSource(cancel);
            patience.CancelAfter(Patience);
            try
            {
                var output = await process.StandardOutput.ReadToEndAsync(patience.Token).ConfigureAwait(false);
                await process.WaitForExitAsync(patience.Token).ConfigureAwait(false);
                return (process.ExitCode == 0, output);
            }
            catch (OperationCanceledException)
            {
                process.Kill(entireProcessTree: true);
                return (false, "");
            }
        }
        catch (Exception error) when (error is Win32Exception or InvalidOperationException or IOException)
        {
            return (false, "");
        }
    }
}

/// <summary>The Windows Credential Manager, where the user can see and remove the entries themselves.</summary>
[SupportedOSPlatform("windows")]
public sealed class WindowsCredentialStore : ISecretStore
{
    private const uint Generic = 1;
    private const uint PersistLocalMachine = 2;

    public string Description => "the Windows Credential Manager";
    public bool Remembers => true;

    public Task<bool> SaveAsync(string site, string username, string password, CancellationToken cancel = default)
    {
        var blob = Encoding.Unicode.GetBytes(password);
        var target = Marshal.StringToCoTaskMemUni(Target(site, username));
        var user = Marshal.StringToCoTaskMemUni(username);
        var secret = Marshal.AllocCoTaskMem(blob.Length);
        try
        {
            Marshal.Copy(blob, 0, secret, blob.Length);
            var credential = new Credential
            {
                Type = Generic,
                TargetName = target,
                CredentialBlobSize = (uint)blob.Length,
                CredentialBlob = secret,
                Persist = PersistLocalMachine,
                UserName = user,
            };
            return Task.FromResult(CredWrite(ref credential, 0));
        }
        finally
        {
            Marshal.FreeCoTaskMem(target);
            Marshal.FreeCoTaskMem(user);
            Marshal.FreeCoTaskMem(secret);
            Array.Clear(blob);
        }
    }

    public Task<string?> LoadAsync(string site, string username, CancellationToken cancel = default)
    {
        if (!CredRead(Target(site, username), Generic, 0, out var pointer))
        {
            return Task.FromResult<string?>(null);
        }

        try
        {
            var credential = Marshal.PtrToStructure<Credential>(pointer);
            return Task.FromResult(credential.CredentialBlob == IntPtr.Zero
                ? null
                : Marshal.PtrToStringUni(credential.CredentialBlob, (int)credential.CredentialBlobSize / 2));
        }
        finally
        {
            CredFree(pointer);
        }
    }

    public Task DeleteAsync(string site, string username, CancellationToken cancel = default)
    {
        CredDelete(Target(site, username), Generic, 0);
        return Task.CompletedTask;
    }

    private static string Target(string site, string username) => $"VPX Studio/{site}/{username}";

    [DllImport("advapi32.dll", EntryPoint = "CredWriteW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CredWrite(ref Credential credential, uint flags);

    [DllImport("advapi32.dll", EntryPoint = "CredReadW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CredRead(string target, uint type, uint flags, out IntPtr credential);

    [DllImport("advapi32.dll", EntryPoint = "CredDeleteW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CredDelete(string target, uint type, uint flags);

    [DllImport("advapi32.dll", EntryPoint = "CredFree")]
    private static extern void CredFree(IntPtr credential);

    [StructLayout(LayoutKind.Sequential)]
    private struct Credential
    {
        public uint Flags;
        public uint Type;
        public IntPtr TargetName;
        public IntPtr Comment;
        public long LastWritten;
        public uint CredentialBlobSize;
        public IntPtr CredentialBlob;
        public uint Persist;
        public uint AttributeCount;
        public IntPtr Attributes;
        public IntPtr TargetAlias;
        public IntPtr UserName;
    }
}
