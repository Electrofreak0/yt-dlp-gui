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
