#!/usr/bin/env bash
# Builds the plugin for Visual Pinball into plugin/out, from where the app takes it along:
#   plugin/build.sh linux|windows
# Linux needs gcc, and Windows the MinGW-w64 gcc.
set -euo pipefail
cd "$(dirname "$0")"
mkdir -p out
flags=(-std=c11 -O2 -Wall -Wextra -Werror -shared -I.)
case "${1:-linux}" in
    linux) gcc "${flags[@]}" -fPIC -fvisibility=hidden -s -o out/plugin-vpxstudio-live.so vpxstudio-live.c ;;
    windows) x86_64-w64-mingw32-gcc "${flags[@]}" -static -s -o out/plugin-vpxstudio-live64.dll vpxstudio-live.c ;;
    *) echo "usage: plugin/build.sh linux|windows" >&2; exit 2 ;;
esac
