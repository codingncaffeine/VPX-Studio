using VpxStudio.Core.Firmware;
using VpxStudio.Core.Library;

namespace VpxStudio.App.Services;

/// <summary>One thing that would spoil a game on a table, which the app can put right without asking anything.</summary>
/// <param name="Table">The table.</param>
/// <param name="Issue">What was found.</param>
/// <param name="What">What will be done about it, in a few words.</param>
public sealed record PlannedFix(LocalTable Table, ReadyIssue Issue, string What);

/// <summary>
/// The fixes that take one press on a table's page, for all tables at once. Only what needs no choice and no file from
/// the player is here: a ROM to download or a card image to find stays on the table's own page.
/// </summary>
public static class TableFixes
{
    /// <summary>Everything that can be put right now, table by table in the order of the collection.</summary>
    public static IReadOnlyList<PlannedFix> Plan(LocalLibrary library, IReadOnlyDictionary<string, ReadyReport> ready)
    {
        var planned = new List<PlannedFix>();
        foreach (var table in library.Tables.OrderBy(table => table.Name, StringComparer.OrdinalIgnoreCase))
        {
            if (!ready.TryGetValue(table.TablePath, out var report))
            {
                continue;
            }

            planned.AddRange(report.Issues.Select(issue => (Issue: issue, What: issue switch
            {
                ReadyIssue.NotSetUp => "Set the machine up",
                ReadyIssue.SoftSound => "Turn the machine's sound up",
                ReadyIssue.SoftSoundSet => "Play its sound set at full volume",
                ReadyIssue.SeveralCoins => "Make one coin buy a credit",
                ReadyIssue.Quiet => "Turn the machine's volume up",
                ReadyIssue.MisreadChip => "Correct the chip in its ROM",
                ReadyIssue.OldScript => "Remove the corrected script of an older version",
                ReadyIssue.ScriptFix when report.Fix is not null => "Get the corrected script",
                ReadyIssue.GameFile when report.IsCardImage => "Make the game file from the card image",
                ReadyIssue.GameFile when report.UpdateFile is not null => "Make the game file from the maker's update",
                _ => null,
            })).Where(fix => fix.What is not null).Select(fix => new PlannedFix(table, fix.Issue, fix.What!)));
        }

        return planned;
    }

    /// <summary>
    /// Makes one of them. The caller has seen to it that no table plays. Throws <see cref="InvalidOperationException"/>,
    /// with words for the player, when it did not work; the table is as it was then.
    /// </summary>
    public static async Task ApplyAsync(AppServices services, PlannedFix fix, CancellationToken cancel)
    {
        var (table, program) = (fix.Table, services.Settings.Read(settings => settings.VisualPinballPath));
        try
        {
            switch (fix.Issue)
            {
                case ReadyIssue.NotSetUp:
                    await FirstSetup.RunAsync(program, table, services.WorkFolder, services.Now(), services.RunMachine, cancel, services.FindVpmuLibrary()).ConfigureAwait(false);
                    break;
                case ReadyIssue.SoftSound:
                    TableSound.TurnUp(table);
                    break;
                case ReadyIssue.SoftSoundSet:
                    SoundSet.Find(table)?.PlayAtFull();
                    break;
                case ReadyIssue.SeveralCoins or ReadyIssue.Quiet:
                    var machine = MachineSettings.Load(program, table).Settings ?? throw new InvalidOperationException("The machine's settings could not be read.");
                    machine.Save(fix.Issue == ReadyIssue.Quiet ? machine.AudibleVolume() : machine.OneCoinForCredit(), services.Now());
                    break;
                case ReadyIssue.MisreadChip:
                    services.CorrectRom(table.RequiredRom!, table.Folder);
                    break;
                case ReadyIssue.OldScript:
                    TableScript.RemoveOurs(table.TablePath);
                    break;
                case ReadyIssue.ScriptFix when services.Ready.GetValueOrDefault(table.TablePath)?.Fix is { } script:
                    await services.InstallScriptFix(table.TablePath, script).ConfigureAwait(false);
                    break;
                case ReadyIssue.GameFile when table.RequiredRom is { } rom:
                    await services.MakeGameFileAsync(services.Ready.GetValueOrDefault(table.TablePath)?.UpdateFile ?? Path.Combine(table.Folder, "pinmame", "roms", rom + ".zip"), rom, table.Folder).ConfigureAwait(false);
                    break;
                default:
                    throw new InvalidOperationException("This can't be put right from here.");
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or HttpRequestException or VpxStudio.Core.Vpx.VpxInstallException)
        {
            throw new InvalidOperationException(error.Message);
        }
    }
}
