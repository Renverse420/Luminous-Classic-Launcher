#!/usr/bin/env bash
# Only on the test branch: a player's released launcher, set up and shown in the Dock, updates itself to the next version
# with another icon. The launcher has to delete the Dock's picture store, once, so that the Dock shows the new icon when
# it starts the next time (at the next sign-in; here it is restarted). The Mac and its files are named in final.yml.
#
#   macos/tour/finder/final.sh <released disk image> <next disk image> <folder for pictures> <kept|not-kept: in the Dock>
set -euo pipefail

older=${1:?released disk image}
new=${2:?next disk image}
results=${3:?results folder}
kept=${4:?kept or not-kept}
# The folder "macos": check-tools.sh looks for its helper there.
here=$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)
. "$here/check-tools.sh"
store=$(getconf DARWIN_USER_CACHE_DIR)com.apple.dock.iconcache

step() {
    echo "== $1; the Dock's store: $([ -e "$store" ] && echo there || echo gone)"
    shoot "$1"
}

install_from "$new"
version=$(installed_version)
install_from "$older"
# Someone who has the launcher already: set up, not a new player.
mkdir -p "$data"
echo '{ "OnboardingCompleted": true }' >"$data/config.json"
if [ "$kept" = kept ]; then
    defaults write com.apple.dock persistent-apps -array-add '<dict><key>tile-data</key><dict><key>file-data</key><dict><key>_CFURLString</key><string>file:///Applications/Luminous%20%26%20Classic%20Launcher.app/</string><key>_CFURLStringType</key><integer>15</integer></dict></dict><key>tile-type</key><string>file-tile</string></dict>'
    killall Dock
    sleep 6
fi
step 01-before
[ -e "$store" ] || fail "This Dock keeps its pictures somewhere else"

file=$(basename "$new")
cp "$new" "$server/$file"
serve_releases '[{"tag_name": "v'"$version"'", "prerelease": false, "published_at": "2026-01-01T00:00:00Z",
  "assets": [{"name": "'"$file"'", "browser_download_url": "'"$address/$file"'"}]}]'
start_app
sleep 4
step 02-old-version-runs
[ -e "$store" ] || fail "The released version has deleted the store?"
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
grep -E "ShownIcon|OnboardingCompleted" "$data/config.json" || true
[ ! -e "$store" ] || fail "The Dock's pictures are still there"
quit_app
sleep 4
step 04-closed
killall Dock
sleep 12
step 05-dock-started-anew
[ -e "$store" ] || fail "The Dock has made no new store"
start_app
sleep 8
step 06-runs
[ -e "$store" ] || fail "The launcher deletes the store at every start"
quit_app
sleep 4
step 07-closed
grep -hE "\[(WRN|ERR|FTL)\]" "$data"/logs/*.txt | grep -v -E "Settings validation|OpenGL" || true
check_log >/dev/null
echo "Updated to version $(installed_version)"
