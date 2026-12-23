#!/usr/bin/env bash
# The first page of the setup, again and again, exactly as the tour gets there (a downloaded app, moved with the Finder, allowed, started a second
# time): is the next page on the screen after Continue? In 3 of 9 tours of 1.2.0 the old one stayed until the next click.
#   first-page.sh <folder of the check scripts> <folder for the results> <seconds> <name=disk image>...
# The versions take turns until the time is up. Afterwards compare each round's pictures "files" and "pack".
set -uo pipefail
tour=$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)
here=$(cd "${1:?check scripts}" && pwd)
all=$2 until=$3
shift 3
results=$all
. "$here/check-tools.sh"
work=$(mktemp -d)
bad=0 shot=0 method=mouse
eval "$(sed -n '/^picture() {/,/^section() /p' "$tour/tour.sh")"
. "$tour/tour-mac.sh"

cat >"$work/gl.swift" <<'SWIFT'
import OpenGL
import Metal
var format: CGLPixelFormatObj?
var count: GLint = 0
let wanted = [kCGLPFAAccelerated, kCGLPFAOpenGLProfile, CGLPixelFormatAttribute(UInt32(kCGLOGLPVersion_3_2_Core.rawValue)), CGLPixelFormatAttribute(0)]
let answer = CGLChoosePixelFormat(wanted, &format, &count)
print("OpenGL with a graphics chip:", answer == kCGLNoError && count > 0 ? "yes" : "no", "| Metal:", MTLCreateSystemDefaultDevice()?.name ?? "no")
SWIFT
swiftc "$work/gl.swift" -o "$work/gl" 2>&1 | grep error
"$work/gl"
sw_vers
sudo spctl --global-enable 2>&1 || true
sudo sysadminctl -addUser "$admin" -fullName Tour -password "$password" -admin 2>&1
serve_releases "[]"
round=0
while [ $SECONDS -lt "$until" ]; do
    round=$((round + 1))
    for pair in "$@"; do
        results=$all/${pair%%=*}-$round shot=0 method=mouse # else the versions take turns between mouse and press too
        mkdir -p "$results"
        from=$SECONDS
        install_like_a_player "${pair#*=}" >"$results/install.txt" 2>&1
        grep -E "FAILED" "$results/install.txt"
        start_app
        choose_place
        picture pack
        [ $round != 1 ] || vmmap "$(launcher_id)" 2>/dev/null | grep -oE "[A-Za-z]*(AGXMetal|AppleParavirt|GLEngine|GLRenderer|OpenGL|MTL)[A-Za-z0-9]*" | sort -u | tr '\n' ' '
        grep -h "OpenGL\|\[ERR\]" "$data"/logs/*.txt | cut -c1-200 | sort | uniq -c | head -5
        quit_app
        echo "== ${pair%%=*} $round took $((SECONDS - from)) s"
    done
done
