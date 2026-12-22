#!/usr/bin/env bash
# Installs the launcher from its disk image and starts it twice, as a player would: it has to show its window, keep
# running and quit.
#
#   macos/check-app.sh <disk image> <folder for screenshots and logs>
set -euo pipefail

image=${1:?disk image}
results=${2:?results folder}
here=$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)
. "$here/check-tools.sh"

echo "== The disk image's window"
hdiutil attach -readonly "$image" >/dev/null
open "/Volumes/$name"
sleep 4
shoot disk-image
osascript -e 'tell application "Finder" to close every window' || true
hdiutil detach "/Volumes/$name" >/dev/null || hdiutil detach -force "/Volumes/$name"

echo "== The app"
install_from "$image"
codesign --verify --deep --strict --verbose=2 "$app"
codesign --display --verbose=2 "$app"
lipo -archs "$app/Contents/MacOS/LuminousClassicLauncher"
# Without an Apple Developer ID the answer is "rejected"; "invalid signature" would mean a broken app.
spctl --assess --type execute -vv "$app" || true

serve_releases "[]"
for start in first second; do
    echo "== The $start start"
    start_app
    sleep 8
    shoot "$start-start"
    has_window || fail "The launcher closed by itself"
    quit_app
done
check_log
