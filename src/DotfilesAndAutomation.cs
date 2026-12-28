using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Security;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using Microsoft.Win32;

namespace ReWin
{
    public static class DotfilesEngine
    {
        private const int MaxFileBytes = 256 * 1024; // 256 KB safety cap per config file

        private class DotfileSpec
        {
            public string Id;
            public string Name;
            public string PortablePath;
            public bool SanitizeGitSecrets;
        }

        private static List<DotfileSpec> GetKnownSpecs()
        {
            return new List<DotfileSpec>
            {
                new DotfileSpec
                {
                    Id = "windows_terminal",
                    Name = "Windows Terminal (settings.json)",
                    PortablePath = @"%LOCALAPPDATA%\Packages\Microsoft.WindowsTerminal_8wekyb3d8bbwe\LocalState\settings.json"
                },
                new DotfileSpec
                {
                    Id = "vscode_settings",
                    Name = "VS Code (settings.json)",
                    PortablePath = @"%APPDATA%\Code\User\settings.json"
                },
                new DotfileSpec
                {
                    Id = "vscode_keybindings",
                    Name = "VS Code (keybindings.json)",
                    PortablePath = @"%APPDATA%\Code\User\keybindings.json"
                },
                new DotfileSpec
                {
                    Id = "ps5_profile",
                    Name = "PowerShell 5.1 ($PROFILE)",
                    PortablePath = @"%USERPROFILE%\Documents\WindowsPowerShell\Microsoft.PowerShell_profile.ps1"
                },
                new DotfileSpec
                {
                    Id = "ps7_profile",
                    Name = "PowerShell 7+ ($PROFILE)",
                    PortablePath = @"%USERPROFILE%\Documents\PowerShell\Microsoft.PowerShell_profile.ps1"
                },
                new DotfileSpec
                {
                    Id = "gitconfig",
                    Name = "Git конфигурация (.gitconfig)",
                    PortablePath = @"%USERPROFILE%\.gitconfig",
                    SanitizeGitSecrets = true
                },
                new DotfileSpec
                {
                    Id = "ssh_config",
                    Name = "SSH Config (без ключей)",
                    PortablePath = @"%USERPROFILE%\.ssh\config"
                }
            };
        }

        public static List<DotfileEntry> CaptureDotfiles()
        {
            List<DotfileEntry> list = new List<DotfileEntry>();
            List<DotfileSpec> specs = GetKnownSpecs();

            for (int i = 0; i < specs.Count; i++)
            {
                DotfileSpec sp = specs[i];
                try
                {
                    string realPath = Environment.ExpandEnvironmentVariables(sp.PortablePath);
                    if (!File.Exists(realPath)) continue;
                    FileInfo fi = new FileInfo(realPath);
                    if (fi.Length == 0 || fi.Length > MaxFileBytes) continue;

                    string content = File.ReadAllText(realPath, Encoding.UTF8);
                    if (sp.SanitizeGitSecrets) content = SanitizeGitConfig(content);

                    list.Add(new DotfileEntry
                    {
                        Id = sp.Id,
                        Name = sp.Name,
                        TargetPath = sp.PortablePath,
                        Content = content,
                        ExistsLocally = true,
                        MatchesCurrent = true,
                        IsSelected = true
                    });
                }
                catch { }
            }
            return list;
        }

        /// <summary>
        /// Strips inline credentials (https://user:token@host) from .gitconfig so personal tokens never leak into snapshots.
        /// </summary>
        public static string SanitizeGitConfig(string content)
        {
            if (string.IsNullOrEmpty(content)) return "";
            return Regex.Replace(content, @"(https?://)([^/\s:@]+):([^/\s@]+)@", "$1", RegexOptions.IgnoreCase);
        }

        public static void ComputeDiffAgainstCurrent(List<DotfileEntry> dotfiles)
        {
            if (dotfiles == null) return;
            for (int i = 0; i < dotfiles.Count; i++)
            {
                DotfileEntry df = dotfiles[i];
                try
                {
                    string realPath = ExpandAndValidateTargetPath(df.TargetPath);
                    if (realPath != null && File.Exists(realPath))
                    {
                        df.ExistsLocally = true;
                        string cur = File.ReadAllText(realPath, Encoding.UTF8);
                        df.MatchesCurrent = NormalizeNewlines(cur) == NormalizeNewlines(df.Content ?? "");
                    }
                    else
                    {
                        df.ExistsLocally = false;
                        df.MatchesCurrent = false;
                    }
                    df.IsSelected = !df.MatchesCurrent;
                }
                catch
                {
                    df.ExistsLocally = false;
                    df.MatchesCurrent = false;
                    df.IsSelected = true;
                }
            }
        }

        public static bool RestoreDotfile(DotfileEntry entry, Logger logger, out string error, string customBackupRoot = null)
        {
            error = null;
            try
            {
                string realPath = ExpandAndValidateTargetPath(entry.TargetPath);
                if (string.IsNullOrEmpty(realPath))
                {
                    error = "Небезопасный путь файла";
                    return false;
                }

                // Never allow overwriting SSH private keys via crafted snapshots
                string fn = (Path.GetFileName(realPath) ?? "").ToLowerInvariant();
                if (fn.StartsWith("id_rsa") || fn.StartsWith("id_ed25519") || fn.EndsWith(".pem") || fn.EndsWith(".ppk"))
                {
                    error = "Запись приватных ключей заблокирована";
                    return false;
                }

                if (File.Exists(realPath))
                {
                    string backupBase = !string.IsNullOrWhiteSpace(customBackupRoot)
                        ? customBackupRoot
                        : Path.Combine(SettingsEngine.GetBackupsDirectory(), "dotfiles", DateTime.Now.ToString("yyyyMMdd-HHmmss"));
                    Directory.CreateDirectory(backupBase);
                    string bName = SystemInspector.MakeSafeId(entry.Id ?? "dotfile") + "_" + Path.GetFileName(realPath);
                    File.Copy(realPath, Path.Combine(backupBase, bName), true);
                }

                string dir = Path.GetDirectoryName(realPath);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);
                File.WriteAllText(realPath, entry.Content ?? "", new UTF8Encoding(false));
                if (logger != null) logger.Ok("[Конфиг] " + entry.Name + " -> " + realPath);
                return true;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                if (logger != null) logger.Error("[Конфиг] " + entry.Name + ": " + ex.Message);
                return false;
            }
        }

        public static string ExpandAndValidateTargetPath(string targetPath)
        {
            if (string.IsNullOrWhiteSpace(targetPath)) return null;
            if (targetPath.Contains("..")) return null;
            string expanded = Environment.ExpandEnvironmentVariables(targetPath.Trim());
            string full = Path.GetFullPath(expanded);
            // Restrict writes to user profile / temp to prevent arbitrary system overwrite from untrusted snapshots
            string userProfile = Path.GetFullPath(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));
            string tempDir = Path.GetFullPath(Path.GetTempPath());
            if (!full.StartsWith(userProfile, StringComparison.OrdinalIgnoreCase) &&
                !full.StartsWith(tempDir, StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }
            return full;
        }

        private static string NormalizeNewlines(string s)
        {
            return (s ?? "").Replace("\r\n", "\n").TrimEnd('\n');
        }
    }

    public static class ResumeManager
    {
        private const string RunOnceKeyPath = @"Software\Microsoft\Windows\CurrentVersion\RunOnce";
        private const string RunOnceValueName = "ReWinResume";

        public static string GetDefaultCheckpointPath()
        {
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ReWin", "resume.json");
        }

        public static void SaveCheckpoint(ResumeCheckpoint cp, string customPath = null)
        {
            string path = string.IsNullOrWhiteSpace(customPath) ? GetDefaultCheckpointPath() : customPath;
            string dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);

            Dictionary<string, object> root = new Dictionary<string, object>();
            root["snapshotPath"] = cp.SnapshotPath ?? "";
            root["createdAt"] = cp.CreatedAt ?? DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ");
            root["completedAppIds"] = cp.CompletedAppIds ?? new List<string>();
            root["skipInstalled"] = cp.SkipInstalled;
            root["settingsDone"] = cp.SettingsDone;
            root["debloatDone"] = cp.DebloatDone;
            root["dotfilesDone"] = cp.DotfilesDone;
            root["featuresDone"] = cp.FeaturesDone;
            root["devEnvDone"] = cp.DevEnvDone;

            StringBuilder sb = new StringBuilder();
            JsonCodec.WritePretty(sb, root, 0);
            sb.AppendLine();
            File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));
        }

        public static ResumeCheckpoint LoadCheckpoint(string customPath = null)
        {
            string path = string.IsNullOrWhiteSpace(customPath) ? GetDefaultCheckpointPath() : customPath;
            if (!File.Exists(path)) return null;
            try
            {
                string json = File.ReadAllText(path, Encoding.UTF8);
                JavaScriptSerializer js = new JavaScriptSerializer();
                Dictionary<string, object> root = js.Deserialize<Dictionary<string, object>>(json);
                if (root == null) return null;
                return new ResumeCheckpoint
                {
                    SnapshotPath = JsonCodec.Str(root, "snapshotPath", ""),
                    CreatedAt = JsonCodec.Str(root, "createdAt", ""),
                    CompletedAppIds = JsonCodec.StrList(root, "completedAppIds"),
                    SkipInstalled = JsonCodec.Bool(root, "skipInstalled", true),
                    SettingsDone = JsonCodec.Bool(root, "settingsDone", false),
                    DebloatDone = JsonCodec.Bool(root, "debloatDone", false),
                    DotfilesDone = JsonCodec.Bool(root, "dotfilesDone", false),
                    FeaturesDone = JsonCodec.Bool(root, "featuresDone", false),
                    DevEnvDone = JsonCodec.Bool(root, "devEnvDone", false)
                };
            }
            catch { return null; }
        }

        public static void ClearCheckpoint(string customPath = null, bool clearRunOnce = true)
        {
            string path = string.IsNullOrWhiteSpace(customPath) ? GetDefaultCheckpointPath() : customPath;
            try { if (File.Exists(path)) File.Delete(path); } catch { }
            if (clearRunOnce) UnregisterRunOnce();
        }

        public static bool RegisterRunOnce(string exePath, Logger logger)
        {
            try
            {
                using (RegistryKey k = Registry.CurrentUser.CreateSubKey(RunOnceKeyPath))
                {
                    if (k == null) return false;
                    string cmd = string.Format("\"{0}\" --resume", exePath);
                    k.SetValue(RunOnceValueName, cmd, RegistryValueKind.String);
                    if (logger != null) logger.Ok("Зарегистрировано автопродолжение после перезагрузки (HKCU\\...\\RunOnce).");
                    return true;
                }
            }
            catch (Exception ex)
            {
                if (logger != null) logger.Warn("Не удалось записать RunOnce: " + ex.Message);
                return false;
            }
        }

        public static void UnregisterRunOnce()
        {
            try
            {
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(RunOnceKeyPath, true))
                {
                    if (k != null) k.DeleteValue(RunOnceValueName, false);
                }
            }
            catch { }
        }
    }

    public static class AutomationExporter
    {
        /// <summary>
        /// Generates a clean Windows 10/11 autounattend.xml file with FirstLogonCommands that automatically
        /// locates ReWin.exe on any attached USB drive (or C:\ReWin) and applies the snapshot on first logon.
        /// </summary>
        public static string GenerateAutounattendXml(
            string snapshotFileOrUrl,
            bool bypassWin11Checks,
            bool skipMsAccount,
            string localUserName)
        {
            string user = string.IsNullOrWhiteSpace(localUserName) ? "User" : localUserName.Trim();
            string snapRef = string.IsNullOrWhiteSpace(snapshotFileOrUrl) ? "snapshot.rewin.json" : snapshotFileOrUrl.Trim();
            bool isRemote = JsonCodec.IsRemoteSnapshotRef(snapRef);

            StringBuilder sb = new StringBuilder();
            sb.AppendLine("<?xml version=\"1.0\" encoding=\"utf-8\"?>");
            sb.AppendLine("<unattend xmlns=\"urn:schemas-microsoft-com:unattend\">");

            // 1. windowsPE pass: optional Win11 TPM/RAM/SecureBoot bypass
            if (bypassWin11Checks)
            {
                sb.AppendLine("  <settings pass=\"windowsPE\">");
                sb.AppendLine("    <component name=\"Microsoft-Windows-Setup\" processorArchitecture=\"amd64\" publicKeyToken=\"31bf3856ad364e35\" language=\"neutral\" versionScope=\"nonSxS\">");
                sb.AppendLine("      <RunSynchronous>");
                sb.AppendLine("        <RunSynchronousCommand wcm:action=\"add\" xmlns:wcm=\"http://schemas.microsoft.com/WMIConfig/2002/State\">");
                sb.AppendLine("          <Order>1</Order>");
                sb.AppendLine("          <Path>reg add HKLM\\SYSTEM\\Setup\\LabConfig /v BypassTPMCheck /t REG_DWORD /d 1 /f</Path>");
                sb.AppendLine("        </RunSynchronousCommand>");
                sb.AppendLine("        <RunSynchronousCommand wcm:action=\"add\" xmlns:wcm=\"http://schemas.microsoft.com/WMIConfig/2002/State\">");
                sb.AppendLine("          <Order>2</Order>");
                sb.AppendLine("          <Path>reg add HKLM\\SYSTEM\\Setup\\LabConfig /v BypassSecureBootCheck /t REG_DWORD /d 1 /f</Path>");
                sb.AppendLine("        </RunSynchronousCommand>");
                sb.AppendLine("        <RunSynchronousCommand wcm:action=\"add\" xmlns:wcm=\"http://schemas.microsoft.com/WMIConfig/2002/State\">");
                sb.AppendLine("          <Order>3</Order>");
                sb.AppendLine("          <Path>reg add HKLM\\SYSTEM\\Setup\\LabConfig /v BypassRAMCheck /t REG_DWORD /d 1 /f</Path>");
                sb.AppendLine("        </RunSynchronousCommand>");
                sb.AppendLine("      </RunSynchronous>");
                sb.AppendLine("    </component>");
                sb.AppendLine("  </settings>");
            }

            // 2. specialize pass: BypassNRO for offline local account
            if (skipMsAccount)
            {
                sb.AppendLine("  <settings pass=\"specialize\">");
                sb.AppendLine("    <component name=\"Microsoft-Windows-Deployment\" processorArchitecture=\"amd64\" publicKeyToken=\"31bf3856ad364e35\" language=\"neutral\" versionScope=\"nonSxS\">");
                sb.AppendLine("      <RunSynchronous>");
                sb.AppendLine("        <RunSynchronousCommand wcm:action=\"add\" xmlns:wcm=\"http://schemas.microsoft.com/WMIConfig/2002/State\">");
                sb.AppendLine("          <Order>1</Order>");
                sb.AppendLine("          <Path>reg add HKLM\\SOFTWARE\\Microsoft\\Windows\\CurrentVersion\\OOBE /v BypassNRO /t REG_DWORD /d 1 /f</Path>");
                sb.AppendLine("        </RunSynchronousCommand>");
                sb.AppendLine("      </RunSynchronous>");
                sb.AppendLine("    </component>");
                sb.AppendLine("  </settings>");
            }

            // 3. oobeSystem pass: local account + FirstLogonCommands launching ReWin.exe
            string psBootstrap;
            if (isRemote)
            {
                psBootstrap = string.Format(
                    "powershell.exe -NoProfile -ExecutionPolicy Bypass -Command \"$exe = Get-PSDrive -PSProvider FileSystem | ForEach-Object {{ Join-Path $_.Root 'ReWin.exe' }} | Where-Object {{ Test-Path $_ }} | Select-Object -First 1; if ($exe) {{ Start-Process $exe -ArgumentList 'apply','{0}','--auto' -Verb RunAs }}\"",
                    snapRef.Replace("'", "''"));
            }
            else
            {
                string fileName = Path.GetFileName(snapRef);
                psBootstrap = string.Format(
                    "powershell.exe -NoProfile -ExecutionPolicy Bypass -Command \"$drive = Get-PSDrive -PSProvider FileSystem | Where-Object {{ Test-Path (Join-Path $_.Root 'ReWin.exe') }} | Select-Object -First 1; if ($drive) {{ $exe = Join-Path $drive.Root 'ReWin.exe'; $snap = Join-Path $drive.Root '{0}'; if (Test-Path $snap) {{ Start-Process $exe -ArgumentList 'apply', $snap, '--auto' -Verb RunAs }} else {{ Start-Process $exe -Verb RunAs }} }}\"",
                    fileName.Replace("'", "''"));
            }

            sb.AppendLine("  <settings pass=\"oobeSystem\">");
            sb.AppendLine("    <component name=\"Microsoft-Windows-Shell-Setup\" processorArchitecture=\"amd64\" publicKeyToken=\"31bf3856ad364e35\" language=\"neutral\" versionScope=\"nonSxS\">");
            sb.AppendLine("      <OOBE>");
            sb.AppendLine("        <HideEULAPage>true</HideEULAPage>");
            sb.AppendLine("        <HideOEMRegistrationScreen>true</HideOEMRegistrationScreen>");
            sb.AppendLine("        <HideOnlineAccountScreens>true</HideOnlineAccountScreens>");
            sb.AppendLine("        <HideWirelessSetupInOOBE>false</HideWirelessSetupInOOBE>");
            sb.AppendLine("        <ProtectYourPC>3</ProtectYourPC>");
            sb.AppendLine("      </OOBE>");
            sb.AppendLine("      <UserAccounts>");
            sb.AppendLine("        <LocalAccounts>");
            sb.AppendLine("          <LocalAccount wcm:action=\"add\" xmlns:wcm=\"http://schemas.microsoft.com/WMIConfig/2002/State\">");
            sb.AppendLine("            <Name>" + SecurityElement.Escape(user) + "</Name>");
            sb.AppendLine("            <Group>Administrators</Group>");
            sb.AppendLine("            <Password><Value></Value><PlainText>true</PlainText></Password>");
            sb.AppendLine("          </LocalAccount>");
            sb.AppendLine("        </LocalAccounts>");
            sb.AppendLine("      </UserAccounts>");
            sb.AppendLine("      <FirstLogonCommands>");
            sb.AppendLine("        <SynchronousCommand wcm:action=\"add\" xmlns:wcm=\"http://schemas.microsoft.com/WMIConfig/2002/State\">");
            sb.AppendLine("          <Order>1</Order>");
            sb.AppendLine("          <Description>Run ReWin Snapshot Restore</Description>");
            sb.AppendLine("          <CommandLine>" + SecurityElement.Escape(psBootstrap) + "</CommandLine>");
            sb.AppendLine("        </SynchronousCommand>");
            sb.AppendLine("      </FirstLogonCommands>");
            sb.AppendLine("    </component>");
            sb.AppendLine("  </settings>");
            sb.AppendLine("</unattend>");
            return sb.ToString();
        }
    }
}
