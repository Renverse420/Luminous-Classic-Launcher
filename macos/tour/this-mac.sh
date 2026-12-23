#!/usr/bin/env bash
# What kind of Mac is this, and what may our checks do on it? For a CI whose Macs we don't know yet. It never fails.
#
#   this-mac.sh <folder for the picture>
set -uo pipefail
here=$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)
results=${1:?folder}
mkdir -p "$results" "${RUNNER_TEMP:?}"
# macOS has no "timeout", and a question of macOS that nobody answers would hold everything up.
limit() { perl -e 'alarm shift; exec @ARGV' "$@"; }

echo "== The machine"
sw_vers
sysctl -n machdep.cpu.brand_string hw.ncpu hw.memsize
df -h / | tail -n 1
csrutil status
for tool in dotnet swiftc python3 sqlite3; do echo "$tool: $(command -v "$tool" || echo no)"; done

echo "== The screen (Aqua: somebody is signed in at it)"
launchctl managername
system_profiler SPDisplaysDataType 2>/dev/null | grep -E "Chipset|Resolution|Metal"
limit 20 screencapture -x "$results/screen.png" && ls -l "$results/screen.png"

echo "== Which programs started us (macOS gives its permissions to one of them)"
id=$$
while [ "${id:-0}" -gt 1 ]; do
    ps -o pid=,ppid=,comm= -p "$id"
    id=$(ps -o ppid= -p "$id" | tr -d ' ')
done

echo "== May our helper look at other programs?"
swiftc "$here/check-ui.swift" -o "$RUNNER_TEMP/check-ui"
"$RUNNER_TEMP/check-ui" window "$(pgrep -x Finder | head -n 1)"
echo "== May a script talk to the Finder?"
limit 20 osascript -e 'tell application "Finder" to count windows'

echo "== The permissions this Mac was set up with"
for database in "/Library/Application Support/com.apple.TCC/TCC.db" "$HOME/Library/Application Support/com.apple.TCC/TCC.db"; do
    echo "-- $database"
    limit 20 sudo -n sqlite3 "$database" "select service, client, auth_value, indirect_object_identifier from access order by service, client"
done
exit 0
