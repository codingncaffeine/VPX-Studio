#!/usr/bin/env bash
# Installs the .deb in clean Debian and Ubuntu containers, where apt finds its Depends exactly as a user's apt would,
# checks that every shipped native library loads there, and runs the app with packaging/smoke-test.sh on a virtual
# screen. The in-container steps are packaging/deb-install-check.sh. The containers run side by side.
#
# Usage: packaging/deb-install-test.sh <vpx-studio_*.deb> [image ...]
#   default images: Debian 12 and 13, Ubuntu 22.04 and 24.04
# Exit: 0 every image passed | 1 something failed | 2 no container runtime
set -uo pipefail
cd "$(dirname "$0")/.."

deb=$(realpath "${1:?usage: deb-install-test.sh <vpx-studio_*.deb> [image ...]}")
shift
images=("$@")
(( ${#images[@]} )) || images=(docker.io/library/debian:bookworm docker.io/library/debian:trixie
                               docker.io/library/ubuntu:22.04 docker.io/library/ubuntu:24.04)
runtime=$(command -v podman || command -v docker || true)
[[ -n $runtime ]] || { echo "no podman/docker" >&2; exit 2; }

logs=$(mktemp -d); trap 'rm -rf "$logs"' EXIT
running=()
for i in "${!images[@]}"; do
    "$runtime" run --rm --network=host --cpus 2 --memory 4g -e DEBIAN_FRONTEND=noninteractive \
        -v "$deb":/tmp/vpx-studio.deb:ro,z \
        -v "$PWD/packaging/smoke-test.sh":/tmp/smoke-test.sh:ro,z \
        -v "$PWD/packaging/deb-install-check.sh":/tmp/deb-install-check.sh:ro,z \
        "${images[$i]}" /tmp/deb-install-check.sh > "$logs/$i" 2>&1 &
    running+=($!)
done
rc=0
for i in "${!images[@]}"; do
    if wait "${running[$i]}"; then said=passed; else said=FAILED; rc=1; fi
    printf '\n######## %s: %s\n' "${images[$i]}" "$said"
    cat "$logs/$i"
done
printf '\n'
if (( rc == 0 )); then echo "DEB INSTALL TEST PASSED on ${#images[@]} images"; else echo "DEB INSTALL TEST FAILED"; fi
exit $rc
