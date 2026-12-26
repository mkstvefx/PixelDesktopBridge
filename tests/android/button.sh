# Runs as root on an emulator and presses the power button of the phone when a file asks for it, see button in probe-desktop-mode.sh.
# shellcheck shell=ksh
echo $$ > /sys/fs/cgroup/cgroup.procs
device=$(getevent -lp | sed -n -e '/^add device/{s/^add device [0-9]*: //;h;}' -e '/KEY_POWER /{g;p;q;}')
sendevent $device 0 0 0; sleep 0.1 # Once for nothing, so that the first press does not take as long as a long one.
while :; do
    if [ -f /data/local/tmp/press ]; then
        rm /data/local/tmp/press
        sendevent $device 1 116 1; sendevent $device 0 0 0; sleep 0.1; sendevent $device 1 116 0; sendevent $device 0 0 0
    fi
    sleep 0.1
done
