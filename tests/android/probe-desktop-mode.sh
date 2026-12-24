#!/usr/bin/env bash
#
# Technical validation probe for native Desktop Mode on an ADB-reachable display.
#
# Runs stock scrcpy against a connected Android 17 device or emulator and records what Android's own
# window manager and display manager report for each scenario. It asserts nothing: its purpose is to
# collect facts that the engine design and the end-to-end test are based on.
#
# Usage: SCRCPY_DIR=/path/to/scrcpy OUT=evidence tests/android/probe-desktop-mode.sh
set -uo pipefail

: "${SCRCPY_DIR:?set SCRCPY_DIR to an extracted scrcpy release}"
OUT=${OUT:-evidence}
SIZE=${SIZE:-1920x1080}
DPI=${DPI:-160}
export DISPLAY=${DISPLAY:-:99}
mkdir -p "$OUT"

SCRCPY="$SCRCPY_DIR/scrcpy"
export ADB="${ADB:-$(command -v adb)}"
export SCRCPY_SERVER_PATH="$SCRCPY_DIR/scrcpy-server"
SCRCPY_PID=
VD_ID=

group()    { echo "::group::$*"; }
endgroup() { echo "::endgroup::"; }
sh_()      { timeout 60 "$ADB" shell "$@" 2>&1 | tr -d '\r'; }
save()     { local f="$OUT/$1"; shift; sh_ "$@" > "$f"; wc -c < "$f" | xargs echo "saved $f bytes:"; }

start_scrcpy() { # name, args...
    local name=$1; shift
    LOG="$OUT/$name.scrcpy.log"
    : > "$LOG"
    # A real window on a real X server, exactly like a user's session, only with a software renderer.
    "$SCRCPY" --no-audio --render-driver=software --verbosity=debug --print-fps "$@" >> "$LOG" 2>&1 &
    SCRCPY_PID=$!
    for _ in $(seq 1 60); do
        grep -q 'Texture:\|Renderer:.*\|ERROR' "$LOG" && break
        kill -0 "$SCRCPY_PID" 2>/dev/null || break
        sleep 0.5
    done
    sleep 4
    VD_ID=$(sed -n 's/.*New display: .*(id=\([0-9]*\)).*/\1/p' "$LOG" | tail -1)
    echo "scrcpy pid=$SCRCPY_PID virtual display id=${VD_ID:-none}"
    sed -n '1,40p' "$LOG"
}

stop_scrcpy() {
    [ -n "$SCRCPY_PID" ] && kill -INT "$SCRCPY_PID" 2>/dev/null
    for _ in $(seq 1 20); do kill -0 "$SCRCPY_PID" 2>/dev/null || break; sleep 0.5; done
    kill -KILL "$SCRCPY_PID" 2>/dev/null
    wait "$SCRCPY_PID" 2>/dev/null; echo "scrcpy exit code: $?"
    SCRCPY_PID=
    sleep 2
}

shot() { # name: picture of what the client window shows
    timeout 20 ffmpeg -v error -y -f x11grab -video_size 1920x1200 -i "$DISPLAY" -frames:v 1 "$OUT/$1.png" && echo "screenshot $1.png"
}

panel() { # what the framework thinks about the built-in panel
    sh_ dumpsys display | grep -E 'mDisplayId=0|Display State=|mScreenState=|mActualState=|mState=|mCommittedState|mGlobalDisplayState|mDisplayState=' | head -20
    sh_ dumpsys power | grep -E 'mWakefulness=|Display Power|mHoldingDisplaySuspendBlocker|mStayOn=' | head
    sh_ dumpsys SurfaceFlinger | grep -iE 'powerMode|Power ?Mode' | head
}

containers() { # hierarchy as seen by WindowManager
    sh_ dumpsys activity containers | awk -v id="$1" '
        /name="|Display [0-9]+/ { show = ($0 ~ "Display " id " ") ? 1 : ($0 ~ /#[0-9]+ Display [0-9]+/ ? 0 : show) }
        show { print }' | head -60
}

dump_display() { # tag, display id
    local tag=$1 id=$2
    save "$tag.window-displays.txt" dumpsys window displays
    save "$tag.containers.txt"      dumpsys activity containers
    save "$tag.activities.txt"      dumpsys activity activities
    save "$tag.display.txt"         dumpsys display
    save "$tag.wmshell.txt"         dumpsys activity service SystemUIService WMShell
    save "$tag.input.txt"           dumpsys input
    echo "--- container tree of display $id"; containers "$id"
    echo "--- desktop state from WM Shell"
    grep -nE -i 'desk|desktop' "$OUT/$tag.wmshell.txt" | head -60
    echo "--- display device"
    grep -nE "uniqueId .virtual:|type (VIRTUAL|OVERLAY)|FLAG_ALLOWS_CONTENT_MODE_SWITCH" "$OUT/$tag.display.txt" | cut -c1-600 | head -8
}

launch() { sh_ am start --display "$1" "${@:2}" | tail -3; }

launch_apps() {
    launch "$1" -n com.android.settings/.Settings; sleep 4
    launch "$1" -a android.intent.action.VIEW -d "content://com.android.externalstorage.documents/root/primary" ; sleep 3
    launch "$1" -a android.intent.action.SHOW_ALARMS; sleep 4
}

echo "::group::device"
for p in ro.build.fingerprint ro.build.version.release ro.build.version.sdk ro.build.version.sdk_full ro.build.type \
         ro.product.model ro.product.manufacturer ro.build.version.security_patch persist.wm.debug.desktop_mode ; do
    echo "$p=$(sh_ getprop $p)"
done
sh_ id
sh_ pm list features | grep -iE 'freeform|desktop|secondary|picture|external' 
for r in config_isDesktopModeSupported config_isDesktopModeDevOptionSupported config_canInternalDisplayHostDesktops \
         config_freeformWindowManagement config_supportsMultiDisplay config_desktopModeEnabled config_defaultDisplayDefaultNightMode ; do
    echo "android:bool/$r=$(sh_ cmd overlay lookup android android:bool/$r | head -1)"
done
endgroup

group "command surfaces"
save help-display.txt cmd display help
save help-wm.txt wm help
save help-wmshell.txt dumpsys activity service SystemUIService WMShell help
save help-wm-shell.txt wm shell help
save help-settings-global.txt settings list global
save help-settings-secure.txt settings list secure
save help-settings-system.txt settings list system
save packages.txt pm list packages
save features.txt pm list features
save devoptions.txt dumpsys activity service SystemUIService WMShell
sed -n '1,140p' "$OUT/help-display.txt"
endgroup
group "wm help";       sed -n '1,170p' "$OUT/help-wm.txt"; endgroup
group "wmshell help";  sed -n '1,120p' "$OUT/help-wmshell.txt"; endgroup
group "settings global (display / desktop / freeform related)"
grep -iE 'desktop|freeform|display|resiz|overlay|stay_on|mirror' "$OUT"/help-settings-*.txt
endgroup

group "A. stock virtual display, no desktop flag, no settings changed"
start_scrcpy A --new-display=$SIZE/$DPI
launch_apps "$VD_ID"; shot A; dump_display A "$VD_ID"
stop_scrcpy
endgroup

group "B. desktop-eligible virtual display (--vd-desktop-mode), no settings changed"
start_scrcpy B --new-display=$SIZE/$DPI --vd-desktop-mode
shot B-home; launch_apps "$VD_ID"; shot B; dump_display B "$VD_ID"
stop_scrcpy
endgroup

group "C. desktop-eligible virtual display with enable_freeform_support=1"
sh_ settings put global enable_freeform_support 1; sleep 2
start_scrcpy C --new-display=$SIZE/$DPI --vd-desktop-mode --mouse=uhid --keyboard=uhid --stay-awake
shot C-home; launch_apps "$VD_ID"; shot C; dump_display C "$VD_ID"
endgroup

group "D. built-in panel off while the desktop runs"
echo "== before"; panel
sh_ cmd display power-off 0; sleep 3
echo "== after power-off"; panel
timeout 20 "$ADB" exec-out screencap -p > "$OUT/D-phone-panel.png"; ls -l "$OUT/D-phone-panel.png"
before=$(grep -c 'fps' "$LOG"); launch "$VD_ID" -a android.settings.DISPLAY_SETTINGS; sleep 5
launch "$VD_ID" -a android.intent.action.VIEW -d "https://example.com"; sleep 6
shot D; dump_display D "$VD_ID"
echo "fps lines while panel off:"; tail -n +$((before+1)) "$LOG" | grep fps | tail -8
sleep 45
echo "== still off after 45 s?"; panel; shot D-later
sh_ cmd display power-on 0; sleep 3
echo "== after power-on"; panel
endgroup

group "E. phone goes to sleep and locks while the desktop runs"
sh_ input keyevent 223; sleep 4
echo "== after SLEEP key"; panel
launch "$VD_ID" -a android.settings.SOUND_SETTINGS; sleep 5; shot E-asleep
sh_ dumpsys display | grep -E "mDisplayId=|Display State=|state (ON|OFF|DOZE)" | cut -c1-200 | head -20
sh_ input keyevent 224; sleep 2; sh_ wm dismiss-keyguard; sleep 2
stop_scrcpy
echo "== displays after the session"; sh_ dumpsys display | grep -E 'mDisplayId=' | sort -u
endgroup

group "F. overlay display fallback"
sh_ settings put global overlay_display_devices $SIZE/$DPI; sleep 4
"$SCRCPY" --list-displays 2>&1 | tail -8 | tee "$OUT/F-displays.txt"
OV=$(sed -n 's/.*--display-id=\([1-9][0-9]*\).*/\1/p' "$OUT/F-displays.txt" | head -1)
start_scrcpy F --display-id="${OV:-1}" --mouse=uhid --keyboard=uhid
shot F-home; launch_apps "${OV:-1}"; shot F; dump_display F "${OV:-1}"
sh_ cmd display power-off 0; sleep 3; launch "${OV:-1}" -a android.settings.DISPLAY_SETTINGS; sleep 5; shot F-panel-off; panel
sh_ cmd display power-on 0
stop_scrcpy
sh_ settings delete global overlay_display_devices
endgroup

group "restore"
sh_ settings delete global enable_freeform_support
sh_ settings get global enable_freeform_support
endgroup

group "desktop mode log"
timeout 60 "$ADB" logcat -d 2>/dev/null | grep -E 'ShellDesktopMode|DesktopDisplay|RootTaskDesks|desktop ineligible|createDeskRoot|ContentMode' | tail -150 | tee "$OUT/logcat-desktop.txt"
timeout 60 "$ADB" logcat -d > "$OUT/logcat.txt" 2>/dev/null
endgroup
