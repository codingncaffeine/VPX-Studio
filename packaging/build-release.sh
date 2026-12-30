#!/usr/bin/env bash
# Builds the Linux release artifacts into packaging/out:
#   VPXStudio-<ver>-linux-x64.tar.gz   self-contained: unpack it anywhere and run VPXStudio-<ver>/vpxstudio
#   vpx-studio_<ver>_amd64.deb         for Debian and Ubuntu: /usr/lib/vpx-studio, with vpxstudio in /usr/bin
# The version is VersionPrefix in Directory.Build.props. .NET ships inside, so nothing .NET is needed to run it.
# Check both with packaging/smoke-test.sh, and the .deb with packaging/deb-install-test.sh, before they are released. It cleans the bin/ and obj/ folders under
# src/: never run it while a build or a test run is using this tree.
set -euo pipefail
cd "$(dirname "$0")/.."

VER=$(grep -oPm1 '(?<=<VersionPrefix>)[^<]+' Directory.Build.props)
OUT=${VPXSTUDIO_OUT:-packaging/out}
PUB=$OUT/publish
ID=io.github.codingncaffeine.VPXStudio
# A quarter of the cores at low priority, so a build never takes the machine over.
JOBS=$(( $(nproc --all) / 4 )); [ "$JOBS" -ge 1 ] || JOBS=1

rm -rf "$OUT" && mkdir -p "$PUB"
# Stale obj/ output can publish XAML that was never compiled: every release starts from clean trees.
for p in src/*/; do rm -rf "$p/bin" "$p/obj"; done

echo "── the plugin for Visual Pinball"
rm -rf plugin/out && plugin/build.sh linux

echo "── publish v$VER (self-contained linux-x64, ReadyToRun)"
nice -n 10 dotnet publish src/VpxStudio.App/VpxStudio.App.csproj -c Release -r linux-x64 --self-contained true \
    -p:VersionPrefix="$VER" -p:PublishReadyToRun=true -o "$PUB" -m:"$JOBS" -v q --nologo

# The views must be compiled into the app; a publish that fell back to loading XAML at run time is not shipped.
if ! grep -qa CompiledAvaloniaXaml "$PUB/vpxstudio.dll"; then
    echo "!! vpxstudio.dll carries no compiled XAML: refusing to package." >&2
    exit 3
fi

[ -f "$PUB/vpx-plugin/plugin-vpxstudio-live.so" ] && [ -f "$PUB/vpx-plugin/plugin.cfg" ] && [ -f "$PUB/vpx-plugin/vpxstudio-record.so" ] && [ -f "$PUB/vpx-plugin/vpxstudio-record.json" ] || { echo "!! the plugin for Visual Pinball is missing from the publish output" >&2; exit 3; }

cp packaging/README.txt "$PUB/README.txt"
cp LICENSE "$PUB/LICENSE"
cp THIRD-PARTY-NOTICES.md "$PUB/THIRD-PARTY-NOTICES.md"
packaging/collect-licenses.sh "$PUB" linux-x64
mkdir -p "$PUB/share"
cp "packaging/$ID.desktop" "$PUB/share/"
for size in 16 24 32 48 64 128 256; do cp "packaging/icons/vpxstudio-$size.png" "$PUB/share/"; done

echo "── tarball"
# The whole publish output, never a list of names, under one folder so that unpacking it litters nothing.
tar -C "$PUB" --transform "s|^\.|VPXStudio-$VER|" -czf "$OUT/VPXStudio-$VER-linux-x64.tar.gz" .
expected=$(find "$PUB" -type f | wc -l)
actual=$(tar -tzf "$OUT/VPXStudio-$VER-linux-x64.tar.gz" | grep -vc '/$')
[ "$expected" -eq "$actual" ] || { echo "!! the tarball has $actual files, the publish $expected" >&2; exit 3; }

echo "── deb"
DEB=$OUT/debroot
LIB=$DEB/usr/lib/vpx-studio
rm -rf "$DEB"
mkdir -p "$DEB/DEBIAN" "$LIB" "$DEB/usr/bin" "$DEB/usr/share/applications" "$DEB/usr/share/doc/vpx-studio"
# The whole publish output here too.
cp -a "$PUB/." "$LIB/"
rm -rf "$LIB/share"
cp packaging/README.txt "$DEB/usr/share/doc/vpx-studio/README.txt"
cp LICENSE "$DEB/usr/share/doc/vpx-studio/copyright"
printf '#!/bin/sh\nexec /usr/lib/vpx-studio/vpxstudio "$@"\n' > "$DEB/usr/bin/vpxstudio"
for size in 16 24 32 48 64 128 256; do
    install -Dm644 "packaging/icons/vpxstudio-$size.png" "$DEB/usr/share/icons/hicolor/${size}x${size}/apps/$ID.png"
done
cp "packaging/$ID.desktop" "$DEB/usr/share/applications/"
chmod -R u=rwX,go=rX "$DEB"
chmod 755 "$DEB/usr/bin/vpxstudio"
# The plugin for Visual Pinball needs glibc 2.34. secret-tool keeps the logins, and gio moves files to the trash.
cat > "$DEB/DEBIAN/control" <<CTRL
Package: vpx-studio
Version: $VER
Section: games
Priority: optional
Architecture: amd64
Installed-Size: $(du -sk "$DEB/usr" | cut -f1)
Depends: libc6 (>= 2.34), libgcc-s1, libstdc++6, libssl3 | libssl3t64, libicu78 | libicu76 | libicu74 | libicu72 | libicu70, libfontconfig1, libfreetype6, libx11-6, libxi6, libxcursor1, libxext6, libxrandr2, libxrender1, libice6, libsm6, libegl1, libgl1, zlib1g
Recommends: libsecret-tools, libglib2.0-bin, ffmpeg, pulseaudio-utils
Maintainer: codingncaffeine <codingncaffeine@users.noreply.github.com>
Homepage: https://github.com/codingncaffeine/VPX-Studio
Description: Browse, install and play tables for Visual Pinball X
 VPX Studio shows the community's list of Visual Pinball X tables with a picture
 of each one, downloads tables and ROMs from the sites they are shared on, and
 plays the tables you have. It also keeps your scores and achievements.
CTRL
dpkg-deb --build --root-owner-group "$DEB" "$OUT/vpx-studio_${VER}_amd64.deb" > /dev/null
rm -rf "$DEB"
ls -sh1 "$OUT/VPXStudio-$VER-linux-x64.tar.gz" "$OUT/vpx-studio_${VER}_amd64.deb"
