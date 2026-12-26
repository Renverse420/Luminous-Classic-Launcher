#!/bin/bash
# TEST ONLY (branch dev): WiiCompiled's Discord part as it is ("before") and with the launcher's change ("after") against a pretend Discord, then the change under Apple's thread and address checkers.
# run.sh <WiiCompiled's workspace, the folder with runtime/ in it> <work folder>      needs dotnet in PATH, clang++ and python3. No window, no real Discord.
set -e; here=$(cd "$(dirname "$0")" && pwd); ws=$1; w=$2; mkdir -p "$w"; src="$ws/runtime/src/discord_presence.cpp"; [ -f "$src.original" ] && src="$src.original"
cp "$src" "$w/before.cpp"; dotnet run -c Release --project "$here/apply" -- "$w/before.cpp" "$w/after.cpp" | tail -1; echo "the game's calls that go to the thread now: $(grep -c 'g_thread.Leave' "$w/after.cpp") (5 expected)"
F=(-DAURORA -DNOMINMAX -DTARGET_PC=1 -std=gnu++20 "-I$ws/runtime/include" "-I$ws/runtime/src" "-I$ws" "-I$ws/aurora-main/include" -isystem "$ws/runtime/third_party" -isystem "$ws/runtime/third_party/toml11")
for v in before after; do clang++ "${F[@]}" -O2 -Wall -Wextra "$w/$v.cpp" "$here/game.cpp" -o "$w/$v" 2> "$w/$v.log" && echo "$v compiled, $(grep -c 'warning:' "$w/$v.log") warnings" & done; wait
clang++ "${F[@]}" -O1 -g -fsanitize=thread "$w/after.cpp" "$here/game.cpp" -o "$w/after_thread" & clang++ "${F[@]}" -O1 -g -fsanitize=address,undefined "$w/after.cpp" "$here/game.cpp" -o "$w/after_address" & wait
echo "== a game with 6 loading screens"; python3 "$here/moods.py" "$w" 6 700 before after
echo "== 3000 statuses under the checkers"; python3 "$here/moods.py" "$w" 3000 1 after_thread after_address
