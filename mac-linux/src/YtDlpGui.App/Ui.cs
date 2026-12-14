using System;
using System.Collections.Generic;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;

namespace YtDlpGui
{
    /// <summary>Colours (same palette as the Windows app) and small helpers for building the interface in code.</summary>
    public static class Ui
    {
        static Avalonia.Controls.WindowIcon appIcon;
        /// <summary>The app icon (window title bar, taskbar/dock), loaded once from the embedded icon.png.</summary>
        public static Avalonia.Controls.WindowIcon AppIcon
        {
            get
            {
                if (appIcon != null) return appIcon;
                try
                {
                    using var st = typeof(Ui).Assembly.GetManifestResourceStream("icon.png");
                    if (st != null) appIcon = new Avalonia.Controls.WindowIcon(st);
                }
                catch { }
                return appIcon;
            }
        }

        public static readonly Color Bg = Color.FromRgb(15, 17, 21);
        public static readonly Color Card = Color.FromRgb(24, 27, 33);
        public static readonly Color Input = Color.FromRgb(33, 37, 45);
        public static readonly Color InputHover = Color.FromRgb(40, 45, 54);
        public static readonly Color Border = Color.FromRgb(46, 51, 61);
        public static readonly Color BorderHover = Color.FromRgb(70, 77, 90);
        public static readonly Color Text = Color.FromRgb(232, 234, 238);
        public static readonly Color Muted = Color.FromRgb(139, 147, 161);
        public static readonly Color Disabled = Color.FromRgb(84, 90, 102);
        public static readonly Color Accent = Color.FromRgb(76, 141, 255);
        public static readonly Color AccentHover = Color.FromRgb(106, 161, 255);
        public static readonly Color AccentDown = Color.FromRgb(54, 117, 228);
        public static readonly Color AccentText = Color.FromRgb(138, 180, 255);
        public static readonly Color AccentSoft = Color.FromRgb(26, 40, 66);
        public static readonly Color LogBg = Color.FromRgb(11, 12, 15);
        public static readonly Color Error = Color.FromRgb(255, 116, 116);

        static readonly Dictionary<Color, IBrush> brushes = new Dictionary<Color, IBrush>();
        public static IBrush B(Color c)
        {
            if (!brushes.TryGetValue(c, out var b)) brushes[c] = b = new SolidColorBrush(c).ToImmutable();
            return b;
        }

        public static readonly FontFamily Mono = new FontFamily("Menlo, SF Mono, Cascadia Mono, Consolas, DejaVu Sans Mono, Liberation Mono, monospace");

        /// <summary>Resource overrides that turn Avalonia's dark Fluent theme into this app's look.</summary>
        public static void ApplyResources(IResourceDictionary r)
        {
            void Set(string key, Color c) => r[key] = B(c);
            r["ControlCornerRadius"] = new CornerRadius(7);
            r["OverlayCornerRadius"] = new CornerRadius(9);
            foreach (var k in new[] { "TextControlBackground", "ComboBoxBackground", "ButtonBackground", "RepeatButtonBackground", "ToggleButtonBackground" }) Set(k, Input);
            foreach (var k in new[] { "TextControlBackgroundPointerOver", "ComboBoxBackgroundPointerOver", "ButtonBackgroundPointerOver", "ToggleButtonBackgroundPointerOver" }) Set(k, InputHover);
            foreach (var k in new[] { "TextControlBackgroundFocused" }) Set(k, Input);
            foreach (var k in new[] { "ButtonBackgroundPressed", "ComboBoxBackgroundPressed", "ToggleButtonBackgroundPressed" }) Set(k, Border);
            foreach (var k in new[] { "TextControlBackgroundDisabled", "ButtonBackgroundDisabled", "ComboBoxBackgroundDisabled" }) Set(k, Card);
            foreach (var k in new[] { "TextControlBorderBrush", "ComboBoxBorderBrush", "ButtonBorderBrush" }) Set(k, Border);
            foreach (var k in new[] { "TextControlBorderBrushPointerOver", "ComboBoxBorderBrushPointerOver", "ButtonBorderBrushPointerOver" }) Set(k, BorderHover);
            Set("TextControlBorderBrushFocused", Accent);
            foreach (var k in new[] { "TextControlForeground", "TextControlForegroundFocused", "TextControlForegroundPointerOver", "ComboBoxForeground", "ButtonForeground", "ButtonForegroundPointerOver" }) Set(k, Text);
            foreach (var k in new[] { "TextControlPlaceholderForeground", "TextControlPlaceholderForegroundFocused", "TextControlPlaceholderForegroundPointerOver" }) Set(k, Disabled);
            foreach (var k in new[] { "ButtonForegroundDisabled", "ComboBoxForegroundDisabled", "TextControlForegroundDisabled", "ToggleSwitchContentForegroundDisabled" }) Set(k, Disabled);
            foreach (var k in new[] { "ComboBoxDropDownBackground", "MenuFlyoutPresenterBackground", "FlyoutPresenterBackground", "ToolTipBackground" }) Set(k, Card);
            foreach (var k in new[] { "ComboBoxDropDownBorderBrush", "MenuFlyoutPresenterBorderBrush", "FlyoutBorderThemeBrush", "ToolTipBorderBrush" }) Set(k, Border);
            Set("ToolTipForeground", Text);
            foreach (var k in new[] { "AccentButtonBackground" }) Set(k, Accent);
            foreach (var k in new[] { "AccentButtonBackgroundPointerOver" }) Set(k, AccentHover);
            foreach (var k in new[] { "AccentButtonBackgroundPressed" }) Set(k, AccentDown);
            Set("AccentButtonForeground", Colors.White);
            Set("AccentButtonForegroundPointerOver", Colors.White);
            Set("AccentButtonForegroundPressed", Colors.White);
            Set("AccentButtonBackgroundDisabled", Color.FromRgb(36, 52, 84));
            Set("AccentButtonForegroundDisabled", Color.FromRgb(110, 126, 156));
            Set("ToggleSwitchFillOff", Input);
            Set("ToggleSwitchStrokeOff", BorderHover);
            Set("ToggleSwitchKnobFillOff", Muted);
            Set("TabItemHeaderForegroundUnselected", Muted);
            Set("TabItemHeaderForegroundUnselectedPointerOver", Text);
            Set("TabItemHeaderForegroundSelected", AccentText);
            Set("TabItemHeaderForegroundSelectedPointerOver", AccentText);
            Set("TabItemHeaderSelectedPipeFill", Accent);
            Set("ListBoxItemBackgroundSelected", AccentSoft);
            Set("ListBoxItemBackgroundSelectedPointerOver", AccentSoft);
            Set("ListBoxItemBackgroundPointerOver", Color.FromArgb(0, 0, 0, 0));
        }

        // ------------------------------------------------------------------ factories
        public static TextBlock Label(string text) => new TextBlock
        {
            Text = text, Foreground = B(Text), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0),
        };

        public static TextBlock Hint(string text) => new TextBlock
        {
            Text = text, Foreground = B(Muted), FontSize = 12, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center,
        };

        public static TextBlock Heading(string text, double size = 15) => new TextBlock
        {
            Text = text, Foreground = B(AccentText), FontSize = size, FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center,
        };

        /// <summary>A rounded card with a small upper-case title, like the Windows app's group boxes.</summary>
        public static Border Section(string title, Control content, Thickness? margin = null)
        {
            var stack = new StackPanel { Spacing = 8 };
            if (!string.IsNullOrEmpty(title))
                stack.Children.Add(new TextBlock { Text = title.ToUpperInvariant(), FontSize = 11, FontWeight = FontWeight.SemiBold, Foreground = B(Muted), LetterSpacing = 0.4 });
            stack.Children.Add(content);
            return new Border
            {
                Background = B(Card), BorderBrush = B(Border), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10),
                Padding = new Thickness(14, 10, 14, 12), Margin = margin ?? new Thickness(0, 0, 0, 10), Child = stack,
            };
        }

        /// <summary>A card whose content fills the remaining height (for lists that scroll inside it).</summary>
        public static Border FillCard(string title, Control content)
        {
            var dock = new DockPanel();
            var head = new TextBlock { Text = title.ToUpperInvariant(), FontSize = 11, FontWeight = FontWeight.SemiBold, Foreground = B(Muted), LetterSpacing = 0.4, Margin = new Thickness(0, 0, 0, 8) };
            DockPanel.SetDock(head, Dock.Top);
            dock.Children.Add(head);
            dock.Children.Add(content);
            return new Border
            {
                Background = B(Card), BorderBrush = B(Border), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10),
                Padding = new Thickness(14, 10, 14, 12), Child = dock,
            };
        }

        public static Button Btn(string text, Action click = null, string tip = null, bool primary = false)
        {
            var b = new Button { Content = text, MinHeight = 32, Padding = new Thickness(14, 5), VerticalAlignment = VerticalAlignment.Center };
            if (primary) b.Classes.Add("accent");
            if (click != null) b.Click += (s, e) => click();
            if (tip != null) ToolTip.SetTip(b, tip);
            return b;
        }

        public static ComboBox Combo(IEnumerable<string> items, double width = double.NaN)
        {
            var c = new ComboBox { Width = width, MinHeight = 32, VerticalAlignment = VerticalAlignment.Center };
            foreach (var i in items) c.Items.Add(i);
            return c;
        }

        public static TextBox Field(string watermark = null, double width = double.NaN) => new TextBox
        {
            Watermark = watermark, Width = width, MinHeight = 32, VerticalContentAlignment = VerticalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
        };

        /// <summary>A switch with its label on the right (the Windows app's toggle check boxes).</summary>
        /// <summary>A switch with its label beside it; long labels wrap instead of running under neighbouring controls.</summary>
        public static ToggleSwitch Toggle(string label)
        {
            TextBlock L() => new TextBlock { Text = label, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
            return new ToggleSwitch { OnContent = L(), OffContent = L(), Margin = new Thickness(0, -6, 0, -6), Foreground = B(Text) };
        }

        public static RadioButton Radio(string text, string group) => new RadioButton
        {
            Content = text, GroupName = group, Margin = new Thickness(0, 0, 20, 0), Foreground = B(Text),
        };

        public static T Tip<T>(this T c, string tip) where T : Control { ToolTip.SetTip(c, tip); return c; }
        public static T At<T>(this T c, int row, int col, int colSpan = 1) where T : Control
        {
            Grid.SetRow(c, row); Grid.SetColumn(c, col);
            if (colSpan > 1) Grid.SetColumnSpan(c, colSpan);
            return c;
        }
        public static T With<T>(this T c, Action<T> configure) { configure(c); return c; }

        public static StackPanel Row(double spacing, params Control[] children)
        {
            var p = new StackPanel { Orientation = Orientation.Horizontal, Spacing = spacing };
            foreach (var c in children) p.Children.Add(c);
            return p;
        }

        /// <summary>Like Row, but continues on the next line when the window is too narrow.</summary>
        public static WrapPanel Wrap(params Control[] children)
        {
            var p = new WrapPanel { Orientation = Orientation.Horizontal };
            foreach (var c in children)
            {
                c.Margin = new Thickness(c.Margin.Left, c.Margin.Top, Math.Max(c.Margin.Right, 10), 6);
                p.Children.Add(c);
            }
            return p;
        }

        /// <summary>A label and its control kept together on one line (for Wrap).</summary>
        public static StackPanel Pair(string label, Control c) => Row(10, Label(label).With(l => l.Margin = new Thickness(0)), c);

        public static StackPanel Column(double spacing, params Control[] children)
        {
            var p = new StackPanel { Spacing = spacing };
            foreach (var c in children) p.Children.Add(c);
            return p;
        }
    }
}

namespace YtDlpGui
{
    /// <summary>
    /// A tab that VoiceOver and other macOS accessibility clients can select. On macOS, Avalonia turns the accessibility
    /// "press" action into Invoke, but a plain TabItem only supports Select, so pressing a tab did nothing. This tab
    /// also accepts Invoke (and looks exactly like a TabItem).
    /// </summary>
    public class AccessibleTabItem : Avalonia.Controls.TabItem
    {
        protected override System.Type StyleKeyOverride => typeof(Avalonia.Controls.TabItem);
        protected override Avalonia.Automation.Peers.AutomationPeer OnCreateAutomationPeer() => new Peer(this);

        sealed class Peer : Avalonia.Automation.Peers.ListItemAutomationPeer, Avalonia.Automation.Provider.IInvokeProvider
        {
            public Peer(AccessibleTabItem owner) : base(owner) { }
            protected override Avalonia.Automation.Peers.AutomationControlType GetAutomationControlTypeCore() =>
                Avalonia.Automation.Peers.AutomationControlType.TabItem;
            public void Invoke() => ((Avalonia.Controls.TabItem)Owner).IsSelected = true;
        }
    }
}

namespace YtDlpGui
{
    /// <summary>
    /// A menu item that VoiceOver and other macOS accessibility clients can choose. Avalonia's menu items expose no
    /// accessibility action, so pressing one did nothing; this one runs its Click handlers and closes the menu.
    /// </summary>
    public class AccessibleMenuItem : Avalonia.Controls.MenuItem
    {
        protected override System.Type StyleKeyOverride => typeof(Avalonia.Controls.MenuItem);
        protected override Avalonia.Automation.Peers.AutomationPeer OnCreateAutomationPeer() => new Peer(this);

        sealed class Peer : Avalonia.Automation.Peers.ControlAutomationPeer, Avalonia.Automation.Provider.IInvokeProvider
        {
            public Peer(AccessibleMenuItem owner) : base(owner) { }
            protected override Avalonia.Automation.Peers.AutomationControlType GetAutomationControlTypeCore() =>
                Avalonia.Automation.Peers.AutomationControlType.MenuItem;
            public void Invoke()
            {
                var item = (Avalonia.Controls.MenuItem)Owner;
                if (!item.IsEffectivelyEnabled) return;
                item.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Avalonia.Controls.MenuItem.ClickEvent));
                Avalonia.LogicalTree.LogicalExtensions.FindLogicalAncestorOfType<Avalonia.Controls.MenuBase>(item)?.Close();
            }
        }
    }
}
