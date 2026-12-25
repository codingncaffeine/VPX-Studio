The first release of VPX Studio, a companion app for Visual Pinball X 10.9. It finds tables, puts each download where Visual Pinball looks for it, and starts the table for you.

## Downloads

- **Linux:** `VPXStudio-0.0.2-x86_64.AppImage` (one file for any current distro: make it executable and run it) or `VPXStudio-0.0.2-linux-x64.tar.gz` (unpack it anywhere and run `./vpxstudio`).
- **Windows:** `VPXStudio-0.0.2-win-x64.zip` (Windows 10 or 11, 64-bit): unzip it anywhere and run `vpxstudio.exe`. Nothing is installed.

Everything is self-contained: .NET ships inside. The Windows build is built, tested and started by automated checks, but nobody has played through it by hand yet, so please report anything that looks off.

## What's New

- **Browse and search** — Every table in the public table list, with a preview picture, the year and the maker, and filters for what you have installed.
- **Download and install** — Sign in to the community sites in Settings, and tables, ROMs and backglasses go straight into the right folder of your Visual Pinball install. When a site asks for a browser check, the download is handed to your browser and installed when it lands in your Downloads folder.
- **The right ROM** — Each table shows the exact ROM file name it asks for, and a ROM is saved under that name whatever the download was called. Every place a ROM can be had from is offered, including the maker's own site for newer machines.
- **Play** — Start a table from the app, and see when you last played it, for how long, and how many times.
- **Visual Pinball itself** — Install Visual Pinball X 10.9 from the app, and find out when a newer build is available.
- **Remove a table** — A table you no longer want goes to the trash, so you can still bring it back.
- **Your passwords** — Logins are kept in the desktop keyring on Linux and in the Credential Manager on Windows, never in a file.
