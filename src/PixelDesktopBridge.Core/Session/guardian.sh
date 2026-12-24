# shellcheck shell=ksh
# PixelDesktopBridge guardian. Runs on the phone as the adb shell user; no root, nothing is installed.
#
# It is the only component that changes phone state, and it undoes every change by itself as soon as the
# computer goes away: cable pulled, application crashed or killed, computer asleep. The original values are
# written to a state file before the first change, so even a phone reboot in the middle of a session is
# repaired the next time the phone is connected.
#
# Protocol: one word-separated command per line on stdin, one reply line on stdout. Only the commands and the
# setting names below are accepted; everything else is answered with "error" and ignored.
#
#   ping                     -> ok ping
#   panel off | panel on     -> ok panel off
#   set NAMESPACE KEY VALUE  -> ok set KEY
#   lock-at-end yes | no     -> ok lock-at-end yes
#   end                      -> restores, replies "restored" and exits
#
# Lines beginning with "event" are not replies:
#
#   event panel relit        Android had switched the panel on by itself; it is off again
#   event panel on           somebody woke the phone with its power button; the panel is left alone from now on

STATE=${PDB_STATE:-/data/local/tmp/pixeldesktopbridge.state}
SILENCE=${PDB_SILENCE:-20}
TICK=${PDB_TICK:-2}
PANEL=on
LOCK=no
DARK_SINCE=0

# adbd sends SIGHUP and closes the pipes when the computer disappears. Survive both to do the clean-up.
trap '' HUP PIPE INT TERM

say() { echo "$1" 2>/dev/null; }

allowed() {
    case "$1:$2" in
        global:stay_on_while_plugged_in) return 0 ;;
        global:enable_freeform_support) return 0 ;;
        global:overlay_display_devices) return 0 ;;
        secure:mirror_built_in_display) return 0 ;;
        secure:show_ime_with_hard_keyboard) return 0 ;;
        system:screen_off_timeout) return 0 ;;
        system:screen_brightness_mode) return 0 ;;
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
    cmd display get-displays 2>/dev/null | sed -n 's/^Display id 0: .*, committedState \([A-Z_]*\).*/\1/p'
}

# True if the phone was asleep and has been woken since the panel was switched off. That takes a person at the
# phone, while a brightness change only alters the panel. Android's power manager notes for every group of
# displays how long the present screen policy has been in force (ms) and which one preceded it; 0 and 1 are the
# policies of a sleeping phone. The phone's own displays are group 0. The global sleep and wake times are no
# help: from Android 17's second quarterly release on, the desktop is a group of its own and stays awake.
woken_by_hand() {
    # shellcheck disable=SC2046
    set -- $(dumpsys power 2>/dev/null | sed -n '/powerGroupId: 0$/,/previous screen policy:/{
        s/^ *current screen policy duration: *\([0-9]*\)$/\1/p
        s/^ *previous screen policy: *\([0-9]*\)$/\1/p
    }')
    # Without that record there is no telling. Give way to the person rather than fight the power button.
    [ $# -eq 2 ] || return 0
    [ "$2" -le 1 ] && [ "$1" -le $(((SECONDS - DARK_SINCE) * 1000)) ]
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
    [ "$(panel_state)" = OFF ] && return
    if woken_by_hand; then
        release_panel
        say "event panel on"
    else
        switch_off && say "event panel relit"
    fi
}

restore() {
    # Asleep first, so that a panel which was off does not light up in between.
    if [ "$LOCK" = yes ]; then input keyevent 223 >/dev/null 2>&1; fi
    if [ "$PANEL" = off ]; then switch_on; PANEL=on; fi
    undo_all
}

# A state file that already exists belongs to a session that never got to clean up.
if [ -f "$STATE" ]; then switch_on; undo_all; say "recovered"; fi

say "ready"
heard=$SECONDS
while :; do
    if read -r -t "$TICK" verb a b c rest; then
        heard=$SECONDS
        case "$verb" in
            ping)        say "ok ping" ;;
            panel)       if panel "$a"; then say "ok panel $a"; else say "error panel"; fi ;;
            set)         if change "$a" "$b" "$c"; then say "ok set $b"; else say "error set $b"; fi ;;
            lock-at-end) case "$a" in yes|no) LOCK=$a; say "ok lock-at-end $a" ;; *) say "error lock-at-end" ;; esac ;;
            end)         break ;;
            *)           say "error unknown" ;;
        esac
    else
        # Above 128: nothing arrived within the tick. Anything else: end of input, the computer is gone.
        [ $? -gt 128 ] || break
        [ $((SECONDS - heard)) -lt "$SILENCE" ] || break
    fi
    watch_panel
done
restore
say "restored"
