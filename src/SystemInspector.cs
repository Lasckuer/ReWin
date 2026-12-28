using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Principal;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using Microsoft.Win32;

namespace ReWin
{
    public static class SystemInspector
    {
        public static bool IsAdministrator()
        {
            try
            {
                WindowsIdentity id = WindowsIdentity.GetCurrent();
                return id != null && new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
            }
            catch { return false; }
        }

        public static bool RestartAsAdmin(string arguments)
        {
            try
            {
                string exe = Process.GetCurrentProcess().MainModule.FileName;
                Process.Start(new ProcessStartInfo
                {
                    FileName = exe,
                    Arguments = arguments ?? "",
                    UseShellExecute = true,
                    Verb = "runas",
                    WorkingDirectory = AppDomain.CurrentDomain.BaseDirectory
                });
                return true;
            }
            catch { return false; }
        }

        public static string GetWingetVersion()
        {
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo
                {
                    FileName = "winget",
                    Arguments = "--version",
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    CreateNoWindow = true
                };
                using (Process p = Process.Start(psi))
                {
                    if (p == null) return null;
                    string s = p.StandardOutput.ReadToEnd().Trim();
                    if (!p.WaitForExit(5000)) { try { p.Kill(); } catch { } return null; }
                    return (p.ExitCode == 0 && !string.IsNullOrWhiteSpace(s)) ? s : null;
                }
            }
            catch { return null; }
        }

        public static List<string> GetInstalledRegistryNames()
        {
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            List<string> list = new List<string>();
            ReadUninstallHive(Registry.LocalMachine, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall", seen, list);
            ReadUninstallHive(Registry.LocalMachine, @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall", seen, list);
            ReadUninstallHive(Registry.CurrentUser, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall", seen, list);
            return list;
        }

        private static void ReadUninstallHive(RegistryKey root, string path, HashSet<string> seen, List<string> list)
        {
            try
            {
                using (RegistryKey key = root.OpenSubKey(path))
                {
                    if (key == null) return;
                    string[] names = key.GetSubKeyNames();
                    for (int i = 0; i < names.Length; i++)
                    {
                        try
                        {
                            using (RegistryKey sub = key.OpenSubKey(names[i]))
                            {
                                if (sub == null) continue;
                                object val = sub.GetValue("DisplayName");
                                if (val == null) continue;
                                string s = val.ToString().Trim();
                                if (s.Length > 0 && seen.Add(s)) list.Add(s);
                            }
                        }
                        catch { }
                    }
                }
            }
            catch { }
        }

        /// <summary>
        /// Captures currently installed applications using `winget export` and enriches them with
        /// friendly names & fallback direct/GitHub URLs from our curated presets.
        /// </summary>
        public static async Task<List<AppEntry>> CaptureInstalledAppsAsync(List<AppEntry> knownPresets, Logger logger, CancellationToken ct)
        {
            List<AppEntry> captured = new List<AppEntry>();
            HashSet<string> seenIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            Dictionary<string, AppEntry> presetByWinget = new Dictionary<string, AppEntry>(StringComparer.OrdinalIgnoreCase);
            if (knownPresets != null)
            {
                for (int i = 0; i < knownPresets.Count; i++)
                {
                    if (!string.IsNullOrWhiteSpace(knownPresets[i].WingetId))
                        presetByWinget[knownPresets[i].WingetId] = knownPresets[i];
                }
            }

            // 1. Primary: real `winget export` to get exact installable Winget IDs
            string tempExport = Path.Combine(Path.GetTempPath(), "rewin_export_" + Guid.NewGuid().ToString("N") + ".json");
            try
            {
                if (logger != null) logger.Info("Сканирование установленных программ через winget export...");
                string args = string.Format("export -o \"{0}\" --accept-source-agreements --disable-interactivity", tempExport);
                ApplyEngine.ProcessResult res = await ApplyEngine.RunProcessCaptureAsync("winget", args, ct);

                if (File.Exists(tempExport))
                {
                    string json = File.ReadAllText(tempExport, Encoding.UTF8);
                    List<string> exportedIds = ParseWingetExportJson(json);
                    if (logger != null) logger.Ok(string.Format("Winget нашёл {0} пакетов для переноса.", exportedIds.Count));

                    for (int i = 0; i < exportedIds.Count; i++)
                    {
                        string wid = exportedIds[i];
                        if (ShouldFilterNoisePackage(wid)) continue;
                        if (!seenIds.Add(wid)) continue;

                        AppEntry preset;
                        if (presetByWinget.TryGetValue(wid, out preset))
                        {
                            captured.Add(CloneApp(preset));
                        }
                        else
                        {
                            captured.Add(new AppEntry
                            {
                                Id = MakeSafeId(wid),
                                Name = HumanizeWingetId(wid),
                                Category = GuessCategory(wid),
                                Source = "winget",
                                WingetId = wid,
                                DetectName = HumanizeWingetId(wid),
                                IsSelected = true,
                                IsInstalled = true
                            });
                        }
                    }
                }
                else if (logger != null)
                {
                    logger.Warn("winget export не создал файл (код " + res.ExitCode + "). Используется сканирование реестра.");
                }
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex)
            {
                if (logger != null) logger.Warn("Ошибка winget export: " + ex.Message + ". Используется сканирование реестра.");
            }
            finally
            {
                try { if (File.Exists(tempExport)) File.Delete(tempExport); } catch { }
            }

            // 2. Supplement: match known presets against Registry/Paths in case winget missed them or winget isn't installed
            List<string> regNames = GetInstalledRegistryNames();
            if (knownPresets != null)
            {
                for (int i = 0; i < knownPresets.Count; i++)
                {
                    AppEntry p = knownPresets[i];
                    string key = !string.IsNullOrWhiteSpace(p.WingetId) ? p.WingetId : p.Id;
                    if (seenIds.Contains(key)) continue;

                    if (IsAppInstalled(p, regNames))
                    {
                        seenIds.Add(key);
                        AppEntry copy = CloneApp(p);
                        copy.IsInstalled = true;
                        copy.IsSelected = true;
                        captured.Add(copy);
                    }
                }
            }

            captured.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
            return captured;
        }

        public static List<string> ParseWingetExportJson(string json)
        {
            List<string> ids = new List<string>();
            JavaScriptSerializer js = new JavaScriptSerializer();
            js.MaxJsonLength = 10 * 1024 * 1024;
            Dictionary<string, object> root = js.Deserialize<Dictionary<string, object>>(json);
            if (root == null || !root.ContainsKey("Sources")) return ids;

            ArrayList sources = root["Sources"] as ArrayList;
            if (sources == null) return ids;

            for (int s = 0; s < sources.Count; s++)
            {
                Dictionary<string, object> src = sources[s] as Dictionary<string, object>;
                if (src == null || !src.ContainsKey("Packages")) continue;
                ArrayList pkgs = src["Packages"] as ArrayList;
                if (pkgs == null) continue;

                for (int p = 0; p < pkgs.Count; p++)
                {
                    Dictionary<string, object> pkg = pkgs[p] as Dictionary<string, object>;
                    if (pkg == null) continue;
                    object idObj;
                    if (pkg.TryGetValue("PackageIdentifier", out idObj) && idObj != null)
                    {
                        string wid = idObj.ToString().Trim();
                        if (wid.Length > 0) ids.Add(wid);
                    }
                }
            }
            return ids;
        }

        public static bool IsAppInstalled(AppEntry app, List<string> regNames)
        {
            if (app == null) return false;

            if (!string.IsNullOrWhiteSpace(app.DetectPath))
            {
                string[] paths = app.DetectPath.Split(new char[] { '|' }, StringSplitOptions.RemoveEmptyEntries);
                for (int i = 0; i < paths.Length; i++)
                {
                    string exp = Environment.ExpandEnvironmentVariables(paths[i].Trim());
                    if (PathExistsWithWildcard(exp)) return true;
                }
            }

            if (string.Equals(app.Source, "zip", StringComparison.OrdinalIgnoreCase))
            {
                string root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "ReWin");
                string dir = Path.Combine(root, string.IsNullOrWhiteSpace(app.ZipDir) ? MakeSafeId(app.Id) : app.ZipDir);
                if (!string.IsNullOrWhiteSpace(app.ZipExe) && File.Exists(Path.Combine(dir, app.ZipExe))) return true;
                if (string.IsNullOrWhiteSpace(app.ZipExe) && Directory.Exists(dir) && Directory.GetFiles(dir).Length > 0) return true;
            }

            if (regNames != null)
            {
                string detect = !string.IsNullOrWhiteSpace(app.DetectName) ? app.DetectName : app.Name;
                if (!string.IsNullOrWhiteSpace(detect))
                {
                    string[] needles = detect.Split(new char[] { '|' }, StringSplitOptions.RemoveEmptyEntries);
                    for (int n = 0; n < needles.Length; n++)
                    {
                        string needle = needles[n].Trim();
                        if (needle.Length < 2) continue;
                        for (int r = 0; r < regNames.Count; r++)
                        {
                            if (regNames[r].IndexOf(needle, StringComparison.OrdinalIgnoreCase) >= 0) return true;
                        }
                    }
                }
            }

            return false;
        }

        public static bool PathExistsWithWildcard(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) return false;
            if (path.IndexOf('*') < 0 && path.IndexOf('?') < 0) return File.Exists(path) || Directory.Exists(path);

            try
            {
                string[] parts = path.Split(new char[] { '\\', '/' });
                if (parts.Length == 0 || !parts[0].EndsWith(":")) return false;
                List<string> dirs = new List<string> { parts[0] + "\\" };

                for (int i = 1; i < parts.Length; i++)
                {
                    string seg = parts[i];
                    if (string.IsNullOrEmpty(seg)) continue;
                    bool last = (i == parts.Length - 1);
                    List<string> next = new List<string>();
                    for (int d = 0; d < dirs.Count; d++)
                    {
                        if (!Directory.Exists(dirs[d])) continue;
                        if (seg.IndexOf('*') >= 0 || seg.IndexOf('?') >= 0)
                        {
                            if (last)
                            {
                                if (Directory.GetFiles(dirs[d], seg).Length > 0 || Directory.GetDirectories(dirs[d], seg).Length > 0) return true;
                            }
                            else
                            {
                                next.AddRange(Directory.GetDirectories(dirs[d], seg));
                            }
                        }
                        else
                        {
                            string comb = Path.Combine(dirs[d], seg);
                            if (last) { if (File.Exists(comb) || Directory.Exists(comb)) return true; }
                            else if (Directory.Exists(comb)) next.Add(comb);
                        }
                    }
                    dirs = next;
                    if (dirs.Count == 0) return false;
                }
            }
            catch { }
            return false;
        }

        private static bool ShouldFilterNoisePackage(string wid)
        {
            string l = wid.ToLowerInvariant();
            if (l.StartsWith("microsoft.windowsappruntime")) return true;
            if (l.StartsWith("microsoft.ui.xaml")) return true;
            if (l.StartsWith("microsoft.vclibs")) return true;
            if (l.StartsWith("microsoft.appinstaller")) return true;
            if (l.StartsWith("microsoft.edge")) return true;
            if (l.StartsWith("microsoft.onedrive")) return true;
            if (l.StartsWith("arp\\")) return true;
            return false;
        }

        private static string HumanizeWingetId(string wid)
        {
            int dot = wid.IndexOf('.');
            if (dot >= 0 && dot < wid.Length - 1)
            {
                return wid.Substring(dot + 1).Replace('.', ' ');
            }
            return wid;
        }

        private static string GuessCategory(string wid)
        {
            string l = wid.ToLowerInvariant();
            if (l.Contains("chrome") || l.Contains("firefox") || l.Contains("brave") || l.Contains("opera") || l.Contains("zen")) return "Браузеры";
            if (l.Contains("steam") || l.Contains("epic") || l.Contains("battle") || l.Contains("ubisoft") || l.Contains("ea.") || l.Contains("directx")) return "Игры";
            if (l.Contains("git") || l.Contains("code") || l.Contains("python") || l.Contains("node") || l.Contains("docker") || l.Contains("jetbrains") || l.Contains("dotnet") || l.Contains("terminal")) return "Разработка";
            if (l.Contains("telegram") || l.Contains("discord") || l.Contains("vlc") || l.Contains("obs") || l.Contains("spotify") || l.Contains("torrent")) return "Медиа и связь";
            return "Утилиты";
        }

        public static string MakeSafeId(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return "app";
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < raw.Length; i++)
            {
                char c = raw[i];
                if (char.IsLetterOrDigit(c) || c == '_' || c == '-') sb.Append(char.ToLowerInvariant(c));
                else sb.Append('_');
            }
            return sb.ToString();
        }

        private static AppEntry CloneApp(AppEntry a)
        {
            return new AppEntry
            {
                Id = a.Id,
                Name = a.Name,
                Category = a.Category,
                Source = a.Source,
                WingetId = a.WingetId,
                DirectUrl = a.DirectUrl,
                GithubRepo = a.GithubRepo,
                AssetPattern = a.AssetPattern,
                SilentArgs = a.SilentArgs,
                Sha256 = a.Sha256,
                DetectName = a.DetectName,
                DetectPath = a.DetectPath,
                ZipDir = a.ZipDir,
                ZipExe = a.ZipExe,
                AddToPath = a.AddToPath,
                CreateShortcut = a.CreateShortcut,
                Profiles = a.Profiles != null ? new List<string>(a.Profiles) : new List<string>(),
                IsSelected = true,
                IsInstalled = true
            };
        }
    }
}
