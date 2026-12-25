#!/usr/bin/env bash
# Only on the test branch: after dock.sh's first steps the Dock still shows the old icon. Does anything change that
# without restarting the Dock? Each try gets a picture.
#
#   macos/tour/finder/gentle.sh <released disk image> <next disk image> <folder for pictures> <kept|not-kept>
set -euo pipefail

here=$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)
echo "== What the Dock's program mentions"
strings -a /System/Library/CoreServices/Dock.app/Contents/MacOS/Dock |
    grep -i -E "iconcache|icon.?cache|com\.apple\.dock\.[a-z.]+|applicationRegistered|applicationUnregistered|LSBundle|didUpdate|invalidateIcon|refreshIcon|flush" |
    sort -u | cut -c1-140 | head -150 >"$RUNNER_TEMP/dock-strings.txt" || true
wc -l "$RUNNER_TEMP/dock-strings.txt"

# dock.sh ends its own work with "exit"; in a shell of its own that leaves the rest to us.
LAST_STEP=06 bash "$here/tour/finder/dock.sh" "$1" "$2" "$3" "$4"
results=$3
. "$here/check-tools.sh"
cp "$RUNNER_TEMP/dock-strings.txt" "$results/"
register=/System/Library/Frameworks/CoreServices.framework/Frameworks/LaunchServices.framework/Support/lsregister
serve_releases "[]"
step() {
    echo "== $1"
    shoot "$1"
}
notify() {
    osascript -l JavaScript -e 'ObjC.import("Foundation"); $.NSDistributedNotificationCenter.defaultCenter.postNotificationNameObjectUserInfoDeliverImmediately("'"$1"'", $(), $(), true)' || true
}

notify com.apple.dock.prefchanged
sleep 6
step 07-told-about-settings
"$register" -u "$app" || true
sleep 2
"$register" -f "$app" || true
sleep 6
step 08-registered-anew
start_app
sleep 4
step 09-started
quit_app
sleep 4
mv "$app" "$HOME/away.app"
sleep 6
step 10-moved-away
mv "$HOME/away.app" "$app"
sleep 6
step 11-moved-back
start_app
sleep 4
step 12-started
quit_app
sleep 4
rm -f "$(getconf DARWIN_USER_CACHE_DIR)com.apple.dock.iconcache"
sleep 6
step 13-pictures-deleted
start_app
sleep 4
step 14-started
quit_app
sleep 4
step 15-closed
killall Dock
sleep 10
step 16-dock-restarted
