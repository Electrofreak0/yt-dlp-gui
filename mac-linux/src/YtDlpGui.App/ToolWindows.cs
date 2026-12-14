using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Collections;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Styling;
using Avalonia.Threading;

namespace YtDlpGui
{
    // =====================================================================================================
    // Links / Output windows
    // =====================================================================================================

    /// <summary>
    /// Base for the Links and Output windows: dark, owned by the main window, and closing one only hides it.
    /// Remembers its position and size in the settings.
    /// </summary>
    public class ToolWindow : Window
    {
        protected readonly DockPanel Root;
        protected readonly StackPanel ButtonsLeft, ButtonsRight;
        public bool AppClosing;

        protected ToolWindow(string title, string heading, string hint, double width, double height)
        {
            Title = title + " — yt-dlp GUI";
            if (Ui.AppIcon != null) Icon = Ui.AppIcon;
            Background = Ui.B(Ui.Bg);
            Width = width; Height = height;
            ShowInTaskbar = false;
            WindowStartupLocation = WindowStartupLocation.Manual;

            var head = Ui.Row(10, Ui.Heading(heading), Ui.Hint(hint)).With(h => h.Margin = new Thickness(0, 0, 0, 8));
            ButtonsLeft = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center };
            ButtonsRight = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
            var bar = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Margin = new Thickness(0, 10, 0, 0) };
            bar.Children.Add(ButtonsLeft.At(0, 0));
            bar.Children.Add(ButtonsRight.At(0, 1));
            Root = new DockPanel { Margin = new Thickness(16, 12, 16, 14), LastChildFill = true };
            DockPanel.SetDock(head, Dock.Top);
            DockPanel.SetDock(bar, Dock.Bottom);
            Root.Children.Add(head);
            Root.Children.Add(bar);
            Content = Root;

            KeyDown += (s, e) => { if (e.Key == Key.Escape) { e.Handled = true; Hide(); } };
            Closing += (s, e) =>
            {
                // closing just hides; the main window's buttons bring it back
                if (!AppClosing && e.CloseReason == WindowCloseReason.WindowClosing) { e.Cancel = true; Hide(); }
            };
        }

        /// <summary>The window's main content, filling the space between header and buttons.</summary>
        protected void SetBody(Control c) => Root.Children.Add(c);

        // ---------------------------------------------------------------- remembered position
        /// <summary>"x,y,w,h,visible": position in screen pixels, size in device-independent units.</summary>
        public string SaveBounds() =>
            string.Join(",", Position.X, Position.Y, (int)Width, (int)Height, IsVisible ? 1 : 0);

        /// <summary>Restore saved bounds; returns the saved visibility (null when nothing usable was saved).</summary>
        public bool? LoadBounds(string saved, Window main) => Placement.Restore(this, saved, main);
    }

    /// <summary>Saving and restoring window positions, checked against the screens that are connected now.</summary>
    public static class Placement
    {
        public static bool? Restore(Window w, string saved, Window anyWindow)
        {
            if (string.IsNullOrEmpty(saved)) return null;
            var p = saved.Split(',').Select(x => int.TryParse(x, NumberStyles.Integer, CultureInfo.InvariantCulture, out int v) ? v : (int?)null).ToArray();
            if (p.Length < 4 || p.Take(4).Any(v => v == null)) return null;
            var pos = new PixelPoint(p[0].Value, p[1].Value);
            var screens = anyWindow.Screens.All;
            if (!screens.Any(sc => sc.WorkingArea.Contains(new PixelPoint(pos.X + 40, pos.Y + 10)))) return null;
            w.Position = pos;
            w.Width = Math.Max(w.MinWidth, p[2].Value);
            w.Height = Math.Max(w.MinHeight, p[3].Value);
            return p.Length < 5 || p[4] == 1;
        }
    }

    /// <summary>Links window: the link rows with previews, Paste / Clear all, and a Download button.</summary>
    public class LinksWindow : ToolWindow
    {
        readonly TextBlock count;
        readonly Button downloadBtn;
        readonly LinkList links;
        int waiting;

        public LinksWindow(LinkList links, Action download)
            : base("Links", "Links", "One row per link · preview on the right", 780, 440)
        {
            this.links = links;
            MinWidth = 500; MinHeight = 260;
            var scroll = new ScrollViewer
            {
                Content = links, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
                VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
            };
            links.Scroller = scroll;
            var card = Ui.FillCard("Links to download", scroll);
            SetBody(card);

            ButtonsLeft.Children.Add(Ui.Btn("Paste", async () =>
            {
                var text = await Clipboard.TryGetTextAsync();
                if (!string.IsNullOrWhiteSpace(text)) links.AddLinks(text.Split(new[] { "\r\n", "\n", "\r" }, StringSplitOptions.RemoveEmptyEntries));
            }, "Paste link(s) from the clipboard. Several links (one per line) become several rows."));
            ButtonsLeft.Children.Add(Ui.Btn("Clear all", async () =>
            {
                if (!links.Urls.Any()) return;
                if (await MessageDialog.Ask(this, "Remove all links from the list?")) links.ClearAll();
            }, "Remove every link from the list."));
            count = Ui.Hint("").With(h => h.Margin = new Thickness(6, 0, 0, 0));
            ButtonsLeft.Children.Add(count);
            downloadBtn = Ui.Btn("▶  Download", download, "Download every link in the list with the settings in the main window.", primary: true);
            ButtonsRight.Children.Add(downloadBtn);

            links.RowsChanged += (s, e) => UpdateCount();
            UpdateCount();
        }

        void UpdateCount()
        {
            int n = links.Urls.Count();
            count.Text = (n == 0 ? "No links yet" : n == 1 ? "1 link" : $"{n} links") +
                         (waiting > 0 ? $"  ·  waiting for {waiting} preview{(waiting == 1 ? "" : "s")} before downloading" : "");
        }

        /// <summary>Set by the main window: whether Download can be clicked, and how many previews it's waiting for.</summary>
        public void SetDownloadState(bool enabled, int waitingPreviews)
        {
            downloadBtn.IsEnabled = enabled;
            waiting = waitingPreviews;
            UpdateCount();
        }
    }

    /// <summary>One line of the log, with its colour.</summary>
    public class LogLine
    {
        public string Text;
        public IBrush Brush;
    }

    /// <summary>Output window: messages from yt-dlp and this app, with Clear / Copy / Open log file.</summary>
    public class OutputWindow : ToolWindow
    {
        public readonly ObservableCollection<LogLine> Lines = new ObservableCollection<LogLine>();
        readonly ListBox list;
        const int MaxLines = 20000;

        public OutputWindow(Func<string> runLogPath)
            : base("Output", "Output", "Messages from yt-dlp and this app", 780, 340)
        {
            MinWidth = 420; MinHeight = 200;
            list = new ListBox
            {
                ItemsSource = Lines, Background = Ui.B(Ui.LogBg), BorderBrush = Ui.B(Ui.Border), BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(7), Padding = new Thickness(6, 4), SelectionMode = SelectionMode.Multiple,
                ItemTemplate = new FuncDataTemplate<LogLine>((l, ns) => new TextBlock
                {
                    Text = l?.Text, Foreground = l?.Brush ?? Ui.B(Ui.Text), FontFamily = Ui.Mono, FontSize = 12.5, TextWrapping = TextWrapping.Wrap,
                }),
            };
            list.Styles.Add(new Style(x => Selectors.OfType(x, typeof(ListBoxItem)))
            {
                Setters = { new Setter(ListBoxItem.PaddingProperty, new Thickness(4, 1)), new Setter(ListBoxItem.MinHeightProperty, 0.0) },
            });
            var card = Ui.FillCard("Log", list);
            SetBody(card);

            ButtonsLeft.Children.Add(Ui.Btn("Clear", () => Lines.Clear(), "Clear the messages shown here (the run log file is kept)."));
            ButtonsLeft.Children.Add(Ui.Btn("Copy", async () =>
            {
                var sel = list.SelectedItems?.Cast<LogLine>().ToList();
                var src = sel != null && sel.Count > 0 ? sel : Lines.ToList();
                if (src.Count > 0) await Clipboard.SetTextAsync(string.Join("\n", src.Select(l => l.Text)));
            }, "Copy the selected lines, or every line when none are selected."));
            ButtonsRight.Children.Add(Ui.Btn("Open log file", () =>
            {
                var path = runLogPath();
                if (File.Exists(path)) Platform.OpenTextFile(path);
            }, "Open the full raw log of the last download."));
        }

        /// <summary>Append text (may contain several lines, ending in "\n").</summary>
        public void Append(string text, IBrush brush)
        {
            var parts = text.Replace("\r\n", "\n").Split('\n');
            int n = text.EndsWith("\n") ? parts.Length - 1 : parts.Length;
            for (int i = 0; i < n; i++) Lines.Add(new LogLine { Text = parts[i], Brush = brush });
            while (Lines.Count > MaxLines) Lines.RemoveAt(0);
            if (Lines.Count > 0) Dispatcher.UIThread.Post(() => list.ScrollIntoView(Lines.Count - 1), DispatcherPriority.Background);
        }

        public string AllText => string.Join("\n", Lines.Select(l => l.Text));
    }

    // =====================================================================================================
    // Link rows and previews
    // =====================================================================================================

    /// <summary>One link: its field and an optional file name on the left, its preview tile on the right.</summary>
    public class LinkRow : Grid
    {
        public const double RowHeight = 92;
        const double TileW = 340, TileH = 84;
        const string NamePlaceholder = "File name (optional)";

        public readonly TextBox Box, NameBox;
        readonly Panel slot;            // right side: the preview tile or the empty placeholder
        readonly TextBlock slotText;
        readonly Control placeholder;
        PreviewTile tile;
        CancellationTokenSource cts;
        string shownUrl;
        readonly DispatcherTimer debounce = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(600) };

        public event EventHandler TextEdited, RemoveRequested, PreviewStateChanged;
        public event Action<LinkRow, string[]> PasteLines;
        public Func<(Settings settings, string exe)> Context;

        public string Url => (Box.Text ?? "").Trim();
        public string FileName => (NameBox.Text ?? "").Trim();
        public PreviewInfo Info => tile?.Info;

        public bool PreviewPending =>
            LinkPreview.LooksLikeUrl(Url) && (shownUrl != Url || tile == null || tile.Info == null || tile.Info.LengthPending);

        public static string NameTip =
            "Optional: the file name for this link, without an extension (it's added automatically). " +
            "Leave empty to use the filename template from the Paths tab. For a playlist, each video is saved as " +
            "\"Name - 1\", \"Name - 2\" and so on.";

        public LinkRow(string text, string placeholderText, string rowTip)
        {
            Height = RowHeight;
            // the link fields get a fair share of a narrow window; the preview shrinks down to 250 and grows up to its full width
            ColumnDefinitions = new ColumnDefinitions
            {
                new ColumnDefinition(1.25, GridUnitType.Star) { MinWidth = 200 },
                new ColumnDefinition(12, GridUnitType.Pixel),
                new ColumnDefinition(1, GridUnitType.Star) { MinWidth = 250, MaxWidth = TileW },
            };
            Box = Ui.Field(placeholderText).With(b => b.Text = text ?? "").Tip(rowTip);
            NameBox = Ui.Field(NamePlaceholder).Tip(NameTip);
            NameBox.IsVisible = Url.Length > 0;
            var left = new StackPanel { Spacing = 6, VerticalAlignment = VerticalAlignment.Center };
            left.Children.Add(Box);
            left.Children.Add(NameBox);
            Children.Add(left.At(0, 0));

            slot = new Panel { Height = TileH, VerticalAlignment = VerticalAlignment.Center };
            slotText = new TextBlock { Foreground = Ui.B(Ui.Disabled), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            placeholder = new Panel
            {
                Children =
                {
                    new Rectangle { Stroke = Ui.B(Ui.Border), StrokeThickness = 1, StrokeDashArray = new AvaloniaList<double> { 4, 3 }, RadiusX = 9, RadiusY = 9 },
                    slotText,
                },
            };
            slot.Children.Add(placeholder);
            Children.Add(slot.At(0, 2));
            UpdatePlaceholder();

            Box.TextChanged += (s, e) =>
            {
                debounce.Stop(); debounce.Start();
                NameBox.IsVisible = Url.Length > 0;
                TextEdited?.Invoke(this, EventArgs.Empty);
                UpdatePlaceholder();
                PreviewStateChanged?.Invoke(this, EventArgs.Empty);
            };
            NameBox.TextChanged += (s, e) => ToolTip.SetTip(NameBox, FileNames.Explain(NameBox.Text) ?? NameTip);
            // several lines pasted into one field become several rows
            Box.PastingFromClipboard += async (s, e) =>
            {
                e.Handled = true;
                var clip = TopLevel.GetTopLevel(this)?.Clipboard;
                string t = clip == null ? null : await clip.TryGetTextAsync();
                if (string.IsNullOrEmpty(t)) return;
                var lines = t.Split(new[] { "\r\n", "\n", "\r" }, StringSplitOptions.None).Select(l => l.Trim()).Where(l => l.Length > 0).ToArray();
                if (lines.Length > 1) { PasteLines?.Invoke(this, lines); return; }
                // a single line: insert it like a normal paste
                int start = Math.Min(Box.SelectionStart, Box.SelectionEnd), end = Math.Max(Box.SelectionStart, Box.SelectionEnd);
                string cur = Box.Text ?? "";
                Box.Text = cur.Substring(0, start) + t.Trim() + cur.Substring(end);
                Box.CaretIndex = start + t.Trim().Length;
            };
            Box.AddHandler(KeyDownEvent, (s, e) =>
            {
                if (e.Key != Key.Enter) return;
                e.Handled = true;
                UpdatePreview(false);
                if (NameBox.IsVisible) NameBox.Focus(); else FocusNextRow?.Invoke(this);
            }, RoutingStrategies.Tunnel);
            NameBox.AddHandler(KeyDownEvent, (s, e) =>
            {
                if (e.Key != Key.Enter) return;
                e.Handled = true;
                FocusNextRow?.Invoke(this);
            }, RoutingStrategies.Tunnel);
            debounce.Tick += (s, e) => { debounce.Stop(); UpdatePreview(false); };
        }

        public Action<LinkRow> FocusNextRow;

        void UpdatePlaceholder()
        {
            slotText.Text = Url.Length == 0 ? "Preview appears here" : "Not a link";
            placeholder.IsVisible = tile == null;
        }

        /// <summary>Show the preview for the current text (re-fetch when <paramref name="force"/>).</summary>
        public void UpdatePreview(bool force)
        {
            string url = Url;
            if (!force && url == shownUrl) return;
            shownUrl = url;
            cts?.Cancel();
            if (tile != null) { slot.Children.Remove(tile); tile = null; }
            UpdatePlaceholder();
            if (!LinkPreview.LooksLikeUrl(url)) { PreviewStateChanged?.Invoke(this, EventArgs.Empty); return; }

            var t = new PreviewTile(url);
            tile = t;
            t.RemoveRequested += (s, e) => RemoveRequested?.Invoke(this, EventArgs.Empty);
            slot.Children.Add(t);
            UpdatePlaceholder();
            PreviewStateChanged?.Invoke(this, EventArgs.Empty);

            var token = (cts = new CancellationTokenSource()).Token;
            var (s, exe) = Context();
            Task.Run(() => LinkPreview.Fetch(url, s, exe, info =>
            {
                if (token.IsCancellationRequested) return;
                Dispatcher.UIThread.Post(() =>
                {
                    if (token.IsCancellationRequested || tile != t) return;
                    t.SetInfo(info);
                    if (!string.IsNullOrEmpty(info.Title))
                        NameBox.Watermark = NamePlaceholder + "  ·  default: " + info.Title + (info.IsPlaylist ? " (each video's title)" : "");
                    PreviewStateChanged?.Invoke(this, EventArgs.Empty);
                });
            }, token));
        }

        public void Cancel() => cts?.Cancel();
    }

    /// <summary>One link's preview: thumbnail with a length badge, title, channel; click opens the link, × removes it.</summary>
    public class PreviewTile : Border
    {
        public PreviewInfo Info { get; private set; }
        public event EventHandler RemoveRequested;

        readonly Border thumbBox;
        readonly Image thumb;
        readonly TextBlock title, meta, badgeText, thumbText;
        readonly Border badge;
        readonly Button close;
        readonly DispatcherTimer pulse = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(60) };
        double phase;
        readonly string url;

        public PreviewTile(string url)
        {
            this.url = url;
            Info = new PreviewInfo { Url = url };
            Background = Ui.B(Ui.Input);
            BorderBrush = Ui.B(Ui.Border);
            BorderThickness = new Thickness(1);
            CornerRadius = new CornerRadius(9);
            Padding = new Thickness(4);
            Cursor = new Cursor(StandardCursorType.Hand);
            ToolTip.SetTip(this, url + "\nClick to open in your browser · × to remove this link");

            thumb = new Image { Stretch = Stretch.UniformToFill };
            thumbText = new TextBlock { Text = "", Foreground = Ui.B(Ui.Muted), FontSize = 11, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            badgeText = new TextBlock { Foreground = Brushes.White, FontSize = 11, FontWeight = FontWeight.SemiBold };
            badge = new Border
            {
                Child = badgeText, Padding = new Thickness(5, 1), CornerRadius = new CornerRadius(4), Background = new SolidColorBrush(Color.FromArgb(200, 0, 0, 0)),
                HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 5, 5), IsVisible = false,
            };
            thumbBox = new Border
            {
                Width = 134, CornerRadius = new CornerRadius(6), ClipToBounds = true, Background = Ui.B(Ui.Card),
                Child = new Panel { Children = { thumb, thumbText, badge } },
            };
            title = new TextBlock
            {
                Foreground = Ui.B(Ui.Muted), FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap, MaxLines = 2,
                TextTrimming = TextTrimming.CharacterEllipsis, Text = "Loading…",
            };
            meta = new TextBlock { Foreground = Ui.B(Ui.Muted), FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Bottom };
            close = new Button
            {
                Content = "✕", FontSize = 11, Padding = new Thickness(0), Width = 22, Height = 22, MinHeight = 0,
                HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center,
                Background = Brushes.Transparent, BorderThickness = new Thickness(0), Foreground = Ui.B(Ui.Muted),
                HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, IsVisible = false,
                CornerRadius = new CornerRadius(11),
            };
            ToolTip.SetTip(close, "Remove this link");
            close.Click += (s, e) => { e.Handled = true; RemoveRequested?.Invoke(this, EventArgs.Empty); };

            var text = new Grid { RowDefinitions = new RowDefinitions("*,Auto"), Margin = new Thickness(10, 2, 24, 2) };
            text.Children.Add(title.At(0, 0));
            text.Children.Add(meta.At(1, 0));
            var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*") };
            grid.Children.Add(thumbBox.At(0, 0));
            grid.Children.Add(text.At(0, 1));
            grid.Children.Add(close.At(0, 1));
            Child = grid;

            PointerEntered += (s, e) => { close.IsVisible = true; Background = Ui.B(Ui.InputHover); BorderBrush = Ui.B(Ui.BorderHover); };
            PointerExited += (s, e) => { close.IsVisible = false; Background = Ui.B(Ui.Input); BorderBrush = Ui.B(Ui.Border); };
            PointerReleased += (s, e) =>
            {
                if (e.InitialPressMouseButton == MouseButton.Left && !e.Handled) Platform.OpenUrl(url);
            };
            pulse.Tick += (s, e) =>
            {
                phase = (phase + 0.06) % 2;
                thumbBox.Background = new SolidColorBrush(Lerp(Ui.Card, Ui.InputHover, phase < 1 ? phase : 2 - phase));
            };
            pulse.Start();
            Render();
        }

        static Color Lerp(Color a, Color b, double t) =>
            Color.FromRgb((byte)(a.R + (b.R - a.R) * t), (byte)(a.G + (b.G - a.G) * t), (byte)(a.B + (b.B - a.B) * t));

        public void SetInfo(PreviewInfo i)
        {
            bool newThumb = i.Thumb != null && (Info?.Thumb != i.Thumb || thumb.Source == null);
            Info = i;
            if (newThumb)
            {
                try { using var ms = new MemoryStream(i.Thumb); thumb.Source = new Bitmap(ms); }
                catch (Exception) { thumb.Source = null; }
            }
            if (!i.LengthPending || thumb.Source != null || i.Error != null) { pulse.Stop(); thumbBox.Background = Ui.B(Ui.Card); }
            Render();
        }

        void Render()
        {
            var i = Info;
            string b = i.Live ? "LIVE"
                     : i.IsPlaylist ? (i.TotalDuration != null ? (i.TotalPartial ? "~" : "") + ProgressTracker.Time(i.TotalDuration.Value)
                                       : i.Count != null ? $"{i.Count} videos" : null)
                     : i.Duration != null ? ProgressTracker.Time(i.Duration.Value) : null;
            badge.IsVisible = b != null;
            badgeText.Text = b;
            badge.Background = new SolidColorBrush(i.Live ? Color.FromArgb(220, 204, 0, 0) : Color.FromArgb(200, 0, 0, 0));
            thumbText.Text = thumb.Source == null && i.Error != null && !i.LengthPending ? "No preview" : "";

            title.Text = i.Title ?? (i.Error != null ? "Couldn't load preview" : "Loading…");
            title.Foreground = Ui.B(i.Title != null ? Ui.Text : Ui.Muted);
            if (i.Error != null && i.Title == null) { meta.Text = i.Error; meta.Foreground = Ui.B(Ui.Error); }
            else
            {
                var parts = new List<string>();
                if (i.IsPlaylist) parts.Add(i.Count != null ? $"Playlist · {i.Count} video{(i.Count == 1 ? "" : "s")}" : "Playlist");
                if (!string.IsNullOrEmpty(i.Channel)) parts.Add(i.Channel);
                if (i.LengthPending) parts.Add(i.IsPlaylist ? "listing videos…" : "getting length…");
                meta.Text = string.Join("  ·  ", parts);
                meta.Foreground = Ui.B(Ui.Muted);
            }
            ToolTip.SetTip(this, (i.Title != null ? i.Title + "\n" : "") + url + "\nClick to open in your browser · × to remove this link");
        }
    }

    /// <summary>
    /// The list of links: one row per link, always ending with an empty row for the next one.
    /// Multi-line pastes become several rows; clearing a field or pressing × on its tile removes the row.
    /// </summary>
    public class LinkList : StackPanel
    {
        public Func<(Settings settings, string exe)> Context;
        public string RowTip = "A video, playlist or channel link. Press Enter to go to the next row; clear the field to remove it.";
        public ScrollViewer Scroller;
        public event EventHandler RowsChanged, PreviewStateChanged;
        const string Placeholder = "Paste or type a link: video, playlist or channel";

        public LinkList()
        {
            Spacing = 4;
            AddRow("", -1);
        }

        public IEnumerable<LinkRow> Rows => Children.OfType<LinkRow>();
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

        /// <summary>Links whose kind can't be told from the URL and whose preview hasn't finished yet.</summary>
        public int WaitingForPreview(Settings s) => Rows.Count(r => r.PreviewPending && LinkPreview.IsListUrl(r.Url, s) == null);

        LinkRow AddRow(string text, int index)
        {
            var row = new LinkRow(text, Placeholder, RowTip) { Context = () => Context() };
            row.TextEdited += (s, e) => EnsureTrailingEmpty();
            row.RemoveRequested += (s, e) => RemoveRow(row);
            row.PasteLines += (r, lines) => InsertLines(r, lines);
            row.PreviewStateChanged += (s, e) => PreviewStateChanged?.Invoke(this, EventArgs.Empty);
            row.FocusNextRow = r =>
            {
                var list = Rows.ToList();
                int i = list.IndexOf(r);
                if (i >= 0 && i + 1 < list.Count) list[i + 1].Box.Focus();
            };
            row.Box.LostFocus += (s, e) =>
            {
                // an emptied field that isn't the last one goes away
                if (row.Url.Length == 0 && Rows.LastOrDefault() != row && !row.NameBox.IsFocused)
                    Dispatcher.UIThread.Post(() => RemoveRow(row));
            };
            if (index >= 0 && index <= Children.Count) Children.Insert(index, row); else Children.Add(row);
            if (text.Length > 0) row.UpdatePreview(false);
            RowsChanged?.Invoke(this, EventArgs.Empty);
            return row;
        }

        void EnsureTrailingEmpty()
        {
            var rows = Rows.ToList();
            if (rows.Count == 0 || rows[rows.Count - 1].Url.Length > 0) { AddRow("", -1); return; }
            // keep only one empty row at the end
            for (int i = rows.Count - 2; i >= 0 && rows[i].Url.Length == 0 && !rows[i].Box.IsFocused; i--) RemoveRow(rows[i], false);
        }

        void RemoveRow(LinkRow row, bool ensure = true)
        {
            if (!Children.Contains(row)) return;
            if (Rows.Count() <= 1) { row.Box.Text = ""; row.NameBox.Text = ""; row.UpdatePreview(false); return; }
            row.Cancel();
            Children.Remove(row);
            if (ensure) EnsureTrailingEmpty();
            RowsChanged?.Invoke(this, EventArgs.Empty);
            PreviewStateChanged?.Invoke(this, EventArgs.Empty);
        }

        void InsertLines(LinkRow at, string[] lines)
        {
            int index = Children.IndexOf(at);
            at.Box.Text = lines[0];
            at.UpdatePreview(false);
            for (int i = 1; i < lines.Length; i++) AddRow(lines[i], index + i);
            EnsureTrailingEmpty();
            Dispatcher.UIThread.Post(() => Scroller?.ScrollToEnd(), DispatcherPriority.Background);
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
            foreach (var r in Rows.ToList()) { r.Cancel(); Children.Remove(r); }
            AddRow("", -1);
            RowsChanged?.Invoke(this, EventArgs.Empty);
            PreviewStateChanged?.Invoke(this, EventArgs.Empty);
        }

        public void RefreshAll() { foreach (var r in Rows) r.UpdatePreview(true); }
        public void CancelAll() { foreach (var r in Rows) r.Cancel(); }
    }
}
