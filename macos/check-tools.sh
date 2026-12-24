# Shared by check-app.sh and check-update.sh, which run on the CI's Macs. They install into /Applications and start
# with empty settings, so they must not run on a player's or a developer's Mac.
[ "${CI:-}" = true ] || {
    echo "Only for the CI: this would replace your launcher and delete its settings." >&2
    exit 2
}

name="Luminous & Classic Launcher"
app="/Applications/$name.app"
data="$HOME/Library/Application Support/LuminousClassicLauncher"
address=http://127.0.0.1:8765
server=$(mktemp -d)
helper=${RUNNER_TEMP:?}/check-ui
mkdir -p "$results"

# Compiled once for both checks
[ -x "$helper" ] || swiftc "$here/check-ui.swift" -o "$helper"

shoot() {
    screencapture -x "$results/$1.png" || echo "No screenshot: $1"
}

# window <process id> | tree <process id> | press <process id> <button> <another button next to it>
ui() {
    "$helper" "$@"
}

launcher_id() {
    pgrep -f "Contents/MacOS/LuminousClassicLauncher" | head -n 1 || true
}

fail() {
    echo "::error::$1"
    exit 1
}

# However a check ends: stop the server, and when it failed keep what the screen and the logs show.
finish() {
    local code=$?
    [ -z "${server_id:-}" ] || kill "$server_id" || true
    [ "$code" != 0 ] || return 0
    shoot failed
    ui tree "$(launcher_id)" >"$results/failed-tree.txt" 2>&1 || true
    cp -R "$data/logs" "$results/failed-logs" || true
}
trap finish EXIT

# wait_for <seconds> <what went wrong if they run out> <command...>
wait_for() {
    local end=$((SECONDS + $1)) problem=$2
    shift 2
    until "$@"; do
        [ "$SECONDS" -lt "$end" ] || fail "$problem"
        sleep 1
    done
}

# The main window, not the small one that shows while the launcher loads (280 high). On a small screen the main one
# shrinks too, but not below 438.
has_window() {
    local id size
    id=$(launcher_id)
    [ -n "$id" ] || return 1
    size=$(ui window "$id" 2>/dev/null) || return 1
    [ "${size##*x}" -ge 400 ]
}

is_gone() {
    [ -z "$(launcher_id)" ]
}

installed_version() {
    plutil -extract CFBundleShortVersionString raw "$app/Contents/Info.plist"
}

# install_from <disk image>: what dragging the app to Applications does
install_from() {
    local volume="/Volumes/$name"
    hdiutil attach -nobrowse -readonly "$1" >/dev/null
    rm -rf "$app" "$data"
    ditto "$volume/$name.app" "$app"
    hdiutil detach "$volume" >/dev/null || hdiutil detach -force "$volume"
    echo "Installed version $(installed_version)"
}

# serve_releases <JSON>: a server on this Mac that answers for GitHub, with this list of launcher releases. It also
# keeps the checks away from GitHub's limit on questions, which the CI's Macs share with many others.
serve_releases() {
    local releases=$server/repos/Renverse420/Luminous-Classic-Launcher
    mkdir -p "$releases"
    echo "$1" >"$releases/releases"
    echo "[]" >"$server/packs"
    python3 - "$server" 2>/dev/null <<'PYTHON' &
import functools, http.server, socketserver, sys


class Handler(http.server.SimpleHTTPRequestHandler):
    extensions_map = {"": "application/json", ".dmg": "application/x-apple-diskimage"}


class Server(http.server.ThreadingHTTPServer):
    # Without the look-up of this computer's name, which can take half a minute on a Mac and makes macOS ask whether
    # Python may use the local network.
    def server_bind(self):
        socketserver.TCPServer.server_bind(self)
        self.server_name, self.server_port = self.server_address


Server(("127.0.0.1", 8765), functools.partial(Handler, directory=sys.argv[1])).serve_forever()
PYTHON
    server_id=$!
    wait_for 20 "The local server did not start" curl --silent --fail --output /dev/null "$address/packs"
}

start_app() {
    local try
    # Right after the app has quit, macOS can still be busy with that and refuse to open it (error -600).
    for try in 1 2 3 4 5; do
        open --env "LCL_GITHUB_API_URL=$address" --env "LCL_RELEASES_URL=$address/packs" "$app" && break
        [ "$try" -lt 5 ] || fail "macOS did not open the launcher"
        sleep 2
    done
    wait_for 60 "The launcher did not show its window" has_window
}

quit_app() {
    # It answers "User canceled" and then ends by itself: that is how Avalonia quits.
    osascript -e 'tell application id "io.github.renverse420.LuminousClassicLauncher" to quit' || true
    wait_for 20 "The launcher did not quit" is_gone
}

check_log() {
    grep -h "Application start" "$data"/logs/*.txt || fail "The launcher wrote no log"
    grep -hE "\[(WRN|ERR|FTL)\]" "$data"/logs/*.txt || true
    ! grep -qh "\[FTL\]" "$data"/logs/*.txt || fail "The launcher crashed"
}
