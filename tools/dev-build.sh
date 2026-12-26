#!/usr/bin/env bash
# Builds the working tree into bin/vpxstudio-dev, the one place the development build is run from:
#   tools/dev-build.sh && bin/vpxstudio-dev/vpxstudio
# Close a running bin/vpxstudio-dev/vpxstudio first: the folder is replaced.
set -euo pipefail
root="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
out="$root/bin/vpxstudio-dev.new"

rm -rf "$out" "$root/plugin/out"
"$root/plugin/build.sh" linux
# A quarter of the cores at low priority, so a build never takes the machine over. Only this machine's
# native libraries are copied; the .NET runtime installed on it runs the app.
jobs=$(( $(nproc --all) / 4 )); [ "$jobs" -ge 1 ] || jobs=1
nice -n 10 dotnet publish "$root/src/VpxStudio.App/VpxStudio.App.csproj" -c Release -o "$out" -m:"$jobs" -v q --nologo \
    --use-current-runtime --self-contained false

# A running copy keeps its files: the new build waits beside it until that copy is closed.
for exe in /proc/[0-9]*/exe; do
    case "$(readlink "$exe" 2>/dev/null || true)" in
        "$root/bin/vpxstudio-dev/"*) echo "!! bin/vpxstudio-dev is running. Close it and run this again; the new build waits in $out" >&2; exit 5 ;;
    esac
done

# The folder is swapped in one move, so bin/vpxstudio-dev is never half old and half new.
rm -rf "$root/bin/vpxstudio-dev.old"
[ -d "$root/bin/vpxstudio-dev" ] && mv "$root/bin/vpxstudio-dev" "$root/bin/vpxstudio-dev.old"
mv "$out" "$root/bin/vpxstudio-dev"
rm -rf "$root/bin/vpxstudio-dev.old"
echo "Built $root/bin/vpxstudio-dev/vpxstudio"
