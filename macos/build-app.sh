#!/usr/bin/env bash
# Builds "Luminous & Classic Launcher.app" for one kind of Mac and packs it into a disk image.
# Needs a Mac with Apple's command line tools and the .NET SDK.
#
#   macos/build-app.sh arm64|x64 <output folder>
#
# LCL_VERSION replaces the project's version number (check-update.sh builds an older one that way).
#
# There is no Apple Developer ID behind these builds. The app only gets an "ad hoc" signature: macOS runs it, but the
# player has to allow the first start in System Settings. The disk image's window says how.
set -euo pipefail

arch=${1:?arm64 or x64}
out=${2:?output folder}
case "$arch" in
    # The self-update looks for these names.
    arm64) image=LuminousClassicLauncher_macOS_arm64.dmg ;;
    x64) image=LuminousClassicLauncher_macOS_Intel.dmg ;;
    *)
        echo "Unknown architecture: $arch" >&2
        exit 2
        ;;
esac

here=$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)
project=$here/../WheelWizard/WheelWizard.csproj
version=${LCL_VERSION:-$(sed -n 's/.*<Version>\(.*\)<\/Version>.*/\1/p' "$project")}
name="Luminous & Classic Launcher"
work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT

echo "== Building $version for $arch"
dotnet publish "$project" \
    --runtime "osx-$arch" \
    --configuration Release \
    --output "$work/publish" \
    --self-contained true \
    -p:Version="$version" \
    -p:UseAppHost=true \
    -p:PublishSingleFile=true \
    -p:IncludeNativeLibrariesForSelfExtract=true \
    -p:EnableCompressionInSingleFile=true

echo "== Making the app"
app="$work/$name.app"
mkdir -p "$app/Contents/MacOS" "$app/Contents/Resources"
# Under its own name: .NET unpacks into ~/.net/<program name>, and "WheelWizard" there belongs to Wheel Wizard.
cp "$work/publish/WheelWizard" "$app/Contents/MacOS/LuminousClassicLauncher"
chmod 755 "$app/Contents/MacOS/LuminousClassicLauncher"
cp "$here/AppIcon.icns" "$here/../LICENSE" "$app/Contents/Resources/"
sed "s/@VERSION@/$version/" "$here/Info.plist" >"$app/Contents/Info.plist"
plutil -lint "$app/Contents/Info.plist"
codesign --force --sign - "$app"
codesign --verify --deep --strict --verbose=2 "$app"

echo "== Making the disk image"
mkdir -p "$out"
rm -f "$out/$image"
python3 -m venv "$work/python"
"$work/python/bin/pip" install --quiet --disable-pip-version-check --only-binary :all: --require-hashes \
    --requirement "$here/disk-image-requirements.txt"
"$work/python/bin/dmgbuild" --settings "$here/disk-image.py" -D "folder=$here" -D "app=$app" "$name" "$out/$image"
ls -l "$out/$image"
