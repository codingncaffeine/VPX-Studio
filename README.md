![VPX Studio](assets/banner.jpeg)

# VPX Studio

VPX Studio is one place to manage your Visual Pinball X tables. It is a desktop app for Visual Pinball X 10.9 that lets you browse the community's table list with a picture of every table, download tables and ROMs from the sites they are shared on, and play the tables you have.

The app is in early development. It runs on Linux today, and a Windows version is planned.

## What it does

### Browse and search

Every Visual Pinball X table in the Virtual Pinball Spreadsheet is shown as a card with its preview picture. Type a name, a manufacturer, a year or an author to narrow the grid. Picking a table shows a larger picture, its versions, its backglasses and the ROMs it needs, each with a link to the page it is shared on.

### Download and install

Most tables and ROMs are shared on member sites. Add your own logins for VPUniverse, VPForums and Pinball Nirvana in Settings, and the Download button next to a table or a ROM signs in, fetches the file and installs it. A table goes into a folder of its own under your Tables folder, and a ROM goes into that folder's `pinmame/roms`. Settings and scores you already have in the folder are left alone.

Downloading from the member sites is new and has had little testing against the real sites, so expect rough edges. When a download does not work, the link beside it still opens the page in your browser.

### Play

The grid marks the tables you already have, and the My tables switch shows only those. Point VPX Studio at your Visual Pinball program in Settings, and the launch button starts a table.

## What it does not do

VPX Studio does not host or include any tables, ROMs or artwork. Everything is downloaded from the sites that share it, with your own account, and each site's rules apply.

## Your logins

Member names are kept in the app's settings file. On Linux, passwords are stored in your desktop keyring through libsecret's `secret-tool`. The Windows version will use the Credential Manager. Passwords are never saved in a file.

## Building

You need the .NET 11 SDK.

```
dotnet build VpxStudio.slnx -c Release
dotnet test VpxStudio.slnx -c Release
tools/dev-build.sh && bin/vpxstudio-dev/vpxstudio
```

## Thanks

VPX Studio relies on work that the community shares openly:

- The [Virtual Pinball Spreadsheet](https://virtualpinballspreadsheet.github.io/) for the table list and the preview pictures.
- [Visual Pinball](https://github.com/vpinball/vpinball), which plays the tables.
