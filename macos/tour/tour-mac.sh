# The tour on a real Mac (one of GitHub's: it replaces the installed launcher).
# shellcheck shell=bash disable=SC2154
card=/Volumes/LCLSD
disc="$HOME/Downloads/Mario Kart Wii.rvz" # where a player has it; macOS asks before a program reads that folder

swiftc -O "$tour/tour-ui.swift" -o "$work/tour-ui" || fail "The tour's eyes and hands did not compile"
look() { "$work/tour-ui" "$@"; }

# permissions [<only lines with this>]: what macOS lets which program do
permissions() {
    for base in "/Library" "$HOME/Library"; do
        sudo sqlite3 "$base/Application Support/com.apple.TCC/TCC.db" "select service, client, auth_value from access" 2>&1 | grep -F -- "${1:-}"
    done | sort | uniq
}

# macOS's own questions, such as whether the launcher may read a removable disk: a picture, their words, then Allow.
answer_macos() {
    look has UserNotificationCenter Allow >/dev/null 2>&1 || return 0
    picture macos-asks
    echo "macOS asks: $(look tree UserNotificationCenter | grep StaticText)"
    look click UserNotificationCenter Allow press || look click UserNotificationCenter Allow mouse
    sleep 2
}

# press_when_there <seconds> <program> <button>
press_when_there() {
    local end=$((SECONDS + $1))
    until look click "$2" "$3" press 2>/dev/null; do
        [ "$SECONDS" -lt "$end" ] || return 1
        sleep 1
    done
}

is_running() { [ -n "$(launcher_id)" ]; }

# is_allowed: opens the app (in the background, because "open" waits as long as macOS asks something)
is_allowed() {
    local end=$((SECONDS + 25))
    open "$app" &
    until is_running; do
        [ "$SECONDS" -lt "$end" ] || return 1
        sleep 1
    done
}

# install_like_a_player <disk image>: opens the download (a browser has marked it), drags the app to Applications, opens
# it there and presses Open Anyway in System Settings. That asks for the player's password, which nobody knows here, so
# the app gets the mark of an allowed one instead.
install_like_a_player() {
    local marked end mark
    rm -rf "$app" "$data" "$work/download"
    mkdir "$work/download"
    marked=$work/download/$(basename "$1")
    cp "$1" "$marked"
    xattr -w com.apple.quarantine "0083;$(printf %x "$(date +%s)");Safari;$(uuidgen)" "$marked"
    open "$marked"
    end=$((SECONDS + 40))
    until [ -d "/Volumes/$name/$name.app" ] || [ "$SECONDS" -ge "$end" ]; do sleep 1; done
    sleep 5
    picture disk-image
    osascript - "/Volumes/$name/$name.app" /Applications <<'SCRIPT'
on run {theApp, theFolder}
    set appAlias to POSIX file theApp as alias
    set folderAlias to POSIX file theFolder as alias
    tell application "Finder" to duplicate appAlias to folderAlias with replacing
end run
SCRIPT
    is "Finder copied the app" test -d "$app"
    hdiutil detach "/Volumes/$name" >/dev/null || hdiutil detach -force "/Volumes/$name"
    mark=$(xattr -p com.apple.quarantine "$app")
    echo "The app's mark: $mark"
    codesign --verify --deep --strict --verbose=2 "$app"
    spctl --assess --type execute -vv "$app"
    osascript -e 'tell application "Finder" to close every window'

    if is_allowed; then echo "macOS asked nothing"; fi
    picture blocked
    look tree CoreServicesUIAgent
    press_when_there 10 CoreServicesUIAgent Done || echo "No message with Done"
    sleep 2

    open "x-apple.systempreferences:com.apple.settings.PrivacySecurity.extension?Security"
    sleep 6
    picture open-anyway
    look tree "System Settings" | grep -B 3 -A 3 "Open Anyway"
    press_when_there 40 "System Settings" "Open Anyway" || echo "No Open Anyway in the settings"
    sleep 4
    picture open-anyway-2
    echo "Windows of: $(look programs)"
    look tree CoreServicesUIAgent
    if press_when_there 10 CoreServicesUIAgent "Open Anyway"; then sleep 4; fi
    picture open-anyway-3
    echo "Windows of: $(look programs)"
    osascript -e 'tell application "System Events" to key code 53'
    sleep 1
    pkill -x "System Settings"
    pkill -x SecurityAgent
    sleep 2

    xattr -w com.apple.quarantine "00c3${mark#0083}" "$app"
    if is_allowed; then
        echo "ok      it opens with the mark of an allowed app: $(xattr -p com.apple.quarantine "$app" 2>&1)"
    else
        picture still-blocked
        press_when_there 5 CoreServicesUIAgent Done
        echo "Still blocked with the mark of an allowed app; without a mark now"
        xattr -dr com.apple.quarantine "$app"
        is "It opens" is_allowed
    fi
    sleep 5
    quit_app
    rm -rf "$data"
}

get_app() {
    sw_vers
    csrutil status
    permissions >"$results/permissions.txt"
    sudo spctl --global-enable 2>&1 || true
    echo "Gatekeeper: $(spctl --status 2>&1)"
    install_like_a_player "$image"
}

install_dolphin() { go 240 "Download and manage Dolphin for me" "Select your game"; }

pick_file() {
    look click "$(launcher_id)" "Select game file" mouse
    sleep 5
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
    picture picked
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

app_menu() {
    osascript -e "tell application \"System Events\" to click menu bar item 2 of menu bar 1 of (first process whose unix id is $(launcher_id))"
    sleep 1
    picture menu
    osascript -e 'tell application "System Events" to key code 53'
}

insert_card() {
    hdiutil create -size 128m -fs "MS-DOS FAT32" -volname LCLSD "$work/card.dmg"
    hdiutil attach "$work/card.dmg"
}

choose_card() { go 20 "$card*" Without; }

eject_card() { hdiutil detach "$card" || hdiutil detach -force "$card"; }

open_folder() {
    local shown
    look click "$(launcher_id)" Open mouse
    sleep 4
    picture finder
    shown=$(osascript -e 'tell application "Finder" to get POSIX path of (target of front Finder window as alias)' 2>&1)
    is "Finder shows the pack folder ($shown)" test "${shown%/}" = "$data/Packs/Luminous"
    osascript -e 'tell application "Finder" to close every window'
    open "$app" &
    sleep 2
}

# An older version that Finder installed and the player allowed: macOS may protect such an app from changes.
update_as_installed() {
    local version file old_id end
    [ -n "$older" ] || return 0
    version=$(installed_version)
    install_like_a_player "$older"
    echo "Installed: $(installed_version), new: $version"
    file=$(basename "$image")
    cp "$image" "$server/$file"
    echo '[{"tag_name": "v'"$version"'", "prerelease": false, "published_at": "2026-01-01T00:00:00Z",
      "assets": [{"name": "'"$file"'", "browser_download_url": "'"$address/$file"'"}]}]' >"$server/repos/Renverse420/Luminous-Classic-Launcher/releases"
    start_app
    old_id=$(launcher_id)
    end=$((SECONDS + 60))
    until look has "$old_id" "Maybe Later" >/dev/null 2>&1 && look click "$old_id" Update press; do
        if [ "$SECONDS" -ge "$end" ]; then
            wrong "The launcher offered no update"
            return
        fi
        answer_macos
        sleep 1
    done
    end=$((SECONDS + 90))
    until [ "$(installed_version 2>/dev/null)" = "$version" ] && is_running && [ "$(launcher_id)" != "$old_id" ] && has_window; do
        if [ "$SECONDS" -ge "$end" ]; then
            wrong "The launcher did not replace itself"
            break
        fi
        answer_macos
        sleep 1
    done
    sleep 8
    picture updated-as-installed
    echo "Installed: $(installed_version); its mark: $(xattr -p com.apple.quarantine "$app" 2>&1)"
    echo "What macOS noted about the launcher:"
    permissions LuminousClassicLauncher
    quit_app
}
