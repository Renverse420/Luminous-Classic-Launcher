#!/usr/bin/env bash
# Only on the test branch: when the Finder shows the app's icon in the windows of finished disk images, one after the
# other, on a Mac with this many programs that keep its processors busy.
#
#   macos/tour/finder/real.sh <results folder> <busy programs> <name>=<disk image>...
set -euo pipefail

results=$1 busy=$2
shift 2
here=$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)
work=$(mktemp -d)
mkdir -p "$results"
python3 -m venv "$work/python"
"$work/python/bin/pip" install --quiet --disable-pip-version-check --only-binary :all: pillow

programs=()
for ((i = 0; i < busy; i++)); do
    yes >/dev/null &
    programs+=($!)
done
trap 'kill ${programs[@]+"${programs[@]}"} 2>/dev/null || true' EXIT

# The same step as before the real check's picture; it also tells how fast this Mac is.
SECONDS=0
swiftc "$here/../../check-ui.swift" -o "$work/check-ui"
echo "This Mac: $busy busy programs, compiled in $SECONDS s (1.5.0's check: 17, 1.5.1's: 29 and 34)" | tee "$results/results.txt"

for image in "$@"; do
    "$work/python/bin/python" "$here/watch.py" "${image#*=}" "Luminous & Classic Launcher" "$results" "${image%%=*}" 60 | tee -a "$results/results.txt"
done
