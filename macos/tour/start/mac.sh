#!/usr/bin/env bash
# Only on the test branch: pictures of the start screen on a Mac, with either pack as the last one.
#
#   macos/tour/start/mac.sh <disk image> <folder for pictures>
set -euo pipefail

image=${1:?disk image}
results=${2:?results folder}
# The folder "macos": check-tools.sh looks for its helper there.
here=$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)
. "$here/check-tools.sh"

now() { perl -MTime::HiRes=time -e 'printf "%d", time * 1000'; }
install_from "$image"
serve_releases "[]"
size=$(osascript -e 'tell application "Finder" to get bounds of window of desktop')
width=$(echo "$size" | cut -d, -f3 | tr -d ' ') height=$(echo "$size" | cut -d, -f4 | tr -d ' ')
echo "The screen: $width x $height"
# The test Macs' desktop is black: something bright behind it shows whether the window is transparent around the tile.
open -a TextEdit
sleep 4
osascript -e 'tell application "TextEdit"' -e 'if (count of documents) is 0 then make new document' \
    -e "set bounds of front window to {$((width / 2 - 330)), $((height / 2 - 260)), $((width / 2 + 330)), $((height / 2 + 260))}" -e 'end tell' || true
for pack in classic luminous classic; do
    mkdir -p "$data"
    echo '{ "OnboardingCompleted": true, "ShownIcon": 1, "ActivePack": "'"$pack"'" }' >"$data/config.json"
    start=$(now)
    open --env "LCL_GITHUB_API_URL=$address" --env "LCL_RELEASES_URL=$address/packs" "$app"
    while at=$(($(now) - start)) && [ "$at" -lt 7000 ]; do
        screencapture -x -R "$((width / 2 - 210)),$((height / 2 - 210)),420,420" "$results/$pack-$(printf %05d "$at").png"
    done
    wait_for 60 "The launcher did not show its window" has_window
    sleep 2
    shoot "$pack-window"
    quit_app
    sleep 2
done
check_log
