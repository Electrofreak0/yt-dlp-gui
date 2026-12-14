#!/bin/bash
# Installs "yt-dlp GUI.app" into /Applications (or ~/Applications if you can't write there)
# and makes macOS accept it: the app isn't notarized by Apple, so this removes the
# "downloaded from the internet" quarantine flag and signs it ad hoc on this Mac.
# Run it from Terminal:   bash install-mac.sh
set -euo pipefail
HERE="$(cd "$(dirname "$0")" && pwd)"
SRC="$HERE/yt-dlp GUI.app"
[ -d "$SRC" ] || { echo "Can't find 'yt-dlp GUI.app' next to this script."; exit 1; }
[ "$(uname -m)" = "arm64" ] || echo "Note: this build is for Apple Silicon (M1 or later) Macs."

DEST_DIR=/Applications
[ -w "$DEST_DIR" ] || DEST_DIR="$HOME/Applications"
mkdir -p "$DEST_DIR"
DEST="$DEST_DIR/yt-dlp GUI.app"

echo "Installing to $DEST"
rm -rf "$DEST"
cp -R "$SRC" "$DEST"
xattr -cr "$DEST"
codesign --force --deep --sign - "$DEST" >/dev/null 2>&1 || echo "Note: ad-hoc signing failed; the app may still open."
echo "Done. Opening yt-dlp GUI…"
open "$DEST"
