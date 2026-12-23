#!/usr/bin/env bash
# Lets an older version of the launcher update itself to a new one that is not released yet.
#
#   macos/check-update.sh <older disk image> <new disk image> <folder for screenshots and logs>
set -euo pipefail

older=${1:?older disk image}
new=${2:?new disk image}
results=${3:?results folder}
here=$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)
. "$here/check-tools.sh"

install_from "$new"
version=$(installed_version)
install_from "$older"
[ "$(installed_version)" != "$version" ] || fail "Both disk images hold version $version"

file=$(basename "$new")
cp "$new" "$server/$file"
serve_releases '[{"tag_name": "v'"$version"'", "prerelease": false, "published_at": "2026-01-01T00:00:00Z",
  "assets": [{"name": "'"$file"'", "browser_download_url": "'"$address/$file"'"}]}]'

start_app
old_id=$(launcher_id)
wait_for 180 "The launcher did not offer the update" ui press "$old_id" Update "Maybe Later"
sleep 2
shoot updating

updated() {
    local id
    id=$(launcher_id)
    [ "$(installed_version 2>/dev/null)" = "$version" ] && [ -n "$id" ] && [ "$id" != "$old_id" ] && has_window
}
wait_for 120 "The launcher did not come back as version $version" updated
sleep 8
shoot updated
has_window || fail "The updated launcher closed by itself"
[ ! -e /Applications/.LuminousClassicLauncher-update ] || fail "The update left files in /Applications"
codesign --verify --deep --strict "$app"
quit_app
check_log
echo "Updated to version $(installed_version)"
