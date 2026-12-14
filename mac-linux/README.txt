yt-dlp GUI 2.0.3 for macOS (Apple Silicon) and Linux
====================================================

This is a cross-platform version of the Windows yt-dlp GUI. It has the same features:
the Links and Output windows, link previews, custom file names, playlist and channel
folders, the pre-download check, and window layouts. Everything is included, so you
don't need to install .NET. On first launch it downloads yt-dlp, ffmpeg and Deno into
its own data folder. Each download is checked against its published SHA-256 checksum.

macOS (M1 or later, macOS 12+)
------------------------------
1. Open ytdlp-gui-2.0.3-macos-arm64.dmg and drag "yt-dlp GUI" onto Applications.
2. Open it from Applications. The first time, macOS says it can't verify the app,
   because it isn't notarized by Apple: click Done, then go to System Settings >
   Privacy & Security, scroll down to "yt-dlp GUI was blocked" and click Open Anyway.
   You only need to do this once.

Built on your own computer instead (packaging/build-packages.sh on Linux or Windows)?
That copy isn't signed. Either run the .zip's install-mac.sh in Terminal
("bash install-mac.sh"), which signs the app on your Mac and installs it, or turn
the unpacked .zip into a signed .dmg on a Mac with packaging/macos/make-dmg.sh.

Settings and tools are kept in ~/Library/Application Support/ytdlp-gui.
If ffmpeg is installed with Homebrew (brew install ffmpeg), the app uses that copy.

Browser cookies on a Mac (Advanced tab > Cookies from browser):
- Safari: macOS only lets apps read Safari's cookies with Full Disk Access. If the app
  can't read them, it offers to open System Settings > Privacy & Security >
  Full Disk Access. Turn on "yt-dlp GUI" there, then quit and reopen the app.
  If you reinstall the app, you may need to turn it on again.
- Chrome, Edge, Brave, Opera, Vivaldi: the first time, macOS asks to let "security" use
  "<browser> Safe Storage" from your keychain. Enter your Mac password and click
  Always Allow.

Linux (x64 or arm64)
--------------------
1. tar -xzf ytdlp-gui-2.0.3-linux-x64.tar.gz      (use linux-arm64 on ARM)
2. Run it in place:    ./ytdlp-gui-2.0.3-linux-x64/ytdlp-gui
   Or install it for your user, with an app-menu entry:
                       bash ytdlp-gui-2.0.3-linux-x64/install-linux.sh
   (Uninstall: run install-linux.sh --uninstall.)

The app needs X11 or XWayland, plus fontconfig. Both are present on normal desktop
installs. On a minimal system, install libx11-6, libice6, libsm6 and libfontconfig1
(Debian/Ubuntu names).
Settings and tools are kept in ~/.local/share/ytdlp-gui (or $XDG_DATA_HOME/ytdlp-gui).
If ffmpeg or deno is already on your PATH, the app uses that copy.

Building from source
--------------------
Install the .NET 8 SDK, then run:  ./packaging/build-packages.sh
The packages are written to dist/.
