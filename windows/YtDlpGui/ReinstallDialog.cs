using System;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace YtDlpGui
{
    /// <summary>
    /// "Reinstall dependencies" window: choose which of yt-dlp, ffmpeg and Deno to download again.
    /// Shows what's installed now and roughly how much each download is.
    /// </summary>
    public class ReinstallDialog : Form
    {
        readonly DarkCheckBox ytdlpChk, ffmpegChk, denoChk;
        readonly ModernButton okBtn;
        readonly ToolTip tips = Theme.CreateToolTip();

        public bool YtDlp => ytdlpChk.Checked;
        public bool Ffmpeg => ffmpegChk.Checked;
        public bool Deno => denoChk.Checked;

        public ReinstallDialog(Settings s)
        {
            Text = "Reinstall dependencies";
            Font = Theme.UiFont;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = MinimizeBox = false;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch (Exception) { }

            var state = Deps.LoadState();
            string Installed(string key, string path)
            {
                if (!File.Exists(path)) return "Not installed";
                state.TryGetValue(key, out var v);
                return "Installed: " + (string.IsNullOrEmpty(v) ? "unknown version" : v) + "  ·  " + PreCheck.Bytes(new FileInfo(path).Length);
            }

            SuspendLayout();
            var root = new TableLayoutPanel
            {
                ColumnCount = 1, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Padding = new Padding(Theme.S(20), Theme.S(16), Theme.S(20), Theme.S(16)), Location = new Point(0, 0),
            };

            var title = new Label { Text = "Reinstall dependencies", AutoSize = true, Tag = Theme.AccentTag, Margin = new Padding(3, 0, 3, 4) };
            var sub = new Label
            {
                Text = "Choose which tools to download again. Each download is checked against its published checksum " +
                       "before it replaces the current copy.",
                AutoSize = true, MaximumSize = new Size(Theme.S(470), 0), Tag = Theme.HintTag, Margin = new Padding(3, 0, 3, 12),
            };
            root.Controls.Add(title);
            root.Controls.Add(sub);

            var card = new DarkGroupBox { Text = "Dependencies", AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
                                          Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Top, Margin = new Padding(3, 0, 3, 14) };
            var list = new TableLayoutPanel { ColumnCount = 1, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Location = new Point(Theme.S(14), Theme.S(30)) };
            DarkCheckBox Row(string name, string what, string status, string note = null)
            {
                var chk = new DarkCheckBox { Text = name + "  —  " + what, AutoSize = true, Checked = true, Margin = new Padding(3, 4, 3, 0) };
                var info = new Label
                {
                    Text = status + (note != null ? "\n" + note : ""), AutoSize = true, Tag = Theme.HintTag,
                    MaximumSize = new Size(Theme.S(420), 0), Margin = new Padding(Theme.S(47), 0, 3, 10),
                };
                list.Controls.Add(chk);
                list.Controls.Add(info);
                return chk;
            }
            ytdlpChk = Row("yt-dlp", "latest stable release, about 18 MB", Installed("yt-dlp", Deps.YtDlpPath));
            ffmpegChk = Row("ffmpeg + ffprobe", "about 100 MB", Installed("ffmpeg", Deps.FfmpegPath),
                            string.IsNullOrWhiteSpace(s.FfmpegPath) ? null
                                : "You've set your own ffmpeg location, so this copy is only used if that field is cleared.");
            denoChk = Row("Deno", "JavaScript runtime for YouTube, about 45 MB", Installed("deno", Deps.DenoPath));
            card.Controls.Add(list);
            root.Controls.Add(card);

            tips.SetToolTip(ytdlpChk, "Download the latest stable yt-dlp again, even if the installed one is current.");
            tips.SetToolTip(ffmpegChk, "Download the latest ffmpeg and ffprobe build from yt-dlp's FFmpeg-Builds.");
            tips.SetToolTip(denoChk, "Download the latest Deno release, the JavaScript runtime yt-dlp uses for YouTube.");

            var buttons = new FlowLayoutPanel { FlowDirection = FlowDirection.RightToLeft, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
                                                Anchor = AnchorStyles.Right, Margin = new Padding(0) };
            okBtn = new ModernButton { Text = "Reinstall selected", AutoSize = true, Tag = Theme.PrimaryTag, DialogResult = DialogResult.OK };
            var cancel = new ModernButton { Text = "Cancel", AutoSize = true, DialogResult = DialogResult.Cancel };
            var all = new ModernButton { Text = "Select all", AutoSize = true };
            all.Click += (o, e) =>
            {
                bool anyOff = !(YtDlp && Ffmpeg && Deno);
                ytdlpChk.Checked = ffmpegChk.Checked = denoChk.Checked = anyOff;
            };
            buttons.Controls.AddRange(new Control[] { okBtn, cancel, all });
            root.Controls.Add(buttons);

            void Refresh()
            {
                int n = (YtDlp ? 1 : 0) + (Ffmpeg ? 1 : 0) + (Deno ? 1 : 0);
                okBtn.Enabled = n > 0;
                okBtn.Text = n == 0 ? "Reinstall selected" : n == 3 ? "Reinstall all" : $"Reinstall {n} selected";
                all.Text = n == 3 ? "Select none" : "Select all";
            }
            ytdlpChk.CheckedChanged += (o, e) => Refresh();
            ffmpegChk.CheckedChanged += (o, e) => Refresh();
            denoChk.CheckedChanged += (o, e) => Refresh();
            Refresh();

            Controls.Add(root);
            AcceptButton = okBtn;
            CancelButton = cancel;
            AutoScaleDimensions = new SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;
            ResumeLayout(false);
            PerformLayout();
            Theme.Apply(this);
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            Theme.DarkTitleBar(this);
        }
    }
}
