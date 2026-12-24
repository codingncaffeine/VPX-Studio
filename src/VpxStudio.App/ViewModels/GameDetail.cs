using System.Globalization;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using VpxStudio.App.Services;
using VpxStudio.Core.Catalog;
using VpxStudio.Core.Install;

namespace VpxStudio.App.ViewModels;

public sealed record FileSection(string Title, IReadOnlyList<FileRow> Files);

/// <summary>The selected game: a large picture, its facts and its files.</summary>
public sealed partial class GameDetail : ObservableObject
{
    private const int PreviewWidth = 640;

    public GameDetail(CatalogGame game, AppServices services)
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
        Add(sections, "Tables", game.VpxTables(), file =>
            new FileRow(services, game, file.Version is { Length: > 0 } version ? "Version " + version : "Table", Details(file), file.PageUrl(), InstallKind.Table));
        Add(sections, "Backglasses", Newest(game.B2sFiles), file =>
            new FileRow(services, game, file.Version is { Length: > 0 } version ? "Version " + version : "Backglass", Details(file), file.PageUrl(), null));
        Add(sections, "ROMs", Newest(game.RomFiles), file =>
            new FileRow(services, game, file.Version is { Length: > 0 } rom ? rom : "ROM", Details(file), file.PageUrl(), InstallKind.Rom, file.Version?.Trim().ToLowerInvariant()));
        Sections = sections;
        ShowInstalled(services, services.Library.For(game.Id));

        if (game.PreviewUrl() is { } url)
        {
            IsLoadingPreview = true;
            _ = Task.Run(async () =>
            {
                var bitmap = await services.Thumbnails.DecodeAsync(url, PreviewWidth).ConfigureAwait(false);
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

    /// <summary>The user's own tables of this game, each with its play button.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasInstalled))]
    public partial IReadOnlyList<LocalTableRow> Installed { get; set; } = [];

    public bool HasInstalled => Installed.Count > 0;

    /// <summary>Shows the tables found for this game, keeping the rows of tables that are still there (one may be playing).</summary>
    public void ShowInstalled(AppServices services, IReadOnlyList<VpxStudio.Core.Library.LocalTable> tables)
    {
        var known = Installed.ToDictionary(row => row.TablePath, StringComparer.Ordinal);
        Installed = tables.Select(table => known.TryGetValue(table.TablePath, out var row) ? row : new LocalTableRow(services, table)).ToList();
    }

    [ObservableProperty]
    public partial Bitmap? Preview { get; set; }

    [ObservableProperty]
    public partial bool IsLoadingPreview { get; set; }

    private static IReadOnlyList<CatalogFile> Newest(List<CatalogFile>? files) =>
        (files ?? []).OrderByDescending(file => file.UpdatedAt).ToList();

    private static void Add(List<FileSection> sections, string title, IReadOnlyList<CatalogFile> files, Func<CatalogFile, FileRow> row)
    {
        if (files.Count > 0)
        {
            sections.Add(new FileSection(title, files.Select(row).ToList()));
        }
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
