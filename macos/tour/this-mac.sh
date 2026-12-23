#!/usr/bin/env bash
# What kind of Mac is this, and what may our checks do at its desktop? For a CI whose Macs change without a word.
# It never fails: the checks after it do, and then this is where to look first.
#
#   at-desktop.sh bash this-mac.sh <folder for the picture>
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

echo "== The desktop"
echo "Session: $(launchctl managername) (without a desktop it is not Aqua)"
limit 20 screencapture -x "$results/screen.png" && sips -g pixelWidth -g pixelHeight "$results/screen.png" | tail -n 2
echo "== May our helper look at other programs?"
swiftc "$here/check-ui.swift" -o "$RUNNER_TEMP/check-ui"
"$RUNNER_TEMP/check-ui" window "$(pgrep -x Finder | head -n 1)"
echo "== May a script talk to the Finder?"
limit 20 osascript -e 'tell application "Finder" to count windows'
exit 0
