using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform;

namespace YtDlpGui
{
    public enum WindowLayout { SideBySide, FillScreen, ThreeColumns, LinksAbove, MainAndLinks, MainOnly }

    /// <summary>Ready-made arrangements of the main, Links and Output windows on the main window's screen.</summary>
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

        /// <summary>Title bar and borders around a window's content, in device-independent units.</summary>
        static Size Chrome(Window w, Window fallback)
        {
            Size Of(Window x) => x.FrameSize is Size f && f.Width > 0 && x.IsVisible
                ? new Size(Math.Max(0, f.Width - x.ClientSize.Width), Math.Max(0, f.Height - x.ClientSize.Height)) : new Size(-1, -1);
            var c = Of(w);
            if (c.Width < 0) c = Of(fallback);
            return c.Width < 0 ? new Size(0, 28) : c;
        }

        /// <summary>Place a window so its outer frame covers <paramref name="r"/> (screen pixels).</summary>
        static void Place(Window w, PixelRect r, double scale, Size chrome)
        {
            if (w.WindowState != WindowState.Normal) w.WindowState = WindowState.Normal;
            w.Position = r.Position;
            w.Width = Math.Max(w.MinWidth, r.Width / scale - chrome.Width);
            w.Height = Math.Max(w.MinHeight, r.Height / scale - chrome.Height);
        }

        public static void Apply(WindowLayout layout, Window main, Window links, Window output)
        {
            if (main.WindowState != WindowState.Normal) main.WindowState = WindowState.Normal;
            var screen = main.Screens.ScreenFromVisual(main) ?? main.Screens.Primary;
            if (screen == null) return;
            double sc = screen.Scaling;
            var wa = screen.WorkingArea;
            int m = (int)(10 * sc), g = (int)(8 * sc);
            var inner = new PixelRect(wa.X + m, wa.Y + m, wa.Width - 2 * m, wa.Height - 2 * m);
            var chrome = Chrome(main, main);

            // smallest outer sizes and the main window's current outer size, in pixels
            PixelSize Min(Window w) => new PixelSize((int)((w.MinWidth + chrome.Width) * sc), (int)((w.MinHeight + chrome.Height) * sc));
            PixelSize minMain = Min(main), minLinks = Min(links), minOut = Min(output);
            var cur = new PixelSize(Math.Min((int)((main.ClientSize.Width + chrome.Width) * sc), inner.Width),
                                    Math.Min((int)((main.ClientSize.Height + chrome.Height) * sc), inner.Height));
            cur = new PixelSize(Math.Max(cur.Width, minMain.Width), Math.Max(cur.Height, minMain.Height));

            bool showLinks = layout != WindowLayout.MainOnly, showOut = layout != WindowLayout.MainOnly && layout != WindowLayout.MainAndLinks;
            if (layout == WindowLayout.ThreeColumns && minLinks.Width + minMain.Width + minOut.Width + 2 * g > inner.Width)
                layout = WindowLayout.FillScreen;
            if (layout == WindowLayout.LinksAbove &&
                (minLinks.Height + g + Math.Max(minMain.Height, minOut.Height) > inner.Height || minMain.Width + g + minOut.Width > inner.Width))
                layout = WindowLayout.FillScreen;

            void P(Window w, int x, int y, int width, int height) => Place(w, new PixelRect(x, y, width, height), sc, chrome);

            switch (layout)
            {
                case WindowLayout.SideBySide:
                case WindowLayout.MainAndLinks:
                {
                    // Links/Output column: up to 780 wide; shrink the main window (not below its minimum) so it gets at
                    // least 600 where the screen allows. The two columns never overlap.
                    int rightW = Math.Min((int)(780 * sc), Math.Max(minLinks.Width, inner.Width - g - cur.Width));
                    if (rightW < (int)(600 * sc)) rightW = Math.Max(minLinks.Width, Math.Min((int)(600 * sc), inner.Width - g - minMain.Width));
                    int mainW = Math.Max(minMain.Width, Math.Min(cur.Width, inner.Width - g - rightW));
                    if (mainW + g + rightW > inner.Width) rightW = Math.Max(minLinks.Width, inner.Width - g - mainW);
                    int h = cur.Height;
                    int x = inner.X + Math.Max(0, (inner.Width - (mainW + g + rightW)) / 2);
                    int y = inner.Y + Math.Max(0, (inner.Height - h) / 2);
                    P(main, x, y, mainW, h);
                    int rx = Math.Min(x + mainW + g, inner.Right - rightW);
                    if (layout == WindowLayout.MainAndLinks) P(links, rx, y, rightW, h);
                    else
                    {
                        int linksH = Math.Max(minLinks.Height, (int)((h - g) * 0.58));
                        P(links, rx, y, rightW, linksH);
                        P(output, rx, y + linksH + g, rightW, Math.Max(minOut.Height, h - linksH - g));
                    }
                    break;
                }
                case WindowLayout.FillScreen:
                {
                    int rightW = Math.Max(minLinks.Width, (inner.Width - g) / 2);
                    int mainW = Math.Max(minMain.Width, inner.Width - g - rightW);
                    rightW = Math.Max(minLinks.Width, inner.Width - g - mainW);
                    P(main, inner.X, inner.Y, mainW, inner.Height);
                    int rx = inner.Right - rightW;
                    int linksH = Math.Max(minLinks.Height, (int)((inner.Height - g) * 0.6));
                    P(links, rx, inner.Y, rightW, linksH);
                    P(output, rx, inner.Y + linksH + g, rightW, Math.Max(minOut.Height, inner.Height - linksH - g));
                    break;
                }
                case WindowLayout.ThreeColumns:
                {
                    int mainW = Math.Max(minMain.Width, (int)(inner.Width * 0.42));
                    int rest = inner.Width - mainW - 2 * g;
                    int linksW = Math.Max(minLinks.Width, rest / 2);
                    int outW = rest - linksW;
                    if (outW < minOut.Width) { outW = minOut.Width; linksW = rest - outW; }
                    P(links, inner.X, inner.Y, linksW, inner.Height);
                    P(main, inner.X + linksW + g, inner.Y, mainW, inner.Height);
                    P(output, inner.Right - outW, inner.Y, outW, inner.Height);
                    break;
                }
                case WindowLayout.LinksAbove:
                {
                    int bottomH = Math.Max(Math.Max(minMain.Height, minOut.Height), Math.Min(cur.Height, (int)(inner.Height * 0.62)));
                    int linksH = inner.Height - g - bottomH;
                    int mainW = Math.Max(minMain.Width, Math.Min(cur.Width, inner.Width - g - minOut.Width));
                    P(links, inner.X, inner.Y, inner.Width, linksH);
                    P(main, inner.X, inner.Bottom - bottomH, mainW, bottomH);
                    P(output, inner.X + mainW + g, inner.Bottom - bottomH, inner.Width - mainW - g, bottomH);
                    break;
                }
                case WindowLayout.MainOnly:
                    P(main, inner.X + (inner.Width - cur.Width) / 2, inner.Y + (inner.Height - cur.Height) / 2, cur.Width, cur.Height);
                    break;
            }

            if (showLinks) { if (!links.IsVisible) links.Show(main); } else links.Hide();
            if (showOut) { if (!output.IsVisible) output.Show(main); } else output.Hide();
            main.Activate();
        }

        // ------------------------------------------------------------------ menu
        /// <summary>The Layout menu: one item per arrangement, each with a small picture of it.</summary>
        public static MenuFlyout CreateMenu(Action<WindowLayout> apply)
        {
            var menu = new MenuFlyout { Placement = PlacementMode.BottomEdgeAlignedRight };
            menu.Items.Add(new MenuItem { Header = new TextBlock { Text = "Arrange windows", Foreground = Ui.B(Ui.AccentText), FontWeight = FontWeight.SemiBold }, IsEnabled = false });
            foreach (var (layout, name, desc) in All)
            {
                if (layout == WindowLayout.MainAndLinks) menu.Items.Add(new Separator());
                // the picture goes in the header (menu icons are squeezed into a 16-pixel box)
                var item = new AccessibleMenuItem
                {
                    Header = Ui.Row(12, Picture(layout).With(p => p.VerticalAlignment = VerticalAlignment.Center),
                                        Ui.Column(1, new TextBlock { Text = name, Foreground = Ui.B(Ui.Text) },
                                                     new TextBlock { Text = desc, FontSize = 11.5, Foreground = Ui.B(Ui.Muted) })),
                    Padding = new Thickness(10, 6),
                };
                Avalonia.Automation.AutomationProperties.SetName(item, name + ": " + desc);   // what VoiceOver reads
                var l = layout;
                item.Click += (s, e) => apply(l);
                menu.Items.Add(item);
            }
            return menu;
        }

        /// <summary>A small diagram of a layout: main window in blue, Links and Output in grey.</summary>
        static Control Picture(WindowLayout layout)
        {
            const double W = 40, H = 26, p = 2;
            var c = new Canvas { Width = W, Height = H };
            c.Children.Add(new Rectangle { Width = W, Height = H, Stroke = Ui.B(Ui.Border), StrokeThickness = 1, RadiusX = 2, RadiusY = 2 });
            void R(bool main, double x, double y, double w, double h)
            {
                var r = new Rectangle { Width = Math.Max(1, w * (W - 2 * p) - 1), Height = Math.Max(1, h * (H - 2 * p) - 1), Fill = Ui.B(main ? Ui.Accent : Ui.Muted), RadiusX = 1, RadiusY = 1 };
                Canvas.SetLeft(r, p + x * (W - 2 * p)); Canvas.SetTop(r, p + y * (H - 2 * p));
                c.Children.Add(r);
            }
            switch (layout)
            {
                case WindowLayout.SideBySide: R(true, 0.1, 0.15, 0.45, 0.7); R(false, 0.58, 0.15, 0.32, 0.4); R(false, 0.58, 0.58, 0.32, 0.27); break;
                case WindowLayout.FillScreen: R(true, 0, 0, 0.5, 1); R(false, 0.53, 0, 0.47, 0.58); R(false, 0.53, 0.62, 0.47, 0.38); break;
                case WindowLayout.ThreeColumns: R(false, 0, 0, 0.28, 1); R(true, 0.31, 0, 0.4, 1); R(false, 0.74, 0, 0.26, 1); break;
                case WindowLayout.LinksAbove: R(false, 0, 0, 1, 0.36); R(true, 0, 0.4, 0.6, 0.6); R(false, 0.63, 0.4, 0.37, 0.6); break;
                case WindowLayout.MainAndLinks: R(true, 0.1, 0.15, 0.45, 0.7); R(false, 0.58, 0.15, 0.32, 0.7); break;
                case WindowLayout.MainOnly: R(true, 0.25, 0.15, 0.5, 0.7); break;
            }
            return c;
        }
    }
}
