This version adds scores and achievements. VPX Studio now reads what a machine keeps track of while you play, shows your score when you close the table, and unlocks achievements during the game.

## Downloads

- **Linux:** `VPXStudio-0.0.4-x86_64.AppImage` (one file for any current distro: make it executable and run it) or `VPXStudio-0.0.4-linux-x64.tar.gz` (unpack it anywhere and run `./vpxstudio`).
- **Debian and Ubuntu:** `vpx-studio_0.0.4_amd64.deb`, for example with `sudo apt install ./vpx-studio_0.0.4_amd64.deb`. It works on Debian 12, Ubuntu 22.04 and anything newer.
- **Arch Linux:** the [`vpx-studio-bin`](https://aur.archlinux.org/packages/vpx-studio-bin) package from the AUR, for example with `yay -S vpx-studio-bin`.
- **Windows:** `VPXStudio-0.0.4-win-x64.zip` (Windows 10 or 11, 64-bit): unzip it anywhere and run `vpxstudio.exe`. Nothing is installed.

Everything is self-contained: .NET ships inside.

## What's New

- **Scores** — When you close a table, VPX Studio shows the score of your game, how it compares to your best one, and what the machine counted along the way. Your own high scores are listed on the table's page.
- **Achievements** — Every table with a readable score has achievements, and more than 150 machines have goals written just for them, such as starting a certain multiball or reaching the final mode. You have to reach each of those in a single game. An Achievements page shows your progress on all your tables.
- **Badges while you play** — With a small plugin for Visual Pinball, a badge and a short sound tell you right away when you unlock something, and a bar shows when you're close to beating a score. VPX Studio asks before it adds the plugin, and you can turn it off in Settings.
- **Fair play** — Achievements and high scores only count when a machine uses its factory rules. VPX Studio tells you when they are off.
- **Online profile** — You can sign in with Discord or GitHub to choose your initials, a picture and a place. This prepares for online scoreboards, which will come in a later version. Your scores aren't sent anywhere yet, and signing in is optional.
- **Pictures and videos by themselves** — The pictures and videos for your tables now download automatically. You can turn this off in Settings.
- **More places for ROMs** — VPX Studio looks for a ROM on several sites and tries them one after another.
- **Table authors** — You can filter and sort the grid by the person who made a table.
- **A new table page** — The page for a table has a new look, and the arrow keys take you to the previous and next table.

## What's Changed

- VPX Studio now tells you when a ROM is missing its sound files or when the emulator can't start it.
- More machines from the 1990s can be set up with one button. When a table has its own script and the button can't be used, the steps to do it by hand are shown instead.
- When you have several versions of a game, you can choose which one is the main one.

## Known Limits

- The Windows build is built, tested and started by automated checks, but nobody has used it by hand yet.
- Scores can't be read from tables without a ROM, or from machines that haven't been mapped yet.
- Some machines don't report what you did on the earlier balls until the last ball starts, so a badge can show up a little late.
- The badges have only been tested on Linux with KDE. Please report anything that doesn't work.
