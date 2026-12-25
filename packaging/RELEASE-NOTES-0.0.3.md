This version adds a full-screen wheel for your tables, controller setup, a window for each machine's own settings, and a page for every table with much more about it.

## Downloads

- **Linux:** `VPXStudio-0.0.3-x86_64.AppImage` (one file for any current distro: make it executable and run it) or `VPXStudio-0.0.3-linux-x64.tar.gz` (unpack it anywhere and run `./vpxstudio`).
- **Arch Linux:** the [`vpx-studio-bin`](https://aur.archlinux.org/packages/vpx-studio-bin) package from the AUR, for example with `yay -S vpx-studio-bin`.
- **Windows:** `VPXStudio-0.0.3-win-x64.zip` (Windows 10 or 11, 64-bit): unzip it anywhere and run `vpxstudio.exe`. Nothing is installed.

Everything is self-contained: .NET ships inside.

## What's New

- **Wheel view** — F11 or the Wheel view button puts your installed tables on a full-screen wheel, with a video of the chosen table playing in the center. You can use it with the keyboard, the mouse or a controller. Press F5 to download pictures and videos for your tables. A table without a video shows a large picture instead.
- **Controllers** — The Controls window shows the controllers you have connected by name. Click a part of the pinball machine in the picture, then press the controller button you want to use for it. Your keyboard controls keep working.
- **Table preferences** — Right-click a table and choose Preferences to change the machine's own settings, such as the volume, the number of balls or the price of a credit. Each setting is written out in plain words, and most have an explanation. This works for many machines, but not all of them yet.
- **Set up this table** — Some machines from the 1990s don't take coins until their factory settings have been loaded. One button now does that for you.
- **Ready to play check** — Tables with a missing ROM, no volume or another problem are marked "Needs a look", with a button that fixes the problem where that's possible.
- **A page for every table** — Click a table and it gets the whole window, with large pictures, facts about the game and the people who made it, tutorials, rule cards, and what the author wrote about the table.
- **Manuals** — With a ScreenScraper login, you can download and open the manual of many real machines.
- **Newer versions** — Tables with a newer version in the list are marked, and you can list all of them.
- **Favorites and matching** — Mark the tables you like best, and choose the game yourself when a table isn't recognized.
- **More to install** — Colors for the score display, sound sets and video packs can be installed from a table's page.
- **Corrected scripts on Linux** — When the community has a corrected script for a table that doesn't run outside Windows, one button puts it beside the table.
- **Firmware tips** — A table's page tells you what its machine needs from you, with the keys to press.

## What's Changed

- The VPForums login is gone. That site only lets a real browser in, so the Download button opens your browser right away.
- The choices above the grid are remembered the next time you start the app.
- VPX Studio is now licensed under the GPL, version 3 or later.

## Known Limits

- The Windows build is built, tested and started by automated checks, but nobody has used it by hand yet.
- Controller setup has only been tested with simulated controllers, and installing colors, sound sets and video packs only with made-up files. Please report anything that doesn't work.
- Close Visual Pinball before you change a machine's settings or your controls.
