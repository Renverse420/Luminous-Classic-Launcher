#!/usr/bin/env bash
# Only on the test branch: the next version with its icon file under another name inside the app. Does the Dock take the
# new icon by itself then? (dock.sh shows that it doesn't as long as the file keeps its name.)
#
#   macos/tour/finder/renamed.sh <released disk image> <next disk image> <folder for pictures> <kept|not-kept> <icon name>
set -euo pipefail

older=$1 new=$2 results=$3 kept=$4 icon=$5
here=$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)
name="Luminous & Classic Launcher"
work=$(mktemp -d)
python3 -m venv "$work/python"
"$work/python/bin/pip" install --quiet --disable-pip-version-check --only-binary :all: --require-hashes \
    --requirement "$here/disk-image-requirements.txt"
mkdir "$work/mnt" "$work/out"
hdiutil attach -nobrowse -readonly -mountpoint "$work/mnt" "$new" >/dev/null
ditto "$work/mnt/$name.app" "$work/$name.app"
hdiutil detach "$work/mnt" >/dev/null
mv "$work/$name.app/Contents/Resources/AppIcon.icns" "$work/$name.app/Contents/Resources/$icon.icns"
plutil -replace CFBundleIconFile -string "$icon" "$work/$name.app/Contents/Info.plist"
codesign --force --sign - "$work/$name.app"
"$work/python/bin/dmgbuild" --settings "$here/disk-image.py" -D "folder=$here" -D "app=$work/$name.app" "$name" "$work/out/$(basename "$new")" >/dev/null
echo "The next version's icon file is called $(plutil -extract CFBundleIconFile raw "$work/$name.app/Contents/Info.plist"): $(ls "$work/$name.app/Contents/Resources")"
LAST_STEP=06 bash "$here/tour/finder/dock.sh" "$older" "$work/out/$(basename "$new")" "$results" "$kept"
