using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;

namespace YtDlpGui
{
    /// <summary>Base for small dialogs: dark, fixed size to content, centred on the owner.</summary>
    public class DialogWindow : Window
    {
        public DialogWindow(string title)
        {
            Title = title;
            if (Ui.AppIcon != null) Icon = Ui.AppIcon;
            Background = Ui.B(Ui.Bg);
            SizeToContent = SizeToContent.WidthAndHeight;
            CanResize = false;
            ShowInTaskbar = false;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            KeyDown += (s, e) => { if (e.Key == Key.Escape) { e.Handled = true; Close(null); } };
        }
    }

    /// <summary>Message box with up to three buttons; returns the clicked button's text (null when closed).</summary>
    public class MessageDialog : DialogWindow
    {
        public MessageDialog(string title, string text, bool warning, string[] buttons, int defaultButton)
            : base(title)
        {
            var icon = new TextBlock
            {
                Text = warning ? "⚠" : "ℹ", FontSize = 26, Foreground = Ui.B(warning ? Ui.Error : Ui.AccentText),
                VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 0, 14, 0),
            };
            var body = new SelectableTextBlock
            {
                Text = text, TextWrapping = TextWrapping.Wrap, MaxWidth = 520, Foreground = Ui.B(Ui.Text), LineHeight = 20,
            };
            var bar = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 18, 0, 0) };
            for (int i = 0; i < buttons.Length; i++)
            {
                string label = buttons[i];
                var b = Ui.Btn(label, () => Close(label), primary: i == defaultButton);
                b.MinWidth = 84;
                b.HorizontalContentAlignment = HorizontalAlignment.Center;
                if (i == defaultButton) b.IsDefault = true;
                bar.Children.Add(b);
            }
            var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), RowDefinitions = new RowDefinitions("*,Auto"), Margin = new Thickness(22, 18, 22, 16) };
            grid.Children.Add(icon.At(0, 0));
            grid.Children.Add(body.At(0, 1));
            grid.Children.Add(bar.At(1, 0, 2));
            Content = grid;
        }

        public static Task<string> Show(Window owner, string text, string title = "yt-dlp GUI", bool warning = false, params string[] buttons)
        {
            if (buttons.Length == 0) buttons = new[] { "OK" };
            var d = new MessageDialog(title, text, warning, buttons, 0);
            return owner != null && owner.IsVisible ? d.ShowDialog<string>(owner) : ShowStandalone(d);
        }

        static Task<string> ShowStandalone(MessageDialog d)
        {
            var tcs = new TaskCompletionSource<string>();
            string result = null;
            d.Closing += (s, e) => { };
            d.Closed += (s, e) => tcs.TrySetResult(result);
            d.Show();
            return tcs.Task;
        }

        public static async Task<bool> Ask(Window owner, string text, bool warning = false, string yes = "Yes", string no = "No")
            => await Show(owner, text, "yt-dlp GUI", warning, yes, no) == yes;

        /// <summary>Yes/No with "No" as the default (for risky choices).</summary>
        public static async Task<bool> AskNoDefault(Window owner, string text)
        {
            var d = new MessageDialog("yt-dlp GUI", text, true, new[] { "No", "Yes" }, 0);
            return await d.ShowDialog<string>(owner) == "Yes";
        }
    }

    /// <summary>Shown once, the first time the program starts (no settings file yet): asks where downloads should be saved.</summary>
    public class FirstRunDialog : DialogWindow
    {
        readonly TextBox pathBox;
        readonly TextBlock info;
        readonly Button okBtn;
        public string Folder { get; private set; }
        public bool Chosen { get; private set; }

        public FirstRunDialog(string suggested) : base("Welcome to yt-dlp GUI")
        {
            Folder = suggested;
            pathBox = Ui.Field(width: 430).With(t => t.Text = suggested)
                         .Tip("Folder where finished downloads are saved. It is created if it doesn't exist.");
            var browse = Ui.Btn("Browse…", async () =>
            {
                var r = await PickFolder(this, pathBox.Text);
                if (r != null) pathBox.Text = r;
            }, "Choose a folder.");
            info = Ui.Hint("");
            okBtn = Ui.Btn("Use this folder", Accept, "Save this as the output folder and continue.", primary: true);
            okBtn.HorizontalAlignment = HorizontalAlignment.Right;
            okBtn.IsDefault = true;

            Content = Ui.Column(6,
                Ui.Heading("Where should downloads go?", 17),
                Ui.Hint("Pick the folder where finished videos and audio files will be saved. You can change it any time on the Paths tab.")
                  .With(h => { h.MaxWidth = 540; h.Margin = new Thickness(0, 0, 0, 10); h.HorizontalAlignment = HorizontalAlignment.Left; }),
                Ui.Row(8, pathBox, browse),
                info.With(i => i.Margin = new Thickness(0, 2, 0, 14)),
                okBtn).With(p => p.Margin = new Thickness(24, 20, 24, 18));

            pathBox.TextChanged += (s, e) => UpdateInfo();
            UpdateInfo();
        }

        void UpdateInfo()
        {
            var p = (pathBox.Text ?? "").Trim();
            bool ok = p.Length > 0 && Path.IsPathRooted(p) && p.IndexOfAny(Path.GetInvalidPathChars()) < 0;
            okBtn.IsEnabled = ok;
            if (!ok) { info.Text = p.Length == 0 ? "Enter or browse for a folder." : "Enter a full path, like " + Platform.DefaultDownloads + "."; return; }
            string text = Directory.Exists(p) ? "Folder exists." : "This folder will be created.";
            var d = Platform.DriveFor(p);
            try { if (d != null && d.IsReady) text += $"  ·  {PreCheck.Bytes(d.AvailableFreeSpace)} free ({d.DriveFormat})"; } catch (Exception) { }
            info.Text = text;
        }

        async void Accept()
        {
            var p = (pathBox.Text ?? "").Trim();
            try { p = Path.GetFullPath(p); Directory.CreateDirectory(p); }
            catch (Exception ex) { await MessageDialog.Show(this, "Couldn't use that folder:\n" + ex.Message, warning: true); return; }
            Folder = p;
            Chosen = true;
            Close(true);
        }

        /// <summary>Folder picker starting at <paramref name="current"/>; null when cancelled.</summary>
        public static async Task<string> PickFolder(TopLevel owner, string current)
        {
            var sp = owner.StorageProvider;
            IStorageFolder start = null;
            try { if (!string.IsNullOrWhiteSpace(current) && Directory.Exists(current)) start = await sp.TryGetFolderFromPathAsync(current); } catch (Exception) { }
            var r = await sp.OpenFolderPickerAsync(new FolderPickerOpenOptions { AllowMultiple = false, SuggestedStartLocation = start });
            return r.Count > 0 ? r[0].TryGetLocalPath() : null;
        }

        public static async Task<string> PickFile(TopLevel owner, string current, string title)
        {
            var sp = owner.StorageProvider;
            IStorageFolder start = null;
            try
            {
                string dir = File.Exists(current) ? Path.GetDirectoryName(current) : Directory.Exists(current) ? current : null;
                if (dir != null) start = await sp.TryGetFolderFromPathAsync(dir);
            }
            catch (Exception) { }
            var r = await sp.OpenFilePickerAsync(new FilePickerOpenOptions { Title = title, AllowMultiple = false, SuggestedStartLocation = start });
            return r.Count > 0 ? r[0].TryGetLocalPath() : null;
        }
    }

    /// <summary>"Reinstall dependencies": choose which of yt-dlp, ffmpeg and Deno to download again.</summary>
    public class ReinstallDialog : DialogWindow
    {
        readonly ToggleSwitch ytdlp, ffmpeg, deno;
        readonly Button okBtn, allBtn;
        public bool YtDlp => ytdlp.IsChecked == true;
        public bool Ffmpeg => ffmpeg.IsChecked == true;
        public bool Deno => deno.IsChecked == true;

        public ReinstallDialog(Settings s) : base("Reinstall dependencies")
        {
            var state = Deps.LoadState();
            string Installed(string key, string path)
            {
                if (!File.Exists(path)) return "Not installed";
                state.TryGetValue(key, out var v);
                return "Installed: " + (string.IsNullOrEmpty(v) ? "unknown version" : v) + "  ·  " + PreCheck.Bytes(new FileInfo(path).Length);
            }
            var list = new StackPanel { Spacing = 2 };
            ToggleSwitch Row(string name, string what, string status, string note, string tip)
            {
                var t = Ui.Toggle(name + "  —  " + what).With(x => x.IsChecked = true).Tip(tip);
                list.Children.Add(t);
                list.Children.Add(Ui.Hint(status + (note != null ? "\n" + note : "")).With(h => { h.Margin = new Thickness(52, -4, 0, 10); h.MaxWidth = 430; h.HorizontalAlignment = HorizontalAlignment.Left; }));
                return t;
            }
            ytdlp = Row("yt-dlp", "latest stable release, " + Deps.YtDlpSize, Installed("yt-dlp", Deps.YtDlpPath), null,
                        "Download the latest stable yt-dlp again, even if the installed one is current.");
            ffmpeg = Row("ffmpeg + ffprobe", Deps.FfmpegSize, Installed("ffmpeg", Deps.FfmpegPath),
                         string.IsNullOrWhiteSpace(s.FfmpegPath) ? null : "You've set your own ffmpeg location, so this copy is only used if that field is cleared.",
                         Platform.IsMac ? "Download the latest ffmpeg and ffprobe release build for Apple Silicon (ffmpeg.martin-riedl.de)."
                                        : "Download the latest ffmpeg and ffprobe build from yt-dlp's FFmpeg-Builds.");
            deno = Row("Deno", "JavaScript runtime for YouTube, " + Deps.DenoSize, Installed("deno", Deps.DenoPath), null,
                       "Download the latest Deno release, the JavaScript runtime yt-dlp uses for YouTube.");

            okBtn = Ui.Btn("Reinstall all", () => Close(true), primary: true);
            okBtn.IsDefault = true;
            var cancel = Ui.Btn("Cancel", () => Close(false));
            allBtn = Ui.Btn("Select none", () =>
            {
                bool anyOff = !(YtDlp && Ffmpeg && Deno);
                ytdlp.IsChecked = ffmpeg.IsChecked = deno.IsChecked = anyOff;
            });
            var buttons = Ui.Row(8, allBtn, cancel, okBtn).With(r => { r.HorizontalAlignment = HorizontalAlignment.Right; r.Margin = new Thickness(0, 6, 0, 0); });

            Content = Ui.Column(6,
                Ui.Heading("Reinstall dependencies", 17),
                Ui.Hint("Choose which tools to download again. Each download is checked against its published checksum before it replaces the current copy.")
                  .With(h => { h.MaxWidth = 480; h.HorizontalAlignment = HorizontalAlignment.Left; h.Margin = new Thickness(0, 0, 0, 8); }),
                Ui.Section("Dependencies", list),
                buttons).With(p => p.Margin = new Thickness(22, 18, 22, 16));

            foreach (var t in new[] { ytdlp, ffmpeg, deno }) t.IsCheckedChanged += (o, e) => Refresh();
            Refresh();
        }

        void Refresh()
        {
            int n = (YtDlp ? 1 : 0) + (Ffmpeg ? 1 : 0) + (Deno ? 1 : 0);
            okBtn.IsEnabled = n > 0;
            okBtn.Content = n == 0 ? "Reinstall selected" : n == 3 ? "Reinstall all" : $"Reinstall {n} selected";
            allBtn.Content = n == 3 ? "Select none" : "Select all";
        }
    }
}
