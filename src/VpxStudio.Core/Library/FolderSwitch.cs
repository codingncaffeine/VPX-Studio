namespace VpxStudio.Core.Library;

/// <summary>Turns an add-on off by putting its folder away under another name, where Visual Pinball does not look, and on by giving the name back.</summary>
internal static class FolderSwitch
{
    public const string Off = " (off)";

    /// <summary>Renames the folder and gives its new path. Nothing is deleted.</summary>
    public static string Turn(string folder, bool on)
    {
        var target = on ? folder[..^Off.Length] : folder + Off;
        if (Directory.Exists(target))
        {
            // Another one was put away, or an empty folder stands there. It stays, under a name of its own.
            var number = 1;
            while (Directory.Exists($"{target} (older {number})"))
            {
                number++;
            }

            Directory.Move(target, $"{target} (older {number})");
        }

        Directory.Move(folder, target);
        return target;
    }
}
