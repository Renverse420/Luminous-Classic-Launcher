#!/usr/bin/env bash
# Runs a command at this Mac's desktop, shows what it says, and ends with its exit code. For a CI whose scripts run
# outside the desktop session, although somebody is signed in there (Codemagic): without this there are no windows,
# pictures or clicks, and macOS's questions about them wait forever.
#
#   at-desktop.sh <command> [arguments...]        AT_DESKTOP_SECONDS: how long it may take (600)
#
# The first call gives the permissions that GitHub's Macs come with. That needs sudo without a password and System
# Integrity Protection turned off, so it only works on a machine that is thrown away afterwards.
set -euo pipefail
[ "${CI:-}" = true ] || {
    echo "Only for the CI: this changes the privacy settings of the Mac." >&2
    exit 2
}

me=$(id -u)
work=$(mktemp -d)
helpers=$(mkdir -p "${RUNNER_TEMP:?}" && cd "$RUNNER_TEMP" && pwd -P) # macOS goes by the real path, and /tmp is a link
everybody="/Library/Application Support/com.apple.TCC/TCC.db"

# grant <table> <service> <program> [<the program it may control> <that one's signature>]
grant() {
    sudo -n sqlite3 "$1" "insert or replace into access (service, client, client_type, auth_value, auth_reason,
        auth_version, indirect_object_identifier_type, indirect_object_identifier, indirect_object_code_identity, flags)
        values ('$2', '$3', 1, 2, 4, 1, 0, '${4:-UNUSED}', ${5:-NULL}, 0)"
}

give_permissions() {
    local own program service target signature
    # The table of the user who is signed in. Since macOS 27 it is in a folder with a random name.
    own=$(sudo -n lsof -p "$(pgrep -u "$me" -x tccd | head -n 1)" -Fn 2>/dev/null | sed -n 's/^n//p' | grep 'TCC\.db$' | grep -vxF "$everybody" | head -n 1) || true
    for program in /bin/bash "$helpers/check-ui" "$helpers/tour-ui"; do
        for service in kTCCServiceAccessibility kTCCServicePostEvent kTCCServiceScreenCapture; do
            grant "$everybody" "$service" "$program"
        done
    done
    for target in com.apple.finder com.apple.systemevents; do
        echo "identifier \"$target\" and anchor apple" | csreq -r- -b "$work/signature"
        signature="X'$(xxd -p "$work/signature" | tr -d '\n')'"
        grant "${own:-$HOME/Library/Application Support/com.apple.TCC/TCC.db}" kTCCServiceAppleEvents /bin/bash "$target" "$signature"
    done
    sudo -n killall tccd # it reads the tables when it starts again
    touch "$helpers/may-use-the-desktop"
}
[ -e "$helpers/may-use-the-desktop" ] || give_permissions

{
    printf 'cd %q\n' "$PWD"
    for name in CI PATH HOME LANG RUNNER_TEMP DOTNET_ROOT DOTNET_NOLOGO DOTNET_CLI_TELEMETRY_OPTOUT; do
        [ -z "${!name:-}" ] || printf 'export %s=%q\n' "$name" "${!name}"
    done
    printf '%q ' "$@"
    printf '\necho $? >%q\n' "$work/code"
} >"$work/job.sh"
job=launcher.at-desktop.$$
cat >"$work/$job.plist" <<PLIST
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0"><dict>
<key>Label</key><string>$job</string>
<key>ProgramArguments</key><array><string>/bin/bash</string><string>$work/job.sh</string></array>
<key>RunAtLoad</key><true/>
<key>ProcessType</key><string>Interactive</string>
<key>StandardOutPath</key><string>$work/log</string>
<key>StandardErrorPath</key><string>$work/log</string>
</dict></plist>
PLIST

touch "$work/log"
tail -f "$work/log" &
shown=$!
launchctl bootstrap "gui/$me" "$work/$job.plist"
end=$((SECONDS + ${AT_DESKTOP_SECONDS:-600}))
until [ -s "$work/code" ]; do
    [ "$SECONDS" -lt "$end" ] || break
    sleep 0.5
done
sleep 1 # for the last lines
[ -s "$work/code" ] || echo "Stopped: it took longer than ${AT_DESKTOP_SECONDS:-600} seconds"
launchctl bootout "gui/$me/$job" 2>/dev/null || true
kill "$shown"
exit "$(cat "$work/code" 2>/dev/null || echo 124)"
