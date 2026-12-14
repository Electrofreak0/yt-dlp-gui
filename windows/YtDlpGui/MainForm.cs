using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace YtDlpGui
{
    public class MainForm : Form
    {
        const string AppTitle = "yt-dlp GUI";
        static readonly Regex Ansi = new Regex(@"\x1b\[[0-9;]*[A-Za-z]", RegexOptions.Compiled);

        static readonly string[] Qualities = { "best", "2160", "1440", "1080", "720", "480", "360", "worst" };
        static readonly string[] Containers = { "(default)", "mp4", "mkv", "webm", "mov" };
        static readonly string[] AudioFormats = { "mp3", "m4a", "opus", "aac", "flac", "wav", "vorbis", "best" };
        static readonly string[] AudioModes = { "VBR (variable bitrate)", "CBR (constant bitrate)" };
        static readonly string[] VbrLevels =
        {
            "0 (best)", "1", "2 (high)", "3", "4", "5 (medium)", "6", "7", "8", "9 (low)", "10 (worst)",
        };
        static readonly string[] CbrRates = { "320K", "256K", "224K", "192K", "160K", "128K", "112K", "96K", "64K", "48K", "32K" };
        static readonly string[] Browsers = { "(none)", "chrome", "firefox", "edge", "brave", "opera", "chromium", "vivaldi" };
        static readonly string[] Templates =
        {
            "%(title)s [%(id)s].%(ext)s", "%(title)s.%(ext)s", "%(uploader)s - %(title)s.%(ext)s",
            "%(playlist_title)s/%(playlist_index)03d - %(title)s.%(ext)s", "%(upload_date)s - %(title)s.%(ext)s",
        };

        Settings settings;
        Process proc;
        bool updating;
        CancellationTokenSource checkCts;   // non-null while the pre-download check runs
        CancellationTokenSource depCts;
        readonly ProgressTracker tracker = new ProgressTracker();
        readonly ToolTip tips = Theme.CreateToolTip();

        // links + output live in their own windows
        LinkList links;
        LinksWindow linksWin;
        OutputWindow outWin;
        void Tip(Control c, string text) => tips.SetToolTip(c, text);
        StreamWriter runLog;
        System.Windows.Forms.Timer tickTimer;
        Label stepLabel, detailLabel;
        public static string RunLogPath => Path.Combine(Deps.DataDir, "logs", "last-run.log");

        // controls
        TextBox ffmpegBox, ytdlpBox, outDirBox, archiveBox, playlistItemsBox, subLangsBox, rateBox, extraBox, customFmtBox;
        ComboBox templateBox, qualityBox, containerBox, audioFmtBox, audioModeBox, audioQBox, cookiesBox;
        Label audioHint;
        // audio track of Video + audio
        DarkGroupBox vAudioGroup;
        ComboBox vaSourceBox, vaCodecBox, vaModeBox, vaQBox;
        TextBox vaLangBox;
        Label vaHint;
        readonly List<string> vaCodecKeys = new List<string>();
        static readonly string[] VaSources = { "Best quality", "Prefer AAC (m4a)", "Prefer Opus" };
        static readonly string[] VaSourceKeys = { "best", "m4a", "opus" };
        RadioButton modeVideo, modeVideoOnly, modeAudio, modeCustom;
        CheckBox playlistChk, playlistFolderChk, writeSubsChk, autoSubsChk, embedSubsChk, thumbChk, metaChk, chaptersChk,
                 restrictChk, noOverwriteChk, preCheckChk, autoUpdateChk, autoFfmpegChk, autoDenoChk;
        GroupBox videoGroup, audioGroup, customGroup;
        Button runBtn, cancelBtn, depBtn, reinstallBtn;
        FlatProgressBar progress;
        RichTextBox log;
        ToolStripStatusLabel status;
        Label depStatus;

        public MainForm()
        {
            settings = Settings.Load();
            Text = AppTitle;
            Font = Theme.UiFont;
            StartPosition = FormStartPosition.CenterScreen;
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch (Exception) { }

            SuspendLayout();
            BuildUi();
            AutoScaleDimensions = new SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;
            ClientSize = new Size(980, 720);
            MinimumSize = new Size(860, 640);
            ResumeLayout(false);
            PerformLayout();
            // never open taller/wider than the screen's usable area
            var wa = Screen.FromPoint(Cursor.Position).WorkingArea;
            if (Height > wa.Height) Height = wa.Height;
            if (Width > wa.Width) Width = wa.Width;

            LoadIntoUi(settings);
            AddTooltips();
            Theme.Apply(this);
            Theme.ShareTipsWithHosts(tips, this);
            UpdateModeState();
            RefreshDepStatus();
            linksWin = new LinksWindow(links, tips, () => RunDownload());
            links.PreviewStateChanged += (o, e) => UpdateDownloadButtons();
            links.RowsChanged += (o, e) => UpdateDownloadButtons();
            playlistChk.CheckedChanged += (o, e) => UpdateDownloadButtons();
            outWin = new OutputWindow(log, tips);
            Shown += (s, e) =>
            {
                PlaceWindows();
                if (Settings.IsFirstRun) AskOutputFolder();
                if (settings.AutoUpdate) StartDepCheck(startup: true, force: false);
            };
            FormClosing += OnFormClosing;
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            Theme.DarkTitleBar(this);
        }

        // =============================================================== UI construction
        void BuildUi()
        {
            var statusStrip = new StatusStrip { SizingGrip = false };
            status = new ToolStripStatusLabel("Ready") { Spring = true, TextAlign = ContentAlignment.MiddleLeft };
            statusStrip.Items.Add(status);

            var root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4, Padding = new Padding(18, 6, 18, 6) };
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            // Header
            var header = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, AutoSize = true, Margin = new Padding(3, 4, 3, 10) };
            header.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            header.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            var winButtons = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Anchor = AnchorStyles.Right, Margin = new Padding(0) };
            var layoutBtn = new ModernButton { Text = "Layout  ▾", AutoSize = true, Margin = new Padding(0, 0, 8, 0) };
            var layoutMenu = WindowLayouts.CreateMenu(l => WindowLayouts.Apply(l, this, linksWin, outWin));
            // opens below the button, right-aligned with it
            layoutBtn.Click += (s, e) => layoutMenu.Show(layoutBtn, new Point(layoutBtn.Width, layoutBtn.Height + Theme.S(4)), ToolStripDropDownDirection.BelowLeft);
            Tip(layoutBtn, "Arrange the main, Links and Output windows in a ready-made layout.");
            winButtons.Controls.Add(layoutBtn);
            var linksBtn = new ModernButton { Text = "Links", AutoSize = true, Margin = new Padding(0, 0, 8, 0) };
            var outputBtn = new ModernButton { Text = "Output", AutoSize = true, Margin = new Padding(0) };
            linksBtn.Click += (s, e) => ShowTool(linksWin);
            outputBtn.Click += (s, e) => ShowTool(outWin);
            Tip(linksBtn, "Show the Links window, where you paste links and see their previews.");
            Tip(outputBtn, "Show the Output window with messages from yt-dlp and this app.");
            winButtons.Controls.Add(linksBtn);
            winButtons.Controls.Add(outputBtn);
            header.Controls.Add(winButtons, 2, 0);
            var title = new Label { Text = "yt-dlp GUI", AutoSize = true, Tag = Theme.TitleTag, Margin = new Padding(0) };
            var subtitle = new Label { Text = "Download video and audio from YouTube and 1,000+ sites", AutoSize = true, Tag = Theme.HintTag,
                                       Anchor = AnchorStyles.Left | AnchorStyles.Bottom, Margin = new Padding(12, 0, 0, 5) };
            header.Controls.Add(title, 0, 0);
            header.Controls.Add(subtitle, 1, 0);
            root.Controls.Add(header, 0, 0);

            // Links (shown in the Links window)
            links = new LinkList
            {
                Tips = tips,
                Context = () => { var st = ReadFromUi(); return (st, CommandBuilder.ResolveYtDlp(st)); },
            };


            // Tabs
            var tabs = new DarkTabControl { Dock = DockStyle.Fill };
            tabs.TabPages.Add(BuildPathsTab());
            tabs.TabPages.Add(BuildFormatTab());
            tabs.TabPages.Add(BuildSubsTab());
            tabs.TabPages.Add(BuildAdvancedTab());
            root.Controls.Add(tabs, 0, 1);

            // Button bar
            var bar = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 7, AutoSize = true, Margin = new Padding(0, 6, 0, 6) };
            for (int i = 0; i < 7; i++) bar.ColumnStyles.Add(new ColumnStyle(i == 4 ? SizeType.Percent : SizeType.AutoSize, 100));
            runBtn = new ModernButton { Text = "▶  Download", AutoSize = true, Padding = new Padding(10, 2, 10, 2), Tag = Theme.PrimaryTag };
            runBtn.Click += (s, e) => RunDownload();
            cancelBtn = new ModernButton { Text = "■  Cancel", AutoSize = true, Enabled = false };
            cancelBtn.Click += (s, e) => CancelRun();
            var previewBtn = new ModernButton { Text = "Preview command", AutoSize = true };
            Tip(previewBtn, "Show the exact yt-dlp command these settings will run, without starting it.");
            previewBtn.Click += (s, e) => Preview();
            var saveBtn = new ModernButton { Text = "Save settings", AutoSize = true };
            Tip(saveBtn, "Save the current settings now. They are also saved when you download or close the app.");
            saveBtn.Click += (s, e) => { ReadFromUi().Save(); status.Text = "Settings saved to " + Settings.FilePath; };
            var openBtn = new ModernButton { Text = "Open folder", AutoSize = true };
            Tip(openBtn, "Open the output folder in File Explorer.");
            openBtn.Click += (s, e) => OpenFolder(outDirBox.Text.Trim());
            progress = new FlatProgressBar { Dock = DockStyle.Fill, Maximum = 1000, Margin = new Padding(8, 6, 8, 6) };
            bar.Controls.Add(runBtn, 0, 0);
            bar.Controls.Add(cancelBtn, 1, 0);
            bar.Controls.Add(previewBtn, 2, 0);
            bar.Controls.Add(new Label { Width = 4 }, 3, 0);
            bar.Controls.Add(progress, 4, 0);
            bar.Controls.Add(saveBtn, 5, 0);
            bar.Controls.Add(openBtn, 6, 0);
            root.Controls.Add(bar, 0, 2);

            // Current step + details
            var stepPanel = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, AutoSize = true, Margin = new Padding(3, 0, 3, 4) };
            stepLabel = new Label { AutoSize = true, Text = "Idle", Tag = Theme.AccentTag, Font = new Font(SystemFonts.MessageBoxFont.FontFamily, 10F, FontStyle.Bold) };
            detailLabel = new Label { AutoSize = true, Text = " ", Tag = Theme.HintTag, Margin = new Padding(3, 2, 3, 0) };
            stepPanel.Controls.Add(stepLabel, 0, 0);
            stepPanel.Controls.Add(detailLabel, 0, 1);
            root.Controls.Add(stepPanel, 0, 3);

            // Log
            log = new RichTextBox
            {
                Dock = DockStyle.Fill, ReadOnly = true, BackColor = Theme.LogBg,
                ForeColor = Theme.Text, Font = new Font("Consolas", 9.5F), BorderStyle = BorderStyle.None,
                WordWrap = true, DetectUrls = false,
            };

            tickTimer = new System.Windows.Forms.Timer { Interval = 250 };
            tickTimer.Tick += (s, e) => { if (proc != null && tracker.InPostProcessing) { tracker.Tick(); ShowProgress(); } };

            Controls.Add(root);
            Controls.Add(statusStrip);
            AcceptButton = null;
        }

        static TableLayoutPanel Grid(int cols)
        {
            var t = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = cols, AutoSize = true, Padding = new Padding(6), AutoScroll = true };
            return t;
        }

        static Label L(string text) => new Label { Text = text, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(3, 7, 3, 3) };
        static Label Hint(string text) => new Label { Text = text, AutoSize = true, Tag = Theme.HintTag, Margin = new Padding(3, 0, 3, 6) };
        static ComboBox Combo(string[] items, bool editable = false, int width = 120) => new DarkComboBox
        {
            DropDownStyle = editable ? ComboBoxStyle.DropDown : ComboBoxStyle.DropDownList, Width = width, Anchor = AnchorStyles.Left,
        }.With(c => c.Items.AddRange(items));

        TextBox PathRow(TableLayoutPanel t, string label, string hint, Func<string, string> browse)
        {
            int row = t.RowCount++;
            var box = new TextBox { Dock = DockStyle.Fill, Margin = new Padding(3, 6, 3, 6) };
            var btn = new ModernButton { Text = "Browse…", AutoSize = true, Margin = new Padding(3, 6, 3, 6) };
            Tip(btn, "Browse for the " + label.TrimEnd(':').ToLowerInvariant() + ".");
            btn.Click += (s, e) => { var r = browse(box.Text); if (r != null) box.Text = r; };
            t.Controls.Add(L(label), 0, row);
            t.Controls.Add(box, 1, row);
            t.Controls.Add(btn, 2, row);
            if (hint != null) Placeholder(box, hint);   // hint shown inside the empty field instead of on its own line
            return box;
        }

        [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
        static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, string lParam);

        /// <summary>Grey placeholder text shown while the box is empty (Windows cue banner).</summary>
        static void Placeholder(TextBox box, string text)
        {
            void Set() { try { SendMessage(box.Handle, 0x1501 /* EM_SETCUEBANNER */, (IntPtr)1, text); } catch (Exception) { } }
            if (box.IsHandleCreated) Set(); else box.HandleCreated += (s, e) => Set();
        }

        static string PickFile(string current, string filter = "Programs (*.exe)|*.exe|All files (*.*)|*.*")
        {
            using var d = new OpenFileDialog { Filter = filter, CheckFileExists = true };
            try { if (File.Exists(current)) d.InitialDirectory = Path.GetDirectoryName(current); else if (Directory.Exists(current)) d.InitialDirectory = current; } catch (Exception) { }
            return d.ShowDialog() == DialogResult.OK ? d.FileName : null;
        }

        internal static string PickFolder(string current)
        {
            using var d = new FolderBrowserDialog { ShowNewFolderButton = true };
            if (Directory.Exists(current)) d.SelectedPath = current;
            return d.ShowDialog() == DialogResult.OK ? d.SelectedPath : null;
        }

        TabPage BuildPathsTab()
        {
            var page = new TabPage("Paths");
            var t = Grid(3);
            t.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            t.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            t.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

            ffmpegBox = PathRow(t, "ffmpeg location:", "ffmpeg.exe or its folder. Leave blank to use the auto-downloaded copy (or PATH).",
                cur => PickFile(cur));
            ytdlpBox = PathRow(t, "yt-dlp executable:", "Leave blank to use the auto-updated copy (recommended).", cur => PickFile(cur));
            outDirBox = PathRow(t, "Output folder:", null, PickFolder);

            int r = t.RowCount++;
            templateBox = Combo(Templates, editable: true);
            templateBox.Dock = DockStyle.Top;
            // fixed-height holder: table rows size from the combo's text height, which is shorter than the drawn box
            var tplHolder = new Panel { Dock = DockStyle.Fill, Height = Theme.S(34), Margin = new Padding(3, 3, 3, 0) };
            tplHolder.Controls.Add(templateBox);
            t.Controls.Add(L("Filename template:"), 0, r);
            t.Controls.Add(tplHolder, 1, r);
            t.SetColumnSpan(tplHolder, 2);
            r = t.RowCount++;
            t.Controls.Add(Hint("Uses yt-dlp output template fields, e.g. %(title)s, %(id)s, %(ext)s."), 1, r);

            // Managed dependencies
            var deps = new DarkGroupBox { Text = "Managed dependencies", Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Top, AutoSize = true, Padding = new Padding(6) };
            var dg = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 2, AutoSize = true };
            dg.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            dg.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            var left = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, AutoSize = true, Dock = DockStyle.Fill, WrapContents = false };
            autoUpdateChk = new DarkCheckBox { Text = "On launch, update yt-dlp to the latest stable release", AutoSize = true };
            autoFfmpegChk = new DarkCheckBox { Text = "Download ffmpeg automatically if missing", AutoSize = true };
            autoDenoChk = new DarkCheckBox { Text = "Download Deno (JavaScript runtime needed for YouTube) if missing", AutoSize = true };
            depStatus = new Label { AutoSize = true, Tag = Theme.HintTag, Margin = new Padding(3, 8, 3, 0) };
            left.Controls.AddRange(new Control[] { autoUpdateChk, autoFfmpegChk, autoDenoChk });
            var right = new TableLayoutPanel { ColumnCount = 2, RowCount = 2, AutoSize = true, Anchor = AnchorStyles.Top | AnchorStyles.Right };
            right.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            right.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            depBtn = new ModernButton { Text = "Check / update now", AutoSize = true, Width = 150 };
            depBtn.Click += (s, e) => StartDepCheck(false, false);
            reinstallBtn = new ModernButton { Text = "Reinstall all", AutoSize = true, Width = 150 };
            reinstallBtn.Click += (s, e) =>
            {
                if (updating || proc != null) return;
                using var dlg = new ReinstallDialog(ReadFromUi());
                if (dlg.ShowDialog(this) == DialogResult.OK) StartDepCheck(false, true, dlg.YtDlp, dlg.Ffmpeg, dlg.Deno);
            };
            var depFolderBtn = new ModernButton { Text = "Open folder", AutoSize = true, Width = 150 };
            Tip(depFolderBtn, "Open the folder where this app keeps yt-dlp, ffmpeg and Deno.");
            depFolderBtn.Click += (s, e) => { Directory.CreateDirectory(Deps.BinDir); OpenFolder(Deps.BinDir); };
            var checkBtn = new ModernButton { Text = "Show versions", AutoSize = true, Width = 150 };
            Tip(checkBtn, "Show the installed versions of yt-dlp, ffmpeg and Deno, and where they are.");
            checkBtn.Click += (s, e) => CheckTools();
            foreach (var b in new[] { depBtn, reinstallBtn, depFolderBtn, checkBtn }) { b.Dock = DockStyle.Fill; b.Margin = new Padding(3); }
            right.Controls.Add(depBtn, 0, 0); right.Controls.Add(reinstallBtn, 1, 0);
            right.Controls.Add(checkBtn, 0, 1); right.Controls.Add(depFolderBtn, 1, 1);
            dg.Controls.Add(left, 0, 0);
            dg.Controls.Add(right, 1, 0);
            dg.Controls.Add(depStatus, 0, 1);
            dg.SetColumnSpan(depStatus, 2);
            deps.Controls.Add(dg);
            r = t.RowCount++;
            t.Controls.Add(deps, 0, r);
            t.SetColumnSpan(deps, 3);

            page.Controls.Add(t);
            return page;
        }

        TabPage BuildFormatTab()
        {
            var page = new TabPage("Format");
            var outer = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true, Padding = new Padding(6) };

            var modes = new FlowLayoutPanel { AutoSize = true, Margin = new Padding(3, 3, 3, 6) };
            modeVideo = new DarkRadioButton { Text = "Video + audio", AutoSize = true };
            modeVideoOnly = new DarkRadioButton { Text = "Video only", AutoSize = true };
            modeAudio = new DarkRadioButton { Text = "Audio only", AutoSize = true };
            modeCustom = new DarkRadioButton { Text = "Custom format string", AutoSize = true };
            foreach (var rb in new[] { modeVideo, modeVideoOnly, modeAudio, modeCustom })
            {
                rb.Margin = new Padding(3, 3, 20, 3);
                rb.CheckedChanged += (s, e) => UpdateModeState();
                modes.Controls.Add(rb);
            }
            outer.Controls.Add(modes);

            videoGroup = new DarkGroupBox { Text = "Video", AutoSize = true, Width = 860 };
            var vf = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, Padding = new Padding(3) };
            qualityBox = Combo(Qualities, width: 90);
            containerBox = Combo(Containers, width: 100);
            vf.Controls.AddRange(new Control[] { L("Max resolution:"), qualityBox, L("     Container:"), containerBox });
            videoGroup.Controls.Add(vf);
            outer.Controls.Add(videoGroup);

            // audio track for Video + audio: which track to download, and optionally re-encode it while merging
            vAudioGroup = new DarkGroupBox { Text = "Audio", AutoSize = true, Width = 860 };
            var vaf = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, Padding = new Padding(3) };
            vaSourceBox = Combo(VaSources, width: 150);
            vaLangBox = new TextBox { Width = 80 };
            Placeholder(vaLangBox, "default");
            vaCodecBox = Combo(new string[0], width: 245);
            vaModeBox = Combo(AudioModes, width: 195);
            vaQBox = Combo(CbrRates, width: 100);
            vaHint = Hint("");
            vaf.Controls.AddRange(new Control[] { L("Source track:"), vaSourceBox, L("     Language:"), vaLangBox });
            vaf.SetFlowBreak(vaLangBox, true);
            vaf.Controls.AddRange(new Control[] { L("Audio codec:"), vaCodecBox, L("     Bitrate mode:"), vaModeBox, L("     Quality:"), vaQBox, vaHint });
            vaf.SetFlowBreak(vaQBox, true);
            vaHint.Margin = new Padding(3, 2, 3, 3);
            vaHint.MaximumSize = new Size(Theme.S(800), 0);
            vaModeBox.SelectedIndexChanged += (s, e) => FillVaQualities(null);
            vaCodecBox.SelectedIndexChanged += (s, e) => UpdateVaState();
            containerBox.SelectedIndexChanged += (s, e) => FillVaCodecs(VaCodec);
            vAudioGroup.Controls.Add(vaf);
            outer.Controls.Add(vAudioGroup);

            audioGroup = new DarkGroupBox { Text = "Audio extraction", AutoSize = true, Width = 860 };
            var af = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, Padding = new Padding(3) };
            audioFmtBox = Combo(AudioFormats, width: 90);
            audioModeBox = Combo(AudioModes, width: 195);
            audioQBox = Combo(VbrLevels, width: 100);
            audioHint = Hint("").With(h => h.Margin = new Padding(8, 7, 3, 3));
            af.Controls.AddRange(new Control[] { L("Audio format:"), audioFmtBox, L("     Bitrate mode:"), audioModeBox,
                                                 L("     Quality:"), audioQBox, audioHint });
            af.SetFlowBreak(audioQBox, true);   // hint on its own line so long notes aren't cut off
            audioHint.Margin = new Padding(3, 2, 3, 3);
            audioModeBox.SelectedIndexChanged += (s, e) => FillAudioQualities(null);
            audioFmtBox.SelectedIndexChanged += (s, e) => UpdateAudioState();
            audioGroup.Controls.Add(af);
            outer.Controls.Add(audioGroup);

            customGroup = new DarkGroupBox { Text = "Custom format (-f)", AutoSize = true, Width = 860 };
            var cf = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, AutoSize = true, Padding = new Padding(3) };
            cf.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            cf.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            customFmtBox = new TextBox { Dock = DockStyle.Fill, Margin = new Padding(3, 4, 3, 3) };
            var listBtn = new ModernButton { Text = "List formats for first URL", AutoSize = true };
            Tip(listBtn, "List every format available for the first URL in the Output box, with its code, resolution, codec and size.");
            listBtn.Click += (s, e) => ListFormats();
            cf.Controls.Add(customFmtBox, 0, 0);
            cf.Controls.Add(listBtn, 1, 0);
            var ch = Hint("e.g. \"137+140\", \"bv*[ext=mp4]+ba[ext=m4a]/b\", \"bv*[vcodec^=avc1]+ba\". Container above also applies.");
            cf.Controls.Add(ch, 0, 1);
            cf.SetColumnSpan(ch, 2);
            customGroup.Controls.Add(cf);
            outer.Controls.Add(customGroup);

            var pg = new DarkGroupBox { Text = "Playlist", AutoSize = true, Width = 860 };
            var pf = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, Padding = new Padding(3) };
            playlistChk = new DarkCheckBox { Text = "Download whole playlist if URL is a playlist", AutoSize = true, Margin = new Padding(3, 6, 20, 3) };
            playlistItemsBox = new TextBox { Width = 140 };
            playlistFolderChk = new DarkCheckBox { Text = "Save each playlist or channel in its own folder", AutoSize = true, Margin = new Padding(3, 6, 20, 3) };
            pf.Controls.AddRange(new Control[] { playlistChk, L("Items (e.g. 1-5,8,10:):"), playlistItemsBox, playlistFolderChk });
            pf.SetFlowBreak(playlistItemsBox, true);
            pg.Controls.Add(pf);
            outer.Controls.Add(pg);

            FullWidth(outer, videoGroup, vAudioGroup, audioGroup, customGroup, pg);
            page.Controls.Add(outer);
            return page;
        }

        /// <summary>Keep cards in a top-down flow panel as wide as the panel (they'd otherwise shrink to their content).</summary>
        static void FullWidth(FlowLayoutPanel outer, params Control[] cards)
        {
            void Fit()
            {
                int w = Math.Max(300, outer.ClientSize.Width - outer.Padding.Horizontal - Theme.S(8));
                foreach (var c in cards)
                {
                    if (c is GroupBox g && g.AutoSize) { g.AutoSizeMode = AutoSizeMode.GrowOnly; g.MinimumSize = new Size(w, 0); g.MaximumSize = new Size(w, 0); }
                    if (c.Width != w) c.Width = w;
                }
            }
            outer.Resize += (s, e) => Fit();
            outer.VisibleChanged += (s, e) => Fit();
            outer.HandleCreated += (s, e) => Fit();
        }

        TabPage BuildSubsTab()
        {
            var page = new TabPage("Subtitles && Metadata");
            var outer = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, Padding = new Padding(6) };

            var sg = new DarkGroupBox { Text = "Subtitles", AutoSize = true, Width = 860 };
            var st = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, AutoSize = true, Padding = new Padding(3) };
            writeSubsChk = new DarkCheckBox { Text = "Write subtitle files", AutoSize = true };
            autoSubsChk = new DarkCheckBox { Text = "Include auto-generated", AutoSize = true, Margin = new Padding(20, 3, 3, 3) };
            embedSubsChk = new DarkCheckBox { Text = "Embed in video", AutoSize = true, Margin = new Padding(20, 3, 3, 3) };
            st.Controls.Add(writeSubsChk, 0, 0);
            st.Controls.Add(autoSubsChk, 1, 0);
            st.Controls.Add(embedSubsChk, 2, 0);
            var lf = new FlowLayoutPanel { AutoSize = true, Margin = new Padding(0, 6, 0, 0) };
            subLangsBox = new TextBox { Width = 160 };
            lf.Controls.AddRange(new Control[] { L("Languages:"), subLangsBox, Hint("comma-separated / regex, e.g. \"en.*,ja\" or \"all\"").With(h => h.Margin = new Padding(6, 7, 3, 3)) });
            st.Controls.Add(lf, 0, 1);
            st.SetColumnSpan(lf, 3);
            sg.Controls.Add(st);
            outer.Controls.Add(sg);

            var mg = new DarkGroupBox { Text = "Embedding (requires ffmpeg)", AutoSize = true, Width = 860 };
            var mf = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, Padding = new Padding(3) };
            thumbChk = new DarkCheckBox { Text = "Embed thumbnail", AutoSize = true, Margin = new Padding(3, 3, 20, 3) };
            metaChk = new DarkCheckBox { Text = "Embed metadata", AutoSize = true, Margin = new Padding(3, 3, 20, 3) };
            chaptersChk = new DarkCheckBox { Text = "Embed chapters", AutoSize = true };
            mf.Controls.AddRange(new Control[] { thumbChk, metaChk, chaptersChk });
            mg.Controls.Add(mf);
            outer.Controls.Add(mg);

            FullWidth(outer, sg, mg);
            page.Controls.Add(outer);
            return page;
        }

        TabPage BuildAdvancedTab()
        {
            var page = new TabPage("Advanced");
            var t = Grid(3);
            t.AutoScroll = false;   // everything fits; a stray scroll range made Windows show a scrollbar
            t.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            t.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            t.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

            restrictChk = new DarkCheckBox { Text = "Restrict filenames (ASCII, no spaces)", AutoSize = true };
            noOverwriteChk = new DarkCheckBox { Text = "Don't overwrite existing files", AutoSize = true };
            t.Controls.Add(restrictChk, 0, t.RowCount++); t.SetColumnSpan(restrictChk, 3);
            t.Controls.Add(noOverwriteChk, 0, t.RowCount++); t.SetColumnSpan(noOverwriteChk, 3);
            preCheckChk = new DarkCheckBox { Text = "Before downloading, check length, file size, free disk space and format limits", AutoSize = true };
            t.Controls.Add(preCheckChk, 0, t.RowCount++); t.SetColumnSpan(preCheckChk, 3);

            int r = t.RowCount++;
            rateBox = new TextBox { Width = 100 };
            var rf = new FlowLayoutPanel { AutoSize = true };
            rf.Controls.AddRange(new Control[] { rateBox, Hint("e.g. 2M or 500K (blank = unlimited)").With(h => h.Margin = new Padding(6, 4, 3, 3)) });
            t.Controls.Add(L("Rate limit:"), 0, r);
            t.Controls.Add(rf, 1, r);

            r = t.RowCount++;
            cookiesBox = Combo(Browsers, width: 140);
            cookiesBox.Location = new Point(0, 0);
            // fixed-height holder (the drawn dropdown is taller than the row the table would reserve) + gap below
            var cookiesHolder = new Panel { Size = new Size(Theme.S(150), Theme.S(32)), Margin = new Padding(3, 4, 3, 10), Anchor = AnchorStyles.Left };
            cookiesHolder.Controls.Add(cookiesBox);
            t.Controls.Add(L("Cookies from browser:"), 0, r);
            t.Controls.Add(cookiesHolder, 1, r);

            archiveBox = PathRow(t, "Download archive:", "Optional text file that records downloaded IDs so they are skipped next time.", cur =>
            {
                using var d = new SaveFileDialog { Filter = "Text files (*.txt)|*.txt|All files (*.*)|*.*", OverwritePrompt = false, FileName = "archive.txt" };
                return d.ShowDialog() == DialogResult.OK ? d.FileName : null;
            });

            r = t.RowCount++;
            extraBox = new TextBox { Dock = DockStyle.Fill, Margin = new Padding(3, 6, 3, 3) };
            t.Controls.Add(L("Extra arguments:"), 0, r);
            t.Controls.Add(extraBox, 1, r);
            t.SetColumnSpan(extraBox, 2);
            r = t.RowCount++;
            t.Controls.Add(Hint("Passed to yt-dlp as-is, e.g. --sponsorblock-remove sponsor --concurrent-fragments 4"), 1, r);

            page.Controls.Add(t);
            return page;
        }

        /// <summary>First run: ask where downloads should be saved, then save the settings so this isn't asked again.</summary>
        void AskOutputFolder()
        {
            using (var dlg = new FirstRunDialog(outDirBox.Text.Trim()))
            {
                Activate();
                dlg.ShowDialog(this);
                outDirBox.Text = dlg.Folder;
                Log(dlg.DialogResult == DialogResult.OK
                    ? "Output folder set to " + dlg.Folder + "."
                    : "Output folder left at " + dlg.Folder + " (change it on the Paths tab).");
            }
            settings = ReadFromUi();
            settings.Save();
        }

        // =============================================================== Links / Output windows
        void ShowTool(ToolWindow w)
        {
            if (w.Owner == null) w.Owner = this;
            if (!w.Visible) w.Show(this);
            if (w.WindowState == FormWindowState.Minimized) w.WindowState = FormWindowState.Normal;
            w.Activate();
        }

        /// <summary>Restore saved positions, or place Links and Output beside the main window on first run.</summary>
        void PlaceWindows()
        {
            linksWin.Owner = this; outWin.Owner = this;
            bool restoredMain = TryRestore(this, settings.MainBounds) != null;
            bool? linksVis = linksWin.LoadBounds(settings.LinksBounds);
            bool? outVis = outWin.LoadBounds(settings.OutputBounds);

            if (linksVis == null || outVis == null)
            {
                // main on the left, Links (top) and Output (bottom) stacked on its right; centred as a group
                var wa = Screen.FromControl(this).WorkingArea;
                int gap = Theme.S(10);
                int rightW = Math.Min(Theme.S(760), Math.Max(Theme.S(560), wa.Width - Width - gap));
                if (!restoredMain)
                {
                    int x = wa.Left + Math.Max(0, (wa.Width - (Width + gap + rightW)) / 2);
                    Location = new Point(x, wa.Top + Math.Max(0, (wa.Height - Height) / 2));
                }
                int rx = Math.Min(Right + gap, wa.Right - rightW);
                int linksH = (int)(Height * 0.58);
                linksWin.Bounds = new Rectangle(rx, Top, rightW, linksH);
                outWin.Bounds = new Rectangle(rx, Top + linksH + gap, rightW, Math.Max(outWin.MinimumSize.Height, Height - linksH - gap));
                linksVis ??= true; outVis ??= true;
            }
            if (linksVis == true) linksWin.Show(this);
            if (outVis == true) outWin.Show(this);
            Activate();
        }

        static bool? TryRestore(Form f, string saved)
        {
            if (string.IsNullOrEmpty(saved)) return null;
            var p = saved.Split(',');
            if (p.Length < 4 || !p.Take(4).All(x => int.TryParse(x, out _))) return null;
            var r = new Rectangle(int.Parse(p[0]), int.Parse(p[1]), int.Parse(p[2]), int.Parse(p[3]));
            if (!Screen.AllScreens.Any(sc => sc.WorkingArea.IntersectsWith(new Rectangle(r.X, r.Y, Math.Min(r.Width, 200), 40)))) return null;
            f.StartPosition = FormStartPosition.Manual;
            f.Bounds = r;
            return true;
        }

        void SaveWindowPlacement(Settings s)
        {
            var b = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
            s.MainBounds = string.Join(",", b.X, b.Y, b.Width, b.Height, 1);
            if (linksWin != null) s.LinksBounds = linksWin.SaveBounds();
            if (outWin != null) s.OutputBounds = outWin.SaveBounds();
        }

        // =============================================================== tooltips
        void AddTooltips()
        {
            links.RowTip = "A video, playlist or channel link. Press Enter to go to the next row; clear the field to remove it.";
            foreach (var r in links.Rows) tips.SetToolTip(r.Box, links.RowTip);

            // Paths
            Tip(ffmpegBox, "Path to ffmpeg.exe or its folder. ffmpeg merges video and audio, converts audio and embeds metadata. " +
                           "Leave blank to use the copy this app downloads automatically.");
            Tip(ytdlpBox, "Use a specific yt-dlp.exe instead of the copy this app keeps up to date. Usually best left blank.");
            Tip(outDirBox, "Folder where finished downloads are saved.");
            Tip(templateBox, "How downloaded files are named. Use yt-dlp fields such as %(title)s, %(id)s, %(uploader)s, " +
                             "%(upload_date)s and %(ext)s, or pick a preset from the list.");
            Tip(autoUpdateChk, "Each time the app starts, check for a newer stable yt-dlp and install it. Downloads are checksum-verified.");
            Tip(autoFfmpegChk, "If ffmpeg isn't installed and no location is set, download it (about 100 MB, one time).");
            Tip(autoDenoChk, "Download Deno, the JavaScript runtime yt-dlp uses for YouTube. Without it some YouTube formats may be missing.");
            Tip(depBtn, "Check for a newer yt-dlp and download anything that's missing, right now.");
            Tip(reinstallBtn, "Choose which of yt-dlp, ffmpeg and Deno to download again, replacing the current copies.");
            Tip(depStatus, "Versions of the tools this app manages, and the folder they're kept in.");

            // Format
            Tip(vaSourceBox, "Which audio track to download. YouTube usually offers AAC (m4a) and Opus; Best picks the higher quality one. " +
                             "If the preferred kind isn't available, the best available track is used.");
            Tip(vaLangBox, "For videos with several audio languages (dubs): a language code such as en, es or ja. " +
                           "Leave blank for the video's original audio. If that language isn't offered, the original is used.");
            Tip(vaCodecBox, "Keep the downloaded audio as is, or re-encode it with ffmpeg while video and audio are merged. " +
                            "The video itself is never re-encoded. Only codecs the chosen container can hold are listed.");
            Tip(vaModeBox, "VBR (variable bitrate) adapts to the audio for the best quality per size. " +
                           "CBR (constant bitrate) keeps the same bitrate throughout.");
            Tip(vaQBox, "VBR: 0 = best quality and largest, 10 = smallest. CBR: bitrate in kilobits per second.");
            Tip(modeVideo, "Download video with sound, merged into one file.");
            Tip(modeVideoOnly, "Download only the picture, with no audio track. Nothing is re-encoded. " +
                               "If a site only offers video with sound built in, the sound is removed after the download.");
            Tip(modeAudio, "Download only the audio and convert it to the format you choose.");
            Tip(modeCustom, "Type your own yt-dlp format selector (advanced).");
            Tip(qualityBox, "Highest video resolution to download. 'best' takes the highest available; 'worst' the smallest.");
            Tip(containerBox, "File type of the finished video. MP4 plays almost everywhere; MKV accepts every codec; " +
                              "MOV is for Apple apps (QuickTime can't play MOV files over about 12 h 25 min).");
            Tip(audioFmtBox, "Audio file type. MP3 and M4A play everywhere. Opus is smallest for the quality and is copied from YouTube " +
                             "without re-encoding. FLAC and WAV are lossless. 'best' keeps the original audio.");
            Tip(audioModeBox, "VBR (variable bitrate) adapts to the audio for the best quality per size. " +
                              "CBR (constant bitrate) keeps the same bitrate throughout. Opus only follows CBR.");
            Tip(audioQBox, "VBR: 0 = best quality and largest file, 10 = smallest. CBR: bitrate in kilobits per second.");
            Tip(customFmtBox, "yt-dlp format selector, e.g. bv*+ba/b (best video + best audio). Use 'List formats for first URL' to see the codes.");
            playlistChk.CheckedChanged += (o, e) => { if (links.Urls.Any()) links.RefreshAll(); };
            var itemsTimer = new System.Windows.Forms.Timer { Interval = 800 };
            itemsTimer.Tick += (o, e) => { itemsTimer.Stop(); if (links.AnyPlaylist) links.RefreshAll(); };
            playlistItemsBox.TextChanged += (o, e) => { itemsTimer.Stop(); itemsTimer.Start(); };
            Tip(playlistChk, "If a link is a playlist, download all of its videos. When off, only the single video is downloaded.");
            Tip(playlistFolderChk, "Playlist and channel links create a folder in the output folder, named after the playlist " +
                                   "or channel, and save their videos inside it. Single videos are saved as usual. " +
                                   "Has no effect if your filename template already includes a folder.");
            Tip(playlistItemsBox, "Which playlist items to download, e.g. 1-5,8 or 10: (10 to the end). Leave blank for all.");

            // Subtitles & metadata
            Tip(writeSubsChk, "Save subtitles as separate files next to the video.");
            Tip(autoSubsChk, "Also include YouTube's automatically generated subtitles.");
            Tip(embedSubsChk, "Put the subtitles inside the video file (MP4, MKV or WebM).");
            Tip(subLangsBox, "Subtitle languages: codes or patterns separated by commas, e.g. en.*,ja. Use 'all' for every language.");
            Tip(thumbChk, "Use the video's thumbnail as the file's cover art.");
            Tip(metaChk, "Write the title, artist, date and description into the file's tags.");
            Tip(chaptersChk, "Add the video's chapter markers to the file.");

            // Advanced
            Tip(restrictChk, "Use only plain letters, numbers, dashes and underscores in filenames (no spaces or special characters).");
            Tip(noOverwriteChk, "Skip files that already exist instead of replacing them.");
            Tip(preCheckChk, "Before each download, look up the length and size and warn about low disk space, drive limits (FAT32) " +
                             "and format limits (MP3 over 4 GB, MOV over 12 h, WAV over 4 GB).");
            Tip(rateBox, "Maximum download speed, e.g. 2M (2 MB/s) or 500K. Leave blank for no limit.");
            Tip(cookiesBox, "Use your browser's cookies for videos that need you to be signed in (age-restricted or members-only). " +
                            "Close the browser first.");
            Tip(archiveBox, "A text file that records every downloaded video ID. Videos already listed in it are skipped next time.");
            Tip(extraBox, "Any other yt-dlp options, passed exactly as typed.");

            // Bottom bar
            Tip(runBtn, "Start downloading. Length, file size and free space are checked first (can be turned off in Advanced).");
            Tip(cancelBtn, "Stop the current download or check.");
            Tip(log, "Messages from yt-dlp and this app.");
        }

        // =============================================================== settings <-> UI
        static void SetCombo(ComboBox c, string value)
        {
            int i = c.Items.IndexOf(value);
            if (i >= 0) c.SelectedIndex = i;
            else if (c.DropDownStyle == ComboBoxStyle.DropDown) c.Text = value;
            else if (c.Items.Count > 0) c.SelectedIndex = 0;
        }

        void LoadIntoUi(Settings s)
        {
            ffmpegBox.Text = s.FfmpegPath; ytdlpBox.Text = s.YtDlpPath; outDirBox.Text = s.OutputDir;
            SetCombo(templateBox, s.FilenameTemplate);
            modeVideo.Checked = s.Mode == "video"; modeVideoOnly.Checked = s.Mode == "videoonly";
            modeAudio.Checked = s.Mode == "audio"; modeCustom.Checked = s.Mode == "custom";
            if (!modeVideoOnly.Checked && !modeAudio.Checked && !modeCustom.Checked) modeVideo.Checked = true;
            SetCombo(qualityBox, s.Quality); SetCombo(containerBox, s.Container);
            SetCombo(audioFmtBox, s.AudioFormat);
            LoadAudioQuality(s);
            customFmtBox.Text = s.CustomFormat;
            vaSourceBox.SelectedIndex = Math.Max(0, Array.IndexOf(VaSourceKeys, s.VideoAudioSource));
            vaLangBox.Text = s.VideoAudioLang;
            FillVaCodecs(s.VideoAudioCodec);
            vaModeBox.SelectedIndex = s.VideoAudioMode == "VBR" ? 0 : 1;
            FillVaQualities((s.VideoAudioQuality ?? "").Split(' ')[0]);
            playlistChk.Checked = s.Playlist; playlistItemsBox.Text = s.PlaylistItems; playlistFolderChk.Checked = s.PlaylistFolders;
            writeSubsChk.Checked = s.WriteSubs; autoSubsChk.Checked = s.AutoSubs; embedSubsChk.Checked = s.EmbedSubs;
            subLangsBox.Text = s.SubLangs;
            thumbChk.Checked = s.EmbedThumbnail; metaChk.Checked = s.EmbedMetadata; chaptersChk.Checked = s.EmbedChapters;
            restrictChk.Checked = s.RestrictFilenames; noOverwriteChk.Checked = s.NoOverwrites; preCheckChk.Checked = s.PreCheck;
            archiveBox.Text = s.DownloadArchive; rateBox.Text = s.RateLimit; SetCombo(cookiesBox, s.CookiesBrowser);
            extraBox.Text = s.ExtraArgs;
            autoUpdateChk.Checked = s.AutoUpdate; autoFfmpegChk.Checked = s.AutoFfmpeg; autoDenoChk.Checked = s.AutoDeno;
        }

        Settings ReadFromUi()
        {
            return new Settings
            {
                FfmpegPath = ffmpegBox.Text, YtDlpPath = ytdlpBox.Text, OutputDir = outDirBox.Text,
                FilenameTemplate = templateBox.Text,
                Mode = modeAudio.Checked ? "audio" : modeCustom.Checked ? "custom" : modeVideoOnly.Checked ? "videoonly" : "video",
                Quality = qualityBox.Text, Container = containerBox.Text,
                AudioFormat = audioFmtBox.Text, AudioQualityMode = AudioModeIsCbr ? "CBR" : "VBR", AudioQuality = audioQBox.Text.Split(' ')[0], CustomFormat = customFmtBox.Text,
                VideoAudioSource = VaSourceKeys[Math.Max(0, vaSourceBox.SelectedIndex)], VideoAudioLang = vaLangBox.Text.Trim(),
                VideoAudioCodec = VaCodec, VideoAudioMode = vaModeBox.SelectedIndex == 0 ? "VBR" : "CBR",
                VideoAudioQuality = vaQBox.Text.Split(' ')[0],
                Playlist = playlistChk.Checked, PlaylistItems = playlistItemsBox.Text, PlaylistFolders = playlistFolderChk.Checked,
                WriteSubs = writeSubsChk.Checked, AutoSubs = autoSubsChk.Checked, EmbedSubs = embedSubsChk.Checked,
                SubLangs = subLangsBox.Text,
                EmbedThumbnail = thumbChk.Checked, EmbedMetadata = metaChk.Checked, EmbedChapters = chaptersChk.Checked,
                RestrictFilenames = restrictChk.Checked, NoOverwrites = noOverwriteChk.Checked, PreCheck = preCheckChk.Checked,
                DownloadArchive = archiveBox.Text, RateLimit = rateBox.Text, CookiesBrowser = cookiesBox.Text,
                ExtraArgs = extraBox.Text,
                AutoUpdate = autoUpdateChk.Checked, AutoFfmpeg = autoFfmpegChk.Checked, AutoDeno = autoDenoChk.Checked,
                MainBounds = settings?.MainBounds ?? "", LinksBounds = settings?.LinksBounds ?? "", OutputBounds = settings?.OutputBounds ?? "",
            };
        }

        bool AudioModeIsCbr => audioModeBox.SelectedIndex == 1;

        /// <summary>Fill the quality box for the selected bitrate mode, keeping/choosing a sensible value.</summary>
        void FillAudioQualities(string want)
        {
            bool cbr = AudioModeIsCbr;
            var items = cbr ? CbrRates : VbrLevels;
            audioQBox.BeginUpdate();
            audioQBox.Items.Clear();
            audioQBox.Items.AddRange(items);
            audioQBox.EndUpdate();
            int idx = -1;
            if (want != null)
                for (int i = 0; i < items.Length; i++)
                    if (items[i].Split(' ')[0].Equals(want, StringComparison.OrdinalIgnoreCase)) { idx = i; break; }
            if (idx < 0) idx = cbr ? Array.IndexOf(CbrRates, "192K") : 0;   // defaults: 192K CBR, best VBR
            audioQBox.SelectedIndex = idx;
            UpdateAudioState();
        }

        void LoadAudioQuality(Settings s)
        {
            // Older settings stored one combined value such as "0 (best VBR)" or "320K".
            string v = (s.AudioQuality ?? "0").Trim().Split(' ')[0];
            bool cbr = s.AudioQualityMode == "CBR" || v.EndsWith("K", StringComparison.OrdinalIgnoreCase);
            audioModeBox.SelectedIndex = cbr ? 1 : 0;   // triggers a fill with defaults…
            FillAudioQualities(v);                       // …then select the saved value
        }

        void UpdateAudioState()
        {
            bool lossless = CommandBuilder.AudioIsLossless(audioFmtBox.Text);
            audioModeBox.Enabled = audioQBox.Enabled = !lossless;
            audioHint.Text = lossless
                ? (audioFmtBox.Text == "best" ? "Keeps the original audio; no re-encoding."
                   : audioFmtBox.Text == "wav" ? "Lossless. Over ~6 h (4 GB) it's saved as RF64 WAV; some players can't open that. FLAC is smaller."
                   : "Lossless format; quality setting not used.")
                : AudioModeIsCbr ? "Same bitrate throughout; predictable file size."
                                 : "0 = best quality / largest file, 10 = smallest file.";
        }

        string VaCodec => vaCodecBox.SelectedIndex >= 0 && vaCodecBox.SelectedIndex < vaCodecKeys.Count ? vaCodecKeys[vaCodecBox.SelectedIndex] : "copy";

        /// <summary>List the audio codecs the chosen container can hold; keep the current one if it still fits.</summary>
        void FillVaCodecs(string want)
        {
            string cont = containerBox.Text;
            vaCodecKeys.Clear();
            vaCodecKeys.AddRange(VideoAudio.Codecs.Where(c => VideoAudio.Fits(c, cont)));
            vaCodecBox.BeginUpdate();
            vaCodecBox.Items.Clear();
            foreach (var c in vaCodecKeys) vaCodecBox.Items.Add(VideoAudio.CodecLabel(c));
            vaCodecBox.EndUpdate();
            int i = vaCodecKeys.IndexOf(want ?? "copy");
            vaCodecBox.SelectedIndex = Math.Max(0, i);
            UpdateVaState(want != null && want != "copy" && i < 0 ? want : null);
        }

        void FillVaQualities(string want)
        {
            bool cbr = vaModeBox.SelectedIndex == 1;
            var items = cbr ? CbrRates : VbrLevels;
            vaQBox.BeginUpdate();
            vaQBox.Items.Clear();
            vaQBox.Items.AddRange(items);
            vaQBox.EndUpdate();
            int idx = -1;
            if (want != null)
                for (int i = 0; i < items.Length; i++)
                    if (items[i].Split(' ')[0].Equals(want, StringComparison.OrdinalIgnoreCase)) { idx = i; break; }
            if (idx < 0) idx = cbr ? Array.IndexOf(CbrRates, "192K") : 2;   // defaults: 192K CBR, level 2 VBR
            vaQBox.SelectedIndex = idx;
            UpdateVaState();
        }

        void UpdateVaState(string droppedCodec = null)
        {
            if (vaHint == null || vaModeBox == null || vaQBox == null) return;
            string c = VaCodec, cont = containerBox.Text;
            bool copy = c == "copy", lossless = VideoAudio.IsLossless(c);
            vaModeBox.Enabled = vaQBox.Enabled = !copy && !lossless;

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
                if (cont == "(default)") text += $" Saved as .{VideoAudio.OutputContainer(ReadVaPreview(c))}.";
            }
            if (droppedCodec != null)
                text = $"{VideoAudio.CodecLabel(droppedCodec)} doesn't fit in .{cont}, so the audio is kept as downloaded. " + text;
            else if (cont == "webm") text += " WebM can only hold Opus or Vorbis.";
            else if (cont == "mp4") text += copy ? "" : " MP4 can't hold Vorbis or PCM; choose MKV for those.";
            else if (cont == "mov") text += copy ? "" : " MOV can't hold Opus, Vorbis or FLAC; choose MKV for those.";
            vaHint.Text = text;
        }

        Settings ReadVaPreview(string codec) => new Settings { Container = containerBox.Text, VideoAudioCodec = codec };

        void UpdateModeState()
        {
            if (videoGroup == null) return;
            qualityBox.Enabled = modeVideo.Checked || modeVideoOnly.Checked;
            containerBox.Enabled = true;
            // only the cards for the chosen mode are shown, so the tab never needs scrolling
            videoGroup.Visible = modeVideo.Checked || modeVideoOnly.Checked || modeCustom.Checked;
            vAudioGroup.Visible = modeVideo.Checked;
            audioGroup.Visible = modeAudio.Checked;
            customGroup.Visible = modeCustom.Checked;
        }

        // =============================================================== logging
        void Log(string text, Color? color = null)
        {
            if (InvokeRequired) { BeginInvoke(new Action(() => Log(text, color))); return; }
            log.SelectionStart = log.TextLength;
            log.SelectionLength = 0;
            log.SelectionColor = color ?? log.ForeColor;
            log.AppendText(text);
            log.SelectionColor = log.ForeColor;
            log.ScrollToCaret();
        }

        static readonly Color Info = Theme.AccentText;
        static readonly Color Err = Theme.Error;

        List<string> Urls() => links.Urls.ToList();

        // =============================================================== actions
        void Preview()
        {
            var s = ReadFromUi();
            var exe = CommandBuilder.ResolveYtDlp(s) ?? "yt-dlp.exe";
            var list = links.Links(s).ToList();
            if (list.Count == 0) list.Add(new LinkItem("<URL>"));
            var runs = DownloadJob.From(list, s);
            if (runs.Count > 1) Log($"Links with their own file name or folder run separately ({runs.Count} runs):\n", Theme.Muted);
            foreach (var job in runs)
                Log("> " + CommandBuilder.Quote(exe) + " " + CommandBuilder.JoinArgs(CommandBuilder.BuildArgs(s, job.Urls, job.Named, job.Folder)) + "\n", Info);
        }

        bool ValidateSettings(Settings s)
        {
            var ff = s.FfmpegPath.Trim();
            if (ff.Length > 0 && !File.Exists(ff) && !Directory.Exists(ff))
            { Error("ffmpeg location does not exist:\n" + ff); return false; }
            var yt = s.YtDlpPath.Trim();
            if (yt.Length > 0 && !File.Exists(yt)) { Error("yt-dlp executable not found:\n" + yt); return false; }
            var outDir = s.OutputDir.Trim();
            if (outDir.Length > 0 && !Directory.Exists(outDir))
            {
                if (Ask("Output folder does not exist:\n" + outDir + "\n\nCreate it?"))
                {
                    try { Directory.CreateDirectory(outDir); }
                    catch (Exception e) { Error(e.Message); return false; }
                }
                else return false;
            }
            if (s.Mode == "audio" && CommandBuilder.ResolveFfmpeg(s) == null && Deps.FindOnPath("ffmpeg.exe") == null &&
                !Ask("Audio extraction needs ffmpeg, which wasn't found.\nUse 'Check / update now' in the Paths tab to download it.\n\nRun anyway?"))
                return false;
            return true;
        }

        async void RunDownload()
        {
            if (proc != null || checkCts != null) return;
            if (updating) { MessageBox.Show(this, "Dependencies are still being checked. Try again in a moment.", AppTitle); return; }
            var s = ReadFromUi();
            int waiting = links.WaitingForPreview(s);
            if (waiting > 0)
            {
                // the buttons are disabled meanwhile; this covers any other way in
                Log($"Waiting for {waiting} link preview{(waiting == 1 ? "" : "s")} to finish, so playlists get their folder. Try again in a moment.\n", Theme.Muted);
                return;
            }
            var linkList = links.Links(s).ToList();
            if (linkList.Count == 0) { MessageBox.Show(this, "Enter at least one URL.", AppTitle, MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }
            if (!ValidateSettings(s)) return;
            // two links typed with the same name would end up as one file (the second counts as already downloaded)
            var dup = linkList.Select(l => FileNames.Clean(l.Name)).Where(n => n.Length > 0)
                              .GroupBy(n => n, StringComparer.OrdinalIgnoreCase).FirstOrDefault(g => g.Count() > 1);
            if (dup != null)
            {
                MessageBox.Show(this, $"More than one link has the file name \"{dup.Key}\".\n\nGive each link its own name, or leave the name empty to use the video's title.",
                                AppTitle, MessageBoxButtons.OK, MessageBoxIcon.Warning);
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

        // A download is one yt-dlp run per link that has its own file name (yt-dlp takes one name template per run)
        Queue<DownloadJob> jobs = new Queue<DownloadJob>();
        int jobCount, jobIndex, firstFailure;
        bool cancelled;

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
            runBtn.Enabled = depBtn.Enabled = reinstallBtn.Enabled = false;
            linksWin?.SetDownloadState(false, 0, links);
            cancelBtn.Enabled = true;
            stepLabel.Text = "Checking length, file size and free space";
            detailLabel.Text = " ";
            SetBar(-1);
            Log("\nChecking length, size and free space before downloading…\n", Info);
            PreCheck.Result r;
            try
            {
                r = await PreCheck.Run(exe, s, urls, msg => BeginInvoke(new Action(() => detailLabel.Text = msg)), checkCts.Token);
            }
            catch (OperationCanceledException)
            {
                Log("Check cancelled.\n", Err);
                return EndCheck(false, "Cancelled");
            }
            catch (Exception e)
            {
                Log("Couldn't check the video first (" + e.Message + "); downloading anyway.\n", Err);
                return EndCheck(true, "");
            }

            if (!string.IsNullOrEmpty(r.Summary)) Log(r.Summary + "\n", Info);
            foreach (var n in r.Notes) Log("• " + n + "\n", Theme.Muted);
            foreach (var p in r.Problems) Log("⚠ " + p + "\n", Err);
            if (r.Problems.Count == 0) return EndCheck(true, "");

            var msg = "Problems found with these options:\n\n" + string.Join("\n\n", r.Problems.Select(p => "• " + p)) +
                      (string.IsNullOrEmpty(r.Summary) ? "" : "\n\n" + r.Summary) + "\n\nDownload anyway?";
            bool go = MessageBox.Show(this, msg, AppTitle, MessageBoxButtons.YesNo, MessageBoxIcon.Warning,
                                      MessageBoxDefaultButton.Button2) == DialogResult.Yes;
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

        void ListFormats()
        {
            var urls = Urls();
            if (urls.Count == 0) { MessageBox.Show(this, "Enter a URL first.", AppTitle); return; }
            var s = ReadFromUi();
            var args = new List<string> { "-F", "--no-playlist" };
            if (s.CookiesBrowser != "(none)") args.AddRange(new[] { "--cookies-from-browser", s.CookiesBrowser });
            args.Add("--"); args.Add(urls[0]);
            StartProcess(s, args);
        }

        void StartProcess(Settings s, List<string> args)
        {
            if (proc != null || updating) return;
            var exe = CommandBuilder.ResolveYtDlp(s);
            if (exe == null)
            {
                Error("yt-dlp was not found. Click 'Check / update now' in the Paths tab to download it, or set its path.");
                return;
            }
            string argLine = CommandBuilder.JoinArgs(args);
            Log("\n> " + CommandBuilder.Quote(exe) + " " + argLine + "\n", Info);

            if (args.Contains("--print-to-file"))
                try { Directory.CreateDirectory(Path.GetDirectoryName(VideoOnly.ListPath)); File.Delete(VideoOnly.ListPath); } catch (Exception) { }
            var psi = ProcessHelper.StartInfo(exe, args, s.OutputDir);

            var p = new Process { StartInfo = psi };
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
                BeginInvoke(new Action(() => OnFinished(code)));
            });
        }

        void OnLine(string raw)
        {
            string line = Ansi.Replace(raw, "");
            BeginInvoke(new Action(() =>
            {
                try { runLog?.WriteLine(line); } catch (Exception) { }
                bool consumed = tracker.Feed(line, msg => Log(msg + "\n"));
                if (!consumed)
                {
                    bool bad = line.StartsWith("ERROR") || line.StartsWith("WARNING");
                    if (line.StartsWith("ERROR") && outWin != null && !outWin.Visible) ShowTool(outWin);
                    Log(line + "\n", bad ? Err : (Color?)null);
                }
                ShowProgress();
            }));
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
            if (pct < 0)
            {
                if (progress.Style != ProgressBarStyle.Marquee) { progress.Style = ProgressBarStyle.Marquee; progress.MarqueeAnimationSpeed = 30; }
            }
            else
            {
                if (progress.Style != ProgressBarStyle.Continuous) progress.Style = ProgressBarStyle.Continuous;
                progress.Value = Math.Max(0, Math.Min(1000, (int)(pct * 10)));
            }
        }

        void OnFinished(int code)
        {
            proc?.Dispose();
            proc = null;
            tickTimer.Stop();
            SetRunning(false);
            var summary = tracker.Summary();
            if (summary != null) Log(summary + "\n", Theme.Muted);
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
            if (!cancelled && jobs.Count > 0) { StartNextJob(runSettings); return; }   // next link with its own name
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

        Settings runSettings;
        bool stripAfterRun;
        string failedTool = "yt-dlp";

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
            // files that existed before this run (yt-dlp said "already downloaded") are left alone
            var skipped = finished.Where(x => tracker.AlreadyDownloaded.Contains(x.Path)).ToList();
            foreach (var x in skipped)
                Log($"[VideoOnly] \"{x.Path}\" already existed, so it wasn't downloaded or changed.\n", Theme.Muted);
            var candidates = finished.Except(skipped).ToList();
            var files = await Task.Run(() => candidates.Where(x => VideoOnly.HasAudio(s, x.Path, x.Acodec)).Select(x => x.Path).ToList());
            int code = 0;
            for (int i = 0; i < files.Count && code == 0; i++)
            {
                string f = files[i], tmp = VideoOnly.TempPath(f);
                stepLabel.Text = "Removing audio track" + (files.Count > 1 ? $"  ·  file {i + 1} of {files.Count}" : "");
                detailLabel.Text = Path.GetFileName(f);
                SetBar(-1);
                Log($"[VideoOnly] \"{f}\" has an audio track (the site offered no video-only stream); removing it\n", Theme.Muted);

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
                    try { File.Delete(f); File.Move(tmp, f); }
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
            cancelBtn.Enabled = running;
            depBtn.Enabled = reinstallBtn.Enabled = !running && !updating;
            UpdateDownloadButtons();
        }

        bool isRunning;

        /// <summary>
        /// Download is available when nothing is running and every link's kind is known. For links from sites other
        /// than YouTube that comes from the preview (it decides whether the files get a playlist folder), so the
        /// buttons wait until those previews have finished; a failed preview counts as finished.
        /// </summary>
        void UpdateDownloadButtons()
        {
            if (runBtn == null || links == null) return;
            int waiting = links.WaitingForPreview(new Settings { Playlist = playlistChk?.Checked ?? false });
            bool can = !isRunning && !updating && waiting == 0;
            runBtn.Enabled = can;
            linksWin?.SetDownloadState(can, isRunning ? 0 : waiting, links);
            if (!isRunning && !updating)
            {
                if (waiting > 0) status.Text = $"Waiting for {waiting} link preview{(waiting == 1 ? "" : "s")} to finish before downloading…";
                else if (status.Text.StartsWith("Waiting for")) status.Text = "Ready";
            }
        }

        void CancelRun()
        {
            if (checkCts != null) { checkCts.Cancel(); return; }
            if (proc == null) return;
            cancelled = true;
            if (jobs.Count > 0) Log($"Cancelling (and skipping the {jobs.Count} remaining download{(jobs.Count == 1 ? "" : "s")})…\n", Err);
            else Log("Cancelling…\n", Err);
            try
            {
                // yt-dlp.exe starts child processes (ffmpeg etc.); kill the whole tree.
                using var k = Process.Start(new ProcessStartInfo("taskkill", $"/T /F /PID {proc.Id}")
                { CreateNoWindow = true, UseShellExecute = false });
                k?.WaitForExit(5000);
            }
            catch (Exception)
            {
                try { proc.Kill(); } catch (Exception) { }
            }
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
            if (needFf && !force && !File.Exists(Deps.FfmpegPath) && Deps.FindOnPath("ffmpeg.exe") != null) needFf = false;
            bool needDeno = pickDeno ?? s.AutoDeno;
            if (needDeno && !force && !File.Exists(Deps.DenoPath) && Deps.FindOnPath("deno.exe") != null) needDeno = false;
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
                    msg => BeginInvoke(new Action(() =>
                    {
                        Log(msg + "\n", msg.StartsWith("⚠") ? Err : Info);
                        status.Text = msg;
                    })),
                    (label, done, total) => BeginInvoke(new Action(() =>
                    {
                        stepLabel.Text = "Updating dependencies: downloading " + label;
                        if (total > 0)
                        {
                            SetBar(done * 100.0 / total);
                            detailLabel.Text = status.Text = $"{ProgressTracker.Bytes(done)} of {ProgressTracker.Bytes(total)}";
                        }
                        else detailLabel.Text = status.Text = ProgressTracker.Bytes(done);
                    })),
                    needFf, needDeno, force, depCts.Token, doYtDlp));
            }
            catch (Exception e) { errors = new List<string> { e.Message }; }

            if (IsDisposed) return;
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
                MessageBox.Show(this,
                    "Some dependencies could not be updated:\n\n" + string.Join("\n", errors) +
                    (have ? "\n\nThe existing yt-dlp will still be used."
                          : "\n\nyt-dlp is not available yet. Check your internet connection and use 'Check / update now' in the Paths tab."),
                    AppTitle, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            else
            {
                SetBar(100);
                status.Text = "Dependencies are up to date. Ready.";
                Log("✔ Dependencies ready\n", Info);
            }
        }

        void CheckTools()
        {
            var s = ReadFromUi();
            var sb = new StringBuilder();
            var yt = CommandBuilder.ResolveYtDlp(s);
            sb.AppendLine(yt == null ? "yt-dlp: NOT FOUND" : $"yt-dlp: {Deps.ToolVersion(yt, "--version") ?? "error running it"}\n   {yt}");
            sb.AppendLine();
            var ff = CommandBuilder.ResolveFfmpeg(s);
            string ffExe = ff == null ? Deps.FindOnPath("ffmpeg.exe") : Directory.Exists(ff) ? Path.Combine(ff, "ffmpeg.exe") : ff;
            sb.AppendLine(ffExe == null || !File.Exists(ffExe) ? "ffmpeg: NOT FOUND" : $"ffmpeg: {Deps.ToolVersion(ffExe, "-version") ?? "error running it"}\n   {ffExe}");
            sb.AppendLine();
            var deno = File.Exists(Deps.DenoPath) ? Deps.DenoPath : Deps.FindOnPath("deno.exe");
            sb.AppendLine(deno == null ? "Deno: NOT FOUND" : $"Deno: {Deps.ToolVersion(deno, "--version") ?? "error running it"}\n   {deno}");
            MessageBox.Show(this, sb.ToString(), AppTitle, MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        // =============================================================== misc
        void OpenFolder(string path)
        {
            if (!Directory.Exists(path)) { MessageBox.Show(this, "Folder does not exist yet.", AppTitle); return; }
            Process.Start(new ProcessStartInfo("explorer.exe", CommandBuilder.Quote(path)) { UseShellExecute = true });
        }

        void Error(string msg) => MessageBox.Show(this, msg, AppTitle, MessageBoxButtons.OK, MessageBoxIcon.Error);
        bool Ask(string msg) => MessageBox.Show(this, msg, AppTitle, MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes;

        void OnFormClosing(object sender, FormClosingEventArgs e)
        {
            if (proc != null)
            {
                if (!Ask("A download is running. Stop it and quit?")) { e.Cancel = true; return; }
                CancelRun();
            }
            depCts?.Cancel();
            checkCts?.Cancel();
            links.CancelAll();
            var final = ReadFromUi();
            SaveWindowPlacement(final);
            final.Save();
            if (linksWin != null) linksWin.AppClosing = true;
            if (outWin != null) outWin.AppClosing = true;
        }
    }

    static class ControlExtensions
    {
        public static T With<T>(this T c, Action<T> configure) { configure(c); return c; }
    }
}
