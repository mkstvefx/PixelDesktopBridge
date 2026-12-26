#!/usr/bin/env bash
#
# Technical validation probe for native Desktop Mode on an ADB-reachable display.
#
# Runs scrcpy against a connected Android 17 device or emulator and records what Android's own
# window manager, display manager and power manager report. It asserts nothing: its purpose is to collect
# the facts that the engine design and the end-to-end test are based on. docs/VALIDATION.md quotes them.
#
# Usage: SCRCPY_DIR=/path/to/scrcpy OUT=evidence tests/android/probe-desktop-mode.sh SCENARIO...
# SCRCPY_SERVER_PATH names another server than the release's own, see packaging/scrcpy.
# Scenarios: device flags desktop input edit pair taskbar relaunch churn seen seen_app skipped flex small aligned sizes sound keep panel
#            power killed lock overlay foreign button dark pace
set -uo pipefail

: "${SCRCPY_DIR:?set SCRCPY_DIR to an extracted scrcpy release}"
OUT=${OUT:-evidence}
SIZE=${SIZE:-1920x1080}
DPI=${DPI:-160}
export DISPLAY=${DISPLAY:-:99}
mkdir -p "$OUT"

HERE="$(cd "$(dirname "$0")" && pwd)"
GUARDIAN="$HERE/../../src/PixelDesktopBridge.Core/Session/guardian.sh"
SCRCPY="$SCRCPY_DIR/scrcpy"
export ADB="${ADB:-$(command -v adb)}"
export SCRCPY_SERVER_PATH="${SCRCPY_SERVER_PATH:-$SCRCPY_DIR/scrcpy-server}"
SCRCPY_PID=
VD_ID=
W=
DESKTOP="--new-display=$SIZE/$DPI --vd-desktop-mode --vd-name=PixelDesktopBridge --stay-awake"

title() { echo; echo "######## $*"; }
sh_()   { timeout 60 "$ADB" shell "$@" 2>&1 | tr -d '\r'; }
save()  { local f="$OUT/$1"; shift; sh_ "$@" > "$f"; }

start_scrcpy() { # name, args...
    local name=$1; shift
    LOG="$OUT/$name.scrcpy.log"
    : > "$LOG"
    # A real window on a real X server, exactly like a user's session, only with a software renderer.
    # shellcheck disable=SC2086
    "$SCRCPY" ${SOUND:---no-audio} --render-driver=software --verbosity=debug --print-fps --window-title="probe $name" "$@" >> "$LOG" 2>&1 &
    SCRCPY_PID=$!
    for _ in $(seq 1 60); do
        grep -q 'Texture:\|ERROR' "$LOG" && break
        kill -0 "$SCRCPY_PID" 2>/dev/null || break
        sleep 0.5
    done
    sleep 3
    VD_ID=$(sed -n 's/.*New display: .*(id=\([0-9]*\)).*/\1/p' "$LOG" | tail -1)
    W=$(xdotool search --onlyvisible --name "probe $name" 2>/dev/null | tail -1)
    echo "scrcpy $* -> virtual display id=${VD_ID:-none}"
    grep -E 'ERROR|WARN' "$LOG" | head -5
}

stop_scrcpy() {
    [ -n "$SCRCPY_PID" ] || return 0
    kill -TERM "$SCRCPY_PID" 2>/dev/null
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

phone_shot() { # name: what the phone's own display shows
    timeout 20 "$ADB" exec-out screencap -p -d "$(sh_ dumpsys SurfaceFlinger --display-id | sed -n 's/^Display \([0-9]*\) (HWC.*/\1/p' | head -1)" > "$OUT/$1.png"
    print_image "$1" "$OUT/$1.png" 360
}

print_image() { # name, file, width
    timeout 20 ffmpeg -v error -y -i "$2" -vf "scale=${3:-1120}:-2" -q:v 9 "$2.jpg" || return
    echo "::group::picture $1"
    echo "IMAGE-BEGIN $1"; base64 -w 200 "$2.jpg"; echo "IMAGE-END $1"
    echo "::endgroup::"
    rm -f "$2.jpg"
}

# Real pointer and keyboard events for the client window. The coordinates are those of the desktop, because the
# window shows it unscaled.
at()    { xdotool mousemove --window "$W" "$1" "$2"; sleep 0.2; }
click() { at "$1" "$2"; xdotool click "${3:-1}"; sleep "${4:-2}"; }
drag()  { # x1 y1 x2 y2
    at "$1" "$2"; xdotool mousedown 1; sleep 0.2
    for i in 1 2 3 4 5 6 7 8 9 10; do xdotool mousemove --window "$W" $(($1 + ($3 - $1) * i / 10)) $(($2 + ($4 - $2) * i / 10)); sleep 0.04; done
    sleep 0.2; xdotool mouseup 1; sleep 2
}

built_in() { # state of the built-in panel as its display device reports it
    sh_ dumpsys display | awk '/DisplayDeviceInfo\{.*(INTERNAL|internal)/ { f = 1 }
        f && !b && /^ *mState=/ { s = $1 } f && !b && /^ *mCommittedState=/ { c = $1 } f && !b && /^ *mBrightnessState=/ { b = $1 }
        END { print s, c, b }'
}

power_state() { sh_ dumpsys power | sed -n -e 's/^ *\(mWakefulness=[A-Za-z]*\).*/\1/p' -e 's/^ *\(mLast[A-Za-z]*Time=[0-9]*\).*/\1/p' -e '/powerGroupId/,/previous screen policy/{s/^ *Wakefulness Session Power Group powerGroupId: /group /p;s/^ *current wakefulness: /wakefulness /p;s/^ *current screen policy: /policy /p;s/^ *previous screen policy: /after /p}' | paste -sd' '; }

now() { echo "[$(date +%T)] panel: $(built_in) | $(power_state)"; }

watch_panel() { # seconds, interval
    local end=$((SECONDS + $1))
    while [ $SECONDS -lt $end ]; do echo "[$(date +%T)] panel: $(built_in)"; sleep "$2"; done
}

windows() { # every window with an activity: display, task, windowing mode, bounds, component
    sh_ dumpsys activity containers | awk '
        match($0, /Display [0-9]+ name=/) { split(substr($0, RSTART), d, " "); display = d[2] }
        match($0, /Task=[0-9]+/) { task = substr($0, RSTART + 5, RLENGTH - 5); mode = $0; sub(/.* mode=/, "", mode); sub(/ .*/, "", mode); bounds = $0; sub(/.* bounds=/, "", bounds) }
        /ActivityRecord\{/ && !seen[task]++ { c = $0; sub(/.*ActivityRecord\{[^ ]* u[0-9]+ /, "", c); sub(/ .*/, "", c); print "  display " display " task " task " " mode " " bounds " " c }
        / Task=[0-9]+\((Desk|Mini)/ { print "  display " display " desk " task }'
}
await_window() { for _ in $(seq 1 20); do [ -n "$(bounds_of "$1")" ] && break; sleep 1; done; sleep 2; }
await_text() { for _ in $(seq 1 10); do texts | grep -c "$1" > /dev/null && return; sleep 1; done; echo "never seen: $1"; }
bounds_of() { windows | awk -v c="$1" '$1 == "display" && index($0, c) { print $6; exit }'; }
edges() { echo "$1" | tr -c '0-9\n' ' '; } # [l,t][r,b] -> l t r b

desk_log() { timeout 60 "$ADB" logcat -d 2>/dev/null | grep -E 'DesktopDisplay|createDeskRoot|desktop ineligible|canHostTasks|Setting new display group' | cut -c1-230 | tail -"${1:-25}"; }
clear_log() { "$ADB" logcat -c; }

launch() { sh_ am start --display "$1" "${@:2}" | grep -vE '^$' | tail -1 | cut -c1-160; }

apps() {
    launch "$1" -n com.android.settings/.Settings; sleep 4
    launch "$1" -a android.intent.action.SHOW_ALARMS; sleep 4
    launch "$1" -a android.intent.action.MAIN -c android.intent.category.APP_CONTACTS; sleep 4
}

shell_ui() { sh_ dumpsys activity service SystemUIService WMShell desktopmode "$@"; } # Android's own window shell

place_of() { # text: the middle of the element that shows it
    sh_ uiautomator dump --windows /data/local/tmp/ui.xml > /dev/null
    sh_ cat /data/local/tmp/ui.xml | grep -oE "text=\"$1\"[^>]*bounds=\"[^\"]*\"" | sed 's/.*bounds=//' | tr -c '0-9\n' ' ' |
        awk 'NF == 4 { print int(($1 + $3) / 2), int(($2 + $4) / 2); exit }'
}
field() { # the text of the first text field, leaving out what else shows the same words, such as Android's preview of the clipboard
    sh_ uiautomator dump --windows /data/local/tmp/ui.xml > /dev/null
    sh_ cat /data/local/tmp/ui.xml | grep -oE 'text="[^"]*"[^>]*class="android.widget.(EditText|AutoCompleteTextView|SearchView[^"]*)"' | sed -n '1s/^text="\([^"]*\)".*/\1/p'
}
first_field() { # its middle
    sh_ uiautomator dump --windows /data/local/tmp/ui.xml > /dev/null
    sh_ cat /data/local/tmp/ui.xml | grep -oE 'class="android.widget.EditText"[^>]*bounds="[^"]*"' | sed 's/.*bounds=//' | tr -c '0-9\n' ' ' |
        awk 'NF == 4 { print int(($1 + $3) / 2), int(($2 + $4) / 2); exit }'
}
closings() { # which windows were closed since the last clear_log, and what Android says about the reason
    timeout 30 "$ADB" logcat -d -b events,crash 2>/dev/null | grep -E 'wm_finish_activity|wm_task_removed|wm_failed|am_crash|am_anr|am_kill|FATAL|Exception' | cut -c1-230 | tail -"${1:-12}"
}
texts() { sh_ uiautomator dump --windows /data/local/tmp/ui.xml > /dev/null; sh_ cat /data/local/tmp/ui.xml | grep -oE '(text|content-desc)="[^"]+"' | sort -u; }

guardian() { # starts the real guardian the way the application does: the script is the command, the pipe its input
    mkfifo "$OUT/guardian.in"; : > "$OUT/guardian.log"
    "$ADB" shell "$(cat "$GUARDIAN")" < "$OUT/guardian.in" >> "$OUT/guardian.log" 2>&1 &
    GUARDIAN_PID=$!
    exec 9> "$OUT/guardian.in"
    (while sleep 2; do echo ping; done >&9) 2>/dev/null &
    PINGER=$!
    sleep 2
}
tell() { echo "-> $*"; echo "$*" >&9; sleep 2; heard; }
heard() { grep -v 'ok ping' "$OUT/guardian.log" | tail -n +$((${HEARD:-0} + 1)) | sed 's/^/<- /'; HEARD=$(grep -vc 'ok ping' "$OUT/guardian.log"); }
guardian_gone() { kill "$PINGER" 2>/dev/null; exec 9>&-; wait "$GUARDIAN_PID" 2>/dev/null; rm -f "$OUT/guardian.in"; }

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
    sh_ settings put global enable_freeform_support 0; sleep 2
    title "1. ordinary virtual display"
    clear_log; start_scrcpy flags1 --new-display=$SIZE/$DPI; apps "$VD_ID" > /dev/null; windows; desk_log; stop_scrcpy
    title "2. --vd-desktop-mode, nothing else changed"
    clear_log; start_scrcpy flags2 --new-display=$SIZE/$DPI --vd-desktop-mode; apps "$VD_ID" > /dev/null; windows; desk_log; shot flags2; stop_scrcpy
    title "3. the same with enable_freeform_support=1"
    sh_ settings put global enable_freeform_support 1; sleep 2
    clear_log; start_scrcpy flags3 --new-display=$SIZE/$DPI --vd-desktop-mode; apps "$VD_ID" > /dev/null; windows; desk_log; shot flags3; stop_scrcpy
    title "4. the same with mirror_built_in_display=1, the choice 'Mirror' in Android's display settings"
    sh_ settings put secure mirror_built_in_display 1; sleep 2
    clear_log; start_scrcpy flags4 --new-display=$SIZE/$DPI --vd-desktop-mode; apps "$VD_ID"; windows; desk_log; shot flags4
    title "5. switched back to 0 while the session runs"
    sh_ settings put secure mirror_built_in_display 0; sleep 4
    apps "$VD_ID"; windows; desk_log; stop_scrcpy
    sh_ settings delete secure mirror_built_in_display
}

desktop() {
    title "desktop: windows, title bars and what the pointer does with them"
    clear_log
    # shellcheck disable=SC2086
    start_scrcpy desktop $DESKTOP
    shot desktop-home
    apps "$VD_ID"; shot desktop-apps; windows
    echo "--- display topology"; sh_ dumpsys display | sed -n '/DisplayTopologyCoordinator/,/^$/p' | head -30
    echo "--- title bar insets"; sh_ dumpsys window windows | grep -i 'captionBar' | cut -c1-200 | sort | uniq -c | head -5
    echo "::group::WM Shell"; sh_ dumpsys activity service SystemUIService WMShell | cut -c1-200 | head -400; echo "::endgroup::"
    echo "::group::cmd display get-displays"; sh_ cmd display get-displays | cut -c1-2200; echo "::endgroup::"

    title "a window is dragged by its title bar"
    launch "$VD_ID" -n com.android.settings/.Settings; sleep 2
    local l t r b; read -r l t r b <<< "$(edges "$(bounds_of com.android.settings)")"; echo "before: $l $t $r $b"
    drag $(((l + r) / 2)) $((t + 20)) $(((l + r) / 2 - 180)) $((t + 170))
    read -r l t r b <<< "$(edges "$(bounds_of com.android.settings)")"; echo "after:  $l $t $r $b"; shot desktop-dragged
    title "resized at its right edge"
    drag $((r + 2)) $(((t + b) / 2)) $((r - 298)) $(((t + b) / 2))
    read -r l t r b <<< "$(edges "$(bounds_of com.android.settings)")"; echo "after:  $l $t $r $b"
    title "text selected with the pointer"
    launch "$VD_ID" -a android.settings.APP_SEARCH_SETTINGS; await_window SearchActivity
    read -r l t r b <<< "$(edges "$(bounds_of SearchActivity)")"
    click $((l + 300)) $((t + 63)); xdotool type --delay 60 "one two three"; await_text "one two three"
    drag $((l + 74)) $((t + 63)) $((l + 100)) $((t + 63)); shot desktop-selected
    xdotool key ctrl+x; sleep 2; echo "left after Ctrl+X:"; texts | grep -E '"[a-z ]*(one|two|three)[a-z ]*"'
    click $((r - 30)) $((t + 21)); sleep 1
    launch "$VD_ID" -n com.android.settings/.Settings; sleep 2
    read -r l t r b <<< "$(edges "$(bounds_of com.android.settings/)")"
    title "maximised with its button"
    click $((r - 78)) $((t + 21)); sleep 1; windows; shot desktop-maximised
    read -r l t r b <<< "$(edges "$(bounds_of com.android.settings)")"
    click $((r - 78)) $((t + 21)); sleep 1; echo "restored:"; windows
    title "closed with its button"
    read -r l t r b <<< "$(edges "$(bounds_of com.android.settings)")"
    click $((r - 30)) $((t + 21)); sleep 1; windows; shot desktop-closed
    title "taskbar: all apps"
    click 853 1058; sleep 1; shot desktop-all-apps
    title "resolution change while the session runs"
    sh_ wm size 2560x1440 -d "$VD_ID"; sleep 4; sh_ wm size -d "$VD_ID"; windows; grep -E 'Texture|size|resiz' "$LOG" | tail -4
    sh_ wm size reset -d "$VD_ID"; sleep 2
    sh_ wm density 240 -d "$VD_ID"; sleep 4; sh_ wm density -d "$VD_ID"; shot desktop-240dpi
    title "frames"; grep -i fps "$LOG" | tail -5
    title "client killed without warning"
    kill -KILL "$SCRCPY_PID"; wait "$SCRCPY_PID" 2>/dev/null; SCRCPY_PID=; sleep 4
    sh_ cmd display get-displays -i; windows
}

input_() {
    title "input: the client as a real keyboard and mouse (UHID)"
    sh_ settings put secure show_ime_with_hard_keyboard 0
    # shellcheck disable=SC2086
    start_scrcpy input $DESKTOP --keyboard=uhid --mouse=uhid --display-ime-policy=local
    launch "$VD_ID" -a android.settings.APP_SEARCH_SETTINGS; sleep 5
    click 960 540; sleep 1
    echo "--- input devices"; sh_ dumpsys input | grep -iE -A16 'Device [0-9]+: scrcpy' | grep -iE 'Device|Display|Sources|Port|Layout' | head -24
    xdotool type --delay 60 "bluetooth"; sleep 3; echo "--- texts on screen"; texts | grep -i bluetooth; shot input-typed
    title "pointer moved, wheel turned"
    xdotool mousemove_relative -- -300 -150; sleep 1; shot input-pointer
    xdotool click 5 click 5; sleep 1
    title "Ctrl+A, Backspace"
    xdotool key ctrl+a; xdotool key BackSpace; sleep 2; texts | grep -i -E 'bluetooth|search' ; shot input-cleared
    title "keyboard shortcuts of Android's desktop"
    sh_ dumpsys input | sed -n '/InputGestureManager/,/^$/p' | grep -iE 'desktop|snap|maximi|minimi|DISPLAY|ALL_APPS|LOCK_SCREEN|SCREENSHOT|RECENT' | cut -c1-200 | head -40
    stop_scrcpy
    title "seamless pointer (SDK mouse) with a UHID keyboard"
    # shellcheck disable=SC2086
    start_scrcpy input2 $DESKTOP --keyboard=uhid --mouse=sdk --mouse-bind=++++ --display-ime-policy=local
    apps "$VD_ID" > /dev/null
    click 960 540 3; shot input-sdk-right-click; echo "--- events the windows get"; sh_ dumpsys input | grep -iE 'MotionEvent.*displayId=' | cut -c1-240 | tail -3
    stop_scrcpy
}

edit() {
    title "edit: the mouse together with modifier keys, and the clipboard"
    sh_ settings put secure show_ime_with_hard_keyboard 0
    # shellcheck disable=SC2086
    start_scrcpy edit $DESKTOP --keyboard=uhid --mouse=sdk --mouse-bind=++++ --display-ime-policy=local
    sh_ 'cd /sdcard/Download && for name in first second third fourth; do echo $name > $name.txt; done'
    launch "$VD_ID" -a android.intent.action.VIEW -t vnd.android.document/root -d content://com.android.providers.downloads.documents/root/downloads
    await_text first.txt; shot edit-files
    title "click, Ctrl+click, Shift+click"
    local x y; selected() { texts | grep -iE '"[0-9]+ (item|selected|file)[^"]*"|"[^"]*selected[^"]*"' | paste -sd' '; }
    read -r x y <<< "$(place_of first.txt)"; echo "first.txt at $x,$y"; click "$x" "$y"; echo "click: $(selected)"
    read -r x y <<< "$(place_of second.txt)"; at "$x" "$y"; xdotool keydown ctrl; sleep 0.3; xdotool click 1; sleep 0.3; xdotool keyup ctrl; sleep 2; echo "Ctrl+click: $(selected)"; shot edit-ctrl
    read -r x y <<< "$(place_of fourth.txt)"; at "$x" "$y"; xdotool keydown shift; sleep 0.3; xdotool click 1; sleep 0.3; xdotool keyup shift; sleep 2; echo "Shift+click: $(selected)"; shot edit-shift
    title "why the window of the settings search closes when it is clicked"
    clear_log; launch "$VD_ID" -a android.settings.APP_SEARCH_SETTINGS; await_window SearchActivity
    local l t r b; read -r l t r b <<< "$(edges "$(bounds_of SearchActivity)")"; echo "opened at $l $t $r $b"; shot edit-search
    click $((l + 300)) $((t + 63)); echo "after a click: $(bounds_of SearchActivity)"; shot edit-search-clicked
    xdotool type --delay 60 "abc"; sleep 1; echo "after typing: $(bounds_of SearchActivity)"; closings
    title "clipboard: from the phone to the computer"
    printf 'nothing yet' | xclip -selection clipboard
    # The form for a new contact has simple text fields. Without these permissions the app would ask for them first.
    for permission in READ_CONTACTS WRITE_CONTACTS GET_ACCOUNTS READ_PHONE_STATE READ_PHONE_NUMBERS CALL_PHONE POST_NOTIFICATIONS; do
        sh_ pm grant com.google.android.contacts "android.permission.$permission" 2>/dev/null || true
    done
    launch "$VD_ID" -a android.intent.action.INSERT -t vnd.android.cursor.dir/contact; await_text 'First name' || true; windows; shot edit-form
    read -r x y <<< "$(first_field)"; echo "first text field at $x,$y"; click "$x" "$y"
    xdotool type --delay 60 "written on the phone"; sleep 1; echo "text field: $(field)"
    xdotool key ctrl+a; sleep 0.5; xdotool key ctrl+c; sleep 2; echo "the computer's clipboard holds: $(timeout 5 xclip -selection clipboard -o)"
    title "clipboard: from the computer to the phone"
    printf 'copied on the computer' | xclip -selection clipboard; sleep 1
    xdotool key ctrl+a; sleep 0.5; xdotool key ctrl+v; sleep 1; shot edit-pasted; echo "text field: $(field)"; closings
    stop_scrcpy
}

pair() {
    title "pair: two apps opened one right after the other, as the hardware test does"
    # shellcheck disable=SC2086
    start_scrcpy pair $DESKTOP
    local way pause root="-a android.intent.action.VIEW -t vnd.android.document/root -d content://com.android.providers.downloads.documents/root/downloads"
    for way in "VIEW_DOWNLOADS 0" "root 0" "root 8"; do
        pause=${way#* }; title "Settings, $pause s later Files by way of ${way% *}"
        clear_log; launch "$VD_ID" -a android.settings.SETTINGS; sleep "$pause"
        # shellcheck disable=SC2086
        if [ "${way% *}" = root ]; then launch "$VD_ID" $root; else launch "$VD_ID" -a "android.intent.action.${way% *}"; fi
        sleep 12; windows; shot "pair-${way% *}-$pause"
        echo "windows with a surface:"; sh_ dumpsys window windows | awk '/Window #/{w=$0} /mHasSurface=true/{print w}' | grep -E 'documentsui|settings' | cut -c1-160
        echo "activities:"; sh_ dumpsys activity activities | grep -E '^ +\* Hist|mVisibleRequested|state=' | grep -A2 -E 'documentsui|settings/' | cut -c1-200
        timeout 60 "$ADB" logcat -d 2>/dev/null | grep -E 'documentsui|DesktopTasksController|START u0|Displayed|finishing' | cut -c1-260 | head -40
        sh_ am force-stop com.google.android.documentsui; sh_ am force-stop com.android.settings; sleep 3
    done
    stop_scrcpy
}

taskbars() { # seconds: waits for the taskbar of the desktop and says how long it took
    local since=$SECONDS
    while [ $((SECONDS - since)) -lt "$1" ]; do
        if [ "$(sh_ dumpsys window windows | awk '/Window #/{w=$0} /mDisplayId=/{print w, $1}' | grep -c "Taskbar.*mDisplayId=$VD_ID\$")" != 0 ]; then
            echo "taskbar on display $VD_ID after $((SECONDS - since)) s"; return 0
        fi
        sleep 1
    done
    echo "NO TASKBAR on display $VD_ID within $1 s"; return 1
}

taskbar_round() { # name: a display that is gone after a moment, then another one, as on a computer that cannot play sound
    # shellcheck disable=SC2086
    "$SCRCPY" --no-audio --render-driver=software $DESKTOP > /dev/null 2>&1 &
    local first=$!; sleep "$2"; kill -TERM $first; wait $first 2>/dev/null
    # shellcheck disable=SC2086
    start_scrcpy "$1" $DESKTOP
    if taskbars 40; then
        # Does it stay while apps are opened?
        launch "$VD_ID" -a android.settings.SETTINGS; launch "$VD_ID" -a android.intent.action.VIEW_DOWNLOADS
        launch "$VD_ID" -a android.intent.action.INSERT -t vnd.android.cursor.dir/contact
        sleep 15
        if taskbars 3; then stop_scrcpy; return; fi
        echo "LOST while apps were opened"
    fi
    shot "$1-missing"
    timeout 60 "$ADB" logcat -d 2>/dev/null | grep -iE 'taskbar|TouchInteractionService|SystemDecorations|FATAL|ANR in' | cut -c1-260 | tail -60
    sh_ dumpsys activity service TouchInteractionService | grep -iE 'taskbar|unlocked|display' | cut -c1-200 | head -60
    echo "remedy 1, another display:"; stop_scrcpy
    # shellcheck disable=SC2086
    start_scrcpy "$1-again" $DESKTOP
    if ! taskbars 40; then
        echo "remedy 2, another start of the launcher:"; sh_ am force-stop com.google.android.apps.nexuslauncher
        taskbars 60 || shot "$1-still-missing"
    fi
    stop_scrcpy
}

taskbar() {
    title "taskbar: is it there on every desktop?"
    local round
    for round in 1 2 3 4 5 6; do
        title "launcher just started, first display gone after $round s"
        clear_log; sh_ am force-stop com.google.android.apps.nexuslauncher; taskbar_round "taskbar-launcher-$round" "$round"
    done
    for round in 1 2 3 4; do
        title "phone just started, busy, first display gone after $((round * 2)) s"
        "$ADB" reboot; sleep 5; "$ADB" wait-for-device
        until [ "$(sh_ getprop sys.boot_completed)" = 1 ] && [ "$(shell_ui help | grep -c moveTaskToDesk)" != 0 ]; do sleep 1; done
        for _ in 1 2 3 4; do "$ADB" shell "timeout 60 sh -c 'while :; do :; done'" & done > /dev/null 2>&1
        taskbar_round "taskbar-phone-$round" $((round * 2))
    done
}

launcher_state() {
    echo "launcher: $(sh_ 'ps -A -o PID,ETIME,S,NAME | grep nexuslauncher' | paste -sd' ')"
    sh_ dumpsys activity processes | grep -E 'nexuslauncher' | cut -c1-200 | head -8
    timeout 60 "$ADB" logcat -d 2>/dev/null | grep -iE 'taskbar|TouchInteractionService|SystemDecorations|FATAL|ANR in|nexuslauncher|OutOfMemory|leaked' | cut -c1-260 | tail -120
    sh_ dumpsys activity service TouchInteractionService | grep -iE 'taskbar|unlocked|display' | cut -c1-200 | head -60
}

relaunch() {
    title "relaunch: the launcher starts again while a desktop is open"
    local round
    for round in 1 2 3 4 5 6; do
        # shellcheck disable=SC2086
        start_scrcpy "relaunch-$round" $DESKTOP; taskbars 40; launch "$VD_ID" -a android.settings.SETTINGS; sleep 4; windows
        echo "round $round, before: $(sh_ 'ps -A -o PID,ETIME,NAME | grep nexuslauncher' | paste -sd' ')"
        sh_ am force-stop com.google.android.apps.nexuslauncher; sleep 1
        if taskbars 40; then echo "BACK on the same display"; else launcher_state; fi
        sleep 3; echo "after: $(sh_ 'ps -A -o PID,ETIME,NAME | grep nexuslauncher' | paste -sd' ')"; windows; shot "relaunch-$round"
        stop_scrcpy
    done
}

churn() {
    title "churn: one desktop after the other, for a quarter of an hour"
    local number missing=0 begin=$SECONDS first
    for number in $(seq 1 60); do
        [ $((SECONDS - begin)) -lt 840 ] || break
        echo "desktop $number, $((SECONDS - begin)) s, load $(sh_ cat /proc/loadavg | cut -d' ' -f1)"; clear_log
        # The first display is gone after a moment, as on a computer that cannot play sound.
        # shellcheck disable=SC2086
        "$SCRCPY" --no-audio --render-driver=software $DESKTOP > /dev/null 2>&1 &
        first=$!; sleep $((1 + number % 5)); kill -TERM $first; wait $first 2>/dev/null
        # shellcheck disable=SC2086
        start_scrcpy "churn" $DESKTOP > /dev/null
        if taskbars 25; then missing=0; else
            missing=$((missing + 1)); echo "MISSING, $missing times in a row"
            if [ $missing = 1 ]; then launcher_state; shot "churn-$number"; fi
            if [ $missing = 3 ]; then
                echo "remedy, another start of the launcher:"; sh_ am force-stop com.google.android.apps.nexuslauncher
                if taskbars 60; then echo "HEALED on the same display"; else launcher_state; fi
                missing=0
            fi
        fi
        [ $((number % 3)) != 0 ] || launch "$VD_ID" -a android.settings.SETTINGS > /dev/null
        stop_scrcpy > /dev/null
    done
}

# Whether the taskbar can be seen: it is bright, and there is nothing else at the lower edge of the window. xdotool counts the title
# bar twice, so this looks at the upper half of the taskbar.
taskbar_seen() {
    local X Y WIDTH HEIGHT f="$OUT/edge.gray"
    eval "$(xdotool getwindowgeometry --shell "$W" | grep -E '^(X|Y|WIDTH|HEIGHT)=')"
    timeout 20 ffmpeg -v error -y -f x11grab -video_size "$((WIDTH / 2 * 2))x2" -i "$DISPLAY+$X,$((Y + HEIGHT - 34))" -frames:v 1 -vf scale=9:1 -f rawvideo -pix_fmt gray "$f" || return
    [ "$(od -An -v -tu1 "$f" | tr -s ' ' '\n' | awk '$1 > 128' | wc -l)" -ge 5 ]
}
taskbar_window() { sh_ dumpsys window windows | awk -v d="mDisplayId=$VD_ID" '/^ *Window #/ { if (t && m) print b; b = ""; m = 0; t = /Taskbar}/ } { b = b "\n" $0 } $1 == d { m = 1 } END { if (t && m) print b }'; }

wait_seen() { # seconds
    local since=$SECONDS
    while [ $((SECONDS - since)) -lt "$1" ]; do if taskbar_seen; then echo "yes, after $((SECONDS - since)) s"; return 0; fi; sleep 1; done
    echo no; return 1
}
taskbar_facts() {
    taskbar_window | sed -n '/mTouchableInsets/,$p' | grep -E 'touchable region|mHasSurface|Frames:|mLeash|Surface|DrawState|isOnScreen|isVisible|Animation' | cut -c1-240
    echo '    --- insets'; sh_ dumpsys window displays | awk -v d="mDisplayId=$VD_ID" '/^ *Display: mDisplayId=/ { f = $2 == d } f' | sed -n '/InsetsState\|InsetsSourceProvider\|WindowInsetsStateController/,/^$/p' | grep -iE 'navigationBars|ontrolTarget|isLeashReady|mClientVisible|mServerVisible|RequestedVisible|FocusedWin|mFakeControl|mWindowContainer' | cut -c1-260 | head -50
    sh_ dumpsys SurfaceFlinger | grep -E 'Taskbar' | cut -c1-220 | head -20
    echo '    --- launcher'
    sh_ dumpsys activity service TouchInteractionService | grep -E ' (mState|appliedState|mIsStashed|mTaskbarAlpha|isStashedHandleVisible|mSysuiStateFlags|mLastSetBackgroundAlpha)=|lastSetTouchableReason' | cut -c1-260 | sed 's/^[[:space:]]*/    /'
}

# Existing is not enough: on an empty desktop of Android 17.2 the launcher sometimes makes a taskbar and shows nothing of it.
remedy() { # name, what helps?
    if taskbar_seen; then return; fi
    case "$1" in
        pointer) at 900 1078; at 910 1079; sleep 2; echo "    $1 at the lower edge: $(wait_seen 5)"; at 900 400; sleep 4; echo "    and away from it: $(wait_seen 1)" ;;
        home) launch "$VD_ID" -a android.intent.action.MAIN -c android.intent.category.SECONDARY_HOME; echo "    $1: $(wait_seen 8)" ;;
        app) launch "$VD_ID" -a android.settings.SETTINGS; echo "    $1: $(wait_seen 8)" ;;
        launcher) sh_ am force-stop com.google.android.apps.nexuslauncher; echo "    $1: $(wait_seen 20)" ;;
    esac
}
seen() {
    title "seen: whether the taskbar of one desktop after the other can be seen"
    local number begin=$SECONDS bad=0 worse=0 first look since
    sh_ locksettings set-pin 1234; sh_ input keyevent 223; sleep 2; sh_ input keyevent 224; sleep 1; sh_ locksettings clear --old 1234; sh_ wm dismiss-keyguard; sleep 2
    for number in $(seq 1 60); do
        [ $((SECONDS - begin)) -lt 780 ] || break
        # shellcheck disable=SC2086
        "$SCRCPY" --no-audio --render-driver=software $DESKTOP > /dev/null 2>&1 &
        first=$!; sleep $((2 + number % 3)); kill -TERM $first; wait $first 2>/dev/null
        # shellcheck disable=SC2086
        start_scrcpy "seen" $DESKTOP > /dev/null
        look=$(wait_seen 15); echo "desktop $number, $((SECONDS - begin)) s: $(taskbar_there), seen: $look"
        [ "$number" != 1 ] || taskbar_facts
        if [ "$look" = no ]; then bad=$((bad + 1)); taskbar_facts; shot "seen-$number"; for r in pointer home app launcher; do remedy $r; done; fi

        sh_ am force-stop com.google.android.apps.nexuslauncher; sleep 1
        look=$(wait_seen 15); echo "  the launcher started again, seen: $look"
        if [ "$look" = no ]; then
            worse=$((worse + 1)); [ $worse -gt 3 ] || taskbar_facts; [ $worse != 1 ] || shot "seen-$number-launcher"
            case $((number % 3)) in 0) set -- home pointer app ;; 1) set -- pointer home app ;; *) set -- app home pointer ;; esac
            remedy "$1"; remedy "$2"; remedy "$3"; [ $worse -gt 2 ] || taskbar_facts
        else [ $worse -gt 0 ] || taskbar_facts; fi
        sh_ am force-stop com.android.settings
        stop_scrcpy > /dev/null
    done
    echo "invisible: $bad of $((number - 1)), after another start of the launcher $worse"
}
# The same with everything the application does: its arguments, the guardian with its settings, the phone's screen off, and then the
# end of all processes on the computer at once. The picture has got stuck that way, with the taskbar missing from it.
video() { grep -o '[0-9]* fps' "$LOG" | tail -5 | paste -sd' '; }
phone_picture() { # name: the desktop as the phone sees it, without any video
    local id; id=$(sh_ dumpsys SurfaceFlinger --displays | grep -iE '^ *(Virtual )?Display [0-9]+' | grep -i virtual | grep -oE '[0-9]{4,}' | head -1)
    echo "    displays: $(sh_ dumpsys SurfaceFlinger --displays | grep -iE '^ *(Virtual )?Display [0-9]+' | cut -c1-90 | paste -sd';')"
    timeout 20 "$ADB" exec-out screencap -p ${id:+-d "$id"} > "$OUT/$1.png"; print_image "$1" "$OUT/$1.png" 900
}
seen_app() {
    title "seen_app: whether the taskbar can be seen after the application has crashed"
    local number begin=$SECONDS bad=0 look
    sh_ locksettings set-pin 1234; sh_ input keyevent 223; sleep 2; sh_ input keyevent 224; sleep 1; sh_ locksettings clear --old 1234; sh_ wm dismiss-keyguard; sleep 2
    for number in $(seq 1 60); do
        [ $((SECONDS - begin)) -lt 780 ] || break
        HEARD=0; guardian > /dev/null
        for s in "global stay_on_while_plugged_in 7" "secure mirror_built_in_display 0" "secure show_ime_with_hard_keyboard 0" "system peak_refresh_rate 60" "system min_refresh_rate 60"; do echo "set $s" >&9; done; sleep 1
        set -- --new-display=1650x928/160 --vd-desktop-mode --vd-name=PixelDesktopBridge --no-vd-destroy-content --display-ime-policy=local --keep-active --no-power-on --max-fps=60 --video-bit-rate=14M --keyboard=uhid --mouse=sdk --mouse-bind=++++ --flex-display --no-window-aspect-ratio-lock
        "$SCRCPY" --render-driver=software --no-audio "$@" > /dev/null 2>&1 & local first=$!; sleep 4; kill -TERM $first; wait $first 2>/dev/null
        start_scrcpy "seen" "$@" > /dev/null
        look=$(wait_seen 20); echo "desktop $number, $((SECONDS - begin)) s: $(taskbar_there), seen: $look, video: $(video)"
        if [ "$look" = no ]; then
            bad=$((bad + 1)); [ $bad -gt 4 ] || { taskbar_facts; shot "seen-$number"; phone_picture "phone-$number"; date +%T; sh_ date +%T; shot "seen-$number-then"; }
            sleep 20; echo "    20 s later: $(wait_seen 1), video: $(video)"
            at 700 400; at 720 410; echo "    the pointer moves: $(wait_seen 4), video: $(video)"
            launch "$VD_ID" -a android.settings.SETTINGS; echo "    an app opens: $(wait_seen 8), video: $(video)"; [ $bad -gt 4 ] || shot "seen-$number-app"
            sh_ cmd display power-off 0 > /dev/null; sleep 1; sh_ cmd display power-reset 0 > /dev/null; echo "    the phone's screen off and on: $(wait_seen 5)"
        fi
        [ $((number % 2)) != 0 ] || { launch "$VD_ID" -a android.settings.SETTINGS > /dev/null; sleep 2; }
        echo "panel off" >&9; sleep 4
        kill -KILL "$SCRCPY_PID" "$GUARDIAN_PID" "$PINGER"; wait "$SCRCPY_PID" "$GUARDIAN_PID" "$PINGER" 2>/dev/null; SCRCPY_PID=; exec 9>&-; rm -f "$OUT/guardian.in"
        sleep $((3 + number % 4)); sh_ am force-stop com.android.settings
    done
    echo "invisible: $bad of $((number - 1))"
}

# Android skips a display that asks for fewer pictures than the phone's screen shows. By its source it could forget on the way what has
# changed on it. This has not been seen, not even with a display that asked for 30 while the screen showed 60.
skipped() {
    title "skipped: whether the taskbar can be seen when the phone's screen shows more pictures than the desktop asks for"
    local number begin=$SECONDS look fps; declare -A bad=() all=()
    sh_ settings put system peak_refresh_rate 120; sh_ settings put system min_refresh_rate 120; sleep 3
    echo "the phone's screen: $(sh_ cmd display get-displays | grep -oE 'renderFrameRate [0-9.]+' | head -1)"
    for number in $(seq 1 60); do
        [ $((SECONDS - begin)) -lt 720 ] || break
        case $((number % 3)) in 0) fps=30 ;; 1) fps=60 ;; *) fps=120 ;; esac
        # shellcheck disable=SC2086
        start_scrcpy "skipped" $DESKTOP --max-fps=$fps > /dev/null
        look=$(wait_seen 12); all[$fps]=$((${all[$fps]:-0} + 1))
        echo "desktop $number, $fps pictures: $(taskbar_there), seen: $look, $(sh_ dumpsys display | grep -oE 'mRequestedRefreshRate=[0-9.]+' | sort -u | paste -sd' '), video: $(video)"
        if [ "$look" = no ]; then bad[$fps]=$((${bad[$fps]:-0} + 1)); [ "${bad[$fps]}" -gt 1 ] || { shot "skipped-$number"; phone_picture "skipped-phone-$number"; }; fi
        stop_scrcpy > /dev/null
    done
    sh_ settings delete system peak_refresh_rate; sh_ settings delete system min_refresh_rate
    for fps in 30 60 120; do echo "invisible with $fps: ${bad[$fps]:-0} of ${all[$fps]:-0}"; done
}

flex() {
    title "flex: the desktop follows the size of the client window"
    start_scrcpy flex --new-display=1600x900/$DPI --vd-desktop-mode --vd-name=PixelDesktopBridge --stay-awake --flex-display
    apps "$VD_ID" > /dev/null; sh_ wm size -d "$VD_ID"; shot flex-start
    for size in "1280 720" "2000 1100" "1100 1000"; do
        # shellcheck disable=SC2086
        xdotool windowsize "$W" $size; sleep 4; echo "window $(xdotool getwindowgeometry "$W" | tail -1) -> $(sh_ wm size -d "$VD_ID")"; windows
    done
    shot flex-end
    stop_scrcpy
}

surroundings() { # what decides whether this is a desktop: size, density, taskbar, title bars
    echo "$(sh_ wm size -d "$VD_ID" | tail -1), $(sh_ wm density -d "$VD_ID" | paste -sd' ')"
    windows | grep "display $VD_ID "
    sh_ dumpsys window windows | awk -v d="mDisplayId=$VD_ID" '/^ *Window #/ { w = $0; sub(/.*u0 /, "", w); sub(/}:.*/, "", w) }
        $1 == d && w ~ /[Tt]askbar|[Nn]av/ { s = 1; n = w } /^ *mFrame|^ *Frames:/ && s { print "  bar: " n " " $0; s = 0 }' | cut -c1-160
}

small() {
    title "small: does the desktop stay one in a small window?"
    local server mode size
    for server in "$SCRCPY_DIR/scrcpy-server" "$SCRCPY_SERVER_PATH"; do for mode in gestural threebutton; do
        title "server $server, navigation $mode"
        sh_ cmd overlay enable-exclusive --category com.android.internal.systemui.navbar.$mode; sleep 4
        SCRCPY_SERVER_PATH=$server start_scrcpy small --new-display=1600x900/200 --vd-desktop-mode --vd-name=PixelDesktopBridge --stay-awake --flex-display
        launch "$VD_ID" -n com.android.settings/.Settings; sleep 4; launch "$VD_ID" -a android.settings.APP_SEARCH_SETTINGS; sleep 3
        surroundings; shot "small-$mode-start"
        for size in "1300 760" "1300 749" "1200 700" "900 500" "600 400" "1600 900"; do
            # shellcheck disable=SC2086
            xdotool windowsize "$W" $size; sleep 7; echo "--- window $size"; surroundings
            case $size in "1200 700"|"900 500"|"1600 900") shot "small-$mode-${size% *}" ;; esac
        done
        echo "--- another scale, chosen on the computer, and a small window again"
        sh_ wm density 160 -d "$VD_ID"; sleep 4; surroundings
        xdotool windowsize "$W" 900 500; sleep 7; surroundings
        stop_scrcpy
    done; done
    sh_ cmd overlay enable-exclusive --category com.android.internal.systemui.navbar.gestural
}

aligned() {
    title "aligned: a phone whose encoder wants multiples of 16, like a Pixel's. Do clicks hit?"
    local size l t r b x y WIDTH HEIGHT width height
    in_window() { echo "$(($1 * WIDTH / width)) $(($2 * HEIGHT / height))"; } # from the desktop to the window, which can be a bit larger
    start_scrcpy aligned --new-display=1650x842/200 --vd-desktop-mode --vd-name=PixelDesktopBridge --stay-awake --flex-display --min-size-alignment=16 --mouse=sdk --mouse-bind=++++
    for size in "" "1501 807" "1203 651" "905 503" "1707 1001"; do
        # shellcheck disable=SC2086
        [ -z "$size" ] || { xdotool windowsize "$W" $size; sleep 6; }
        eval "$(xdotool getwindowgeometry --shell "$W" | grep -E '^(WIDTH|HEIGHT)=')"
        echo "--- asked for '${size:-1650 842}': window ${WIDTH}x$HEIGHT, desktop $(sh_ wm size -d "$VD_ID" | tail -1), $(sh_ wm density -d "$VD_ID" | tail -1)"
        IFS=x read -r width height <<< "$(sh_ wm size -d "$VD_ID" | sed -n 's/.*: //p' | tail -1)"
        launch "$VD_ID" -n com.android.settings/.Settings > /dev/null; await_window com.android.settings
        read -r l t r b <<< "$(edges "$(bounds_of com.android.settings)")"; echo "window of the app: $l $t $r $b"
        # shellcheck disable=SC2046
        drag $(in_window $(((l + r) / 2)) $((t + 14))) $(in_window $(((l + r) / 2 - 40)) $((t + 34)))
        read -r x y r b <<< "$(edges "$(bounds_of com.android.settings)")"; echo "dragged by -40, 20: $x $y $r $b (moved $((x - l)), $((y - t)))"
        # shellcheck disable=SC2046
        drag $(in_window $((r + 2)) $(((y + b) / 2))) $(in_window $((r - 98)) $(((y + b) / 2)))
        read -r l t r b <<< "$(edges "$(bounds_of com.android.settings)")"; echo "right edge dragged by -100: $l $t $r $b"
        shot "aligned-$WIDTH"
        # shellcheck disable=SC2046
        click $(in_window $((r - 20)) $((t + 14))); sleep 2; echo "after a click on the X: $(windows | grep -c 'com.android.settings/') windows"
    done
    grep -E 'ERROR|WARN|error' "$LOG" | head; stop_scrcpy
}

sizes() {
    title "sizes: every resolution that the application offers"
    local size width height l t r b x y moved WIDTH HEIGHT
    for size in 1280x720/160 1920x1080/160 2560x1440/160 3840x2160/240; do
        title "$size"
        start_scrcpy "size-${size%x*}" --new-display=$size --vd-desktop-mode --vd-name=PixelDesktopBridge --stay-awake
        [ -n "$VD_ID" ] && [ -n "$W" ] || { tail -20 "$LOG"; stop_scrcpy; continue; }
        sh_ cmd display get-displays | grep -E "^Display id $VD_ID" | grep -oE 'real [0-9]+ x [0-9]+|density [0-9]+' | paste -sd' '
        grep -hE 'Texture:|Retrying|ERROR|WARN' "$LOG" | head -5
        launch "$VD_ID" -n com.android.settings/.Settings; await_window com.android.settings; windows
        # The window is smaller than a large desktop, so its picture is scaled. Does the pointer still hit?
        eval "$(xdotool getwindowgeometry --shell "$W" | grep -E '^(WIDTH|HEIGHT)=')"
        width=${size%x*}; height=${size#*x}; height=${height%/*}
        echo "window: ${WIDTH}x$HEIGHT, proportions $((WIDTH * 1000 / HEIGHT)) for $((width * 1000 / height)) (x 1000)"
        read -r l t r b <<< "$(edges "$(bounds_of com.android.settings)")"
        x=$(((l + r) / 2 * WIDTH / width)); y=$(((t + 20 * ${size#*/} / 160) * HEIGHT / height))
        drag $x $y $((x - 60)) $((y + 45))
        read -r moved _ <<< "$(edges "$(bounds_of com.android.settings)")"
        echo "dragged by -60 pixels of the window = $((-60 * width / WIDTH)) of the desktop: moved by $((moved - l))"
        shot "size-$width"; grep -i fps "$LOG" | tail -2
        stop_scrcpy
    done
}

restart_phone() {
    "$ADB" reboot; sleep 5; timeout 240 "$ADB" wait-for-device
    for _ in $(seq 1 120); do [ "$(sh_ getprop sys.boot_completed)" = 1 ] && break; sleep 2; done; sleep 20
    sh_ input keyevent 82; sh_ wm dismiss-keyguard; sleep 3
}
# What a version of Android before 17 can do with a virtual display.
older() {
    title "older: is there a native desktop on a virtual display?"
    device; local way
    sh_ cmd window help | grep -iE 'windowing|freeform|desktop|display' | head -30
    sh_ dumpsys activity service SystemUIService WMShell help | grep -iE 'desktop|freeform' | head -20
    sh_ settings list global | grep -iE 'desktop|freeform|force_'; sh_ getprop | grep -iE 'desktop|freeform' | head -20
    sh_ "pm list features; cmd device_config list 2> /dev/null; cmd aconfig_flags list 2> /dev/null" | grep -iE 'desktop|connected_display|freeform' | cut -c1-140 | head -90
    try_ways() {
        local way
        for way in "--vd-desktop-mode" ""; do
            title "$1, scrcpy ${way:-with an ordinary display}"; clear_log
            # shellcheck disable=SC2086
            start_scrcpy "older-$2" --new-display=$SIZE/$DPI $way --stay-awake
            [ -n "$VD_ID" ] || { tail -5 "$LOG"; stop_scrcpy; continue; }
            apps "$VD_ID" | tail -3; sleep 2; windows; taskbar_there; sh_ dumpsys display | grep -oE 'FLAG_[A-Z_]+' | sort | uniq -c | sort -rn | head -40 | paste -sd' '
            sh_ wm get-display-windowing-mode -d "$VD_ID" 2>&1 | head -2; desk_log 12; shot "older-$2"
            if [ -z "$way" ]; then
                title "$1, the ordinary display told to have floating windows"
                sh_ cmd window set-display-windowing-mode -d "$VD_ID" 5 2>&1 | head -4; sh_ cmd window get-display-windowing-mode -d "$VD_ID"; sleep 3
                apps "$VD_ID" | tail -3; sleep 2; windows; taskbar_there; shot "older-$2-freeform"
            fi
            stop_scrcpy
        done
    }
    # Which single switch is needed? Google's own developer options set the same ones.
    sh_ settings put global enable_freeform_support 0; try_ways "as it comes" plain
    if [ "$(sh_ cmd overlay lookup android android:bool/config_isDesktopModeSupported)" = true ]; then
        for way in "settings put global override_desktop_experience_features 1" "setprop persist.wm.debug.desktop_experience_devopts 1" "settings put global enable_freeform_support 1"; do
            title "and now: $way"; sh_ "$way"; echo "exit: $?"; restart_phone; try_ways "with $way" "with-$(echo "$way" | cksum | cut -c1-4)"
        done
        return
    fi
    for way in enable_freeform_support force_resizable_activities force_desktop_mode_on_external_displays override_desktop_mode_features override_desktop_experience_features; do sh_ settings put global $way 1; done
    sh_ setprop persist.wm.debug.desktop_experience_devopts 1; sh_ setprop persist.wm.debug.desktop_mode 1
    restart_phone; sh_ getprop | grep -iE 'desktop|freeform' | head
    try_ways "with every developer option for a desktop" options
}
# Android 16's updates know desktops, but not for the displays that programs create. Is Android's own simulated display an alternative?
simulated() {
    title "simulated"
    sh_ settings put global override_desktop_experience_features 1; sh_ settings put global enable_freeform_support 1; restart_phone; clear_log
    sh_ "settings put global overlay_display_devices '$SIZE/$DPI'"; sleep 6
    VD_ID=$(sh_ dumpsys activity containers | sed -n 's/.*Display \([1-9][0-9]*\) name=.*/\1/p' | head -1); echo "display $VD_ID"
    sh_ cmd display get-displays | cut -c1-900; desk_log 12
    [ -n "$VD_ID" ] || return
    local id=$VD_ID; start_scrcpy simulated --display-id="$id" --mouse=sdk --keyboard=uhid; VD_ID=$id
    sleep 3; shot simulated-empty; taskbar_there; sh_ wm get-display-windowing-mode -d "$VD_ID"
    apps "$VD_ID" | tail -3; sleep 2; windows; desk_log 8; shot simulated-apps; phone_shot simulated-phone
    sh_ settings put system screen_off_timeout 2147483647; sh_ cmd display power-off 0; sleep 4; echo "panel: $(built_in)"
    launch "$VD_ID" -a android.settings.WIFI_SETTINGS; sleep 4; shot simulated-panel-off; sh_ cmd display power-reset 0
    stop_scrcpy; windows; sh_ settings delete global overlay_display_devices; sleep 4; windows
    "$ADB" logcat -d | grep -E 'FATAL|AndroidRuntime' -A6 | cut -c1-200 | tail -30
}

# Runs one of our own helpers the way the application does: its jar is in place, commands come through a pipe.
helper() { # name, class, arguments...
    local name=$1; shift
    "$ADB" push "$SCRCPY_SERVER_PATH" "/data/local/tmp/pdb-$name.jar" > /dev/null
    rm -f "$OUT/$name.in"; mkfifo "$OUT/$name.in"; : > "$OUT/$name.log"
    "$ADB" shell -T "CLASSPATH=/data/local/tmp/pdb-$name.jar app_process / com.genymobile.scrcpy.$*" < "$OUT/$name.in" >> "$OUT/$name.log" 2>&1 & HELPER=$!
}
said() { # name, pattern: waits for it
    for _ in $(seq 1 60); do grep -qE "$2" "$OUT/$1.log" && break; sleep 0.5; done
    grep -vE '^part ' "$OUT/$1.log" | tail -"${3:-1}" | cut -c1-250
}
colour_at() { # picture, x, y
    ffmpeg -v error -i "$OUT/$1.png" -vf "format=rgb24,crop=1:1:$2:$3" -frames:v 1 -f rawvideo - | od -An -tu1 | xargs
}
layers() { # what: the areas of Android's window manager with the numbers of their layers. A new number means that Android has replaced one.
    echo "layers, $1:"; sh_ dumpsys SurfaceFlinger --frontend | sed -n '/^Layer Hierarchy/,/^Offscreen/p' | grep -E 'Display [0-9]+ name|WindowedMagn|Leaf:|TaskDisplayArea|PixelDesktopBridge w' | grep -v BBQ | sed -E 's/ (alpha|pid|opaque)=.*//' | cut -c1-120
}
# The desktop has a wallpaper of its own: neither may change the other.
wallpaper() {
    title "wallpaper"
    local platform tools dir id facts='dumpsys wallpaper | grep -E "mId=|mAllowBackup|mWallpaperComponent|mCropHint|name=" | sort | md5sum'
    platform=$(find "$ANDROID_HOME/platforms" -maxdepth 1 -name 'android-3*' | sort -V | tail -1)
    tools=$(find "$ANDROID_HOME/build-tools" -mindepth 1 -maxdepth 1 | sort -V | tail -1); dir=$(mktemp -d)
    javac -nowarn -source 11 -target 11 -cp "$platform/android.jar" -d "$dir" "$HERE/PhonePicture.java" "$HERE/Shell.java" 2>&1 | grep -i error
    "$tools/d8" --lib "$platform/android.jar" --output "$dir/picture.jar" "$dir"/*.class || return
    "$ADB" push "$dir/picture.jar" /data/local/tmp/picture.jar > /dev/null
    local picture="CLASSPATH=/data/local/tmp/picture.jar app_process / PhonePicture"

    title "the pictures of the phone"
    sh_ mkdir -p /sdcard/DCIM/Camera; sh_ "$picture save /sdcard/DCIM/Camera/red.png 200 30 40"; sh_ "$picture save '/sdcard/DCIM/Camera/Größe 1.jpg' 40 60 200"
    sh_ "content call --uri content://media --method scan_volume --arg external_primary" | cut -c1-120; sleep 3
    helper gallery Gallery; exec 8> "$OUT/gallery.in"; said gallery ready
    echo "list 0 10" >&8; said gallery '^(ok|error) ' 12
    id=$(awk '$1 == "picture" && $3 == 3000 { print $2 }' "$OUT/gallery.log" | tail -1)
    echo "small $id" >&8; said gallery '^(ok small|error)'; echo "small 999999999" >&8; said gallery '^error'
    : > "$OUT/large.log"; echo "large $id" >&8; said gallery '^ok large'
    sed -n '/^error/,/^ok large/{s/^part //p}' "$OUT/gallery.log" | base64 -d > "$OUT/large.jpg"; ffprobe -v error -show_entries stream=codec_name,width,height -of csv=p=0 "$OUT/large.jpg"
    exec 8>&-; wait "$HELPER"; echo "the helper has ended with $?; left on the phone: $(sh_ 'ls /data/local/tmp | grep pdb-' | xargs)"

    title "the wallpaper of the desktop"
    sh_ "$picture phone 20 160 60"; sleep 3; sh_ dumpsys wallpaper | head -40 | cut -c1-160
    start_scrcpy wallpaper $DESKTOP
    phone_picture before; echo "before: desktop $(colour_at before 960 300)"
    local before; before=$(sh_ "$facts")
    layers "before"; clear_log; helper wallpaper DesktopWallpaper "$VD_ID"; exec 8> "$OUT/wallpaper.in"; said wallpaper '^(ready|error)' 5
    echo "picture $(base64 -w0 "$OUT/large.jpg")" >&8; said wallpaper '^(ok|error)' 5; sleep 1
    phone_picture own; echo "with its own: desktop $(colour_at own 960 300)"; layers "with its own"
    echo "Android's own wallpaper: $before -> $(sh_ "$facts")"
    phone_shot phone; echo "the phone: $(colour_at phone 360 500)"
    launch "$VD_ID" -a android.settings.SETTINGS; sleep 4; phone_picture app; echo "beside the app: $(colour_at app 100 300), in it: $(colour_at app 960 500)"
    sh_ "$picture phone 150 20 160"; sleep 4
    phone_picture changed; echo "the phone has another one now: desktop $(colour_at changed 100 300)"; phone_shot phone2; echo "the phone: $(colour_at phone2 360 500)"
    sh_ settings put system screen_off_timeout 2147483647; sh_ cmd display power-off 0; sleep 3; phone_picture off; echo "panel off: desktop $(colour_at off 100 300)"; sh_ cmd display power-reset 0
    echo "nonsense" >&8; said wallpaper '^error'; echo "picture AAAA" >&8; sleep 1; said wallpaper '^error.*picture'
    sh_ wm size 1600x900 -d "$VD_ID"; sleep 3; phone_picture small; echo "another size: desktop $(colour_at small 60 300)"; sh_ wm size reset -d "$VD_ID"; sleep 2
    "$ADB" logcat -d | grep -E 'DisplayArea|FATAL|AndroidRuntime' | cut -c1-200 | tail -12
    # Android's system UI can restart at any time. It takes its areas back, and the wallpaper has to stay.
    local ui; ui=$(sh_ pidof com.android.systemui); sh_ su 0 kill "$ui"; sleep 25
    echo "the system UI was $ui and is $(sh_ pidof com.android.systemui)"; phone_picture restarted; echo "after its restart: desktop $(colour_at restarted 100 300)"; layers "after its restart"
    exec 8>&-; wait "$HELPER"; echo "the helper has ended with $?"; sleep 2; layers "afterwards"
    phone_picture after; echo "afterwards: desktop $(colour_at after 100 300)"; taskbar_there; phone_shot phone3; echo "the phone: $(colour_at phone3 360 500)"
    echo "left on the phone: $(sh_ 'ls /data/local/tmp | grep pdb-' | xargs)"; stop_scrcpy
}

# Puts windows back with the part of the application that does it, before and after a restart of the phone.
workspace() {
    title "workspace"
    local settings clock line
    settings=com.android.settings; clock=com.google.android.deskclock
    place() { : > "$OUT/workspace.log"; echo "place $VD_ID $*" >&8; said workspace '^(ok|error)' | cut -c1-160; sleep 5; windows | awk -v d="$VD_ID" '$2 == d'
        [ -n "$(task_of "$2")" ] && return
        echo "$2 is not there:"; windows | awk -v d="$VD_ID" '$2 != d'
        "$ADB" logcat -d -t 3000 | grep -E "$2|START u0|ActivityTaskManager|AndroidRuntime|ShellDesktopMode" | cut -c1-330 | tail -40; }
    task_of() { windows | awk -v d="$VD_ID" -v app="$1" '$2 == d && $3 == "task" && index($0, app) { print $4; exit }'; }
    start_scrcpy workspace $DESKTOP; launch "$VD_ID" -a android.settings.SETTINGS; sleep 5; launch "$VD_ID" -a android.intent.action.SHOW_ALARMS; sleep 5; windows
    settings_task=$(task_of $settings); clock_task=$(task_of $clock); stop_scrcpy; sleep 3
    for round in "a new desktop" "the phone was restarted"; do
        title "$round"
        if [ "$round" = "the phone was restarted" ]; then
            stop_scrcpy; restart_phone
            # On a computer that cannot play sound, the first desktop is closed at once and opened again.
            start_scrcpy workspace $DESKTOP; stop_scrcpy
        fi
        start_scrcpy workspace $DESKTOP; echo "what Android has put there by itself:"; windows | awk -v d="$VD_ID" '$2 == d'
        helper workspace Workspace; exec 8> "$OUT/workspace.in"; said workspace '^(ready|error)'
        echo "-- Settings, 200,120 to 1100,820"; place "$settings_task" $settings 5 200 120 1100 820
        echo "-- Clock, 700,200 to 1500,900"; place "$clock_task" $clock 5 700 200 1500 900
        # Android may refuse to bring a window back that the app opens by itself, and still say that it did. The application looks, and then does this.
        [ -n "$(task_of $clock)" ] || { echo "-- Clock, opened like from the list of apps"; place 0 $clock 5 700 200 1500 900; }
        echo "-- Settings once more, as if its task were gone"; place 999999 $settings 5 300 150 1300 850
        echo "-- an app that is not installed"; place 0 com.example.missing 5 0 0 500 500
        # Android sometimes gives a window that it brings back a place of its own. Then it has to be told once more.
        echo "-- Contacts, there and back in another desktop"
        for permission in READ_CONTACTS WRITE_CONTACTS GET_ACCOUNTS READ_PHONE_STATE CALL_PHONE POST_NOTIFICATIONS; do sh_ pm grant com.google.android.contacts "android.permission.$permission" 2>/dev/null || true; done
        shot "workspace-placed-${round##* }"
        launch "$VD_ID" -a android.intent.action.MAIN -c android.intent.category.APP_CONTACTS; sleep 7; contacts=$(task_of com.google.android.contacts); windows | awk -v d="$VD_ID" '$2 == d'
        resize() { : > "$OUT/workspace.log"; echo "resize $*" >&8; said workspace '^(ok|error)' | cut -c1-160; sleep 3; echo "after a resize to $*:"; windows | awk -v d="$VD_ID" '$2 == d'; }
        echo "-- over the edge of the desktop, which Android's own command refuses:"; sh_ am task resize "$contacts" -90 151 1098 819; resize "$contacts" -90 151 1098 819
        resize "$contacts" 141 151 1329 819; echo "after a resize:"; windows | awk -v d="$VD_ID" '$2 == d'; shot "workspace-resized-${round##* }"
        exec 8>&-; wait "$HELPER"; stop_scrcpy; sleep 3; "$ADB" logcat -c
        start_scrcpy workspace $DESKTOP; echo "what Android has put there by itself:"; windows | awk -v d="$VD_ID" '$2 == d'
        helper workspace Workspace; exec 8> "$OUT/workspace.in"; said workspace '^(ready|error)'
        place "$contacts" com.google.android.contacts 5 141 151 1329 819
        "$ADB" logcat -d | grep -E "LaunchParamsModifier|START u0" | grep contacts | cut -c1-1500 | tail -8
        resize "$(task_of com.google.android.contacts)" 141 151 1329 819
        for line in "place" "place 0 0 $settings 5 0 0 1 x" "delete everything"; do : > "$OUT/workspace.log"; echo "$line" >&8; said workspace '^(ok|error)'; done
        shot "workspace-${round##* }"; exec 8>&-; wait "$HELPER"; echo "the helper has ended with $?"
        echo "left on the phone: $(sh_ 'ls /data/local/tmp | grep pdb-' | xargs)"
    done
    stop_scrcpy; home_beside_a_question
}

# While Android says that an app isn't responding, the home button means "Close app". Opening the home screen must not.
home_beside_a_question() {
    title "the home screen while an app isn't responding"
    local app=com.google.android.contacts way before asked
    for way in "am start --display 0 -a android.intent.action.MAIN -c android.intent.category.HOME" "input keyboard -d 0 keyevent 3"; do
        sh_ input keyevent 224; sh_ wm dismiss-keyguard; sh_ am force-stop $app; sleep 2
        sh_ am start --display 0 -a android.intent.action.MAIN -c android.intent.category.APP_CONTACTS > /dev/null; sleep 12
        before=$(sh_ pidof $app); sh_ su 0 kill -STOP "$before"
        asked=0
        for _ in $(seq 1 12); do
            sh_ input tap 360 640; sleep 5
            sh_ dumpsys window windows | grep -q 'Application Not Responding' && { asked=1; break; }
        done
        sh_ "$way"; sleep 5; sh_ su 0 kill -CONT "$before" 2>/dev/null; sleep 5
        echo "Android has asked: $asked. After '$way': the app was $before and is $(sh_ pidof $app)"
        sh_ "logcat -d -b events,system | grep -E 'am_anr|user request after error' | cut -c1-200 | tail -4"
    done
    sh_ am force-stop $app
}

record() { # name: records what the computer plays for 5 s
    timeout 5 parec --device=probe.monitor --format=s16le --rate=48000 --channels=1 > "$OUT/$1.raw"
    python3 -I "$HERE/loudness.py" "$OUT/$1.raw" 2>&1; rm -f "$OUT/$1.raw"
}

volume() { sh_ dumpsys audio | sed -n '/^- STREAM_MUSIC:/,/^- STREAM_ALARM/p' | grep -E 'streamVolume|Current|Devices' | sed 's/^ *//' | paste -sd' ' | cut -c1-300; }

# An emulator only has a loudspeaker. Gives this one an earpiece and a socket for headphones, until it is started again.
add_socket() {
    local xml=/vendor/etc/primary_audio_policy_configuration.xml
    "$ADB" pull $xml "$OUT/audio.xml" > /dev/null
    python3 -I - "$OUT/audio.xml" <<'PYTHON'
import re, sys
text = open(sys.argv[1]).read()
port = re.search(r'<devicePort tagName="Speaker"[^>]*?(/>|>.*?</devicePort>)', text, re.S).group(0)
route = re.search(r'<route [^>]*sink="Speaker"[^>]*/>', text, re.S).group(0)
for name, kind in ("Earpiece", "EARPIECE"), ("Headset", "WIRED_HEADSET"):
    text = text.replace(port, port + "\n" + port.replace("Speaker", name).replace("OUT_SPEAKER", "OUT_" + kind), 1)
    text = text.replace(route, route + "\n" + route.replace("Speaker", name), 1)
text = text.replace("<item>Speaker</item>", "<item>Speaker</item><item>Earpiece</item>", 1)
open(sys.argv[1], "w").write(text)
PYTHON
    "$ADB" root > /dev/null; sleep 3; "$ADB" wait-for-device; "$ADB" push "$OUT/audio.xml" /data/local/tmp/audio.xml > /dev/null
    sh_ "chmod 644 /data/local/tmp/audio.xml; chcon u:object_r:vendor_configs_file:s0 /data/local/tmp/audio.xml; nsenter -t 1 -m -- mount --bind /data/local/tmp/audio.xml $xml"
    sh_ "for s in \$(getprop | sed -n 's/^\\[init.svc.\\(.*audio.*\\)\\]: \\[running\\]/\\1/p'); do echo restarted \$s; setprop ctl.restart \$s; done"
    "$ADB" unroot > /dev/null; sleep 5; "$ADB" wait-for-device
    sh_ dumpsys media.audio_policy | grep -oE 'AUDIO_DEVICE_OUT_[A-Z_]+' | sort -u | paste -sd' '
}
sound() {
    add_socket
    title "sound: a tone of 1000 Hz on the phone, recorded on the computer"
    pulseaudio --start --exit-idle-time=-1 2>&1 | tail -2; sleep 2
    pactl load-module module-null-sink sink_name=probe > /dev/null && pactl set-default-sink probe
    local platform tools dir mode player
    platform=$(find "$ANDROID_HOME/platforms" -maxdepth 1 -name 'android-3*' | sort -V | tail -1)
    tools=$(find "$ANDROID_HOME/build-tools" -mindepth 1 -maxdepth 1 | sort -V | tail -1); dir=$(mktemp -d)
    javac -nowarn -source 11 -target 11 -cp "$platform/android.jar" -d "$dir" "$HERE/Tone.java" "$HERE/Devices.java" "$HERE/Call.java" "$HERE/Shell.java" 2>&1 | grep -i error
    "$tools/d8" --lib "$platform/android.jar" --output "$dir/tone.jar" "$dir"/*.class || return
    "$ADB" push "$dir/tone.jar" /data/local/tmp/tone.jar > /dev/null
    echo "volume at first: $(volume)"
    sh_ dumpsys audio | sed -n '/^- STREAM_MUSIC:/,/^- STREAM_ALARM/p'
    echo "largest volume: $(sh_ cmd audio get-max-volume 3)"
    # What the application does before it takes the sound over: 32768 is Android's number for the output to a computer.
    echo "for the computer: $(sh_ 'cmd audio set-device-volume 3 15 32768; echo "exit=$?"' | paste -sd' ')"
    echo "volume after that: $(volume)"
    for mode in "--audio-source=output" "--audio-source=playback --audio-dup" "--no-audio"; do
        title "$mode"
        # shellcheck disable=SC2086
        SOUND=$mode start_scrcpy sound $DESKTOP
        grep -iE 'audio|demuxer' "$LOG" | head -6
        echo "before the tone: $(record sound)"
        sh_ "CLASSPATH=/data/local/tmp/tone.jar app_process / Tone 14" > "$OUT/tone.log" & player=$!
        sleep 4; echo "during the tone: $(record sound)"
        echo "volume: $(volume)"
        # What the shortcut of the client's window does: the volume keys apply to the output that is in use now.
        for _ in $(seq 1 15); do sh_ input keyevent 24; done; echo "volume turned up: $(volume)"
        wait $player; sh_ "CLASSPATH=/data/local/tmp/tone.jar app_process / Tone 9" > /dev/null & player=$!
        sleep 3; echo "during another tone: $(record sound)"
        wait $player; sort "$OUT/tone.log" | uniq -c | head -8; sleep 2
        echo "after the tone:  $(record sound)"
        stop_scrcpy
    done
    title "headphones at the phone come first"
    local kind number devices="CLASSPATH=/data/local/tmp/tone.jar app_process / Devices"
    echo "at first: $(sh_ "$devices" | tail -1)"
    # shellcheck disable=SC2086
    SOUND=--audio-source=output start_scrcpy sound $DESKTOP
    for kind in "wired headset 0x4"; do
        number=${kind##* }; echo "${kind% *}:"
        sh_ "CLASSPATH=/data/local/tmp/tone.jar app_process / Tone 32" > /dev/null & player=$!
        sleep 3; echo "  before:            $(record sound)"
        echo "  $(sh_ "$devices $number true" | tail -1)"; sleep 1
        echo "  while connected:   $(record sound)"; echo "  $(volume)"
        echo "  $(sh_ "$devices $number false" | tail -1)"; sleep 1
        echo "  after:             $(record sound)"; wait $player
    done
    grep 'Sound:' "$LOG"; stop_scrcpy
    sh_ "$devices 0x4 true" > /dev/null
    # shellcheck disable=SC2086
    SOUND=--audio-source=output start_scrcpy sound $DESKTOP
    sh_ "CLASSPATH=/data/local/tmp/tone.jar app_process / Tone 18" > /dev/null & player=$!
    sleep 3; echo "connected before the desktop: $(record sound)"; sh_ "$devices 0x4 false" > /dev/null; sleep 1; echo "then no longer: $(record sound)"
    wait $player; grep 'Sound:' "$LOG"; stop_scrcpy

    title "a call of 400 Hz while a video plays 1000 Hz"
    local connected call
    for mode in "--audio-source=output" "--audio-source=output --audio-codec-options=pixeldesktopbridge-keep-sound=1"; do
        # shellcheck disable=SC2086
        SOUND=$mode start_scrcpy sound $DESKTOP
        for connected in "" 0x4; do
            [ -z "$connected" ] || echo "$(sh_ "$devices $connected true" | tail -1)"
            for call in 0 1 2; do # 1 is the earpiece, 2 the loudspeaker, 0 whatever Android chooses
                sh_ "CLASSPATH=/data/local/tmp/tone.jar app_process / Call 16 $call" > "$OUT/call.log" & local caller=$!; sleep 3
                sh_ "CLASSPATH=/data/local/tmp/tone.jar app_process / Tone 11" > "$OUT/tone.log" & player=$!; sleep 3
                echo "$mode, connected: ${connected:-nothing}, the call is moved to ${call/#0/nothing}: the computer plays: $(record sound)"
                wait $caller $player; echo "  the video is heard on: $(grep heard "$OUT/tone.log" | uniq -c | xargs)"; sed 's/^/  /' "$OUT/call.log" | tail -4
                [ -n "${asked:-}" ] || { asked=yes; "$ADB" logcat -d | grep -E 'AudioTrack|AudioFlinger|AudioPolicy|AudioAttributes' | grep -E ' [EW] ' | cut -c1-220 | tail -8; }
            done
            [ -z "$connected" ] || sh_ "$devices $connected false" > /dev/null
        done
        # A call that begins while the video is playing.
        sh_ "CLASSPATH=/data/local/tmp/tone.jar app_process / Tone 25" > "$OUT/tone.log" & player=$!; sleep 3; echo "before the call: $(record sound)"
        sh_ "CLASSPATH=/data/local/tmp/tone.jar app_process / Call 8 1" > "$OUT/call.log" & caller=$!; sleep 3; echo "during it: $(record sound)"
        wait $caller; echo "after it: $(record sound)"; wait $player; echo "the video was heard on: $(grep heard "$OUT/tone.log" | uniq -c | xargs)"
        grep 'Sound:' "$LOG"; stop_scrcpy
    done
    sh_ rm /data/local/tmp/tone.jar
}

keep() {
    title "keep: windows that are open when the connection breaks"
    # shellcheck disable=SC2086
    start_scrcpy keep $DESKTOP --no-vd-destroy-content
    launch "$VD_ID" -a android.settings.APP_SEARCH_SETTINGS; sleep 4; click 960 540; xdotool type --delay 60 "unsaved"; sleep 1
    launch "$VD_ID" -a android.intent.action.SHOW_ALARMS; sleep 4; echo "during:"; windows
    kill -KILL "$SCRCPY_PID"; wait "$SCRCPY_PID" 2>/dev/null; SCRCPY_PID=; sleep 5
    echo "after:"; windows
    title "next session: Android's window shell puts them back into the desk"
    # shellcheck disable=SC2086
    start_scrcpy keep2 $DESKTOP --no-vd-destroy-content; windows
    local desk; desk=$(windows | awk '$3 == "desk" { print $4; exit }')
    echo "active desk: $(shell_ui getActiveDeskId "$VD_ID")"
    for task in $(windows | awk '$2 == 0 && /settings|deskclock/ { print $4 }'); do echo "task $task -> desk $desk: $(shell_ui moveTaskToDesk "$task" "$desk")"; sleep 2; done
    echo "moved back:"; windows; texts | grep -i unsaved; shot keep-moved
    title "orderly end: where do the windows go?"
    stop_scrcpy; windows; phone_shot keep-phone
}

panel() {
    title "panel: built-in panel off while the desktop runs"
    # shellcheck disable=SC2086
    start_scrcpy panel $DESKTOP
    now; echo "brightness setting: $(sh_ cmd display get-brightness 0)"
    title "1. power-off alone, then a change of brightness"
    sh_ "cmd display power-off 0; echo exit=\$?"; sleep 2; now
    sh_ cmd display set-brightness 0.2; sleep 1; now; sleep 2; now; echo "brightness setting: $(sh_ cmd display get-brightness 0)"
    title "2. power-off alone, then the screen timeout"
    sh_ settings put system screen_off_timeout 10000
    sh_ cmd display power-off 0; sleep 1; watch_panel 24 3; now
    sh_ settings put system screen_off_timeout 600000; sh_ cmd display power-reset 0
    title "3. the guardian, with the same provocations"
    guardian; tell set global stay_on_while_plugged_in 7; tell panel off; now
    sh_ cmd display set-brightness 0.4; sleep 5; now; heard
    apps "$VD_ID" > /dev/null; shot panel-off; watch_panel 20 4
    launch "$VD_ID" -a android.settings.SOUND_SETTINGS; sleep 3; click 960 300; shot panel-off-input
    title "4. on, off again, orderly end"
    tell panel on; now; tell panel off; now; tell end; now; guardian_gone
    sh_ settings get system screen_off_timeout; sh_ settings get global stay_on_while_plugged_in; sh_ ls -l /data/local/tmp
    title "5. the computer disappears while the panel is off"
    HEARD=0; guardian; tell panel off; now; kill -KILL "$GUARDIAN_PID"; guardian_gone; sleep 4; now
    sh_ settings get system screen_off_timeout; sh_ ls -l /data/local/tmp
    stop_scrcpy
}

power_() {
    title "power: the phone's own button during a session"
    # shellcheck disable=SC2086
    start_scrcpy power $DESKTOP
    apps "$VD_ID" > /dev/null; guardian; tell panel off; now
    title "pressed once"; sh_ input keyevent 26; sleep 5; now; heard; shot power-asleep
    launch "$VD_ID" -a android.settings.SOUND_SETTINGS; sleep 3; shot power-asleep-app
    title "pressed again"; sh_ input keyevent 26; sleep 5; now; heard; shot power-awake; phone_shot power-awake-phone
    title "off again, then pressed twice quickly"
    sh_ wm dismiss-keyguard; tell panel off; now; sleep 3; sh_ "input keyevent 26; input keyevent 26"; sleep 5; now; heard
    title "off, asleep, then switched on from the computer"
    tell panel off; sh_ input keyevent 223; sleep 4; now; tell panel on; sleep 1; now
    tell end; guardian_gone; stop_scrcpy
}

killed() {
    title "killed: USB debugging is switched off while the panel is dark, which kills adbd and all it has started"
    "$ADB" root > /dev/null; sleep 3; "$ADB" wait-for-device
    sh_ settings put system screen_off_timeout 600000 # The emulator's own value is the one the guardian sets.
    local pipe; pipe=$(mktemp -u); mkfifo "$pipe"
    "$ADB" shell "$(cat "$GUARDIAN")" < "$pipe" & exec 6> "$pipe"
    printf 'set global stay_on_while_plugged_in 7\npanel off\n' >&6; sleep 3; echo ping >&6
    echo "before: $(now)"
    # Something has to look at the phone meanwhile and to switch adbd on again: a process that is not among those adbd has started.
    sh_ "cat > /data/local/tmp/watch.sh" <<'WATCH'
echo $$ > /sys/fs/cgroup/cgroup.procs
state() { echo "$(date +%T) $1: panel $(cmd display get-displays | sed -n 's/^Display id 0: .*, committedState \([A-Z_]*\).*/\1/p'), guardians $(pgrep -f pixeldesktopbridge.state | wc -l)"; }
state "before"
settings put global adb_enabled 0; stop adbd; sleep 3
state "3 s after USB debugging was switched off"; sleep 12
state "15 s after"
input keyevent 26; sleep 3; state "power button pressed once"
input keyevent 26; sleep 3; state "power button pressed twice"
settings put global adb_enabled 1; start adbd
WATCH
    "$ADB" shell "setsid nohup sh /data/local/tmp/watch.sh > /data/local/tmp/watch.log 2>&1 < /dev/null &"
    sleep 30; exec 6>&-; "$ADB" wait-for-device; sleep 2
    sh_ cat /data/local/tmp/watch.log
    title "the next connection repairs what is left"
    echo "stay_on_while_plugged_in: $(sh_ settings get global stay_on_while_plugged_in), screen_off_timeout: $(sh_ settings get system screen_off_timeout)"
    echo end | "$ADB" shell "$(cat "$GUARDIAN")"
    echo "stay_on_while_plugged_in: $(sh_ settings get global stay_on_while_plugged_in), screen_off_timeout: $(sh_ settings get system screen_off_timeout)"
    now
}

lock() {
    title "lock: session started while the phone is locked with a PIN"
    sh_ locksettings set-pin 1234; sh_ input keyevent 223; sleep 7; sh_ input keyevent 224; sleep 2
    locked() { sh_ dumpsys trust | sed -n 's/.*(id=0.*\(deviceLocked=[01]\).*/\1/p' | sed -n 1p; sh_ dumpsys window policy | grep -E '^ *showing=' | sed -n 1p; }
    locked; clear_log
    # shellcheck disable=SC2086
    start_scrcpy lock $DESKTOP
    windows; shot lock-locked
    launch "$VD_ID" -a android.settings.SETTINGS; sleep 3; windows; shot lock-locked-app
    title "unlocked from the computer: the phone's own screen in a second window, PIN typed on the keyboard"
    local desktop_pid=$SCRCPY_PID desktop_vd=$VD_ID desktop_w=$W
    start_scrcpy phone --max-size=1000
    xdotool windowfocus --sync "$W"; drag 225 800 225 200; shot lock-bouncer
    xdotool type --delay 100 1234; xdotool key Return; sleep 4; locked; shot lock-after-pin
    stop_scrcpy; SCRCPY_PID=$desktop_pid VD_ID=$desktop_vd W=$desktop_w
    windows; desk_log 14; launch "$VD_ID" -a android.settings.SETTINGS; sleep 3; windows; shot lock-unlocked
    title "locked again with the power button while the session runs"
    apps "$VD_ID" > /dev/null; sh_ input keyevent 26; sleep 8; locked; now; windows; shot lock-again
    launch "$VD_ID" -a android.settings.SOUND_SETTINGS; sleep 3; shot lock-again-app
    stop_scrcpy
    sh_ input keyevent 224; sh_ locksettings clear --old 1234
}

overlay() {
    title "overlay: the simulated secondary display of the developer options"
    clear_log
    sh_ settings put global overlay_display_devices $SIZE/$DPI; sleep 4
    "$SCRCPY" --list-displays 2>&1 | tail -6 | tee "$OUT/overlay-displays.txt"
    local id; id=$(sed -n 's/.*--display-id=\([1-9][0-9]*\).*/\1/p' "$OUT/overlay-displays.txt" | head -1)
    start_scrcpy overlay --display-id="${id:-1}" --stay-awake
    apps "${id:-1}"; windows; desk_log; shot overlay; phone_shot overlay-phone
    title "panel off"
    sh_ settings put system screen_off_timeout 2147483647; sh_ cmd display power-off 0; sleep 2; now
    launch "${id:-1}" -a android.settings.DISPLAY_SETTINGS; sleep 4; shot overlay-panel-off; now
    sh_ cmd display power-reset 0
    stop_scrcpy
    sh_ settings delete global overlay_display_devices
    sleep 2; sh_ cmd display get-displays -i
}

install_foreign() { "$HERE/foreign/build.sh" "$OUT/apps" | sed 's/^/built: /'; for apk in "$OUT"/apps/*.apk; do "$ADB" install -r "$apk" 2>&1 | tail -1; done; rm -rf "$OUT/apps"; }

line_of() { windows | grep -E "^  display $VD_ID task .*$1/" | head -1; }

# Moves a window at its title bar, pulls its right edge and its corner, and clicks on its X, like a person would.
handle() { # package, activity
    local l t r b line size
    size() { echo "  $1: $(line_of "$2" | awk '{ print $5, $6 }')"; }
    line=$(line_of "$1"); echo "$2: ${line:-no window}"; [ -n "$line" ] || return
    read -r l t r b <<< "$(edges "$(echo "$line" | awk '{ print $6 }')")"
    drag $(((l + r) / 2)) $((t + 14)) $(((l + r) / 2 - 60)) $((t + 44)); size "moved by -60,30" "$1"
    read -r l t r b <<< "$(edges "$(line_of "$1" | awk '{ print $6 }')")"
    drag $((r + 2)) $(((t + b) / 2)) $((r - 98)) $(((t + b) / 2)); size "right edge by -100" "$1"
    read -r l t r b <<< "$(edges "$(line_of "$1" | awk '{ print $6 }')")"
    # On the line of the rounded corner: newer versions only take hold of it there, no longer in a square around it.
    drag $((r - 3)) $((b - 3)) $((r - 83)) $((b - 83)); size "corner by -80,-80" "$1"
    shot "foreign-$1-$2"
    read -r l t r b <<< "$(edges "$(line_of "$1" | awk '{ print $6 }')")"
    click $((r - 20)) $((t + 14)); sleep 1; echo "  after a click on the X: $(windows | grep -c "$1/.*$2") windows"
    "$ADB" logcat -d -s Foreign:I | sed -n 's/.*Foreign *: /    /p' | tail -4; clear_log
}

foreign() {
    title "foreign: can apps from other companies be moved, resized and closed?"
    install_foreign
    # shellcheck disable=SC2086
    start_scrcpy foreign $DESKTOP --mouse=sdk --mouse-bind=++++
    local kind name
    for kind in old recent; do for name in Plain Upright Game; do
        title "$kind, $name, opened on the desktop"; clear_log
        launch "$VD_ID" -n "com.example.foreign.$kind/com.example.foreign.$name"; sleep 4; handle "com.example.foreign.$kind" "$name"
        sh_ am force-stop "com.example.foreign.$kind"; sleep 1
    done; done
    for name in Plain Upright Game; do
        title "recent, $name, opened on the phone and then on the desktop"
        launch 0 -n "com.example.foreign.recent/com.example.foreign.$name"; sleep 4
        launch "$VD_ID" -n "com.example.foreign.recent/com.example.foreign.$name"; sleep 4; handle com.example.foreign.recent "$name"
        sh_ am force-stop com.example.foreign.recent; sleep 1
    done
    title "an app that opens without a window"
    launch "$VD_ID" --windowingMode 1 -n com.example.foreign.recent/com.example.foreign.Plain; sleep 4
    line_of com.example.foreign.recent; shot foreign-fullscreen
    local task desk
    task=$(line_of com.example.foreign.recent | awk '{ print $4 }'); desk=$(windows | awk -v d="$VD_ID" '$2 == d && $3 == "desk" { print $4; exit }')
    echo "task $task to desk $desk: $(sh_ dumpsys activity service SystemUIService WMShell desktopmode moveTaskToDesk "$task" "$desk" | tail -3)"; sleep 4
    handle com.example.foreign.recent Plain
    stop_scrcpy
}

taskbar_there() { sh_ "dumpsys window windows | grep -E '^ *(Window #|mDisplayId=)'" | awk -v d="mDisplayId=$VD_ID" '/Window #/ { t = /Taskbar/ } $1 == d && t { f = 1 } END { print f ? "taskbar window" : "no taskbar window" }'; }
taskbar_state() { echo "$(taskbar_there) | launcher: $(sh_ dumpsys activity service TouchInteractionService 2> /dev/null | grep -iE 'FLAG_TASKBAR_HIDDEN|FLAG_STASHED_DEVICE_LOCKED|^ *mState=|appliedState' | sort -u | head -4 | paste -sd' ' | cut -c1-300)"; }

# The phone's button itself, not a key that Android is told about. Only root may press it, while everything else here has to run
# as the usual shell user. So a process that belongs to root and not to adbd waits for requests.
prepare_button() {
    "$ADB" root > /dev/null; sleep 3; "$ADB" wait-for-device
    "$ADB" push "$HERE/button.sh" /data/local/tmp/button.sh > /dev/null
    "$ADB" shell "setsid nohup sh /data/local/tmp/button.sh > /dev/null 2>&1 < /dev/null &"; sleep 1
    "$ADB" unroot > /dev/null; sleep 3; "$ADB" wait-for-device
}
press_power() { sh_ touch /data/local/tmp/press; sleep "${1:-4}"; }

button() {
    title "button: the phone's power button while the desktop is open"
    prepare_button; sh_ id -un; sh_ locksettings set-pin 1234
    # shellcheck disable=SC2086
    start_scrcpy button $DESKTOP
    apps "$VD_ID" > /dev/null
    title "with the guardian"
    local pipe replies="$OUT/button.txt" n; pipe=$(mktemp -u); mkfifo "$pipe"
    "$ADB" shell "$(cat "$GUARDIAN")" < "$pipe" > "$replies" 2>&1 & exec 6> "$pipe"
    printf 'set global stay_on_while_plugged_in 7\npower-button reported\n' >&6; sleep 2; now; taskbar_state; shot button-before
    for n in off on off on; do
        press_power 1; echo "press: $(grep -c 'event power button' "$replies") reported"; echo "panel $n" >&6; sleep 3
        now; taskbar_state; shot "button-panel-$n"
    done
    echo end >&6; sleep 2; exec 6>&-; tr '\n' '|' < "$replies"; echo
    echo "power_button_short_press: $(sh_ settings get global power_button_short_press), still listening: $(sh_ "pgrep -f '^dd bs=24' | wc -l")"
    title "with the button as Android has it"
    sh_ settings put global stay_on_while_plugged_in 7
    press_power; now; taskbar_state; shot button-usual
    press_power; now; taskbar_state; phone_shot button-woken
    stop_scrcpy; sh_ input keyevent 224; sh_ locksettings clear --old 1234
}

# Whether the desktop keeps running while the phone is switched off, and not only whether it is still there.
picture_sum() { timeout 20 ffmpeg -v error -f x11grab -video_size 2200x1300 -i "$DISPLAY" -frames:v 1 -f md5 - 2> /dev/null; }
runs() { # name
    local n sums changed; clear_log; sums=$(for n in 1 2 3 4 5 6; do picture_sum; sleep 1; done | uniq | wc -l); sleep 7
    [ "$sums" -gt 1 ] && changed="moves ($sums of 6 pictures differ)" || changed="STANDS STILL"
    now; echo "  $1: the window $changed, video: $(video)"; taskbar_state
    "$ADB" logcat -d -s Pace:I | sed -n 's/.*Pace *: /    app: /p' | tail -2
    launch "$VD_ID" -a android.settings.SETTINGS > /dev/null; sleep 5; echo "    another app opens: $(line_of settings)"; shot "$1"; sh_ am force-stop com.android.settings; sleep 2
}
dark() {
    title "dark: whether the desktop keeps running while the phone is switched off with its button"
    install_foreign > /dev/null; prepare_button; sh_ locksettings set-pin 1234
    sh_ settings put global stay_on_while_plugged_in 7; sh_ settings put system peak_refresh_rate 60; sh_ settings put system min_refresh_rate 60
    start_scrcpy dark --new-display=1650x928/160 --vd-desktop-mode --vd-name=PixelDesktopBridge --no-vd-destroy-content --display-ime-policy=local --keep-active --no-power-on --max-fps=60 --video-bit-rate=14M --keyboard=uhid --mouse=sdk --mouse-bind=++++ --flex-display --no-window-aspect-ratio-lock
    launch "$VD_ID" -n com.example.foreign.recent/com.example.foreign.Pace; sleep 6
    runs dark-on
    title "switched off as the application does it"
    HEARD=0; guardian; tell "power-button reported"; press_power 1; tell "panel off"
    runs dark-off; sleep 60; runs dark-off-for-a-minute
    press_power 1; tell "panel on"; runs dark-on-again
    tell end; guardian_gone
    title "switched off as Android does it, which is what happens with 1.0.1"
    press_power; runs dark-asleep; sleep 30; runs dark-asleep-for-longer
    press_power; runs dark-awake
    stop_scrcpy; sh_ input keyevent 224; sh_ locksettings clear --old 1234; sh_ settings delete system peak_refresh_rate; sh_ settings delete system min_refresh_rate
}

pace() {
    title "pace: how evenly do pictures come?"
    install_foreign; sh_ cmd display get-displays | cut -c1-900 | head -4
    local load what fps panel status
    status='cmd display get-displays; dumpsys power; dumpsys window policy; dumpsys activity containers; dumpsys window windows'
    for fps in 60 120; do
        # As the application does it: first the rate of the phone's screen, then the desktop.
        sh_ settings put system peak_refresh_rate $fps; sh_ settings put system min_refresh_rate $fps
        # shellcheck disable=SC2086
        start_scrcpy "pace$fps" $DESKTOP --max-fps=$fps
        # Without drawing, because that is what takes a computer without a graphics card so long.
        launch "$VD_ID" -n com.example.foreign.recent/com.example.foreign.Pace --ez still true; sleep 4
        sh_ dumpsys display | grep -oiE '(mRequestedRefreshRate=|renderFrameRate )[0-9.]+' | sort | uniq -c
        for panel in on off; do
            [ "$panel" = off ] && { sh_ settings put system screen_off_timeout 2147483647; sh_ cmd display power-off 0; sleep 2; }
            for load in "" "{ $status; } > /dev/null"; do
                title "$fps, panel $panel ($(built_in)), the phone is asked every second: ${load:-nothing}"; clear_log
                if [ -n "$load" ]; then "$ADB" shell "for i in 1 2 3 4 5 6 7 8 9 10 11 12; do $load; sleep 1; done" > /dev/null & fi
                sleep 17; "$ADB" logcat -d -s Pace:I | sed -n 's/.*Pace *: /    /p'; wait_quiet
            done
        done
        sh_ cmd display power-reset 0; sh_ settings delete system peak_refresh_rate; sh_ settings delete system min_refresh_rate; sleep 2; stop_scrcpy
    done
    for what in "dumpsys activity containers" "dumpsys window windows" "dumpsys window policy" "dumpsys power" "cmd display get-displays"; do
        echo "$what: $(sh_ "s=\$(date +%s%N); for i in 1 2 3 4 5; do $what > /dev/null; done; e=\$(date +%s%N); echo \$(((e - s) / 5000000)) ms") $(sh_ "$what | wc -c") bytes"
    done
}
wait_quiet() { for job in $(jobs -rp); do [ "$job" = "$SCRCPY_PID" ] || wait "$job"; done; }

for scenario in "${@:-device}"; do
    case $scenario in
        device|flags|desktop|edit|pair|taskbar|relaunch|churn|flex|small|aligned|sizes|sound|wallpaper|workspace|older|simulated|keep|panel|killed|lock|overlay|foreign|button|dark|pace|seen|seen_app|skipped) "$scenario" ;;
        input|power) "${scenario}_" ;;
        *) echo "unknown scenario $scenario" >&2; exit 2 ;;
    esac
done
timeout 60 "$ADB" logcat -d > "$OUT/logcat-$1.txt" 2>/dev/null
exit 0
