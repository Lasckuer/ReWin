using System;
using System.IO;
using System.Text;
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
            bool resume = false;
            bool restorePoint = false;
            bool runPostCommands = false;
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

                // Headless CLI: ReWin.exe cache snapshot.rewin.json [-o cacheDir]
                if (string.Equals(args[0], "cache", StringComparison.OrdinalIgnoreCase))
                {
                    string snapPath = null;
                    string cacheDir = null;
                    for (int i = 1; i < args.Length; i++)
                    {
                        if ((args[i] == "-o" || args[i] == "--out") && i + 1 < args.Length) cacheDir = args[++i];
                        else if (!args[i].StartsWith("-") && snapPath == null) snapPath = args[i];
                    }
                    return RunHeadlessCache(snapPath, cacheDir);
                }

                // Headless CLI: ReWin.exe unattend -o autounattend.xml [--snapshot file_or_url] [--user Name]
                if (string.Equals(args[0], "unattend", StringComparison.OrdinalIgnoreCase))
                {
                    string outXml = "autounattend.xml";
                    string snapRef = Environment.MachineName.ToLowerInvariant() + ".rewin.json";
                    string userName = Environment.UserName;
                    for (int i = 1; i < args.Length; i++)
                    {
                        if ((args[i] == "-o" || args[i] == "--out") && i + 1 < args.Length) outXml = args[++i];
                        else if (args[i] == "--snapshot" && i + 1 < args.Length) snapRef = args[++i];
                        else if (args[i] == "--user" && i + 1 < args.Length) userName = args[++i];
                    }
                    return RunHeadlessUnattend(outXml, snapRef, userName);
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
                    else if (string.Equals(a, "--resume", StringComparison.OrdinalIgnoreCase)) resume = true;
                    else if (string.Equals(a, "--restore-point", StringComparison.OrdinalIgnoreCase)) restorePoint = true;
                    else if (string.Equals(a, "--post-commands", StringComparison.OrdinalIgnoreCase)) runPostCommands = true;
                    else if (string.Equals(a, "--smoke-ui", StringComparison.OrdinalIgnoreCase)) smoke = true;
                    else if (string.Equals(a, "--screenshot", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length) screenshotPath = args[++i];
                    else if (string.Equals(a, "--preset", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length) screenshotPreset = args[++i];
                    else if (JsonCodec.IsRemoteSnapshotRef(a)) { mode = "apply"; file = a; }
                    else if (File.Exists(a) && a.EndsWith(".json", StringComparison.OrdinalIgnoreCase)) { mode = "apply"; file = a; }
                }
            }

            Application app = new Application();
            app.ShutdownMode = ShutdownMode.OnMainWindowClose;
            MainWindow win = new MainWindow(mode, file, auto, resume, restorePoint, runPostCommands);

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
                var debloat = DebloatEngine.CaptureCurrentDebloat();
                var dotfiles = DotfilesEngine.CaptureDotfiles();
                var features = WindowsFeaturesEngine.CaptureCurrentFeatures();
                var dev = DevEnvEngine.Capture();

                ReWinSnapshot snap = new ReWinSnapshot
                {
                    ProfileName = "Снимок " + Environment.MachineName,
                    CapturedAt = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ"),
                    MachineName = Environment.MachineName,
                    WindowsVersion = Environment.OSVersion.VersionString,
                    Apps = apps,
                    Settings = settings,
                    Debloat = debloat,
                    Dotfiles = dotfiles,
                    WindowsFeatures = features,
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

        private static int RunHeadlessCache(string snapPath, string cacheDir)
        {
            if (string.IsNullOrWhiteSpace(snapPath) || !File.Exists(snapPath)) return 1;
            Logger logger = new Logger(null);
            try
            {
                ReWinSnapshot snap = JsonCodec.LoadSnapshot(snapPath);
                if (string.IsNullOrWhiteSpace(cacheDir))
                {
                    string dir = Path.GetDirectoryName(Path.GetFullPath(snapPath));
                    cacheDir = Path.Combine(string.IsNullOrEmpty(dir) ? AppDomain.CurrentDomain.BaseDirectory : dir, "cache");
                }
                ApplyEngine engine = new ApplyEngine(logger, null);
                OfflineCacheResult res = engine.PrepareOfflineCacheAsync(snap.Apps, cacheDir, null, CancellationToken.None).GetAwaiter().GetResult();
                return res.FailedCount == 0 ? 0 : 2;
            }
            catch
            {
                return 1;
            }
        }

        private static int RunHeadlessUnattend(string outXml, string snapRef, string userName)
        {
            try
            {
                string xml = AutomationExporter.GenerateAutounattendXml(snapRef, true, true, userName);
                string dir = Path.GetDirectoryName(Path.GetFullPath(outXml));
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);
                File.WriteAllText(outXml, xml, new UTF8Encoding(false));
                return 0;
            }
            catch
            {
                return 1;
            }
        }
    }
}
