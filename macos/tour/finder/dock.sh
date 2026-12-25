#!/usr/bin/env bash
# Only on the test branch: what makes the Dock take a new icon after the launcher has updated itself? One remedy after
# the other, the gentlest first, each with a picture of the screen.
#
#   macos/tour/finder/dock.sh <released disk image> <next disk image> <folder for pictures> <kept|not-kept: in the Dock>
set -euo pipefail

older=${1:?released disk image}
new=${2:?next disk image}
results=${3:?results folder}
kept=${4:?kept or not-kept}
# The folder "macos": check-tools.sh looks for its helper there.
here=$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)
. "$here/check-tools.sh"
register=/System/Library/Frameworks/CoreServices.framework/Frameworks/LaunchServices.framework/Support/lsregister

tile() {
    defaults read com.apple.dock persistent-apps | grep -A 14 -B 6 "Luminous" | grep -E "mod-date|_CFURLString |label|bundle-id" || echo "not in the Dock's list"
}

step() {
    echo "== $1"
    shoot "$1"
}

install_from "$new"
version=$(installed_version)
stat -f "new app folder: changed %Sm" "$app"
install_from "$older"
stat -f "released app folder: changed %Sm" "$app"

if [ "$kept" = kept ]; then
    defaults write com.apple.dock persistent-apps -array-add '<dict><key>tile-data</key><dict><key>file-data</key><dict><key>_CFURLString</key><string>file:///Applications/Luminous%20%26%20Classic%20Launcher.app/</string><key>_CFURLStringType</key><integer>15</integer></dict></dict><key>tile-type</key><string>file-tile</string></dict>'
    killall Dock
    sleep 6
fi
step 01-before
tile

file=$(basename "$new")
cp "$new" "$server/$file"
serve_releases '[{"tag_name": "v'"$version"'", "prerelease": false, "published_at": "2026-01-01T00:00:00Z",
  "assets": [{"name": "'"$file"'", "browser_download_url": "'"$address/$file"'"}]}]'
start_app
sleep 4
step 02-old-version-runs
old_id=$(launcher_id)
wait_for 180 "The launcher did not offer the update" ui press "$old_id" Update "Maybe Later"
updated() {
    local id
    id=$(launcher_id)
    [ "$(installed_version 2>/dev/null)" = "$version" ] && [ -n "$id" ] && [ "$id" != "$old_id" ] && has_window
}
wait_for 180 "The launcher did not come back as version $version" updated
sleep 8
step 03-updated-runs
tile
quit_app
sleep 4
step 04-closed
start_app
sleep 4
step 05-started-again
quit_app
sleep 30
step 06-closed-for-half-a-minute
[ "${LAST_STEP:-12}" != 06 ] || exit 0
touch "$app"
sleep 8
step 07-touched
"$register" -f "$app"
sleep 8
step 08-registered
start_app
sleep 4
step 09-started-after-that
quit_app
sleep 4
step 10-closed-after-that
tile
killall Dock
sleep 10
step 11-dock-restarted
tile
cache=$(getconf DARWIN_USER_CACHE_DIR)com.apple.dock.iconcache
ls -l "$cache" || true
rm -f "$cache"
killall Dock
sleep 10
step 12-dock-without-its-pictures
tile
