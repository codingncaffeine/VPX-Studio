using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using VpxStudio.Core.Library;
using VpxStudio.Core.Media;

namespace VpxStudio.App.Services;

/// <summary>
/// Gets the pictures and videos the user's tables don't have, by itself and behind everything else: when the app starts and when a
/// table is added. It is used on the window's thread, and works on others.
/// </summary>
public sealed partial class ArtKeeper(AppServices services) : ObservableObject
{
    /// <summary>With less room than this on the drive of the tables, nothing is downloaded that wasn't asked for.</summary>
    private const long LeastRoom = 2L * 1024 * 1024 * 1024;

    // What was tried is left alone until the next start, or until there is a ScreenScraper login to try it with.
    private readonly HashSet<(string Table, string Game, string? Login)> _tried = [];
    private CancellationTokenSource? _run;
    private bool _again;

    /// <summary>Everything there is for a table has arrived.</summary>
    public event Action<LocalTable>? Arrived;

    /// <summary>How far it is, or why something could not be had. Null when there is nothing to say.</summary>
    [ObservableProperty]
    public partial string? Text { get; set; }

    /// <summary>Whether a drive has room for more. Tests put a stand-in here.</summary>
    public Func<string, bool> HasRoom { get; set; } = folder =>
    {
        try
        {
            return new DriveInfo(folder).AvailableFreeSpace > LeastRoom;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return true;
        }
    };

    /// <summary>Looks whether a table lacks something and gets it. Nothing happens when they all have what there is, or when it is turned off.</summary>
    public void Look()
    {
        if (services.Settings.Read(settings => settings.SkipPictures))
        {
            Stop();
            Text = null;
        }
        else if (_run is not null)
        {
            _again = true;
        }
        else
        {
            _ = RunAsync();
        }
    }

    public void Stop()
    {
        _again = false;
        _run?.Cancel();
    }

    private async Task RunAsync()
    {
        using var run = new CancellationTokenSource();
        _run = run;
        var library = services.Library;
        var login = services.ScreenScraper.Username;
        var (program, folder) = services.Settings.Read(settings => (settings.VisualPinballPath, settings.TablesFolder));
        var tables = library.Tables.Select(table => (Table: table, Game: library.GameOf(table.TablePath)))
            .Where(one => one.Game is not null && !_tried.Contains((one.Table.TablePath, one.Game.Id, login)))
            .Select(one => (one.Table, Game: one.Game!)).ToList();
        try
        {
            var (wanted, videos) = await Task.Run(async () =>
            {
                if (tables.Count == 0 || folder is null || !HasRoom(folder))
                {
                    return ([], false);
                }

                var lacking = services.FindVideoPlayer(program) is null ? new HashSet<string>() : await services.Art.LackingVideoAsync(tables, run.Token).ConfigureAwait(false);
                return (tables.Where(one => lacking.Contains(one.Table.TablePath) || TableArt.Missing(one.Table).Count > 0).ToList(), lacking.Count > 0);
            }, run.Token);
            if (wanted.Count == 0)
            {
                return;
            }

            // Told on the window's thread, and no more once it was stopped.
            var progress = new Progress<ArtProgress>(step =>
            {
                if (_run == run && !run.IsCancellationRequested)
                {
                    Text = string.Create(CultureInfo.CurrentCulture, $"Getting pictures and videos: {step.Done:N0} of {step.Total:N0} tables");
                }

                Arrived?.Invoke(step.Table);
            });
            var result = await Task.Run(() => services.Art.FetchAsync(wanted, progress, videos, services.ArtLog, run.Token), run.Token);
            _tried.UnionWith(wanted.Select(one => (one.Table.TablePath, one.Game.Id, login)));
            Text = result.Problem;
        }
        catch (OperationCanceledException)
        {
            Text = null;
        }
        catch (InvalidOperationException)
        {
            // The list could not be had. It is tried again the next time the tables are looked at.
            Text = null;
        }
        finally
        {
            _run = null;
            if (_again)
            {
                _again = false;
                Look();
            }
        }
    }
}
