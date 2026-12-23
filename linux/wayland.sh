#!/usr/bin/env bash
# Starts the launcher twice on a Wayland desktop, which most Linux systems have today; the tour runs on X11, because only
# there a program can read the launcher's windows. The desktop is sway without a screen, and grim takes the pictures.
#
#   wayland.sh <program> <folder for pictures and logs>
set -euo pipefail
[ -n "${AT_THE_DESKTOP:-}" ] || exec env AT_THE_DESKTOP=yes dbus-run-session -- "$0" "$@"
program=$(realpath "$1")
mkdir -p "$2"
results=$(realpath "$2")
data=${XDG_CONFIG_HOME:-$HOME/.config}/LuminousClassicLauncher
export XDG_RUNTIME_DIR=${XDG_RUNTIME_DIR:-/run/user/$(id -u)}
export WLR_BACKENDS=headless WLR_LIBINPUT_NO_DEVICES=1 WLR_RENDERER=pixman XDG_SESSION_TYPE=wayland XDG_CURRENT_DESKTOP=sway
unset DISPLAY

fail() {
    echo "::error::$1"
    grim "$results/failed.png" || true
    cat "$results/launcher-says.txt" || true
    exit 1
}

cat >"$results/sway.conf" <<'SWAY'
output HEADLESS-1 resolution 1280x1024
output * background #808080 solid_color
xwayland disable
for_window [title=".*"] floating enable
SWAY
sway --config "$results/sway.conf" >"$results/sway.txt" 2>&1 &
desktop=$!
trap 'kill "$desktop"' EXIT
for _ in $(seq 50); do
    socket=$(find "$XDG_RUNTIME_DIR" -maxdepth 1 -name 'wayland-*' -type s | head -n 1)
    [ -z "$socket" ] || break
    sleep 0.2
done
[ -n "$socket" ] || fail "The Wayland desktop did not start"
WAYLAND_DISPLAY=$(basename "$socket")
SWAYSOCK=$(find "$XDG_RUNTIME_DIR" -maxdepth 1 -name 'sway-ipc.*' -type s | head -n 1)
export WAYLAND_DISPLAY SWAYSOCK
dbus-update-activation-environment WAYLAND_DISPLAY XDG_SESSION_TYPE XDG_CURRENT_DESKTOP XDG_RUNTIME_DIR

# The launcher's windows: size, kind of desktop it uses, title
windows() {
    swaymsg -t get_tree | jq -r --argjson id "$1" '.. | objects | select(.pid? == $id and .type? != "output" and .type? != "workspace") | "\(.rect.width)x\(.rect.height) \(.shell) \(.name)"'
}

chmod +x "$program"
rm -rf "$data"
for start in first second; do
    echo "== The $start start"
    "$program" >>"$results/launcher-says.txt" 2>&1 &
    id=$!
    end=$((SECONDS + 60))
    until windows "$id" | grep -qE '^(1[0-9]{3}|[4-9][0-9]{2})x[4-9][0-9]{2} '; do
        kill -0 "$id" 2>/dev/null || fail "The launcher closed by itself"
        [ "$SECONDS" -lt "$end" ] || fail "The launcher did not show its window"
        sleep 0.5
    done
    sleep 6
    windows "$id"
    grim "$results/$start-start.png"
    kill -0 "$id" 2>/dev/null || fail "The launcher closed by itself"
    swaymsg "[pid=$id] kill" # what the X in its title bar does
    end=$((SECONDS + 20))
    while kill -0 "$id" 2>/dev/null; do
        [ "$SECONDS" -lt "$end" ] || fail "The launcher did not quit"
        sleep 0.5
    done
done
grep -h "Application start" "$data"/logs/*.txt || fail "The launcher wrote no log"
grep -hE "\[(WRN|ERR|FTL)\]" "$data"/logs/*.txt || true
if grep -qh "\[FTL\]" "$data"/logs/*.txt; then fail "The launcher crashed"; fi
