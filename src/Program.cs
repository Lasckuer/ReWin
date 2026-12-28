using System;
using System.IO;
using System.Threading;
using System.Windows;

namespace ReWin
{
    public static class Program
    {
        [STAThread]
        public static int Main(string[] args)
        {
            string mode = null;
            string file = null;
            bool auto = false;
            bool smoke = false;
            string screenshotPath = null;
            string screenshotPreset = null;

            if (args != null && args.Length > 0)
            {
                // Headless CLI: ReWin.exe capture -o snapshot.rewin.json
                if (string.Equals(args[0], "capture", StringComparison.OrdinalIgnoreCase))
                {
                    string outFile = Environment.MachineName.ToLowerInvariant() + ".rewin.json";
                    for (int i = 1; i < args.Length; i++)
                    {
                        if ((args[i] == "-o" || args[i] == "--out") && i + 1 < args.Length) outFile = args[++i];
                    }
                    return RunHeadlessCapture(outFile);
                }

                for (int i = 0; i < args.Length; i++)
                {
                    string a = args[i];
                    if (string.Equals(a, "apply", StringComparison.OrdinalIgnoreCase))
                    {
                        mode = "apply";
                        if (i + 1 < args.Length && !args[i + 1].StartsWith("-")) file = args[++i];
                    }
                    else if (string.Equals(a, "--auto", StringComparison.OrdinalIgnoreCase)) auto = true;
                    else if (string.Equals(a, "--smoke-ui", StringComparison.OrdinalIgnoreCase)) smoke = true;
                    else if (string.Equals(a, "--screenshot", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length) screenshotPath = args[++i];
                    else if (string.Equals(a, "--preset", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length) screenshotPreset = args[++i];
                    else if (File.Exists(a) && a.EndsWith(".json", StringComparison.OrdinalIgnoreCase)) { mode = "apply"; file = a; }
                }
            }

            Application app = new Application();
            app.ShutdownMode = ShutdownMode.OnMainWindowClose;
            MainWindow win = new MainWindow(mode, file, auto);

            if (!string.IsNullOrWhiteSpace(screenshotPath))
            {
                win.Loaded += async delegate
                {
                    if (!string.IsNullOrWhiteSpace(screenshotPreset))
                    {
                        await win.LoadPresetIntoApplyAsync("Разработка", screenshotPreset);
                    }
                    await System.Threading.Tasks.Task.Delay(600);
                    win.SaveVisualScreenshot(screenshotPath);
                    win.Close();
                };
            }
            else if (smoke)
            {
                win.Loaded += delegate
                {
                    win.Dispatcher.BeginInvoke(new Action(delegate { win.Close(); }),
                        System.Windows.Threading.DispatcherPriority.ApplicationIdle);
                };
            }

            app.Run(win);
            return 0;
        }

        private static int RunHeadlessCapture(string outPath)
        {
            Logger logger = new Logger(null);
            try
            {
                var presets = JsonCodec.LoadEmbeddedPresets();
                var apps = SystemInspector.CaptureInstalledAppsAsync(presets, logger, CancellationToken.None).GetAwaiter().GetResult();
                var settings = SettingsEngine.CaptureCurrentSettings();
                var dev = DevEnvEngine.Capture();

                ReWinSnapshot snap = new ReWinSnapshot
                {
                    ProfileName = "Снимок " + Environment.MachineName,
                    CapturedAt = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ"),
                    MachineName = Environment.MachineName,
                    WindowsVersion = Environment.OSVersion.VersionString,
                    Apps = apps,
                    Settings = settings,
                    DevEnv = dev
                };
                JsonCodec.SaveSnapshot(outPath, snap);
                return 0;
            }
            catch
            {
                return 1;
            }
        }
    }
}
