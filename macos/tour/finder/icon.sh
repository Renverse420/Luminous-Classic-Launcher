#!/usr/bin/env bash
# Only on the test branch: how long the Finder takes to show the app's icon in the disk image's window, with different
# files for the same icon, opened in the order given. Everything is made from the released app and the icon on main.
#
#   macos/tour/finder/icon.sh <results folder> <commit with the new icon> <old|new|srgb|light|apple>...
set -euo pipefail

results=$1 commit=$2
shift 2
here=$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)
macos=$here/../..
work=$(mktemp -d)
name="Luminous & Classic Launcher"
mkdir -p "$results"

fetch() {
    curl --silent --show-error --fail --location --output "$1" "$2"
}
raw=https://raw.githubusercontent.com/Renverse420/Luminous-Classic-Launcher
fetch "$work/old.icns" "$raw/v1.5.0/macos/AppIcon.icns"
fetch "$work/new.icns" "$raw/$commit/macos/AppIcon.icns"
fetch "$work/app.dmg" https://github.com/Renverse420/Luminous-Classic-Launcher/releases/download/v1.5.0/LuminousClassicLauncher_macOS_Intel.dmg
python3 -m venv "$work/python"
"$work/python/bin/pip" install --quiet --disable-pip-version-check --only-binary :all: --require-hashes \
    --requirement "$macos/disk-image-requirements.txt"
"$work/python/bin/pip" install --quiet --disable-pip-version-check --only-binary :all: pillow

"$work/python/bin/python" "$here/variants.py" "$work/old.icns" "$work/new.icns" "$work/icons"
iconutil --convert icns --output "$work/icons/apple.icns" "$work/icons/apple.iconset"
ls -l "$work/icons"
mkdir "$work/mnt"
hdiutil attach -nobrowse -readonly -mountpoint "$work/mnt" "$work/app.dmg" >/dev/null
ditto "$work/mnt/$name.app" "$work/$name.app"
hdiutil detach "$work/mnt" >/dev/null

# Each with a name of its own, so that no icon comes out of the Finder's memory of another one.
build() {
    local folder=$work/build/$1
    mkdir -p "$folder"
    ditto "$work/$name.app" "$folder/$name.app"
    cp "$work/icons/$1.icns" "$folder/$name.app/Contents/Resources/AppIcon.icns"
    cp "$work/icons/$1.icns" "$folder/AppIcon.icns"
    cp "$macos"/disk-image*.png "$folder/"
    plutil -replace CFBundleIdentifier -string "io.github.renverse420.icontest.$1" "$folder/$name.app/Contents/Info.plist"
    codesign --force --sign - "$folder/$name.app"
    "$work/python/bin/dmgbuild" --settings "$macos/disk-image.py" -D "folder=$folder" -D "app=$folder/$name.app" "Launcher $1" "$work/$1.dmg" >/dev/null
}
running=()
for variant in "$@"; do
    build "$variant" &
    running+=($!)
    if [ ${#running[@]} = 2 ]; then
        for id in "${running[@]}"; do wait "$id"; done
        running=()
    fi
done
for id in ${running[@]+"${running[@]}"}; do wait "$id"; done
# As after a real build, where none of the apps stays on the disk.
rm -rf "${work:?}/build" "${work:?}/${name:?}.app"

first=$1
since=$(date "+%Y-%m-%d %H:%M:%S")
for variant in "$@"; do
    "$work/python/bin/python" "$here/watch.py" "$work/$variant.dmg" "Launcher $variant" "$results" "$variant" 40 | tee -a "$results/results.txt"
    if [ "$variant" = "$first" ]; then
        log show --start "$since" --info --style compact \
            --predicate 'process CONTAINS[c] "iconservices" OR subsystem CONTAINS[c] "iconservices"' >"$results/log-$variant.txt" 2>&1 || true
        wc -l "$results/log-$variant.txt"
    fi
done
