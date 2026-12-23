#!/usr/bin/env bash
# Everything a player does with the launcher on a Mac, with screenshots: opening the downloaded disk image, macOS's question
# about it, the first start with Dolphin's download, installing a (stand-in) pack, Play (a program of our own that shows
# whether the pack is there: tourgame.py), copying to an SD card, every page;
# and whether any program crashed on the way.
# A one-time look for a test run, not a check for every commit: it needs the internet and presses buttons by their texts.
# A step that fails doesn't end it, so that one run shows as much as possible.
#
#   tour.sh <folder of the check scripts> <disk image> <folder for screenshots> [<disk image of an older version>]
# With TOUR_SYSTEM=linux/tour-linux.sh the same on Linux, where the program itself takes the disk image's place.
set -uo pipefail
tour=$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)
here=$(cd "${1:?check scripts}" && pwd)
image=$2
results=$3
older=${4:-}
. "$here/check-tools.sh"
work=$(mktemp -d)
bad=0
shot=0
method=mouse

picture() {
    shot=$((shot + 1))
    shoot "$(printf %02d $shot)-$1"
}
wrong() {
    bad=$((bad + 1))
    echo "FAILED  $1"
    picture "FAILED"
    look tree "$(launcher_id)" >"$results/$(printf %02d $shot)-FAILED.txt" 2>&1
    [ -z "${TOUR_STOP:-}" ] || exit 1
}
# go <seconds> <click this> <until this is on screen>: "-" clicks nothing. The mouse first; a press through accessibility in turn with it.
go() {
    local end=$((SECONDS + $1)) click=$2 until=$3 said=""
    while :; do
        if look has "$(launcher_id)" "$until" >/dev/null 2>&1; then
            echo "ok      $until  <- ${said:-$click} ($SECONDS s)"
            return 0
        fi
        [ "$SECONDS" -lt "$end" ] || break
        answer_macos
        if [ "$click" != - ]; then
            if said=$(look click "$(launcher_id)" "$click" "$method" 2>&1); then sleep 2; fi
            if [ "$method" = mouse ]; then method=press; else method=mouse; fi
        fi
        sleep 1
    done
    wrong "'$until' did not come after '$click': $said"
    return 1
}
is() { # is <what> <command...>
    local what=$1
    shift
    if "$@"; then
        echo "ok      $what"
    else
        wrong "$what"
        return 1
    fi
}
section() { echo "== $* ($SECONDS s)"; }
# Requests that nobody answers kept a closed launcher running for half a minute (before 1.2.0).
ends_soon() {
    local from
    ask_to_quit
    from=$SECONDS
    until is_gone; do
        if [ $((SECONDS - from)) -ge 40 ]; then
            echo "It still runs after 40 s"
            kill -9 "$(launcher_id)"
            return 1
        fi
        sleep 0.2
    done
    echo "It ended after $((SECONDS - from)) s"
    [ $((SECONDS - from)) -le 5 ]
}

# What differs between a Mac, Linux and the rehearsal on Windows: look (tour-ui.swift, tour-ui.py, ui.ps1), get_app, choose_place, answer_macos, install_dolphin, pick_file, insert_card, choose_card, eject_card, open_folder, watch_dolphin,
# stop_dolphin, play_with_log, app_menu, start_silent and ask_to_quit with closes_after, update_as_installed, crashes.
. "${TOUR_SYSTEM:-$tour/tour-mac.sh}"

section "Getting the app"
get_app
serve_releases "[]"
python3 "$tour/tour-files.py" "$server" "$address" "$disc"

# TOUR_SETTINGS=1 goes straight to the settings of an install that an earlier tour made.
first_half() {
    section "The first start"
    start_app
    choose_place
    picture pack
    go 20 "Luminous Redux" "Download and manage Dolphin for me"
    picture dolphin
    install_dolphin
    picture game
    pick_file "$disc"
    go 20 - "Mario Kart Wii*"
    picture game-picked
    go 20 Continue Install
    picture home
    go 60 Install Play
    picture installed
    is "the pack's files are there" test -f "$data/Packs/Luminous/Riivolution/LuminousReduxBETA.xml"

    section "Play"
    watch_dolphin
    look click "$(launcher_id)" Play mouse
    sleep 6
    picture play
    # The Intel version's Dolphin is translated first on Apple silicon: that took over 20 seconds.
    waited=$SECONDS
    until [ -f "${dolphin_config:-$data/Dolphin/User/Config}/Dolphin.ini" ] || [ $((SECONDS - waited)) -ge "${dolphin_start:-10}" ]; do sleep 1; done
    is "Dolphin set up its folder" test -f "${dolphin_config:-$data/Dolphin/User/Config}/Dolphin.ini"
    sleep "$((6 + (SECONDS - waited) / 2))"
    picture play-later
    stop_dolphin
    play_with_log

    section "Pages"
    page=0
    for tab in home profiles miis rooms friends; do
        page=$((page + 1))
        look click "$(launcher_id)" "#$page" mouse
        sleep 4
        picture "page-$tab"
        [ "$tab" = rooms ] || continue
        for list in "All Retro WFC" "Direct Connection"; do
            look click "$(launcher_id)" "$list" mouse
            sleep 3
            picture "page-rooms-${list%% *}"
        done
    done
    app_menu
    quit_app
}
[ -n "${TOUR_SETTINGS:-}" ] || first_half

section "Settings, without a game file (Home then leads there)"
python3 -c 'import json, sys
path = sys.argv[1]
settings = json.load(open(path))
settings["GameLocation"] = ""
json.dump(settings, open(path, "w"))' "$data/config.json"
insert_card
start_app
go 20 "Config Not Finished" Packs
picture settings
go 20 Packs "Copy to SD card"
picture settings-packs
open_folder
go 20 "Copy to SD card" "Another folder…"
picture card-choice
choose_card
go 20 Without Copy
picture card-copy
go 40 Copy "Luminous Redux is on the SD card"
picture card-done
is "the card holds the pack" test -f "$card/LumReduxBETA/Binaries/Version.txt"
is "the card holds the Riivolution file" test -f "$card/Riivolution/LuminousReduxBETA.xml"
is "no ._ files on the card" test -z "$(find "$card" -name '._*' -not -path '*/.Trashes*' -not -path '*/.fseventsd*' | head -n 3)"
find "$card" -type f | head -n 20
go 20 OK "Copy to SD card"
for tab in Dolphin Appearance About; do
    look click "$(launcher_id)" "$tab" mouse
    sleep 2
    picture "settings-$tab"
done
eject_card
quit_app
check_log

section "Closing it while the internet doesn't answer"
silent=http://127.0.0.1:8766
python3 -c 'import socket, time
quiet = socket.create_server(("127.0.0.1", 8766), backlog=100)
time.sleep(150)' &
silent_id=$!
for seconds in ${closes_after:-}; do
    start_silent
    sleep "$seconds"
    picture "silent-$seconds"
    is "It ends at once when it is closed after $seconds seconds" ends_soon
done
kill "$silent_id"

section "An older version, installed as a player installs it, updates itself"
update_as_installed
crashes
section "Done: $bad failed"
[ "$bad" = 0 ]
