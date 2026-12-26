using System.Text;
using VpxStudio.Core.Firmware;

namespace VpxStudio.Core.Play;

/// <summary>Puts the plugin that reads a machine's memory into a Visual Pinball install, and switches it on there.</summary>
public static class LivePlugin
{
    private const string Section = "[Plugin.VpxStudioLive]";
    private const string Configuration = "plugin.cfg";

    private static string Library => OperatingSystem.IsWindows() ? "plugin-vpxstudio-live64.dll" : "plugin-vpxstudio-live.so";

    /// <summary>The app's own copy of the plugin, or null when it came without one.</summary>
    public static string? Source(string appFolder) =>
        Path.Combine(appFolder, "vpx-plugin") is var folder && File.Exists(Path.Combine(folder, Library)) && File.Exists(Path.Combine(folder, Configuration)) ? folder : null;

    /// <summary>True when the install has this very plugin and it is switched on.</summary>
    public static bool IsReady(string program, string source, string settingsFile) =>
        new[] { Library, Configuration }.All(name => IsSame(Path.Combine(source, name), Path.Combine(FolderIn(program), name)))
        && File.Exists(settingsFile) && SwitchedOn(File.ReadAllText(settingsFile)) == File.ReadAllText(settingsFile);

    /// <summary>Installs or updates the plugin. Visual Pinball must not be running: it writes its settings when it closes.</summary>
    public static void Install(string program, string source, string settingsFile)
    {
        var folder = FolderIn(program);
        Directory.CreateDirectory(folder);
        foreach (var name in new[] { Library, Configuration })
        {
            MachineSettings.Replace(Path.Combine(folder, name), part => File.Copy(Path.Combine(source, name), part, overwrite: true));
        }

        var bytes = File.ReadAllBytes(settingsFile);
        var mark = bytes.AsSpan().StartsWith(Encoding.UTF8.Preamble);
        var text = Encoding.UTF8.GetString(bytes, mark ? 3 : 0, bytes.Length - (mark ? 3 : 0));
        var changed = SwitchedOn(text);
        if (changed != text)
        {
            MachineSettings.Replace(settingsFile, part => File.WriteAllText(part, changed, new UTF8Encoding(mark)));
        }
    }

    /// <summary>Takes the plugin out again. Its line in Visual Pinball's settings does nothing without it.</summary>
    public static void Remove(string program)
    {
        if (FolderIn(program) is var folder && Directory.Exists(folder))
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    private static string FolderIn(string program) => Path.Combine(Path.GetDirectoryName(Path.GetFullPath(program))!, "plugins", "vpxstudio-live");

    private static bool IsSame(string one, string other) => File.Exists(other) && File.ReadAllBytes(one).AsSpan().SequenceEqual(File.ReadAllBytes(other));

    /// <summary>Visual Pinball's settings with the plugin switched on and everything else as it was.</summary>
    internal static string SwitchedOn(string text)
    {
        var ending = text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        var lines = text.Split(ending).ToList();
        var section = lines.FindIndex(line => line.Trim().Equals(Section, StringComparison.OrdinalIgnoreCase));
        if (section < 0)
        {
            return text + (text.Length == 0 || text.EndsWith(ending, StringComparison.Ordinal) ? "" : ending) + ending + Section + ending + "Enable = 1" + ending;
        }

        var at = section + 1;
        while (at < lines.Count && !lines[at].TrimStart().StartsWith('['))
        {
            if (lines[at].Split('=', 2) is [var key, var value] && key.Trim().Equals("Enable", StringComparison.OrdinalIgnoreCase))
            {
                if (value.Trim() != "1")
                {
                    lines[at] = "Enable = 1";
                }

                return string.Join(ending, lines);
            }

            at++;
        }

        lines.Insert(section + 1, "Enable = 1");
        return string.Join(ending, lines);
    }
}
