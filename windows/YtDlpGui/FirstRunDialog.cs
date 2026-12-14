using System;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace YtDlpGui
{
    /// <summary>
    /// Shown once, the first time the program starts (no settings file yet): asks where downloads should be saved.
    /// </summary>
    public class FirstRunDialog : Form
    {
        readonly TextBox pathBox;
        readonly Label info;
        readonly ModernButton okBtn;
        readonly ToolTip tips = Theme.CreateToolTip();

        /// <summary>The folder the user chose (created if it didn't exist).</summary>
        public string Folder { get; private set; }

        public FirstRunDialog(string suggested)
        {
            Folder = suggested;
            Text = "Welcome to yt-dlp GUI";
            Font = Theme.UiFont;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = MinimizeBox = false;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch (Exception) { }

            SuspendLayout();
            var root = new TableLayoutPanel
            {
                ColumnCount = 1, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Padding = new Padding(Theme.S(22), Theme.S(18), Theme.S(22), Theme.S(18)), Location = new Point(0, 0),
            };
            root.Controls.Add(new Label { Text = "Where should downloads go?", AutoSize = true, Tag = Theme.AccentTag, Margin = new Padding(3, 0, 3, 4) });
            root.Controls.Add(new Label
            {
                Text = "Pick the folder where finished videos and audio files will be saved. " +
                       "You can change it any time on the Paths tab.",
                AutoSize = true, MaximumSize = new Size(Theme.S(520), 0), Tag = Theme.HintTag, Margin = new Padding(3, 0, 3, 14),
            });

            var row = new TableLayoutPanel { ColumnCount = 2, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Margin = new Padding(0) };
            row.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, Theme.S(430)));
            row.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            pathBox = new TextBox { Text = suggested, Dock = DockStyle.Fill, Margin = new Padding(3, 4, 6, 4) };
            var browse = new ModernButton { Text = "Browse…", AutoSize = true, Margin = new Padding(0, 4, 3, 4) };
            browse.Click += (o, e) => { var r = MainForm.PickFolder(pathBox.Text.Trim()); if (r != null) pathBox.Text = r; };
            row.Controls.Add(pathBox, 0, 0);
            row.Controls.Add(browse, 1, 0);
            root.Controls.Add(row);

            info = new Label { AutoSize = true, MaximumSize = new Size(Theme.S(520), 0), Tag = Theme.HintTag, Margin = new Padding(3, 6, 3, 18) };
            root.Controls.Add(info);

            var buttons = new FlowLayoutPanel { FlowDirection = FlowDirection.RightToLeft, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
                                                Anchor = AnchorStyles.Right, Margin = new Padding(0) };
            okBtn = new ModernButton { Text = "Use this folder", AutoSize = true, Tag = Theme.PrimaryTag };
            okBtn.Click += (o, e) => Accept();
            buttons.Controls.Add(okBtn);
            root.Controls.Add(buttons);

            tips.SetToolTip(pathBox, "Folder where finished downloads are saved. It is created if it doesn't exist.");
            tips.SetToolTip(browse, "Choose a folder.");
            tips.SetToolTip(okBtn, "Save this as the output folder and continue.");

            pathBox.TextChanged += (o, e) => UpdateInfo();
            UpdateInfo();

            Controls.Add(root);
            AcceptButton = okBtn;
            AutoScaleDimensions = new SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;
            ResumeLayout(false);
            PerformLayout();
            Theme.Apply(this);
        }

        void UpdateInfo()
        {
            var p = pathBox.Text.Trim();
            bool ok = IsUsablePath(p);
            okBtn.Enabled = ok;
            if (!ok) { info.Text = p.Length == 0 ? "Enter or browse for a folder." : "Enter a full path, like D:\\Downloads."; return; }
            string text = Directory.Exists(p) ? "Folder exists." : "This folder will be created.";
            try
            {
                var d = new DriveInfo(Path.GetPathRoot(Path.GetFullPath(p)));
                if (d.IsReady) text += $"  ·  {PreCheck.Bytes(d.AvailableFreeSpace)} free on {d.Name.TrimEnd('\\')} ({d.DriveFormat})";
                else text += "  ·  That drive isn't ready.";
            }
            catch (Exception) { }
            info.Text = text;
        }

        static bool IsUsablePath(string p)
        {
            if (string.IsNullOrWhiteSpace(p)) return false;
            try { return Path.IsPathRooted(p) && !string.IsNullOrEmpty(Path.GetPathRoot(Path.GetFullPath(p))) && p.IndexOfAny(Path.GetInvalidPathChars()) < 0; }
            catch (Exception) { return false; }
        }

        void Accept()
        {
            var p = pathBox.Text.Trim();
            try
            {
                p = Path.GetFullPath(p);
                Directory.CreateDirectory(p);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "Couldn't use that folder:\n" + ex.Message, "yt-dlp GUI", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            Folder = p;
            DialogResult = DialogResult.OK;
            Close();
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            Theme.DarkTitleBar(this);
        }
    }
}
