#!/usr/bin/env bash
#
# Technical validation probe for native Desktop Mode on an ADB-reachable display.
#
# Runs stock scrcpy against a connected Android 17 device or emulator and records what Android's own
# window manager, display manager and power manager report. It asserts nothing: its purpose is to collect
# the facts that the engine design and the end-to-end test are based on. docs/VALIDATION.md quotes them.
#
# Usage: SCRCPY_DIR=/path/to/scrcpy OUT=evidence tests/android/probe-desktop-mode.sh SCENARIO...
# Scenarios: device flags desktop panel sleep lock overlay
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

title() { echo; echo "######## $*"; }
sh_()   { timeout 60 "$ADB" shell "$@" 2>&1 | tr -d '\r'; }
save()  { local f="$OUT/$1"; shift; sh_ "$@" > "$f"; }

start_scrcpy() { # name, args...
    local name=$1; shift
    LOG="$OUT/$name.scrcpy.log"
    : > "$LOG"
    # A real window on a real X server, exactly like a user's session, only with a software renderer.
    "$SCRCPY" --no-audio --render-driver=software --verbosity=debug --print-fps "$@" >> "$LOG" 2>&1 &
    SCRCPY_PID=$!
    for _ in $(seq 1 60); do
        grep -q 'Texture:\|ERROR' "$LOG" && break
        kill -0 "$SCRCPY_PID" 2>/dev/null || break
        sleep 0.5
    done
    sleep 3
    VD_ID=$(sed -n 's/.*New display: .*(id=\([0-9]*\)).*/\1/p' "$LOG" | tail -1)
    echo "scrcpy $* -> virtual display id=${VD_ID:-none}"
    grep -vE 'fps' "$LOG" | sed -n '1,30p'
}

stop_scrcpy() {
    [ -n "$SCRCPY_PID" ] || return 0
    kill -INT "$SCRCPY_PID" 2>/dev/null
    for _ in $(seq 1 20); do kill -0 "$SCRCPY_PID" 2>/dev/null || break; sleep 0.5; done
    kill -KILL "$SCRCPY_PID" 2>/dev/null
    wait "$SCRCPY_PID" 2>/dev/null; echo "scrcpy exit code: $?"
    SCRCPY_PID=
    sleep 1
}

shot() { # name: picture of what the client window shows, also printed so that it survives in the job log
    local f="$OUT/$1.png"
    timeout 20 ffmpeg -v error -y -f x11grab -video_size 2200x1300 -i "$DISPLAY" -frames:v 1 "$f" || return
    print_image "$1" "$f"
}

print_image() { # name, file
    timeout 20 ffmpeg -v error -y -i "$2" -vf 'scale=1120:-2' -q:v 9 "$2.jpg" || return
    echo "::group::picture $1"
    echo "IMAGE-BEGIN $1"; base64 -w 200 "$2.jpg"; echo "IMAGE-END $1"
    echo "::endgroup::"
    rm -f "$2.jpg"
}

built_in() { # state of the built-in panel as its display device reports it
    sh_ dumpsys display | awk '/DisplayDeviceInfo\{.*(INTERNAL|internal)/ { f = 1 }
        f && /^ *mState=/ { s = $1 } f && /^ *mCommittedState=/ { c = $1; print s, c; exit }'
}

power() { sh_ dumpsys power | grep -E '^ *(mWakefulness|mStayOn|mLastWakeTime|mLastSleepTime)=' | tr -s ' ' | tr '\n' ';'; echo; }

now() { echo "[$(date +%T)] panel: $(built_in) | $(power)"; }

watch_panel() { # seconds, interval
    local end=$((SECONDS + $1))
    while [ $SECONDS -lt $end ]; do echo "[$(date +%T)] panel: $(built_in)"; sleep "$2"; done
}

tree() { # the part of the window hierarchy that belongs to one display
    sh_ dumpsys activity containers | awk -v id="$1" '
        /#[0-9]+ Display [0-9]+ / { show = ($0 ~ "Display " id " ") } show { print }' | grep -vE 'Leaf|WindowToken|Windowed|OneHanded|HideDisplay|Magnif|ImePlace|ImeCont' | cut -c1-210 | head -50
}

desk_log() { timeout 60 "$ADB" logcat -d 2>/dev/null | grep -E 'DesktopDisplay|createDeskRoot|desktop ineligible|canHostTasks|Setting new display group' | cut -c1-230 | tail -${1:-25}; }
clear_log() { "$ADB" logcat -c; }

launch() { sh_ am start --display "$1" "${@:2}" | grep -vE '^$' | tail -2; }

apps() {
    launch "$1" -n com.android.settings/.Settings; sleep 4
    launch "$1" -a android.intent.action.SHOW_ALARMS; sleep 4
    launch "$1" -a android.intent.action.MAIN -c android.intent.category.APP_CONTACTS; sleep 4
}

frames() { # frames the client received during the last seconds
    grep -oE '[0-9]+ fps.*' "$LOG" | tail -"${1:-4}" | tr '\n' ';'; echo
}

device() {
    title "device"
    for p in ro.build.fingerprint ro.build.version.release ro.build.version.sdk ro.build.version.sdk_full ro.build.type \
             ro.product.model ro.build.version.security_patch; do echo "$p=$(sh_ getprop $p)"; done
    sh_ id
    sh_ pm list features | grep -iE 'freeform|desktop|secondary|picture'
    for r in config_isDesktopModeSupported config_isDesktopModeDevOptionSupported config_canInternalDisplayHostDesktops; do
        echo "android:bool/$r=$(sh_ cmd overlay lookup android android:bool/$r | head -1)"
    done
    echo "--- settings"; for s in global secure system; do sh_ settings list $s; done | grep -iE 'desktop|freeform|display|overlay|stay_on|mirror|screen_|brightness'
    echo "--- cmd display get-displays"; sh_ cmd display get-displays | cut -c1-1800
    echo "--- dumpsys battery"; sh_ dumpsys battery | head -24
    echo "--- cmd display help"; sh_ cmd display help | grep -E 'power|get-displays'
}

flags() {
    title "flags: which virtual displays does Android treat as a desktop?"
    title "1. ordinary virtual display"
    clear_log; start_scrcpy flags1 --new-display=$SIZE/$DPI; apps "$VD_ID" > /dev/null; tree "$VD_ID"; desk_log; stop_scrcpy
    title "2. --vd-desktop-mode, nothing else changed"
    clear_log; start_scrcpy flags2 --new-display=$SIZE/$DPI --vd-desktop-mode; apps "$VD_ID" > /dev/null; tree "$VD_ID"; desk_log; shot flags2; stop_scrcpy
    title "3. the same with enable_freeform_support=1"
    sh_ settings put global enable_freeform_support 1; sleep 2
    clear_log; start_scrcpy flags3 --new-display=$SIZE/$DPI --vd-desktop-mode; apps "$VD_ID" > /dev/null; tree "$VD_ID"; desk_log; shot flags3; stop_scrcpy
    title "4. the same with mirror_built_in_display=1, the choice 'Mirror' in Android's display settings"
    sh_ settings put secure mirror_built_in_display 1; sleep 2
    clear_log; start_scrcpy flags4 --new-display=$SIZE/$DPI --vd-desktop-mode; apps "$VD_ID"; tree "$VD_ID"; desk_log; shot flags4
    title "5. switched back to 0 while the session runs"
    sh_ settings put secure mirror_built_in_display 0; sleep 4
    apps "$VD_ID"; tree "$VD_ID"; desk_log; stop_scrcpy
    sh_ settings delete global enable_freeform_support; sh_ settings delete secure mirror_built_in_display
}

desktop() {
    title "desktop: a complete session"
    sh_ settings put global enable_freeform_support 1; sleep 2
    clear_log
    start_scrcpy desktop --new-display=$SIZE/$DPI --vd-desktop-mode --display-ime-policy=local
    shot desktop-home
    apps "$VD_ID"; shot desktop-apps
    echo "::group::dumpsys activity containers"; sh_ dumpsys activity containers | cut -c1-220; echo "::endgroup::"
    echo "::group::dumpsys window displays"; sh_ dumpsys window displays | cut -c1-260 | head -150; echo "::endgroup::"
    echo "::group::cmd display get-displays"; sh_ cmd display get-displays | cut -c1-2200; echo "::endgroup::"
    echo "::group::WM Shell desktop state"; sh_ dumpsys activity service SystemUIService WMShell | grep -iE -A3 'desk|freeform' | cut -c1-200 | head -120; echo "::endgroup::"
    sh_ dumpsys activity recents | grep -E 'Recent #|windowingMode|displayId' | cut -c1-200 | head -20
    title "pointer: click in the client window, then type"
    local w; w=$(xdotool search --onlyvisible --name '.' | tail -1); xdotool getwindowgeometry "$w"
    launch "$VD_ID" -a android.settings.SETTINGS > /dev/null; sleep 3
    xdotool mousemove --window "$w" 960 1058 sleep 0.3 click 1; sleep 3; shot desktop-taskbar
    xdotool mousemove --window "$w" 960 500 sleep 0.3 click 3; sleep 2; shot desktop-right-click
    title "resolution change while the session runs"
    sh_ wm size 2560x1440 -d "$VD_ID"; sleep 4; sh_ wm size -d "$VD_ID"; tree "$VD_ID" | head -12; grep -E 'Texture|size|resiz' "$LOG" | tail -4
    sh_ wm size reset -d "$VD_ID"; sleep 2
    sh_ wm density 240 -d "$VD_ID"; sleep 4; sh_ wm density -d "$VD_ID"; shot desktop-240dpi
    title "client killed without warning"
    kill -KILL "$SCRCPY_PID"; wait "$SCRCPY_PID" 2>/dev/null; SCRCPY_PID=; sleep 4
    sh_ cmd display get-displays -i; tree 0 | head -30
    sh_ settings delete global enable_freeform_support
}

panel() {
    title "panel: built-in panel off while the desktop runs"
    sh_ settings put global enable_freeform_support 1; sleep 2
    start_scrcpy panel --new-display=$SIZE/$DPI --vd-desktop-mode --stay-awake
    now
    title "power-on, as scrcpy's manual has it: does the command exist?"
    sh_ "cmd display power-on 0; echo exit=\$?" | head -3
    title "1. power-off, default timeouts, stay awake on"
    sh_ settings put system screen_off_timeout 15000
    sh_ "cmd display power-off 0; echo exit=\$?"; sleep 1; now
    echo "--- as cmd display get-displays shows it"; sh_ cmd display get-displays | grep 'displayId 0' | grep -oE 'state [A-Z_]+|committedState [A-Z_]+' | head -3
    echo "--- SurfaceFlinger"; sh_ dumpsys SurfaceFlinger --displays | grep -iE 'power|^ *Display [0-9]' | head -8
    watch_panel 30 3
    title "2. brightness change while off"
    sh_ cmd display power-off 0; sleep 2; echo "before: $(built_in)"
    sh_ settings put system screen_brightness_mode 0; sh_ settings put system screen_brightness 40; sleep 3; echo "after:  $(built_in)"
    title "3. long timeout and manual brightness"
    sh_ settings put system screen_off_timeout 2147483647; sleep 1
    sh_ cmd display power-off 0
    local before; before=$(grep -c fps "$LOG")
    launch "$VD_ID" -a android.settings.DISPLAY_SETTINGS; sleep 3; launch "$VD_ID" -a android.intent.action.SHOW_ALARMS; sleep 2
    echo "frames while off: $(tail -n +$((before + 1)) "$LOG" | grep -oE '[0-9]+ fps' | tr '\n' ' ')"
    shot panel-off
    timeout 20 "$ADB" exec-out screencap -p > "$OUT/panel-screencap.png"; echo "screencap of display 0: $(wc -c < "$OUT/panel-screencap.png") bytes"
    watch_panel 60 6
    xdotool search --onlyvisible --name '.' mousemove --window %1 960 1058 click 1; sleep 3; shot panel-off-input
    title "4. power-reset"
    sh_ "cmd display power-reset 0; echo exit=\$?"; sleep 2; now
    stop_scrcpy
    sh_ settings delete global enable_freeform_support; sh_ settings put system screen_off_timeout 1800000
}

sleep_() {
    title "sleep: the POWER button of the phone during a session"
    sh_ settings put global enable_freeform_support 1; sleep 2
    start_scrcpy sleep --new-display=$SIZE/$DPI --vd-desktop-mode --stay-awake
    apps "$VD_ID" > /dev/null
    sh_ cmd display power-off 0; sleep 2; now
    title "POWER pressed"; sh_ input keyevent 26; sleep 3; now
    sh_ dumpsys power | grep -A14 -E 'PowerGroup|mPowerGroups|Power Group' | head -50
    sh_ cmd display get-displays | grep -oE 'displayId [0-9]+|displayGroupId [0-9]+|state [A-Z_]+|committedState [A-Z_]+' | paste -sd' ' | cut -c1-600
    shot sleep-asleep
    title "POWER pressed again"; sh_ input keyevent 26; sleep 3; now; shot sleep-awake
    sh_ wm dismiss-keyguard; sleep 2; launch "$VD_ID" -a android.settings.SOUND_SETTINGS; sleep 3; shot sleep-unlocked; tree "$VD_ID" | head -16
    title "WAKEUP key instead"; sh_ input keyevent 223; sleep 3; now; sh_ input keyevent 224; sleep 2; now
    stop_scrcpy; sh_ settings delete global enable_freeform_support
}

lock() {
    title "lock: session started while the phone is locked with a PIN"
    sh_ settings put global enable_freeform_support 1
    sh_ locksettings set-pin 1234; sh_ input keyevent 223; sleep 3; sh_ input keyevent 224; sleep 2
    sh_ dumpsys window policy | grep -iE 'showing=|mIsShowing|secure=|keyguard' | head -8
    echo "--- dumpsys trust"; sh_ dumpsys trust | grep -iE 'deviceLocked|User' | head
    clear_log
    start_scrcpy lock --new-display=$SIZE/$DPI --vd-desktop-mode --stay-awake
    shot lock-locked; tree "$VD_ID" | head -14; desk_log 14
    launch "$VD_ID" -a android.settings.SETTINGS; sleep 3; shot lock-locked-app
    title "unlocked"
    sh_ input keyevent 82; sleep 1; sh_ input text 1234; sh_ input keyevent 66; sleep 5
    sh_ dumpsys trust | grep -iE 'deviceLocked' | head -3
    launch "$VD_ID" -a android.settings.SETTINGS; sleep 3; tree "$VD_ID" | head -16; desk_log 14; shot lock-unlocked
    title "locked again while the session runs"
    sh_ input keyevent 223; sleep 3; sh_ input keyevent 224; sleep 3; shot lock-again
    sh_ dumpsys trust | grep -iE 'deviceLocked' | head -3
    stop_scrcpy
    sh_ locksettings clear --old 1234; sh_ settings delete global enable_freeform_support
}

overlay() {
    title "overlay: the simulated secondary display of the developer options"
    sh_ settings put global enable_freeform_support 1; sleep 1; clear_log
    sh_ settings put global overlay_display_devices $SIZE/$DPI; sleep 4
    "$SCRCPY" --list-displays 2>&1 | tail -6 | tee "$OUT/overlay-displays.txt"
    local id; id=$(sed -n 's/.*--display-id=\([1-9][0-9]*\).*/\1/p' "$OUT/overlay-displays.txt" | head -1)
    start_scrcpy overlay --display-id="${id:-1}" --stay-awake
    apps "${id:-1}"; tree "${id:-1}"; desk_log; shot overlay
    timeout 20 "$ADB" exec-out screencap -p > "$OUT/overlay-phone.png"; print_image overlay-phone "$OUT/overlay-phone.png"
    title "panel off"
    sh_ settings put system screen_off_timeout 2147483647; sh_ cmd display power-off 0; sleep 2; now
    launch "${id:-1}" -a android.settings.DISPLAY_SETTINGS; sleep 4; shot overlay-panel-off; frames 5; now
    sh_ cmd display power-reset 0
    stop_scrcpy
    sh_ settings delete global overlay_display_devices; sh_ settings delete global enable_freeform_support
    sleep 2; sh_ cmd display get-displays -i
}

for scenario in "${@:-device}"; do
    case $scenario in
        device|flags|desktop|panel|lock|overlay) "$scenario" ;;
        sleep) sleep_ ;;
        *) echo "unknown scenario $scenario" >&2; exit 2 ;;
    esac
done
timeout 60 "$ADB" logcat -d > "$OUT/logcat-$1.txt" 2>/dev/null
exit 0
