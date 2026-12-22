# The tour on a real Mac (one of GitHub's: it changes Gatekeeper's setting and replaces the installed launcher).
# shellcheck shell=bash disable=SC2154
card=/Volumes/LCLSD
disc="$HOME/Downloads/Mario Kart Wii.rvz" # where a player has it; macOS asks before a program reads that folder

# permissions [<only lines with this>]: what macOS lets which program do
permissions() {
    for base in "/Library" "$HOME/Library"; do
        sudo sqlite3 "$base/Application Support/com.apple.TCC/TCC.db" "select service, client, auth_value from access" 2>&1 | grep -F -- "${1:-}"
    done | sort | uniq
}

# finder_copy <app on a disk image>: what dragging it to Applications does
finder_copy() {
    osascript - "$1" /Applications <<'SCRIPT'
on run {source, target}
    tell application "Finder" to duplicate (POSIX file source as alias) to (POSIX file target as alias) with replacing
end run
SCRIPT
}

# What a player does: opens the download (a browser has marked it), drags the app to Applications and opens it there.
get_app() {
    sw_vers
    csrutil status
    permissions >"$results/permissions.txt"
    echo "Gatekeeper: $(spctl --status 2>&1)"
    sudo spctl --global-enable 2>&1 || true
    echo "Gatekeeper: $(spctl --status 2>&1)"
    rm -rf "$app" "$data"
    cp "$image" "$work/$(basename "$image")"
    xattr -w com.apple.quarantine "0083;$(printf %x "$(date +%s)");Safari;$(uuidgen)" "$work/$(basename "$image")"
    open "$work/$(basename "$image")"
    sleep 8
    picture disk-image
    finder_copy "/Volumes/$name/$name.app"
    is "Finder copied the app" test -d "$app"
    echo "The app's mark: $(xattr -p com.apple.quarantine "$app" 2>&1)"
    codesign --verify --deep --strict --verbose=2 "$app"
    spctl --assess --type execute -vv "$app"
    osascript -e 'tell application "Finder" to close every window'
    open "$app" &
    sleep 10
    picture first-open-blocked
    osascript -l JavaScript -e 'const e = Application("System Events"); e.processes.whose({ name: "CoreServicesUIAgent" })[0].windows().flatMap(w => w.entireContents()).map(x => { try { return x.role() + " " + (x.title() || x.value() || ""); } catch { return ""; } }).join("\n")'
    osascript -l JavaScript -e 'const w = Application("System Events").processes.whose({ name: "CoreServicesUIAgent" })[0].windows(); for (const x of w) for (const b of x.buttons()) if (["Done", "OK", "Cancel"].includes(b.title())) { b.click(); break; }'
    sleep 2
    open "x-apple.systempreferences:com.apple.settings.PrivacySecurity.extension?Security"
    sleep 6
    picture open-anyway
    osascript -e 'tell application "System Settings" to quit'
    # "Open Anyway" needs the user's password; this has the same result.
    xattr -dr com.apple.quarantine "$app"
    hdiutil detach "/Volumes/$name" >/dev/null || hdiutil detach -force "/Volumes/$name"
}

install_dolphin() { go 240 "Download and manage Dolphin for me" "Select your game"; }

pick_file() {
    look click "$(launcher_id)" "Select game file" mouse
    sleep 3
    picture picker
    osascript - "$1" <<'SCRIPT'
on run {theFile}
    tell application "System Events"
        keystroke "g" using {command down, shift down}
        delay 2
        keystroke theFile
        delay 2
        key code 36
        delay 2
        key code 36
    end tell
end run
SCRIPT
    sleep 2
}

watch_dolphin() {
    (while :; do
        pgrep -lf "Dolphin.app/Contents/MacOS/Dolphin"
        sleep 0.2
    done | awk '!seen[$0]++ { print; fflush() }' >"$results/dolphin.txt") &
    watcher=$!
}

stop_dolphin() {
    pkill -P "$watcher" || true
    kill "$watcher" || true
    pkill -f "Dolphin.app/Contents/MacOS/Dolphin" || echo "Dolphin had already ended"
    cat "$results/dolphin.txt"
    is "Dolphin was started with the pack" grep -q -- " -e " "$results/dolphin.txt"
    find "$data/Dolphin/User" -maxdepth 2 | head -n 40
}

insert_card() {
    hdiutil create -size 64m -fs "MS-DOS FAT32" -volname LCLSD "$work/card.dmg"
    hdiutil attach "$work/card.dmg"
}

choose_card() { go 20 "$card*" Without; }

# check-update.sh once more, but Finder copies the app from a marked disk image. macOS may protect such an app from changes.
update_as_installed() {
    [ -n "$older" ] || return 0
    mkdir -p "$work/finder"
    cp "$here"/check-* "$work/finder/"
    declare -f finder_copy >>"$work/finder/check-tools.sh"
    sed -i "" 's#^    ditto .*#    finder_copy "$volume/$name.app"; xattr "$app"; xattr -dr com.apple.quarantine "$app"#' "$work/finder/check-tools.sh"
    grep -c "finder_copy \"" "$work/finder/check-tools.sh"
    cp "$older" "$work/older.dmg"
    xattr -w com.apple.quarantine "0083;$(printf %x "$(date +%s)");Safari;$(uuidgen)" "$work/older.dmg"
    kill "$server_id" # the check starts its own on the same port
    server_id=""
    is "It updated itself" bash "$work/finder/check-update.sh" "$work/older.dmg" "$image" "$results/finder-update"
    echo "What macOS noted about the launcher:"
    permissions LuminousClassicLauncher
}

eject_card() { hdiutil detach "$card" || hdiutil detach -force "$card"; }

open_folder() {
    local shown
    look click "$(launcher_id)" Open mouse
    sleep 4
    picture finder
    shown=$(osascript -e 'tell application "Finder" to get POSIX path of (target of front Finder window as alias)' 2>&1)
    is "Finder shows the pack folder ($shown)" test "${shown%/}" = "$data/Packs/Luminous"
    osascript -e 'tell application "Finder" to close every window'
    open "$app"
    sleep 2
}
