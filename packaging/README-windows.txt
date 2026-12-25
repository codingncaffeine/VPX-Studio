VPX Studio is a companion app for Visual Pinball X 10.9: it finds tables, installs them where Visual Pinball
looks for them, and starts them.

Run it
  Unzip the folder anywhere you like and run vpxstudio.exe. Nothing is installed; delete the folder to remove
  it (settings live in %APPDATA%\VPX Studio, cached files in %LOCALAPPDATA%\VPX Studio).

What it needs
  Windows 10 or 11, 64-bit. .NET is inside the folder. The logins you save are kept in the Windows Credential
  Manager, where you can see and remove them yourself. A table you remove goes to the Recycle Bin.

What it talks to
  The public table list and its pictures, the Open Pinball Database, the VPX Media Database, github.com for
  Visual Pinball's releases and corrected table scripts, and the sites you sign in to yourself.
  Set VPXSTUDIO_OFFLINE=1 to start it without the lists and the update check.

Options
  set VPXSTUDIO_HOME=DIR         keep every setting and cached file under DIR

The works it is built from are listed in THIRD-PARTY-NOTICES.md.
https://github.com/codingncaffeine/VPX-Studio
