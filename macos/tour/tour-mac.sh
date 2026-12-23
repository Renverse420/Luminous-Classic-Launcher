# The tour on a real Mac (one of GitHub's: it adds an administrator and replaces the installed launcher).
# shellcheck shell=bash disable=SC2154
card=/Volumes/LCLSD
disc="$HOME/Downloads/Mario Kart Wii.rvz" # where a player has it; macOS asks before a program reads that folder

admin=tour password=tour-2026 # an administrator of our own; this Mac is thrown away after the run
[ -x "$RUNNER_TEMP/tour-ui" ] || swiftc -O "$tour/tour-ui.swift" -o "$RUNNER_TEMP/tour-ui" || fail "The tour's eyes and hands did not compile"
look() { "$RUNNER_TEMP/tour-ui" "$@"; }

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

# wait_to_see <seconds> <program> <text>
wait_to_see() {
    local end=$((SECONDS + $1))
    until look has "$2" "$3" >/dev/null 2>&1; do
        if [ "$SECONDS" -ge "$end" ]; then
            echo "Not seen: $3 in $2"
            return 1
        fi
        sleep 1
    done
    sleep 1
}

# window_within <seconds>: a process alone says little, because macOS holds an app it asks about
window_within() {
    local end=$((SECONDS + $1))
    until has_window; do
        [ "$SECONDS" -lt "$end" ] || return 1
        sleep 1
    done
}

is_running() { [ -n "$(launcher_id)" ]; }

# During the start's wheel, which stays up to 10 seconds, and with the main window
closes_after="2 13"
start_silent() {
    open --env "HTTPS_PROXY=$silent" --env "LCL_GITHUB_API_URL=$address" --env "LCL_RELEASES_URL=$address/packs" "$app"
    wait_for 60 "The launcher did not show its window" has_window
}
ask_to_quit() { osascript -e 'tell application id "io.github.renverse420.LuminousClassicLauncher" to quit' || true; }

# install_like_a_player <disk image>: opens the download (a browser has marked it), drags the app to Applications, opens
# it there and allows it in System Settings. "open" waits as long as macOS asks something, so it runs in the background.
install_like_a_player() {
    local marked mark end why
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
    echo "The app's mark: $(xattr -p com.apple.quarantine "$app")"
    codesign --verify --deep --strict --verbose=2 "$app"
    spctl --assess --type execute -vv "$app"
    osascript -e 'tell application "Finder" to close every window'

    open "$app" &
    wait_to_see 60 CoreServicesUIAgent Done
    picture blocked
    look tree CoreServicesUIAgent
    look click CoreServicesUIAgent Done press
    sleep 3

    open "x-apple.systempreferences:com.apple.settings.PrivacySecurity.extension?Security"
    wait_to_see 60 "System Settings" "Open Anyway"
    sleep 2
    picture open-anyway
    look click "System Settings" "Open Anyway" press
    wait_to_see 30 CoreServicesUIAgent "Open Anyway"
    picture open-anyway-question
    look click CoreServicesUIAgent "Open Anyway" press
    if wait_to_see 20 coreautha OK; then
        look tree coreautha
        look fill coreautha 1 "$admin"
        look fill coreautha 2 "$password"
        picture open-anyway-password
        look key 36
        if ! window_within 20; then
            look type coreautha 2 "$password"
            look key 36
        fi
        why="macOS takes no presses, clicks or keys of a program there"
        window_within 40 || true
    else
        # Codemagic's Macs: "Error -60005 creating authorization", probably because their list of rights is from 2022.
        why="it did not come up, because this Mac refuses by itself"
    fi
    if has_window; then
        echo "ok      it opened after Open Anyway ($SECONDS s)"
    else
        echo "NOT TRIED  the password window: $why"
        picture open-anyway-refused
        look click coreautha Cancel press
        sleep 3
        pkill -9 -f "Contents/MacOS/LuminousClassicLauncher"
        # The mark macOS leaves on an app that its user has moved with the Finder (0x0100) and allowed (0x0040). The files in
        # the app keep theirs, as after a real "Open Anyway".
        mark=$(xattr -p com.apple.quarantine "$app")
        xattr -w com.apple.quarantine "01c3;${mark#*;}" "$app"
        open "$app" &
        if is "It opens with an allowed app's mark" window_within 60; then :; else
            xattr -dr com.apple.quarantine "$app"
            open "$app" &
            is "It opens without the mark" window_within 60
        fi
    fi
    echo "Its mark now: $(xattr -p com.apple.quarantine "$app" 2>&1), runs from: $(ps -o command= -p "$(launcher_id)")"
    sleep 5
    picture allowed
    pkill -x "System Settings"
    quit_app
    rm -rf "$data"
}

get_app() {
    touch "$work/began"
    sw_vers
    csrutil status
    permissions >"$results/permissions.txt"
    sudo spctl --global-enable 2>&1 || true
    echo "Gatekeeper: $(spctl --status 2>&1)"
    sudo sysadminctl -addUser "$admin" -fullName Tour -password "$password" -admin 2>&1
    install_like_a_player "$image"
}

# On a Mac the app is in Applications already; only its files' folder can be chosen.
choose_place() {
    go 20 - "Where should the launcher keep its files?"
    picture files
    go 20 Continue "Which pack do you want to start with?"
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

# What macOS and Dolphin itself ask at a start; Dolphin's own question: may it report to its developers?
answer_dolphin() {
    answer_macos
    look tree Dolphin | grep -E "StaticText|Button" | head -n 12
    look click Dolphin No press
}

# The last picture has to show the pack's own green (see tourgame.py) in Dolphin's window.
the_pack_runs() {
    local green
    green=$(look green "$results/$(printf %02d "$shot")-"*.png)
    echo "Dolphin's window: $(look titles Dolphin 2>&1)"
    is "the pack runs in Dolphin (${green:-0} % of the picture are its green)" [ "${green:-0}" -ge 10 ]
}

end_dolphin() { pkill -9 -f "Dolphin.app/Contents/MacOS/Dolphin" || echo "Dolphin had already ended"; }

stop_dolphin() {
    answer_dolphin
    sleep 8
    picture play-goes-on
    the_pack_runs
    pkill -P "$watcher" || true
    kill "$watcher" || true
    end_dolphin
    cat "$results/dolphin.txt"
    echo "Dolphin's renderer: $(grep -i backend "$data/Dolphin/User/Config/Dolphin.ini" || echo "none named, so its own choice")"
    is "Dolphin was started with the pack" grep -q -- " -e " "$results/dolphin.txt"
    find "$data/Dolphin/User" -maxdepth 2 | head -n 40
}

# Dolphin can write a log, but only from the second start on: the first one has to be like a player's. When the pack does
# not run there either, Dolphin is started without the launcher, to see what it ends with: 137 = still running when it was
# stopped here, 0 = by itself, others = a crash; and once more without graphics.
play_with_log() {
    local user=$data/Dolphin/User dolphin=$data/Dolphin/App/Dolphin.app graphics id
    [ -d "$user/Config" ] || return 0
    is "Dolphin's signature is whole" codesign --verify --deep --strict "$dolphin"
    spctl --assess --type execute -vv "$dolphin"
    codesign -d --entitlements - "$dolphin" 2>&1 | grep -E "Key|Bool" | paste -sd " " -
    printf '%s = True\n' "[Logs]" BOOT COMMON CORE DIO MASTER Video "Host GPU" | sed '1s/ = True//' >"$user/Config/Logger.ini"
    printf '%s\n' "[Options]" "WriteToFile = True" "Verbosity = 4" >>"$user/Config/Logger.ini"
    open "$app" &
    sleep 2
    look click "$(launcher_id)" Play mouse
    sleep 8
    answer_dolphin
    sleep 6
    picture play-again
    the_pack_runs && graphics=fine
    end_dolphin
    cp "$user/Logs/dolphin.log" "$results/dolphin.log" && head -n 60 "$user/Logs/dolphin.log" | cut -c1-220
    [ -z "${graphics:-}" ] || return 0
    for graphics in "" Null; do
        "$dolphin/Contents/MacOS/Dolphin" -b -e "$data/Luminous.json" -u "$user" ${graphics:+"--config=Dolphin.Core.GFXBackend=$graphics"} &
        id=$!
        sleep 8
        answer_dolphin
        sleep 6
        picture "by-hand-$graphics"
        kill -9 "$id"
        wait "$id"
        echo "Started by hand (graphics: ${graphics:-its own choice}), Dolphin ended with $?"
        cp "$user/Logs/dolphin.log" "$results/dolphin-by-hand-$graphics.log"
    done
}

# macOS's own reports about programs that crashed since the tour began; a program that is told to stop leaves none.
crashes() {
    local report none=yes
    while IFS= read -r report; do
        none=
        cp "$report" "$results/"
        wrong "A program crashed: $(basename "$report")"
        head -c 1500 "$report"
        echo
    done < <(find "$HOME/Library/Logs/DiagnosticReports" /Library/Logs/DiagnosticReports -name '*.ips' -newer "$work/began" 2>/dev/null | grep -E "Dolphin|Luminous")
    [ -z "$none" ] || echo "ok      no program crashed"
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

choose_card() { go 20 "LCLSD*" Without; }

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
    # TOUR_UPDATE: on Apple silicon the Intel version moves on to the other one.
    file=$(basename "${TOUR_UPDATE:-$image}")
    cp "${TOUR_UPDATE:-$image}" "$server/$file"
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
    echo "It is for: $(lipo -archs "$app/Contents/MacOS/LuminousClassicLauncher")"
    echo "Installed: $(installed_version); its mark: $(xattr -p com.apple.quarantine "$app" 2>&1)"
    echo "What macOS noted about the launcher:"
    permissions LuminousClassicLauncher
    quit_app
}
