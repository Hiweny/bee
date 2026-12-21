#!/usr/bin/env bash
# Download the toolchain needed by build.sh (apktool + Android build-tools + android.jar)
set -euo pipefail
ROOT="$(cd "$(dirname "$0")/.." && pwd)"
mkdir -p "$ROOT/tools"

if [ ! -f "$ROOT/tools/apktool.jar" ]; then
  echo "downloading apktool..."
  curl -fsSL -o "$ROOT/tools/apktool.jar" \
    https://github.com/iBotPeaches/Apktool/releases/download/v2.9.3/apktool_2.9.3.jar
fi

if [ ! -x "$ROOT/tools/android-14/zipalign" ]; then
  echo "downloading build-tools 34..."
  curl -fsSL -o "$ROOT/tools/build-tools.zip" \
    https://dl.google.com/android/repository/build-tools_r34-linux.zip
  ( cd "$ROOT/tools" && unzip -q -o build-tools.zip )
fi

if [ ! -f "$ROOT/tools/android-34/android.jar" ]; then
  echo "downloading android platform 34..."
  curl -fsSL -o "$ROOT/tools/platform.zip" \
    https://dl.google.com/android/repository/platform-34-ext7_r03.zip
  ( cd "$ROOT/tools" && unzip -q -o platform.zip )
fi

ls -la "$ROOT/tools"
