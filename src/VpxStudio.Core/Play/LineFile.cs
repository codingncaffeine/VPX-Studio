using System.Text;
using System.Text.Json;

namespace VpxStudio.Core.Play;

/// <summary>A file that only grows, with one entry on each line. It touches the disk: call it from a worker.</summary>
internal sealed class LineFile<T>(string path, Func<T, bool> isWhole) where T : class
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);
    private readonly Lock _gate = new();

    public IReadOnlyList<T> Read()
    {
        lock (_gate)
        {
            if (!File.Exists(path))
            {
                return [];
            }

            var entries = new List<T>();
            foreach (var line in File.ReadLines(path))
            {
                try
                {
                    if (JsonSerializer.Deserialize<T>(line, Options) is { } entry && isWhole(entry))
                    {
                        entries.Add(entry);
                    }
                }
                catch (JsonException)
                {
                    // A line that was cut off costs that one entry, not the others.
                }
            }

            return entries;
        }
    }

    public void Add(IEnumerable<T> entries)
    {
        var lines = string.Concat(entries.Select(entry => JsonSerializer.Serialize(entry, Options) + "\n"));
        if (lines.Length == 0)
        {
            return;
        }

        lock (_gate)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
            using var file = new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.Read);
            if (file.Length > 0)
            {
                // The line before may have been cut off.
                file.Seek(-1, SeekOrigin.End);
                if (file.ReadByte() != '\n')
                {
                    lines = "\n" + lines;
                }
            }

            file.Seek(0, SeekOrigin.End);
            file.Write(Encoding.UTF8.GetBytes(lines));
        }
    }
}
