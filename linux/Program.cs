using System;
using System.IO;
using System.Linq;
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;

namespace X3Pro
{
    public class App : Application
    {
        public override void Initialize()
        {
            var theme = new FluentTheme(); theme.Palettes[ThemeVariant.Dark] = new ColorPaletteResources { Accent = Color.Parse("#3EC6E8") };
            Styles.Add(theme); RequestedThemeVariant = ThemeVariant.Dark; Name = "Attack Shark Control";
        }
        public override void OnFrameworkInitializationCompleted()
        {
            var desktop = ApplicationLifetime as IClassicDesktopStyleApplicationLifetime;
            if (desktop != null) desktop.MainWindow = new MainWindow();
            base.OnFrameworkInitializationCompleted();
        }

        // Also used by the XAML previewer.
        public static AppBuilder BuildAvaloniaApp() { return AppBuilder.Configure<App>().UsePlatformDetect().WithInterFont(); }

        [STAThread]
        public static int Main(string[] args)
        {
            var config = Environment.GetEnvironmentVariable("XDG_CONFIG_HOME");
            if (string.IsNullOrEmpty(config)) config = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config");
            Mouse.DataDir = Path.Combine(config, "attack-shark-control"); Directory.CreateDirectory(Mouse.DataDir);
            if (args.Contains("--version")) { Console.WriteLine(typeof(App).Assembly.GetName().Version.ToString(3)); return 0; }
            if (args.Contains(MediaHelper.Arg)) return MediaHelper.Run();
            using (var one = MediaHelper.Lock(Path.Combine(Mouse.DataDir, "settings.lock")))
            {
                if (one == null) { Console.Error.WriteLine("Attack Shark Control is already open."); return 1; }
                return BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
            }
        }
    }
}
