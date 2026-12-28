using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace ReWin
{
    public static class DebloatEngine
    {
        public static List<DebloatEntry> GetCatalog()
        {
            return new List<DebloatEntry>
            {
                Make("copilot", "Microsoft Copilot (App)", "Microsoft.Copilot", "ИИ и поиск"),
                Make("cortana", "Cortana", "Microsoft.549981C3F5F10", "ИИ и поиск"),
                Make("bing_news", "Microsoft News (Bing News)", "Microsoft.BingNews", "Новости и реклама"),
                Make("bing_weather", "Погода (Bing Weather)", "Microsoft.BingWeather", "Новости и реклама"),
                Make("clipchamp", "Clipchamp (Видеоредактор)", "Clipchamp.Clipchamp", "Встроенные"),
                Make("solitaire", "Microsoft Solitaire Collection", "Microsoft.MicrosoftSolitaireCollection", "Игры"),
                Make("feedback", "Центр отзывов (Feedback Hub)", "Microsoft.WindowsFeedbackHub", "Телеметрия"),
                Make("gethelp", "Получить помощь (Get Help)", "Microsoft.GetHelp", "Встроенные"),
                Make("getstarted", "Советы (Microsoft Tips)", "Microsoft.Getstarted", "Новости и реклама"),
                Make("people", "Люди (Microsoft People)", "Microsoft.People", "Встроенные"),
                Make("power_automate", "Power Automate Desktop", "Microsoft.PowerAutomateDesktop", "Встроенные"),
                Make("todos", "Microsoft To Do", "Microsoft.Todos", "Встроенные"),
                Make("teams", "Microsoft Teams (встроенный)", "MicrosoftTeams", "Связь"),
                Make("yourphone", "Связь с телефоном (Phone Link)", "Microsoft.YourPhone", "Связь"),
                Make("zune_video", "Кино и ТВ (Movies & TV)", "Microsoft.ZuneVideo", "Медиа")
            };
        }

        public static HashSet<string> GetInstalledAppxNames()
        {
            HashSet<string> set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo
                {
                    FileName = "powershell.exe",
                    Arguments = "-NoProfile -NonInteractive -ExecutionPolicy Bypass -Command \"Get-AppxPackage | ForEach-Object { $_.Name }\"",
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    CreateNoWindow = true
                };
                using (Process p = Process.Start(psi))
                {
                    if (p == null) return set;
                    string output = p.StandardOutput.ReadToEnd();
                    if (!p.WaitForExit(12000)) { try { p.Kill(); } catch { } return set; }
                    string[] lines = output.Split(new char[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
                    for (int i = 0; i < lines.Length; i++)
                    {
                        string n = lines[i].Trim();
                        if (n.Length > 0) set.Add(n);
                    }
                }
            }
            catch { }
            return set;
        }

        public static bool MatchesInstalled(string pattern, HashSet<string> installedNames)
        {
            if (string.IsNullOrWhiteSpace(pattern) || installedNames == null || installedNames.Count == 0) return false;
            foreach (string name in installedNames)
            {
                if (name.IndexOf(pattern, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            }
            return false;
        }

        /// <summary>
        /// Captures the bloatware removal state of this machine:
        /// packages that are ABSENT on this tuned Windows are auto-marked ShouldRemove = true.
        /// </summary>
        public static List<DebloatEntry> CaptureCurrentDebloat()
        {
            HashSet<string> installed = GetInstalledAppxNames();
            List<DebloatEntry> list = GetCatalog();
            bool appxQueryWorked = installed.Count > 0;

            for (int i = 0; i < list.Count; i++)
            {
                DebloatEntry e = list[i];
                bool present = MatchesInstalled(e.PackagePattern, installed);
                e.IsPresentNow = present;
                // If user already removed this bloatware on their source PC, recommend removing it on fresh Windows
                e.ShouldRemove = appxQueryWorked ? !present : false;
                e.IsSelected = e.ShouldRemove;
            }
            return list;
        }

        public static void ComputeDiffAgainstCurrent(List<DebloatEntry> entries)
        {
            if (entries == null || entries.Count == 0) return;
            HashSet<string> installed = GetInstalledAppxNames();
            for (int i = 0; i < entries.Count; i++)
            {
                DebloatEntry e = entries[i];
                e.IsPresentNow = MatchesInstalled(e.PackagePattern, installed);
                e.IsSelected = e.ShouldRemove && e.IsPresentNow;
            }
        }

        public static async Task<bool> RemovePackageAsync(DebloatEntry entry, Logger logger, CancellationToken ct)
        {
            if (entry == null || string.IsNullOrWhiteSpace(entry.PackagePattern)) return false;
            string pat = entry.PackagePattern.Replace("'", "").Replace(";", "").Replace("`", "");
            bool isAdmin = SystemInspector.IsAdministrator();

            string cmd = isAdmin
                ? string.Format("Get-AppxPackage -Name '*{0}*' | Remove-AppxPackage -ErrorAction SilentlyContinue; Get-AppxProvisionedPackage -Online | Where-Object {{ $_.DisplayName -like '*{0}*' }} | Remove-AppxProvisionedPackage -Online -ErrorAction SilentlyContinue", pat)
                : string.Format("Get-AppxPackage -Name '*{0}*' | Remove-AppxPackage -ErrorAction SilentlyContinue", pat);

            string psArgs = "-NoProfile -NonInteractive -ExecutionPolicy Bypass -Command \"" + cmd + "\"";
            ApplyEngine.ProcessResult res = await ApplyEngine.RunProcessCaptureAsync("powershell.exe", psArgs, ct);
            if (res.ExitCode == 0)
            {
                if (logger != null) logger.Ok("[Деблоат] Удалён пакет: " + entry.Name + " (" + entry.PackagePattern + ")");
                return true;
            }
            if (logger != null) logger.Warn("[Деблоат] Не удалось удалить " + entry.Name + " (код " + res.ExitCode + ")");
            return false;
        }

        private static DebloatEntry Make(string id, string name, string pattern, string cat)
        {
            return new DebloatEntry
            {
                Id = id,
                Name = name,
                PackagePattern = pattern,
                Category = cat,
                ShouldRemove = false,
                IsSelected = false
            };
        }
    }

    public static class WindowsFeaturesEngine
    {
        public static List<FeatureEntry> CaptureCurrentFeatures()
        {
            List<FeatureEntry> list = new List<FeatureEntry>();

            bool devMode = IsDeveloperModeEnabled();
            list.Add(new FeatureEntry
            {
                Key = "DeveloperMode",
                Name = "Режим разработчика (Developer Mode)",
                Enabled = devMode,
                IsEnabledNow = devMode,
                IsSelected = devMode,
                RequiresAdmin = true,
                DetailHint = @"HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\AppModelUnlock\AllowDevelopmentWithoutDevLicense"
            });

            bool wsl = IsOptionalFeatureEnabled("Microsoft-Windows-Subsystem-Linux");
            list.Add(new FeatureEntry
            {
                Key = "Microsoft-Windows-Subsystem-Linux",
                Name = "WSL (Подсистема Windows для Linux)",
                Enabled = wsl,
                IsEnabledNow = wsl,
                IsSelected = wsl,
                RequiresAdmin = true,
                DetailHint = "dism /Online /Enable-Feature /FeatureName:Microsoft-Windows-Subsystem-Linux /All /NoRestart"
            });

            bool vmp = IsOptionalFeatureEnabled("VirtualMachinePlatform");
            list.Add(new FeatureEntry
            {
                Key = "VirtualMachinePlatform",
                Name = "Платформа виртуальных машин (WSL2)",
                Enabled = vmp,
                IsEnabledNow = vmp,
                IsSelected = vmp,
                RequiresAdmin = true,
                DetailHint = "dism /Online /Enable-Feature /FeatureName:VirtualMachinePlatform /All /NoRestart"
            });

            bool sandbox = IsOptionalFeatureEnabled("Containers-DisposableClientVM");
            list.Add(new FeatureEntry
            {
                Key = "Containers-DisposableClientVM",
                Name = "Песочница Windows (Windows Sandbox)",
                Enabled = sandbox,
                IsEnabledNow = sandbox,
                IsSelected = sandbox,
                RequiresAdmin = true,
                DetailHint = "dism /Online /Enable-Feature /FeatureName:Containers-DisposableClientVM /All /NoRestart"
            });

            bool net35 = IsNetFx3Enabled();
            list.Add(new FeatureEntry
            {
                Key = "NetFx3",
                Name = ".NET Framework 3.5",
                Enabled = net35,
                IsEnabledNow = net35,
                IsSelected = net35,
                RequiresAdmin = true,
                DetailHint = "dism /Online /Enable-Feature /FeatureName:NetFx3 /All /NoRestart"
            });

            return list;
        }

        public static void ComputeDiffAgainstCurrent(List<FeatureEntry> features)
        {
            if (features == null || features.Count == 0) return;
            List<FeatureEntry> nowList = CaptureCurrentFeatures();
            Dictionary<string, FeatureEntry> map = new Dictionary<string, FeatureEntry>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < nowList.Count; i++) map[nowList[i].Key] = nowList[i];

            for (int i = 0; i < features.Count; i++)
            {
                FeatureEntry target = features[i];
                FeatureEntry cur;
                if (map.TryGetValue(target.Key, out cur))
                {
                    target.IsEnabledNow = cur.IsEnabledNow;
                    if (string.IsNullOrWhiteSpace(target.DetailHint)) target.DetailHint = cur.DetailHint;
                    target.IsSelected = !target.MatchesCurrent;
                }
            }
        }

        public static async Task<ExitOutcome> ApplyFeatureAsync(FeatureEntry feature, Logger logger, CancellationToken ct)
        {
            if (feature == null) return ExitOutcome.Failed;
            if (!SystemInspector.IsAdministrator())
            {
                if (logger != null) logger.Warn("[Компонент] " + feature.Name + ": требуются права администратора.");
                return ExitOutcome.Failed;
            }

            if (string.Equals(feature.Key, "DeveloperMode", StringComparison.OrdinalIgnoreCase))
            {
                try
                {
                    using (RegistryKey k = Registry.LocalMachine.CreateSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\AppModelUnlock"))
                    {
                        if (k != null)
                            k.SetValue("AllowDevelopmentWithoutDevLicense", feature.Enabled ? 1 : 0, RegistryValueKind.DWord);
                    }
                    if (logger != null) logger.Ok("[Компонент] Режим разработчика -> " + (feature.Enabled ? "Включён" : "Выключен"));
                    return ExitOutcome.Success;
                }
                catch (Exception ex)
                {
                    if (logger != null) logger.Error("[Компонент] Режим разработчика: " + ex.Message);
                    return ExitOutcome.Failed;
                }
            }

            string action = feature.Enabled ? "/Enable-Feature /All" : "/Disable-Feature";
            string safeKey = feature.Key.Replace("\"", "").Replace(" ", "");
            string args = string.Format("/Online {0} /FeatureName:{1} /NoRestart", action, safeKey);
            if (logger != null) logger.Info("[DISM] " + feature.Name + "...");

            ApplyEngine.ProcessResult res = await ApplyEngine.RunProcessCaptureAsync("dism.exe", args, ct);
            if (res.ExitCode == 0)
            {
                if (logger != null) logger.Ok("[Компонент] " + feature.Name + " применён.");
                return ExitOutcome.Success;
            }
            if (res.ExitCode == 3010 || res.ExitCode == 1641)
            {
                if (logger != null) logger.Ok("[Компонент] " + feature.Name + " применён (требуется перезагрузка).");
                return ExitOutcome.SuccessReboot;
            }

            if (logger != null) logger.Warn("[DISM] " + feature.Name + " вернул код " + res.ExitCode);
            return ExitOutcome.Failed;
        }

        private static bool IsDeveloperModeEnabled()
        {
            try
            {
                using (RegistryKey k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\AppModelUnlock"))
                {
                    if (k == null) return false;
                    object v = k.GetValue("AllowDevelopmentWithoutDevLicense");
                    return v != null && v.ToString() == "1";
                }
            }
            catch { return false; }
        }

        private static bool IsNetFx3Enabled()
        {
            try
            {
                using (RegistryKey k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\NET Framework Setup\NDP\v3.5"))
                {
                    if (k == null) return false;
                    object v = k.GetValue("Install");
                    return v != null && v.ToString() == "1";
                }
            }
            catch { return false; }
        }

        private static bool IsOptionalFeatureEnabled(string featureName)
        {
            // Fast non-elevated heuristics first so capture never blocks or requires UAC
            try
            {
                string sys32 = Environment.GetFolderPath(Environment.SpecialFolder.System);
                if (string.Equals(featureName, "Microsoft-Windows-Subsystem-Linux", StringComparison.OrdinalIgnoreCase))
                {
                    using (RegistryKey k = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\LxssManager"))
                        return k != null;
                }
                if (string.Equals(featureName, "VirtualMachinePlatform", StringComparison.OrdinalIgnoreCase))
                {
                    using (RegistryKey k = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\vmcompute"))
                        return k != null;
                }
                if (string.Equals(featureName, "Containers-DisposableClientVM", StringComparison.OrdinalIgnoreCase))
                {
                    return File.Exists(Path.Combine(sys32, "WindowsSandbox.exe"));
                }
            }
            catch { }
            return false;
        }
    }
}
