using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace YtDlpGui
{
    public enum WindowLayout { SideBySide, FillScreen, ThreeColumns, LinksAbove, MainAndLinks, MainOnly }

    /// <summary>
    /// Ready-made arrangements of the main, Links and Output windows on the main window's screen.
    /// Windows are placed by their visible edges (Windows 10/11 windows have invisible resize borders
    /// around them, which would otherwise leave uneven gaps).
    /// </summary>
    public static class WindowLayouts
    {
        public static readonly (WindowLayout Layout, string Name, string Description)[] All =
        {
            (WindowLayout.SideBySide, "Side by side (default)", "Main window with Links above Output on its right"),
            (WindowLayout.FillScreen, "Fill the screen", "Main window on the left half, Links and Output on the right half"),
            (WindowLayout.ThreeColumns, "Three columns", "Links, main window and Output side by side, full height"),
            (WindowLayout.LinksAbove, "Links across the top", "Links full width on top; main window and Output below"),
            (WindowLayout.MainAndLinks, "Main window and Links", "Links beside the main window; Output hidden"),
            (WindowLayout.MainOnly, "Main window only", "Links and Output hidden (the header buttons bring them back)"),
        };

        // ------------------------------------------------------------------ invisible borders
        [StructLayout(LayoutKind.Sequential)] struct RECT { public int Left, Top, Right, Bottom; }
        [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr hwnd, int attr, out RECT value, int size);
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr hwnd, out RECT rect);

        /// <summary>Width of the invisible border on each side of a window (left, top, right, bottom).</summary>
        static Padding InvisibleBorder(Form f)
        {
            try
            {
                if (f.IsHandleCreated && GetWindowRect(f.Handle, out var w) &&
                    DwmGetWindowAttribute(f.Handle, 9 /* DWMWA_EXTENDED_FRAME_BOUNDS */, out var v, Marshal.SizeOf<RECT>()) == 0)
                {
                    var p = new Padding(v.Left - w.Left, v.Top - w.Top, w.Right - v.Right, w.Bottom - v.Bottom);
                    if (p.Left >= 0 && p.Right >= 0 && p.Bottom >= 0 && p.Top >= 0 && p.Horizontal < 40) return p;
                }
            }
            catch (Exception) { }   // no DWM (or not Windows): no adjustment
            return Padding.Empty;
        }

        /// <summary>Place a window so its visible edges are at <paramref name="r"/>.</summary>
        static void Place(Form f, Rectangle r, Padding border)
        {
            if (f.WindowState != FormWindowState.Normal) f.WindowState = FormWindowState.Normal;
            f.Bounds = new Rectangle(r.X - border.Left, r.Y - border.Top, r.Width + border.Horizontal, r.Height + border.Vertical);
        }

        public static void Apply(WindowLayout layout, Form main, Form links, Form output)
        {
            if (main.WindowState != FormWindowState.Normal) main.WindowState = FormWindowState.Normal;
            var border = InvisibleBorder(main);   // the same for all three (all are resizable windows)
            var wa = Screen.FromControl(main).WorkingArea;
            int m = Theme.S(10), g = Theme.S(8);
            var inner = Rectangle.Inflate(wa, -m, -m);

            // smallest visible sizes, and the main window's current (visible) size
            Size Min(Form f) => new Size(f.MinimumSize.Width - border.Horizontal, f.MinimumSize.Height - border.Vertical);
            Size minMain = Min(main), minLinks = Min(links), minOut = Min(output);
            var cur = new Size(Math.Min(main.Width - border.Horizontal, inner.Width), Math.Min(main.Height - border.Vertical, inner.Height));
            cur = new Size(Math.Max(cur.Width, minMain.Width), Math.Max(cur.Height, minMain.Height));

            bool showLinks = layout != WindowLayout.MainOnly, showOut = layout != WindowLayout.MainOnly && layout != WindowLayout.MainAndLinks;

            // layouts that don't fit on a small screen fall back to filling it
            if (layout == WindowLayout.ThreeColumns && minLinks.Width + minMain.Width + minOut.Width + 2 * g > inner.Width)
                layout = WindowLayout.FillScreen;
            if (layout == WindowLayout.LinksAbove &&
                (minLinks.Height + g + Math.Max(minMain.Height, minOut.Height) > inner.Height || minMain.Width + g + minOut.Width > inner.Width))
                layout = WindowLayout.FillScreen;

            switch (layout)
            {
                case WindowLayout.SideBySide:
                case WindowLayout.MainAndLinks:
                {
                    // main at its current size; the other(s) in a column on its right; the group centred
                    int rightW = Math.Max(minLinks.Width, Math.Min(Theme.S(760), inner.Width - cur.Width - g));
                    int mainW = Math.Max(minMain.Width, Math.Min(cur.Width, inner.Width - g - rightW));
                    int h = cur.Height;
                    int x = inner.Left + Math.Max(0, (inner.Width - (mainW + g + rightW)) / 2);
                    int y = inner.Top + Math.Max(0, (inner.Height - h) / 2);
                    Place(main, new Rectangle(x, y, mainW, h), border);
                    int rx = Math.Min(x + mainW + g, inner.Right - rightW);
                    if (layout == WindowLayout.MainAndLinks)
                        Place(links, new Rectangle(rx, y, rightW, h), border);
                    else
                    {
                        int linksH = Math.Max(minLinks.Height, (int)((h - g) * 0.58));
                        Place(links, new Rectangle(rx, y, rightW, linksH), border);
                        Place(output, new Rectangle(rx, y + linksH + g, rightW, Math.Max(minOut.Height, h - linksH - g)), border);
                    }
                    break;
                }
                case WindowLayout.FillScreen:
                {
                    int rightW = Math.Max(minLinks.Width, (inner.Width - g) / 2);
                    int mainW = Math.Max(minMain.Width, inner.Width - g - rightW);
                    rightW = Math.Max(minLinks.Width, inner.Width - g - mainW);
                    Place(main, new Rectangle(inner.Left, inner.Top, mainW, inner.Height), border);
                    int rx = inner.Right - rightW;
                    int linksH = Math.Max(minLinks.Height, (int)((inner.Height - g) * 0.6));
                    Place(links, new Rectangle(rx, inner.Top, rightW, linksH), border);
                    Place(output, new Rectangle(rx, inner.Top + linksH + g, rightW, Math.Max(minOut.Height, inner.Height - linksH - g)), border);
                    break;
                }
                case WindowLayout.ThreeColumns:
                {
                    int mainW = Math.Max(minMain.Width, (int)(inner.Width * 0.42));
                    int rest = inner.Width - mainW - 2 * g;
                    int linksW = Math.Max(minLinks.Width, rest / 2);
                    int outW = rest - linksW;
                    if (outW < minOut.Width) { outW = minOut.Width; linksW = rest - outW; }
                    Place(links, new Rectangle(inner.Left, inner.Top, linksW, inner.Height), border);
                    Place(main, new Rectangle(inner.Left + linksW + g, inner.Top, mainW, inner.Height), border);
                    Place(output, new Rectangle(inner.Right - outW, inner.Top, outW, inner.Height), border);
                    break;
                }
                case WindowLayout.LinksAbove:
                {
                    int bottomH = Math.Max(Math.Max(minMain.Height, minOut.Height), Math.Min(cur.Height, (int)(inner.Height * 0.62)));
                    int linksH = inner.Height - g - bottomH;
                    int mainW = Math.Max(minMain.Width, Math.Min(cur.Width, inner.Width - g - minOut.Width));
                    Place(links, new Rectangle(inner.Left, inner.Top, inner.Width, linksH), border);
                    Place(main, new Rectangle(inner.Left, inner.Bottom - bottomH, mainW, bottomH), border);
                    Place(output, new Rectangle(inner.Left + mainW + g, inner.Bottom - bottomH, inner.Width - mainW - g, bottomH), border);
                    break;
                }
                case WindowLayout.MainOnly:
                {
                    Place(main, new Rectangle(inner.Left + (inner.Width - cur.Width) / 2, inner.Top + (inner.Height - cur.Height) / 2,
                                              cur.Width, cur.Height), border);
                    break;
                }
            }

            if (showLinks) { if (!links.Visible) links.Show(main); } else links.Hide();
            if (showOut) { if (!output.Visible) output.Show(main); } else output.Hide();
            main.Activate();
        }

        // ------------------------------------------------------------------ menu
        /// <summary>The Layout menu: one item per arrangement, each with a small picture of it.</summary>
        public static ContextMenuStrip CreateMenu(Action<WindowLayout> apply)
        {
            var menu = new ContextMenuStrip
            {
                Renderer = new DarkMenuRenderer(), BackColor = Theme.Card, ForeColor = Theme.Text, Font = Theme.UiFont,
                ShowImageMargin = true, ImageScalingSize = new Size(Theme.S(44), Theme.S(28)), Padding = new Padding(0, Theme.S(4), 0, Theme.S(4)),
            };
            menu.Items.Add(new ToolStripLabel("Arrange windows") { ForeColor = Theme.AccentText, Margin = new Padding(Theme.S(6), Theme.S(2), 0, Theme.S(4)) });
            foreach (var (layout, name, desc) in All)
            {
                var item = new ToolStripMenuItem(name + "\n" + desc, Picture(layout)) { ForeColor = Theme.Text, Padding = new Padding(0, Theme.S(3), 0, Theme.S(3)) };
                var l = layout;
                item.Click += (s, e) => apply(l);
                if (layout == WindowLayout.MainAndLinks) menu.Items.Add(new ToolStripSeparator());
                menu.Items.Add(item);
            }
            return menu;
        }

        /// <summary>A small diagram of a layout: main window in blue, Links and Output in grey.</summary>
        static Bitmap Picture(WindowLayout layout)
        {
            int w = Theme.S(44), h = Theme.S(28);
            var bmp = new Bitmap(w, h);
            using var g = Graphics.FromImage(bmp);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            float W = w - 1, H = h - 1, p = Theme.S(2);
            using (var frame = new Pen(Theme.Border)) g.DrawRectangle(frame, 0, 0, W, H);
            using var mainB = new SolidBrush(Theme.Accent);
            using var otherB = new SolidBrush(Theme.Muted);
            void R(Brush b, float x, float y, float rw, float rh) => g.FillRectangle(b, p + x * (W - 2 * p), p + y * (H - 2 * p), rw * (W - 2 * p) - 1, rh * (H - 2 * p) - 1);
            switch (layout)
            {
                case WindowLayout.SideBySide: R(mainB, 0.1f, 0.15f, 0.45f, 0.7f); R(otherB, 0.58f, 0.15f, 0.32f, 0.4f); R(otherB, 0.58f, 0.58f, 0.32f, 0.27f); break;
                case WindowLayout.FillScreen: R(mainB, 0, 0, 0.5f, 1); R(otherB, 0.53f, 0, 0.47f, 0.58f); R(otherB, 0.53f, 0.62f, 0.47f, 0.38f); break;
                case WindowLayout.ThreeColumns: R(otherB, 0, 0, 0.28f, 1); R(mainB, 0.31f, 0, 0.4f, 1); R(otherB, 0.74f, 0, 0.26f, 1); break;
                case WindowLayout.LinksAbove: R(otherB, 0, 0, 1, 0.36f); R(mainB, 0, 0.4f, 0.6f, 0.6f); R(otherB, 0.63f, 0.4f, 0.37f, 0.6f); break;
                case WindowLayout.MainAndLinks: R(mainB, 0.1f, 0.15f, 0.45f, 0.7f); R(otherB, 0.58f, 0.15f, 0.32f, 0.7f); break;
                case WindowLayout.MainOnly: R(mainB, 0.25f, 0.15f, 0.5f, 0.7f); break;
            }
            return bmp;
        }
    }

    /// <summary>Dark menus: card background, blue hover, light text with a dimmer second line.</summary>
    public class DarkMenuRenderer : ToolStripProfessionalRenderer
    {
        public DarkMenuRenderer() : base(new DarkMenuColors()) { RoundedEdges = false; }

        protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)
        {
            using var b = new SolidBrush(Theme.Card);
            e.Graphics.FillRectangle(b, e.AffectedBounds);
        }

        protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
        {
            using var p = new Pen(Theme.Border);
            var r = e.AffectedBounds; r.Width--; r.Height--;
            e.Graphics.DrawRectangle(p, r);
        }

        protected override void OnRenderImageMargin(ToolStripRenderEventArgs e) { }   // no separate margin colour

        protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
        {
            if (!e.Item.Selected || !e.Item.Enabled) return;
            var r = new Rectangle(Theme.S(4), 1, e.Item.Width - Theme.S(8), e.Item.Height - 2);
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using var path = Theme.Rounded(r, Theme.S(6));
            using var b = new SolidBrush(Theme.AccentSoft);
            e.Graphics.FillPath(b, path);
        }

        protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
        {
            using var p = new Pen(Theme.Border);
            int y = e.Item.Height / 2;
            e.Graphics.DrawLine(p, Theme.S(10), y, e.Item.Width - Theme.S(10), y);
        }

        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            // "Name\nDescription": the name in normal text, the description smaller and dimmer underneath
            var parts = (e.Text ?? "").Split('\n');
            if (parts.Length < 2 || !(e.Item is ToolStripMenuItem)) { base.OnRenderItemText(e); return; }
            var r = e.TextRectangle;
            using var small = new Font(Theme.UiFont.FontFamily, Theme.UiFont.Size - 1f);
            int h1 = TextRenderer.MeasureText(parts[0], e.TextFont).Height;
            int h2 = TextRenderer.MeasureText(parts[1], small).Height;
            int top = e.Item.ContentRectangle.Top + (e.Item.ContentRectangle.Height - h1 - h2) / 2;
            TextRenderer.DrawText(e.Graphics, parts[0], e.TextFont, new Point(r.Left, top), e.Item.Selected ? Theme.AccentText : Theme.Text, TextFormatFlags.NoPrefix);
            TextRenderer.DrawText(e.Graphics, parts[1], small, new Point(r.Left, top + h1), Theme.Muted, TextFormatFlags.NoPrefix);
        }
    }

    class DarkMenuColors : ProfessionalColorTable
    {
        public override Color ToolStripDropDownBackground => Theme.Card;
        public override Color ImageMarginGradientBegin => Theme.Card;
        public override Color ImageMarginGradientMiddle => Theme.Card;
        public override Color ImageMarginGradientEnd => Theme.Card;
        public override Color MenuBorder => Theme.Border;
        public override Color MenuItemBorder => Color.Transparent;
        public override Color MenuItemSelected => Theme.AccentSoft;
        public override Color SeparatorDark => Theme.Border;
        public override Color SeparatorLight => Theme.Card;
    }
}
