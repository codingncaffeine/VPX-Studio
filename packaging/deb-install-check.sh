#!/usr/bin/env bash
# Runs INSIDE a clean Debian or Ubuntu container (packaging/deb-install-test.sh mounts it with the .deb and
# smoke-test.sh): installs the package with apt, checks that every shipped native library finds what it needs, runs the
# app on a virtual screen with smoke-test.sh, and removes the package again. Exit 0 = everything passed.
set -uo pipefail
. /etc/os-release
apt-get update -qq > /dev/null
# The package comes first and alone, so that nothing else brings in a library it forgot to ask for.
if ! apt-get install -y -q --no-install-recommends /tmp/vpx-studio.deb > /tmp/apt.log 2>&1; then
    tail -25 /tmp/apt.log; echo "FAIL apt could not install it on $PRETTY_NAME"; exit 1
fi
echo "installed $(dpkg-query -W -f='${Package} ${Version}' vpx-studio) on $PRETTY_NAME"

problems=0
ID=io.github.codingncaffeine.VPXStudio
for f in /usr/bin/vpxstudio "/usr/share/applications/$ID.desktop" "/usr/share/icons/hicolor/256x256/apps/$ID.png" /usr/share/doc/vpx-studio/copyright; do
    [ -f "$f" ] || { echo "FAIL $f is missing"; problems=1; }
done
# .NET loads its LTTng trace provider only where LTTng is installed.
for f in /usr/lib/vpx-studio/vpxstudio /usr/lib/vpx-studio/*.so /usr/lib/vpx-studio/vpx-plugin/*.so; do
    case $(basename "$f") in libcoreclrtraceptprovider.so) continue ;; esac
    bad=$(ldd "$f" 2>&1 | grep "not found" || true)
    [ -z "$bad" ] || { echo "FAIL $(basename "$f") does not load here: $bad"; problems=1; }
done
version=$(/usr/bin/vpxstudio --version 2>&1 | head -1)
case $version in "VPX Studio "[0-9]*) echo "ok   /usr/bin/vpxstudio --version: $version" ;; *) echo "FAIL /usr/bin/vpxstudio --version said: $version"; problems=1 ;; esac

apt-get install -y -q xvfb xauth dbus libarchive-tools fonts-dejavu-core > /tmp/apt.log 2>&1 || { tail -25 /tmp/apt.log; exit 1; }
xvfb-run -a dbus-run-session -- /tmp/smoke-test.sh /tmp/vpx-studio.deb || problems=1

apt-get remove -y -q vpx-studio > /tmp/apt.log 2>&1 || { tail -5 /tmp/apt.log; problems=1; }
[ ! -e /usr/lib/vpx-studio ] && [ ! -e /usr/bin/vpxstudio ] && echo "ok   removed again, with nothing left" || { echo "FAIL removing it left files behind"; problems=1; }
exit $problems
