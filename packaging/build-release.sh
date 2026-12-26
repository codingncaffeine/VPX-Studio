#!/usr/bin/env bash
# Builds the Linux release artifact into packaging/out:
#   VPXStudio-<ver>-linux-x64.tar.gz   self-contained: unpack it anywhere and run VPXStudio-<ver>/vpxstudio
# The version is VersionPrefix in Directory.Build.props. .NET ships inside, so nothing .NET is needed to run it.
# Check the result with packaging/smoke-test.sh before it is released. It cleans the bin/ and obj/ folders under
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

[ -f "$PUB/vpx-plugin/plugin-vpxstudio-live.so" ] && [ -f "$PUB/vpx-plugin/plugin.cfg" ] || { echo "!! the plugin for Visual Pinball is missing from the publish output" >&2; exit 3; }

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
ls -sh1 "$OUT/VPXStudio-$VER-linux-x64.tar.gz"
