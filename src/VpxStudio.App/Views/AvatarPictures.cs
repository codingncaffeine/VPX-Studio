using System.Collections.Concurrent;
using System.Globalization;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

namespace VpxStudio.App.Views;

/// <summary>
/// The pictures a player can pick from. They are built into the app, so a picture is only a number. The numbers are stored
/// with the players: a picture keeps its number for good, and new ones are added at the end.
/// </summary>
public static class AvatarPictures
{
    /// <summary>Numbers below this are the drawings of earlier versions.</summary>
    public const int First = 1024;

    private static readonly Uri Folder = new("avares://vpxstudio/Assets/Avatars/");
    private static readonly Lazy<IReadOnlyList<(string Name, IReadOnlyList<int> Numbers)>> Index = new(ReadIndex);
    private static readonly Lazy<HashSet<int>> Known = new(() => [.. Index.Value.SelectMany(group => group.Numbers)]);
    private static readonly ConcurrentDictionary<int, Task<Bitmap?>> Loaded = new();

    /// <summary>The pictures in the groups they are shown in.</summary>
    public static IReadOnlyList<(string Name, IReadOnlyList<int> Numbers)> Groups => Index.Value;

    /// <summary>Whether this version has a picture with this number.</summary>
    public static bool Has(int? avatar) => avatar is { } number && number >= First && Known.Value.Contains(number);

    /// <summary>Reads a picture on a worker, once.</summary>
    public static Task<Bitmap?> LoadAsync(int number) => Loaded.GetOrAdd(number, wanted => Task.Run(() => Read(wanted)));

    /// <summary>The picture when it has been read already.</summary>
    public static Bitmap? Ready(int number) => Loaded.TryGetValue(number, out var reading) && reading.IsCompletedSuccessfully ? reading.Result : null;

    private static Bitmap? Read(int number)
    {
        try
        {
            using var stream = AssetLoader.Open(new Uri(Folder, string.Create(CultureInfo.InvariantCulture, $"{number}.webp")));
            return new Bitmap(stream);
        }
        catch (Exception error) when (error is IOException or ArgumentException or InvalidOperationException)
        {
            return null;
        }
    }

    /// <summary>The list is one line for each group: its name, a colon, and the numbers of its pictures.</summary>
    private static IReadOnlyList<(string Name, IReadOnlyList<int> Numbers)> ReadIndex()
    {
        var index = new Uri(Folder, "index.txt");
        if (!AssetLoader.Exists(index))
        {
            return [];
        }

        using var reader = new StreamReader(AssetLoader.Open(index));
        var groups = new List<(string, IReadOnlyList<int>)>();
        while (reader.ReadLine() is { } line)
        {
            var colon = line.IndexOf(':', StringComparison.Ordinal);
            if (colon > 0)
            {
                groups.Add((line[..colon].Trim(), [.. line[(colon + 1)..].Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(number => int.Parse(number, CultureInfo.InvariantCulture))]));
            }
        }

        return groups;
    }
}
