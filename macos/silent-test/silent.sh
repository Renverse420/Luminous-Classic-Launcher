#!/bin/bash
# silent.sh <new folder> [port]     dotnet and python3 must be in the PATH. About 90 seconds: most of it is waiting for connections that say nothing. Works on Windows (Git Bash) too, with PYTHON=<python.exe>.
set -u; here="$(cd "$(dirname "$0")" && pwd)"; d="$1"; port="${2:-48655}"; [ -e "$d" ] && { echo "already there: $d"; exit 1; }; mkdir -p "$d"
dotnet build "$here/SilentTest.csproj" -c Release -o "$d/bin" 2>&1 | grep -E " error |Elapsed" ; [ -f "$d/bin/SilentTest.dll" ] || { echo "not built"; exit 1; }
"${PYTHON:-python3}" -B "$here/silent_proxy.py" "$port" "$d/proxy.txt" githubusercontent.com 40,0,-,10 & p=$!; trap 'kill $p 2>/dev/null' EXIT; sleep 1
HTTPS_PROXY="http://127.0.0.1:$port" dotnet "$d/bin/SilentTest.dll" "$d/files"; code=$?; echo "-- the proxy"; cat "$d/proxy.txt"; exit $code
