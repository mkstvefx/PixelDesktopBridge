#!/usr/bin/env bash
#
# Builds the two test apps: com.example.foreign.old, which was made for Android 14, and com.example.foreign.recent, made for Android 17.
# Android treats apps differently depending on that. Needs a JDK and the Android SDK (ANDROID_HOME).
#
# Usage: tests/android/foreign/build.sh OUTPUT_FOLDER
set -euo pipefail

OUTPUT=$(realpath -m "${1:?output folder}"); mkdir -p "$OUTPUT"
cd "$(dirname "$0")"
PLATFORM=$(find "$ANDROID_HOME/platforms" -maxdepth 1 -name 'android-3*' | sort -V | tail -1)/android.jar
TOOLS=$(find "$ANDROID_HOME/build-tools" -mindepth 1 -maxdepth 1 | sort -V | tail -1)
WORK=$(mktemp -d); trap 'rm -rf "$WORK"' EXIT

javac -nowarn -source 11 -target 11 -cp "$PLATFORM" -d "$WORK/classes" src/com/example/foreign/*.java 2>&1 | grep -v '^warning\|^Note\|^[0-9]* warning' || true
find "$WORK/classes" -name '*.class' -print0 | xargs -0 "$TOOLS/d8" --min-api 30 --lib "$PLATFORM" --output "$WORK"
keytool -genkeypair -keystore "$WORK/key" -storepass testing -alias test -keyalg RSA -dname CN=Test -validity 30 2> /dev/null

for kind in "old 34" "recent 37"; do
    read -r name target <<< "$kind"
    # The package is renamed, the classes are not, so the short names in the manifest have to be complete ones.
    sed -e 's/android:name="\./android:name="com.example.foreign./' -e "s/taskAffinity=\"foreign/&.$name/" AndroidManifest.xml > "$WORK/AndroidManifest.xml"
    "$TOOLS/aapt2" link -I "$PLATFORM" --manifest "$WORK/AndroidManifest.xml" --rename-manifest-package "com.example.foreign.$name" \
        --min-sdk-version 30 --target-sdk-version "$target" -o "$WORK/$name.apk"
    (cd "$WORK" && zip -q "$name.apk" classes.dex)
    "$TOOLS/zipalign" -f 4 "$WORK/$name.apk" "$OUTPUT/$name.apk"
    "$TOOLS/apksigner" sign --ks "$WORK/key" --ks-pass pass:testing "$OUTPUT/$name.apk"
done
ls -l "$OUTPUT"/*.apk
