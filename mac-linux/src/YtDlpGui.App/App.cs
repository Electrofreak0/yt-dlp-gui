using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;

namespace YtDlpGui
{
    public class App : Application
    {
        public override void Initialize()
        {
            Name = "yt-dlp GUI";                    // shown in the macOS menu bar
            RequestedThemeVariant = ThemeVariant.Dark;
            var fluent = new FluentTheme();
            fluent.Palettes[ThemeVariant.Dark] = new ColorPaletteResources
            {
                Accent = Ui.Accent,
                RegionColor = Ui.Bg,
                AltHigh = Ui.Bg,
                BaseHigh = Ui.Text,
                ChromeMediumLow = Ui.Card,
                ChromeMedium = Ui.Input,
                ChromeLow = Ui.Card,
                ChromeHigh = Ui.Border,
                ErrorText = Ui.Error,
            };
            Styles.Add(fluent);
            // tab headers: the Fluent default is display-sized; make them like the Windows app's pills-sized labels
            Styles.Add(new Style(x => x.OfType<TabItem>())
            {
                Setters =
                {
                    new Setter(TemplatedControl.FontSizeProperty, 14.5),
                    new Setter(TemplatedControl.FontWeightProperty, FontWeight.SemiBold),
                    new Setter(Layoutable.MinHeightProperty, 36.0),
                    new Setter(TemplatedControl.PaddingProperty, new Thickness(12, 0, 12, 0)),
                },
            });
            // macOS app menu: Avalonia's default shows "About Avalonia". An app menu set here, before startup finishes
            // (the code equivalent of NativeMenu.Menu in App.axaml), replaces it with this app's own About.
            var about = new NativeMenuItem("About yt-dlp GUI");
            about.Click += async (s, e) =>
            {
                if ((ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.MainWindow is Window main)
                    await MessageDialog.Show(main,
                        $"yt-dlp GUI {typeof(App).Assembly.GetName().Version?.ToString(3)}\n\n" +
                        "A desktop front end for yt-dlp (github.com/yt-dlp/yt-dlp).\n" +
                        "Uses ffmpeg and Deno, downloaded on first launch.\n\n" +
                        "Source: github.com/Electrofreak0/yt-dlp-gui");
            };
            NativeMenu.SetMenu(this, new NativeMenu { about });
            Ui.ApplyResources(Resources);
            Resources["ContentControlThemeFontFamily"] = new FontFamily("fonts:Inter#Inter");
        }

        public override void OnFrameworkInitializationCompleted()
        {
            if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime d)
            {
                var main = new MainWindow();
                d.MainWindow = main;
                d.ShutdownMode = ShutdownMode.OnMainWindowClose;
                // Quit from the macOS menu (⌘Q) or logging out: save settings and window positions first
                d.ShutdownRequested += (s, e) => main.SaveOnExit();
            }
            base.OnFrameworkInitializationCompleted();
        }
    }
}
