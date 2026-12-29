#!/bin/bash
# TEST ONLY (branch dev): a real race with the packs' own programs on a Mac, without a window, with Enhanced Frame Interpolation on. race.sh <data> <new work folder>      after ../discord-test/native.sh <data>,
# which prepared the clone and built both packs. Since launcher 1.12.0: the test hooks (hooks.patch, made by mkhooks.py on the PC) go into the clone's own copy of WiiCompiled, and the launcher's own code builds both packs
# again from it; then race.py plays them; then the hooks go out again (the programs in the clone keep them: build again with native.sh when the genuine ones are needed).
here=$(cd "$(dirname "$0")" && pwd); d=$(cd "$1" && pwd) || exit 1; case "$d" in "$HOME/Library/Application Support/"*) echo "this is the player's own folder: clone it first"; exit 1;; esac
[ -e "$2" ] && { echo "$2 is already there"; exit 1; }; mkdir -p "$2"; w=$(cd "$2" && pwd); ws=$(ls -d "$d"/Native/WiiCompiled/*/workspace "$d"/Native/WiiCompiled/*/BuildWorkspace 2>/dev/null | head -1)
ask() { python3 -c "import json,sys; print(json.load(open(sys.argv[1], encoding='utf-8-sig')).get(sys.argv[2]) or '')" "$d/config.json" "$1"; }
[ -d "$ws" ] || { echo "no WiiCompiled in $d: native.sh first"; exit 1; }
patch -p1 --forward --batch -d "$ws" < "$here/hooks.patch" > "$w/patch.txt" 2>&1 || { echo "the hooks don't fit:"; tail -5 "$w/patch.txt"; exit 1; }
echo "test hooks: $(grep -c '^patching' "$w/patch.txt") files"; packs=$(for p in Luminous Classic; do [ -f "$d/Native/$p/build.json" ] && echo $p; done); steps=$(for p in $packs; do echo "build:$(echo $p | tr A-Z a-z)"; done)
dotnet run -c Release --project "$here/stepcheck" -- "$d" "$(ask GameLocation)" $steps 2>&1 | grep -E "^(ok|FAIL)|: error" | cut -c1-200
python3 "$here/race.py" "$d" "$w/runs" --packs "$(echo $packs | tr ' ' ',')"; end=$?
patch -p1 -R --batch -d "$ws" < "$here/hooks.patch" > "$w/unpatch.txt" 2>&1 && echo "hooks out again"
for p in "$w"/runs/*/*.bmp; do sips -s format jpeg "$p" --out "${p%.bmp}.jpg" > /dev/null 2>&1 && rm "$p"; done; ls "$w"/runs/*/*.jpg 2>/dev/null | sed "s#$w/##"; exit $end
