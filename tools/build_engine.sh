#!/bin/sh
# Builds the engine on Linux (build/libRewindCore.so) or macOS (build/libRewindCore.dylib).
# Linux needs: g++, libegl-dev, libgl-dev. macOS needs the Xcode command line tools.
set -e
root=$(cd "$(dirname "$0")/.." && pwd)
mkdir -p "$root/build"

sources=""
for file in src/engine/RewindCore.cpp src/engine/HwRender.cpp src/engine/HwRenderUnix.cpp src/engine/HwVulkan.cpp \
    third-party/lrcpp/src/Components.cpp third-party/lrcpp/src/CoreFsm.cpp third-party/lrcpp/src/Frontend.cpp; do
    sources="$sources $file"
done

cd "$root"
flags="-std=c++17 -O2 -fPIC -shared -fvisibility=hidden -Ithird-party/lrcpp/include -Isrc/engine -Ithird-party/vulkan/include"

if [ "$(uname)" = "Darwin" ]; then
    # Both kinds of Mac in one file.
    c++ $flags -arch arm64 -arch x86_64 -mmacosx-version-min=11.0 $sources -o build/libRewindCore.dylib \
        -framework OpenGL -Wl,-install_name,@rpath/libRewindCore.dylib
    echo "Built build/libRewindCore.dylib"
else
    ${CXX:-g++} $flags -pthread $sources -o build/libRewindCore.so -lEGL -lGL -ldl
    echo "Built build/libRewindCore.so"
fi
