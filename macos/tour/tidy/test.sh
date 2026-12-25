#!/usr/bin/env bash
# Tries tidy.sh, the command for a player's Terminal, on a test Mac: test.sh <tidy.sh>. Only for the CI: it works in the home folder and in Applications.
set -uo pipefail
[ "${CI:-}" = true ] || { echo "Only for the CI" >&2; exit 2; }
tidy=$1
app="/Applications/Luminous & Classic Launcher.app"
data="$HOME/Library/Application Support/LuminousClassicLauncher"
bad=0
prepare() {
    mkdir -p "$HOME/lcl-native/launcher" "$HOME/lcl-native/sdk" "$data"
    echo x >"$HOME/lcl-native/sdk/read-only"; chmod 400 "$HOME/lcl-native/sdk/read-only"
    echo "$1" >"$data/config.json"
    echo keep >"$HOME/another-file"
}
# As if pasted: an interactive zsh gets the lines
paste() { script -q /dev/null zsh -i <"$tidy" 2>&1 | tr -d '\r' | grep -E "STOPPED|Applications\.|deleted|All done|Downloading"; }
expect() { # <what> <app: version or none> <folder: there|gone>
    local v f
    v=$([ -e "$app" ] && plutil -extract CFBundleShortVersionString raw "$app/Contents/Info.plist" || echo none)
    f=$([ -d "$HOME/lcl-native" ] && echo there || echo gone)
    if [ "$v" = "$2" ] && [ "$f" = "$3" ] && [ -e "$HOME/another-file" ] && [ -e "$data/config.json" ]; then echo "ok      $1: app $v, folder $f"; else echo "::error::$1: app $v (expected $2), folder $f (expected $3)"; bad=1; fi
}

echo "== 1. The launcher is running"
prepare '{ "GameLocation": "/Users/x/Desktop/game.iso" }'
mkdir -p /tmp/fake/Contents/MacOS; cp /bin/sleep /tmp/fake/Contents/MacOS/LuminousClassicLauncher
/tmp/fake/Contents/MacOS/LuminousClassicLauncher 60 & running=$!
sleep 1; paste; expect "nothing may change" none there
kill $running; wait $running 2>/dev/null

echo "== 2. The settings use a file in the test folder"
prepare "{ \"GameLocation\": \"$HOME/lcl-native/disc/game.iso\" }"
paste; expect "installed, folder kept" 1.5.2 there

echo "== 3. The launcher is in Applications already"
prepare '{ "GameLocation": "/Users/x/Desktop/game.iso" }'
paste; expect "only the folder goes" 1.5.2 gone

echo "== 4. Everything at once"
rm -r "$app"; prepare '{ "GameLocation": "/Users/x/Desktop/game.iso" }'
paste; expect "installed, folder gone" 1.5.2 gone
codesign --verify --deep --strict "$app" && echo "signature good"; xattr "$app"; mount | grep -c "launcher.dmg\|/image" || true
exit $bad
