using System.Text.Json;

namespace VpxStudio.Core.Catalog;

/// <summary>One downloadable picture, video or sound, with the checksum the index publishes for it.</summary>
public sealed record MediaAsset(string Kind, string Url, string? Md5);

/// <summary>
/// The media index: for each game id, the pictures, videos and sounds that can be downloaded.
/// Kinds are the index's own names, with the resolution folder as a prefix where there is one
/// ("wheel", "flyer", "1k/bg", "4k/table").
/// </summary>
public sealed class MediaIndex
{
    private readonly Dictionary<string, IReadOnlyList<MediaAsset>> _byGame;

    private MediaIndex(Dictionary<string, IReadOnlyList<MediaAsset>> byGame) => _byGame = byGame;

    public static MediaIndex Empty { get; } = new([]);

    public int Count => _byGame.Count;

    public IReadOnlyList<MediaAsset> For(string gameId) =>
        _byGame.TryGetValue(gameId, out var list) ? list : [];

    public MediaAsset? Find(string gameId, string kind) =>
        For(gameId).FirstOrDefault(asset => asset.Kind == kind);

    public static async Task<MediaIndex> LoadAsync(Stream json, CancellationToken cancel = default)
    {
        using var document = await JsonDocument.ParseAsync(json, cancellationToken: cancel).ConfigureAwait(false);
        var byGame = new Dictionary<string, IReadOnlyList<MediaAsset>>(StringComparer.Ordinal);
        if (document.RootElement.ValueKind != JsonValueKind.Object)
        {
            return new MediaIndex(byGame);
        }

        foreach (var game in document.RootElement.EnumerateObject())
        {
            var assets = new List<MediaAsset>();
            if (game.Value.ValueKind == JsonValueKind.Object)
            {
                Collect(game.Value, "", assets);
            }

            byGame[game.Name] = assets;
        }

        return new MediaIndex(byGame);
    }

    public static async Task<MediaIndex> LoadAsync(string path, CancellationToken cancel = default)
    {
        await using var stream = File.OpenRead(path);
        return await LoadAsync(stream, cancel).ConfigureAwait(false);
    }

    private static void Collect(JsonElement group, string prefix, List<MediaAsset> assets)
    {
        foreach (var property in group.EnumerateObject())
        {
            if (property.Value.ValueKind == JsonValueKind.Object)
            {
                Collect(property.Value, prefix + property.Name + "/", assets);
                continue;
            }

            if (property.Value.ValueKind != JsonValueKind.String || property.Name.EndsWith("_md5", StringComparison.Ordinal))
            {
                continue;
            }

            var url = property.Value.GetString();
            if (url is null || !url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            string? md5 = group.TryGetProperty(property.Name + "_md5", out var sum) && sum.ValueKind == JsonValueKind.String
                ? sum.GetString()
                : null;
            assets.Add(new MediaAsset(prefix + property.Name, url, md5));
        }
    }
}
