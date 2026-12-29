This version looks after your whole collection at once, lets you set the volume of each table, and adds nearly 500 achievements that are built on what each machine keeps count of itself.

## Downloads

- **Linux:** `VPXStudio-0.0.6-x86_64.AppImage` (one file for any current distro: make it executable and run it) or `VPXStudio-0.0.6-linux-x64.tar.gz` (unpack it anywhere and run `./vpxstudio`).
- **Debian and Ubuntu:** `vpx-studio_0.0.6_amd64.deb`, for example with `sudo apt install ./vpx-studio_0.0.6_amd64.deb`. It works on Debian 12, Ubuntu 22.04 and anything newer.
- **Arch Linux:** the [`vpx-studio-bin`](https://aur.archlinux.org/packages/vpx-studio-bin) package from the AUR, for example with `yay -S vpx-studio-bin`.
- **Windows:** `VPXStudio-0.0.6-win-x64.zip` (Windows 10 or 11, 64-bit): unzip it anywhere and run `vpxstudio.exe`. Nothing is installed.

Everything is self-contained: .NET ships inside.

## What's New

- **Achievements from the machine's own counts** — 494 more achievements, 1,880 in all, and 28 more machines have a set of their own. The new ones are things the machine itself asks you to do and keeps count of: beat an opponent, win a round, spell a word, collect each kind of jackpot. VPX Studio can now read those counts on two more families of machines from the 1990s.
- **A volume for each table** — A table's Preferences now begin with its volume: one slider for the machine's own sound and one for the playfield's. Many older machines had a volume knob inside and no setting for it, so this is the only place to turn them up or down.
- **Maintenance** — A new window looks after all your tables at once. Its first page lists everything that takes one press on each table, such as a machine to set up or a sound to turn up, and does it all in one go.
- **Missing backglasses** — The Backglasses page lists the tables that have no backglass file and fetches them one after another. You choose how many it may fetch in a day, so that a site's daily limit is left for tables, and it goes on by itself on the following days.
- **Leftovers** — The Leftovers page finds big files in your table folders that Visual Pinball doesn't read, such as an archive left beside a table, and moves the ones you leave checked to the trash.
- **Backups** — The Backups page keeps one archive of every table's scores and settings, which is what you can't download again. Putting a backup back first makes a backup of how things are now.
- **Even volume** — How loud a machine is gets measured while you play its table. The Even Volume page lists the tables that are clearly louder or softer than most of yours and sets them to match with one button.
- **A chase that builds up** — The banner for a score you're closing in on now comes up when you're halfway there, again at three quarters of the way and once more when you've almost got it, with its bar filled further each time.

## What's Fixed

- Some older machines were far quieter than the rest, because the emulator plays them at a fraction of their full level. VPX Studio now points them out and turns them up, and does so by itself when you install their ROM.
- A table that had never been played had no preferences to show and asked you to play it once first. Its machine now gets a short, silent first run in the background, and the preferences are there from the start.
- A table could be shown as ready to play although its machine didn't start. A machine that fails its first run is now marked, and the game files of the newer machines are checked by their emulator.

## Known Limits

- None of the achievements that are read in the new way has been seen to unlock in a real game yet. The counts were checked against machines running on a test bench.
- A machine's loudness is only measured in games you start from VPX Studio with "Show achievements while I play" switched on, and the Even Volume page has nothing to compare until two tables have been played for a while. The measuring has been tried with the emulator outside Visual Pinball only.
- The queue for missing backglasses has not run for days on end against the sites yet.
- For a few machines, only the English version of the ROM has achievements of its own.
- The Windows build is built, tested and started by automated checks, but nobody has used it by hand yet.
