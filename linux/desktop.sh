#!/usr/bin/env bash
# A small desktop on a Linux machine without one (GitHub's), with what a player's desktop brings along: a window manager,
# the system's file dialogs, and what screen readers use to read windows. Runs a command in it and ends with its exit code.
#
#   desktop.sh <command> [arguments...]
# What the desktop's own services complain about goes to the file DESKTOP_LOG.
set -euo pipefail
if [ -z "${AT_THE_DESKTOP:-}" ]; then
    exec env AT_THE_DESKTOP=yes dbus-run-session -- "$0" "$@" 3>&2 2>"${DESKTOP_LOG:-/dev/null}"
fi
exec 2>&3 3>&-

export DISPLAY=:77 XDG_SESSION_TYPE=x11 XDG_CURRENT_DESKTOP=openbox
export XDG_RUNTIME_DIR=${XDG_RUNTIME_DIR:-/run/user/$(id -u)}
if [ ! -d "$XDG_RUNTIME_DIR" ]; then
    sudo install -d -m 700 -o "$(id -u)" -g "$(id -g)" "$XDG_RUNTIME_DIR"
fi

Xvfb "$DISPLAY" -screen 0 1280x1024x24 -nolisten tcp -noreset >/dev/null 2>&1 &
screen=$!
trap 'kill "$screen"' EXIT
for _ in $(seq 50); do
    if xdotool getdisplaygeometry >/dev/null 2>&1; then break; fi
    sleep 0.2
done
echo "The screen: $(xdotool getdisplaygeometry)"

# Services that D-Bus starts later, such as the file dialogs, get the screen from here.
mkdir -p "$HOME/.config/xdg-desktop-portal"
printf '[preferred]\ndefault=gtk\n' >"$HOME/.config/xdg-desktop-portal/portals.conf"
dbus-update-activation-environment DISPLAY XDG_SESSION_TYPE XDG_CURRENT_DESKTOP XDG_RUNTIME_DIR
xsetroot -solid '#808080'
openbox >/dev/null 2>&1 &

# Programs only describe their windows while a screen reader or something like it is there.
for property in IsEnabled ScreenReaderEnabled; do
    gdbus call --session --dest org.a11y.Bus --object-path /org/a11y/bus \
        --method org.freedesktop.DBus.Properties.Set org.a11y.Status "$property" '<true>' >/dev/null
done

"$@"
