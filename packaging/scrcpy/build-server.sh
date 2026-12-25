#!/usr/bin/env bash
#
# Builds the part of scrcpy that runs on the phone, with the patches in this folder applied and the
# classes in "additions" added. The Windows part is used exactly as released. Needs a JDK and the Android SDK (ANDROID_HOME).
#
# Usage: packaging/scrcpy/build-server.sh OUTPUT_FILE
set -euo pipefail

OUTPUT=$(realpath -m "${1:?output file}")
HERE=$(cd "$(dirname "$0")" && pwd)
# shellcheck source=packaging/scrcpy/scrcpy.env
. "$HERE/scrcpy.env"
export ANDROID_PLATFORM ANDROID_BUILD_TOOLS
WORK=$(mktemp -d); trap 'rm -rf "$WORK"' EXIT

if [ ! -d "$ANDROID_HOME/platforms/android-$ANDROID_PLATFORM" ] || [ ! -d "$ANDROID_HOME/build-tools/$ANDROID_BUILD_TOOLS" ]; then
    (yes 2> /dev/null || true) | "$ANDROID_HOME/cmdline-tools/latest/bin/sdkmanager" \
        "platforms;android-$ANDROID_PLATFORM" "build-tools;$ANDROID_BUILD_TOOLS" > /dev/null
fi

# The commit hash pins the source; a tag could be moved.
git init -q "$WORK/scrcpy"
cd "$WORK/scrcpy"
git fetch -q --depth 1 https://github.com/Genymobile/scrcpy.git "$SCRCPY_COMMIT"
git -c advice.detachedHead=false checkout -q FETCH_HEAD
[ "$(git rev-parse HEAD)" = "$SCRCPY_COMMIT" ]
for patch in "$HERE"/*.patch; do echo "applying $(basename "$patch")"; git apply "$patch"; done
cp "$HERE"/additions/*.java server/src/main/java/com/genymobile/scrcpy/

BUILD_DIR="$WORK/out" bash server/build_without_gradle.sh
mkdir -p "$(dirname "$OUTPUT")"
cp "$WORK/out/scrcpy-server" "$OUTPUT"
sha256sum "$OUTPUT"
