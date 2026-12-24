#!/usr/bin/env bash
#
# Installs an Android system image and boots it without a window. Used by CI only, on Linux and, in Git's bash,
# on Windows.
#
# Usage: tests/android/boot-emulator.sh "system-images;android-37.2;google_apis;x86_64"
set -euo pipefail
trap 'echo "::error::line $LINENO failed: $BASH_COMMAND"' ERR

IMAGE=${1:?system image package}
GPU=${GPU:-swiftshader_indirect}
LIMIT=${LIMIT:-480}
SDK=$ANDROID_HOME BAT=
if [ "${OS:-}" = Windows_NT ]; then SDK=$(cygpath -u "$ANDROID_HOME") BAT=.bat; fi
export PATH="$SDK/cmdline-tools/latest/bin:$SDK/platform-tools:$SDK/emulator:$PATH"
# avdmanager follows XDG_CONFIG_HOME where it is set, the emulator does not. Name the place explicitly.
export ANDROID_AVD_HOME="$HOME/.android/avd"
mkdir -p "$ANDROID_AVD_HOME"

echo "::group::Install $IMAGE"
(yes 2> /dev/null || true) | sdkmanager$BAT --licenses > /dev/null 2>&1 || true
sdkmanager$BAT "emulator" "platform-tools" "$IMAGE" > /dev/null
echo no | avdmanager$BAT create avd --force -n pdb -k "$IMAGE" > /dev/null
# A modest panel keeps the software renderer fast. Nothing measured here depends on the panel's size.
cat >> "$ANDROID_AVD_HOME/pdb.avd/config.ini" <<INI
hw.lcd.width=720
hw.lcd.height=1600
hw.lcd.density=280
hw.keyboard=yes
hw.mainKeys=no
disk.dataPartition.size=6G
INI
emulator -version | head -1
df -h / "$HOME" | sed -n '1,3p'
echo "::endgroup::"

nohup emulator -avd pdb -no-window -no-audio -no-boot-anim -no-snapshot -gpu "$GPU" \
    -camera-back none -camera-front none -memory 6144 -cores 4 > emulator.log 2>&1 &
EMULATOR=$!

prop() { timeout 10 adb shell getprop "$1" 2>/dev/null | tr -d '\r' || true; }

fail() {
    echo "::error::$1"
    echo "--- emulator.log"; tail -n 80 emulator.log
    echo "--- device"; timeout 10 adb devices -l || true
    timeout 20 adb logcat -d -t 60 2>/dev/null | cut -c1-200 || true
    exit 1
}

# "adb root" and "adb unroot" return before the daemon on the device has restarted, so ask who we are.
become() { # root | shell
    local command=root; [ "$1" = root ] || command=unroot
    for _ in $(seq 1 30); do
        [ "$(timeout 10 adb shell id -un 2>/dev/null | tr -d '\r')" = "$1" ] && return 0
        timeout 10 adb $command > /dev/null 2>&1 || true
        sleep 2
    done
    fail "adb does not run as $1"
}

START=$SECONDS
while :; do
    kill -0 "$EMULATOR" 2>/dev/null || fail "the emulator exited after $((SECONDS - START)) s"
    [ "$(prop sys.boot_completed)" = 1 ] && break
    [ $((SECONDS - START)) -lt "$LIMIT" ] || fail "no boot within $LIMIT s"
    echo "$((SECONDS - START)) s: adb=$(timeout 5 adb get-state 2>&1 | tail -1) bootanim=$(prop init.svc.bootanim) zygote=$(prop init.svc.zygote)"
    sleep 10
done
echo "booted after $((SECONDS - START)) s: $(prop ro.build.fingerprint)"

# Wait for the launcher, so that the first scenario does not measure a system that is still starting up.
for _ in $(seq 1 30); do
    timeout 10 adb shell dumpsys activity activities 2>/dev/null | grep -q 'ResumedActivity.*[Ll]auncher' && break
    sleep 2
done

# The emulator lacks the feature android.software.freeform_window_management, which phones with a native
# desktop declare. The developer option "Enable freeform windows" replaces it, but the system's window shell
# looks at it only while starting. On a phone that takes a restart; here a new System UI process does.
shell_supports_freeform() { timeout 20 adb shell dumpsys activity service SystemUIService WMShell 2>/dev/null | grep -q FreeformTaskListener; }
adb shell settings put global enable_freeform_support 1
echo "freeform windows before the restart: $(shell_supports_freeform && echo supported || echo unsupported)"
become root
adb shell pkill -f com.android.systemui || true
become shell
for _ in $(seq 1 30); do shell_supports_freeform && break; sleep 2; done
shell_supports_freeform || fail "the window shell does not support freeform windows"
sleep 3
adb shell input keyevent 82
adb shell wm dismiss-keyguard
for scale in window_animation_scale transition_animation_scale animator_duration_scale; do
    adb shell settings put global $scale 0
done
echo "ready after $((SECONDS - START)) s"
