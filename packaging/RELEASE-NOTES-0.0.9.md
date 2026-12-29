This version reads your score on the newest machines, from about 2015 on. Until now, VPX Studio said that these machines don't keep a score.

## Downloads

- **Linux:** `VPXStudio-0.0.9-x86_64.AppImage` (one file for any current distro: make it executable and run it) or `VPXStudio-0.0.9-linux-x64.tar.gz` (unpack it anywhere and run `./vpxstudio`).
- **Debian and Ubuntu:** `vpx-studio_0.0.9_amd64.deb`, for example with `sudo apt install ./vpx-studio_0.0.9_amd64.deb`. It works on Debian 12, Ubuntu 22.04 and anything newer.
- **Arch Linux:** the [`vpx-studio-bin`](https://aur.archlinux.org/packages/vpx-studio-bin) package from the AUR, for example with `yay -S vpx-studio-bin`.
- **Windows:** `VPXStudio-0.0.9-win-x64.zip` (Windows 10 or 11, 64-bit): unzip it anywhere and run `vpxstudio.exe`. Nothing is installed.

Everything is self-contained: .NET ships inside. If you have version 0.0.7 or newer, it will tell you about this one. The AppImage, the Windows version, the unpacked Linux version and the .deb can update themselves from there.

## What's Fixed

- Finished games on machines from about 2015 on now get a score, and it can go on your high score list. These machines don't save the score of each game, only all of their scores added together, so VPX Studio works out your score from how much that total went up.
- If you leave one of these games early, VPX Studio now tells you that the machine only saves a score once the game is over.

## Known Limits

- On these newer machines, play one game at a time, by yourself, and close the table when you're done. After several games in a row or a game with several players, VPX Studio can't tell the scores apart.
- The banner that tells you when you're closing in on a score doesn't work on these machines, because their score can't be read while you play.
- The new scores have been checked against the saved memory of one finished game on one machine. Other machines save the total in the same place, but no finished game on them has been checked yet.
- In a table's preferences, setting the machine's sound to 200% makes it louder, but not twice as loud as the text there says. The suggestions on the Even volume page can be off for the same reason.
- The updater was tried with the AppImage and the unpacked Linux version. On Windows, only its parts have been tested, and installing the .deb this way hasn't been tried yet.
- The Windows build is built, tested and started by automated checks, but nobody has used it by hand yet.
