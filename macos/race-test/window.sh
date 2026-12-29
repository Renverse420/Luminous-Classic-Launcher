#!/bin/bash
# TEST ONLY (branch dev): Enhanced Frame Interpolation in a REAL window on a Mac: the released program (before) next to the one with the change (now), Luminous only.
#   window.sh build <data> <new work folder>     no windows: two copies of <data>, a CLONE of a launcher's data folder that native.sh has prepared, each with a program the launcher's own code builds
#   window.sh play <work folder> [before]        ASK THE PLAYER FIRST: four races one after the other, about 70 s each, in front of everything and with the keyboard, without sound; the second one in full screen. The third one is the
#                                                same as the first, but the renderer doesn't act on when the display showed its pictures. before: the released program instead, in a window and in full screen
here=$(cd "$(dirname "$0")" && pwd); step=$1; shift
if [ "$step" = build ]; then
    d=$(cd "$1" && pwd) || exit 1; case "$d" in "$HOME/Library/Application Support/"*) echo "this is the player's own folder: clone it first"; exit 1;; esac
    [ -e "$2" ] && { echo "$2 is already there"; exit 1; }; mkdir -p "$2"; w=$(cd "$2" && pwd)
    ask() { python3 -c "import json,sys; print(json.load(open(sys.argv[1], encoding='utf-8-sig')).get(sys.argv[2]) or '')" "$d/config.json" "$1"; }
    for v in before now; do
        mkdir -p "$w/$v/Packs" "$w/$v/Native" "$w/src-$v"
        for e in "$d"/*; do n=$(basename "$e"); [ "$n" = Packs ] || [ "$n" = Native ] || cp -c -R "$e" "$w/$v/$n"; done
        for f in Packs Native; do for e in "$d/$f"/*; do n=$(basename "$e"); [ "$n" = Classic ] || cp -c -R "$e" "$w/$v/$f/$n"; done; done
        python3 -c "import json,os,sys; f=os.path.join(sys.argv[1],'Native','Disc','disc.json'); j=json.load(open(f)); j['DataPath']=os.path.join(sys.argv[1],'Native','Disc','data'); json.dump(j,open(f,'w'))" "$w/$v"; mkdir -p "$w/$v/dolphinuser/Config" "$w/$v/dolphinuser/Wii"
        (cd "$here/../.." && git archive HEAD) | tar -x -C "$w/src-$v"; p=renderer.test.patch; [ $v = before ] && p=renderer.before.patch; cp "$here/$p" "$w/src-$v/WheelWizard/Resources/Native/renderer.patch"
        echo "== $v"; dotnet run -c Release --project "$w/src-$v/macos/discord-test/nativecheck" -- "$w/$v" "$(ask GameLocation)" "$(ask DolphinLocation)" "$w/$v/dolphinuser" 2>&1 | grep -E "^(ok|FAIL)|PASSED|FAILED|: error" | cut -c1-180
        python3 -c "import json,sys; j=json.load(open(sys.argv[1])); print('the renderer of this one:', 'NOT IN IT, it did not compile: '+str(j.get('RendererError'))[-1500:] if j.get('RendererFailed') else 'compiled')" "$w/$v/Native/Luminous/build.json"
    done; echo "ready: nothing was opened. Next: ask the player, then window.sh play $w"
elif [ "$step" = play ]; then
    w=$(cd "$1" && pwd) || exit 1; r="$w/runs-$(date +%H%M%S)"; mkdir "$r"
    # the player's own settings from the report (2026-12-28): 4 times the resolution, 120 pictures, delay 50 %, this size
    own="window_width = 2014;window_height = 1229;window_x = 0;window_y = 85;late_tick_start = true;resolution_multiplier = 4;frame_interpolation_fps = 120;frame_interpolation_ahead = 50"
    case "$2" in
        before) python3 "$here/window.py" "$r" "before-window=$w/before=$own" "before-fullscreen=$w/before=$own;display_mode = \"exclusive\""; end=$?;;
        *) python3 "$here/window.py" "$r" "now-window=$w/now=$own" "now-fullscreen=$w/now=$own;display_mode = \"exclusive\"" "now-window-nowatch=$w/now=$own;!LCL_NO_WATCH=1" "now-vsync=$w/now=$own;vsync = true"; end=$?;;
    esac
    for p in "$r"/*/*.bmp; do sips -s format jpeg "$p" --out "${p%.bmp}.jpg" > /dev/null 2>&1 && rm "$p"; done; echo "pictures and tables in $r"; exit $end
else echo "window.sh build <data> <new work folder>  or  window.sh play <work folder>"; exit 1; fi
