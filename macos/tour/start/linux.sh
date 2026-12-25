#!/usr/bin/env bash
# Only on the test branch: pictures of the start screen on Linux, with either pack as the last one.
#
#   macos/tour/start/linux.sh <program> <folder for pictures> <with|without: a compositor, which transparent windows need>
set -euo pipefail

program=$(realpath "$1")
mkdir -p "$2"
results=$(realpath "$2")
compositor=$3
export DISPLAY=:77
Xvfb "$DISPLAY" -screen 0 1280x1024x24 -nolisten tcp -noreset >/dev/null 2>&1 &
screen=$!
trap 'kill "$screen"' EXIT
for _ in $(seq 50); do
    if xdotool getdisplaygeometry >/dev/null 2>&1; then break; fi
    sleep 0.2
done
openbox >/dev/null 2>&1 &
if [ "$compositor" = with ]; then picom --backend xrender >/dev/null 2>&1 & fi
sleep 2
# Unlike xsetroot, it also tells a compositor what the desktop looks like.
hsetroot -solid '#7F9DB4'

now() { date +%s%3N; }
chmod +x "$program"
base=$(mktemp -d)
for pack in classic luminous; do
    folder=$base/$pack
    mkdir -p "$folder/Data"
    touch "$folder/portable-lcl.txt"
    echo '{ "OnboardingCompleted": true, "ShownIcon": 1, "ActivePack": "'"$pack"'" }' >"$folder/Data/config.json"
    LCL_BASEDIR=$folder LCL_GITHUB_API_URL=http://127.0.0.1:9 LCL_RELEASES_URL=http://127.0.0.1:9 LCL_DC_ROOMS_URL=http://127.0.0.1:9 \
        "$program" >"$results/$pack-says.txt" 2>&1 &
    id=$!
    start=$(now)
    while at=$(($(now) - start)) && [ "$at" -lt 5000 ]; do
        import -window root -crop 420x420+430+302 +repage "$results/$pack-$(printf %05d "$at").png"
    done
    import -window root "$results/$pack-window.png"
    kill -0 "$id" || { echo "::error::It closed by itself"; cat "$results/$pack-says.txt"; exit 1; }
    kill "$id"
    wait "$id" || true
done
ls "$results" | wc -l
