VPX Studio is a companion app for Visual Pinball X 10.9: it finds tables, installs them where Visual Pinball
looks for them, and starts them.

Run it
  From the tarball: ./vpxstudio
  From the AppImage: make the file executable (chmod +x), then run it.

What it needs
  A 64-bit Linux desktop. .NET is inside. Two things are used when your desktop has them:
    secret-tool (libsecret)   so the logins you save are kept in the desktop keyring. Without it they last
                              until the app closes.
    gio or kioclient          so a table you remove goes to the trash and can be brought back.
  Recording your games needs ffmpeg, and pactl and parec (PulseAudio's tools) for the sound.

What it talks to
  The public table list and its pictures, the Open Pinball Database, the VPX Media Database, github.com for
  Visual Pinball's releases and corrected table scripts, and the sites you sign in to yourself.
  VPXSTUDIO_OFFLINE=1 starts it without the lists and the update check.

Options
  vpxstudio --version            print the version
  VPXSTUDIO_HOME=DIR vpxstudio   keep every setting and cached file under DIR

The works it is built from are listed in THIRD-PARTY-NOTICES.md.
https://github.com/codingncaffeine/VPX-Studio
