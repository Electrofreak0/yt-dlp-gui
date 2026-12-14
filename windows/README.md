# yt-dlp GUI (C# / WinForms)

Desktop front end for yt-dlp. Open `YtDlpGui.sln` in Visual Studio 2022, pick **Release**, and
**Build → Build Solution**. The program is `YtDlpGui\bin\Release\yt-dlp GUI.exe`: one file that runs on any
Windows 10/11 PC (it uses .NET Framework 4.8, which comes with Windows).

On launch it updates yt-dlp to the latest stable release and downloads ffmpeg and Deno if they're missing,
verifying every download against its published SHA-256. Tools live in `%LOCALAPPDATA%\ytdlp-gui\bin`;
settings in `%LOCALAPPDATA%\ytdlp-gui\settings.json`.

Files:
- `Program.cs`        entry point
- `MainForm.cs`       the window (built in code)
- `CommandBuilder.cs` turns the options into yt-dlp arguments
- `Deps.cs`           dependency checker/downloader
- `Settings.cs`       saved options
