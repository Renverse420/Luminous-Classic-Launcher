#!/usr/bin/env bash
# Only on the test branch: the released launcher, kept in the Dock and seen in the Finder, updates itself to the next
# version, which has another icon. The pictures show which icon the Finder and the Dock use before and after.
#
#   macos/tour/finder/upgrade.sh <released disk image> <next disk image> <folder for screenshots and logs>
set -euo pipefail

older=${1:?released disk image}
new=${2:?next disk image}
results=${3:?results folder}
# The folder "macos": check-tools.sh looks for its helper there.
here=$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)
. "$here/check-tools.sh"

# look <picture>: the app in the Applications folder, with big icons
look() {
    open -R "$app"
    sleep 2
    osascript -e 'tell application "Finder"' -e 'set current view of front window to icon view' \
        -e 'set icon size of icon view options of front window to 96' -e 'end tell' >/dev/null || true
    open -R "$app"
    sleep 7
    shoot "$1"
    osascript -e 'tell application "Finder" to close every window' || true
}

install_from "$new"
version=$(installed_version)
install_from "$older"
[ "$(installed_version)" != "$version" ] || fail "Both disk images hold version $version"

defaults write com.apple.dock persistent-apps -array-add '<dict><key>tile-data</key><dict><key>file-data</key><dict><key>_CFURLString</key><string>file:///Applications/Luminous%20%26%20Classic%20Launcher.app/</string><key>_CFURLStringType</key><integer>15</integer></dict></dict><key>tile-type</key><string>file-tile</string></dict>'
killall Dock
sleep 6
look 1-before

file=$(basename "$new")
cp "$new" "$server/$file"
serve_releases '[{"tag_name": "v'"$version"'", "prerelease": false, "published_at": "2026-01-01T00:00:00Z",
  "assets": [{"name": "'"$file"'", "browser_download_url": "'"$address/$file"'"}]}]'
start_app
old_id=$(launcher_id)
wait_for 180 "The launcher did not offer the update" ui press "$old_id" Update "Maybe Later"
updated() {
    local id
    id=$(launcher_id)
    [ "$(installed_version 2>/dev/null)" = "$version" ] && [ -n "$id" ] && [ "$id" != "$old_id" ] && has_window
}
wait_for 180 "The launcher did not come back as version $version" updated
sleep 8
shoot 2-updated
look 3-updated-finder
quit_app
sleep 3
look 4-closed
killall Dock Finder
sleep 10
look 5-signed-in-again
echo "Updated to version $(installed_version)"
