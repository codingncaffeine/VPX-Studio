VPX Studio can now follow your score on many of the newest machines, from about 2015 on, while you play. That removes most of the limits that version 0.0.9 had on them.

## Downloads

- **Linux:** `VPXStudio-0.0.10-x86_64.AppImage` (one file for any current distro: make it executable and run it) or `VPXStudio-0.0.10-linux-x64.tar.gz` (unpack it anywhere and run `./vpxstudio`).
- **Debian and Ubuntu:** `vpx-studio_0.0.10_amd64.deb`, for example with `sudo apt install ./vpx-studio_0.0.10_amd64.deb`. It works on Debian 12, Ubuntu 22.04 and anything newer.
- **Arch Linux:** the [`vpx-studio-bin`](https://aur.archlinux.org/packages/vpx-studio-bin) package from the AUR, for example with `yay -S vpx-studio-bin`.
- **Windows:** `VPXStudio-0.0.10-win-x64.zip` (Windows 10 or 11, 64-bit): unzip it anywhere and run `vpxstudio.exe`. Nothing is installed.

Everything is self-contained: .NET ships inside. If you have version 0.0.7 or newer, it will tell you about this one. The AppImage, the Windows version, the unpacked Linux version and the .deb can update themselves from there.

## What's New

- On these machines, you can now play several games in a row, or a game with several players, and every game and player gets their own score.
- The banner that tells you when you're closing in on a score now works on these machines, too.
- If you leave one of these games early, your score so far is kept with that game. It doesn't go on your high score list, because the game wasn't finished.
- The settings have a new Achievements tab. It has everything about the badges and the score banner, including which corner of the screen they appear in, so you can move them if they cover the score on your tables.

## Known Limits

- For all of this, "Show achievements while I play" has to be turned on, and you have to start the table from VPX Studio.
- Some of the newest machines only work this way with certain versions of their game. With any other version, VPX Studio gets your score from the machine's saved file, as version 0.0.9 did. In that case, play one game at a time, by yourself, and finish it.
- Reading the score while you play hasn't been tried on Windows with a real game yet.
- In a table's preferences, setting the machine's sound to 200% makes it louder, but not twice as loud as the text there says. The suggestions on the Even volume page can be off for the same reason.
- The updater was tried with the AppImage and the unpacked Linux version. On Windows, only its parts have been tested, and installing the .deb this way hasn't been tried yet.
- The Windows build is built, tested and started by automated checks, but nobody has used it by hand yet.
