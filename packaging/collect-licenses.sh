#!/usr/bin/env bash
# Copies the license and notice files that the bundled libraries ship in their own packages into
# <publish folder>/licenses, so a release carries their exact text. The versions are the ones the publish used.
#   packaging/collect-licenses.sh <publish folder> <linux-x64|win-x64>
# It stops when a file it expects is not there: a release never goes out without them.
set -euo pipefail
PUB=${1:?usage: collect-licenses.sh <publish folder> <rid>}
RID=${2:?usage: collect-licenses.sh <publish folder> <rid>}
DEPS=$PUB/vpxstudio.deps.json
NUGET=$(dotnet nuget locals global-packages -l | sed 's/^global-packages: //')
OUT=$PUB/licenses
mkdir -p "$OUT"

# package name as the publish lists it, the file inside the package, the name it is kept under
take() {
    local package=$1 file=$2 name=$3 version folder
    version=$(grep -oPm1 "\"\Q$package\E/\K[^\"]+" "$DEPS") || { echo "!! $package is not in $DEPS" >&2; exit 3; }
    folder=$NUGET/$(printf '%s' "${package#runtimepack.}" | tr '[:upper:]' '[:lower:]')/$version
    [ -f "$folder/$file" ] || { echo "!! $folder/$file is missing" >&2; exit 3; }
    cp "$folder/$file" "$OUT/$name"
}

take "runtimepack.Microsoft.NETCore.App.Runtime.$RID" LICENSE.TXT dotnet-LICENSE.txt
take "runtimepack.Microsoft.NETCore.App.Runtime.$RID" THIRD-PARTY-NOTICES.TXT dotnet-THIRD-PARTY-NOTICES.txt
take CommunityToolkit.Mvvm License.md CommunityToolkit-LICENSE.md
take CommunityToolkit.Mvvm ThirdPartyNotices.txt CommunityToolkit-THIRD-PARTY-NOTICES.txt
take SkiaSharp LICENSE.txt SkiaSharp-LICENSE.txt
take HarfBuzzSharp LICENSE.txt HarfBuzzSharp-LICENSE.txt
case $RID in
    linux-*)
        take SkiaSharp.NativeAssets.Linux THIRD-PARTY-NOTICES.txt SkiaSharp-THIRD-PARTY-NOTICES.txt
        take HarfBuzzSharp.NativeAssets.Linux THIRD-PARTY-NOTICES.txt HarfBuzzSharp-THIRD-PARTY-NOTICES.txt ;;
    win-*)
        take SkiaSharp.NativeAssets.Win32 THIRD-PARTY-NOTICES.txt SkiaSharp-THIRD-PARTY-NOTICES.txt
        take HarfBuzzSharp.NativeAssets.Win32 THIRD-PARTY-NOTICES.txt HarfBuzzSharp-THIRD-PARTY-NOTICES.txt
        take Avalonia.Angle.Windows.Natives LICENSE ANGLE-LICENSE.txt ;;
esac
echo "── $(find "$OUT" -type f | wc -l) license files in licenses/"
