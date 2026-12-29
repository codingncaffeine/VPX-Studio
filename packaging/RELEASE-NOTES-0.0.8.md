This version lets you turn sound sets and score display colors off and on again, and fixes sound sets that were almost too quiet to hear.

## Downloads

- **Linux:** `VPXStudio-0.0.8-x86_64.AppImage` (one file for any current distro: make it executable and run it) or `VPXStudio-0.0.8-linux-x64.tar.gz` (unpack it anywhere and run `./vpxstudio`).
- **Debian and Ubuntu:** `vpx-studio_0.0.8_amd64.deb`, for example with `sudo apt install ./vpx-studio_0.0.8_amd64.deb`. It works on Debian 12, Ubuntu 22.04 and anything newer.
- **Arch Linux:** the [`vpx-studio-bin`](https://aur.archlinux.org/packages/vpx-studio-bin) package from the AUR, for example with `yay -S vpx-studio-bin`.
- **Windows:** `VPXStudio-0.0.8-win-x64.zip` (Windows 10 or 11, 64-bit): unzip it anywhere and run `vpxstudio.exe`. Nothing is installed.

Everything is self-contained: .NET ships inside. If you have version 0.0.7, it will tell you about this one. The AppImage, the Windows version, the unpacked Linux version and the .deb can update themselves from there.

## What's New

- **Turn a sound set off** — If you install a sound set and don't like it, you can turn it off on the table's page or on the Volume page of its preferences, and the machine's own sound comes back. The files stay on your computer, so you can turn it on again at any time.
- **Turn display colors off** — Colors you installed for a table's score display have the same kind of button on the table's page.
- **A volume for the sound set** — The volume slider in a table's preferences now works for sound sets, too. The sound set and the machine's own sound each keep their own volume.

## What's Fixed

- On many tables from the 1990s, sound sets played so quietly that you could hardly hear them. New sound sets are now set up correctly when you install them. For the ones you already have, the table's page and the Maintenance window offer to fix the volume.
- If the only colors a table has are in the older .cRZ format, the table's page now tells you that Visual Pinball 10.9 won't show them and that you need a .cROMc file.

## Known Limits

- The volume fix for sound sets has been confirmed on one table in a real game. The buttons that turn sound sets and display colors off and on have only been tested outside of a game.
- Tables in the same folder that use the same ROM share their sound set and display colors, so turning them off affects all of those tables.
- Sound sets and display colors in a shared folder that you chose in Visual Pinball's own settings can't be turned off here.
- The updater was tried with the AppImage and the unpacked Linux version. On Windows, only its parts have been tested, and installing the .deb this way hasn't been tried yet.
- The Windows build is built, tested and started by automated checks, but nobody has used it by hand yet.
