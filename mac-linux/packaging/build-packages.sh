#!/usr/bin/env bash
# Builds the macOS (Apple Silicon) and Linux packages into ./dist.
# Needs the .NET 8 SDK. Runs on macOS, Linux, or Windows (Git Bash / WSL).
#   ./packaging/build-packages.sh            # all: osx-arm64, linux-x64, linux-arm64
#   ./packaging/build-packages.sh osx-arm64  # just one
set -euo pipefail
cd "$(dirname "$0")/.."
ROOT="$PWD"
VERSION=$(sed -n 's:.*<Version>\(.*\)</Version>.*:\1:p' src/YtDlpGui.App/YtDlpGui.App.csproj)
RIDS=("${@:-osx-arm64 linux-x64 linux-arm64}")
read -r -a RIDS <<< "${RIDS[*]}"
DIST="$ROOT/dist"
mkdir -p "$DIST"
export AVALONIA_TELEMETRY_OPTOUT=1 DOTNET_CLI_TELEMETRY_OPTOUT=1

for RID in "${RIDS[@]}"; do
  PUB="$ROOT/build/publish/$RID"
  rm -rf "$PUB"
  echo "== Publishing $RID"
  dotnet publish src/YtDlpGui.App/YtDlpGui.App.csproj -c Release -r "$RID" --self-contained true \
    -p:RuntimeIdentifiers= -p:DisableTransitiveFrameworkReferenceDownloads=true \
    -p:DebugType=none -p:DebugSymbols=false -o "$PUB" -v q

  STAGE="$ROOT/build/stage/$RID"
  rm -rf "$STAGE"; mkdir -p "$STAGE"

  case "$RID" in
    osx-*)
      NAME="ytdlp-gui-$VERSION-macos-arm64"
      APP="$STAGE/$NAME/yt-dlp GUI.app"
      mkdir -p "$APP/Contents/MacOS" "$APP/Contents/Resources"
      cp -R "$PUB"/. "$APP/Contents/MacOS/"
      cp packaging/icon.icns "$APP/Contents/Resources/AppIcon.icns"
      sed "s/@VERSION@/$VERSION/g" packaging/macos/Info.plist > "$APP/Contents/Info.plist"
      printf 'APPL????' > "$APP/Contents/PkgInfo"
      chmod +x "$APP/Contents/MacOS/ytdlp-gui"
      cp packaging/macos/install-mac.sh "$STAGE/$NAME/"
      chmod +x "$STAGE/$NAME/install-mac.sh"
      cp packaging/README.txt "$STAGE/$NAME/"
      # sign ad hoc when building on a Mac; otherwise install-mac.sh does it on the user's Mac
      if command -v codesign >/dev/null 2>&1; then codesign --force --deep --sign - "$APP"; fi
      (cd "$STAGE" && rm -f "$DIST/$NAME.zip" && zip -qry "$DIST/$NAME.zip" "$NAME")
      echo "   -> dist/$NAME.zip"
      # on a Mac: also a .dmg with the signed app and an Applications shortcut to drag it onto
      if command -v hdiutil >/dev/null 2>&1; then
        DMGDIR="$ROOT/build/dmg"
        rm -rf "$DMGDIR"; mkdir -p "$DMGDIR"
        ditto "$APP" "$DMGDIR/yt-dlp GUI.app"
        ln -s /Applications "$DMGDIR/Applications"
        cp packaging/macos/dmg-readme.txt "$DMGDIR/Read Me.txt"
        rm -f "$DIST/$NAME.dmg"
        hdiutil create -quiet -volname "yt-dlp GUI $VERSION" -srcfolder "$DMGDIR" -fs HFS+ -format UDZO "$DIST/$NAME.dmg"
        echo "   -> dist/$NAME.dmg"
      fi
      ;;
    linux-*)
      ARCH="${RID#linux-}"
      NAME="ytdlp-gui-$VERSION-linux-$ARCH"
      mkdir -p "$STAGE/$NAME/app"
      cp -R "$PUB"/. "$STAGE/$NAME/app/"
      chmod +x "$STAGE/$NAME/app/ytdlp-gui"
      cp packaging/icon-256.png "$STAGE/$NAME/ytdlp-gui.png"
      cp packaging/linux/install-linux.sh packaging/linux/ytdlp-gui.desktop packaging/README.txt "$STAGE/$NAME/"
      cat > "$STAGE/$NAME/ytdlp-gui" <<'EOF'
#!/usr/bin/env bash
# Runs yt-dlp GUI from this folder without installing it.
exec "$(dirname "$(readlink -f "$0")")/app/ytdlp-gui" "$@"
EOF
      chmod +x "$STAGE/$NAME/ytdlp-gui" "$STAGE/$NAME/install-linux.sh"
      tar -C "$STAGE" -czf "$DIST/$NAME.tar.gz" "$NAME"
      echo "   -> dist/$NAME.tar.gz"
      ;;
  esac
done
