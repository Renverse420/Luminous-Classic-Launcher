bash <<'END'
app="/Applications/Luminous & Classic Launcher.app"
tests="${HOME:?}/lcl-native"
settings="$HOME/Library/Application Support/LuminousClassicLauncher/config.json"
stop() { echo; echo "STOPPED: $1"; exit 1; }
version() { plutil -extract CFBundleShortVersionString raw "$app/Contents/Info.plist" 2>/dev/null; }

pgrep -f "Contents/MacOS/LuminousClassicLauncher" >/dev/null && stop "Please close the launcher first. Nothing was changed."
if [ ! -e "$app" ]; then
    work=$(mktemp -d)
    echo "Downloading launcher 1.5.2 ..."
    curl -fL -# -o "$work/launcher.dmg" https://github.com/Renverse420/Luminous-Classic-Launcher/releases/download/v1.5.2/LuminousClassicLauncher_macOS_arm64.dmg || stop "The download failed. Nothing was changed."
    echo "2f0ab071894d460bf7b5eba39c3d86e096044c866843406fcd2857ad34f8b1a1  $work/launcher.dmg" | shasum -a 256 -c - >/dev/null 2>&1 || stop "The download is damaged. Nothing was changed."
    mkdir "$work/image"
    hdiutil attach -nobrowse -readonly -mountpoint "$work/image" "$work/launcher.dmg" </dev/null >/dev/null || stop "The disk image did not open. Nothing was changed."
    ditto "$work/image/Luminous & Classic Launcher.app" "$app" || stop "The launcher could not be copied to Applications. The test folder is still there."
    hdiutil detach "$work/image" >/dev/null
fi
codesign --verify --deep --strict "$app" 2>/dev/null || stop "The launcher in Applications is damaged. The test folder is still there."
echo "Launcher $(version) is in Applications."

if [ -d "$tests" ]; then
    grep -q "lcl-native" "$settings" 2>/dev/null && stop "Your launcher settings still use a file in the test folder, so it was not deleted: $(grep "lcl-native" "$settings" | head -3)"
    mount | grep -q "$tests" && stop "A disk image from the test folder is still open, so it was not deleted. Restart the Mac and try again."
    rm -r "$tests" && echo "The test folder is deleted."
fi
echo "All done. You can open the launcher from Applications."
END
