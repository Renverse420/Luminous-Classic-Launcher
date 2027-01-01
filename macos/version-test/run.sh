#!/bin/bash
# The launcher's own code installs the real v5 Beta 68 (from GitHub), then updates it to a made-up v5.0.0.0 from a pretend GitHub, with a mod and a save file in place; then an SD card's folder, and a
# reinstall. Everything in a folder of its own, no window, nothing of the user's is touched.     run.sh <new work folder> <Dolphin's program> <game disc>      2 GB, about 2 minutes. Ends with ALL PASSED
set -e; cd "$(dirname "$0")"; H=$PWD; W=$1; DOLPHIN=$2; ISO=$3; PORT=${PORT:-48390}; mkdir -p "$W"; W=$(cd "$W" && pwd)
[ -f "$W/CTGP Classic v5 Beta 68.zip" ] || curl -fL --retry 3 -o "$W/CTGP Classic v5 Beta 68.zip" https://github.com/Renverse420/Luminous-Classic-Releases/releases/download/classic-v5-beta-68/CTGP.Classic.v5.Beta.68.zip
python3 make_v5.py "$W/CTGP Classic v5 Beta 68.zip" "$W/CTGP Classic v5.0.0.0.zip"
python3 mkjson.py $PORT "$W/j68.json" "classic-v5-beta-68|$W/CTGP Classic v5 Beta 68.zip"
python3 mkjson.py $PORT "$W/both.json" "classic-v5.0.0.0|$W/CTGP Classic v5.0.0.0.zip" "classic-v5-beta-68|$W/CTGP Classic v5 Beta 68.zip"
cp "$W/j68.json" "$W/now.json"; python3 hub.py $PORT "$W/now.json" & HUB=$!; trap 'kill $HUB 2>/dev/null' EXIT; sleep 1
NAME=$(grep -o 'ReleasesUrlEnvironmentVariable *= *"[^"]*"' ../../WheelWizard/Features/CustomDistributions/Packs/*.cs | head -n 1 | sed 's/.*"\(.*\)"/\1/')
env "$NAME=http://127.0.0.1:$PORT/releases" dotnet run -c Release --project version-test.csproj -- "$W/run" "$ISO" "$DOLPHIN" "$W/CTGP Classic v5 Beta 68.zip" "$W/CTGP Classic v5.0.0.0.zip" "$W/j68.json" "$W/both.json" "$W/now.json" 2>&1 | grep -v warning
