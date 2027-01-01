#!/bin/bash
# TEST ONLY (branch dev): the launcher's own native build of every pack that is installed in <data>, a CLONE of a launcher's data folder (cp -Rc: takes no space), then the finished program for 40 s (it stays at the title screen; for a race: ../race-test) without
# a window next to a Discord that never answers.   native.sh <data>      needs dotnet in PATH. The player's own folder is not written to.
here=$(cd "$(dirname "$0")" && pwd); d=$(cd "$1" && pwd); case "$d" in "$HOME/Library/Application Support/"*) echo "this is the player's own folder: clone it first"; exit 1;; esac
python3 - "$d" <<'P'
import json, os, sys
d = sys.argv[1]; f = os.path.join(d, 'Native', 'Disc', 'disc.json')
if os.path.exists(f): j = json.load(open(f)); j['DataPath'] = os.path.join(d, 'Native', 'Disc', 'data'); json.dump(j, open(f, 'w')); print('reads its own copy of the disc')
P
ask() { python3 -c "import json,sys; print(json.load(open(sys.argv[1], encoding='utf-8-sig')).get(sys.argv[2]) or '')" "$d/config.json" "$1"; }
mkdir -p "$d/dolphinuser/Config" "$d/dolphinuser/Wii"; game=$(ask GameLocation); [ -f "$game" ] || { echo "no game file in config.json"; exit 1; }
for p in Luminous Classic; do [ -f "$d/Native/$p/build.json" ] && echo "$p was built with recipe $(python3 -c "import json,sys; print(json.load(open(sys.argv[1])).get('Recipe', 0))" "$d/Native/$p/build.json")"; done
dotnet run -c Release --project "$here/nativecheck" -- "$d" "$game" "$(ask DolphinLocation)" "$d/dolphinuser" 2>&1 | grep -vE "warning|^\s*$" | cut -c1-200
for f in "$d"/Native/WiiCompiled/*/*/runtime/src/discord_presence.cpp; do echo "our own fork's workspace: $(grep -c 'g_worker.Leave' "$f") (5 expected); files that the launcher changed: $(find "$(dirname "$f")/../.." -name '*.original' | wc -l | tr -d ' ') (0, only recomp.yml may be one)"; done
for app in "$d"/Native/Luminous/*.app "$d"/Native/Classic/*.app; do [ -d "$app" ] || continue; own="$app/Contents/MacOS/$(plutil -extract CFBundleExecutable raw "$app/Contents/Info.plist")"; cp -c "$own" "$own test" # (started under another name: the player's launcher takes any program with the game's name for a running game)
    q=$(mktemp -d /tmp/lcdXXXX); python3 "$here/fakediscord.py" silent "$q" "$q/log" & fake=$!; sleep 1
    XDG_RUNTIME_DIR="$q" TMPDIR="$q" TMP="$q" TEMP="$q" SDL_JOYSTICK_HIDAPI=0 SDL_JOYSTICK_MFI=0 SDL_JOYSTICK_IOKIT=0 "$own test" --race-cpu --headless > "$q/out" 2>&1 & game=$!; sleep 40
    if kill -0 $game 2>/dev/null; then echo "$(basename "$app"): still running after 40 s (title screen); the silent Discord heard $(grep -c 'hello from' "$q/log") hellos"; kill $game; else wait $game; echo "$(basename "$app"): ENDED with $? before 40 s:"; tail -n 12 "$q/out"; fi; sleep 1; kill -9 $game $fake 2>/dev/null; rm -f "$own test"; rm -rf "$q"; done
