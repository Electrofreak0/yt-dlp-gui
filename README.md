# yt-dlp GUI

A desktop front end for [yt-dlp](https://github.com/yt-dlp/yt-dlp). Paste links, pick a format, and download.

- **Links window**: one row per link, with a preview on the right (thumbnail, title, length; playlists and
  channels show their item count). You can type a custom file name under each link.
- **Formats**: video + audio, video only, audio only, and audio extraction (VBR/CBR quality), plus custom
  format strings. Subtitles, metadata, cookies from your browser, and any extra yt-dlp options are also supported.
- **Pre-download check**: before anything downloads, it checks the length, the estimated file size against
  free disk space, and the limits of the output format.
- **Progress**: shows the current step (downloading video, downloading audio, merging, adding metadata) with
  speed and ETA.
- **Playlists and channels** are saved in a folder named after the playlist or channel.
- **Window layouts**: the main window, Links and Output can be arranged with one click.
- **Dependencies are handled for you.** On launch it updates yt-dlp to the latest stable release and
  downloads ffmpeg and Deno if they're missing. Each download is checked against its published SHA-256.

## Download

See [Releases](../../releases) for ready-to-run builds:

| System | File |
|---|---|
| Windows 10/11 | `ytdlp-gui-<version>-windows.zip`: unzip and run `yt-dlp GUI.exe` (no install needed) |
| macOS, Apple Silicon (M1 or later), macOS 12+ | `ytdlp-gui-<version>-macos-arm64.dmg`: drag the app to Applications. First launch: System Settings › Privacy & Security › **Open Anyway** (the app isn't notarized by Apple) |
| Linux x64 | `ytdlp-gui-<version>-linux-x64.tar.gz` |
| Linux ARM64 | `ytdlp-gui-<version>-linux-arm64.tar.gz` |

Mac, Linux and Windows packages are built by GitHub Actions ([`.github/workflows/build.yml`](.github/workflows/build.yml)) and attached automatically when a release is published on GitHub (with a tag like `v2.0.4`).

The Windows build uses .NET Framework 4.8, which comes with Windows. The Mac and Linux builds are self-contained (.NET doesn't need to be installed).
Install steps are in [mac-linux/README.txt](mac-linux/README.txt).

## Source

| Folder | What it is | Build |
|---|---|---|
| [`windows/`](windows) | The Windows app (C# WinForms, .NET Framework 4.8): one small `.exe` that runs on any Windows 10/11 PC | Open `windows/YtDlpGui.sln` in Visual Studio 2022, then build **Release** |
| [`mac-linux/`](mac-linux) | The cross-platform app (C# + [Avalonia](https://avaloniaui.net/), .NET 8) for macOS and Linux | `mac-linux/packaging/build-packages.sh` (needs the .NET 8 SDK); packages go to `mac-linux/dist/` |

Both apps work the same way and store their settings separately:

- Windows: `%LOCALAPPDATA%\ytdlp-gui`
- macOS: `~/Library/Application Support/ytdlp-gui`
- Linux: `~/.local/share/ytdlp-gui`
