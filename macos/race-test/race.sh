#!/bin/bash
# TEST ONLY (branch dev): a real race with the packs' own programs on a Mac, without a window, with Enhanced Frame Interpolation on. race.sh <data> <new work folder>      after ../discord-test/native.sh <data>,
# which prepared the clone and built both packs. The launcher's own code builds both again, in the clone, from a copy of this source whose renderer.patch has the test hooks in it (renderer.test.patch, made by
# mktestpatch.py on the PC); then race.py plays them. The genuine programs of the clone are replaced: build them again with native.sh when they are needed.
here=$(cd "$(dirname "$0")" && pwd); d=$(cd "$1" && pwd) || exit 1; case "$d" in "$HOME/Library/Application Support/"*) echo "this is the player's own folder: clone it first"; exit 1;; esac
[ -e "$2" ] && { echo "$2 is already there"; exit 1; }; mkdir -p "$2"; w=$(cd "$2" && pwd)
ask() { python3 -c "import json,sys; print(json.load(open(sys.argv[1], encoding='utf-8-sig')).get(sys.argv[2]) or '')" "$d/config.json" "$1"; }
mkdir "$w/src"; (cd "$here/../.." && git archive HEAD) | tar -x -C "$w/src"; cp "$here/renderer.test.patch" "$w/src/WheelWizard/Resources/Native/renderer.patch"
dotnet run -c Release --project "$w/src/macos/discord-test/nativecheck" -- "$d" "$(ask GameLocation)" "$(ask DolphinLocation)" "$d/dolphinuser" 2>&1 | grep -E "^(ok|FAIL)|PASSED|FAILED|==|: error" | cut -c1-200
for p in Luminous Classic; do [ -f "$d/Native/$p/build.json" ] && python3 -c "import json,sys; j=json.load(open(sys.argv[1])); print(sys.argv[2]+': test hooks in the renderer:', 'NO, it did not compile: '+j['RendererError'] if j.get('RendererFailed') else 'yes')" "$d/Native/$p/build.json" $p; done
python3 "$here/race.py" "$d" "$w/runs"; end=$?
for p in "$w"/runs/*/*.bmp; do sips -s format jpeg "$p" --out "${p%.bmp}.jpg" > /dev/null 2>&1 && rm "$p"; done; ls "$w"/runs/*/*.jpg | sed "s#$w/##"; exit $end
