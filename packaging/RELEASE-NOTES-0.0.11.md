VPX Studio can now record your games on Linux and Windows. It also lets you choose which score display a table shows, and it shows your tables much sooner when it starts.

## Downloads

- **Linux:** `VPXStudio-0.0.11-x86_64.AppImage` (one file for any current distro: make it executable and run it) or `VPXStudio-0.0.11-linux-x64.tar.gz` (unpack it anywhere and run `./vpxstudio`).
- **Debian and Ubuntu:** `vpx-studio_0.0.11_amd64.deb`, for example with `sudo apt install ./vpx-studio_0.0.11_amd64.deb`. It works on Debian 12, Ubuntu 22.04 and anything newer.
- **Arch Linux:** the [`vpx-studio-bin`](https://aur.archlinux.org/packages/vpx-studio-bin) package from the AUR, for example with `yay -S vpx-studio-bin`.
- **Windows:** `VPXStudio-0.0.11-win-x64.zip` (Windows 10 or 11, 64-bit): unzip it anywhere and run `vpxstudio.exe`. Nothing is installed.

Everything is self-contained: .NET ships inside. If you have version 0.0.7 or newer, it will tell you about this one. The AppImage, the Windows version, the unpacked Linux version and the .deb can update themselves from there.

## What's New

- You can record a table while you play it. Choose a key on the new Recording tab in Settings, press it during a game to start recording, and press it again to stop. A short message on the screen tells you when a recording starts and when it has been saved. You'll find the video in the folder you chose, named after the table.
- Only the table and its sound are in the video. Notifications, other programs and achievement badges are left out, and games in HDR are converted so that the colors look right everywhere.
- Many tables show the score twice, once on Visual Pinball's score panel and once on a display of their own. There is a new "Score display" page in a table's Preferences where you can choose which of the two you want to see.
- VPX Studio can now make the game file for more of the newer tables that run on VPMU: the ones whose maker publishes the game as a single update file that isn't encrypted. The table's page tells you which update you need and opens the maker's download page. When the file arrives in your Downloads folder, VPX Studio offers to make the game file from it. It also works if you put the update in the table's own folder.
- If the maker's update is encrypted, the table's page tells you so and explains what to do if you have the key.

## What's Fixed

- VPX Studio could take a very long time to show your tables when it started, especially if you have a lot of them. Now they're on the screen right away, and it checks the folder for changes afterward.
- After it made a game file from an SD card image, VPX Studio started setting up the machine on its own, but the table's page still showed the "Set up this table" button. Pressing it told you that a table was running when none was. The page now shows that the setup is in progress, and you can stop it there.
- When VPX Studio is busy with something else, its messages now say what it's doing instead of telling you to close a table.
- VPX Studio couldn't tell which game file some of these tables need, so it didn't notice when the file was missing.

## Known Limits

- Recording on Windows is new. It has been tested on Windows, but not yet with Visual Pinball itself. If something goes wrong, please open an issue and attach `recording.log` from the `%LOCALAPPDATA%\VPX Studio\cache\logs` folder.
- On Linux, recording needs `ffmpeg`, plus `pactl` and `parec` for the sound. On Windows, you don't have to install anything else.
