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
