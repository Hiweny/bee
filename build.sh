#!/usr/bin/env bash
# Build the modified "bee" APK from the original APK.
#
# Required tools (downloaded by fetch_tools.sh / the GitHub workflow):
#   tools/apktool.jar        apktool 2.9.3
#   tools/android-14/        Android build-tools 34.0.0  (aapt2, d8, zipalign, apksigner)
#   tools/android-34/android.jar
#
# Environment overrides: APKTOOL_JAR, BUILD_TOOLS, ANDROID_JAR, OUT_APK
set -euo pipefail

ROOT="$(cd "$(dirname "$0")" && pwd)"
WORK="${WORK:-$ROOT/build}"
APKTOOL_JAR="${APKTOOL_JAR:-$ROOT/tools/apktool.jar}"
BUILD_TOOLS="${BUILD_TOOLS:-$ROOT/tools/android-14}"
ANDROID_JAR="${ANDROID_JAR:-$ROOT/tools/android-34/android.jar}"
OUT_APK="${OUT_APK:-$ROOT/bee.apk}"
KS="$ROOT/keystore/bee.jks"
KS_PASS="beebee123"
KS_ALIAS="bee"

echo "==> cleaning $WORK"
rm -rf "$WORK"
mkdir -p "$WORK/classes" "$WORK/dex"

echo "==> decoding original apk"
java -jar "$APKTOOL_JAR" d -f -o "$WORK/dec" "$ROOT/apk/orig.apk" >/dev/null

echo "==> patching smali (dark theme hooks + session persistence)"
python3 "$ROOT/scripts/patch_smali.py" "$WORK/dec"

echo "==> patching manifest / strings"
python3 "$ROOT/scripts/patch_res.py" "$WORK/dec"

echo "==> applying resource overlay (icons, night resources)"
cp -r "$ROOT/overlay/res/." "$WORK/dec/res/"

echo "==> compiling helper dex"
javac -source 8 -target 8 -encoding UTF-8 -nowarn \
  -classpath "$ANDROID_JAR" \
  -d "$WORK/classes" \
  $(find "$ROOT/helper" -name "*.java")
"$BUILD_TOOLS/d8" --release --min-api 21 --lib "$ANDROID_JAR" \
  --output "$WORK/dex" \
  $(find "$WORK/classes" -name "*.class")

echo "==> building resources + smali"
java -jar "$APKTOOL_JAR" b "$WORK/dec" -o "$WORK/unsigned.apk" >/dev/null

echo "==> injecting classes5.dex"
cp "$WORK/dex/classes.dex" "$WORK/dex/classes5.dex"
( cd "$WORK/dex" && zip -q -j "$WORK/unsigned.apk" classes5.dex )

echo "==> zipalign + sign"
"$BUILD_TOOLS/zipalign" -f -p 4 "$WORK/unsigned.apk" "$WORK/aligned.apk"
"$BUILD_TOOLS/apksigner" sign \
  --ks "$KS" --ks-key-alias "$KS_ALIAS" \
  --ks-pass "pass:$KS_PASS" --key-pass "pass:$KS_PASS" \
  --v1-signing-enabled true --v2-signing-enabled true --v3-signing-enabled true \
  --out "$OUT_APK" "$WORK/aligned.apk"
"$BUILD_TOOLS/apksigner" verify --print-certs "$OUT_APK" | head -5

echo "==> done: $OUT_APK"
ls -la "$OUT_APK"
