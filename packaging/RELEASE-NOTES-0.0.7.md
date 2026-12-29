This version brings your pinball friends in: compare scores on the tables you share, climb the online leaderboards, and see whose score you're about to beat while you play.

## Downloads

- **Linux:** `VPXStudio-0.0.7-x86_64.AppImage` (one file for any current distro: make it executable and run it) or `VPXStudio-0.0.7-linux-x64.tar.gz` (unpack it anywhere and run `./vpxstudio`).
- **Debian and Ubuntu:** `vpx-studio_0.0.7_amd64.deb`, for example with `sudo apt install ./vpx-studio_0.0.7_amd64.deb`. It works on Debian 12, Ubuntu 22.04 and anything newer.
- **Arch Linux:** the [`vpx-studio-bin`](https://aur.archlinux.org/packages/vpx-studio-bin) package from the AUR, for example with `yay -S vpx-studio-bin`.
- **Windows:** `VPXStudio-0.0.7-win-x64.zip` (Windows 10 or 11, 64-bit): unzip it anywhere and run `vpxstudio.exe`. Nothing is installed.

Everything is self-contained: .NET ships inside.

## What's New

- **Online scores** — Sign in with Discord or GitHub and turn on "Send my scores and achievements" in your profile. It's off until you do, and the [privacy page](https://github.com/codingncaffeine/VPX-Studio/blob/main/PRIVACY.md) lists everything that is sent. If the server can't be reached when a game ends, the result is sent later.
- **Leaderboards** — Each table's page has a Leaderboard tab with the 50 best scores for all time, this month or this week. You can narrow it to your friends, your country or your state.
- **Friends** — The Achievements page has a Friends tab. Trade friend codes, and every table you both play shows up with both of your scores and how far apart they are.
- **Chase your friends** — The banner that tells you when you're closing in on a score now covers your friends' scores, with their picture, and the top places on the leaderboard.
- **695 pictures for your profile** — Pick one from eight groups, from flippers and bumpers to monsters and spaceships. It shows up next to your initials on the leaderboards.
- **Updates from inside the app** — VPX Studio now tells you when a new version is out. The AppImage, the Windows version, the unpacked Linux version and the .deb can update and restart themselves with one button. The AUR package is updated by your package manager, as before. You can turn the check off in Settings.
- **Achievements with their own art** — Achievements that belong to one table show that table's wheel art, and the ones every table shares have new badges.
- **Score goals for more tables** — Tables that keep their own high score list, as many original tables do, now have that list read after a game. They get the high score achievements, and several of them have score goals of their own. These scores stay on your computer.

## What's Fixed

- "Get the corrected script" failed on every table, saying the script wasn't what the list said it was. The scripts were fine, and VPX Studio now accepts them.
- Some older machines show their high score between games in the place where your score was. VPX Studio could take it for your own score.

## Known Limits

- A score only goes online for a table that uses a ROM and whose release VPX Studio can recognize. Tables you install with VPX Studio are always recognized.
- Only a couple of real games have been sent from the app so far, and the banner hasn't been seen with a friend's score in a real game yet.
- The score goals for tables with their own high score list have hardly been tried in real games yet. A score counts there once it makes the table's list, and VPX Studio can't tell whether more than one person was playing.
- The points needed for the new score goals are estimates. If one is far too easy or too hard, please open an issue.
- The updater was tried with the AppImage and the unpacked Linux version. On Windows, only its parts have been tested, and installing the .deb this way hasn't been tried yet.
- The Windows build is built, tested and started by automated checks, but nobody has used it by hand yet.
