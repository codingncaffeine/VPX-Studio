using System.Globalization;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using VpxStudio.App.Services;
using VpxStudio.Core.Catalog;

namespace VpxStudio.App.ViewModels;

/// <summary>One downloadable file of the selected game, with the page it is offered on.</summary>
public sealed class FileRow
{
    public FileRow(string title, string? details, string? url, Func<Uri, Task> open)
    {
        Title = title;
        Details = details;

        // The list comes from the internet: only ordinary web links are ever opened.
        if (Uri.TryCreate(url, UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp))
        {
            Link = uri;
            LinkText = "Open on " + (uri.Host.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? uri.Host[4..] : uri.Host);
        }

        OpenCommand = new AsyncRelayCommand(() => Link is null ? Task.CompletedTask : open(Link));
    }

    public string Title { get; }
    public string? Details { get; }
    public bool HasDetails => !string.IsNullOrEmpty(Details);
    public Uri? Link { get; }
    public string LinkText { get; } = "No working link listed";
    public bool HasLink => Link is not null;
    public IAsyncRelayCommand OpenCommand { get; }
}

public sealed record FileSection(string Title, IReadOnlyList<FileRow> Files);

/// <summary>The selected game: a large picture, its facts and its files.</summary>
public sealed partial class GameDetail : ObservableObject
{
    private const int PreviewWidth = 640;

    public GameDetail(CatalogGame game, Thumbnails thumbnails, Func<Uri, Task> open)
    {
        Game = game;
        Title = game.Name;
        Subtitle = string.Join(" · ", new[]
        {
            game.Manufacturer,
            game.Year > 0 ? game.Year.ToString(CultureInfo.InvariantCulture) : null,
            TypeName(game.Type),
            game.Players is > 0 ? (game.Players == 1 ? "1 player" : $"{game.Players} players") : null,
        }.Where(part => !string.IsNullOrWhiteSpace(part)));
        Designers = game.Designers is { Count: > 0 } designers ? "Designed by " + string.Join(", ", designers) : null;

        var sections = new List<FileSection>();
        Add(sections, "Tables", game.VpxTables(), file => file.Version is { Length: > 0 } version ? "Version " + version : "Table", open);
        Add(sections, "Backglasses", Newest(game.B2sFiles), file => file.Version is { Length: > 0 } version ? "Version " + version : "Backglass", open);
        Add(sections, "ROMs", Newest(game.RomFiles), file => file.Version is { Length: > 0 } rom ? rom : "ROM", open);
        Sections = sections;

        if (game.PreviewUrl() is { } url)
        {
            IsLoadingPreview = true;
            _ = Task.Run(async () =>
            {
                var bitmap = await thumbnails.DecodeAsync(url, PreviewWidth).ConfigureAwait(false);
                Dispatcher.UIThread.Post(() =>
                {
                    Preview = bitmap;
                    IsLoadingPreview = false;
                });
            });
        }
    }

    public CatalogGame Game { get; }
    public string Title { get; }
    public string Subtitle { get; }
    public string? Designers { get; }
    public bool HasDesigners => Designers is not null;
    public IReadOnlyList<FileSection> Sections { get; }

    [ObservableProperty]
    public partial Bitmap? Preview { get; set; }

    [ObservableProperty]
    public partial bool IsLoadingPreview { get; set; }

    private static IReadOnlyList<CatalogFile> Newest(List<CatalogFile>? files) =>
        (files ?? []).OrderByDescending(file => file.UpdatedAt).ToList();

    private static void Add(List<FileSection> sections, string title, IReadOnlyList<CatalogFile> files, Func<CatalogFile, string> name, Func<Uri, Task> open)
    {
        if (files.Count == 0)
        {
            return;
        }

        sections.Add(new FileSection(title, files.Select(file => new FileRow(name(file), Details(file), file.PageUrl(), open)).ToList()));
    }

    private static string? Details(CatalogFile file)
    {
        var parts = new List<string>();
        if (file.Authors is { Count: > 0 } authors)
        {
            parts.Add("by " + string.Join(", ", authors));
        }

        if (file.UpdatedAt > 0)
        {
            parts.Add("updated " + DateTimeOffset.FromUnixTimeMilliseconds(file.UpdatedAt).ToString("MMM yyyy", CultureInfo.CurrentCulture));
        }

        if (file.Features is { Count: > 0 } features)
        {
            parts.Add(string.Join(", ", features));
        }

        return parts.Count > 0 ? string.Join(" · ", parts) : null;
    }

    private static string? TypeName(string? type) => type switch
    {
        "SS" => "Solid state",
        "EM" => "Electromechanical",
        "PM" => "Pure mechanical",
        _ => null,
    };
}
