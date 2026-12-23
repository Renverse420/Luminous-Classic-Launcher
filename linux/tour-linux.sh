# The tour on Linux: one of GitHub's machines, with the small desktop of desktop.sh.
# shellcheck shell=bash disable=SC2034,SC2154
app=$HOME/Downloads/$(basename "$image") # a single file, where a browser puts it
data=${XDG_CONFIG_HOME:-$HOME/.config}/LuminousClassicLauncher
disc="$HOME/Downloads/Mario Kart Wii.rvz"
card="/media/$(id -un)/WII SD" # where desktops show a card
big_card="/media/$(id -un)/BIG SD" # one as cards above 32 GB are sold: exFAT
dolphin=$HOME/.var/app/org.DolphinEmu.dolphin-emu # what Dolphin's Flatpak may write
dolphin_config=$dolphin/config/dolphin-emu

look() { "$tour/../../linux/tour-ui.py" "$@"; }
ui() { look "$@"; }
shoot() { import -window root "$results/$1.png" || echo "No screenshot: $1"; }
launcher_id() { pgrep -f "^$app" | head -n 1 || true; }
answer_macos() { :; }
app_menu() { :; }

# put_app <file>: what a browser does; a downloaded file can't be started before its owner allows it
put_app() {
    rm -rf "$app" "$data"
    mkdir -p "$(dirname "$app")"
    cp "$1" "$app"
    chmod 644 "$app"
    if "$app" 2>/dev/null; then echo "It started without permission?"; else echo "As downloaded: $? (126 = may not be started)"; fi
    chmod +x "$app"
}

get_app() {
    touch "$work/began"
    . /etc/os-release
    echo "$PRETTY_NAME, $(uname -m), $(ldd --version | head -n 1)"
    echo "Flatpak: $(flatpak --version 2>/dev/null || echo "none, as on a new Ubuntu")"
    put_app "$image"
}

placed=$HOME/.local/share/LuminousClassicLauncher
saved=${XDG_CONFIG_HOME:-$HOME/.config}/luminous-classic-launcher-appdata-location
entry=$HOME/.local/share/applications/luminous-classic-launcher.desktop

# The launcher installs itself, starts from there and has an entry in the app menu.
choose_place() {
    local first=$data
    go 20 - "Install it or keep it portable?"
    picture question
    go 20 "Install on this PC" "Where should it be installed?"
    picture install-folder
    look click "$(launcher_id)" Install mouse
    app=$placed/LuminousClassicLauncher
    data=$placed/Data
    wait_for 60 "The installed launcher did not show its window" has_window
    go 20 - "Which pack do you want to start with?"
    is "the program and its data are in $placed" test -x "$app" -a -f "$data/config.json"
    is "its folder is saved" grep -qx "$data" "$saved"
    is "nothing is left in $first" test ! -e "$first"
    cat "$entry"
    is "the entry has a picture" test -s "$HOME/.local/share/icons/hicolor/256x256/apps/luminous-classic-launcher.png"
    quit_app
    LCL_GITHUB_API_URL=$address LCL_RELEASES_URL=$address/packs gio launch "$entry" >>"$results/launcher-says.txt" 2>&1 &
    wait_for 60 "The app menu's entry did not start it" has_window
    go 20 - "Which pack do you want to start with?"
}

# Settings make the installed launcher portable where it is.
become_portable() {
    local old_id end
    python3 -c 'import json, sys
settings = json.load(open(sys.argv[1]))
settings["OnboardingCompleted"] = True
json.dump(settings, open(sys.argv[1], "w"))' "$data/config.json"
    echo '[]' >"$server/repos/Renverse420/Luminous-Classic-Launcher/releases"
    start_app
    go 20 "Config Not Finished" "Make it portable"
    picture settings-launcher
    go 20 "Make it portable" Cancel
    picture portable-window
    old_id=$(launcher_id)
    look click "$old_id" "^Make it portable" mouse
    end=$((SECONDS + 60))
    until [ -n "$(launcher_id)" ] && [ "$(launcher_id)" != "$old_id" ] && has_window; do
        if [ "$SECONDS" -ge "$end" ]; then
            wrong "The portable launcher did not start"
            return
        fi
        sleep 1
    done
    sleep 4
    picture portable
    is "it is portable now" test -f "$placed/portable-lcl.txt" -a -f "$data/config.json"
    is "its folder is not saved elsewhere" test ! -e "$saved"
    is "the app menu's entry is gone" test ! -e "$entry"
    quit_app
    become_installed
}

# Taken along to another folder, and installed on this computer from there.
become_installed() {
    local stick="$HOME/my stick/launcher" end
    mkdir -p "$(dirname "$stick")"
    mv "$placed" "$stick"
    app=$stick/LuminousClassicLauncher
    start_app
    go 20 "Config Not Finished" "Install on this PC"
    picture settings-portable
    go 20 "Install on this PC" Cancel
    picture install-window
    look click "$(launcher_id)" "^Install" mouse
    app=$placed/LuminousClassicLauncher
    end=$((SECONDS + 60))
    until [ -n "$(launcher_id)" ] && has_window; do
        if [ "$SECONDS" -ge "$end" ]; then
            wrong "The installed launcher did not start"
            return
        fi
        sleep 1
    done
    sleep 4
    picture installed-again
    is "it is installed now" test -x "$app" -a -f "$data/config.json" -a ! -e "$placed/portable-lcl.txt"
    is "its folder is saved" grep -qx "$data" "$saved"
    is "the app menu has it again" grep -q "$app" "$entry"
    is "the portable folder is gone" test ! -e "$stick"
    quit_app
}

start_app() {
    LCL_GITHUB_API_URL=$address LCL_RELEASES_URL=$address/packs nohup "$app" >>"$results/launcher-says.txt" 2>&1 &
    wait_for 60 "The launcher did not show its window" has_window
}

# With the main window: nothing closes the start's wheel here
closes_after=13
start_silent() { HTTPS_PROXY=$silent start_app; }

# What the X in its title bar does
ask_to_quit() {
    local window
    for window in $(xdotool search --all --onlyvisible --pid "$(launcher_id)" --name '.*'); do wmctrl -i -c "$window"; done
}
quit_app() {
    ask_to_quit
    wait_for 20 "The launcher did not quit" is_gone
}

# The launcher installs Flatpak when there is none, then Dolphin for this user: some 700 MB.
install_dolphin() {
    local end=$((SECONDS + 600))
    look click "$(launcher_id)" "Download and manage Dolphin for me" mouse
    until look has "$(launcher_id)" "Select your game" >/dev/null 2>&1; do
        if [ "$SECONDS" -ge "$end" ] || look has "$(launcher_id)" Retry >/dev/null 2>&1; then
            wrong "Dolphin was not installed: $(look tree "$(launcher_id)" | grep "could not")"
            exit 1 # nothing after it could work
        fi
        sleep 2
    done
    echo "ok      Dolphin is installed ($SECONDS s)"
    flatpak --version
    flatpak list --app --columns=application,version,origin,installation
    echo "Its folders: $(cd "$dolphin" && find config data -maxdepth 3 | paste -sd " " -)"
    is "the Dolphin of the setup is closed again ($(pgrep -af dolphin-emu | paste -sd ";" -))" test -z "$(pgrep -f dolphin-emu)"
}

pick_file() {
    look click "$(launcher_id)" "Select game file" mouse
    sleep 4
    picture picker
    echo "Windows of: $(look programs)"
    xdotool key ctrl+l sleep 1 type --delay 30 "$1"
    sleep 1
    xdotool key Return
    sleep 2
    picture picked
}

watch_dolphin() {
    (while :; do
        pgrep -af dolphin-emu
        sleep 0.2
    done | awk '!seen[$0]++ { print; fflush() }' >"$results/dolphin.txt") &
    watcher=$!
}

# Dolphin's own question at its first start: may it report to its developers?
answer_dolphin() {
    echo "Windows of: $(look programs)"
    look click dolphin-emu No press
}

# The last picture has to show the pack's own green (see tourgame.py) in Dolphin's window.
the_pack_runs() {
    local green
    green=$(look green "$results/$(printf %02d "$shot")-"*.png)
    echo "Dolphin's window: $(wmctrl -l | cut -d' ' -f5- | grep -v "^Luminous" | paste -sd ";" -)"
    is "the pack runs in Dolphin (${green:-0} % of the picture are its green)" [ "${green:-0}" -ge 10 ]
}

end_dolphin() { flatpak kill org.DolphinEmu.dolphin-emu || echo "Dolphin had already ended"; }

stop_dolphin() {
    answer_dolphin
    sleep 8
    picture play-goes-on
    the_pack_runs
    pkill -P "$watcher" || true
    kill "$watcher" || true
    end_dolphin
    cut -c1-600 "$results/dolphin.txt"
    is "Dolphin was started with the pack" grep -q -- " -e " "$results/dolphin.txt"
    find "$dolphin" -maxdepth 4 | head -n 40
}

# The second start, with Dolphin's log
play_with_log() {
    [ -d "$dolphin_config" ] || return 0
    printf '%s = True\n' "[Logs]" BOOT COMMON CORE DIO MASTER Video "Host GPU" | sed '1s/ = True//' >"$dolphin_config/Logger.ini"
    printf '%s\n' "[Options]" "WriteToFile = True" "Verbosity = 4" >>"$dolphin_config/Logger.ini"
    look click "$(launcher_id)" Play mouse
    sleep 12
    look click dolphin-emu No press
    sleep 4
    picture play-again
    the_pack_runs
    end_dolphin
    cp "$dolphin/data/dolphin-emu/Logs/dolphin.log" "$results/" && head -n 60 "$results/dolphin.log" | cut -c1-220
}

# What the kernel noted about programs that crashed since the tour began
crashes() {
    local notes
    notes=$(sudo journalctl --dmesg --no-pager --since "@$(stat -c %Y "$work/began")" | grep -iE "segfault|traps:|general protection" || true)
    echo "$notes"
    is "no program crashed" test -z "$(grep -iE "dolphin|luminous" <<<"$notes")"
}

insert_card() {
    local options
    truncate -s 128M "$work/card.img" "$work/big.img"
    mkfs.vfat -F 32 -n "WII SD" "$work/card.img" >/dev/null
    mkfs.exfat -L "BIG SD" "$work/big.img" >/dev/null
    sudo mkdir -p "$card" "$big_card"
    # with the options that desktops use
    options=loop,nosuid,nodev,uid=$(id -u),gid=$(id -g),fmask=0022,dmask=0022
    sudo mount -t vfat -o "$options,shortname=mixed,utf8,flush" "$work/card.img" "$card"
    sudo mount -t exfat -o "$options,iocharset=utf8" "$work/big.img" "$big_card" || echo "This machine can't use exFAT"
    findmnt -t vfat,exfat -o TARGET,FSTYPE,OPTIONS
}

# The list may only have the two cards, not the partition this computer starts from. The big card has to come with a warning.
choose_card() {
    is "no partition of the computer is offered as a card" test -z "$(look tree "$(launcher_id)" | grep -iE "'(efi|boot)")"
    if mountpoint -q "$big_card" && go 5 "BIG SD*" Without; then
        go 20 Without Copy
        picture card-exfat
        is "it says that a Wii can't read the exFAT card" grep -q "only reads FAT32" <<<"$(look tree "$(launcher_id)")"
        go 20 Cancel "Copy to SD card"
        go 20 "Copy to SD card" "Another folder…"
    fi
    go 20 "WII SD*" Without
}

eject_card() { sudo umount "$card" "$big_card"; }

open_folder() {
    local shown
    look click "$(launcher_id)" Open mouse
    sleep 4
    picture file-manager
    shown=$(wmctrl -lx | grep -i pcmanfm | cut -d' ' -f5-)
    is "The file manager shows the pack folder ($shown)" grep -q "Luminous$" <<<"$shown"
    pkill pcmanfm
    sleep 1
}

# An older version in the player's downloads
update_as_installed() {
    local version file old_id end
    [ -n "$older" ] || return 0
    version=$(sed -n 's:.*<Version>\(.*\)</Version>.*:\1:p' "$here/../WheelWizard/WheelWizard.csproj")
    # A release's own files (linux/release.txt) can be newer than this branch
    [ ! -s "$here/../linux/release.txt" ] || version=$(sed 's/^v\([^ ]*\) .*/\1/' "$here/../linux/release.txt")
    put_app "$older"
    file=$(basename "$image")
    cp "$image" "$server/$file"
    echo '[{"tag_name": "v'"$version"'", "prerelease": false, "published_at": "2026-01-01T00:00:00Z",
      "assets": [{"name": "'"$file"'", "browser_download_url": "'"$address/$file"'"}]}]' >"$server/repos/Renverse420/Luminous-Classic-Launcher/releases"
    start_app
    old_id=$(launcher_id)
    end=$((SECONDS + 60))
    until look press "$old_id" Update "Maybe Later" 2>/dev/null; do
        if [ "$SECONDS" -ge "$end" ]; then
            wrong "The launcher offered no update"
            return
        fi
        sleep 1
    done
    end=$((SECONDS + 90))
    until cmp -s "$image" "$app" && [ -n "$(launcher_id)" ] && [ "$(launcher_id)" != "$old_id" ] && has_window; do
        if [ "$SECONDS" -ge "$end" ]; then
            wrong "The launcher did not replace itself"
            break
        fi
        sleep 1
    done
    sleep 6
    picture updated-as-installed
    is "it is version $version now" cmp "$image" "$app"
    is "nothing of the update is left over" test -z "$(find "$(dirname "$app")" -name '*_new' -o -name update.sh)"
    quit_app
    become_portable
}
