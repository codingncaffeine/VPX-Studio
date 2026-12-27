#!/usr/bin/env bash
# One command from a green main to a published release: the checks, the artifacts, every smoke test, the tag, the
# GitHub release and the AUR package. It stops at the first failure, and nothing outward (the tag, the release) happens before
# every local check has passed. Run it only when a release has been asked for.
#
#   packaging/release.sh     the version is VersionPrefix in Directory.Build.props, and
#                            packaging/RELEASE-NOTES-<version>.md is the release's text
#
# Before it: commit and push, and let CI finish (it builds, tests and starts the app on Linux and on Windows).
# Needs gcc, the MinGW-w64 gcc, gh (logged in), podman or docker, dpkg-deb, xvfb-run, dbus-run-session, zip, makepkg and an SSH key for aur.archlinux.org.
set -euo pipefail
cd "$(dirname "$0")/.."
VER=$(grep -oPm1 '(?<=<VersionPrefix>)[^<]+' Directory.Build.props)
TAG="v$VER"
TARBALL="packaging/out/VPXStudio-$VER-linux-x64.tar.gz"
DEB="packaging/out/vpx-studio_${VER}_amd64.deb"
APPIMAGE="packaging/out/VPXStudio-$VER-x86_64.AppImage"
ZIP="packaging/out/VPXStudio-$VER-win-x64.zip"
NOTES="packaging/RELEASE-NOTES-$VER.md"
PKG=vpx-studio-bin
AUR=scratch/aur-$PKG
SMOKE=(xvfb-run -a dbus-run-session --config-file=packaging/isolated-bus.conf -- packaging/smoke-test.sh)
# A quarter of the cores at low priority, so a release never takes the machine over.
JOBS=$(( $(nproc --all) / 4 )); [ "$JOBS" -ge 1 ] || JOBS=1
say() { printf '\n── %s\n' "$*"; }

say "checks for $TAG"
[ -z "$(git status --porcelain --untracked-files=no)" ] || { echo "there are uncommitted changes"; exit 1; }
git fetch -q origin
[ "$(git rev-parse HEAD)" = "$(git rev-parse origin/main)" ] || { echo "HEAD is not origin/main: push first"; exit 1; }
if git rev-parse -q --verify "refs/tags/$TAG" > /dev/null; then echo "the tag $TAG already exists"; exit 1; fi
[ -f "$NOTES" ] || { echo "no $NOTES"; exit 1; }
# Nothing of the machine it was written on: no home folder, no mounted drive, no mail address.
if git grep -n -I -E '/home/[a-z0-9_-]+/|/run/media/|@(gmail|outlook|hotmail|yahoo)\.' -- . ':!packaging/release.sh' > /dev/null; then
    echo "a personal path or mail address is in the repository:"; git grep -n -I -E '/home/[a-z0-9_-]+/|/run/media/|@(gmail|outlook|hotmail|yahoo)\.' -- . ':!packaging/release.sh' | head -5; exit 1
fi
# A fresh clone builds without the ScreenScraper login, and the app then leaves that source out: a release must have it.
key=src/VpxStudio.Core/Media/ScreenScraperKey.Local.cs
secret=$(grep -oPm1 '\("[^"]+", "\K[^"]+(?="\))' "$key" 2>/dev/null || true)
[ -n "$secret" ] || { echo "no ScreenScraper login in $key: this release could not use it"; exit 1; }
git check-ignore -q "$key" || { echo "$key is not ignored by git"; exit 1; }
if git grep -q -F -e "$secret" HEAD -- .; then echo "the ScreenScraper password is in the repository"; exit 1; fi
gh auth status > /dev/null 2>&1 || { echo "gh is not logged in"; exit 1; }
ssh -o BatchMode=yes aur@aur.archlinux.org help > /dev/null 2>&1 || { echo "aur.archlinux.org does not accept the SSH key"; exit 1; }
echo "ok"

head=$(git rev-parse HEAD)
say "CI for $(git rev-parse --short HEAD): a green run on Linux and Windows"
green=$(gh run list --commit "$head" --json status,conclusion -q '[.[] | select(.status == "completed" and .conclusion == "success")] | length' 2>/dev/null || echo 0)
[ "${green:-0}" -gt 0 ] || { echo "no green CI run for this commit yet"; exit 1; }
echo "green"

say "the full suite here"
nice -n 10 dotnet test VpxStudio.slnx -c Release -m:"$JOBS" > "packaging/release-tests-$VER.log" 2>&1 \
    || { grep -E '\[FAIL\]|error|Failed!' "packaging/release-tests-$VER.log" | head -30; echo "the suite failed (packaging/release-tests-$VER.log)"; exit 1; }
grep -E 'Passed!|Failed!' "packaging/release-tests-$VER.log"
rm -f "packaging/release-tests-$VER.log"

say "artifacts"
packaging/build-release.sh
packaging/build-appimage.sh
packaging/build-windows.sh

say "smoke: the tarball, the .deb and the AppImage, on a private screen and bus"
"${SMOKE[@]}" "$TARBALL" "$DEB" "$APPIMAGE"

say "smoke: the AUR package, built from the local tarball"
rm -rf scratch/aur-build && mkdir -p scratch/aur-build
cp packaging/aur/PKGBUILD "$TARBALL" scratch/aur-build/
(cd scratch/aur-build && sed -i 's|^source=.*|source=("VPXStudio-$pkgver-linux-x64.tar.gz")|; s|^sha256sums=.*|sha256sums=("SKIP")|; s|^pkgver=.*|pkgver='"$VER"'|; s|^pkgrel=.*|pkgrel=1|' PKGBUILD \
    && PKGEXT=.pkg.tar.zst makepkg -f --nodeps > makepkg.log 2>&1) || { tail -20 scratch/aur-build/makepkg.log; exit 1; }
"${SMOKE[@]}" "scratch/aur-build/$PKG-$VER-1-x86_64.pkg.tar.zst"

say "the .deb installed with apt in clean Debian and Ubuntu containers"
packaging/deb-install-test.sh "$DEB"

say "the AppImage run in clean containers of several distros"
packaging/appimage-test.sh "$APPIMAGE"

say "tag $TAG"
git tag -a "$TAG" -m "VPX Studio $VER"
git push -q origin "$TAG"

say "GitHub release"
gh release create "$TAG" --title "VPX Studio $VER" --notes-file "$NOTES" "$TARBALL" "$DEB" "$APPIMAGE" "$ZIP"
gh release view "$TAG" --json url -q .url

say "AUR: $PKG $VER-1"
sha=$(sha256sum "$TARBALL" | cut -d' ' -f1)
sed -i "s|^pkgver=.*|pkgver=$VER|; s|^pkgrel=.*|pkgrel=1|; s|^sha256sums=.*|sha256sums=('$sha')|" packaging/aur/PKGBUILD
[ -d "$AUR/.git" ] || git clone -q "ssh://aur@aur.archlinux.org/$PKG.git" "$AUR"
git -C "$AUR" config user.name "$(git config user.name)"
git -C "$AUR" config user.email "$(git config user.email)"
cp packaging/aur/PKGBUILD "$AUR/PKGBUILD"
(cd "$AUR" && makepkg --printsrcinfo > .SRCINFO && git add PKGBUILD .SRCINFO && git commit -q -m "Update to $VER-1" && git push -q origin HEAD:master)

say "the AUR package as a user builds it: a fresh clone, the tarball downloaded from the release"
rm -rf scratch/aur-user
git clone -q "https://aur.archlinux.org/$PKG.git" scratch/aur-user
(cd scratch/aur-user && PKGEXT=.pkg.tar.zst makepkg -f --nodeps > makepkg.log 2>&1) || { tail -20 scratch/aur-user/makepkg.log; exit 1; }
"${SMOKE[@]}" "scratch/aur-user/$PKG-$VER-1-x86_64.pkg.tar.zst"

say "the checksum, kept in the repository"
git add packaging/aur/PKGBUILD
git diff --cached --quiet || git commit -q -m "Set the checksum of the $VER package for the AUR"
git push -q origin HEAD:main

say "released $TAG"
sha256sum "$TARBALL" "$DEB" "$APPIMAGE" "$ZIP"
