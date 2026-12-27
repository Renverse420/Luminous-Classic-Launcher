#!/bin/bash
# TEST ONLY (branch dev): a real race with the packs' own programs on a Mac, without a window. race.sh <data> <new work folder>      after ../discord-test/native.sh <data>, which prepared the clone and built
# both packs. Changes the WiiCompiled workspace IN THE CLONE so that the game runs without a window and presses A by itself (headless_patch.py), builds both packs again with the launcher's own code, plays them.
here=$(cd "$(dirname "$0")" && pwd); d=$(cd "$1" && pwd); case "$d" in "$HOME/Library/Application Support/"*) echo "this is the player's own folder: clone it first"; exit 1;; esac
ask() { python3 -c "import json,sys; print(json.load(open(sys.argv[1], encoding='utf-8-sig')).get(sys.argv[2]) or '')" "$d/config.json" "$1"; }
for ws in "$d"/Native/WiiCompiled/*/workspace; do python3 "$here/headless_patch.py" "$ws" | sed "s#$HOME#~#" || exit 1; done
dotnet run -c Release --project "$here/../discord-test/nativecheck" -- "$d" "$(ask GameLocation)" "$(ask DolphinLocation)" "$d/dolphinuser" 2>&1 | grep -E "^(ok|FAIL)|PASSED|FAILED|==" | cut -c1-200
python3 "$here/race.py" "$d" "$2" --seconds 150
for p in "$2"/*/pic_*.bmp; do sips -s format jpeg "$p" --out "${p%.bmp}.jpg" > /dev/null 2>&1 && rm "$p"; done; ls "$2"/*/*.jpg | sed "s#$2/##"
