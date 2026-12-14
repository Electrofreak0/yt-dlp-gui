using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace YtDlpGui
{
    /// <summary>Single-line box that reports multi-line pastes (a normal single-line box keeps only the first line).</summary>
    public class LinkTextBox : TextBox
    {
        const int WM_PASTE = 0x0302;
        public event Action<string[]> PasteLines;

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WM_PASTE && Clipboard.ContainsText())
            {
                var lines = Clipboard.GetText().Split(new[] { "\r\n", "\n", "\r" }, StringSplitOptions.None)
                                     .Select(l => l.Trim()).Where(l => l.Length > 0).ToArray();
                if (lines.Length > 1) { PasteLines?.Invoke(lines); return; }
            }
            base.WndProc(ref m);
        }
    }

    /// <summary>One link: its field and an optional file name on the left, its preview tile on the right.</summary>
    public class LinkRow : Control
    {
        public static int RowHeight => Theme.S(90);
        static int TileW => Theme.S(340);
        static int TileH => Theme.S(84);

        public readonly LinkTextBox Box;
        public readonly TextBox NameBox;
        readonly InputHost host, nameHost;
        const string NamePlaceholder = "File name (optional)";
        PreviewTile tile;
        CancellationTokenSource cts;
        string shownUrl;
        readonly System.Windows.Forms.Timer debounce = new System.Windows.Forms.Timer { Interval = 600 };

        public event EventHandler TextEdited, RemoveRequested, PreviewStateChanged;

        /// <summary>The preview for the current text hasn't finished yet (always false for text that isn't a link).</summary>
        public bool PreviewPending =>
            LinkPreview.LooksLikeUrl(Url) && (shownUrl != Url || tile == null || tile.Info == null || tile.Info.LengthPending);
        public event Action<LinkRow, string[]> PasteLines;
        public Func<(Settings settings, string exe)> Context;
        public ToolTip Tips;

        public string Url => Box.Text.Trim();
        /// <summary>The typed file name (not yet cleaned), or "".</summary>
        public string FileName => NameBox.Text.Trim();
        public PreviewInfo Info => tile?.Info;

        public LinkRow(string text, string placeholder)
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
            Margin = new Padding(0);
            Box = new LinkTextBox { BorderStyle = BorderStyle.None, ForeColor = Theme.Text, Font = Theme.UiFont, Text = text ?? "" };
            host = new InputHost(Box, Theme.Input, false);
            host.Controls.Add(Box);
            Controls.Add(host);
            NameBox = new TextBox { BorderStyle = BorderStyle.None, ForeColor = Theme.Text, Font = Theme.UiFont };
            nameHost = new InputHost(NameBox, Theme.Input, false);
            nameHost.Controls.Add(NameBox);
            Controls.Add(nameHost);
            Height = RowHeight;   // after the fields exist: resizing runs a layout pass
            Theme.Placeholder(Box, placeholder);
            Theme.Placeholder(NameBox, NamePlaceholder);
            nameHost.Visible = Url.Length > 0;   // the name field appears once the row has a link
            NameBox.TextChanged += (s, e) => Tips?.SetToolTip(NameBox, FileNames.Explain(NameBox.Text) ?? NameTip);
            NameBox.KeyDown += (s, e) =>
            {
                if (e.KeyCode != Keys.Enter) return;
                e.SuppressKeyPress = true;
                Parent?.SelectNextControl(NameBox, true, true, true, true);
            };

            Box.TextChanged += (s, e) =>
            {
                debounce.Stop(); debounce.Start();
                nameHost.Visible = Url.Length > 0;
                TextEdited?.Invoke(this, EventArgs.Empty); Invalidate();
                PreviewStateChanged?.Invoke(this, EventArgs.Empty);
            };
            Box.PasteLines += lines => PasteLines?.Invoke(this, lines);
            Box.KeyDown += (s, e) =>
            {
                if (e.KeyCode != Keys.Enter) return;
                e.SuppressKeyPress = true;
                UpdatePreview(false);
                Parent?.SelectNextControl(Box, true, true, true, true);   // Enter moves to the next link field
            };
            debounce.Tick += (s, e) => { debounce.Stop(); UpdatePreview(false); };
        }

        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            if (host == null) return;
            // link on top, file name under it, together centred beside the preview tile
            int hh = host.SingleLineHeight, gap = Theme.S(6), w = Math.Max(Theme.S(120), Width - TileW - Theme.S(12));
            int top = (Height - (2 * hh + gap)) / 2;
            host.SetBounds(0, top, w, hh);
            nameHost?.SetBounds(0, top + hh + gap, w, hh);
            tile?.SetBounds(Width - TileW, (Height - TileH) / 2, TileW, TileH);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Parent?.BackColor ?? Theme.Card);
            if (tile != null) return;
            // empty slot where the preview will appear
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var r = new RectangleF(Width - TileW + 0.5f, (Height - TileH) / 2f + 0.5f, TileW - 1.5f, TileH - 1.5f);
            using (var path = Theme.Rounded(r, Theme.S(9)))
            using (var p = new Pen(Theme.Border) { DashStyle = DashStyle.Dash })
                g.DrawPath(p, path);
            string msg = Url.Length == 0 ? "Preview appears here" : "Not a link";
            TextRenderer.DrawText(g, msg, Theme.UiFont, Rectangle.Round(r), Theme.Disabled,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        }

        /// <summary>Show the preview for the current text (re-fetch when <paramref name="force"/>).</summary>
        public void UpdatePreview(bool force)
        {
            string url = Url;
            if (!force && url == shownUrl) return;
            shownUrl = url;
            cts?.Cancel();
            if (tile != null) { Controls.Remove(tile); tile.Dispose(); tile = null; }
            if (!LinkPreview.LooksLikeUrl(url)) { Invalidate(); PreviewStateChanged?.Invoke(this, EventArgs.Empty); return; }

            var t = new PreviewTile(url);
            tile = t;
            t.RemoveRequested += (s, e) => RemoveRequested?.Invoke(this, EventArgs.Empty);
            Controls.Add(t);
            PerformLayout();
            Invalidate();
            PreviewStateChanged?.Invoke(this, EventArgs.Empty);
            const string help = "\nClick to open in your browser · × to remove this link";
            Tips?.SetToolTip(t, url + help);

            var token = (cts = new CancellationTokenSource()).Token;
            var (s, exe) = Context();
            Task.Run(() => LinkPreview.Fetch(url, s, exe, info =>
            {
                if (token.IsCancellationRequested || IsDisposed || !IsHandleCreated) return;
                try
                {
                    BeginInvoke(new Action(() =>
                    {
                        if (t.IsDisposed || token.IsCancellationRequested) return;
                        t.SetInfo(info);
                        // the name it gets if none is typed
                        if (!string.IsNullOrEmpty(info.Title))
                            Theme.Placeholder(NameBox, NamePlaceholder + "  ·  default: " + info.Title + (info.IsPlaylist ? " (each video's title)" : ""));
                        Tips?.SetToolTip(t, (info.Title != null ? info.Title + "\n" : "") + url + help);
                        PreviewStateChanged?.Invoke(this, EventArgs.Empty);
                    }));
                }
                catch (InvalidOperationException) { }   // row closed meanwhile
            }, token));
        }

        public void Cancel() => cts?.Cancel();

        public static string NameTip =
            "Optional: the file name for this link, without an extension (it's added automatically). " +
            "Leave empty to use the filename template from the Paths tab. For a playlist, each video is saved as " +
            "\"Name - 1\", \"Name - 2\" and so on.";

        protected override void Dispose(bool disposing)
        {
            if (disposing) { cts?.Cancel(); debounce.Dispose(); }
            base.Dispose(disposing);
        }
    }

    /// <summary>
    /// The list of links: one row per link, always ending with an empty row for the next one.
    /// Multi-line pastes become several rows; clearing a field or pressing × on its tile removes the row.
    /// </summary>
    public class LinkList : FlowLayoutPanel
    {
        public Func<(Settings settings, string exe)> Context;
        public ToolTip Tips;
        public string RowTip = "";
        public int MaxVisibleRows = 2;
        public event EventHandler RowsChanged;
        /// <summary>A row's preview started or finished.</summary>
        public event EventHandler PreviewStateChanged;

        /// <summary>
        /// Links whose kind (single video, playlist or channel) can't be told from the URL and whose preview hasn't
        /// finished yet. Their files' folder depends on it, so downloading waits for them.
        /// </summary>
        public int WaitingForPreview(Settings s) =>
            Rows.Count(r => r.PreviewPending && LinkPreview.IsListUrl(r.Url, s) == null);
        const string Placeholder = "Paste or type a link: video, playlist or channel";

        public LinkList()
        {
            FlowDirection = FlowDirection.TopDown;
            WrapContents = false;
            AutoScroll = true;
            // vertical scrolling only
            HorizontalScroll.Maximum = 0;
            HorizontalScroll.Visible = false;
            HorizontalScroll.Enabled = false;
            Margin = new Padding(0);
            Padding = new Padding(0);
            AddRow("", -1);
        }

        public IEnumerable<LinkRow> Rows => Controls.OfType<LinkRow>();
        public IEnumerable<string> Urls => Rows.Select(r => r.Url).Where(u => u.Length > 0);
        /// <summary>Each link with the file name typed for it and what its preview found out.</summary>
        public IEnumerable<LinkItem> Links(Settings s) => Rows.Where(r => r.Url.Length > 0).Select(r =>
        {
            var info = r.Info;
            bool known = info != null && !info.LengthPending && info.Error == null;
            return new LinkItem(r.Url, r.FileName)
            {
                IsList = known ? info.IsPlaylist : LinkPreview.IsListUrl(r.Url, s),
                NestedLists = LinkPreview.IsNestedChannel(r.Url),
                IsChannel = LinkPreview.IsYouTubeChannel(r.Url),
                Count = known && info.IsPlaylist ? info.Count : null,
            };
        });
        public bool AnyPlaylist => Rows.Any(r => r.Info?.IsPlaylist == true);

        /// <summary>Height that shows up to MaxVisibleRows rows (the rest scroll).</summary>
        public int DesiredHeight => Math.Max(1, Math.Min(Rows.Count(), MaxVisibleRows)) * LinkRow.RowHeight;

        LinkRow AddRow(string text, int index)
        {
            var row = new LinkRow(text, Placeholder) { Context = () => Context(), Tips = Tips };
            row.TextEdited += (s, e) => EnsureTrailingEmpty();
            row.RemoveRequested += (s, e) => RemoveRow(row);
            row.PreviewStateChanged += (s, e) => PreviewStateChanged?.Invoke(this, EventArgs.Empty);
            row.PasteLines += (r, lines) => InsertLines(r, lines);
            row.Box.LostFocus += (s, e) =>
            {
                // an emptied field that isn't the last one goes away
                if (row.Url.Length == 0 && Rows.LastOrDefault() != row && !row.IsDisposed) BeginInvoke(new Action(() => RemoveRow(row)));
            };
            if (!string.IsNullOrEmpty(RowTip)) Tips?.SetToolTip(row.Box, RowTip);
            Tips?.SetToolTip(row.NameBox, LinkRow.NameTip);
            row.Width = RowWidth;
            Controls.Add(row);
            if (index >= 0) Controls.SetChildIndex(row, index);
            if (text.Length > 0) row.UpdatePreview(false);
            RowsChanged?.Invoke(this, EventArgs.Empty);
            return row;
        }

        /// <summary>
        /// Row width from the panel's outer width (not ClientSize, which changes when the scrollbar appears),
        /// leaving room for the vertical scrollbar whenever the rows are taller than the panel. Rows that
        /// filled the full width would otherwise overflow once that scrollbar appears and add a horizontal one.
        /// </summary>
        int RowWidth => Math.Max(Theme.S(300), Width - (NeedsVerticalScroll ? SystemInformation.VerticalScrollBarWidth + Theme.S(6) : 0) - Theme.S(2));

        bool NeedsVerticalScroll
        {
            get
            {
                int content = Padding.Vertical;
                foreach (var r in Rows) content += r.Height + r.Margin.Vertical;
                return content > Height || Rows.Count() > MaxVisibleRows;
            }
        }

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        static extern bool ShowScrollBar(IntPtr hWnd, int wBar, bool bShow);

        /// <summary>Vertical scrolling only: make sure Windows never shows the horizontal bar.</summary>
        void HideHorizontalBar()
        {
            if (!IsHandleCreated) return;
            try { ShowScrollBar(Handle, 0 /* SB_HORZ */, false); } catch (Exception) { }
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            int w = RowWidth;
            foreach (var r in Rows) r.Width = w;
            HideHorizontalBar();
        }

        protected override void OnLayout(LayoutEventArgs levent)
        {
            int w = RowWidth;
            foreach (var r in Rows) if (r.Width != w) r.Width = w;
            base.OnLayout(levent);
            HideHorizontalBar();
        }

        void EnsureTrailingEmpty()
        {
            var rows = Rows.ToList();
            if (rows.Count == 0 || rows[rows.Count - 1].Url.Length > 0) { AddRow("", -1); return; }
            // keep only one empty row at the end
            for (int i = rows.Count - 2; i >= 0 && rows[i].Url.Length == 0 && !rows[i].Box.Focused; i--) RemoveRow(rows[i], false);
        }

        void RemoveRow(LinkRow row, bool ensure = true)
        {
            if (row.IsDisposed) return;
            if (Rows.Count() <= 1) { row.Box.Text = ""; row.UpdatePreview(false); return; }
            Controls.Remove(row);
            row.Dispose();
            if (ensure) EnsureTrailingEmpty();
            RowsChanged?.Invoke(this, EventArgs.Empty);
        }

        void InsertLines(LinkRow at, string[] lines)
        {
            int index = Controls.GetChildIndex(at);
            at.Box.Text = lines[0];
            at.UpdatePreview(false);
            for (int i = 1; i < lines.Length; i++) AddRow(lines[i], index + i);
            EnsureTrailingEmpty();
            ScrollControlIntoView(Rows.Last());
        }

        /// <summary>Add links (e.g. from the Paste button), filling the empty row first.</summary>
        public void AddLinks(IEnumerable<string> links)
        {
            var list = links.Select(l => l.Trim()).Where(l => l.Length > 0).ToArray();
            if (list.Length == 0) return;
            var empty = Rows.LastOrDefault(r => r.Url.Length == 0) ?? AddRow("", -1);
            InsertLines(empty, list);
        }

        /// <summary>Remove every link, leaving one empty row.</summary>
        public void ClearAll()
        {
            foreach (var r in Rows.ToList()) { Controls.Remove(r); r.Dispose(); }
            AddRow("", -1);
            RowsChanged?.Invoke(this, EventArgs.Empty);
        }

        public void RefreshAll() { foreach (var r in Rows) r.UpdatePreview(true); }
        public void CancelAll() { foreach (var r in Rows) r.Cancel(); }
    }
}
