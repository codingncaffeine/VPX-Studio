#!/usr/bin/env bash
# Builds the Windows release artifact into packaging/out, from this Linux machine:
#   VPXStudio-<ver>-win-x64.zip   self-contained: unzip it anywhere and run vpxstudio.exe
# .NET ships inside. CI builds, tests and starts the app on Windows; this only packages. It cleans the bin/ and
# obj/ folders under src/ like build-release.sh: never run it while a build or a test run is using this tree.
set -euo pipefail
cd "$(dirname "$0")/.."
command -v x86_64-w64-mingw32-g++ > /dev/null || { echo "build-windows: needs the MinGW-w64 gcc" >&2; exit 2; }
command -v zip > /dev/null || { echo "build-windows: needs zip" >&2; exit 2; }

VER=$(grep -oPm1 '(?<=<VersionPrefix>)[^<]+' Directory.Build.props)
OUT=${VPXSTUDIO_OUT:-packaging/out}
PUB=$OUT/publish-win
JOBS=$(( $(nproc --all) / 4 )); [ "$JOBS" -ge 1 ] || JOBS=1
rm -rf "$PUB" && mkdir -p "$PUB"
for p in src/*/; do rm -rf "$p/bin" "$p/obj"; done

echo "── the plugin for Visual Pinball"
rm -rf plugin/out && plugin/build.sh windows

echo "── publish v$VER (self-contained win-x64, ReadyToRun)"
nice -n 10 dotnet publish src/VpxStudio.App/VpxStudio.App.csproj -c Release -r win-x64 --self-contained true \
    -p:VersionPrefix="$VER" -p:PublishReadyToRun=true -o "$PUB" -m:"$JOBS" -v q --nologo

[ -f "$PUB/vpxstudio.exe" ] || { echo "!! vpxstudio.exe is missing from the publish output" >&2; exit 3; }
if ! grep -qa CompiledAvaloniaXaml "$PUB/vpxstudio.dll"; then
    echo "!! vpxstudio.dll carries no compiled XAML: refusing to package." >&2
    exit 3
fi

[ -f "$PUB/vpx-plugin/plugin-vpxstudio-live64.dll" ] && [ -f "$PUB/vpx-plugin/plugin.cfg" ] && [ -f "$PUB/vpx-plugin/vpxstudio-record.exe" ] || { echo "!! the plugin for Visual Pinball is missing from the publish output" >&2; exit 3; }

cp packaging/README-windows.txt "$PUB/README.txt"
cp LICENSE "$PUB/LICENSE"
cp THIRD-PARTY-NOTICES.md "$PUB/THIRD-PARTY-NOTICES.md"
packaging/collect-licenses.sh "$PUB" win-x64

echo "── zip"
ZIP="$PWD/$OUT/VPXStudio-$VER-win-x64.zip"
rm -f "$ZIP"
(cd "$PUB" && zip -qr "$ZIP" .)
# Every file the publish made is in the zip: the zip is the whole folder, never a list of names.
expected=$(find "$PUB" -type f | wc -l)
actual=$(unzip -Z1 "$ZIP" | grep -vc '/$')
[ "$expected" -eq "$actual" ] || { echo "!! the zip has $actual files, the publish $expected" >&2; exit 3; }
echo "── $OUT/VPXStudio-$VER-win-x64.zip ($(du -h "$ZIP" | cut -f1)), $actual files"
