#!/usr/bin/env bash
#
# Installs an Android system image and boots it without a window. Used by CI only, on Linux and, in Git's bash,
# on Windows.
#
# Usage: tests/android/boot-emulator.sh "system-images;android-37.2;google_apis;x86_64"
#
# PREPARE decides how the system gets floating windows with title bars, see below:
#   process  restart System UI only (default, fast)
#   reboot   restart the whole system, as on a phone
#   no       leave it to whoever uses the emulator
set -Eeuo pipefail
trap 'echo "::error::line $LINENO failed: $BASH_COMMAND"' ERR

IMAGE=${1:?system image package}
GPU=${GPU:-swiftshader_indirect}
LIMIT=${LIMIT:-480}
PREPARE=${PREPARE:-process}
SDK=$ANDROID_HOME BAT="" FEATURES=()
if [ "${OS:-}" = Windows_NT ]; then
    SDK=$(cygpath -u "$ANDROID_HOME") BAT=.bat
    # Off by default on Windows. Without it the emulator cannot hand pictures back to Android, whose display
    # service then ends with "Assertion failed: !hasReadColorBufferDma" as soon as something reads the screen.
    # Only the two together have an effect, although the emulator claims that the second one is on anyway.
    FEATURES=(-feature GLDirectMem,HasSharedSlotsHostMemoryAllocator)
fi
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
emulator -version | sed -n 1p
df -h / "$HOME" | sed -n '1,3p'
echo "::endgroup::"

nohup emulator -avd pdb -no-window -no-audio -no-boot-anim -no-snapshot -gpu "$GPU" "${FEATURES[@]}" \
    -camera-back none -camera-front none -memory 6144 -cores 4 > emulator.log 2>&1 &
EMULATOR=$!

# All that the system logs from its first moment on, because its own buffers do not survive a restart.
(while kill -0 "$EMULATOR" 2>/dev/null; do adb logcat -b all 2>/dev/null || true; sleep 1; done > device.log) &

prop() { timeout 10 adb shell getprop "$1" 2>/dev/null | tr -d '\r' || true; }

# Not "grep -q": it stops reading at the first match, adb then fails to write, and pipefail turns that into "no match".
dump_has() { # pattern, command...
    local pattern=$1; shift
    [ "$(timeout 20 adb shell "$@" 2>/dev/null | grep -c "$pattern")" -gt 0 ]
}

fail() {
    trap - ERR
    echo "::error::$1"
    echo "--- emulator.log"; tail -n 40 emulator.log | cut -c1-200
    echo "--- device"; timeout 10 adb devices -l || true
    echo "--- processes that ended, as the system saw it"
    grep -aE 'WATCHDOG|Fatal signal|FATAL EXCEPTION|Exit zygote|am_crash|am_anr|lowmemorykiller: Kill|init *: Service .*(received|status [1-9])' device.log |
        cut -c1-220 | tail -n 60 || true
    echo "--- the last crashes"
    grep -aE '(AndroidRuntime|DEBUG) *:' device.log | grep -avE 'START|Using default|lock profiling|VM exiting' | cut -c1-200 | tail -n 60 || true
    exit 1
}
trap '[ "$BASH_SUBSHELL" -gt 0 ] || fail "line $LINENO failed: $BASH_COMMAND"' ERR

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

system_process() { timeout 10 adb shell pidof system_server 2>/dev/null | tr -d '\r' || true; }

START=$SECONDS
wait_for_boot() {
    local since=$SECONDS
    while :; do
        kill -0 "$EMULATOR" 2>/dev/null || fail "the emulator exited after $((SECONDS - since)) s"
        [ "$(prop sys.boot_completed)" = 1 ] && break
        [ $((SECONDS - since)) -lt "$LIMIT" ] || fail "no boot within $LIMIT s"
        echo "$((SECONDS - since)) s: adb=$(timeout 5 adb get-state 2>&1 | tail -1) bootanim=$(prop init.svc.bootanim) zygote=$(prop init.svc.zygote)"
        sleep 10
    done
    echo "booted after $((SECONDS - since)) s: $(prop ro.build.fingerprint), system process $(system_process)"
    # Wait for the launcher, so that the first scenario does not measure a system that is still starting up.
    for _ in $(seq 1 30); do
        dump_has 'ResumedActivity.*[Ll]auncher' dumpsys activity activities && break
        sleep 2
    done
}
wait_for_boot

# The emulator lacks the feature android.software.freeform_window_management, which phones with a native
# desktop declare. The developer option "Enable freeform windows" replaces it, but the system's window shell
# looks at it only while starting. On a phone that takes a restart; here a new System UI process is enough.
shell_supports_freeform() { dump_has FreeformTaskListener dumpsys activity service SystemUIService WMShell; }
ui_process() { timeout 10 adb shell pidof com.android.systemui 2>/dev/null | tr -d '\r' || true; }
echo "freeform windows: $(shell_supports_freeform && echo supported || echo unsupported)"
if [ "$PREPARE" != no ]; then
    adb shell settings put global enable_freeform_support 1
    if [ "$PREPARE" = reboot ]; then
        adb shell svc power reboot || true
        for _ in $(seq 1 30); do [ "$(prop sys.boot_completed)" = 1 ] || break; sleep 1; done
        wait_for_boot
    else
        OLD=$(ui_process)
        become root
        for _ in $(seq 1 15); do
            timeout 10 adb shell pkill -f com.android.systemui || true
            sleep 2
            NEW=$(ui_process); [ -n "$NEW" ] && [ "$NEW" != "$OLD" ] && break
        done
        echo "System UI restarted: process ${OLD:-?} -> ${NEW:-?}"
        become shell
    fi
    for _ in $(seq 1 30); do shell_supports_freeform && break; sleep 2; done
    shell_supports_freeform || fail "the window shell does not support freeform windows"
    echo "freeform windows: supported after the restart"
fi
sleep 3
adb shell input keyevent 82
adb shell wm dismiss-keyguard
for scale in window_animation_scale transition_animation_scale animator_duration_scale; do
    adb shell settings put global $scale 0
done
echo "ready after $((SECONDS - START)) s"
