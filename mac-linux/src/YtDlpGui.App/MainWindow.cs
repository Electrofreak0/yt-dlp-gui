using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;

namespace YtDlpGui
{
    /// <summary>
    /// The main window: settings tabs, Download / Cancel / Preview, progress, and the logic that runs yt-dlp.
    /// Same behaviour as the Windows app; the Links and Output sections are separate windows.
    /// </summary>
    public class MainWindow : Window
    {
        const string AppTitle = "yt-dlp GUI";
        static readonly Regex Ansi = new Regex(@"\x1b\[[0-9;]*[A-Za-z]", RegexOptions.Compiled);

        static readonly string[] Qualities = { "best", "2160", "1440", "1080", "720", "480", "360", "worst" };
        static readonly string[] Containers = { "(default)", "mp4", "mkv", "webm", "mov" };
        static readonly string[] AudioFormats = { "mp3", "m4a", "opus", "aac", "flac", "wav", "vorbis", "best" };
        static readonly string[] AudioModes = { "VBR (variable bitrate)", "CBR (constant bitrate)" };
        static readonly string[] VbrLevels = { "0 (best)", "1", "2 (high)", "3", "4", "5 (medium)", "6", "7", "8", "9 (low)", "10 (worst)" };
        static readonly string[] CbrRates = { "320K", "256K", "224K", "192K", "160K", "128K", "112K", "96K", "64K", "48K", "32K" };
        static readonly string[] Browsers = Platform.IsMac
            ? new[] { "(none)", "safari", "chrome", "firefox", "edge", "brave", "opera", "chromium", "vivaldi" }
            : new[] { "(none)", "firefox", "chrome", "chromium", "brave", "edge", "opera", "vivaldi" };
        static readonly string[] Templates =
        {
            "%(title)s [%(id)s].%(ext)s", "%(title)s.%(ext)s", "%(uploader)s - %(title)s.%(ext)s",
            "%(playlist_title)s/%(playlist_index)03d - %(title)s.%(ext)s", "%(upload_date)s - %(title)s.%(ext)s",
        };
        static readonly string[] VaSources = { "Best quality", "Prefer AAC (m4a)", "Prefer Opus" };
        static readonly string[] VaSourceKeys = { "best", "m4a", "opus" };

        static readonly IBrush Info = Ui.B(Ui.AccentText), Err = Ui.B(Ui.Error), MutedB = Ui.B(Ui.Muted);

        Settings settings;
        readonly ProgressTracker tracker = new ProgressTracker();
        Process proc;
        StreamWriter runLog;
        bool updating, isRunning;
        CancellationTokenSource depCts, checkCts;
        readonly DispatcherTimer tickTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
        public static string RunLogPath => Path.Combine(Deps.DataDir, "logs", "last-run.log");

        // controls
        TextBox ffmpegBox, ytdlpBox, outDirBox, templateBox, archiveBox, playlistItemsBox, subLangsBox, rateBox, extraBox, customFmtBox, vaLangBox;
        ComboBox qualityBox, containerBox, audioFmtBox, audioModeBox, audioQBox, cookiesBox, vaSourceBox, vaCodecBox, vaModeBox, vaQBox;
        RadioButton modeVideo, modeVideoOnly, modeAudio, modeCustom;
        ToggleSwitch playlistChk, playlistFolderChk, writeSubsChk, autoSubsChk, embedSubsChk, thumbChk, metaChk, chaptersChk,
                     restrictChk, noOverwriteChk, preCheckChk, autoUpdateChk, autoFfmpegChk, autoDenoChk, qtChk;
        Button runBtn, cancelBtn, previewBtn, depBtn, reinstallBtn;
        ProgressBar progress;
        TextBlock stepLabel, detailLabel, status, depStatus, audioHint, vaHint;
        Border videoGroup, vAudioGroup, audioGroup, customGroup;
        readonly List<string> vaCodecKeys = new List<string>();

        // the other windows
        readonly LinkList links = new LinkList();
        LinksWindow linksWin;
        OutputWindow outWin;

        public MainWindow()
        {
            Title = AppTitle;
            if (Ui.AppIcon != null) Icon = Ui.AppIcon;
            Background = Ui.B(Ui.Bg);
            Width = 980; Height = 740;
            MinWidth = 780; MinHeight = 640;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;

            settings = Settings.Load();
            links.Context = () => { var st = ReadFromUi(); return (st, CommandBuilder.ResolveYtDlp(st)); };
            linksWin = new LinksWindow(links, RunDownload);
            outWin = new OutputWindow(() => RunLogPath);

            Content = BuildUi();
            LoadIntoUi(settings);
            UpdateModeState();
            RefreshDepStatus();

            links.PreviewStateChanged += (o, e) => UpdateDownloadButtons();
            links.RowsChanged += (o, e) => UpdateDownloadButtons();
            tickTimer.Tick += (s, e) => { if (proc != null && tracker.InPostProcessing) { tracker.Tick(); ShowProgress(); } };

            Opened += async (s, e) =>
            {
                Log($"yt-dlp GUI {typeof(MainWindow).Assembly.GetName().Version?.ToString(3)} on {Platform.Description}\n", MutedB);
                // first run: ask for the download folder before the Links and Output windows appear (they'd cover the question)
                if (Settings.IsFirstRun) await AskOutputFolder();
                PlaceWindows();
                if (settings.AutoUpdate) StartDepCheck(startup: true, force: false);
                UpdateDownloadButtons();
            };
            Closing += OnClosing;
        }

        // =============================================================== layout
        Control BuildUi()
        {
            // header: title, subtitle, window buttons
            var layoutBtn = Ui.Btn("Layout  ▾", null, "Arrange the main, Links and Output windows in a ready-made layout.");
            layoutBtn.Flyout = WindowLayouts.CreateMenu(l => WindowLayouts.Apply(l, this, linksWin, outWin));
            var linksBtn = Ui.Btn("Links", () => ShowTool(linksWin), "Show the Links window, where you paste links and see their previews.");
            var outputBtn = Ui.Btn("Output", () => ShowTool(outWin), "Show the Output window with messages from yt-dlp and this app.");
            var header = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), Margin = new Thickness(0, 0, 0, 10) };
            header.Children.Add(Ui.Row(12,
                new TextBlock { Text = "yt-dlp GUI", FontSize = 24, FontWeight = FontWeight.SemiBold, Foreground = Ui.B(Ui.Text) },
                Ui.Hint("Download video and audio from YouTube and 1,000+ sites").With(h => h.Margin = new Thickness(0, 6, 0, 0))).At(0, 0));
            header.Children.Add(Ui.Row(8, layoutBtn, linksBtn, outputBtn).At(0, 2));

            var tabs = new TabControl
            {
                Padding = new Thickness(0),
                Items =
                {
                    new AccessibleTabItem { Header = "Paths", Content = BuildPathsTab() },
                    new AccessibleTabItem { Header = "Format", Content = BuildFormatTab() },
                    new AccessibleTabItem { Header = "Subtitles & Metadata", Content = BuildSubsTab() },
                    new AccessibleTabItem { Header = "Advanced", Content = BuildAdvancedTab() },
                },
            };

            // bottom bar
            runBtn = Ui.Btn("▶  Download", RunDownload, "Start downloading. Length, file size and free space are checked first (can be turned off in Advanced).", primary: true);
            cancelBtn = Ui.Btn("■  Cancel", CancelRun, "Stop the current download or check.").With(b => b.IsEnabled = false);
            previewBtn = Ui.Btn("Preview command", Preview, "Show the yt-dlp command(s) the current options will run, in the Output window.");
            progress = new ProgressBar { Minimum = 0, Maximum = 100, Height = 6, MinWidth = 120, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0) };
            var saveBtn = Ui.Btn("Save settings", () => { ReadFromUi().Save(); status.Text = "Settings saved."; }, "Save these options now (they're also saved when you download or quit).");
            var openBtn = Ui.Btn("Open folder", () => OpenFolder(outDirBox.Text?.Trim()), "Open the output folder.");
            var bar = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,Auto,Auto,*,Auto,Auto"), Margin = new Thickness(0, 12, 0, 0) };
            bar.Children.Add(runBtn.At(0, 0));
            bar.Children.Add(cancelBtn.With(b => b.Margin = new Thickness(8, 0, 0, 0)).At(0, 1));
            bar.Children.Add(previewBtn.With(b => b.Margin = new Thickness(8, 0, 0, 0)).At(0, 2));
            bar.Children.Add(progress.At(0, 3));
            bar.Children.Add(saveBtn.At(0, 4));
            bar.Children.Add(openBtn.With(b => b.Margin = new Thickness(8, 0, 0, 0)).At(0, 5));

            stepLabel = new TextBlock { Text = "Ready", FontWeight = FontWeight.SemiBold, Foreground = Ui.B(Ui.AccentText), Margin = new Thickness(2, 10, 0, 0) };
            detailLabel = Ui.Hint(" ").With(h => h.Margin = new Thickness(2, 2, 0, 0));
            status = Ui.Hint("Ready").With(h => { h.Margin = new Thickness(2, 8, 0, 0); h.TextTrimming = TextTrimming.CharacterEllipsis; h.TextWrapping = TextWrapping.NoWrap; });

            var root = new DockPanel { Margin = new Thickness(18, 14, 18, 10) };
            DockPanel.SetDock(header, Dock.Top);
            DockPanel.SetDock(status, Dock.Bottom);
            var bottom = Ui.Column(0, bar, stepLabel, detailLabel);
            DockPanel.SetDock(bottom, Dock.Bottom);
            root.Children.Add(header);
            root.Children.Add(status);
            root.Children.Add(bottom);
            root.Children.Add(tabs);
            return root;
        }

        static ScrollViewer Page(Control c) => new ScrollViewer
        {
            Content = c.With(x => x.Margin = new Thickness(2, 12, 6, 4)), HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
        };

        /// <summary>A "label  [field]  [Browse…]" row.</summary>
        Grid PathRow(string label, TextBox box, Func<string, Task<string>> browse, string browseTip)
        {
            var g = new Grid { ColumnDefinitions = new ColumnDefinitions("150,*,Auto"), Margin = new Thickness(0, 0, 0, 8) };
            g.Children.Add(Ui.Label(label).At(0, 0));
            g.Children.Add(box.At(0, 1));
            var b = Ui.Btn("Browse…", async () => { var r = await browse(box.Text); if (r != null) box.Text = r; }, browseTip);
            g.Children.Add(b.With(x => x.Margin = new Thickness(8, 0, 0, 0)).At(0, 2));
            return g;
        }

        Control BuildPathsTab()
        {
            ffmpegBox = Ui.Field("ffmpeg or its folder. Leave blank to use the auto-downloaded copy (or one installed on your system).")
                .Tip("Path to ffmpeg or its folder. ffmpeg merges video and audio, converts audio and embeds metadata. " +
                     "Leave blank to use the copy this app downloads automatically (or Homebrew's / your system's).");
            ytdlpBox = Ui.Field("Leave blank to use the auto-updated copy (recommended).")
                .Tip("Use a specific yt-dlp program instead of the copy this app keeps up to date. Usually best left blank.");
            outDirBox = Ui.Field().Tip("Folder where finished downloads are saved.");
            templateBox = Ui.Field().Tip("How downloaded files are named. Use yt-dlp fields such as %(title)s, %(id)s, %(uploader)s, " +
                                         "%(upload_date)s and %(ext)s, or pick a preset from the list.");
            var presets = new MenuFlyout { Placement = PlacementMode.BottomEdgeAlignedRight };
            foreach (var t in Templates)
            {
                var item = new AccessibleMenuItem { Header = t };
                item.Click += (s, e) => templateBox.Text = t;
                presets.Items.Add(item);
            }
            var presetBtn = Ui.Btn("Presets  ▾", null, "Pick a ready-made filename template.").With(b => { b.Flyout = presets; b.Margin = new Thickness(8, 0, 0, 0); });
            var tplRow = new Grid { ColumnDefinitions = new ColumnDefinitions("150,*,Auto"), Margin = new Thickness(0, 0, 0, 2) };
            tplRow.Children.Add(Ui.Label("Filename template:").At(0, 0));
            tplRow.Children.Add(templateBox.At(0, 1));
            tplRow.Children.Add(presetBtn.At(0, 2));

            autoUpdateChk = Ui.Toggle("On launch, update yt-dlp to the latest stable release")
                .Tip("Each time the app starts, check for a newer stable yt-dlp and install it. Downloads are checksum-verified.");
            autoFfmpegChk = Ui.Toggle("Download ffmpeg automatically if missing")
                .Tip($"If ffmpeg isn't installed and no location is set, download it ({Deps.FfmpegSize}, one time).");
            autoDenoChk = Ui.Toggle("Download Deno (needed for YouTube) if missing")
                .Tip("Download Deno, the JavaScript runtime yt-dlp uses for YouTube. Without it some YouTube formats may be missing.");
            depBtn = Ui.Btn("Check / update now", () => StartDepCheck(false, false), "Check for a newer yt-dlp and download anything that's missing, right now.");
            reinstallBtn = Ui.Btn("Reinstall all", async () =>
            {
                if (updating || proc != null) return;
                var dlg = new ReinstallDialog(ReadFromUi());
                if (await dlg.ShowDialog<bool?>(this) == true) StartDepCheck(false, true, dlg.YtDlp, dlg.Ffmpeg, dlg.Deno);
            }, "Choose which of yt-dlp, ffmpeg and Deno to download again, replacing the current copies.");
            var versionsBtn = Ui.Btn("Show versions", CheckTools, "Show the installed versions of yt-dlp, ffmpeg and Deno, and where they are.");
            var folderBtn = Ui.Btn("Open folder", () => { Directory.CreateDirectory(Deps.BinDir); OpenFolder(Deps.BinDir); }, "Open the folder where this app keeps yt-dlp, ffmpeg and Deno.");
            var btnGrid = new Grid { ColumnDefinitions = new ColumnDefinitions("170,170"), RowDefinitions = new RowDefinitions("Auto,Auto"), VerticalAlignment = VerticalAlignment.Top };
            foreach (var (b, r, c) in new[] { (depBtn, 0, 0), (reinstallBtn, 0, 1), (versionsBtn, 1, 0), (folderBtn, 1, 1) })
            {
                b.HorizontalAlignment = HorizontalAlignment.Stretch; b.HorizontalContentAlignment = HorizontalAlignment.Center; b.Margin = new Thickness(3);
                btnGrid.Children.Add(b.At(r, c));
            }
            depStatus = Ui.Hint("").Tip("Versions of the tools this app manages, and the folder they're kept in.");
            var depGrid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), RowDefinitions = new RowDefinitions("Auto,Auto") };
            depGrid.Children.Add(Ui.Column(10, autoUpdateChk, autoFfmpegChk, autoDenoChk).At(0, 0));
            depGrid.Children.Add(btnGrid.At(0, 1));
            depGrid.Children.Add(depStatus.With(d => d.Margin = new Thickness(0, 10, 0, 0)).At(1, 0, 2));

            return Page(Ui.Column(0,
                PathRow("ffmpeg location:", ffmpegBox, async cur => await FirstRunDialog.PickFile(this, cur, "Choose ffmpeg"), "Browse for ffmpeg."),
                PathRow("yt-dlp program:", ytdlpBox, async cur => await FirstRunDialog.PickFile(this, cur, "Choose yt-dlp"), "Browse for a yt-dlp program."),
                PathRow("Output folder:", outDirBox, async cur => await FirstRunDialog.PickFolder(this, cur), "Choose the output folder."),
                tplRow,
                Ui.Hint("Uses yt-dlp output template fields, e.g. %(title)s, %(id)s, %(ext)s.").With(h => h.Margin = new Thickness(150, 0, 0, 14)),
                Ui.Section("Managed dependencies", depGrid)));
        }

        Control BuildFormatTab()
        {
            modeVideo = Ui.Radio("Video + audio", "mode").Tip("Download video with sound, merged into one file.");
            modeVideoOnly = Ui.Radio("Video only", "mode").Tip("Download only the picture, with no audio track. Nothing is re-encoded. " +
                                                                 "If a site only offers video with sound built in, the sound is removed after the download.");
            modeAudio = Ui.Radio("Audio only", "mode").Tip("Download only the audio and convert it to the format you choose.");
            modeCustom = Ui.Radio("Custom format string", "mode").Tip("Type your own yt-dlp format selector (advanced).");
            foreach (var rb in new[] { modeVideo, modeVideoOnly, modeAudio, modeCustom }) rb.IsCheckedChanged += (s, e) => UpdateModeState();

            qualityBox = Ui.Combo(Qualities, 110).Tip("Highest video resolution to download. 'best' takes the highest available; 'worst' the smallest.");
            containerBox = Ui.Combo(Containers, 120).Tip("File type of the finished video. MP4 plays almost everywhere; MKV accepts every codec; " +
                                                           "MOV is for Apple apps (QuickTime can't play MOV files over about 12 h 25 min).");
            qtChk = Ui.Toggle("QuickTime-compatible (H.264 + AAC)").Tip(
                "Prefer H.264 video and AAC audio so the file plays in QuickTime Player, Photos, iPhone and iPad. " +
                "Without it, YouTube's best quality is often AV1 video with Opus audio, which QuickTime can't play. " +
                "YouTube offers H.264 only up to 1080p; higher resolutions need this turned off. Applies to MP4 and MOV.");
            videoGroup = Ui.Section("Video", Ui.Wrap(Ui.Pair("Max resolution:", qualityBox), Ui.Pair("Container:", containerBox).With(p => p.Margin = new Thickness(16, 0, 0, 0)),
                                                     qtChk.With(t => t.Margin = new Thickness(16, -6, 0, -6))));

            // audio track of Video + audio
            vaSourceBox = Ui.Combo(VaSources, 170).Tip("Which audio track to download. YouTube usually offers AAC (m4a) and Opus; Best picks the higher quality one. " +
                                                       "If the preferred kind isn't available, the best available track is used.");
            vaLangBox = Ui.Field("default", 100).Tip("For videos with several audio languages (dubs): a language code such as en, es or ja. " +
                                                     "Leave blank for the video's original audio. If that language isn't offered, the original is used.");
            vaCodecBox = Ui.Combo(new string[0], 250).Tip("Keep the downloaded audio as is, or re-encode it with ffmpeg while video and audio are merged. " +
                                                          "The video itself is never re-encoded. Only codecs the chosen container can hold are listed.");
            vaModeBox = Ui.Combo(AudioModes, 200).Tip("VBR (variable bitrate) adapts to the audio for the best quality per size. CBR (constant bitrate) keeps the same bitrate throughout.");
            vaQBox = Ui.Combo(CbrRates, 110).Tip("VBR: 0 = best quality and largest, 10 = smallest. CBR: bitrate in kilobits per second.");
            vaHint = Ui.Hint("");
            vAudioGroup = Ui.Section("Audio", Ui.Column(2,
                Ui.Wrap(Ui.Pair("Source track:", vaSourceBox), Ui.Pair("Language:", vaLangBox).With(p => p.Margin = new Thickness(16, 0, 0, 0))),
                Ui.Wrap(Ui.Pair("Audio codec:", vaCodecBox), Ui.Pair("Bitrate mode:", vaModeBox).With(p => p.Margin = new Thickness(16, 0, 0, 0)),
                        Ui.Pair("Quality:", vaQBox).With(p => p.Margin = new Thickness(16, 0, 0, 0))),
                vaHint));
            vaModeBox.SelectionChanged += (s, e) => FillVaQualities(null);
            vaCodecBox.SelectionChanged += (s, e) => UpdateVaState();
            vaQBox.SelectionChanged += (s, e) => UpdateVaState();
            containerBox.SelectionChanged += (s, e) => FillVaCodecs(VaCodec);
            containerBox.SelectionChanged += (s, e) => UpdateQuickTimeState();

            // audio extraction
            audioFmtBox = Ui.Combo(AudioFormats, 110).Tip("Audio file type. MP3 and M4A play everywhere. Opus is smallest for the quality and is copied from YouTube " +
                                                          "without re-encoding. FLAC and WAV are lossless. 'best' keeps the original audio.");
            audioModeBox = Ui.Combo(AudioModes, 200).Tip("VBR (variable bitrate) adapts to the audio for the best quality per size. " +
                                                          "CBR (constant bitrate) keeps the same bitrate throughout. Opus only follows CBR.");
            audioQBox = Ui.Combo(VbrLevels, 120).Tip("VBR: 0 = best quality and largest file, 10 = smallest. CBR: bitrate in kilobits per second.");
            audioHint = Ui.Hint("");
            audioGroup = Ui.Section("Audio extraction", Ui.Column(2,
                Ui.Wrap(Ui.Pair("Audio format:", audioFmtBox), Ui.Pair("Bitrate mode:", audioModeBox).With(p => p.Margin = new Thickness(16, 0, 0, 0)),
                        Ui.Pair("Quality:", audioQBox).With(p => p.Margin = new Thickness(16, 0, 0, 0))),
                audioHint));
            audioModeBox.SelectionChanged += (s, e) => FillAudioQualities(null);
            audioFmtBox.SelectionChanged += (s, e) => UpdateAudioState();

            // custom
            customFmtBox = Ui.Field().Tip("yt-dlp format selector, e.g. bv*+ba/b (best video + best audio). Use 'List formats for first URL' to see the codes.");
            var listBtn = Ui.Btn("List formats for first URL", ListFormats, "List every format available for the first URL in the Output window, with its code, resolution, codec and size.");
            var customRow = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
            customRow.Children.Add(customFmtBox.At(0, 0));
            customRow.Children.Add(listBtn.With(b => b.Margin = new Thickness(8, 0, 0, 0)).At(0, 1));
            customGroup = Ui.Section("Custom format (-f)", Ui.Column(6, customRow,
                Ui.Hint("e.g. \"137+140\", \"bv*[ext=mp4]+ba[ext=m4a]/b\", \"bv*[vcodec^=avc1]+ba\". Container above also applies.")));

            // playlist
            playlistChk = Ui.Toggle("Download whole playlist if URL is a playlist")
                .Tip("If a link is a playlist, download all of its videos. When off, only the single video is downloaded.");
            playlistItemsBox = Ui.Field(width: 140).Tip("Which playlist items to download, e.g. 1-5,8 or 10: (10 to the end). Leave blank for all.");
            playlistFolderChk = Ui.Toggle("Save each playlist or channel in its own folder")
                .Tip("Playlist and channel links create a folder in the output folder, named after the playlist or channel, and save their videos inside it. " +
                     "Single videos are saved as usual. Has no effect if your filename template already includes a folder.");
            var pg = Ui.Section("Playlist", Ui.Column(4,
                Ui.Wrap(playlistChk, Ui.Pair("Items (e.g. 1-5,8,10:):", playlistItemsBox).With(p => p.Margin = new Thickness(20, 0, 0, 0))),
                playlistFolderChk));
            playlistChk.IsCheckedChanged += (o, e) => { if (links.Urls.Any()) links.RefreshAll(); UpdateDownloadButtons(); };
            var itemsTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(800) };
            itemsTimer.Tick += (o, e) => { itemsTimer.Stop(); if (links.Rows.Any(r => r.Info?.IsPlaylist == true)) links.RefreshAll(); };
            playlistItemsBox.TextChanged += (o, e) => { itemsTimer.Stop(); itemsTimer.Start(); };

            return Page(Ui.Column(0,
                Ui.Row(0, modeVideo, modeVideoOnly, modeAudio, modeCustom).With(r => r.Margin = new Thickness(2, 0, 0, 12)),
                videoGroup, vAudioGroup, audioGroup, customGroup, pg));
        }

        Control BuildSubsTab()
        {
            writeSubsChk = Ui.Toggle("Write subtitle files").Tip("Save subtitles as separate files next to the video.");
            autoSubsChk = Ui.Toggle("Include auto-generated").Tip("Also include YouTube's automatically generated subtitles.");
            embedSubsChk = Ui.Toggle("Embed in video").Tip("Put the subtitles inside the video file (MP4, MKV or WebM).");
            subLangsBox = Ui.Field(width: 180).Tip("Subtitle languages: codes or patterns separated by commas, e.g. en.*,ja. Use 'all' for every language.");
            thumbChk = Ui.Toggle("Embed thumbnail").Tip("Use the video's thumbnail as the file's cover art.");
            metaChk = Ui.Toggle("Embed metadata").Tip("Write the title, artist, date and description into the file's tags.");
            chaptersChk = Ui.Toggle("Embed chapters").Tip("Add the video's chapter markers to the file.");
            return Page(Ui.Column(0,
                Ui.Section("Subtitles", Ui.Column(4,
                    Ui.Wrap(writeSubsChk, autoSubsChk.With(t => t.Margin = new Thickness(18, 0, 0, 0)), embedSubsChk.With(t => t.Margin = new Thickness(18, 0, 0, 0))),
                    Ui.Wrap(Ui.Pair("Languages:", subLangsBox), Ui.Hint("comma-separated / regex, e.g. \"en.*,ja\" or \"all\"")))),
                Ui.Section("Embedding (requires ffmpeg)", Ui.Wrap(thumbChk, metaChk.With(t => t.Margin = new Thickness(18, 0, 0, 0)), chaptersChk.With(t => t.Margin = new Thickness(18, 0, 0, 0))))));
        }

        Control BuildAdvancedTab()
        {
            restrictChk = Ui.Toggle("Restrict filenames (ASCII, no spaces)").Tip("Use only plain letters, numbers, dashes and underscores in filenames (no spaces or special characters).");
            noOverwriteChk = Ui.Toggle("Don't overwrite existing files").Tip("Skip files that already exist instead of replacing them.");
            preCheckChk = Ui.Toggle("Before downloading, check length, file size, free disk space and format limits")
                .Tip("Before each download, look up the length and size and warn about low disk space, drive limits (FAT32) " +
                     "and format limits (MP3 over 4 GB, MOV over 12 h, WAV over 4 GB).");
            rateBox = Ui.Field(width: 110).Tip("Maximum download speed, e.g. 2M (2 MB/s) or 500K. Leave blank for no limit.");
            cookiesBox = Ui.Combo(Browsers, 160).Tip("Use your browser's cookies for videos that need you to be signed in (age-restricted or members-only)." +
                                                     (Platform.IsMac ? " Safari needs Full Disk Access for this app (System Settings › Privacy & Security)." : " Close the browser first."));
            cookiesBox.SelectionChanged += async (_, __) =>
            {
                if (loadingUi) return;
                var b = cookiesBox.SelectedItem?.ToString();
                if (b != null && b != "(none)") await CheckCookieAccess(b, false);
            };
            archiveBox = Ui.Field("Optional text file that records downloaded IDs so they are skipped next time.")
                .Tip("A text file that records every downloaded video ID. Videos already listed in it are skipped next time.");
            extraBox = Ui.Field().Tip("Any other yt-dlp options, passed exactly as typed.");
            var extraRow = new Grid { ColumnDefinitions = new ColumnDefinitions("150,*") };
            extraRow.Children.Add(Ui.Label("Extra arguments:").At(0, 0));
            extraRow.Children.Add(extraBox.At(0, 1));
            return Page(Ui.Column(10,
                restrictChk, noOverwriteChk, preCheckChk,
                new Grid { ColumnDefinitions = new ColumnDefinitions("150,Auto,*"), Margin = new Thickness(0, 6, 0, 0) }
                    .With(g => { g.Children.Add(Ui.Label("Rate limit:").At(0, 0)); g.Children.Add(rateBox.At(0, 1)); g.Children.Add(Ui.Hint("e.g. 2M or 500K (blank = unlimited)").With(h => h.Margin = new Thickness(10, 0, 0, 0)).At(0, 2)); }),
                new Grid { ColumnDefinitions = new ColumnDefinitions("150,Auto") }
                    .With(g => { g.Children.Add(Ui.Label("Cookies from browser:").At(0, 0)); g.Children.Add(cookiesBox.At(0, 1)); }),
                PathRow("Download archive:", archiveBox, async cur =>
                {
                    var f = await StorageProvider.SaveFilePickerAsync(new Avalonia.Platform.Storage.FilePickerSaveOptions
                    { Title = "Download archive", SuggestedFileName = "archive.txt", ShowOverwritePrompt = false });
                    return f?.TryGetLocalPath();
                }, "Choose or create the archive file."),
                extraRow,
                Ui.Hint("Passed to yt-dlp as-is, e.g. --sponsorblock-remove sponsor --concurrent-fragments 4").With(h => h.Margin = new Thickness(150, 0, 0, 0))));
        }

        // =============================================================== settings <-> UI
        static void SetCombo(ComboBox c, string value)
        {
            int i = c.Items.Cast<object>().Select(x => x?.ToString()).ToList().IndexOf(value);
            c.SelectedIndex = i >= 0 ? i : (c.Items.Count > 0 ? 0 : -1);
        }

        static string ComboText(ComboBox c) => c.SelectedItem?.ToString() ?? "";

        void LoadIntoUi(Settings s)
        {
            ffmpegBox.Text = s.FfmpegPath; ytdlpBox.Text = s.YtDlpPath; outDirBox.Text = s.OutputDir;
            templateBox.Text = s.FilenameTemplate;
            modeVideo.IsChecked = s.Mode == "video"; modeVideoOnly.IsChecked = s.Mode == "videoonly";
            modeAudio.IsChecked = s.Mode == "audio"; modeCustom.IsChecked = s.Mode == "custom";
            if (modeVideoOnly.IsChecked != true && modeAudio.IsChecked != true && modeCustom.IsChecked != true) modeVideo.IsChecked = true;
            SetCombo(qualityBox, s.Quality); SetCombo(containerBox, s.Container); qtChk.IsChecked = s.QuickTime;
            SetCombo(audioFmtBox, s.AudioFormat);
            LoadAudioQuality(s);
            customFmtBox.Text = s.CustomFormat;
            vaSourceBox.SelectedIndex = Math.Max(0, Array.IndexOf(VaSourceKeys, s.VideoAudioSource));
            vaLangBox.Text = s.VideoAudioLang;
            FillVaCodecs(s.VideoAudioCodec);
            vaModeBox.SelectedIndex = s.VideoAudioMode == "VBR" ? 0 : 1;
            FillVaQualities((s.VideoAudioQuality ?? "").Split(' ')[0]);
            playlistChk.IsChecked = s.Playlist; playlistItemsBox.Text = s.PlaylistItems; playlistFolderChk.IsChecked = s.PlaylistFolders;
            writeSubsChk.IsChecked = s.WriteSubs; autoSubsChk.IsChecked = s.AutoSubs; embedSubsChk.IsChecked = s.EmbedSubs;
            subLangsBox.Text = s.SubLangs;
            thumbChk.IsChecked = s.EmbedThumbnail; metaChk.IsChecked = s.EmbedMetadata; chaptersChk.IsChecked = s.EmbedChapters;
            restrictChk.IsChecked = s.RestrictFilenames; noOverwriteChk.IsChecked = s.NoOverwrites; preCheckChk.IsChecked = s.PreCheck;
            archiveBox.Text = s.DownloadArchive; rateBox.Text = s.RateLimit; loadingUi = true; SetCombo(cookiesBox, s.CookiesBrowser); loadingUi = false;
            extraBox.Text = s.ExtraArgs;
            autoUpdateChk.IsChecked = s.AutoUpdate; autoFfmpegChk.IsChecked = s.AutoFfmpeg; autoDenoChk.IsChecked = s.AutoDeno;
        }

        static bool On(ToggleSwitch t) => t?.IsChecked == true;
        static string T(TextBox t) => t?.Text ?? "";

        Settings ReadFromUi()
        {
            return new Settings
            {
                FfmpegPath = T(ffmpegBox), YtDlpPath = T(ytdlpBox), OutputDir = T(outDirBox),
                FilenameTemplate = T(templateBox),
                Mode = modeAudio.IsChecked == true ? "audio" : modeCustom.IsChecked == true ? "custom" : modeVideoOnly.IsChecked == true ? "videoonly" : "video",
                Quality = ComboText(qualityBox), Container = ComboText(containerBox), QuickTime = qtChk.IsChecked == true,
                AudioFormat = ComboText(audioFmtBox), AudioQualityMode = AudioModeIsCbr ? "CBR" : "VBR", AudioQuality = ComboText(audioQBox).Split(' ')[0],
                CustomFormat = T(customFmtBox),
                VideoAudioSource = VaSourceKeys[Math.Max(0, vaSourceBox.SelectedIndex)], VideoAudioLang = T(vaLangBox).Trim(),
                VideoAudioCodec = VaCodec, VideoAudioMode = vaModeBox.SelectedIndex == 0 ? "VBR" : "CBR",
                VideoAudioQuality = ComboText(vaQBox).Split(' ')[0],
                Playlist = On(playlistChk), PlaylistItems = T(playlistItemsBox), PlaylistFolders = On(playlistFolderChk),
                WriteSubs = On(writeSubsChk), AutoSubs = On(autoSubsChk), EmbedSubs = On(embedSubsChk), SubLangs = T(subLangsBox),
                EmbedThumbnail = On(thumbChk), EmbedMetadata = On(metaChk), EmbedChapters = On(chaptersChk),
                RestrictFilenames = On(restrictChk), NoOverwrites = On(noOverwriteChk), PreCheck = On(preCheckChk),
                DownloadArchive = T(archiveBox), RateLimit = T(rateBox), CookiesBrowser = cookiesBox.SelectedItem?.ToString() ?? "(none)",
                ExtraArgs = T(extraBox),
                AutoUpdate = On(autoUpdateChk), AutoFfmpeg = On(autoFfmpegChk), AutoDeno = On(autoDenoChk),
                MainBounds = settings?.MainBounds ?? "", LinksBounds = settings?.LinksBounds ?? "", OutputBounds = settings?.OutputBounds ?? "",
            };
        }

        // ---- audio extraction quality (two boxes: VBR/CBR, then the quality)
        bool AudioModeIsCbr => audioModeBox.SelectedIndex == 1;

        void FillAudioQualities(string want) => FillQualities(audioQBox, AudioModeIsCbr, want, 0, UpdateAudioState);

        static void FillQualities(ComboBox box, bool cbr, string want, int vbrDefault, Action after)
        {
            var items = cbr ? CbrRates : VbrLevels;
            box.Items.Clear();
            foreach (var i in items) box.Items.Add(i);
            int idx = -1;
            if (want != null)
                for (int i = 0; i < items.Length; i++)
                    if (items[i].Split(' ')[0].Equals(want, StringComparison.OrdinalIgnoreCase)) { idx = i; break; }
            if (idx < 0) idx = cbr ? Array.IndexOf(CbrRates, "192K") : vbrDefault;
            box.SelectedIndex = idx;
            after?.Invoke();
        }

        void LoadAudioQuality(Settings s)
        {
            string v = (s.AudioQuality ?? "0").Trim().Split(' ')[0];
            bool cbr = s.AudioQualityMode == "CBR" || v.EndsWith("K", StringComparison.OrdinalIgnoreCase);
            audioModeBox.SelectedIndex = cbr ? 1 : 0;
            FillAudioQualities(v);
        }

        void UpdateAudioState()
        {
            if (audioHint == null || audioModeBox == null || audioQBox == null) return;
            string fmt = ComboText(audioFmtBox);
            bool lossless = CommandBuilder.AudioIsLossless(fmt);
            audioModeBox.IsEnabled = audioQBox.IsEnabled = !lossless;
            audioHint.Text = lossless
                ? (fmt == "best" ? "Keeps the original audio; no re-encoding."
                   : fmt == "wav" ? "Lossless. Over ~6 h (4 GB) it's saved as RF64 WAV; some players can't open that. FLAC is smaller."
                   : "Lossless format; quality setting not used.")
                : AudioModeIsCbr ? "Same bitrate throughout; predictable file size."
                                 : "0 = best quality / largest file, 10 = smallest.";
        }

        // ---- audio track of Video + audio
        string VaCodec => vaCodecBox.SelectedIndex >= 0 && vaCodecBox.SelectedIndex < vaCodecKeys.Count ? vaCodecKeys[vaCodecBox.SelectedIndex] : "copy";

        void FillVaCodecs(string want)
        {
            if (vaCodecBox == null) return;
            string cont = ComboText(containerBox);
            vaCodecKeys.Clear();
            vaCodecKeys.AddRange(VideoAudio.Codecs.Where(c => VideoAudio.Fits(c, cont)));
            vaCodecBox.Items.Clear();
            foreach (var c in vaCodecKeys) vaCodecBox.Items.Add(VideoAudio.CodecLabel(c));
            int i = vaCodecKeys.IndexOf(want ?? "copy");
            vaCodecBox.SelectedIndex = Math.Max(0, i);
            UpdateVaState(want != null && want != "copy" && i < 0 ? want : null);
        }

        void FillVaQualities(string want) { if (vaQBox != null) FillQualities(vaQBox, vaModeBox.SelectedIndex == 1, want, 2, () => UpdateVaState()); }

        void UpdateVaState(string droppedCodec = null)
        {
            if (vaHint == null || vaModeBox == null || vaQBox == null || containerBox == null) return;
            string c = VaCodec, cont = ComboText(containerBox);
            bool copy = c == "copy", lossless = VideoAudio.IsLossless(c);
            vaModeBox.IsEnabled = vaQBox.IsEnabled = !copy && !lossless;
            string text;
            if (copy) text = "The audio is merged exactly as downloaded (usually AAC or Opus): fastest, no quality loss.";
            else
            {
                text = lossless
                    ? (c == "pcm" ? "Uncompressed, about 690 MB per hour of audio. " : "Lossless, about 60 % of the size of PCM. ") +
                      "It can't sound better than the downloaded track; it only avoids further loss."
                    : vaModeBox.SelectedIndex == 1 ? "Same bitrate throughout."
                    : c == "aac" || c == "opus" ? "0 = best (≈256 kbps) … 10 = smallest (≈32 kbps)."
                    : "0 = best quality / largest, 10 = smallest.";
                text += " Re-encoded while merging, which adds time after the download.";
                if (cont == "(default)") text += $" Saved as .{VideoAudio.OutputContainer(new Settings { Container = cont, VideoAudioCodec = c })}.";
            }
            if (droppedCodec != null)
                text = $"{VideoAudio.CodecLabel(droppedCodec)} doesn't fit in .{cont}, so the audio is kept as downloaded. " + text;
            else if (cont == "webm") text += " WebM can only hold Opus or Vorbis.";
            else if (cont == "mp4") text += copy ? "" : " MP4 can't hold Vorbis or PCM; choose MKV for those.";
            else if (cont == "mov") text += copy ? "" : " MOV can't hold Opus, Vorbis or FLAC; choose MKV for those.";
            vaHint.Text = text;
        }

        void UpdateModeState()
        {
            if (videoGroup == null) return;
            bool video = modeVideo.IsChecked == true, vonly = modeVideoOnly.IsChecked == true, audio = modeAudio.IsChecked == true, custom = modeCustom.IsChecked == true;
            qualityBox.IsEnabled = video || vonly;
            UpdateQuickTimeState();
            // only the cards for the chosen mode are shown
            videoGroup.IsVisible = video || vonly || custom;
            vAudioGroup.IsVisible = video;
            audioGroup.IsVisible = audio;
            customGroup.IsVisible = custom;
        }

        /// <summary>The QuickTime option only applies to Video + audio / Video only saved as MP4 or MOV.</summary>
        void UpdateQuickTimeState()
        {
            if (qtChk == null || containerBox == null || modeVideo == null) return;
            string c = ComboText(containerBox);
            qtChk.IsEnabled = (modeVideo.IsChecked == true || modeVideoOnly.IsChecked == true) && (c == "mp4" || c == "mov");
        }

        // =============================================================== logging
        void Log(string text, IBrush color = null)
        {
            if (!Dispatcher.UIThread.CheckAccess()) { Dispatcher.UIThread.Post(() => Log(text, color)); return; }
            outWin.Append(text, color ?? Ui.B(Ui.Text));
        }

        // =============================================================== windows
        void ShowTool(Window w)
        {
            if (!w.IsVisible) w.Show(this);
            if (w.WindowState == WindowState.Minimized) w.WindowState = WindowState.Normal;
            w.Activate();
        }

        /// <summary>Restore saved positions, or arrange the windows side by side on first run.</summary>
        void PlaceWindows()
        {
            bool? mainOk = Placement.Restore(this, settings.MainBounds, this);
            bool? linksVis = linksWin.LoadBounds(settings.LinksBounds, this);
            bool? outVis = outWin.LoadBounds(settings.OutputBounds, this);
            if (linksVis == null || outVis == null)
            {
                linksWin.Show(this); outWin.Show(this);
                // the sizes of the window frames are known once they're on screen
                Dispatcher.UIThread.Post(() => WindowLayouts.Apply(WindowLayout.SideBySide, this, linksWin, outWin), DispatcherPriority.Background);
                return;
            }
            if (linksVis == true) linksWin.Show(this);
            if (outVis == true) outWin.Show(this);
            Activate();
        }

        void SaveWindowPlacement(Settings s)
        {
            s.MainBounds = string.Join(",", Position.X, Position.Y, (int)Width, (int)Height, 1);
            s.LinksBounds = linksWin.SaveBounds();
            s.OutputBounds = outWin.SaveBounds();
        }

        /// <summary>First run: ask where downloads should be saved, then save the settings so this isn't asked again.</summary>
        async Task AskOutputFolder()
        {
            var dlg = new FirstRunDialog(T(outDirBox).Trim());
            await dlg.ShowDialog<bool?>(this);
            outDirBox.Text = dlg.Folder;
            Log(dlg.Chosen ? "Output folder set to " + dlg.Folder + ".\n" : "Output folder left at " + dlg.Folder + " (change it on the Paths tab).\n", MutedB);
            settings = ReadFromUi();
            settings.Save();
        }

        // =============================================================== actions
        void Preview()
        {
            var s = ReadFromUi();
            var exe = CommandBuilder.ResolveYtDlp(s) ?? "yt-dlp";
            var list = links.Links(s).ToList();
            if (list.Count == 0) list.Add(new LinkItem("<URL>"));
            var runs = DownloadJob.From(list, s);
            if (runs.Count > 1) Log($"Links with their own file name or folder run separately ({runs.Count} runs):\n", MutedB);
            foreach (var job in runs)
                Log("> " + CommandBuilder.Quote(exe) + " " + CommandBuilder.JoinArgs(CommandBuilder.BuildArgs(s, job.Urls, job.Named, job.Folder)) + "\n", Info);
            ShowTool(outWin);
        }

        static readonly HashSet<string> ChromiumBrowsers = new HashSet<string> { "chrome", "edge", "brave", "opera", "chromium", "vivaldi" };
        bool keychainHintShown, loadingUi;

        /// <summary>
        /// macOS: browser cookies need permissions the app can't download. Safari needs Full Disk Access (checked here,
        /// with a button that opens the right Settings page); Chromium browsers make macOS ask for the keychain once.
        /// Returns false when Safari cookies can't be read and the user chose to fix that first.
        /// </summary>
        async Task<bool> CheckCookieAccess(string browser, bool beforeDownload)
        {
            if (!Platform.IsMac) return true;
            if (browser == "safari")
            {
                var a = Platform.SafariCookiesAccess();
                if (a == Platform.Access.Ok) return true;
                if (a == Platform.Access.NotFound)
                {
                    Log("Safari has no saved cookies on this Mac (sign in to the site in Safari first).\n", Err);
                    return true;
                }
                Log("Safari cookies can't be read: this app needs Full Disk Access.\n", Err);
                bool open = await MessageDialog.Ask(this,
                    "To use Safari's cookies, macOS requires Full Disk Access for this app.\n\n" +
                    "1. Click Open Settings (Privacy & Security › Full Disk Access).\n" +
                    "2. Turn on \"yt-dlp GUI\". If it isn't listed, click + and choose it from Applications.\n" +
                    "3. Quit and reopen yt-dlp GUI.\n\n" +
                    (beforeDownload ? "Without it, downloads that need you to be signed in will fail." : "Or pick another browser for cookies."),
                    true, "Open Settings", beforeDownload ? "Download anyway" : "Not now");
                if (open) { Platform.OpenFullDiskAccessSettings(); return false; }
                return true;
            }
            if (ChromiumBrowsers.Contains(browser) && !keychainHintShown)
            {
                keychainHintShown = true;
                Log($"macOS may ask to let \"security\" use \"{(browser == "edge" ? "Microsoft Edge" : char.ToUpper(browser[0]) + browser.Substring(1))} Safe Storage\" " +
                    "in your keychain; yt-dlp needs it to decrypt the browser's cookies. Enter your Mac password and click Always Allow.\n", MutedB);
            }
            return true;
        }

        async Task<bool> ValidateSettings(Settings s)
        {
            if (s.CookiesBrowser != "(none)" && !await CheckCookieAccess(s.CookiesBrowser, true)) return false;
            var ff = s.FfmpegPath.Trim();
            if (ff.Length > 0 && !File.Exists(ff) && !Directory.Exists(ff)) { await Error("ffmpeg location does not exist:\n" + ff); return false; }
            var yt = s.YtDlpPath.Trim();
            if (yt.Length > 0 && !File.Exists(yt)) { await Error("yt-dlp program not found:\n" + yt); return false; }
            var outDir = s.OutputDir.Trim();
            if (outDir.Length > 0 && !Directory.Exists(outDir))
            {
                if (await MessageDialog.Ask(this, "Output folder does not exist:\n" + outDir + "\n\nCreate it?"))
                {
                    try { Directory.CreateDirectory(outDir); }
                    catch (Exception e) { await Error(e.Message); return false; }
                }
                else return false;
            }
            if (s.Mode == "audio" && CommandBuilder.ResolveFfmpeg(s) == null && Deps.FindOnPath(Platform.Exe("ffmpeg")) == null &&
                !await MessageDialog.Ask(this, "Audio extraction needs ffmpeg, which wasn't found.\nUse 'Check / update now' in the Paths tab to download it.\n\nRun anyway?", true))
                return false;
            return true;
        }

        async void RunDownload()
        {
            if (proc != null || checkCts != null) return;
            if (updating) { await MessageDialog.Show(this, "Dependencies are still being checked. Try again in a moment."); return; }
            var s = ReadFromUi();
            int waiting = links.WaitingForPreview(s);
            if (waiting > 0)
            {
                Log($"Waiting for {waiting} link preview{(waiting == 1 ? "" : "s")} to finish, so playlists get their folder. Try again in a moment.\n", MutedB);
                return;
            }
            var linkList = links.Links(s).ToList();
            if (linkList.Count == 0)
            {
                await MessageDialog.Show(this, "Enter at least one URL in the Links window.", warning: true);
                ShowTool(linksWin);
                return;
            }
            if (!await ValidateSettings(s)) return;
            var dup = linkList.Select(l => FileNames.Clean(l.Name)).Where(n => n.Length > 0)
                              .GroupBy(n => n, StringComparer.OrdinalIgnoreCase).FirstOrDefault(g => g.Count() > 1);
            if (dup != null)
            {
                await MessageDialog.Show(this, $"More than one link has the file name \"{dup.Key}\".\n\nGive each link its own name, or leave the name empty to use the video's title.", warning: true);
                ShowTool(linksWin);
                return;
            }
            s.Save();
            settings = s;
            if (s.PreCheck && !await RunPreCheck(s, linkList)) return;

            jobs = new Queue<DownloadJob>(DownloadJob.From(linkList, s));
            jobCount = jobs.Count;
            jobIndex = 0;
            firstFailure = 0;
            cancelled = false;
            StartNextJob(s);
        }

        // A download is one yt-dlp run per link that has its own file name or folder (yt-dlp takes one name template per run)
        Queue<DownloadJob> jobs = new Queue<DownloadJob>();
        int jobCount, jobIndex, firstFailure;
        bool cancelled;
        Settings runSettings;
        bool stripAfterRun;
        string failedTool = "yt-dlp";

        void StartNextJob(Settings s)
        {
            var job = jobs.Dequeue();
            jobIndex++;
            tracker.JobPrefix = jobCount > 1 ? $"Download {jobIndex} of {jobCount}  ·  " : "";
            if (jobCount > 1) Log($"\n── Download {jobIndex} of {jobCount}" + (job.Name != null ? $": saving as \"{job.Name}\"" : "") + "\n", Info);
            else if (job.Name != null) Log($"\nSaving as \"{job.Name}\"\n", Info);
            StartProcess(s, CommandBuilder.BuildArgs(s, job.Urls, job.Named, job.Folder));
        }

        /// <summary>Returns true to go ahead with the download.</summary>
        async Task<bool> RunPreCheck(Settings s, List<LinkItem> urls)
        {
            var exe = CommandBuilder.ResolveYtDlp(s);
            if (exe == null) return true;   // StartProcess reports the missing yt-dlp
            checkCts = new CancellationTokenSource();
            isRunning = true;
            UpdateDownloadButtons();
            depBtn.IsEnabled = reinstallBtn.IsEnabled = false;
            cancelBtn.IsEnabled = true;
            stepLabel.Text = "Checking length, file size and free space";
            detailLabel.Text = " ";
            SetBar(-1);
            Log("\nChecking length, size and free space before downloading…\n", Info);
            PreCheck.Result r;
            try
            {
                r = await PreCheck.Run(exe, s, urls, msg => Dispatcher.UIThread.Post(() => detailLabel.Text = msg), checkCts.Token);
            }
            catch (OperationCanceledException) { Log("Check cancelled.\n", Err); return EndCheck(false, "Cancelled"); }
            catch (Exception e) { Log("Couldn't check the video first (" + e.Message + "); downloading anyway.\n", Err); return EndCheck(true, ""); }

            if (!string.IsNullOrEmpty(r.Summary)) Log(r.Summary + "\n", Info);
            foreach (var n in r.Notes) Log("• " + n + "\n", MutedB);
            foreach (var p in r.Problems) Log("⚠ " + p + "\n", Err);
            if (r.Problems.Count == 0) return EndCheck(true, "");

            var msg = "Problems found with these options:\n\n" + string.Join("\n\n", r.Problems.Select(p => "• " + p)) +
                      (string.IsNullOrEmpty(r.Summary) ? "" : "\n\n" + r.Summary) + "\n\nDownload anyway?";
            bool go = await MessageDialog.AskNoDefault(this, msg);
            if (!go) Log("Download not started. Change the options (or free up space) and try again.\n", Err);
            return EndCheck(go, go ? "" : "Not started");
        }

        bool EndCheck(bool go, string step)
        {
            checkCts?.Dispose();
            checkCts = null;
            SetRunning(false);
            if (!go) { stepLabel.Text = step; detailLabel.Text = " "; SetBar(0); }
            return go;
        }

        async void ListFormats()
        {
            var urls = links.Urls.ToList();
            if (urls.Count == 0) { await MessageDialog.Show(this, "Enter a URL first."); return; }
            var s = ReadFromUi();
            var args = new List<string> { "-F", "--no-playlist" };
            if (s.CookiesBrowser != "(none)") args.AddRange(new[] { "--cookies-from-browser", s.CookiesBrowser });
            args.Add("--"); args.Add(urls[0]);
            ShowTool(outWin);
            StartProcess(s, args);
        }

        void StartProcess(Settings s, List<string> args)
        {
            if (proc != null || updating) return;
            var exe = CommandBuilder.ResolveYtDlp(s);
            if (exe == null)
            {
                _ = Error("yt-dlp was not found. Click 'Check / update now' in the Paths tab to download it, or set its path.");
                return;
            }
            string argLine = CommandBuilder.JoinArgs(args);
            Log("\n> " + CommandBuilder.Quote(exe) + " " + argLine + "\n", Info);
            if (args.Contains("--print-to-file"))
                try { Directory.CreateDirectory(Path.GetDirectoryName(VideoOnly.ListPath)); File.Delete(VideoOnly.ListPath); } catch (Exception) { }

            var p = new Process { StartInfo = ProcessHelper.StartInfo(exe, args, s.OutputDir) };
            p.OutputDataReceived += (o, e) => { if (e.Data != null) OnLine(e.Data); };
            p.ErrorDataReceived += (o, e) => { if (e.Data != null) OnLine(e.Data); };
            try { p.Start(); }
            catch (Exception e) { Log("Failed to start: " + e.Message + "\n", Err); return; }
            proc = p;
            runSettings = s;
            stripAfterRun = args.Contains("--print-to-file");
            tracker.Reset();
            bool reencode = s.Mode == "video" && VideoAudio.EncoderArgs(s) != null;
            tracker.MergeAudioKbps = reencode ? VideoAudio.OutputKbps(s) : null;
            tracker.MergeNote = reencode ? VideoAudio.Describe(s) : null;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(RunLogPath));
                runLog = new StreamWriter(RunLogPath, false, new UTF8Encoding(false)) { AutoFlush = true };
                runLog.WriteLine("> " + CommandBuilder.Quote(exe) + " " + argLine);
            }
            catch (Exception) { runLog = null; }
            ShowProgress();
            tickTimer.Start();
            p.BeginOutputReadLine();
            p.BeginErrorReadLine();
            SetRunning(true);
            status.Text = "Running…";

            Task.Run(() =>
            {
                p.WaitForExit();          // also waits for redirected output to drain
                int code = p.ExitCode;
                Dispatcher.UIThread.Post(() => OnFinished(code));
            });
        }

        void OnLine(string raw)
        {
            string line = Ansi.Replace(raw, "");
            Dispatcher.UIThread.Post(() =>
            {
                try { runLog?.WriteLine(line); } catch (Exception) { }
                bool consumed = tracker.Feed(line, msg => Log(msg + "\n"));
                if (!consumed)
                {
                    bool bad = line.StartsWith("ERROR") || line.StartsWith("WARNING");
                    if (line.StartsWith("ERROR") && !outWin.IsVisible) ShowTool(outWin);
                    Log(line + "\n", bad ? Err : null);
                }
                ShowProgress();
            });
        }

        void ShowProgress()
        {
            stepLabel.Text = string.IsNullOrEmpty(tracker.Step) ? "Working…" : tracker.Step;
            detailLabel.Text = string.IsNullOrEmpty(tracker.Detail) ? " " : tracker.Detail;
            status.Text = tracker.Step;
            SetBar(tracker.Percent);
        }

        void SetBar(double pct)
        {
            progress.IsIndeterminate = pct < 0;
            if (pct >= 0) progress.Value = Math.Max(0, Math.Min(100, pct));
        }

        void OnFinished(int code)
        {
            proc?.Dispose();
            proc = null;
            tickTimer.Stop();
            SetRunning(false);
            var summary = tracker.Summary();
            if (summary != null) Log(summary + "\n", MutedB);
            try { if (summary != null) runLog?.WriteLine("# " + summary); runLog?.Dispose(); } catch (Exception) { }
            runLog = null;
            if (code == 0 && stripAfterRun)
            {
                stripAfterRun = false;
                var files = VideoOnly.FinishedFiles();
                if (files.Count > 0) { StripAudio(files, runSettings); return; }
            }
            CompleteRun(code);
        }

        void CompleteRun(int code, string tool = "yt-dlp")
        {
            if (code != 0 && firstFailure == 0) { firstFailure = code; failedTool = tool; }
            if (!cancelled && jobs.Count > 0) { StartNextJob(runSettings); return; }   // next link with its own name or folder
            if (jobCount > 1 && firstFailure != 0 && code == 0) { code = firstFailure; tool = failedTool; }
            jobs.Clear();
            jobCount = jobIndex = 0;
            firstFailure = 0;
            tracker.JobPrefix = "";
            if (code == 0)
            {
                SetBar(100);
                stepLabel.Text = "Finished";
                detailLabel.Text = " ";
                status.Text = "Finished successfully";
                Log("✔ Done\n", Info);
            }
            else
            {
                SetBar(0);
                stepLabel.Text = "Stopped";
                detailLabel.Text = $"{tool} exited with code {code}";
                status.Text = $"{tool} exited with code {code}";
                Log($"✖ Exited with code {code}\n", Err);
            }
        }

        /// <summary>
        /// Video only: the site had no video-only stream, so the downloaded file has sound built in.
        /// Copy it without the audio track (no re-encoding) and replace the original.
        /// </summary>
        async void StripAudio(List<(string Path, string Acodec)> finished, Settings s)
        {
            SetRunning(true);
            stepLabel.Text = "Checking for audio tracks";
            detailLabel.Text = " ";
            SetBar(-1);
            var skipped = finished.Where(x => tracker.AlreadyDownloaded.Contains(x.Path)).ToList();
            foreach (var x in skipped) Log($"[VideoOnly] \"{x.Path}\" already existed, so it wasn't downloaded or changed.\n", MutedB);
            var candidates = finished.Except(skipped).ToList();
            var files = await Task.Run(() => candidates.Where(x => VideoOnly.HasAudio(s, x.Path, x.Acodec)).Select(x => x.Path).ToList());
            int code = 0;
            for (int i = 0; i < files.Count && code == 0; i++)
            {
                string f = files[i], tmp = VideoOnly.TempPath(f);
                stepLabel.Text = "Removing audio track" + (files.Count > 1 ? $"  ·  file {i + 1} of {files.Count}" : "");
                detailLabel.Text = Path.GetFileName(f);
                SetBar(-1);
                Log($"[VideoOnly] \"{f}\" has an audio track (the site offered no video-only stream); removing it\n", MutedB);

                var p = new Process { StartInfo = ProcessHelper.StartInfo(VideoOnly.FfmpegExe(s), VideoOnly.StripArgs(f, tmp), s.OutputDir) };
                var err = new StringBuilder();
                p.ErrorDataReceived += (o, e) => { if (e.Data != null) lock (err) err.AppendLine(e.Data); };
                try { p.Start(); }
                catch (Exception ex) { Log("Couldn't start ffmpeg: " + ex.Message + "\n", Err); code = -1; break; }
                proc = p;
                p.BeginErrorReadLine();
                p.BeginOutputReadLine();
                await Task.Run(() => p.WaitForExit());
                code = p.ExitCode;
                proc = null;
                p.Dispose();

                if (code == 0 && File.Exists(tmp) && new FileInfo(tmp).Length > 0)
                {
                    try { File.Move(tmp, f, overwrite: true); }
                    catch (Exception ex) { Log("Couldn't replace the file: " + ex.Message + "\n", Err); code = -1; }
                }
                else
                {
                    try { if (File.Exists(tmp)) File.Delete(tmp); } catch (Exception) { }
                    string msg = err.ToString().Trim();
                    Log("Removing the audio failed" + (msg.Length > 0 ? ": " + msg : "") + ". The file still has its audio.\n", Err);
                    if (code == 0) code = -1;
                }
            }
            SetRunning(false);
            CompleteRun(code, "ffmpeg");
        }

        void SetRunning(bool running)
        {
            isRunning = running;
            cancelBtn.IsEnabled = running;
            depBtn.IsEnabled = reinstallBtn.IsEnabled = !running && !updating;
            UpdateDownloadButtons();
        }

        /// <summary>
        /// Download is available when nothing is running and every link's kind is known. For links from sites other
        /// than YouTube that comes from the preview (it decides whether the files get a playlist folder), so the
        /// buttons wait until those previews have finished; a failed preview counts as finished.
        /// </summary>
        void UpdateDownloadButtons()
        {
            if (runBtn == null) return;
            int waiting = links.WaitingForPreview(new Settings { Playlist = On(playlistChk) });
            bool can = !isRunning && !updating && waiting == 0;
            runBtn.IsEnabled = can;
            linksWin?.SetDownloadState(can, isRunning ? 0 : waiting);
            if (!isRunning && !updating)
            {
                if (waiting > 0) status.Text = $"Waiting for {waiting} link preview{(waiting == 1 ? "" : "s")} to finish before downloading…";
                else if (status.Text?.StartsWith("Waiting for") == true) status.Text = "Ready";
            }
        }

        void CancelRun()
        {
            if (checkCts != null) { checkCts.Cancel(); return; }
            if (proc == null) return;
            cancelled = true;
            if (jobs.Count > 0) Log($"Cancelling (and skipping the {jobs.Count} remaining download{(jobs.Count == 1 ? "" : "s")})…\n", Err);
            else Log("Cancelling…\n", Err);
            ProcessHelper.KillTree(proc);
        }

        // =============================================================== dependencies
        void RefreshDepStatus() => depStatus.Text = Deps.StatusSummary() + "\nFolder: " + Deps.BinDir;

        /// <summary>
        /// Normal check: update yt-dlp, fetch ffmpeg/Deno if missing (per the auto-download settings).
        /// Reinstall (force): download again exactly the tools picked in the Reinstall window.
        /// </summary>
        async void StartDepCheck(bool startup, bool force, bool pickYtDlp = true, bool? pickFfmpeg = null, bool? pickDeno = null)
        {
            if (updating || proc != null) return;
            var s = ReadFromUi();
            bool doYtDlp = pickYtDlp;
            bool needFf = pickFfmpeg ?? (s.AutoFfmpeg && s.FfmpegPath.Trim().Length == 0);
            if (needFf && !force && !File.Exists(Deps.FfmpegPath) && Deps.FindOnPath(Platform.Exe("ffmpeg")) != null) needFf = false;
            bool needDeno = pickDeno ?? s.AutoDeno;
            if (needDeno && !force && !File.Exists(Deps.DenoPath) && Deps.FindOnPath(Platform.Exe("deno")) != null) needDeno = false;
            if (!doYtDlp && !needFf && !needDeno) return;

            updating = true;
            SetRunning(false);
            SetBar(-1);
            stepLabel.Text = "Checking dependencies";
            detailLabel.Text = " ";
            Log((startup ? "Startup check: " : force ? "Reinstalling: " + string.Join(", ",
                    new[] { doYtDlp ? "yt-dlp" : null, needFf ? "ffmpeg" : null, needDeno ? "Deno" : null }.Where(x => x != null)) + "…\n" : "") +
                (force ? "" : "checking dependencies…\n"), Info);
            depCts = new CancellationTokenSource();

            List<string> errors;
            try
            {
                errors = await Task.Run(() => Deps.RunChecks(
                    // wait for each message to be shown, so they stay in order with the final "ready" line
                    msg => Dispatcher.UIThread.Invoke(() => { Log(msg + "\n", msg.StartsWith("⚠") ? Err : Info); status.Text = msg; }),
                    (label, done, total) => Dispatcher.UIThread.Post(() =>
                    {
                        stepLabel.Text = "Updating dependencies: downloading " + label;
                        if (total > 0)
                        {
                            SetBar(done * 100.0 / total);
                            detailLabel.Text = status.Text = $"{ProgressTracker.Bytes(done)} of {ProgressTracker.Bytes(total)}";
                        }
                        else detailLabel.Text = status.Text = ProgressTracker.Bytes(done);
                    }),
                    needFf, needDeno, force, depCts.Token, doYtDlp));
            }
            catch (Exception e) { errors = new List<string> { e.Message }; }

            updating = false;
            SetRunning(false);
            RefreshDepStatus();
            stepLabel.Text = errors.Count > 0 ? "Dependency check had problems" : "Ready";
            detailLabel.Text = " ";
            if (errors.Count > 0)
            {
                SetBar(0);
                status.Text = "Dependency check finished with problems (see Output)";
                bool have = CommandBuilder.ResolveYtDlp(ReadFromUi()) != null;
                await MessageDialog.Show(this,
                    "Some dependencies could not be updated:\n\n" + string.Join("\n", errors) +
                    (have ? "\n\nThe existing yt-dlp will still be used."
                          : "\n\nyt-dlp is not available yet. Check your internet connection and use 'Check / update now' in the Paths tab."),
                    warning: true);
            }
            else
            {
                SetBar(100);
                status.Text = "Dependencies are up to date. Ready.";
                Log("✔ Dependencies ready\n", Info);
            }
            UpdateDownloadButtons();
        }

        async void CheckTools()
        {
            var s = ReadFromUi();
            var text = await Task.Run(() =>
            {
                var sb = new StringBuilder();
                var yt = CommandBuilder.ResolveYtDlp(s);
                sb.AppendLine(yt == null ? "yt-dlp: NOT FOUND" : $"yt-dlp: {Deps.ToolVersion(yt, "--version") ?? "error running it"}\n   {yt}");
                sb.AppendLine();
                var ff = CommandBuilder.ResolveFfmpeg(s);
                string ffExe = ff == null ? Deps.FindOnPath(Platform.Exe("ffmpeg")) : Directory.Exists(ff) ? Path.Combine(ff, Platform.Exe("ffmpeg")) : ff;
                sb.AppendLine(ffExe == null || !File.Exists(ffExe) ? "ffmpeg: NOT FOUND" : $"ffmpeg: {Deps.ToolVersion(ffExe, "-version") ?? "error running it"}\n   {ffExe}");
                sb.AppendLine();
                var deno = File.Exists(Deps.DenoPath) ? Deps.DenoPath : Deps.FindOnPath(Platform.Exe("deno"));
                sb.AppendLine(deno == null ? "Deno: NOT FOUND" : $"Deno: {Deps.ToolVersion(deno, "--version") ?? "error running it"}\n   {deno}");
                return sb.ToString().TrimEnd();
            });
            await MessageDialog.Show(this, text);
        }

        // =============================================================== misc
        async void OpenFolder(string path)
        {
            if (string.IsNullOrWhiteSpace(path) || !Directory.Exists(path)) { await MessageDialog.Show(this, "Folder does not exist yet."); return; }
            Platform.OpenFolder(path);
        }

        Task<string> Error(string msg) => MessageDialog.Show(this, msg, warning: true);

        bool closeConfirmed;

        async void OnClosing(object sender, WindowClosingEventArgs e)
        {
            if (proc != null && !closeConfirmed)
            {
                e.Cancel = true;
                if (!await MessageDialog.Ask(this, "A download is running. Stop it and quit?", true)) return;
                closeConfirmed = true;
                CancelRun();
                Close();
                return;
            }
            SaveOnExit();
        }

        bool saved;
        /// <summary>Save settings and window positions (also called when the app is quit from the macOS menu).</summary>
        public void SaveOnExit()
        {
            if (saved) return;
            saved = true;
            depCts?.Cancel();
            checkCts?.Cancel();
            links.CancelAll();
            if (proc != null) ProcessHelper.KillTree(proc);
            var final = ReadFromUi();
            SaveWindowPlacement(final);
            final.Save();
            linksWin.AppClosing = true;
            outWin.AppClosing = true;
        }
    }
}
