using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace YtDlpGui
{
    /// <summary>
    /// Modern dark theme with blue accents: layered surfaces instead of borders, rounded cards, pill tabs,
    /// toggle switches, rounded buttons and inputs, and Windows' own dark title bar / scroll bars.
    /// Standard WinForms controls can't be styled this far, so most of them are drawn by the classes below;
    /// Theme.Apply wraps text boxes in rounded hosts and styles everything else after the window is built.
    /// </summary>
    public static class Theme
    {
        // ---------------------------------------------------------------- palette (layered surfaces)
        public static readonly Color Bg = Color.FromArgb(15, 17, 21);           // window, tab pages
        public static readonly Color Card = Color.FromArgb(24, 27, 33);         // cards / sections
        public static readonly Color Input = Color.FromArgb(33, 37, 45);        // fields, secondary buttons
        public static readonly Color InputHover = Color.FromArgb(40, 45, 54);
        public static readonly Color Border = Color.FromArgb(46, 51, 61);
        public static readonly Color BorderHover = Color.FromArgb(70, 77, 90);
        public static readonly Color Text = Color.FromArgb(232, 234, 238);
        public static readonly Color Muted = Color.FromArgb(139, 147, 161);
        public static readonly Color Disabled = Color.FromArgb(84, 90, 102);
        public static readonly Color Accent = Color.FromArgb(76, 141, 255);     // blue
        public static readonly Color AccentHover = Color.FromArgb(106, 161, 255);
        public static readonly Color AccentDown = Color.FromArgb(54, 117, 228);
        public static readonly Color AccentText = Color.FromArgb(138, 180, 255);
        public static readonly Color AccentSoft = Blend(Accent, Bg, 0.18);      // selected tab pill
        public static readonly Color LogBg = Color.FromArgb(11, 12, 15);
        public static readonly Color Error = Color.FromArgb(255, 116, 116);

        // legacy names used elsewhere
        public static Color Surface => Card;
        public static Color ButtonBg => Input;
        public static Color ButtonHover => InputHover;

        public const string HintTag = "hint", AccentTag = "accent", PrimaryTag = "primary", TitleTag = "title";

        public static Color Blend(Color a, Color b, double t) => Color.FromArgb(
            (int)(a.R * t + b.R * (1 - t)), (int)(a.G * t + b.G * (1 - t)), (int)(a.B * t + b.B * (1 - t)));

        // ---------------------------------------------------------------- fonts
        public static readonly Font UiFont = MakeFont(9.75f, FontStyle.Regular, "Segoe UI Variable Text", "Segoe UI");
        public static readonly Font UiSemibold = MakeFont(9.75f, FontStyle.Regular, "Segoe UI Variable Text Semibold", "Segoe UI Semibold");
        public static readonly Font SectionFont = MakeFont(8.25f, FontStyle.Regular, "Segoe UI Variable Small Semibol", "Segoe UI Semibold");
        public static readonly Font TitleFont = MakeFont(17f, FontStyle.Regular, "Segoe UI Variable Display Semib", "Segoe UI Semibold");
        public static readonly Font StepFont = MakeFont(11f, FontStyle.Regular, "Segoe UI Variable Text Semibold", "Segoe UI Semibold");
        public static readonly Font MonoFont = MakeFont(9.5f, FontStyle.Regular, "Cascadia Mono", "Consolas");

        static Font MakeFont(float size, FontStyle style, params string[] families)
        {
            using var installed = new InstalledFontCollection();
            foreach (var name in families)
            {
                var fam = installed.Families.FirstOrDefault(f => f.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
                if (fam != null) return new Font(fam, size, style);
            }
            return new Font(SystemFonts.MessageBoxFont.FontFamily, size, families[families.Length - 1].Contains("Semibold") ? FontStyle.Bold : style);
        }

        // ---------------------------------------------------------------- DPI
        static readonly float Dpi = ReadDpi();
        static float ReadDpi()
        {
            try { using var g = Graphics.FromHwnd(IntPtr.Zero); return g.DpiX; } catch (Exception) { return 96f; }
        }
        public static int S(int px) => (int)Math.Round(px * Dpi / 96.0);
        public static int Scale(Control c, int px) => S(px);

        // ---------------------------------------------------------------- apply
        public static void Apply(Control c)
        {
            switch (c)
            {
                case Form f:
                    f.BackColor = Bg; f.ForeColor = Text;
                    break;
                case TabPage p:
                    p.UseVisualStyleBackColor = false; p.BackColor = Bg; p.ForeColor = Text;
                    p.Font = UiFont;   // the tab strip uses semibold; page content uses the normal font
                    break;
                case DarkGroupBox g:
                    g.BackColor = Card;
                    g.Padding = new Padding(S(14), S(14), S(14), S(12));
                    break;
                case ModernButton b:
                    b.Padding = new Padding(S(12), S(3), S(12), S(3));
                    b.MinimumSize = new Size(0, S(32));
                    break;
                case RichTextBox r:
                    r.BackColor = LogBg; r.ForeColor = Text; r.BorderStyle = BorderStyle.None; r.Font = MonoFont;
                    DarkScrollbars(r);
                    Wrap(r, LogBg, multiline: true);
                    break;
                case TextBox t:
                    t.ForeColor = Text; t.BorderStyle = BorderStyle.None;
                    DarkScrollbars(t);
                    Wrap(t, Input, t.Multiline);
                    break;
                case ComboBox cb:
                    StyleCombo(cb);
                    break;
                case Label l:
                    l.ForeColor = Equals(l.Tag, HintTag) ? Muted : Equals(l.Tag, AccentTag) ? AccentText : Text;
                    if (Equals(l.Tag, TitleTag)) l.Font = TitleFont;
                    else if (Equals(l.Tag, AccentTag)) l.Font = StepFont;
                    break;
                case ScrollableControl sc when sc.AutoScroll:
                    DarkScrollbars(sc);
                    break;
                case StatusStrip ss:
                    ss.Renderer = new DarkStripRenderer();
                    ss.BackColor = Bg; ss.ForeColor = Muted;
                    ss.Padding = new Padding(S(12), S(2), S(12), S(4));
                    foreach (ToolStripItem i in ss.Items) i.ForeColor = Muted;
                    break;
            }
            foreach (Control child in c.Controls.Cast<Control>().ToArray())
                if (!(child is InputHost)) Apply(child);
        }

        /// <summary>Put a text box inside a rounded host that takes its place in the layout.</summary>
        static void Wrap(Control inner, Color fill, bool multiline)
        {
            var parent = inner.Parent;
            if (parent == null || parent is InputHost) return;
            int index = parent.Controls.GetChildIndex(inner);
            var tlp = parent as TableLayoutPanel;
            TableLayoutPanelCellPosition cell = default;
            int colSpan = 1, rowSpan = 1;
            if (tlp != null) { cell = tlp.GetCellPosition(inner); colSpan = tlp.GetColumnSpan(inner); rowSpan = tlp.GetRowSpan(inner); }
            var flow = parent as FlowLayoutPanel;
            bool breakAfter = flow != null && flow.GetFlowBreak(inner);

            var dock = inner.Dock;
            var host = new InputHost(inner, fill, multiline) { Margin = inner.Margin };
            // Anchor must be set before Dock: assigning Anchor clears Dock
            if (dock == DockStyle.None) host.Anchor = inner.Anchor; else host.Dock = dock;
            host.Size = new Size(inner.Width + host.Padding.Horizontal, multiline ? inner.Height : host.SingleLineHeight);
            parent.SuspendLayout();
            parent.Controls.Remove(inner);
            host.Controls.Add(inner);
            parent.Controls.Add(host);
            parent.Controls.SetChildIndex(host, index);
            if (tlp != null)
            {
                tlp.SetCellPosition(host, cell);
                tlp.SetColumnSpan(host, colSpan); tlp.SetRowSpan(host, rowSpan);
            }
            if (flow != null) flow.SetFlowBreak(host, breakAfter);
            parent.ResumeLayout(true);
        }

        static void StyleCombo(ComboBox cb)
        {
            cb.FlatStyle = FlatStyle.Flat;
            cb.BackColor = Input;
            cb.ForeColor = Text;
            cb.DrawMode = DrawMode.OwnerDrawFixed;
            cb.ItemHeight = Math.Max(cb.ItemHeight, cb.Font.Height + 4);
            cb.DrawItem -= DrawComboItem;
            cb.DrawItem += DrawComboItem;
            if (cb.IsHandleCreated) SetTheme(cb, "DarkMode_CFD"); else cb.HandleCreated += (s, e) => SetTheme(cb, "DarkMode_CFD");
        }

        static void DrawComboItem(object sender, DrawItemEventArgs e)
        {
            var cb = (ComboBox)sender;
            bool editPart = (e.State & DrawItemState.ComboBoxEdit) != 0;
            bool selected = (e.State & DrawItemState.Selected) != 0 && !editPart;
            using (var bg = new SolidBrush(Input)) e.Graphics.FillRectangle(bg, e.Bounds);
            if (selected)
            {
                var r = Rectangle.Inflate(e.Bounds, -S(3), -S(1));
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                using var path = Rounded(r, S(4));
                using var b = new SolidBrush(Accent);
                e.Graphics.FillPath(b, path);
            }
            if (e.Index >= 0)
            {
                var text = cb.GetItemText(cb.Items[e.Index]);
                var fg = !cb.Enabled ? Disabled : selected ? Color.White : Text;
                var tr = new Rectangle(e.Bounds.X + S(9), e.Bounds.Y, e.Bounds.Width - S(9), e.Bounds.Height);
                TextRenderer.DrawText(e.Graphics, text, cb.Font, tr, fg,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            }
        }

        public static GraphicsPath Rounded(RectangleF r, float radius)
        {
            var p = new GraphicsPath();
            float d = Math.Min(radius * 2, Math.Min(r.Width, r.Height));
            if (d <= 1) { p.AddRectangle(r); return p; }
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        /// <summary>Fill the area outside a rounded rectangle with the parent's colour (rounded corners on square windows).</summary>
        public static void ClearCorners(Graphics g, Control c, Rectangle r, float radius)
        {
            var parentColor = c.Parent?.BackColor ?? Bg;
            using var path = Rounded(new RectangleF(r.X - 0.5f, r.Y - 0.5f, r.Width, r.Height), radius);
            using var outside = new Region(new Rectangle(r.X - 1, r.Y - 1, r.Width + 2, r.Height + 2));
            outside.Exclude(path);
            using var b = new SolidBrush(parentColor);
            g.FillRegion(b, outside);
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, string lParam);

        /// <summary>Grey placeholder text shown while a text box is empty (Windows cue banner).</summary>
        public static void Placeholder(TextBox box, string text)
        {
            void Set() { try { SendMessage(box.Handle, 0x1501 /* EM_SETCUEBANNER */, (IntPtr)1, text); } catch (Exception) { } }
            if (box.IsHandleCreated) Set(); else box.HandleCreated += (s, e) => Set();
        }

        // ---------------------------------------------------------------- tooltips
        /// <summary>Tooltip drawn in the theme: dark card, light text, wrapped to a comfortable width.</summary>
        public static ToolTip CreateToolTip()
        {
            var tt = new ToolTip { OwnerDraw = true, InitialDelay = 450, ReshowDelay = 120, AutoPopDelay = 20000, UseFading = true };
            const TextFormatFlags flags = TextFormatFlags.WordBreak | TextFormatFlags.Left | TextFormatFlags.Top | TextFormatFlags.NoPrefix;
            tt.Popup += (s, e) =>
            {
                var text = tt.GetToolTip(e.AssociatedControl);
                var size = TextRenderer.MeasureText(text, UiFont, new Size(S(340), int.MaxValue), flags);
                e.ToolTipSize = new Size(size.Width + S(22), size.Height + S(14));
            };
            tt.Draw += (s, e) =>
            {
                var g = e.Graphics;
                using (var b = new SolidBrush(Card)) g.FillRectangle(b, e.Bounds);
                using (var p = new Pen(Border)) g.DrawRectangle(p, 0, 0, e.Bounds.Width - 1, e.Bounds.Height - 1);
                using (var a = new SolidBrush(Accent)) g.FillRectangle(a, 0, 0, S(3), e.Bounds.Height);   // blue accent edge
                var r = new Rectangle(S(12), S(7), e.Bounds.Width - S(20), e.Bounds.Height - S(10));
                TextRenderer.DrawText(g, e.ToolTipText, UiFont, r, Text, flags);
            };
            return tt;
        }

        /// <summary>Text boxes are wrapped in rounded hosts after the tips are set; give each host its text box's tip.</summary>
        public static void ShareTipsWithHosts(ToolTip tt, Control root)
        {
            foreach (Control c in root.Controls)
            {
                if (c is InputHost h) { var t = tt.GetToolTip(h.Inner); if (!string.IsNullOrEmpty(t)) tt.SetToolTip(h, t); }
                ShareTipsWithHosts(tt, c);
            }
        }

        // ---------------------------------------------------------------- Windows dark mode
        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);
        [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)] static extern int SetWindowTheme(IntPtr hwnd, string app, string idList);
        [DllImport("uxtheme.dll", EntryPoint = "#135")] static extern int SetPreferredAppMode(int mode);   // Windows 10 1903+
        [DllImport("uxtheme.dll", EntryPoint = "#136")] static extern void FlushMenuThemes();

        static bool IsWin10_1903OrLater =>
            Environment.OSVersion.Platform == PlatformID.Win32NT && Environment.OSVersion.Version.Major >= 10 &&
            Environment.OSVersion.Version.Build >= 18362;

        public static void EnableDarkMode()
        {
            if (!IsWin10_1903OrLater) return;
            try { SetPreferredAppMode(1 /* AllowDark */); FlushMenuThemes(); } catch (Exception) { }
        }

        /// <summary>Dark title bar, title-bar colour matching the window, and rounded window corners (Windows 11).</summary>
        public static void DarkTitleBar(Form f)
        {
            if (Environment.OSVersion.Platform != PlatformID.Win32NT) return;
            try
            {
                int on = 1;
                if (DwmSetWindowAttribute(f.Handle, 20, ref on, 4) != 0) DwmSetWindowAttribute(f.Handle, 19, ref on, 4);
                int caption = ColorTranslator.ToWin32(Bg);
                DwmSetWindowAttribute(f.Handle, 35, ref caption, 4);          // DWMWA_CAPTION_COLOR
                int border = ColorTranslator.ToWin32(Border);
                DwmSetWindowAttribute(f.Handle, 34, ref border, 4);           // DWMWA_BORDER_COLOR
                int round = 2;
                DwmSetWindowAttribute(f.Handle, 33, ref round, 4);            // DWMWA_WINDOW_CORNER_PREFERENCE = round
            }
            catch (Exception) { }
        }

        public static void DarkScrollbars(Control c)
        {
            if (c.IsHandleCreated) SetTheme(c, "DarkMode_Explorer"); else c.HandleCreated += (s, e) => SetTheme(c, "DarkMode_Explorer");
        }

        static void SetTheme(Control c, string theme)
        {
            if (!IsWin10_1903OrLater) return;
            try { SetWindowTheme(c.Handle, theme, null); } catch (Exception) { }
        }

        internal static void SetDoubleBuffered(Control c) =>
            typeof(Control).GetProperty("DoubleBuffered", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)?
                .SetValue(c, true, null);
    }

    // ==================================================================== drawn controls

    /// <summary>Rounded field around a borderless text box; outline turns blue while focused.</summary>
    public class InputHost : Panel
    {
        public readonly Control Inner;
        readonly bool multiline;
        readonly Color fill;
        bool hover;

        public InputHost(Control inner, Color fill, bool multiline)
        {
            Inner = inner; this.fill = fill; this.multiline = multiline;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
            BackColor = fill;
            inner.BackColor = fill;
            inner.Dock = DockStyle.None;
            inner.Anchor = AnchorStyles.None;
            inner.Margin = Padding.Empty;
            Padding = multiline ? new Padding(Theme.S(10), Theme.S(8), Theme.S(4), Theme.S(6)) : new Padding(Theme.S(10), 0, Theme.S(10), 0);
            inner.GotFocus += (s, e) => Invalidate();
            inner.LostFocus += (s, e) => Invalidate();
            inner.EnabledChanged += (s, e) => { inner.BackColor = inner.Enabled ? fill : Theme.Card; Invalidate(); };
            inner.MouseEnter += (s, e) => { hover = true; Invalidate(); };
            inner.MouseLeave += (s, e) => { hover = false; Invalidate(); };
            Cursor = Cursors.IBeam;
        }

        public int SingleLineHeight => Math.Max(Theme.S(30), Inner.PreferredSize.Height + Theme.S(12));

        public override Size GetPreferredSize(Size proposedSize) =>
            multiline ? base.GetPreferredSize(proposedSize) : new Size(Width, SingleLineHeight);

        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            if (multiline)
                Inner.SetBounds(Padding.Left, Padding.Top, Math.Max(1, Width - Padding.Horizontal), Math.Max(1, Height - Padding.Vertical));
            else
                Inner.SetBounds(Padding.Left, (Height - Inner.Height) / 2 + 1, Math.Max(1, Width - Padding.Horizontal), Inner.Height);
        }

        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); hover = true; Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hover = false; Invalidate(); }
        protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); if (Inner.Enabled) Inner.Focus(); }
        protected override void OnEnabledChanged(EventArgs e) { base.OnEnabledChanged(e); BackColor = Enabled ? fill : Theme.Card; Invalidate(); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Parent?.BackColor ?? Theme.Bg);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var r = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
            float rad = Theme.S(multiline ? 8 : 7);
            bool focused = Inner.Focused || Inner.ContainsFocus;
            using (var path = Theme.Rounded(r, rad))
            {
                using (var b = new SolidBrush(Enabled ? fill : Theme.Card)) g.FillPath(b, path);
                Color edge = !Enabled ? Theme.Border : focused ? Theme.Accent : hover ? Theme.BorderHover : Theme.Border;
                using var p = new Pen(edge, focused ? 1.6f : 1f);
                g.DrawPath(p, path);
            }
        }
    }

    /// <summary>Pill tabs on the window background; the selected tab is a soft blue pill.</summary>
    public class DarkTabControl : TabControl
    {
        int hot = -1;
        public DarkTabControl()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.ResizeRedraw, true);
            Padding = new Point(Theme.S(16), Theme.S(8));
            Font = Theme.UiSemibold;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            int h = -1;
            for (int i = 0; i < TabCount; i++) if (GetTabRect(i).Contains(e.Location)) h = i;
            if (h != hot) { hot = h; Invalidate(); }
        }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hot = -1; Invalidate(); }
        protected override void OnSelectedIndexChanged(EventArgs e) { base.OnSelectedIndexChanged(e); Invalidate(); }

        // pages fill the area under the strip edge-to-edge (no 3-D border)
        public override Rectangle DisplayRectangle
        {
            get
            {
                var r = base.DisplayRectangle;
                int top = TabCount > 0 ? GetTabRect(0).Bottom + Theme.S(8) : r.Top;
                return new Rectangle(0, top, Width, Math.Max(0, Height - top));
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Theme.Bg);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            for (int i = 0; i < TabCount; i++)
            {
                var r = GetTabRect(i);
                r.Inflate(-Theme.S(2), -Theme.S(1));
                bool sel = i == SelectedIndex;
                if (sel || i == hot)
                {
                    using var path = Theme.Rounded(r, r.Height / 2f);
                    using var b = new SolidBrush(sel ? Theme.AccentSoft : Theme.Card);
                    g.FillPath(b, path);
                }
                TextRenderer.DrawText(g, TabPages[i].Text, Font, r, sel ? Theme.AccentText : i == hot ? Theme.Text : Theme.Muted,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            }
            // hairline under the strip
            if (TabCount > 0)
                using (var p = new Pen(Theme.Border)) g.DrawLine(p, 0, GetTabRect(0).Bottom + Theme.S(4), Width, GetTabRect(0).Bottom + Theme.S(4));
        }
    }

    /// <summary>Card: rounded, slightly lighter surface with a small uppercase title.</summary>
    public class DarkGroupBox : GroupBox
    {
        public DarkGroupBox()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
            Font = Theme.SectionFont;
        }

        protected override void OnControlAdded(ControlEventArgs e)
        {
            base.OnControlAdded(e);
            e.Control.Font = Theme.UiFont;   // children keep the normal UI font; only the title is small caps
        }

        protected override void OnEnabledChanged(EventArgs e) { base.OnEnabledChanged(e); Invalidate(); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Parent?.BackColor ?? Theme.Bg);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var path = Theme.Rounded(new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f), Theme.S(10)))
            {
                using (var b = new SolidBrush(BackColor)) g.FillPath(b, path);
                using var p = new Pen(Theme.Blend(Theme.Border, BackColor, 0.55));
                g.DrawPath(p, path);
            }
            string title = (Text ?? "").ToUpperInvariant();
            TextRenderer.DrawText(g, title, Font, new Point(Padding.Left - Theme.S(1), Theme.S(9)),
                Enabled ? Theme.Muted : Theme.Disabled, TextFormatFlags.NoPrefix);
        }
    }

    /// <summary>Rounded button. Tag = Theme.PrimaryTag gives the filled blue style.</summary>
    public class ModernButton : Button
    {
        bool hover, down;
        public ModernButton()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
            FlatStyle = FlatStyle.Flat;
            FlatAppearance.BorderSize = 0;
            Cursor = Cursors.Hand;
        }

        bool Primary => Equals(Tag, Theme.PrimaryTag);

        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); hover = true; Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hover = false; down = false; Invalidate(); }
        protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); down = true; Invalidate(); }
        protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); down = false; Invalidate(); }
        protected override void OnEnabledChanged(EventArgs e) { base.OnEnabledChanged(e); Invalidate(); }

        public override Size GetPreferredSize(Size proposedSize)
        {
            var ts = TextRenderer.MeasureText(Text, Font);
            return new Size(Math.Max(ts.Width + Padding.Horizontal + Theme.S(8), MinimumSize.Width),
                            Math.Max(ts.Height + Padding.Vertical + Theme.S(10), MinimumSize.Height));
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Parent?.BackColor ?? Theme.Bg);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Color fill, fg;
            if (!Enabled) { fill = Primary ? Theme.Blend(Theme.Accent, Theme.Bg, 0.35) : Theme.Blend(Theme.Input, Theme.Bg, 0.6); fg = Primary ? Theme.Muted : Theme.Disabled; }
            else if (Primary) { fill = down ? Theme.AccentDown : hover ? Theme.AccentHover : Theme.Accent; fg = Color.White; }
            else { fill = down ? Theme.Border : hover ? Theme.InputHover : Theme.Input; fg = Theme.Text; }
            var r = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
            using (var path = Theme.Rounded(r, Theme.S(8)))
            {
                using (var b = new SolidBrush(fill)) g.FillPath(b, path);
                if (!Primary && Enabled)
                    using (var p = new Pen(hover ? Theme.BorderHover : Theme.Border)) g.DrawPath(p, path);
                if (Focused && ShowFocusCues)
                    using (var p = new Pen(Theme.AccentText, 1.5f)) g.DrawPath(p, path);
            }
            TextRenderer.DrawText(g, Text, Font, ClientRectangle, fg,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
        }
    }

    /// <summary>Check box drawn as a toggle switch.</summary>
    public class DarkCheckBox : CheckBox
    {
        bool hover;
        float knob;                                   // 0 = off, 1 = on (animated)
        readonly Timer anim = new Timer { Interval = 12 };

        public DarkCheckBox()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.ResizeRedraw, true);
            Cursor = Cursors.Hand;
            anim.Tick += (s, e) =>
            {
                float target = Checked ? 1 : 0;
                knob += Math.Sign(target - knob) * 0.2f;
                if (Math.Abs(knob - target) < 0.2f) { knob = target; anim.Stop(); }
                Invalidate();
            };
        }

        protected override void OnCheckedChanged(EventArgs e)
        {
            base.OnCheckedChanged(e);
            if (IsHandleCreated && Visible) anim.Start(); else knob = Checked ? 1 : 0;
        }
        protected override void OnCreateControl() { base.OnCreateControl(); knob = Checked ? 1 : 0; }
        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); hover = true; Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hover = false; Invalidate(); }
        protected override void OnEnabledChanged(EventArgs e) { base.OnEnabledChanged(e); Invalidate(); }
        protected override void Dispose(bool disposing) { if (disposing) anim.Dispose(); base.Dispose(disposing); }

        static int TrackW => Theme.S(34);
        static int TrackH => Theme.S(18);

        public override Size GetPreferredSize(Size proposedSize)
        {
            var ts = TextRenderer.MeasureText(Text, Font);
            return new Size(TrackW + Theme.S(10) + ts.Width, Math.Max(TrackH, ts.Height) + Theme.S(8));
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(BackColor);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var track = new RectangleF(0.5f, (Height - TrackH) / 2f, TrackW - 1, TrackH - 1);
            Color on = Enabled ? (hover ? Theme.AccentHover : Theme.Accent) : Theme.Blend(Theme.Accent, Theme.Card, 0.35);
            Color off = Enabled ? (hover ? Theme.BorderHover : Theme.Border) : Theme.Input;
            Color trackColor = Theme.Blend(on, off, knob);
            using (var path = Theme.Rounded(track, TrackH / 2f))
            using (var b = new SolidBrush(trackColor)) g.FillPath(b, path);
            float d = TrackH - Theme.S(6);
            float x = track.X + Theme.S(3) + knob * (TrackW - Theme.S(6) - d);
            using (var b = new SolidBrush(Enabled ? Color.White : Theme.Muted))
                g.FillEllipse(b, x, track.Y + (TrackH - d) / 2f - 0.5f, d, d);
            var tr = new Rectangle(TrackW + Theme.S(10), 0, Width - TrackW - Theme.S(10), Height);
            TextRenderer.DrawText(g, Text, Font, tr, Enabled ? Theme.Text : Theme.Disabled,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
        }

        internal static GraphicsPath Rounded(Rectangle r, int radius) => Theme.Rounded(r, radius);
    }

    /// <summary>Radio button: ring that fills with a blue dot when selected.</summary>
    public class DarkRadioButton : RadioButton
    {
        bool hover;
        public DarkRadioButton()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.ResizeRedraw, true);
            Cursor = Cursors.Hand;
        }

        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); hover = true; Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hover = false; Invalidate(); }
        protected override void OnEnabledChanged(EventArgs e) { base.OnEnabledChanged(e); Invalidate(); }

        public override Size GetPreferredSize(Size proposedSize)
        {
            var ts = TextRenderer.MeasureText(Text, Font);
            int box = Theme.S(18);
            return new Size(box + Theme.S(8) + ts.Width, Math.Max(box, ts.Height) + Theme.S(8));
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(BackColor);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            float s = Theme.S(18);
            var c = new RectangleF(1, (Height - s) / 2f, s - 2, s - 2);
            if (Checked)
            {
                using (var b = new SolidBrush(Enabled ? Theme.Accent : Theme.Disabled)) g.FillEllipse(b, c);
                float d = s * 0.38f;
                using var w = new SolidBrush(Color.White);
                g.FillEllipse(w, c.X + (c.Width - d) / 2, c.Y + (c.Height - d) / 2, d, d);
            }
            else
            {
                using (var b = new SolidBrush(Enabled ? Theme.Input : Theme.Card)) g.FillEllipse(b, c);
                using var p = new Pen(hover && Enabled ? Theme.Accent : Theme.BorderHover, 1.4f);
                g.DrawEllipse(p, c);
            }
            var tr = new Rectangle((int)s + Theme.S(8), 0, Width - (int)s - Theme.S(8), Height);
            TextRenderer.DrawText(g, Text, Font, tr, Enabled ? Theme.Text : Theme.Disabled,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
        }
    }

    /// <summary>
    /// Combo box whose closed state is drawn here: rounded field, chevron, blue outline when focused/open.
    /// The drop-down items are owner-drawn by Theme (rounded blue highlight).
    /// </summary>
    public class DarkComboBox : ComboBox
    {
        const int WM_PAINT = 0x000F;
        bool hover, dropped;

        public DarkComboBox()
        {
            MouseEnter += (s, e) => { hover = true; Invalidate(); };
            MouseLeave += (s, e) => { hover = false; Invalidate(); };
            GotFocus += (s, e) => Invalidate();
            LostFocus += (s, e) => Invalidate();
            DropDown += (s, e) => { dropped = true; Invalidate(); };
            DropDownClosed += (s, e) => { dropped = false; Invalidate(); };
            EnabledChanged += (s, e) => Invalidate();
            SelectedIndexChanged += (s, e) => Invalidate();
            Cursor = Cursors.Hand;
        }

        const int WM_NCPAINT = 0x0085;
        [DllImport("user32.dll")] static extern IntPtr GetWindowDC(IntPtr hWnd);
        [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr hWnd, out RECT r);
        [DllImport("user32.dll")] static extern IntPtr BeginPaint(IntPtr hWnd, out PAINTSTRUCT ps);
        [DllImport("user32.dll")] static extern bool EndPaint(IntPtr hWnd, ref PAINTSTRUCT ps);
        [StructLayout(LayoutKind.Sequential)] struct RECT { public int Left, Top, Right, Bottom; }
        [StructLayout(LayoutKind.Sequential)] struct PAINTSTRUCT
        {
            public IntPtr hdc; public bool fErase; public RECT rcPaint; public bool fRestore; public bool fIncUpdate;
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 32)] public byte[] rgbReserved;
        }

        protected override void WndProc(ref Message m)
        {
            // Non-editable: Windows draws nothing; we paint the whole window, frame included.
            if (DropDownStyle == ComboBoxStyle.DropDownList && IsHandleCreated && (m.Msg == WM_PAINT || m.Msg == WM_NCPAINT))
            {
                try
                {
                    if (m.Msg == WM_PAINT) { BeginPaint(Handle, out var ps); EndPaint(Handle, ref ps); }
                    PaintWindow();
                    m.Result = IntPtr.Zero;
                    return;
                }
                catch (Exception) { /* fall back to normal painting below */ }
            }
            base.WndProc(ref m);
            if (m.Msg == WM_PAINT && IsHandleCreated) using (var g = Graphics.FromHwnd(Handle)) PaintOver(g, ClientRectangle);
        }

        void PaintWindow()
        {
            if (!GetWindowRect(Handle, out var wr)) return;
            int w = wr.Right - wr.Left, h = wr.Bottom - wr.Top;
            if (w <= 0 || h <= 0) return;
            IntPtr dc = GetWindowDC(Handle);
            if (dc == IntPtr.Zero) return;
            try
            {
                using var bmp = new Bitmap(w, h);
                using (var bg = Graphics.FromImage(bmp)) PaintOver(bg, new Rectangle(0, 0, w, h));
                using var g = Graphics.FromHdc(dc);
                g.DrawImageUnscaled(bmp, 0, 0);
            }
            finally { ReleaseDC(Handle, dc); }
        }

        void PaintOver(Graphics g, Rectangle r)
        {
            if (r.Width <= 0 || r.Height <= 0) return;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            int btnW = Theme.S(28);
            var btn = new Rectangle(r.Right - btnW, r.Top, btnW, r.Height);
            Color fill = Enabled ? (hover || dropped ? Theme.InputHover : Theme.Input) : Theme.Card;
            bool focus = Enabled && (Focused || dropped || ContainsFocus);
            float rad = Theme.S(7);

            if (DropDownStyle == ComboBoxStyle.DropDownList)
            {
                using (var b = new SolidBrush(Parent?.BackColor ?? Theme.Bg)) g.FillRectangle(b, r);
                using (var path = Theme.Rounded(new RectangleF(0.5f, 0.5f, r.Width - 1.5f, r.Height - 1.5f), rad))
                using (var b = new SolidBrush(fill)) g.FillPath(b, path);
                var tr = new Rectangle(r.X + Theme.S(10), r.Y, r.Width - btnW - Theme.S(12), r.Height);
                TextRenderer.DrawText(g, Text, Font, tr, Enabled ? Theme.Text : Theme.Disabled,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            }
            else
            {
                // editable: the text box is a child window; repaint the frame and button area
                using (var p = new Pen(fill, Theme.S(3))) g.DrawRectangle(p, r.X + 1, r.Y + 1, r.Width - 3, r.Height - 3);
                using (var b = new SolidBrush(fill)) g.FillRectangle(b, btn.X, btn.Y + 1, btn.Width - 1, btn.Height - 2);
                Theme.ClearCorners(g, this, r, rad);
            }

            DrawChevron(g, btn, Enabled ? (hover || dropped ? Theme.Text : Theme.Muted) : Theme.Disabled, dropped);
            using (var path = Theme.Rounded(new RectangleF(0.5f, 0.5f, r.Width - 1.5f, r.Height - 1.5f), rad))
            using (var p = new Pen(focus ? Theme.Accent : hover && Enabled ? Theme.BorderHover : Theme.Border, focus ? 1.6f : 1f))
                g.DrawPath(p, path);
        }

        static void DrawChevron(Graphics g, Rectangle btn, Color c, bool up)
        {
            float cx = btn.X + btn.Width / 2f - Theme.S(2), cy = btn.Y + btn.Height / 2f, w = Theme.S(4);
            float dy = up ? -w / 2 : w / 2;
            using var p = new Pen(c, 1.6f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
            g.DrawLines(p, new[] { new PointF(cx - w, cy - dy), new PointF(cx, cy + dy), new PointF(cx + w, cy - dy) });
        }
    }

    /// <summary>Slim rounded progress bar with a blue gradient and a gliding segment for "busy".</summary>
    public class FlatProgressBar : Control
    {
        int value, maximum = 100;
        float marqueePos;
        ProgressBarStyle style = ProgressBarStyle.Continuous;
        readonly Timer timer = new Timer { Interval = 16 };

        public FlatProgressBar()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
            TabStop = false;
            timer.Tick += (s, e) => { marqueePos = (marqueePos + 0.010f) % 1.35f; Invalidate(); };
        }

        public int Maximum { get => maximum; set { maximum = Math.Max(1, value); Invalidate(); } }
        public int Value { get => value; set { this.value = Math.Max(0, Math.Min(maximum, value)); Invalidate(); } }
        public int MarqueeAnimationSpeed { get; set; } = 30;
        public ProgressBarStyle Style
        {
            get => style;
            set { style = value; if (value == ProgressBarStyle.Marquee) timer.Start(); else timer.Stop(); Invalidate(); }
        }

        protected override void Dispose(bool disposing) { if (disposing) timer.Dispose(); base.Dispose(disposing); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Parent?.BackColor ?? Theme.Bg);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            float h = Math.Min(Height - 2, Theme.S(6));
            var track = new RectangleF(0, (Height - h) / 2f, Width - 1, h);
            using (var path = Theme.Rounded(track, h / 2))
            using (var b = new SolidBrush(Theme.Input)) g.FillPath(b, path);

            RectangleF fill;
            if (style == ProgressBarStyle.Marquee)
            {
                float w = Math.Max(h * 3, track.Width * 0.22f);
                float x = (marqueePos - 0.3f) * track.Width;
                fill = RectangleF.Intersect(new RectangleF(x, track.Y, w, track.Height), track);
            }
            else fill = new RectangleF(track.X, track.Y, track.Width * value / maximum, track.Height);
            if (fill.Width <= 0) return;
            using (var path = Theme.Rounded(fill, h / 2))
            using (var b = new LinearGradientBrush(new RectangleF(0, 0, Math.Max(1, Width), Height), Theme.AccentDown, Theme.AccentHover, 0f))
                g.FillPath(b, path);
        }
    }

    /// <summary>Status bar background without the light gradient.</summary>
    public class DarkStripRenderer : ToolStripProfessionalRenderer
    {
        protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)
        {
            using var b = new SolidBrush(Theme.Bg);
            e.Graphics.FillRectangle(b, e.AffectedBounds);
        }
        protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e) { }
        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            e.TextColor = Theme.Muted;
            base.OnRenderItemText(e);
        }
    }
}
