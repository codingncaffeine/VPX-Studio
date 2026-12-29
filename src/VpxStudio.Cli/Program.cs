using VpxStudio.Core.Catalog;
using VpxStudio.Core.Library;
using VpxStudio.Core.Net;

// Started by this program itself, to run a machine in a process of its own.
if (VpxStudio.Core.Firmware.MachineProcess.Main(args) is { } ran)
{
    return ran;
}

// vpxstudio-cli scan <tables folder> [--cache <folder>]
// Lists the tables under a folder with the catalog game each one matches. It reads the folder and writes nothing into it.
// vpxstudio-cli vpx <Visual Pinball program>
// Prints the version the program carries and the newest build its release page offers. It changes nothing.
if (args.Length == 2 && args[0] == "vpx")
{
    using var web = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
    web.DefaultRequestHeaders.UserAgent.ParseAdd(VpxStudio.Core.Sites.SiteHttp.UserAgent);
    var installed = VpxStudio.Core.Vpx.VpxVersion.FromProgram(args[1]);
    var latest = await new VpxStudio.Core.Vpx.VpxReleases(web).LatestAsync(VpxStudio.Core.Vpx.VpxReleases.ThisPlatform);
    Console.WriteLine($"Installed: {installed?.Display ?? "not recognized"}");
    Console.WriteLine(latest is null
        ? "Newest: none for this kind of computer"
        : $"Newest: {latest.Name} ({latest.Version.Display}), {latest.FileName}, {latest.Size / 1048576} MB, checksum {(latest.Sha256 is null ? "not published" : "published")}");
    Console.WriteLine(installed is not null && latest is not null && latest.Version.CompareTo(installed) > 0 ? "An update is available." : "No update.");
    return 0;
}

// vpxstudio-cli roms <Visual Pinball program> <table list file> <maker>
// For each of a maker's games that the table list has no ROM for, prints the ROM names the emulator's own list gives.
if (args.Length == 4 && args[0] == "roms")
{
    var emulator = VpxStudio.Core.Library.RomCatalog.Load(args[1]);
    var list = await GameCatalog.LoadAsync(args[2]);
    var games = list.Games.Where(game => game.Manufacturer.Contains(args[3], StringComparison.OrdinalIgnoreCase) && game.VpxTables().Count > 0).ToList();
    var without = games.Where(game => !game.RomNames.Any()).OrderBy(game => game.Name).ToList();
    var named = 0;
    foreach (var game in without)
    {
        var sets = emulator.For(game, []);
        named += sets.Count > 0 ? 1 : 0;
        Console.WriteLine($"{game.Name} ({game.Year}): {(sets.Count == 0 ? "not in the emulator's list" : string.Join(", ", sets.Take(5).Select(set => set.Id + ".zip")) + (sets.Count > 5 ? $" and {sets.Count - 5} more" : ""))}");
    }

    Console.WriteLine($"\nThe emulator's list has {emulator.Count} ROMs. Of {games.Count} games by this maker, {without.Count} have no ROM in the table list; the emulator names ROMs for {named} of them.");
    return 0;
}

// vpxstudio-cli keeps <Visual Pinball program> <folder> <ROM name> ...
// Lists what each ROM's machine keeps count of, by the names it has for them. The folder is a table's folder: a ROM
// whose names are inside its own files is read from "pinmame/roms" in it, and one that is not there says so.
if (args.Length >= 4 && args[0] == "keeps")
{
    foreach (var rom in args[3..])
    {
        var table = new LocalTable(Path.Combine(Path.GetFullPath(args[2]), "table.vpx"), [rom], false, false) { RequiredRom = rom };
        var here = File.Exists(Path.Combine(table.Folder, "pinmame", "roms", rom + ".zip"));
        var map = VpxStudio.Core.Firmware.MemoryMap.For(args[1], table, rom);
        Console.WriteLine($"{rom}\t{(here ? "rom" : "no rom")}\t{(map is null ? "no map" : map.Play.Counters.Count + " counters")}\t{string.Join(" | ", map?.Play.Counters.Select(counter => counter.Label) ?? [])}");
    }

    return 0;
}

// vpxstudio-cli script <table file>
// Prints a table's script.
if (args.Length == 2 && args[0] == "script")
{
    Console.Out.Write(VpxFile.ReadScript(Path.GetFullPath(args[1])));
    return 0;
}

// vpxstudio-cli leftovers <Visual Pinball program> <tables folder> <table list file>
// Lists what the Maintenance window would call a leftover, and the tables without a backglass, and changes nothing.
if (args.Length == 4 && args[0] == "leftovers")
{
    var library = LocalLibrary.Scan(args[2], new TableMatcher(await GameCatalog.LoadAsync(args[3])));
    var found = Leftovers.Find(library, RomCatalog.Load(args[1]));
    foreach (var one in found)
    {
        Console.WriteLine($"{one.Size / (1024.0 * 1024):0} MB\t{Path.GetRelativePath(args[2], one.Path)}\t{one.Why}");
    }

    var missing = MissingBackglasses.Find(library);
    Console.WriteLine($"{found.Count} leftovers, {found.Sum(one => one.Size) / (1024.0 * 1024 * 1024):0.0} GB; {missing.Count} tables without a backglass, {missing.Count(one => one.Page is not null)} of them listed on a site the app can fetch from");
    return 0;
}

// vpxstudio-cli downloads <tables folder> <downloads folder> <table list file>
// Says what the app makes of each table, backglass and ROM file in a Downloads folder. It reads and changes nothing.
if (args.Length == 4 && args[0] == "downloads")
{
    var list = await GameCatalog.LoadAsync(args[3]);
    var listed = new GameCatalog(list.Games.Where(game => game.VpxTables().Count > 0).ToList());
    var names = new TableMatcher(listed);
    var mine = LocalLibrary.Scan(args[1], names);
    foreach (var file in Directory.EnumerateFiles(args[2]).Order(StringComparer.OrdinalIgnoreCase))
    {
        if (!new[] { ".zip", ".rar", ".7z", ".vpx", ".directb2s" }.Contains(Path.GetExtension(file), StringComparer.OrdinalIgnoreCase))
        {
            continue;
        }

        var item = VpxStudio.Core.Downloads.Inbox.Recognize(file, listed, names, mine);
        Console.WriteLine(item is null
            ? $"left alone      {Path.GetFileName(file)}"
            : $"{(item.AlreadyInstalled ? "installed      " : "NOT installed  ")} {Path.GetFileName(file)}\n                 -> {item.Kind} for {item.Game.Name} ({item.Game.Manufacturer} {item.Game.Year}){(item.RomName is null ? "" : ", ROM " + item.RomName)}");
    }

    return 0;
}

// vpxstudio-cli machine <Visual Pinball program> <table file> [name=value ...]
// Lists the settings a table's machine keeps in its memory, in the words the app uses. With values it saves them
// into the table's memory file, the way the app does: run it on a copy to try something out.
if (args.Length >= 3 && args[0] == "machine")
{
    var folder = Path.GetDirectoryName(Path.GetFullPath(args[2]))!;
    var table = TableScanner.Scan(folder).FirstOrDefault(found => found.TablePath == Path.GetFullPath(args[2]));
    if (table is null)
    {
        Console.Error.WriteLine("There is no table there.");
        return 1;
    }

    var (state, machine) = VpxStudio.Core.Firmware.MachineSettings.Load(args[1], table);
    Console.WriteLine($"{table.Name}: {state}");
    if (machine is null)
    {
        return 0;
    }

    // A value is given in the words of the setting's choices, or as the machine stores it.
    var values = new Dictionary<string, long>();
    foreach (var pair in args.Skip(3).Select(arg => arg.Split('=', 2)))
    {
        var setting = machine.Settings.FirstOrDefault(setting => setting.Name.Equals(pair[0], StringComparison.OrdinalIgnoreCase));
        if (setting is null || pair.Length < 2)
        {
            Console.Error.WriteLine($"There is no setting called \"{pair[0]}\".");
            return 1;
        }

        values[setting.Id] = setting.Options.FirstOrDefault(option => option.Text.Equals(pair[1], StringComparison.OrdinalIgnoreCase))?.Value ?? long.Parse(pair[1], System.Globalization.CultureInfo.InvariantCulture);
    }

    if (values.Count > 0)
    {
        try
        {
            Console.WriteLine("Saved. The file as it was: " + machine.Save(values, DateTimeOffset.Now));
            return 0;
        }
        catch (InvalidOperationException error)
        {
            Console.Error.WriteLine(error.Message);
            return 1;
        }
    }

    foreach (var group in machine.Settings.GroupBy(setting => setting.Topic).OrderBy(group => group.Key))
    {
        Console.WriteLine("== " + VpxStudio.Core.Firmware.SettingWords.TitleOf(group.Key));
        foreach (var setting in group)
        {
            Console.WriteLine($"{(setting.Explanation is null ? "?" : " ")} {setting.Name} = {setting.Show(setting.Value)}{(setting.Factory is { } factory && factory != setting.Value ? $" (factory: {setting.Show(factory)})" : "")}  [{setting.MakersLabel}]");
        }
    }

    return 0;
}

// vpxstudio-cli played <Visual Pinball program> <ROM name> <memory file> [<memory file from later>]
// Reads the scores and counters in a machine's memory file. With a second file it says what was played in between.
if (args.Length is 4 or 5 && args[0] == "played")
{
    if (VpxStudio.Core.Firmware.MemoryMap.Load(args[1], args[2]) is not { } map)
    {
        Console.WriteLine($"{args[2]}: there is no map for this ROM");
        return 1;
    }

    var readings = args.Skip(3).Select(file => VpxStudio.Core.Play.MachineReading.From(File.ReadAllBytes(file), map)).ToList();
    if (readings.Contains(null))
    {
        Console.WriteLine($"{args[2]}: the file does not fit the map");
        return 1;
    }

    foreach (var reading in readings)
    {
        Console.WriteLine($"{args[2]}: scores {(reading!.Scores is { } scores ? string.Join(" ", scores) : "not kept")}, players {reading.Players?.ToString() ?? "?"}, game over {reading.GameOver?.ToString() ?? "?"}, balls {reading.Balls?.ToString() ?? "?"}, {reading.Counters.Count} counters, list [{string.Join(", ", reading.List.Select(place => $"{place.Initials ?? "?"} {place.Score}"))}]");
    }

    if (readings is [{ } earlier, { } later])
    {
        Console.WriteLine(VpxStudio.Core.Play.PlayResult.Between(earlier, later) is { } result
            ? $"played: scores [{string.Join(" ", result.Scores)}], games {result.Games?.ToString() ?? "?"}, finished {result.Finished?.ToString() ?? "?"}, place {VpxStudio.Core.Play.PlayResult.PlaceOn(earlier.HighScores, result.OwnScore)?.ToString() ?? "none"}, own score {result.OwnScore?.ToString() ?? "none"}, shown [{string.Join("; ", VpxStudio.Core.Play.PlayCounters.Feats(result).Select(feat => feat.Name + ": " + feat.Count))}], counted {string.Join(", ", result.Counted.Select(count => count.Key + " +" + count.Value))}"
            : "no game was played");
    }

    return 0;
}

// vpxstudio-cli counters <Visual Pinball program> <table file> [<ROM name>]
// Lists what a table's machine counts, with what its memory file says now.
if (args.Length is 3 or 4 && args[0] == "counters")
{
    var file = Path.GetFullPath(args[2]);
    if (TableScanner.Scan(Path.GetDirectoryName(file)!).FirstOrDefault(found => found.TablePath == file) is not { } table || (args.ElementAtOrDefault(3) ?? table.RequiredRom) is not { } rom
        || VpxStudio.Core.Firmware.MemoryMap.For(args[1], table, rom) is not { } map)
    {
        Console.WriteLine("there is no map for this table's ROM");
        return 1;
    }

    var memory = VpxStudio.Core.Firmware.MachineSettings.MemoryPathFor(table, rom);
    var counts = File.Exists(memory) ? VpxStudio.Core.Play.MachineReading.From(File.ReadAllBytes(memory), map)?.Counters : null;
    Console.WriteLine($"{rom}: {map.Play.Counters.Count} counters");
    foreach (var counter in map.Play.Counters)
    {
        Console.WriteLine($"{counter.Addresses[0]:x4} {counter.Label} = {(counts?.TryGetValue(VpxStudio.Core.Play.MachineReading.KeyOf(counter), out var count) == true ? count : "?")}");
    }

    return 0;
}

// vpxstudio-cli achievements <Visual Pinball program> <ROM name>
// Lists the achievements that were written for a ROM's machine, each with what it is told by.
if (args.Length == 3 && args[0] == "achievements")
{
    var goals = VpxStudio.Core.Play.MachineGoals.Of(args[2]);
    if (goals.Count == 0 || VpxStudio.Core.Firmware.MemoryMap.Load(args[1], args[2]) is not { } map)
    {
        Console.WriteLine($"{args[2]}: {(goals.Count == 0 ? "nothing was written for this machine" : "there is no map for this ROM")}");
        return 1;
    }

    var has = map.Play.Counters.Select(counter => counter.Label).ToHashSet(StringComparer.OrdinalIgnoreCase);
    foreach (var one in goals)
    {
        var goal = one.Goal!;
        var by = goal.Score is not null ? ["score"] : goal.Counters.Select(label => label + (has.Contains(label) ? "" : " (NOT IN THE MAP)"))
            .Concat(goal.Switches.Select(number => $"switch {number}")).Concat(goal.Each.Select(number => $"every switch {number}")).Concat(goal.Pictures.Select(sum => $"picture {sum:x16}"));
        Console.WriteLine($"{one.Tier,-8} {one.Name}: {one.Text} [{string.Join(", ", by)}]");
    }

    return 0;
}

// vpxstudio-cli volume <table file> [<percent>|usual]   (VPXSTUDIO_PROGRAM = a Visual Pinball program, for a table never played)
// Shows how loud a table's machine is set and how far it can go, or sets it the way the app does: run it on a copy to
// try it out.
if (args.Length is 2 or 3 && args[0] == "volume")
{
    var file = Path.GetFullPath(args[1]);
    if (TableScanner.Scan(Path.GetDirectoryName(file)!).FirstOrDefault(found => found.TablePath == file) is not { } table)
    {
        Console.Error.WriteLine("There is no table there.");
        return 1;
    }

    // A table that was never played has no levels of the emulator's yet. With a Visual Pinball named, they are found out as the app does it.
    if (Environment.GetEnvironmentVariable("VPXSTUDIO_PROGRAM") is { Length: > 0 } program)
    {
        var work = Path.Combine(Path.GetTempPath(), "vpxstudio-cli-" + Environment.ProcessId);
        Console.WriteLine($"first run: {await VpxStudio.Core.Firmware.FirstRun.RunAsync(VpxStudio.Core.Firmware.MachineProcess.LibraryFor(program), table, work, VpxStudio.Core.Firmware.MachineProcess.RunAsync)}");
        if (Directory.Exists(work))
        {
            Directory.Delete(work, recursive: true);
        }
    }

    if (args.Length == 3)
    {
        var playfield = TableSound.Read(table).Playfield;
        TableSound.Save(table, new TableSound(args[2] == "usual" ? null : int.Parse(args[2], System.Globalization.CultureInfo.InvariantCulture), playfield));
    }

    var sound = TableSound.Read(table);
    Console.WriteLine($"{table.Name}: the machine's sound {(sound.Machine is { } own ? own + "%" : "as for all tables")}, can go up to {TableSound.MostMachine(table)}%; the playfield's sounds {(sound.Playfield is { } set ? set + "%" : "as for all tables")}");
    return 0;
}

// vpxstudio-cli setup <Visual Pinball program> <table file>
// Sets up a machine that takes no coins until its memory has been set up, the way the app does: run it on a copy to
// try it out.
if (args.Length == 3 && args[0] == "setup")
{
    var file = Path.GetFullPath(args[2]);
    if (TableScanner.Scan(Path.GetDirectoryName(file)!).FirstOrDefault(found => found.TablePath == file) is not { } table)
    {
        Console.Error.WriteLine("There is no table there.");
        return 1;
    }

    var vpmu = VpxStudio.Core.Vpx.Vpmu.LibraryFor(args[1], VpxStudio.Core.Settings.VpxInstall.SettingsFile());
    if (!VpxStudio.Core.Firmware.FirstSetup.IsNeeded(args[1], table, vpmu))
    {
        Console.WriteLine($"{table.Name}: needs no setup");
        return 0;
    }

    var work = Path.Combine(Path.GetTempPath(), "vpxstudio-cli-" + Environment.ProcessId);
    try
    {
        await VpxStudio.Core.Firmware.FirstSetup.RunAsync(args[1], table, work, DateTimeOffset.Now, VpxStudio.Core.Firmware.MachineProcess.RunAsync, CancellationToken.None, vpmu);
        Console.WriteLine($"{table.Name}: set up");
        return 0;
    }
    catch (InvalidOperationException error)
    {
        Console.Error.WriteLine($"{table.Name}: {error.Message}");
        return 1;
    }
    finally
    {
        if (Directory.Exists(work))
        {
            Directory.Delete(work, recursive: true);
        }
    }
}

// vpxstudio-cli vpx-install <folder>
// Downloads the newest build into a folder that is empty, new, or already holds a Visual Pinball (which it updates).
if (args.Length == 2 && args[0] == "vpx-install")
{
    using var web = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
    web.DefaultRequestHeaders.UserAgent.ParseAdd(VpxStudio.Core.Sites.SiteHttp.UserAgent);
    var latest = await new VpxStudio.Core.Vpx.VpxReleases(web).LatestAsync(VpxStudio.Core.Vpx.VpxReleases.ThisPlatform);
    if (latest is null)
    {
        Console.Error.WriteLine("There is no build for this kind of computer.");
        return 1;
    }

    try
    {
        var folder = Path.GetFullPath(args[1]);
        var program = await VpxStudio.Core.Vpx.VpxInstaller.InstallAsync(web, latest, folder, Path.Combine(Path.GetTempPath(), "vpxstudio-cli-" + Environment.ProcessId));
        Console.WriteLine($"Installed {latest.Name} as {program} ({VpxStudio.Core.Vpx.VpxVersion.FromProgram(program)?.Display ?? "version not recognized"}).");
        return 0;
    }
    catch (VpxStudio.Core.Vpx.VpxInstallException error)
    {
        Console.Error.WriteLine(error.Message);
        return 1;
    }
}

if (args.Length < 2 || args[0] != "scan")
{
    Console.Error.WriteLine("Usage: vpxstudio-cli scan <tables folder> [--cache <folder>]\n       vpxstudio-cli vpx <Visual Pinball program>\n       vpxstudio-cli vpx-install <folder>");
    return 2;
}

var tablesFolder = args[1];
var cacheAt = Array.IndexOf(args, "--cache");
var cache = cacheAt >= 0 && cacheAt + 1 < args.Length
    ? args[cacheAt + 1]
    : Path.Combine(
        Environment.GetEnvironmentVariable("XDG_CACHE_HOME") is { Length: > 0 } xdg ? xdg : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".cache"),
        "vpx-studio");

using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(60) };
http.DefaultRequestHeaders.UserAgent.ParseAdd(VpxStudio.Core.Sites.SiteHttp.UserAgent);
var gamesPath = Path.Combine(cache, CatalogSources.GamesFileName);
var mediaPath = Path.Combine(cache, CatalogSources.MediaFileName);
foreach (var (source, path) in new[] { (CatalogSources.Games, gamesPath), (CatalogSources.Media, mediaPath) })
{
    try
    {
        await CachedDownload.RefreshAsync(http, source, path);
    }
    catch (HttpRequestException error) when (File.Exists(path))
    {
        Console.Error.WriteLine($"Could not refresh {Path.GetFileName(path)} ({error.Message}); using the copy from last time.");
    }
}

var catalog = await GameCatalog.LoadAsync(gamesPath);
var media = await MediaIndex.LoadAsync(mediaPath);
var matcher = new TableMatcher(catalog);
var tables = TableScanner.Scan(tablesFolder);

int sure = 0, review = 0, none = 0, wheels = 0;
foreach (var table in tables)
{
    var best = matcher.Match(table, 1).FirstOrDefault();
    if (table.GameId is { } named && catalog.Find(named) is { } chosen && chosen.Id != best?.Game.Id)
    {
        // The table's information file names its game: that is what the user chose, whatever the file is called.
        best = new TableMatch(chosen, 1, true, true, false);
    }

    var mark = best?.Confidence switch { MatchConfidence.High => "ok    ", MatchConfidence.NeedsReview => "review", _ => "none  " };
    _ = best?.Confidence switch { MatchConfidence.High => sure++, MatchConfidence.NeedsReview => review++, _ => none++ };
    var wheel = best is not null && media.Find(best.Game.Id, "wheel") is not null;
    if (wheel)
    {
        wheels++;
    }

    var game = best is null ? "-" : $"{best.Game.Name} ({best.Game.Manufacturer} {best.Game.Year})  score {best.Score:0.00}{(best.RomAgrees ? " rom" : "")}{(wheel ? " wheel" : "")}";
    var rom = table.RequiredRom is null ? "asks for no ROM by name" : $"asks for {table.RequiredRom} ({(table.HasRequiredRom ? "in its folder" : "NOT in its folder")})";
    var played = table.Stats.LastPlayed is { } last
        ? $"last played {last.ToLocalTime():yyyy-MM-dd HH:mm}" + (table.Stats.PlayTime is { } time ? $", {time.TotalMinutes:0} min in all" : "") + (table.Stats.Plays is { } plays ? $", {plays} plays" : "")
        : "never played";
    var hardware = best is null ? FirmwareTips.FromScript(table.HardwareScript) : FirmwareTips.HardwareOf(best.Game, [table], RomCatalog.Empty, []);
    var electronics = $"hardware script {table.HardwareScript ?? "none"}, tips for {(hardware is { } known ? FirmwareTips.NameOf(known) : "nothing")}";
    Console.WriteLine($"{mark} {table.Name}\n         -> {game}\n         {rom}; {played}\n         {electronics}");
}

Console.WriteLine($"\n{tables.Count} tables: {sure} matched, {review} to review, {none} unmatched; wheel art available for {wheels}.");
return 0;
