using System;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;

namespace YtDlpGui
{
    /// <summary>
    /// Base for the Links and Output windows: dark themed, owned by the main window (they minimize and
    /// close with it), and closing one only hides it. Remembers its position in the settings.
    /// </summary>
    public class ToolWindow : Form
    {
        protected readonly TableLayoutPanel Root;
        protected readonly FlowLayoutPanel ButtonsLeft, ButtonsRight;
        public bool AppClosing;

        protected ToolWindow(string title, string heading, string hint)
        {
            Text = title + " — yt-dlp GUI";
            Font = Theme.UiFont;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            MinimizeBox = false;
            KeyPreview = true;
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch (Exception) { }

            SuspendLayout();
            Root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3, Padding = new Padding(16, 10, 16, 12) };
            Root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            Root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            Root.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            var head = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, WrapContents = false, Margin = new Padding(3, 0, 3, 8) };
            head.Controls.Add(new Label { Text = heading, AutoSize = true, Tag = Theme.AccentTag, Margin = new Padding(0, 0, 10, 0) });
            head.Controls.Add(new Label { Text = hint, AutoSize = true, Tag = Theme.HintTag, Margin = new Padding(0, 5, 0, 0) });
            Root.Controls.Add(head, 0, 0);

            var bar = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, AutoSize = true, Margin = new Padding(0, 10, 0, 0) };
            bar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            bar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            ButtonsLeft = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0), Anchor = AnchorStyles.Left };
            ButtonsRight = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0), Anchor = AnchorStyles.Right };
            bar.Controls.Add(ButtonsLeft, 0, 0);
            bar.Controls.Add(ButtonsRight, 1, 0);
            Root.Controls.Add(bar, 0, 2);
            Controls.Add(Root);
        }

        /// <summary>Call at the end of the subclass constructor.</summary>
        protected void Finish()
        {
            AutoScaleDimensions = new SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;
            ResumeLayout(false);
            PerformLayout();
            Theme.Apply(this);
        }

        protected ModernButton AddButton(FlowLayoutPanel where, string text, string tip, ToolTip tips, Action click, bool primary = false)
        {
            var b = new ModernButton { Text = text, AutoSize = true, Margin = new Padding(0, 0, Theme.S(8), 0), Tag = primary ? Theme.PrimaryTag : null };
            b.Click += (s, e) => click();
            if (tip != null) tips?.SetToolTip(b, tip);
            where.Controls.Add(b);
            return b;
        }

        protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); Theme.DarkTitleBar(this); }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            // closing just hides; the main window's buttons bring it back
            if (!AppClosing && e.CloseReason == CloseReason.UserClosing) { e.Cancel = true; Hide(); }
            base.OnFormClosing(e);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyCode == Keys.Escape) { e.Handled = true; Hide(); }
        }

        // ---------------------------------------------------------------- remembered position
        public string SaveBounds()
        {
            var b = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
            return string.Join(",", b.X, b.Y, b.Width, b.Height, Visible ? 1 : 0);
        }

        /// <summary>Restore "x,y,w,h,visible"; returns the saved visibility (null if nothing usable was saved).</summary>
        public bool? LoadBounds(string saved)
        {
            if (string.IsNullOrEmpty(saved)) return null;
            var p = saved.Split(',').Select(x => int.TryParse(x, NumberStyles.Integer, CultureInfo.InvariantCulture, out int v) ? v : (int?)null).ToArray();
            if (p.Length < 5 || p.Any(v => v == null)) return null;
            var r = new Rectangle(p[0].Value, p[1].Value, p[2].Value, p[3].Value);
            // only if it is still on a connected screen
            if (!Screen.AllScreens.Any(sc => sc.WorkingArea.IntersectsWith(new Rectangle(r.X, r.Y, Math.Min(r.Width, 200), 40)))) return null;
            Bounds = r;
            return p[4] == 1;
        }
    }

    /// <summary>Links window: the link rows with previews, Paste / Clear all, and a Download button.</summary>
    public class LinksWindow : ToolWindow
    {
        readonly Label count;

        public LinksWindow(LinkList links, ToolTip tips, Action download)
            : base("Links", "Links", "One row per link · preview on the right")
        {
            ClientSize = new Size(Theme.S(760), Theme.S(430));
            MinimumSize = new Size(Theme.S(640), Theme.S(260));

            var card = new DarkGroupBox { Text = "Links to download", Dock = DockStyle.Fill, Padding = new Padding(6) };
            links.Dock = DockStyle.Fill;
            links.MaxVisibleRows = int.MaxValue;
            card.Controls.Add(links);
            Root.Controls.Add(card, 0, 1);

            AddButton(ButtonsLeft, "Paste", "Paste link(s) from the clipboard. Several links (one per line) become several rows.", tips, () =>
            {
                if (Clipboard.ContainsText())
                    links.AddLinks(Clipboard.GetText().Split(new[] { "\r\n", "\n", "\r" }, StringSplitOptions.RemoveEmptyEntries));
            });
            AddButton(ButtonsLeft, "Clear all", "Remove every link from the list.", tips, () =>
            {
                if (!links.Urls.Any()) return;
                if (MessageBox.Show(this, "Remove all links from the list?", "yt-dlp GUI", MessageBoxButtons.YesNo,
                                    MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) == DialogResult.Yes)
                    links.ClearAll();
            });
            count = new Label { AutoSize = true, Tag = Theme.HintTag, Margin = new Padding(Theme.S(6), Theme.S(8), 0, 0) };
            ButtonsLeft.Controls.Add(count);
            downloadBtn = AddButton(ButtonsRight, "▶  Download", "Download every link in the list with the settings in the main window.", tips, download, primary: true);

            links.RowsChanged += (s, e) => UpdateCount(links);
            links.ControlAdded += (s, e) => UpdateCount(links);
            UpdateCount(links);
            Finish();
        }

        readonly ModernButton downloadBtn;
        int waiting;

        void UpdateCount(LinkList links)
        {
            int n = links.Urls.Count();
            count.Text = (n == 0 ? "No links yet" : n == 1 ? "1 link" : $"{n} links") +
                         (waiting > 0 ? $"  ·  waiting for {waiting} preview{(waiting == 1 ? "" : "s")} before downloading" : "");
        }

        /// <summary>Set by the main window: whether Download can be clicked, and how many previews it's waiting for.</summary>
        public void SetDownloadState(bool enabled, int waitingPreviews, LinkList links)
        {
            downloadBtn.Enabled = enabled;
            waiting = waitingPreviews;
            UpdateCount(links);
        }
    }

    /// <summary>Output window: messages from yt-dlp and this app, with Clear / Copy.</summary>
    public class OutputWindow : ToolWindow
    {
        public OutputWindow(RichTextBox log, ToolTip tips)
            : base("Output", "Output", "Messages from yt-dlp and this app")
        {
            ClientSize = new Size(Theme.S(760), Theme.S(330));
            MinimumSize = new Size(Theme.S(420), Theme.S(200));

            var card = new DarkGroupBox { Text = "Log", Dock = DockStyle.Fill, Padding = new Padding(6) };
            log.Dock = DockStyle.Fill;
            card.Controls.Add(log);
            Root.Controls.Add(card, 0, 1);

            AddButton(ButtonsLeft, "Clear", "Clear the messages shown here (the run log file is kept).", tips, () => log.Clear());
            AddButton(ButtonsLeft, "Copy all", "Copy every message to the clipboard.", tips, () =>
            {
                if (log.TextLength > 0) Clipboard.SetText(log.Text);
            });
            AddButton(ButtonsRight, "Open log file", "Open the full raw log of the last download in Notepad.", tips, () =>
            {
                var path = MainForm.RunLogPath;
                if (System.IO.File.Exists(path))
                    try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("notepad.exe", CommandBuilder.Quote(path))); } catch (Exception) { }
            });
            Finish();
        }
    }
}
