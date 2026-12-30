![VPX Studio](assets/banner.jpeg)

# VPX Studio

VPX Studio is one place to manage your Visual Pinball X tables. It is a desktop app for Visual Pinball X 10.9 that lets you browse the community's table list with a picture of every table, download tables and ROMs from the sites they are shared on, and play the tables you have.

The app is in early development. It runs on Linux and Windows. The Windows build has had little testing so far.

> **Legal notice:** VPX Studio does not include or host any tables, ROM images, table artwork, manuals, or other copyrighted game files. Anything you download with it comes from independent websites, and each site's own rules apply. You are solely responsible for making sure you have the legal right to download and use those files. Game names and trademarks belong to their respective owners, and VPX Studio is not affiliated with or endorsed by them, the makers of Visual Pinball, or the sites it works with.

## What it does

### Browse and search

Every Visual Pinball X table in the Virtual Pinball Spreadsheet is shown as a card with its preview picture. Type a name, a manufacturer, a year or an author to narrow the grid. The row of choices above the grid narrows it further, to installed or not installed tables, to one maker, to one table author, to original tables or real machines, or to a decade, and orders it by name, year, maker, table author, when you last played, or how recently a table was updated. An author who goes by slightly different spellings, such as with and without a 1 at the end, is treated as one person.

Click a table, or right-click it and choose View table, and it gets the whole window: a large picture, a row of the other pictures the list has of it and its backglasses, and beside them your own copy, its versions, its backglasses and the ROMs it needs, each with a link to the page it is shared on. When your copy is missing its ROM, there's a Download ROM button right beside Preferences, and it changes to "ROM installed" once you have it. If your copy has a video, it plays in place of the first picture. Click the picture to see it as large as the window allows, or click an author's name to see everything they made. The left and right arrow keys take you to the previous and next table in the grid. Escape or the back button on your mouse takes you back to the grid, at the table you were looking at.

The page also tells you about the game itself: who made it and when, its theme, how it keeps score, and the people who worked on its design, art, music and software, along with links to tutorials, rule sheets and instruction cards. For a table you have, it shows what the author wrote into the file, such as the rules and the date it was last changed. If you add your ScreenScraper login in Settings, the Manual button downloads the real machine's manual and opens it. The manual is kept in the table's `medias` folder, so it is only downloaded once.

### Your tables

Mark the tables you like best as favorites, and list them with the Show menu. The mark is kept in the information file beside the table, where other front ends can read it too.

When the table list has a newer version of a table you have, its card says so, and the Show menu lists all of them. VPX Studio notes the version of each table it installs. For your other tables it goes by the author and version in the file name, and says nothing when those leave it unsure.

If VPX Studio can't tell which game a table is, a link at the top of the grid lets you choose it from the list. You can also correct a wrong match from the table's page.

### Download and install

Most tables and ROMs are shared on member sites. Add your own logins for VPUniverse and Pinball Nirvana in Settings, and the Download button next to a table or a ROM signs in, fetches the file and installs it.

Some sites only let a real browser in. For those, the Download button opens the file's page in your browser instead, and a strip at the bottom of the window waits for the file to land in your Downloads folder and offers to install it. VPForums works this way. The wait is remembered, so closing VPX Studio in between loses nothing: the offer is there when you open it again. The folder is the one your system has set as Downloads, and Settings lets you name another if your browser saves elsewhere.

VPX Studio also recognizes tables, ROMs and backglasses in your Downloads folder that it was not waiting for, and offers to install those too. Once a download is installed it is moved to the trash, so downloads do not pile up, and one that is installed already is offered for clearing away. Nothing is installed or removed without a press of a button, and a setting keeps downloads where they are if you prefer.

Backglasses download the same way. Visual Pinball 10.9 draws a backglass itself when its file sits beside the table under the table's name, so VPX Studio names it that way and keeps the one it replaces.

Colors for the score display, replacement sound sets and video packs are listed on a table's page as well, and are installed into the folders where Visual Pinball expects them. They need the table to be installed first, because they go by the ROM your table uses. If you don't like a sound set or the display colors, you can turn them off on the table's page and turn them on again later.

Files are placed where Visual Pinball 10.9 looks for them, whatever folders the download's author used. A table gets a folder of its own under your Tables folder, its ROM goes into that folder's `pinmame/roms`, and music, backglasses and the rest go to their own places beside it. Settings and scores you already have in the folder are left alone, and old copies of the scripts that Visual Pinball ships itself are left out.

Downloading from the member sites is new and has had little testing against the real sites, so expect rough edges. When a download does not work, the link beside it still opens the page in your browser.

### Play

The grid marks the tables you already have, and the My tables switch shows only those. Point VPX Studio at your Visual Pinball program in Settings, and the launch button starts a table.

Each of your tables shows when it was last played, for how long in all, and how many times. Visual Pinball keeps those counts itself in a small information file beside the table, so plays you start outside VPX Studio count too. VPX Studio makes that file for the tables it installs and the ones you play from it.

When you close a table, VPX Studio shows the score of the game you just played, how it compares to your best score on that table, and what the machine counted along the way, such as multiballs or ramps. It reads this from the memory file the emulator saves and never changes that file. Most machines from the late 1980s on work, along with many older ones. Your five best scores are listed on the table's page, and the wheel view shows the best one. A score only goes on that list if you play the game to the end. The list contains only your own games, so the first game you finish is your first high score, even on a machine that comes with high scores from the factory or doesn't keep a list at all. Achievements only count when a machine uses its factory rules. If you give yourself more balls or make the game easier, VPX Studio tells you that achievements are off and leaves the score off your list, as long as it can read that machine's settings. Changing the volume or turning on free play is fine. Some older machines don't save their scores, so VPX Studio can only read those during the game, using the plugin described below. Tables without a ROM have no scores to read. Your scores stay on your computer.

Playing also unlocks achievements. Every table has a few of its own, such as scoring enough for the machine's own high score list or beating every score on it. Some machines also have goals written just for them, such as starting a certain multiball or reaching the final mode, and older machines that don't keep a high score list have two scores to reach instead. You have to reach each of these goals within a single one-player game. Other achievements are about your whole collection, such as playing tables from four different decades. When you unlock one, its badge appears in a corner of the screen while you're still playing, along with a short sound. Some machines don't report what you did on the earlier balls until the last ball starts, so a badge can show up a little late. You can choose the corner on the Achievements tab of the settings. To do that, VPX Studio adds a small plugin to Visual Pinball. It asks you first, the plugin only reads the machine's memory and measures how loud its sound is, and you can turn it off again in the settings, where you can also change how loud the sound is or mute it. The same plugin lets VPX Studio tell you when you're close to beating a score, either one on the machine's high score list or your own best. It comes up when you're halfway there, again at three quarters of the way and once more when you've almost got it, and a bar shows how far you have to go and fills up as you play. Without the plugin, you'll see what you unlocked after you close the table. Tables whose scores can't be read count as played once they have been open for a minute.

The Achievements tab on a table's page shows how far along you are with each of that table's achievements and when you unlocked the ones you have. It also lists the scores to beat on the machine's own high score list, along with up to 50 of your own best scores.

The Achievements button at the top opens a page with the achievements of all your tables, so you can see which ones you're close to finishing.

While you play a table from VPX Studio, the emulator also records which switches the ball hits and when. It can play such a recording back to the same score. The recording of your best game on each table is kept on your computer. It's only sent if you turn on sending your scores and the server asks for it, which it does for the best scores on a table.

A table you no longer want can be removed from the same place. VPX Studio tells you exactly what goes with it, asks first, and moves it to the trash, so it can still be brought back.

### Updates

VPX Studio looks for a new version of itself when it starts and tells you at the bottom of the window. The AppImage, the Windows version, the unpacked Linux version and the .deb update and restart themselves when you press the button. Every download is compared with the checksum on the release page before anything is replaced. If you installed VPX Studio from the AUR, your package manager updates it. You can turn the check off in Settings, on the VPX Studio tab.

### Your online profile

You can sign in with Discord or GitHub to set up a profile and compare scores with your friends. You choose three initials, a picture from a set that comes with the app and, if you like, a city, state or country from a list. Signing in is optional, and everything else works without it.

The sign-in happens in your own browser, so VPX Studio never sees your password. The server keeps your initials, your picture, your place if you chose one, a friend code, and a scrambled version of your Discord or GitHub account number to recognize you by. It doesn't keep your name or your email address. You can delete the online account, and everything the server has about you, from the same window.

Your scores and achievements stay on your computer until you turn on "Send my scores and achievements" in your profile, which lists everything that is sent. The [privacy page](PRIVACY.md) has the details. Once it's on, a game counts online if you play it alone, by the machine's factory rules, on a table whose release VPX Studio can recognize. If the server can't be reached when a game ends, the result is sent later. If you start a game without a connection, the achievements you earn in it still count online, but its score stays on your computer.

The Friends tab, next to your achievements, shows your friend code. Enter a friend's code there, and every table you both play appears with both of your scores and how far apart they are. To see your scores, your friend needs to add your code, too.

The Leaderboard tab on a table's page shows the 50 best scores for that release of the table, for all time, this month or this week. You can narrow it to your friends, your country or your state. While you play, the banner that tells you when you're closing in on a score also covers your friends' scores and the top places on the leaderboard, as long as you're sending your own scores.

### Record your games

VPX Studio can record what you play. Open the Recording tab in Settings and choose a key. While you play a table you started from VPX Studio, press that key to start recording and press it again to stop. The recording is saved as an MP4 file named after the table, in a folder you can change on the same tab.

Only the table's picture and Visual Pinball's own sound are recorded, so notifications, other programs and achievement badges don't show up in the video. If your screen shows the game in HDR, the video is converted to normal colors so that it looks right everywhere.

On Windows, there is nothing else to install, and your graphics card does most of the work if it can. Windows 10 draws a yellow border around the game while it's being recorded, but the border isn't in the video. Recording the sound needs version 2004 of Windows 10 or anything newer.

On Linux, recording needs `ffmpeg`, plus `pactl` and `parec` for the sound, which most distributions ship in a package called `pulseaudio-utils` or `libpulse`. Visual Pinball has to draw with Vulkan, which it normally does on Linux. If you have an NVIDIA card, it does most of the work. Otherwise, the processor does.

### Wheel view

The Wheel view button, or F11, puts your tables on a wheel that fills the whole screen, with a video of the chosen table playing in the center of the screen and its backglass beside it. A table without a video shows a large picture instead. It is meant for a TV, a cabinet or a controller. Turn the wheel with the arrow keys, the Shift keys, a mouse wheel, or a controller's D-pad, stick or triggers, and press Enter or the A button to play. When you close Visual Pinball, you are back at the wheel. On a screen that stands upright, the backglass sits above the playfield.

The pictures and videos arrive by themselves. When VPX Studio starts, and whenever you add a table, it downloads the wheel, the playfield, the backglass and a short video for each table that doesn't have them, where there is one. They go into a `medias` folder beside the table, under the names other front ends use, so the ones you already have are used and never replaced. They take up between 5 and 20 MB for each table, and you can turn the downloads off in Settings, under Visual Pinball. The videos play without sound, using the video libraries that come with Visual Pinball 10.9. Most of the pictures and all of the videos come from the VPX Media Database. If you add your ScreenScraper login in Settings, VPX Studio also looks there for the pictures that are missing, with as many downloads at once as your account allows.

### Ready to play?

VPX Studio looks over every table you have and tells you when something would spoil a game: a ROM that is missing or has the wrong name, a machine that has never been set up, a credit that takes several coins, a volume that is turned all the way down, or an emulator you don't have. Those tables are marked "Needs a look" in the grid, and you can list them with the Show menu. Where VPX Studio can fix the problem, there is a button for it on the table's page.

When a table asks for a ROM by the wrong name, the fix is a corrected script beside the table. The table's own file is never changed.

Some table scripts only run on Windows. The community keeps a list of corrected ones, and on Linux VPX Studio checks your tables against it. When there is a correction for the exact script your table has, one button puts it beside the table.

A table you have never played gets a first run of its machine in the background, without a window or sound. That leaves the machine's memory beside the table, so its settings and its volume can be shown right away, and a machine that doesn't start is pointed out before you try to play it. For tables on VPMU, VPX Studio also asks VPMU itself whether it can run the game file.

The Maintenance button looks after all your tables at once. When several tables need something that takes one press each, such as a machine to set up or a sound to turn up, it says how many, lists what it will do on which table, and then does it all.

Its Backglasses page lists the tables that have no backglass file and fetches them from the member sites, one after another. The site that has most of them hands out only a few files a day, so you choose how many backglasses are fetched in a day, and the queue goes on by itself on the following days.

The Leftovers page finds big files in your table folders that Visual Pinball doesn't read, such as an archive left beside a table or a card image a game file was made from, and moves the ones you leave checked to the trash. The Backups page keeps one archive of every table's scores and settings, which is what you can't download again, and puts a backup back after first keeping how things are now.

The Even volume page makes your tables alike in loudness. How loud a machine is gets measured while you play its table, from the music, speech and effects of your own games, so a table shows up there after you've played it for a while. The page lists the tables that are clearly louder or softer than most of yours, and one button sets the machine's volume on each of them to match. A table is never set so high that its loudest moments would be cut off, and you can change any of them again in the table's Preferences.

### Controllers

The Controls button at the top shows the controllers you have connected by name, next to a picture of a pinball machine. Click a part of the machine, such as a flipper button, the plunger or the coin slot, and press the button on your controller that should work it. Your keyboard keeps working beside it. A gamepad can also be set up in one step, with the triggers as flippers, the right stick as the plunger and the left stick for nudging. The part lights up when you press its button, so you can see that it works before you play.

The buttons are saved in Visual Pinball's own settings, so they also work when you start it without VPX Studio. A copy of the old settings is kept.

### The right ROM

A table only starts with the ROM its script asks for, and a game often has several. VPX Studio reads that name out of each table file you have. It shows the exact file name, such as `comet_l4.zip`, beside the table, says whether that file is in the table's folder, and marks that ROM in the list so you download the right one. A file you downloaded under another name can be renamed to it. A table whose script runs the game itself, with no emulator, is said to need no ROM.

The table list has no download for some ROMs. Those are named all the same: Visual Pinball ships the emulator's own list of every ROM it knows, and VPX Studio uses it to show a machine's ROM file names, and what version each one is, even when there is nothing to link to.

A ROM is the same file wherever it is offered, so every place that has it is shown on the one row. Besides the links in the table list, VPX Studio knows the pages of about 2,500 ROMs on Pinball Nirvana and VPUniverse. Download tries Pinball Nirvana first, which saves your daily VPUniverse downloads for tables. If a site doesn't hand the file over, because its daily limit is reached for example, the next one is tried, and VPForums is opened in your browser as the last resort. You can also pick a place yourself, or open a site's search in your browser and let VPX Studio install the file when it lands.

Stern publishes the game code of its newer machines on its own site, and every ROM of such a machine has a link there, after the community sites. The emulator finds a ROM by the name of its archive, and a maker's download is named the maker's way, so VPX Studio saves it under the name the table asks for when it installs it.

### Table firmware tips

A real machine's own software has habits that carry over to its tables. Some machines won't take a coin until their memory has been set up once, some start out almost silent until you turn the volume up with their service buttons, and some cut the power to the flippers while the coin door is open. Under a game's designers, VPX Studio lists what that game's machine needs, with the keys to press and the steps in order.

The tips go by the machine's electronics. For a table you have, VPX Studio reads which kind that is from the table itself. For one you don't have yet, it goes by the maker and the year, and it shows nothing when those leave it unsure. The keys named are Visual Pinball's own, so they differ if you have changed them.

### Setting up a new table

Some machines from the 1990s don't take coins until someone has opened their menu and loaded the factory settings. A table that still needs this says so, and one button does it for you in about 40 seconds. VPX Studio works on a copy of the machine's memory, using the emulator that comes with your Visual Pinball, and only puts the result beside the table once it has checked that coins buy credits.

A few machines from the late 1980s have no such menu and keep their coin settings in memory that was filled in at the factory. For those, the same button writes one coin per credit into the table's memory, after the machine has run with it on a copy.

When you install a ROM for a machine that needs any of this, VPX Studio does the setup right away.

### Table preferences

A machine keeps its own settings in its memory: how loud it is, how many balls a game has, what a credit costs, whether it's on free play. On a real one you change them through the coin door, and a table works the same way. Press Preferences on a table you have, or right-click it and choose Preferences, and they open in a window instead, with every setting spelled out in plain words, an explanation beside it, and the maker's own setting one press away. Tabs group the settings by what they're about, and the search finds them by what they do.

The first page of that window is the table's volume: one slider for the machine's own sound, which goes up to twice as loud as the emulator plays it, and one for the playfield's sounds. Each table can have its own, which matters most for older machines, because they had a volume knob inside and no setting for it. Every table has this page, even one that doesn't run a machine.

The emulator plays some older machines far below what it could, as little as a fifth, and Visual Pinball's own volume can't make up for that. For those the slider goes further, up to five times as loud, by raising the emulator's own levels first. A table with such a machine is marked "Needs a look" until you press "Turn it up" once, and when you install the ROM of one, VPX Studio turns it up right away. The volume is saved by itself, in the settings file Visual Pinball keeps beside the table.

Many tables show the score twice, because Visual Pinball has a score panel of its own and the table draws a display too. If yours does, the "Score display" page lets you choose which of the two that table shows, or both. The panel is turned off in the settings file beside the table. The table's own display is hidden while you play, through the small plugin that VPX Studio adds to Visual Pinball, so that choice only works when you start the table from VPX Studio. The table's file isn't changed.

Saving changes the memory file that sits beside the table, in the way the machine itself would, so the machine accepts it. The file as it was is copied first. Close Visual Pinball before you save, because a machine writes its settings when it's turned off.

Where a machine keeps each setting comes from the [Pinball Memory Maps](https://github.com/tomlogic/pinball-memory-maps) that Visual Pinball ships with, from the table's own script for machines that use switches on the circuit board, and from the ROM beside the table for machines whose ROMs hold their own menu. Not every machine has been mapped yet. For one that hasn't, the window says so, and its settings can still be changed from the machine's own menu while you play.

### Keep Visual Pinball up to date

VPX Studio can download Visual Pinball X for you the first time it starts, or use the one you already have. It checks Visual Pinball's release page for newer builds, tells you at the bottom of the window when there is one, and updates your install from Settings. An update replaces the program's own files, keeps the previous version in a folder beside them, and never touches your tables.

### Newer machines

Some tables of machines from about 2016 on need VPMU, a free emulator that Visual Pinball doesn't come with. When a table needs it, its page has a button that downloads VPMU and adds it to Visual Pinball, next to the built-in emulator. Settings shows which version you have, updates it and can remove it again.

These tables also need a game file, which VPMU makes from the machine's SD card image. You download the image from the maker, and VPX Studio does the rest: it offers to make the game file when the image lands in your Downloads folder, or you choose the image yourself. An image that is already in the table's folder under the game file's name is recognized too. If you have the maker's update for a USB stick instead, VPX Studio tells you, because a game file can't be made from that.

Each table is made for one model and one version of the game code, such as Pro or Premium/LE. The table's page says which one to get, and an image for another model is turned down with both named.

A new machine of this kind opens its own setup screen the first time it runs and starts no game until that has been saved. VPX Studio saves it for you when it makes the game file, and "Set up this table" does the same for a table that still needs it. It takes about a minute.

VPMU's Linux version needs version 2.38 or later of the GNU C library, which Debian 13 and Ubuntu 24.04 have.

## Your logins

Member names are kept in the app's settings file. On Linux, passwords are stored in your desktop keyring through libsecret's `secret-tool`. On Windows, they are stored in the Credential Manager. Passwords are never saved in a file.

A ScreenScraper login is optional and is only used to get pictures and manuals.

## Download

Downloads are on the [releases page](https://github.com/codingncaffeine/VPX-Studio/releases). .NET ships inside each of them, so there is nothing else to install.

- On Linux, take the AppImage, make it executable and run it. There is also a tarball that you can unpack anywhere; run `./vpxstudio` inside it.
- On Debian and Ubuntu, there is also a `.deb`. Install it with `sudo apt install ./vpx-studio_<version>_amd64.deb`.
- On Arch Linux, install [`vpx-studio-bin`](https://aur.archlinux.org/packages/vpx-studio-bin) from the AUR.
- On Windows, unzip the zip anywhere and run `vpxstudio.exe`.

## Building

You need the .NET 11 SDK. On Linux, `tools/dev-build.sh` also needs `gcc` and the Vulkan headers, which are in `libvulkan-dev` on Debian and Ubuntu and in `vulkan-headers` on Arch and Fedora.

```
dotnet build VpxStudio.slnx -c Release
dotnet test VpxStudio.slnx -c Release
tools/dev-build.sh && bin/vpxstudio-dev/vpxstudio
```

ScreenScraper only answers programs that have a developer login of their own, and that login is not in this repository. Without one, everything else works and the ScreenScraper login is left out of Settings. If you have your own, put it in `src/VpxStudio.Core/Media/ScreenScraperKey.Local.cs`, which git ignores:

```csharp
namespace VpxStudio.Core.Media;

internal static partial class ScreenScraperKey
{
    static partial void Fill(ref string id, ref string password) => (id, password) = ("your id", "your password");
}
```

The scripts in `packaging/` build the release downloads and check them. `packaging/release.sh` runs all of them and publishes a release.

## Thanks

VPX Studio relies on work that the community shares openly:

- The [Virtual Pinball Spreadsheet](https://virtualpinballspreadsheet.github.io/) for the table list and the preview pictures.
- The [VPX Media Database](https://github.com/superhac/vpinmediadb) and [ScreenScraper](https://www.screenscraper.fr/) for the pictures and videos in the wheel view, and ScreenScraper for the manuals.
- The [Open Pinball Database](https://opdb.org/) for the facts about real machines.
- The [Internet Pinball Database](https://www.ipdb.org/) for its pages about real machines, which the app links to.
- The [VPX standalone scripts](https://github.com/jsm174/vpx-standalone-scripts) for the corrected table scripts.
- [Visual Pinball](https://github.com/vpinball/vpinball), which plays the tables.
- [VPMU](https://github.com/VPMUnleashed/vpmu), which runs the newer machines.

Thank you as well to the sites that host the files you can get through the app, and to everyone who makes and shares them:

- [VPUniverse](https://vpuniverse.com/), [VPForums](https://www.vpforums.org/) and [Pinball Nirvana](https://pinballnirvana.com/) for tables, backglasses, ROMs and much more. Nearly everything in the table list is hosted on one of these three.
- [FSS-Pinball](https://fss-pinball.com/) and [Orbital Pinball](https://orbitalpin.com/) for more tables.
- The [PinSound community](https://www.pinsound-community.org/) for sound sets.
- [montetoncab.fr](https://montetoncab.fr/) for score display colors.
- [Tecnopinball](https://www.tecnopinball.org/) for ROMs.
- [Stern Pinball](https://sternpinball.com/) for publishing the game code of its newer machines.

If you enjoy a table, consider thanking its author on the site it came from.

## License

VPX Studio is free software under the [GNU General Public License](LICENSE), version 3 or later. The works it includes are listed in [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
