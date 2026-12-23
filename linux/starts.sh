#!/usr/bin/env bash
# Does the finished program start on this distribution, and does it show its window? For a container: no desktop, only a
# screen in memory.
#
#   starts.sh <program> <folder for the picture> [<text>]
# With a text the system lacks something, and the launcher has to end by itself with this text in what it says.
set -euo pipefail
program=$(realpath "$1")
mkdir -p "$2"
results=$(realpath "$2")
reason=${3:-}
. /etc/os-release
echo "$PRETTY_NAME, $(ldd --version 2>&1 | head -n 1), OpenSSL: $(openssl version 2>/dev/null || echo "no program")"

logs=${XDG_CONFIG_HOME:-$HOME/.config}/LuminousClassicLauncher/logs
fail() {
    echo "::error::$PRETTY_NAME: $1"
    cat "$logs"/*.txt || echo "It wrote no log"
    import -window root "$results/failed.png" || true
    exit 1
}

export DISPLAY=:77
Xvfb "$DISPLAY" -screen 0 1280x1024x24 -nolisten tcp >/dev/null 2>&1 &
screen=$!
trap 'cat "$results/launcher-says.txt" 2>/dev/null; kill "$screen"' EXIT
for _ in $(seq 50); do
    if xdotool getdisplaygeometry >/dev/null 2>&1; then break; fi
    sleep 0.2
done

chmod +x "$program"
mkdir -p "$HOME/.config" # every desktop has it; without it the launcher keeps its files next to itself
"$program" >"$results/launcher-says.txt" 2>&1 &
id=$!
end=$((SECONDS + 60))
size=""
until [ "${size##*x}" -ge 400 ] 2>/dev/null; do
    if ! kill -0 "$id" 2>/dev/null; then
        code=0
        wait "$id" || code=$?
        if [ -n "$reason" ] && [ "$code" != 0 ] && grep -qiE "$reason" "$results/launcher-says.txt"; then
            echo "ok      it can't start here and says why ($code)"
            exit 0
        fi
        fail "the launcher closed by itself with $code; fonts here: $(fc-list | wc -l)"
    fi
    [ "$SECONDS" -lt "$end" ] || fail "the launcher did not show its window"
    sleep 1
    size=$(for window in $(xdotool search --all --onlyvisible --pid "$id" --name '.*' 2>/dev/null); do
        xdotool getwindowgeometry "$window" | sed -n 's/.*Geometry: //p'
    done | sort -t x -k 2 -n | tail -n 1)
done
sleep 5
import -window root "$results/started.png"
kill -0 "$id" 2>/dev/null || fail "the launcher closed by itself"
[ -z "$reason" ] || fail "the launcher started, but was not expected to"
echo "ok      it shows its window ($size)"
kill "$id"
grep -hE "Application start|\[(WRN|ERR|FTL)\]" "$logs"/*.txt
if grep -qh "\[FTL\]" "$logs"/*.txt; then fail "the launcher crashed"; fi
