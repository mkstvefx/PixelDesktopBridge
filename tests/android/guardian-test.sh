#!/usr/bin/env bash
#
# Exercises the device-side guardian under mksh, the shell Android ships, with stand-ins for the Android
# tools it calls. Covers orderly end, sudden disconnection, silence, SIGHUP, hostile input, recovery after a
# crash, and a panel that is switched on behind the guardian's back. Needs no device. The cases mostly wait,
# and each has its own directory, so all of them run at the same time.
set -uo pipefail

ROOT=$(cd "$(dirname "$0")/../.." && pwd)
GUARDIAN="$ROOT/src/PixelDesktopBridge.Core/Session/guardian.sh"
SHELL_UNDER_TEST=${SHELL_UNDER_TEST:-mksh}
WORK=$(mktemp -d); trap 'rm -rf "$WORK"' EXIT

mkdir "$WORK/bin"
cat > "$WORK/bin/settings" <<'STUB'
#!/bin/sh
f="$DB/$2.$3"
[ -f "$DB/slow" ] && sleep 0.4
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
    "display $ON_COMMAND") echo "cmd $*" >> "$DB/log"; [ -f "$DB/lazy" ] && rm "$DB/lazy" && exit 0; [ -f "$DB/asleep" ] || echo ON > "$DB/panel"; exit 0 ;;
esac
echo "Unknown command: $2"; exit 255
STUB
cat > "$WORK/bin/dumpsys" <<'STUB'
#!/bin/sh
# The relevant part of what Android 17 prints. $DB/policy: milliseconds in the present policy when the file was
# written, and the policy before that.
read -r duration previous < "$DB/policy"
duration=$((duration + $(date +%s%3N) - $(stat -c %.3Y "$DB/policy" | tr -d .)))
printf 'POWER MANAGER (dumpsys power)\n  mWakefulness=Awake\n  mLastWakeTime=0 (178100 ms ago)\n'
[ "$previous" = missing ] && exit 0
printf '  Wakefulness Session Power Group powerGroupId: 0\n    current wakefulness: 1\n    current screen policy: 3\n'
printf '    current screen policy duration: %s\n    previous screen policy: %s\n    past screen policy duration: 95536\n' "$duration" "$previous"
printf '  Wakefulness Session Power Group powerGroupId: 1\n    current screen policy duration: 3\n    previous screen policy: 0\n'
STUB
cat > "$WORK/bin/input" <<'STUB'
#!/bin/sh
echo "input $* panel=$(cat "$DB/panel")" >> "$DB/log"
[ "$*" = "keyevent 224" ] && rm -f "$DB/asleep" && echo ON > "$DB/panel"
exit 0
STUB
cat > "$WORK/bin/getevent" <<'STUB'
#!/bin/sh
printf 'add device 1: %s/event7\n  name:     "touchscreen"\n' "$PDB_INPUT"
printf 'add device 2: %s/event3\n  name:     "gpio_keys"\n  events:\n    KEY (0001): KEY_VOLUMEDOWN        KEY_POWER             KEY_VOLUMEUP          \n' "$PDB_INPUT"
STUB
chmod +x "$WORK/bin/"*

begin() { # test name, seconds of silence
    NAME=$1; DB=$(mktemp -d "$WORK/case.XXXXXX"); export DB; : > "$DB/log"
    export PDB_STATE="$DB/state" PDB_SILENCE=${2:-20} ON_COMMAND=power-reset
    echo ON > "$DB/panel"; echo "500000 0" > "$DB/policy"
}
guardian() { PATH="$WORK/bin:$PATH" "$SHELL_UNDER_TEST" -c "$(cat "$GUARDIAN")"; }
expect() { # description, actual, expected
    if [ "$2" = "$3" ]; then echo "  ok   $NAME: $1"; else echo "  FAIL $NAME: $1"; echo "       expected: $3"; echo "       actual:   $2"; fi
}
pings() { for _ in $(seq "$1"); do sleep 0.5; echo ping; done; } # half a second apart
talk() { guardian | grep -v 'ok ping' | tr '\n' '|'; }
await() { # what the guardian does next, how often it has done it by then
    for _ in $(seq 100); do [ "$(grep -c -e "$1" "$DB/log")" -ge "${2:-1}" ] && break; sleep 0.1; done; sleep 0.1
}
value() { if [ -f "$DB/$1" ]; then cat "$DB/$1"; else echo absent; fi; }

orderly_end() {
    begin "orderly end"
    echo 3 > "$DB/global.stay_on_while_plugged_in"; echo 30000 > "$DB/system.screen_off_timeout"; echo 1 > "$DB/system.screen_brightness_mode"
    out=$(printf 'ping\nset global stay_on_while_plugged_in 7\nset secure mirror_built_in_display 1\npanel off\nend\n' | guardian | tr '\n' '|')
    expect "replies" "$out" "ready|ok ping|ok set stay_on_while_plugged_in|ok set mirror_built_in_display|ok panel off|restored|"
    expect "existing value restored" "$(value global.stay_on_while_plugged_in)" 3
    expect "absent value removed again" "$(value secure.mirror_built_in_display)" absent
    expect "timeout and brightness mode restored" "$(value system.screen_off_timeout)/$(value system.screen_brightness_mode)" 30000/1
    expect "panel back on" "$(value panel)" ON
    expect "state file gone" "$(value state)" absent
    expect "changes were applied before" "$(grep -c -e 'put global stay_on_while_plugged_in 7' -e 'put secure mirror_built_in_display 1' -e 'put system screen_off_timeout 2147483647' -e 'put system screen_brightness_mode 0' "$DB/log")" 4
}

end_that_the_panel_ignores_at_first() {
    begin "end that the panel ignores at first"
    out=$( (echo 'panel off'; await power-off; touch "$DB/lazy"; echo end) | talk)
    expect "replies" "$out" "ready|ok panel off|restored|"
    expect "asked twice, and on" "$(grep -c power-reset "$DB/log")/$(value panel)" 2/ON
}

end_while_the_phone_sleeps() {
    begin "end while the phone sleeps"
    out=$( (echo 'panel off'; await power-off; touch "$DB/asleep"; echo end) | talk)
    expect "replies, and does not wake the phone" "$out$(grep -c 'keyevent' "$DB/log")" "ready|ok panel off|restored|0"
}

panel_on_again() {
    begin "panel on again"
    echo 30000 > "$DB/system.screen_off_timeout"
    out=$( (printf 'set global stay_on_while_plugged_in 7\npanel off\npanel on\n'; await 'delete system screen_brightness_mode'; printf '%s/%s/%s\n' "$(value panel)" "$(value system.screen_off_timeout)" "$(value global.stay_on_while_plugged_in)" >&2; echo end) 2> "$DB/during" | guardian | tr '\n' '|')
    expect "replies" "$out" "ready|ok set stay_on_while_plugged_in|ok panel off|ok panel on|restored|"
    expect "only the panel's settings are restored, the session keeps the rest" "$(value during)" ON/30000/7
}

panel_on_while_the_phone_sleeps() {
    begin "panel on while the phone sleeps"
    out=$( (echo 'panel off'; await power-off; touch "$DB/asleep"; echo 'panel on'; await 'keyevent 224'; value panel >&2; echo end) 2> "$DB/during" | guardian | tr '\n' '|')
    expect "replies" "$out" "ready|ok panel off|ok panel on|restored|"
    expect "the phone is woken" "$(value during)" ON
}

older_command_name() {
    begin "older command name"
    ON_COMMAND=power-on
    printf 'panel off\nend\n' | guardian > /dev/null
    expect "panel back on" "$(value panel)" ON
}

panel_that_does_not_obey() {
    begin "panel that does not obey"
    echo 30000 > "$DB/system.screen_off_timeout"; touch "$DB/stubborn"
    out=$(printf 'panel off\nend\n' | guardian | tr '\n' '|')
    expect "reported instead of assumed" "$out" "ready|error panel|restored|"
    expect "nothing left behind" "$(value panel)/$(value system.screen_off_timeout)/$(value state)" ON/30000/absent
}

Android_relights_the_panel() {
    begin "Android relights the panel"
    out=$( (echo 'panel off'; pings 2; echo ON > "$DB/panel"; pings 1; await power-off 2; value panel > "$DB/after"; echo end) | talk)
    expect "switched off again and reported" "$out" "ready|ok panel off|event panel relit|restored|"
    expect "off again while the session runs" "$(value after)" OFF
}

dimming_relights_the_panel() {
    begin "dimming relights the panel"
    out=$( (echo 'panel off'; pings 5; echo "0 3" > "$DB/policy"; echo ON > "$DB/panel"; pings 2; echo end) | talk)
    expect "not mistaken for the power button" "$out" "ready|ok panel off|event panel relit|restored|"
}

power_button_on_the_phone() {
    begin "power button on the phone"
    echo 30000 > "$DB/system.screen_off_timeout"
    out=$( (echo 'panel off'; pings 5; echo "0 0" > "$DB/policy"; echo ON > "$DB/panel"; pings 3; echo "$(value panel)/$(value system.screen_off_timeout)" > "$DB/after"; echo end) | talk)
    expect "respected and reported once" "$out" "ready|ok panel off|event panel on|restored|"
    expect "panel left on, timeout restored" "$(value after)" ON/30000
}

power_button_pressed_twice_quickly() {
    begin "power button pressed twice quickly"
    out=$( (echo 'panel off'; pings 5; echo "0 0" > "$DB/policy"; pings 2; value panel > "$DB/after"; echo end) | talk)
    expect "reported although Android left the panel dark" "$out" "ready|ok panel off|event panel on|restored|"
    expect "panel lit" "$(value after)" ON
}

woken_just_before_the_panel_goes_dark() {
    begin "woken just before the panel goes dark"
    echo "0 0" > "$DB/policy"
    out=$( (echo 'panel off'; pings 6; value panel > "$DB/after"; echo end) | talk)
    expect "not mistaken for somebody waking it now" "$out$(value after)" "ready|ok panel off|restored|OFF"
}

line_that_arrives_in_pieces() {
    begin "line that arrives in pieces"
    out=$( (printf 'pan'; sleep 1; printf 'el o'; sleep 1; printf 'ff\nlock-at-'; sleep 1; printf 'end no\n'; echo end) | guardian | tr '\n' '|')
    expect "put together" "$out" "ready|ok panel off|ok lock-at-end no|restored|"
}

power_button_on_a_phone_that_keeps_no_such_record() {
    begin "power button on a phone that keeps no such record"
    echo "0 missing" > "$DB/policy"
    out=$( (echo 'panel off'; pings 2; echo ON > "$DB/panel"; pings 2; echo end) | talk)
    expect "the person wins" "$out" "ready|ok panel off|event panel on|restored|"
}

lock_at_the_end() {
    begin "lock at the end"
    printf 'lock-at-end yes\npanel off\nend\n' | guardian > /dev/null
    expect "asleep before the panel is handed back" "$(grep -E 'input|power-reset' "$DB/log" | tr '\n' '|')" "input keyevent 223 panel=OFF|cmd display power-reset 0|"
}

cable_pulled() {
    begin "cable pulled"
    printf 'set global stay_on_while_plugged_in 7\npanel off\n' | guardian > /dev/null
    expect "settings removed at end of input" "$(value global.stay_on_while_plugged_in)/$(value system.screen_off_timeout)" absent/absent
    expect "panel back on" "$(value panel)" ON
}

computer_frozen() {
    begin "computer frozen" 1
    ( printf 'panel off\nset secure mirror_built_in_display 0\n'; sleep 4.5 ) | guardian > "$DB/out" &
    sleep 4
    expect "restored after silence" "$(value panel)/$(value secure.mirror_built_in_display)" ON/absent
    wait
}

hangup_signal_with_closed_pipes() {
    begin "hangup signal with closed pipes"
    mkfifo "$DB/in" "$DB/outp"
    PATH="$WORK/bin:$PATH" "$SHELL_UNDER_TEST" -c "$(cat "$GUARDIAN")" < "$DB/in" > "$DB/outp" & pid=$!
    exec 7> "$DB/in" 8< "$DB/outp"
    printf 'panel off\nset secure mirror_built_in_display 1\n' >&7
    for _ in 1 2 3; do read -r -t 5 _ <&8; done
    expect "changes active" "$(value panel)/$(value secure.mirror_built_in_display)" OFF/1
    exec 8<&-; kill -HUP "$pid"; exec 7>&-
    wait "$pid"
    expect "restored" "$(value panel)/$(value secure.mirror_built_in_display)" ON/absent
}

crash_recovery() {
    begin "crash recovery"
    printf 'global stay_on_while_plugged_in 0\nsecure mirror_built_in_display null\n' > "$DB/state"
    echo 7 > "$DB/global.stay_on_while_plugged_in"; echo 1 > "$DB/secure.mirror_built_in_display"; echo OFF > "$DB/panel"
    out=$(printf 'end\n' | guardian | tr '\n' '|')
    expect "announces recovery" "$out" "recovered|ready|restored|"
    expect "old session repaired" "$(value global.stay_on_while_plugged_in)/$(value secure.mirror_built_in_display)/$(value panel)" 0/absent/ON
}

connection_that_is_back_at_once() {
    begin "connection that is back at once"
    echo 0 > "$DB/global.stay_on_while_plugged_in"; touch "$DB/slow"
    printf 'set global stay_on_while_plugged_in 7\npanel off\n' | guardian > /dev/null &
    await power-reset # the first guardian has begun to clean up, which takes it more than a second
    out=$( (printf 'set global stay_on_while_plugged_in 7\npanel off\n'; await power-off 2; sleep 2; echo "$(value global.stay_on_while_plugged_in)/$(value panel)" > "$DB/during"; echo end) | guardian | tr '\n' '|')
    wait
    expect "the new guardian waits for the old one" "$out" "ready|ok set stay_on_while_plugged_in|ok panel off|restored|"
    expect "its changes last" "$(value during)" 7/OFF
    expect "both undone in the end" "$(value global.stay_on_while_plugged_in)/$(value panel)/$(value state)/$(value state.owner)" 0/ON/absent/absent
}

number_of_a_guardian_that_is_long_gone() {
    begin "number of a guardian that is long gone"
    echo "$BASHPID" > "$DB/state.owner"; since=$SECONDS # after a restart of the phone it can belong to anything
    out=$(echo end | guardian | tr '\n' '|')
    expect "goes on after a while" "$out$((SECONDS - since < 8))" "ready|restored|1"
}

key() { # code, value, milliseconds: what the kernel writes for a change of a key and the end of the report
    python3 -c 'import struct, sys; c, v, t = map(int, sys.argv[1:]); s = 1798000999, 0; sys.stdout.buffer.write(b"".join(struct.pack("<qqHHi", s[0] + t // 1000, t % 1000 * 1000, *e) for e in ((1, c, v), (0, 0, 0))))' "$@" >&7
}

power_button_that_is_reported() {
    begin "power button that is reported"
    export PDB_INPUT="$DB/input"; mkdir "$PDB_INPUT"; mkfifo "$PDB_INPUT/event3"; exec 7<> "$PDB_INPUT/event3"
    out=$( (echo 'power-button reported'; await 'put global power_button_short_press 0'
        key 116 1 900; key 116 0 1020; sleep 0.5; key 114 1 3000; key 114 0 3100; key 116 1 4000; key 116 0 4700; sleep 0.5; key 116 1 9000; key 116 0 9499; sleep 0.5
        echo end) | talk)
    expect "short presses only, and no other key" "$out" "ready|ok power-button reported|event power button|event power button|restored|"
    expect "Android has its button back" "$(value global.power_button_short_press)/$(value state)" absent/absent
    expect "nobody listens any more" "$(pgrep -f "^dd bs=24 count=1\$" | wc -l)" 0
    out=$( (printf 'power-button reported\npower-button android\n'; await 'delete global power_button_short_press'; key 116 1 0; key 116 0 100; sleep 0.5; echo end) | talk)
    expect "switched back during the session" "$out" "ready|ok power-button reported|ok power-button android|restored|"
    exec 7>&-
}

power_button_that_cannot_be_read() {
    begin "power button that cannot be read"
    export PDB_INPUT="$DB/input"
    out=$(printf 'power-button reported\npower-button x\nend\n' | guardian | tr '\n' '|')
    expect "Android keeps it" "$out$(value global.power_button_short_press)" "ready|error power-button|error power-button|restored|absent"
}

hostile_input() {
    begin "hostile input"
    out=$(printf '%s\n' 'set global adb_enabled 0' 'set global enable_freeform_support 1' 'set secure mirror_built_in_display $(id)' 'set secure mirror_built_in_display 1;id' \
        'panel ../../x' 'rm -rf /' 'set secure lock_screen_owner_info x' '`id`' 'lock-at-end maybe' 'end' | guardian | tr '\n' '|')
    expect "everything refused" "$out" "ready|error set adb_enabled|error set enable_freeform_support|error set mirror_built_in_display|error set mirror_built_in_display|error panel|error unknown|error set lock_screen_owner_info|error unknown|error lock-at-end|restored|"
    expect "nothing executed" "$(wc -l < "$DB/log")" 0
}

tampered_state_file() {
    begin "tampered state file"
    printf 'global adb_enabled 0\nsecure location_mode 0\nsecure mirror_built_in_display 0\n' > "$DB/state"
    printf 'end\n' | guardian > /dev/null
    expect "only known settings touched" "$(grep -v power-reset "$DB/log" | tr '\n' '|')" "put secure mirror_built_in_display 0|"
}

programs_left_behind() {
    begin "programs left behind"
    touch -d '5 minutes ago' "$DB/pixeldesktopbridge-0123456789abcdef.jar" "$DB/other.jar"; touch "$DB/pixeldesktopbridge-fedcba9876543210.jar"
    out=$(printf 'end\n' | guardian | tr '\n' '|')
    expect "replies" "$out" "ready|restored|"
    expect "only the old one is gone" "$(cd "$DB" && echo *.jar)" "other.jar pixeldesktopbridge-fedcba9876543210.jar"
}

repeated_change_keeps_the_first_original() {
    begin "repeated change keeps the first original"
    echo 0 > "$DB/global.stay_on_while_plugged_in"
    printf 'set global stay_on_while_plugged_in 2\nset global stay_on_while_plugged_in 7\nend\n' | guardian > /dev/null
    expect "original value" "$(value global.stay_on_while_plugged_in)" 0
}

CASES="orderly_end end_that_the_panel_ignores_at_first end_while_the_phone_sleeps panel_on_again panel_on_while_the_phone_sleeps older_command_name \
    panel_that_does_not_obey Android_relights_the_panel dimming_relights_the_panel \
    power_button_on_the_phone power_button_pressed_twice_quickly woken_just_before_the_panel_goes_dark \
    power_button_on_a_phone_that_keeps_no_such_record lock_at_the_end \
    line_that_arrives_in_pieces \
    cable_pulled computer_frozen hangup_signal_with_closed_pipes crash_recovery \
    connection_that_is_back_at_once power_button_that_is_reported power_button_that_cannot_be_read number_of_a_guardian_that_is_long_gone hostile_input \
    tampered_state_file programs_left_behind repeated_change_keeps_the_first_original"
for case in $CASES; do "$case" > "$WORK/$case.result" 2>&1 & done
wait
for case in $CASES; do cat "$WORK/$case.result"; done | tee "$WORK/results"
[ "$(grep -c '^  ok ' "$WORK/results")" = "$(wc -l < "$WORK/results")" ]
