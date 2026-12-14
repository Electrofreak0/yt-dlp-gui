#!/usr/bin/env bash
# Installs yt-dlp GUI for the current user (no sudo):
#   ~/.local/opt/ytdlp-gui            the program
#   ~/.local/bin/ytdlp-gui            command to start it
#   ~/.local/share/applications/      app-menu entry
# Uninstall: bash install-linux.sh --uninstall
set -euo pipefail
HERE="$(cd "$(dirname "$0")" && pwd)"
OPT="$HOME/.local/opt/ytdlp-gui"
BIN="$HOME/.local/bin"
APPS="${XDG_DATA_HOME:-$HOME/.local/share}/applications"
ICONS="${XDG_DATA_HOME:-$HOME/.local/share}/icons/hicolor/256x256/apps"

if [ "${1:-}" = "--uninstall" ]; then
  rm -rf "$OPT" "$BIN/ytdlp-gui" "$APPS/ytdlp-gui.desktop" "$ICONS/ytdlp-gui.png"
  echo "Removed. (Settings and downloaded tools stay in ${XDG_DATA_HOME:-$HOME/.local/share}/ytdlp-gui.)"
  exit 0
fi

rm -rf "$OPT"; mkdir -p "$OPT" "$BIN" "$APPS" "$ICONS"
cp -R "$HERE/app/." "$OPT/"
chmod +x "$OPT/ytdlp-gui"
ln -sf "$OPT/ytdlp-gui" "$BIN/ytdlp-gui"
cp "$HERE/ytdlp-gui.png" "$ICONS/ytdlp-gui.png"
sed "s#^Exec=.*#Exec=$OPT/ytdlp-gui#" "$HERE/ytdlp-gui.desktop" > "$APPS/ytdlp-gui.desktop"
command -v update-desktop-database >/dev/null && update-desktop-database "$APPS" >/dev/null 2>&1 || true
command -v gtk-update-icon-cache >/dev/null && gtk-update-icon-cache -q "${ICONS%/256x256/apps}" >/dev/null 2>&1 || true

echo "Installed. Start it from your app menu (yt-dlp GUI) or run: ytdlp-gui"
case ":$PATH:" in *":$BIN:"*) ;; *) echo "(Add $BIN to your PATH to use the ytdlp-gui command.)";; esac
