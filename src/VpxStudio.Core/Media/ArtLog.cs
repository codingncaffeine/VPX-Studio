using System.Text.Json;

namespace VpxStudio.Core.Media;

/// <summary>
/// Remembers which tables ScreenScraper had no pictures for, so that it isn't asked for them again at every start. After a
/// while it is asked once more, because its collection grows.
/// </summary>
public sealed class ArtLog(string file, Func<DateTimeOffset> now)
{
    private static readonly TimeSpan Rest = TimeSpan.FromDays(30);

    private readonly Lock _gate = new();
    private Dictionary<string, DateTimeOffset>? _asked;

    public bool MayAsk(string tablePath)
    {
        lock (_gate)
        {
            return !Asked().TryGetValue(tablePath, out var last) || now() - last > Rest;
        }
    }

    public void Add(string tablePath)
    {
        lock (_gate)
        {
            Asked()[tablePath] = now();
        }
    }

    /// <summary>Writes it out. When that fails, ScreenScraper is only asked once more than it had to be.</summary>
    public void Save()
    {
        lock (_gate)
        {
            if (_asked is null)
            {
                return;
            }

            try
            {
                foreach (var old in _asked.Where(one => now() - one.Value > Rest).ToList())
                {
                    _asked.Remove(old.Key);
                }

                Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(file))!);
                File.WriteAllText(file + ".part", JsonSerializer.Serialize(_asked));
                File.Move(file + ".part", file, overwrite: true);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
            }
        }
    }

    private Dictionary<string, DateTimeOffset> Asked()
    {
        if (_asked is null)
        {
            try
            {
                _asked = File.Exists(file) ? JsonSerializer.Deserialize<Dictionary<string, DateTimeOffset>>(File.ReadAllText(file)) : null;
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
            {
            }

            _asked ??= new(StringComparer.Ordinal);
        }

        return _asked;
    }
}
