# shellcheck shell=ksh
# PixelDesktopBridge guardian. Runs on the phone as the adb shell user; no root, nothing is installed.
#
# It is the only component that changes phone state, and it undoes every change by itself as soon as the
# computer goes away: cable pulled, application crashed or killed, computer asleep. The original values are
# written to a state file before the first change. If the guardian itself is stopped, because the phone restarts
# or USB debugging is switched off in the middle of a session, the next one repairs what is left. The computer
# starts it as soon as the phone is connected again.
#
# Protocol: one word-separated command per line on stdin, one reply line on stdout. Only the commands and the
# setting names below are accepted; everything else is answered with "error" and ignored.
#
#   ping                     -> ok ping; expected every two seconds, see below
#   panel off | panel on     -> ok panel off
#   set NAMESPACE KEY VALUE  -> ok set KEY
#   power-button reported    -> ok power-button reported; Android ignores short presses, the computer is told instead
#   power-button android     -> ok power-button android; as it was
#   lock-at-end yes | no     -> ok lock-at-end yes
#   end                      -> restores, replies "restored" and exits
#
# Lines beginning with "event" are not replies:
#
#   event panel relit        Android had switched the panel on by itself; it is off again
#   event power button       was pressed, see power-button
#   event panel on           somebody woke the phone with its power button; the panel is left alone from now on
#
# The computer sets the pace: every line makes the guardian look after the panel, and when no line has arrived
# for a while the computer counts as gone. A timer of its own would need "read" with a short timeout, and this
# shell loses the beginning of a line that arrives just as the time is up.

STATE=${PDB_STATE:-/data/local/tmp/pixeldesktopbridge.state}
SILENCE=${PDB_SILENCE:-20}
PANEL=on
LOCK=no
DARK_SINCE=0
INPUT=${PDB_INPUT:-/dev/input}
LISTENERS=

# adbd sends SIGHUP and closes the pipes when the computer disappears. Survive both to do the clean-up.
trap '' HUP PIPE INT TERM

say() { echo "$1" 2>/dev/null; }

allowed() {
    case "$1:$2" in
        global:stay_on_while_plugged_in) return 0 ;;
        global:power_button_short_press) return 0 ;;
        secure:mirror_built_in_display) return 0 ;;
        secure:show_ime_with_hard_keyboard) return 0 ;;
        system:screen_off_timeout) return 0 ;;
        system:screen_brightness_mode) return 0 ;;
        system:min_refresh_rate) return 0 ;;
        system:peak_refresh_rate) return 0 ;;
    esac
    return 1
}

change() { # namespace key value
    allowed "$1" "$2" || return 1
    case "$3" in ''|*[!0-9A-Za-z/,_x]*) return 1 ;; esac
    if ! grep -q "^$1 $2 " "$STATE" 2>/dev/null; then
        # Remember the value from before the first change only.
        printf '%s %s %s\n' "$1" "$2" "$(settings get "$1" "$2" 2>/dev/null)" >> "$STATE" || return 1
        sync "$STATE" 2>/dev/null
    fi
    settings put "$1" "$2" "$3" >/dev/null 2>&1
}

put_back() { # namespace key original
    allowed "$1" "$2" || return
    case "$3" in
        ''|null) settings delete "$1" "$2" >/dev/null 2>&1 ;;
        *)       settings put "$1" "$2" "$3" >/dev/null 2>&1 ;;
    esac
}

undo() { # namespace key
    original=$(grep "^$1 $2 " "$STATE" 2>/dev/null) || return
    put_back "$1" "$2" "${original#"$1 $2 "}"
    grep -v "^$1 $2 " "$STATE" > "$STATE.new"
    if [ -s "$STATE.new" ]; then mv "$STATE.new" "$STATE"; else rm -f "$STATE" "$STATE.new"; fi
}

undo_all() {
    [ -f "$STATE" ] || return
    while read -r namespace key original; do put_back "$namespace" "$key" "$original"; done < "$STATE"
    rm -f "$STATE"
}

# What the panel really does, not what Android's power manager believes: ON, OFF, DOZE, ...
panel_state() {
    # Only the first such line: apps can give their own displays any name, and those come later.
    cmd display get-displays 2>/dev/null | sed -n '/^Display id 0: /{s/.*, committedState \([A-Z_]*\).*/\1/p;q;}'
}

# Whether the phone was asleep and has been woken since the panel was switched off: 0 yes, 1 no, 2 cannot tell.
# Waking takes a person at the phone, while a brightness change only alters the panel. Android's power manager
# notes for every group of displays how long the present screen policy has been in force (ms) and which one
# preceded it; 0 and 1 are the policies of a sleeping phone. The phone's own displays are group 0. The global
# sleep and wake times are no help: from Android 17's second quarterly release on, the desktop is a group of
# its own and stays awake.
woken_by_hand() {
    # shellcheck disable=SC2046
    set -- $(dumpsys power 2>/dev/null | sed -n '/powerGroupId: 0$/,/previous screen policy:/{
        s/^ *current screen policy duration: *\([0-9]*\)$/\1/p
        s/^ *previous screen policy: *\([0-9]*\)$/\1/p
    }')
    [ $# -eq 2 ] || return 2
    # SECONDS counts whole seconds. Rather overlook a waking right after the panel went dark than mistake an
    # earlier one for it.
    [ "$2" -le 1 ] && [ "$1" -le $(((SECONDS - DARK_SINCE - 1) * 1000)) ] || return 1
}

switch_off() {
    # The command reports success in any case, so look.
    cmd display power-off 0 >/dev/null 2>&1
    for _ in 1 2 3 4 5; do
        [ "$(panel_state)" = OFF ] && return 0
        sleep 0.2
    done
    return 1
}

# Hands the panel back to Android, which lights it unless the phone is asleep. Android 15 and 16 call the
# command power-on, Android 17 calls it power-reset.
switch_on() {
    cmd display power-reset 0 >/dev/null 2>&1 || cmd display power-on 0 >/dev/null 2>&1
}

# The command only asks for it. "restored" is a promise, so look, and ask once more if nothing has happened.
light_up() {
    switch_on
    for try in 1 2 3 4 5 6 7 8 9 10; do
        [ "$(panel_state)" = OFF ] || return 0
        sleep 0.2
        [ "$try" = 5 ] && switch_on
    done
    return 1
}

release_panel() {
    PANEL=on
    undo system screen_off_timeout
    undo system screen_brightness_mode
}

panel() {
    case "$1" in
        off)
            # Android applies its own idea of the panel's state together with every change of brightness, so
            # a dimming screen or the light sensor would switch the panel on again. Rule both out.
            change system screen_off_timeout 2147483647
            change system screen_brightness_mode 0
            if switch_off; then PANEL=off; DARK_SINCE=$SECONDS; else switch_on; release_panel; return 1; fi ;;
        on)
            switch_on
            # A phone that is asleep keeps its panel dark until it is woken.
            [ "$(panel_state)" = ON ] || input keyevent 224 >/dev/null 2>&1
            release_panel ;;
        *)
            return 1 ;;
    esac
}

watch_panel() {
    [ "$PANEL" = off ] || return
    seen=$(panel_state)
    woken_by_hand
    case "$?:$seen" in
        # The person at the phone wins. After a quick double press Android leaves the panel dark, so light it.
        0:*)
            [ "$seen" = ON ] || switch_on
            release_panel
            say "event panel on" ;;
        *:OFF) ;;
        1:*) if switch_off; then say "event panel relit"; fi ;;
        # Without a record there is no telling why the panel is lit. Do not fight the power button.
        *)
            release_panel
            say "event panel on" ;;
    esac
}

# The presses of the power button, straight from its device: 24 bytes for every change, the last eight of which are type,
# code and value. Long presses and those that only wake the phone keep their meaning.
listen() { # device
    # Open all the time: what happens while nobody has the device open is lost.
    exec 3< "$1" || return
    while event=$(dd bs=24 count=1 <&3 2>/dev/null | od -An -v -tu1); do
        # shellcheck disable=SC2086
        set -- "$1" $event
        [ $# -eq 25 ] || return
        # type 1 (a key), code 116 (power)
        [ "${18}.${19}.${20}.${21}" = 1.0.116.0 ] || continue
        # Seconds and microseconds, of which the lower bytes are enough to tell a second from a longer time.
        time=$(((($2 + $3 * 256) % 1000) * 1000 + (${10} + ${11} * 256 + ${12} * 65536) / 1000))
        if [ "${22}" = 1 ]; then
            pressed=$time
        elif [ -n "$pressed" ]; then
            held=$(((time - pressed + 1000000) % 1000000)); pressed=
            [ "$held" -lt 500 ] && say "event power button"
        fi
    done
}

stop_listening() {
    [ -n "$LISTENERS" ] || return 0
    # shellcheck disable=SC2086
    kill -KILL $LISTENERS 2>/dev/null
    LISTENERS=
    # What they were waiting for would otherwise go on waiting until the next press.
    pkill -KILL -f "^dd bs=24 count=1\$" 2>/dev/null
    return 0
}

power_button() {
    stop_listening
    undo global power_button_short_press
    case "$1" in
        android) return 0 ;;
        reported) ;;
        *) return 1 ;;
    esac
    for device in $(getevent -lp 2>/dev/null | sed -n -e '/^add device/{s/^add device [0-9]*: //;h;}' -e '/KEY_POWER /{g;p;}' | sort -u); do
        case "$device" in "$INPUT"/event*) ;; *) continue ;; esac
        [ -r "$device" ] || continue
        listen "$device" &
        LISTENERS="$LISTENERS $!"
    done
    # Without anybody who listens the button would be dead, so Android keeps it then.
    [ -n "$LISTENERS" ] && change global power_button_short_press 0 && return 0
    stop_listening
    return 1
}

restore() {
    stop_listening
    # Asleep first, so that a panel which was off does not light up in between.
    if [ "$LOCK" = yes ]; then input keyevent 223 >/dev/null 2>&1; fi
    if [ "$PANEL" = off ]; then
        # A phone that is asleep stays dark, as it should.
        if [ "$LOCK" = yes ]; then switch_on; else light_up; fi
        PANEL=on
    fi
    undo_all
}

# After a short interruption the guardian of the last connection may still be cleaning up. Working at the same time,
# the two would undo each other's changes.
predecessor=$(cat "$STATE.owner" 2>/dev/null)
case "$predecessor" in
    ''|*[!0-9]*) ;;
    *) for _ in 1 2 3 4 5 6 7 8 9 10 11 12 13 14 15 16 17 18 19 20; do
           kill -0 "$predecessor" 2>/dev/null || break
           sleep 0.25
       done ;;
esac
echo $$ > "$STATE.owner"

# A state file that still exists belongs to a session that never got to clean up.
if [ -f "$STATE" ]; then light_up; undo_all; say "recovered"; fi

# Programs that were copied here and could not delete themselves, because the cable was pulled at that moment. One
# that is just being started is younger.
find "${STATE%/*}" -maxdepth 1 -name 'pixeldesktopbridge-*.jar' -mmin +1 -exec rm -f {} + 2>/dev/null

obey() { # words of one line
    case "$1" in
        ping)        say "ok ping" ;;
        panel)       if panel "$2"; then say "ok panel $2"; else say "error panel"; fi ;;
        set)         if change "$2" "$3" "$4"; then say "ok set $3"; else say "error set $3"; fi ;;
        power-button) if power_button "$2"; then say "ok power-button $2"; else say "error power-button"; fi ;;
        lock-at-end) case "$2" in yes|no) LOCK=$2; say "ok lock-at-end $2" ;; *) say "error lock-at-end" ;; esac ;;
        end)         return 1 ;;
        *)           say "error unknown" ;;
    esac
    return 0
}

say "ready"
set -f # words from outside are never file name patterns
# Fails at the end of the input as well as after too long a silence.
while IFS= read -r -t "$SILENCE" line; do
    # shellcheck disable=SC2086
    obey $line || break
    watch_panel
done
restore
rm -f "$STATE.owner"
say "restored"
