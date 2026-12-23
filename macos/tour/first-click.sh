#!/bin/bash
# How long after a click on Continue is the next page of the setup on the screen? In 2 of 6 tours the picture 3 seconds
# later still showed the page before, although accessibility already knew the next one.
#
#   first-click.sh <seconds> <results> <label=app>...
#
# Every round is a fresh start with the tour's steps. "watched" rounds look at the title over and over, "tour" rounds look
# once after 3 seconds, in case looking itself makes the window draw. RUNNER_TEMP holds tour-ui.
[ "${CI:-}" = true ] || {
    echo "Only for the CI: it deletes the launcher's data." >&2
    exit 2
}
last=$((SECONDS + $1)) out=$2
shift 2
ui=$RUNNER_TEMP/tour-ui
data="$HOME/Library/Application Support/LuminousClassicLauncher"
program=Contents/MacOS/LuminousClassicLauncher
mkdir -p "$out"

cat >"$RUNNER_TEMP/nudge.swift" <<'SWIFT'
import AppKit
let place = CGPoint(x: Double(CommandLine.arguments[1])!, y: Double(CommandLine.arguments[2])!)
CGEvent(mouseEventSource: nil, mouseType: .mouseMoved, mouseCursorPosition: place, mouseButton: .left)?.post(tap: .cghidEventTap)
usleep(100_000)
SWIFT
swiftc -O "$RUNNER_TEMP/nudge.swift" -o "$RUNNER_TEMP/nudge"

cat >"$RUNNER_TEMP/serve.py" <<'PYTHON'
import http.server
class Nothing(http.server.BaseHTTPRequestHandler):
    def do_GET(self):
        self.send_response(200)
        self.send_header("Content-Type", "application/json")
        self.send_header("Content-Length", "2")
        self.end_headers()
        self.wfile.write(b"[]")
    def log_message(self, *a): pass
http.server.ThreadingHTTPServer(("127.0.0.1", 8123), Nothing).serve_forever()
PYTHON
python3 "$RUNNER_TEMP/serve.py" &
server=$!
trap 'kill $server' EXIT

now() { perl -MTime::HiRes=time -e 'printf "%.2f", time'; }
since() { perl -e 'printf "%.2f", $ARGV[1] - $ARGV[0]' "$1" "$(now)"; }
over() { perl -e 'exit($ARGV[0] > $ARGV[1] ? 0 : 1)' "$1" "$2"; }
id() { pgrep -f "$program" | head -n 1; }
title() { screencapture -x -t bmp -R "$area" "$out/$1.bmp"; }
same() { cmp -s "$out/before.bmp" "$out/after.bmp"; }

round=0
while [ "$SECONDS" -lt "$last" ]; do
    round=$((round + 1))
    way=watched
    [ $((round % 2)) -eq 1 ] || way=tour
    for pair in "$@"; do
        label=${pair%%=*} app=${pair#*=} name="${pair%%=*}-$round"
        rm -rf "$data"
        open --env LCL_GITHUB_API_URL=http://127.0.0.1:8123 --env LCL_RELEASES_URL=http://127.0.0.1:8123/packs "$app"
        end=$((SECONDS + 40))
        until "$ui" has "$(id)" "Where should the launcher keep its files?" >/dev/null 2>&1 || [ "$SECONDS" -ge "$end" ]; do sleep 1; done
        frame=$("$ui" tree "$(id)" | grep '"Continue"' | grep AXButton | head -n 1 | sed 's/.*@//')
        if [ -z "$frame" ]; then
            echo "$label $round: no page"
            screencapture -x "$out/$name-none.png"
        else
            x=${frame%%,*} rest=${frame#*,}
            y=${rest%%+*}
            area="$x,$((y - 188)),300,30"
            screencapture -x "$out/full.png"
            title before
            "$ui" has "$(id)" "Which pack do you want to start with?" >/dev/null 2>&1
            "$ui" has UserNotificationCenter Allow >/dev/null 2>&1
            "$ui" click "$(id)" Continue mouse >/dev/null
            start=$(now) sampled=no
            if [ "$way" = tour ]; then
                sleep 3
                "$ui" has "$(id)" "Which pack do you want to start with?" >/dev/null 2>&1 && known=yes || known=no
            else
                known=-
            fi
            while :; do
                title after
                waited=$(since "$start")
                same || break
                if [ "$sampled" = no ] && over "$waited" 1; then
                    sampled=yes
                    screencapture -x "$out/$name-old-page.png"
                    ps -Ao %cpu,command -r | head -n 6 >"$out/$name-busy.txt"
                    sudo sample "$(id)" 1 -file "$out/$name-sample.txt" >/dev/null 2>&1
                fi
                over "$waited" 14 && break
            done
            if same; then
                "$RUNNER_TEMP/nudge" $((x + 40)) $((y + 90))
                sleep 1
                title after
                if same; then how="not even after the mouse moved"; else how="only after the mouse moved"; fi
                echo "$label $round $way: STUCK for $waited s, painted $how (known to accessibility: $known)"
            else
                echo "$label $round $way: $waited s (known to accessibility: $known)"
            fi
        fi
        pkill -9 -f "$program"
        sleep 1
    done
done
rm -f "$out"/*.bmp "$out/full.png"
