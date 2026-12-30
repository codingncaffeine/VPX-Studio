#!/usr/bin/env bash
# Smoke-tests a built VPX Studio artifact: unpacks it, checks the payload, then RUNS it with a home and a profile
# of its own: the window opens on a virtual X screen, stays up and quits on SIGTERM, and nothing it printed is a
# crash. A packaging slip (a narrowed copy, uncompiled XAML, a missing native library) unpacks cleanly and only
# shows when the app runs.
#
# Usage: packaging/smoke-test.sh <artifact> [...]     a release .tar.gz, a .deb, an .AppImage or an Arch package
# On a desktop machine run it as:
#   xvfb-run -a dbus-run-session --config-file=packaging/isolated-bus.conf -- packaging/smoke-test.sh <artifact>
# (a private screen, then a private bus that starts no services, so nothing reaches the desktop); it refuses a
# real display.
# Exit: 0 all passed | 1 a check failed | 2 could not run
set -uo pipefail

MIN_ASSEMBLIES=150
STAY_SECONDS=10

fail() { printf '  FAIL  %s\n' "$*"; FAILED=1; }
ok()   { printf '  ok    %s\n' "$*"; }

# Never the user's screen, Wayland session, network or sound: Xvfb only, offline, nothing audible.
case "${DISPLAY:-}" in :9[0-9]*|:[1-9][0-9][0-9]*) ;; *) [ -n "${XVFB_OK:-}" ] || { echo "smoke-test: run under xvfb-run (DISPLAY=${DISPLAY:-none})"; exit 2; } ;; esac
unset WAYLAND_DISPLAY WAYLAND_SOCKET
export VPXSTUDIO_OFFLINE=1 PULSE_SERVER=unix:/nonexistent/vpxstudio PIPEWIRE_REMOTE=/nonexistent/vpxstudio

smoke_one() {
    local artifact="$1" tmp payload
    FAILED=0
    printf '\n== %s ==\n' "$(basename "$artifact")"
    [[ -f $artifact ]] || { fail "no such file"; return 1; }
    tmp=$(mktemp -d) || return 2
    trap 'rm -rf "$tmp"; trap - RETURN' RETURN

    case $artifact in
        *.tar.gz|*.pkg.tar.zst) bsdtar -xf "$artifact" -C "$tmp" 2>/dev/null || tar -xf "$artifact" -C "$tmp" ;;
        *.deb) dpkg-deb -x "$artifact" "$tmp" ;;
        # Unpacked by its own runtime, so the check needs no FUSE (a container has none).
        *.AppImage) [[ -x $artifact ]] || fail "the image is not executable"; (cd "$tmp" && "$artifact" --appimage-extract > /dev/null 2>&1) ;;
        *) fail "unrecognized artifact type"; return 1 ;;
    esac || { fail "could not unpack"; return 1; }

    # A package also has a launcher of that name in /usr/bin: the program is the one with its library beside it.
    payload=$(find "$tmp" -name vpxstudio -type f -perm -u+x -printf '%h\n' | while read -r folder; do [[ -f $folder/vpxstudio.dll ]] && echo "$folder"; done | head -1)
    [[ -n $payload ]] || { fail "no vpxstudio program in the artifact"; return 1; }
    ok "payload at ${payload#"$tmp"}/"

    local n f
    n=$(find "$payload" -maxdepth 1 -name '*.dll' | wc -l)
    if (( n < MIN_ASSEMBLIES )); then fail "only $n managed assemblies (expected >= $MIN_ASSEMBLIES)"; else ok "$n managed assemblies"; fi
    for f in vpxstudio.dll VpxStudio.Core.dll vpxstudio.runtimeconfig.json vpxstudio.deps.json SharpCompress.dll \
             libcoreclr.so libhostfxr.so libSkiaSharp.so libHarfBuzzSharp.so vpx-plugin/plugin-vpxstudio-live.so vpx-plugin/plugin.cfg vpx-plugin/vpxstudio-record.so vpx-plugin/vpxstudio-record.json README.txt LICENSE THIRD-PARTY-NOTICES.md; do
        [[ -f $payload/$f ]] || fail "$f missing"
    done
    (( FAILED )) || ok "core files present"
    grep -qa CompiledAvaloniaXaml "$payload/vpxstudio.dll" && ok "views compiled into vpxstudio.dll" || fail "vpxstudio.dll has no compiled XAML"

    # A home of its own: the settings, the cache, the Downloads folder it watches and the keyring it would ask
    # are all this check's, never the user's.
    local home=$tmp/home version
    mkdir -p "$home/Downloads" "$tmp/profile"
    export HOME=$home XDG_CONFIG_HOME=$home/.config XDG_CACHE_HOME=$home/.cache XDG_DATA_HOME=$home/.local/share
    export VPXSTUDIO_HOME=$tmp/profile

    version=$("$payload/vpxstudio" --version 2>&1 | head -1)
    [[ $version == "VPX Studio "[0-9]* ]] && ok "vpxstudio --version: $version" || fail "vpxstudio --version said: $version"
    if [[ $artifact == *.AppImage ]]; then
        # Unpacked under this check's own folder (TMPDIR), which goes when the check ends: nothing is left in /tmp.
        mkdir -p "$tmp/run"
        version=$(TMPDIR=$tmp/run APPIMAGE_EXTRACT_AND_RUN=1 "$artifact" --version 2>&1)
        version=${version%%$'\n'*}
        [[ $version == "VPX Studio "[0-9]* ]] && ok "the image itself --version: $version" || fail "the image --version said: $version"
    fi

    # The window: open, stay up, quit on SIGTERM.
    local pid code
    "$payload/vpxstudio" > "$tmp/out.txt" 2>&1 &
    pid=$!
    for _ in $(seq 1 120); do
        grep -q "Window open" "$tmp/out.txt" 2>/dev/null && break
        kill -0 "$pid" 2>/dev/null || break
        sleep 0.25
    done
    if grep -q "Window open" "$tmp/out.txt" 2>/dev/null; then ok "window opened"; else fail "no window on Xvfb: $(tail -5 "$tmp/out.txt" | tr '\n' ' ')"; fi
    sleep "$STAY_SECONDS"
    if kill -0 "$pid" 2>/dev/null; then
        ok "still running after ${STAY_SECONDS} s"
        kill -TERM "$pid"
        for _ in $(seq 1 50); do kill -0 "$pid" 2>/dev/null || break; sleep 0.1; done
        if kill -0 "$pid" 2>/dev/null; then fail "still running 5 s after SIGTERM"; kill -KILL "$pid"; else wait "$pid"; code=$?; ok "quit on SIGTERM (exit $code)"; fi
    else
        wait "$pid"; code=$?
        fail "exited by itself (code $code): $(tail -5 "$tmp/out.txt" | tr '\n' ' ')"
    fi
    if grep -E "Unhandled exception|   at [A-Za-z]+\." "$tmp/out.txt" > "$tmp/errors.txt"; then fail "the app printed a crash:"; sed 's/^/        /' "$tmp/errors.txt" | head -10; else ok "nothing it printed is a crash"; fi
    # With a profile named, the places it would otherwise keep its files in stay untouched.
    [[ ! -e $home/.config/vpx-studio && ! -e $home/.cache/vpx-studio ]] && ok "nothing was written outside the profile it was given" || fail "it wrote to the home folder although a profile was named"
    unset VPXSTUDIO_HOME
    return $FAILED
}

[[ $# -ge 1 ]] || { sed -n '2,12p' "$0"; exit 2; }
rc=0
for a in "$@"; do smoke_one "$(realpath "$a")" || rc=1; done
printf '\n'; if (( rc == 0 )); then echo "SMOKE TEST PASSED"; else echo "SMOKE TEST FAILED"; fi
exit $rc
