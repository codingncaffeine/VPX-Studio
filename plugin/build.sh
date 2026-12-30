#!/usr/bin/env bash
# Builds the plugin for Visual Pinball into plugin/out, from where the app takes it along:
#   plugin/build.sh linux|windows
# Linux needs gcc and the Vulkan headers, and Windows the MinGW-w64 gcc.
set -euo pipefail
cd "$(dirname "$0")"
mkdir -p out
flags=(-std=c11 -O2 -Wall -Wextra -Werror -shared -I.)
case "${1:-linux}" in
    linux)
        gcc "${flags[@]}" -fPIC -fvisibility=hidden -s -o out/plugin-vpxstudio-live.so vpxstudio-live.c
        # The recorder's part in Visual Pinball. nv12.h is nv12.comp, made by: glslangValidator -V --vn nv12 nv12.comp -o nv12.h
        gcc "${flags[@]}" -Wno-missing-field-initializers -fPIC -fvisibility=hidden -s -Wl,-z,nodelete -o out/vpxstudio-record.so vpxstudio-record.c -lpthread -ldl
        cp vpxstudio-record.json out/ ;;
    windows)
        x86_64-w64-mingw32-gcc "${flags[@]}" -static -s -o out/plugin-vpxstudio-live64.dll vpxstudio-live.c
        # The recorder is a program of its own there.
        x86_64-w64-mingw32-g++ -std=c++20 -O2 -Wall -Wextra -Werror -Wno-missing-field-initializers -Wno-cast-function-type -static -s -municode -mwindows \
            -o out/vpxstudio-record.exe vpxstudio-record.cpp -lruntimeobject -ldwmapi -lole32 -luuid -lmfuuid -lksuser ;;
    *) echo "usage: plugin/build.sh linux|windows" >&2; exit 2 ;;
esac
