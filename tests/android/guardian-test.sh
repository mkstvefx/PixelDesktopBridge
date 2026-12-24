#!/usr/bin/env bash
#
# Exercises the device-side guardian under mksh, the shell Android ships, with stand-ins for the Android
# tools it calls. Covers orderly end, sudden disconnection, silence, SIGHUP, hostile input, recovery after a
# crash, and a panel that is switched on behind the guardian's back. Takes a few seconds, needs no device.
set -uo pipefail

ROOT=$(cd "$(dirname "$0")/../.." && pwd)
GUARDIAN="$ROOT/src/PixelDesktopBridge.Core/Session/guardian.sh"
SHELL_UNDER_TEST=${SHELL_UNDER_TEST:-mksh}
WORK=$(mktemp -d); trap 'rm -rf "$WORK"' EXIT
FAILED=0

mkdir "$WORK/bin"
cat > "$WORK/bin/settings" <<'STUB'
#!/bin/sh
f="$DB/$2.$3"
case "$1" in
    get) if [ -f "$f" ]; then cat "$f"; else echo null; fi ;;
    put) printf '%s\n' "$4" > "$f"; echo "put $2 $3 $4" >> "$DB/log" ;;
    delete) rm -f "$f"; echo "delete $2 $3" >> "$DB/log" ;;
esac
STUB
cat > "$WORK/bin/cmd" <<'STUB'
#!/bin/sh
# Like Android: power-off always claims success, unknown commands fail with 255.
case "$1 $2" in
    "display get-displays")
        echo "Displays:"
        echo "Display id 0: DisplayInfo{\"Built-in Screen\", displayId 0, state $(cat "$DB/panel"), committedState $(cat "$DB/panel"), type INTERNAL}, isValid=true"
        echo "Display id 7: DisplayInfo{\"Desktop\", displayId 7, state ON, committedState UNKNOWN, type VIRTUAL}, isValid=true"
        exit 0 ;;
    "display power-off") echo "cmd $*" >> "$DB/log"; [ -f "$DB/stubborn" ] || echo OFF > "$DB/panel"; exit 0 ;;
    "display $ON_COMMAND") echo "cmd $*" >> "$DB/log"; echo ON > "$DB/panel"; exit 0 ;;
esac
echo "Unknown command: $2"; exit 255
STUB
cat > "$WORK/bin/dumpsys" <<'STUB'
#!/bin/sh
printf 'POWER MANAGER (dumpsys power)\n  mWakefulness=Awake\n  mLastWakeTime=%s (1s ago)\n  mLastSleepTime=5 (9s ago)\n' "$(cat "$DB/woken")"
STUB
printf '#!/bin/sh\necho "input $* panel=$(cat "$DB/panel")" >> "$DB/log"\n' > "$WORK/bin/input"
chmod +x "$WORK/bin/"*

begin() { # test name, seconds of silence
    NAME=$1; export DB="$WORK/$RANDOM$RANDOM"; mkdir -p "$DB"; : > "$DB/log"
    export PDB_STATE="$DB/state" PDB_SILENCE=${2:-20} PDB_TICK=1 ON_COMMAND=power-reset
    echo ON > "$DB/panel"; echo 100 > "$DB/woken"
}
guardian() { PATH="$WORK/bin:$PATH" "$SHELL_UNDER_TEST" -c "$(cat "$GUARDIAN")"; }
expect() { # description, actual, expected
    if [ "$2" = "$3" ]; then echo "  ok   $NAME: $1"; else echo "  FAIL $NAME: $1"; echo "       expected: $3"; echo "       actual:   $2"; FAILED=1; fi
}
value() { if [ -f "$DB/$1" ]; then cat "$DB/$1"; else echo absent; fi; }

begin "orderly end"
echo 3 > "$DB/global.stay_on_while_plugged_in"; echo 30000 > "$DB/system.screen_off_timeout"; echo 1 > "$DB/system.screen_brightness_mode"
out=$(printf 'ping\nset global stay_on_while_plugged_in 7\nset global enable_freeform_support 1\npanel off\nend\n' | guardian | tr '\n' '|')
expect "replies" "$out" "ready|ok ping|ok set stay_on_while_plugged_in|ok set enable_freeform_support|ok panel off|restored|"
expect "existing value restored" "$(value global.stay_on_while_plugged_in)" 3
expect "absent value removed again" "$(value global.enable_freeform_support)" absent
expect "timeout and brightness mode restored" "$(value system.screen_off_timeout)/$(value system.screen_brightness_mode)" 30000/1
expect "panel back on" "$(value panel)" ON
expect "state file gone" "$(value state)" absent
expect "changes were applied before" "$(grep -c -e 'put global stay_on_while_plugged_in 7' -e 'put global enable_freeform_support 1' -e 'put system screen_off_timeout 2147483647' -e 'put system screen_brightness_mode 0' "$DB/log")" 4

begin "panel on again"
echo 30000 > "$DB/system.screen_off_timeout"
out=$( (printf 'set global stay_on_while_plugged_in 7\npanel off\npanel on\n'; sleep 0.5; printf '%s/%s/%s\n' "$(value panel)" "$(value system.screen_off_timeout)" "$(value global.stay_on_while_plugged_in)" >&2; echo end) 2> "$DB/during" | guardian | tr '\n' '|')
expect "replies" "$out" "ready|ok set stay_on_while_plugged_in|ok panel off|ok panel on|restored|"
expect "only the panel's settings are restored, the session keeps the rest" "$(value during)" ON/30000/7

begin "older command name"
ON_COMMAND=power-on
printf 'panel off\nend\n' | guardian > /dev/null
expect "panel back on" "$(value panel)" ON

begin "panel that does not obey"
echo 30000 > "$DB/system.screen_off_timeout"; touch "$DB/stubborn"
out=$(printf 'panel off\nend\n' | guardian | tr '\n' '|')
expect "reported instead of assumed" "$out" "ready|error panel|restored|"
expect "nothing left behind" "$(value panel)/$(value system.screen_off_timeout)/$(value state)" ON/30000/absent

begin "Android relights the panel"
out=$( (echo 'panel off'; sleep 1; echo ON > "$DB/panel"; sleep 2; value panel > "$DB/after"; echo end) | guardian | tr '\n' '|')
expect "switched off again and reported" "$out" "ready|ok panel off|event panel relit|restored|"
expect "off again while the session runs" "$(value after)" OFF

begin "power button on the phone"
echo 30000 > "$DB/system.screen_off_timeout"
out=$( (echo 'panel off'; sleep 1; echo 200 > "$DB/woken"; echo ON > "$DB/panel"; sleep 2.5; echo "$(value panel)/$(value system.screen_off_timeout)" > "$DB/after"; echo end) | guardian | tr '\n' '|')
expect "respected and reported once" "$out" "ready|ok panel off|event panel on|restored|"
expect "panel left on, timeout restored" "$(value after)" ON/30000

begin "lock at the end"
printf 'lock-at-end yes\npanel off\nend\n' | guardian > /dev/null
expect "asleep before the panel is handed back" "$(grep -E 'input|power-reset' "$DB/log" | tr '\n' '|')" "input keyevent 223 panel=OFF|cmd display power-reset 0|"

begin "cable pulled"
printf 'set global stay_on_while_plugged_in 7\npanel off\n' | guardian > /dev/null
expect "settings removed at end of input" "$(value global.stay_on_while_plugged_in)/$(value system.screen_off_timeout)" absent/absent
expect "panel back on" "$(value panel)" ON

begin "computer frozen" 1
( printf 'panel off\nset secure mirror_built_in_display 0\n'; sleep 4.5 ) | guardian > "$DB/out" &
sleep 4
expect "restored after silence" "$(value panel)/$(value secure.mirror_built_in_display)" ON/absent
wait

begin "hangup signal with closed pipes"
mkfifo "$DB/in" "$DB/outp"
PATH="$WORK/bin:$PATH" "$SHELL_UNDER_TEST" -c "$(cat "$GUARDIAN")" < "$DB/in" > "$DB/outp" & pid=$!
exec 7> "$DB/in" 8< "$DB/outp"
printf 'panel off\nset global enable_freeform_support 1\n' >&7
for _ in 1 2 3; do read -r -t 5 _ <&8; done
expect "changes active" "$(value panel)/$(value global.enable_freeform_support)" OFF/1
exec 8<&-; kill -HUP "$pid"; exec 7>&-
wait "$pid"
expect "restored" "$(value panel)/$(value global.enable_freeform_support)" ON/absent

begin "crash recovery"
printf 'global stay_on_while_plugged_in 0\nglobal enable_freeform_support null\n' > "$DB/state"
echo 7 > "$DB/global.stay_on_while_plugged_in"; echo 1 > "$DB/global.enable_freeform_support"; echo OFF > "$DB/panel"
out=$(printf 'end\n' | guardian | tr '\n' '|')
expect "announces recovery" "$out" "recovered|ready|restored|"
expect "old session repaired" "$(value global.stay_on_while_plugged_in)/$(value global.enable_freeform_support)/$(value panel)" 0/absent/ON

begin "hostile input"
out=$(printf '%s\n' 'set global adb_enabled 0' 'set global enable_freeform_support $(id)' 'set global enable_freeform_support 1;id' \
    'panel ../../x' 'rm -rf /' 'set secure lock_screen_owner_info x' '`id`' 'lock-at-end maybe' 'end' | guardian | tr '\n' '|')
expect "everything refused" "$out" "ready|error set adb_enabled|error set enable_freeform_support|error set enable_freeform_support|error panel|error unknown|error set lock_screen_owner_info|error unknown|error lock-at-end|restored|"
expect "nothing executed" "$(wc -l < "$DB/log")" 0

begin "tampered state file"
printf 'global adb_enabled 0\nsecure location_mode 0\nglobal enable_freeform_support 0\n' > "$DB/state"
printf 'end\n' | guardian > /dev/null
expect "only known settings touched" "$(grep -v power-reset "$DB/log" | tr '\n' '|')" "put global enable_freeform_support 0|"

begin "repeated change keeps the first original"
echo 0 > "$DB/global.stay_on_while_plugged_in"
printf 'set global stay_on_while_plugged_in 2\nset global stay_on_while_plugged_in 7\nend\n' | guardian > /dev/null
expect "original value" "$(value global.stay_on_while_plugged_in)" 0

exit $FAILED
