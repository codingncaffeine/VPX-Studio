This version is about the newer machines, the ones that run from an SD card. VPX Studio now adds the emulator they need, makes their game file, and gets them past their first start.

## Downloads

- **Linux:** `VPXStudio-0.0.5-x86_64.AppImage` (one file for any current distro: make it executable and run it) or `VPXStudio-0.0.5-linux-x64.tar.gz` (unpack it anywhere and run `./vpxstudio`).
- **Debian and Ubuntu:** `vpx-studio_0.0.5_amd64.deb`, for example with `sudo apt install ./vpx-studio_0.0.5_amd64.deb`. It works on Debian 12, Ubuntu 22.04 and anything newer.
- **Arch Linux:** the [`vpx-studio-bin`](https://aur.archlinux.org/packages/vpx-studio-bin) package from the AUR, for example with `yay -S vpx-studio-bin`.
- **Windows:** `VPXStudio-0.0.5-win-x64.zip` (Windows 10 or 11, 64-bit): unzip it anywhere and run `vpxstudio.exe`. Nothing is installed.

Everything is self-contained: .NET ships inside.

## What's New

- **Newer machines with VPMU** — Some tables of machines from the last few years need VPMU, a free emulator that Visual Pinball doesn't come with. A table's page can now download it and add it to Visual Pinball with one button, and Settings can update or remove it.
- **Game files from an SD card image** — These tables need a game file that is made from the maker's SD card image. VPX Studio makes it for you from an image you choose, from one that lands in your Downloads folder, or from one that is already in the table's folder under the game file's name.
- **Which model to get** — A table's page now says which model and version of the game code it needs, such as Pro or Premium/LE. An image for another model or version is turned down right away, with both named.
- **The first start, done for you** — A new machine of this kind opens its own setup screen and starts no game until that has been saved. VPX Studio now saves it when it makes the game file, and "Set up this table" does the same for a table that still needs it.
- **More machines that take no coins** — Thirteen machines from the late 1980s never give a credit until their coin settings have been filled in. "Set up this table" now does that for them.
- **Setup along with the ROM** — When you install a ROM for a machine that needs a first setup, VPX Studio does the setup right away.

## What's Fixed

- A table whose game file was really an SD card image under the game file's name was shown as ready to play, and then didn't start.
- The link for the game code of the newer machines opened the maker's page of USB updates, which can't be used for these tables. It now opens the page of SD card images.
- The list of ROMs showed only a file name for these machines. It now says which model and version the file stands for.

## Known Limits

- The first setup of the newer machines has been tried on one machine so far. The others use the same steps. If the button isn't offered for a table, or says that the machine didn't save its setup, the steps to do it by hand are in the table's firmware tips.
- The coin settings for the machines from the late 1980s have been tried on one of the thirteen.
- A game file can only be made from the full SD card image, not from the maker's update for a USB stick.
- VPMU's Linux version needs version 2.38 or later of the GNU C library, which Debian 13 and Ubuntu 24.04 have.
- The Windows build is built, tested and started by automated checks, but nobody has used it by hand yet. The new setup for the newer machines has not been tried on Windows at all.
