#!/bin/bash
# Builds a signed, drag-to-Applications .dmg of yt-dlp GUI on this Mac, from the unpacked release zip.
#   bash ~/Downloads/make-dmg.sh [folder containing "yt-dlp GUI.app"]
# The app is signed ad hoc (no Apple account needed). It isn't notarized, so on other Macs the first
# launch needs System Settings > Privacy & Security > Open Anyway.
set -euo pipefail
SRC="${1:-$HOME/Downloads/ytdlp-gui-2.0.3-macos-arm64}"
APP_IN="$SRC/yt-dlp GUI.app"
[ -d "$APP_IN" ] || { echo "Can't find \"yt-dlp GUI.app\" in $SRC"; exit 1; }
VERSION=$(/usr/libexec/PlistBuddy -c "Print :CFBundleShortVersionString" "$APP_IN/Contents/Info.plist")
OUT="$HOME/Downloads/ytdlp-gui-${VERSION}-macos-arm64.dmg"
WORK=$(mktemp -d)
trap 'rm -rf "$WORK"' EXIT

echo "Signing yt-dlp GUI ${VERSION}..."
ditto "$APP_IN" "$WORK/yt-dlp GUI.app"
xattr -cr "$WORK/yt-dlp GUI.app"
codesign --force --deep --sign - "$WORK/yt-dlp GUI.app"
codesign --verify --deep --strict "$WORK/yt-dlp GUI.app"

echo "Building the disk image..."
ln -s /Applications "$WORK/Applications"
cat > "$WORK/Read Me.txt" <<'TXT'
yt-dlp GUI for Apple Silicon Macs (M1 or later, macOS 12+)

1. Drag "yt-dlp GUI" onto the Applications folder.
2. Open it from Applications.

The first time, macOS says it can't verify the app, because it isn't notarized
by Apple. Click Done, then open System Settings > Privacy & Security, scroll
down to "yt-dlp GUI was blocked", and click Open Anyway. You only need to do
this once.

On first launch the app downloads yt-dlp, ffmpeg and Deno and checks each
against its published SHA-256. Settings and tools are kept in
~/Library/Application Support/ytdlp-gui.

Source: https://github.com/Electrofreak0/yt-dlp-gui
TXT
rm -f "$OUT"
hdiutil create -quiet -volname "yt-dlp GUI ${VERSION}" -srcfolder "$WORK" -fs HFS+ -format UDZO "$OUT"
echo "Done: $OUT"
