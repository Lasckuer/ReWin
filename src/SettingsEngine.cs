using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace ReWin
{
    public static class SettingsEngine
    {
        private const int SPI_SETMOUSESPEED = 0x0071;
        private const int SPI_SETMOUSE = 0x0004;
        private const int SPIF_UPDATEINIFILE = 0x01;
        private const int SPIF_SENDCHANGE = 0x02;

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool SystemParametersInfo(int uiAction, int uiParam, IntPtr pvParam, int fWinIni);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool SystemParametersInfo(int uiAction, int uiParam, int[] pvParam, int fWinIni);

        public static string GetBackupsDirectory()
        {
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ReWin", "backups");
        }

        public static List<BackupInfo> ListBackups()
        {
            List<BackupInfo> list = new List<BackupInfo>();
            try
            {
                string dir = GetBackupsDirectory();
                if (!Directory.Exists(dir)) return list;
                string[] files = Directory.GetFiles(dir, "*.rewin.json");
                Array.Sort(files, delegate(string a, string b)
                {
                    return File.GetLastWriteTimeUtc(b).CompareTo(File.GetLastWriteTimeUtc(a));
                });

                for (int i = 0; i < files.Length; i++)
                {
                    DateTime dt = File.GetLastWriteTime(files[i]);
                    string name = Path.GetFileName(files[i]);
                    list.Add(new BackupInfo
                    {
                        Path = files[i],
                        FileName = name,
                        CreatedAt = dt,
                        DisplayLabel = string.Format("{0:dd.MM.yyyy HH:mm:ss} ({1})", dt, name)
                    });
                }
            }
            catch { }
            return list;
        }

        /// <summary>
        /// Creates a native Windows System Restore Point before modifying the system.
        /// Requires Administrator rights and enabled System Protection; fails gracefully otherwise.
        /// </summary>
        public static bool CreateSystemRestorePoint(string description, Logger logger)
        {
            if (!SystemInspector.IsAdministrator())
            {
                if (logger != null) logger.Warn("Точка восстановления пропущена: требуются права администратора.");
                return false;
            }

            try
            {
                string desc = string.IsNullOrWhiteSpace(description) ? "ReWin Snapshot Apply" : description.Replace("'", "");
                if (logger != null) logger.Info("Создание точки восстановления Windows: " + desc + "...");

                string psArgs = string.Format(
                    "-NoProfile -NonInteractive -ExecutionPolicy Bypass -Command \"try {{ Checkpoint-Computer -Description '{0}' -RestorePointType 'MODIFY_SETTINGS' -ErrorAction Stop; exit 0 }} catch {{ Write-Error $_.Exception.Message; exit 1 }}\"",
                    desc);

                ProcessStartInfo psi = new ProcessStartInfo
                {
                    FileName = "powershell.exe",
                    Arguments = psArgs,
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    CreateNoWindow = true
                };
                using (Process p = Process.Start(psi))
                {
                    if (p == null) return false;
                    string err = p.StandardError.ReadToEnd().Trim();
                    if (!p.WaitForExit(45000)) { try { p.Kill(); } catch { } return false; }
                    if (p.ExitCode == 0)
                    {
                        if (logger != null) logger.Ok("Точка восстановления Windows создана.");
                        return true;
                    }
                    if (logger != null) logger.Warn("Точка восстановления не создана (Защита системы выключена или лимит 24ч): " + err);
                    return false;
                }
            }
            catch (Exception ex)
            {
                if (logger != null) logger.Warn("Ошибка создания точки восстановления: " + ex.Message);
                return false;
            }
        }

        /// <summary>
        /// Captures the EXACT current state of Windows settings from this machine (24 settings).
        /// </summary>
        public static List<SettingEntry> CaptureCurrentSettings()
        {
            List<SettingEntry> list = new List<SettingEntry>();

            // 1. Explorer
            bool showExt = GetDword(Registry.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "HideFileExt", 1) == 0;
            list.Add(MakeBool("explorer.show_extensions", "Расширения файлов", "Проводник", showExt, "Показаны", "Скрыты", false, true,
                @"HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced\HideFileExt"));

            bool showHidden = GetDword(Registry.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "Hidden", 2) == 1;
            list.Add(MakeBool("explorer.show_hidden", "Скрытые файлы и папки", "Проводник", showHidden, "Показаны", "Скрыты", false, true,
                @"HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced\Hidden"));

            int launchTo = GetDword(Registry.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "LaunchTo", 2);
            list.Add(new SettingEntry
            {
                Key = "explorer.launch_to",
                Name = "Стартовая папка Проводника",
                Category = "Проводник",
                Value = launchTo == 1 ? "this_pc" : "home",
                ValueDisplay = launchTo == 1 ? "Этот компьютер" : "Главная",
                NeedsExplorerRestart = true,
                DetailHint = @"HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced\LaunchTo"
            });

            bool classicMenu = KeyExists(Registry.CurrentUser, @"Software\Classes\CLSID\{86ca1aa0-34aa-4e8b-a509-50c905bae2a2}\InprocServer32");
            list.Add(MakeBool("explorer.classic_context_menu", "Классическое меню ПКМ (Win 11)", "Проводник", classicMenu, "Включено", "Новое Win 11", false, true,
                @"HKCU\Software\Classes\CLSID\{86ca1aa0-34aa-4e8b-a509-50c905bae2a2}\InprocServer32"));

            // 2. Appearance / Personalization
            bool darkApps = GetDword(Registry.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", 1) == 0;
            list.Add(MakeBool("theme.apps", "Тема приложений", "Оформление", darkApps, "Тёмная", "Светлая", false, true,
                @"HKCU\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize\AppsUseLightTheme"));

            bool darkSys = GetDword(Registry.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "SystemUsesLightTheme", 1) == 0;
            list.Add(MakeBool("theme.system", "Тема системы", "Оформление", darkSys, "Тёмная", "Светлая", false, true,
                @"HKCU\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize\SystemUsesLightTheme"));

            bool transparency = GetDword(Registry.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "EnableTransparency", 1) == 1;
            list.Add(MakeBool("theme.transparency", "Прозрачность (Mica / Acrylic)", "Оформление", transparency, "Включена", "Выключена", false, true,
                @"HKCU\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize\EnableTransparency"));

            // 3. Taskbar
            int tbAlign = GetDword(Registry.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "TaskbarAl", 1);
            list.Add(new SettingEntry
            {
                Key = "taskbar.alignment",
                Name = "Выравнивание панели задач",
                Category = "Панель задач",
                Value = tbAlign == 0 ? "left" : "center",
                ValueDisplay = tbAlign == 0 ? "Слева" : "По центру",
                NeedsExplorerRestart = true,
                DetailHint = @"HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced\TaskbarAl"
            });

            int searchMode = GetDword(Registry.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Search", "SearchboxTaskbarMode", 1);
            list.Add(new SettingEntry
            {
                Key = "taskbar.search",
                Name = "Поиск на панели задач",
                Category = "Панель задач",
                Value = searchMode.ToString(),
                ValueDisplay = searchMode == 0 ? "Скрыт" : (searchMode == 1 ? "Иконка" : (searchMode == 3 ? "Иконка и подпись" : "Поле поиска")),
                NeedsExplorerRestart = true,
                DetailHint = @"HKCU\Software\Microsoft\Windows\CurrentVersion\Search\SearchboxTaskbarMode"
            });

            bool widgetsOn = GetDword(Registry.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "TaskbarDa", 1) != 0;
            list.Add(MakeBool("taskbar.widgets", "Кнопка «Виджеты»", "Панель задач", widgetsOn, "Показана", "Скрыта", false, true,
                @"HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced\TaskbarDa"));

            bool showSec = GetDword(Registry.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "ShowSecondsInSystemClock", 0) == 1;
            list.Add(MakeBool("taskbar.seconds", "Секунды в часах", "Панель задач", showSec, "Показаны", "Скрыты", false, true,
                @"HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced\ShowSecondsInSystemClock"));

            // 4. Mouse & Keyboard
            string mouseSens = GetStr(Registry.CurrentUser, @"Control Panel\Mouse", "MouseSensitivity", "10");
            list.Add(new SettingEntry
            {
                Key = "input.mouse_speed",
                Name = "Скорость указателя мыши",
                Category = "Ввод",
                Value = mouseSens,
                ValueDisplay = mouseSens + " / 20",
                DetailHint = @"HKCU\Control Panel\Mouse\MouseSensitivity + SystemParametersInfo(SPI_SETMOUSESPEED)"
            });

            bool mouseAccel = GetStr(Registry.CurrentUser, @"Control Panel\Mouse", "MouseSpeed", "1") != "0";
            list.Add(MakeBool("input.mouse_accel", "Акселерация мыши (точность)", "Ввод", mouseAccel, "Включена", "Выключена", false, false,
                @"HKCU\Control Panel\Mouse\MouseSpeed + SystemParametersInfo(SPI_SETMOUSE)"));

            string stickyFlags = GetStr(Registry.CurrentUser, @"Control Panel\Accessibility\StickyKeys", "Flags", "510");
            bool stickyDisabled = stickyFlags == "506";
            list.Add(MakeBool("input.sticky_keys_off", "Отключить залипание клавиш (5×Shift)", "Ввод", stickyDisabled, "Отключено", "По умолчанию", false, false,
                @"HKCU\Control Panel\Accessibility\StickyKeys\Flags"));

            string langHotkey = GetStr(Registry.CurrentUser, @"Keyboard Layout\Toggle", "Hotkey", "1");
            list.Add(new SettingEntry
            {
                Key = "input.lang_hotkey",
                Name = "Смена раскладки клавиатуры",
                Category = "Ввод",
                Value = langHotkey,
                ValueDisplay = langHotkey == "1" ? "Alt + Shift" : (langHotkey == "2" ? "Ctrl + Shift" : (langHotkey == "3" ? "Не назначено" : "Win + Space")),
                DetailHint = @"HKCU\Keyboard Layout\Toggle\Hotkey"
            });

            // 5. System & Privacy / AI
            bool clipHistory = GetDword(Registry.CurrentUser, @"Software\Microsoft\Clipboard", "EnableClipboardHistory", 0) == 1;
            list.Add(MakeBool("system.clipboard_history", "История буфера обмена (Win + V)", "Система", clipHistory, "Включена", "Выключена", false, false,
                @"HKCU\Software\Microsoft\Clipboard\EnableClipboardHistory"));

            bool gameMode = GetDword(Registry.CurrentUser, @"Software\Microsoft\GameBar", "AutoGameModeEnabled", 1) == 1;
            list.Add(MakeBool("system.game_mode", "Игровой режим Windows", "Система", gameMode, "Включён", "Выключен", false, false,
                @"HKCU\Software\Microsoft\GameBar\AutoGameModeEnabled"));

            string powerGuid = GetActivePowerPlanGuid();
            list.Add(new SettingEntry
            {
                Key = "system.power_plan",
                Name = "Схема питания",
                Category = "Система",
                Value = powerGuid,
                ValueDisplay = FriendlyPowerPlan(powerGuid),
                DetailHint = "powercfg /setactive <GUID>"
            });

            bool adsOff = GetDword(Registry.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "ShowSyncProviderNotifications", 1) == 0;
            list.Add(MakeBool("system.ads_off", "Советы и реклама Windows", "Система", adsOff, "Отключены", "Включены", false, true,
                @"HKCU\Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager\*"));

            bool copilotOff = GetDword(Registry.CurrentUser, @"Software\Policies\Microsoft\Windows\WindowsCopilot", "TurnOffWindowsCopilot", 0) == 1;
            list.Add(MakeBool("privacy.copilot_off", "Windows Copilot", "Приватность", copilotOff, "Отключён", "По умолчанию", false, true,
                @"HKCU\Software\Policies\Microsoft\Windows\WindowsCopilot\TurnOffWindowsCopilot"));

            bool recallOff = GetDword(Registry.CurrentUser, @"Software\Policies\Microsoft\Windows\WindowsAI", "DisableAIDataAnalysis", 0) == 1;
            list.Add(MakeBool("privacy.recall_off", "Windows Recall (ИИ-снимки)", "Приватность", recallOff, "Отключён", "По умолчанию", false, false,
                @"HKCU\Software\Policies\Microsoft\Windows\WindowsAI\DisableAIDataAnalysis"));

            bool bingOff = GetDword(Registry.CurrentUser, @"Software\Policies\Microsoft\Windows\Explorer", "DisableSearchBoxSuggestions", 0) == 1
                        || GetDword(Registry.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Search", "BingSearchEnabled", 1) == 0;
            list.Add(MakeBool("privacy.bing_search_off", "Веб-поиск Bing в Пуске", "Приватность", bingOff, "Отключён", "Включён", false, true,
                @"HKCU\Software\Policies\Microsoft\Windows\Explorer\DisableSearchBoxSuggestions"));

            bool telemetryOff = GetDword(Registry.LocalMachine, @"SOFTWARE\Policies\Microsoft\Windows\DataCollection", "AllowTelemetry", -1) == 0;
            list.Add(MakeBool("privacy.telemetry_off", "Минимальная телеметрия Windows", "Приватность", telemetryOff, "Включена", "По умолчанию", true, false,
                @"HKLM\SOFTWARE\Policies\Microsoft\Windows\DataCollection\AllowTelemetry = 0 (Admin)"));

            bool longPaths = GetDword(Registry.LocalMachine, @"SYSTEM\CurrentControlSet\Control\FileSystem", "LongPathsEnabled", 0) == 1;
            list.Add(MakeBool("system.long_paths", "Длинные пути (> 260 символов)", "Система", longPaths, "Включены", "Выключены", true, false,
                @"HKLM\SYSTEM\CurrentControlSet\Control\FileSystem\LongPathsEnabled (Admin)"));

            return list;
        }

        /// <summary>
        /// Compares a loaded snapshot's settings against the current machine and populates Diff + DetailHint metadata.
        /// </summary>
        public static void ComputeDiffAgainstCurrent(List<SettingEntry> snapshotSettings)
        {
            List<SettingEntry> current = CaptureCurrentSettings();
            Dictionary<string, SettingEntry> curMap = new Dictionary<string, SettingEntry>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < current.Count; i++) curMap[current[i].Key] = current[i];

            for (int i = 0; i < snapshotSettings.Count; i++)
            {
                SettingEntry target = snapshotSettings[i];
                SettingEntry now;
                if (curMap.TryGetValue(target.Key, out now))
                {
                    target.CurrentDisplay = now.ValueDisplay;
                    if (string.IsNullOrWhiteSpace(target.DetailHint)) target.DetailHint = now.DetailHint;
                    target.MatchesCurrent = string.Equals(target.Value, now.Value, StringComparison.OrdinalIgnoreCase);
                    target.IsSelected = !target.MatchesCurrent;
                }
                else
                {
                    target.CurrentDisplay = "—";
                    target.MatchesCurrent = false;
                }
            }
        }

        /// <summary>
        /// Saves a safety backup of the current Windows settings, dotfiles, and DevEnv before applying a snapshot.
        /// </summary>
        public static string SaveSafetyBackup(Logger logger)
        {
            try
            {
                string dir = GetBackupsDirectory();
                Directory.CreateDirectory(dir);
                string file = Path.Combine(dir, string.Format("backup-{0:yyyyMMdd-HHmmss}.rewin.json", DateTime.Now));
                ReWinSnapshot backup = new ReWinSnapshot
                {
                    ProfileName = string.Format("Авто-бэкап ({0:dd.MM.yyyy HH:mm})", DateTime.Now),
                    Settings = CaptureCurrentSettings(),
                    Dotfiles = DotfilesEngine.CaptureDotfiles(),
                    DevEnv = DevEnvEngine.Capture()
                };
                JsonCodec.SaveSnapshot(file, backup);
                if (logger != null) logger.Info("Сохранён авто-бэкап текущих настроек: " + file);
                return file;
            }
            catch (Exception ex)
            {
                if (logger != null) logger.Warn("Не удалось сохранить авто-бэкап: " + ex.Message);
                return null;
            }
        }

        public static bool ApplySetting(SettingEntry s, Logger logger, out string error)
        {
            error = null;
            try
            {
                string v = (s.Value ?? "").Trim();
                bool isTrue = string.Equals(v, "true", StringComparison.OrdinalIgnoreCase) || v == "1";

                switch (s.Key)
                {
                    case "explorer.show_extensions":
                        SetDword(Registry.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "HideFileExt", isTrue ? 0 : 1);
                        break;

                    case "explorer.show_hidden":
                        SetDword(Registry.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "Hidden", isTrue ? 1 : 2);
                        break;

                    case "explorer.launch_to":
                        SetDword(Registry.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "LaunchTo", v == "this_pc" ? 1 : 2);
                        break;

                    case "explorer.classic_context_menu":
                        if (isTrue)
                        {
                            using (RegistryKey k = Registry.CurrentUser.CreateSubKey(@"Software\Classes\CLSID\{86ca1aa0-34aa-4e8b-a509-50c905bae2a2}\InprocServer32"))
                            {
                                if (k != null) k.SetValue("", "", RegistryValueKind.String);
                            }
                        }
                        else
                        {
                            Registry.CurrentUser.DeleteSubKeyTree(@"Software\Classes\CLSID\{86ca1aa0-34aa-4e8b-a509-50c905bae2a2}", false);
                        }
                        break;

                    case "theme.apps":
                        SetDword(Registry.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", isTrue ? 0 : 1);
                        break;

                    case "theme.system":
                        SetDword(Registry.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "SystemUsesLightTheme", isTrue ? 0 : 1);
                        break;

                    case "theme.transparency":
                        SetDword(Registry.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "EnableTransparency", isTrue ? 1 : 0);
                        break;

                    case "taskbar.alignment":
                        SetDword(Registry.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "TaskbarAl", v == "left" ? 0 : 1);
                        break;

                    case "taskbar.search":
                        int sm;
                        if (!int.TryParse(v, out sm)) sm = 0;
                        SetDword(Registry.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Search", "SearchboxTaskbarMode", sm);
                        break;

                    case "taskbar.widgets":
                        SetDword(Registry.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "TaskbarDa", isTrue ? 1 : 0);
                        break;

                    case "taskbar.seconds":
                        SetDword(Registry.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "ShowSecondsInSystemClock", isTrue ? 1 : 0);
                        break;

                    case "input.mouse_speed":
                        int speed;
                        if (!int.TryParse(v, out speed)) speed = 10;
                        if (speed < 1) speed = 1;
                        if (speed > 20) speed = 20;
                        SetStr(Registry.CurrentUser, @"Control Panel\Mouse", "MouseSensitivity", speed.ToString());
                        SystemParametersInfo(SPI_SETMOUSESPEED, 0, new IntPtr(speed), SPIF_UPDATEINIFILE | SPIF_SENDCHANGE);
                        break;

                    case "input.mouse_accel":
                        SetStr(Registry.CurrentUser, @"Control Panel\Mouse", "MouseSpeed", isTrue ? "1" : "0");
                        SetStr(Registry.CurrentUser, @"Control Panel\Mouse", "MouseThreshold1", isTrue ? "6" : "0");
                        SetStr(Registry.CurrentUser, @"Control Panel\Mouse", "MouseThreshold2", isTrue ? "10" : "0");
                        int[] mouseParams = isTrue ? new int[] { 6, 10, 1 } : new int[] { 0, 0, 0 };
                        SystemParametersInfo(SPI_SETMOUSE, 0, mouseParams, SPIF_UPDATEINIFILE | SPIF_SENDCHANGE);
                        break;

                    case "input.sticky_keys_off":
                        SetStr(Registry.CurrentUser, @"Control Panel\Accessibility\StickyKeys", "Flags", isTrue ? "506" : "510");
                        break;

                    case "input.lang_hotkey":
                        SetStr(Registry.CurrentUser, @"Keyboard Layout\Toggle", "Hotkey", v);
                        SetStr(Registry.CurrentUser, @"Keyboard Layout\Toggle", "Language Hotkey", v);
                        break;

                    case "system.clipboard_history":
                        SetDword(Registry.CurrentUser, @"Software\Microsoft\Clipboard", "EnableClipboardHistory", isTrue ? 1 : 0);
                        break;

                    case "system.game_mode":
                        SetDword(Registry.CurrentUser, @"Software\Microsoft\GameBar", "AutoGameModeEnabled", isTrue ? 1 : 0);
                        break;

                    case "system.power_plan":
                        if (!string.IsNullOrWhiteSpace(v))
                        {
                            int rc = RunHidden("powercfg", "/setactive " + v);
                            if (rc != 0)
                            {
                                RunHidden("powercfg", "/duplicatescheme " + v);
                                rc = RunHidden("powercfg", "/setactive " + v);
                                if (rc != 0)
                                {
                                    error = "Схема питания недоступна на этом ПК";
                                    if (logger != null) logger.Warn(s.Name + ": " + error);
                                    return false;
                                }
                            }
                        }
                        break;

                    case "system.ads_off":
                        int adVal = isTrue ? 0 : 1;
                        SetDword(Registry.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "ShowSyncProviderNotifications", adVal);
                        SetDword(Registry.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager", "SubscribedContent-338389Enabled", adVal);
                        SetDword(Registry.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager", "SystemPaneSuggestionsEnabled", adVal);
                        SetDword(Registry.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager", "SoftLandingEnabled", adVal);
                        break;

                    case "privacy.copilot_off":
                        SetDword(Registry.CurrentUser, @"Software\Policies\Microsoft\Windows\WindowsCopilot", "TurnOffWindowsCopilot", isTrue ? 1 : 0);
                        break;

                    case "privacy.recall_off":
                        SetDword(Registry.CurrentUser, @"Software\Policies\Microsoft\Windows\WindowsAI", "DisableAIDataAnalysis", isTrue ? 1 : 0);
                        break;

                    case "privacy.bing_search_off":
                        SetDword(Registry.CurrentUser, @"Software\Policies\Microsoft\Windows\Explorer", "DisableSearchBoxSuggestions", isTrue ? 1 : 0);
                        SetDword(Registry.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Search", "BingSearchEnabled", isTrue ? 0 : 1);
                        break;

                    case "privacy.telemetry_off":
                        if (!SystemInspector.IsAdministrator())
                        {
                            error = "Нужны права администратора";
                            return false;
                        }
                        if (isTrue)
                            SetDword(Registry.LocalMachine, @"SOFTWARE\Policies\Microsoft\Windows\DataCollection", "AllowTelemetry", 0);
                        else
                            DeleteValueSafe(Registry.LocalMachine, @"SOFTWARE\Policies\Microsoft\Windows\DataCollection", "AllowTelemetry");
                        break;

                    case "system.long_paths":
                        if (!SystemInspector.IsAdministrator())
                        {
                            error = "Нужны права администратора";
                            return false;
                        }
                        SetDword(Registry.LocalMachine, @"SYSTEM\CurrentControlSet\Control\FileSystem", "LongPathsEnabled", isTrue ? 1 : 0);
                        break;

                    default:
                        error = "Неизвестная настройка: " + s.Key;
                        return false;
                }

                if (logger != null) logger.Ok(string.Format("[Настройка] {0} -> {1}", s.Name, s.ValueDisplay));
                return true;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                if (logger != null) logger.Error(string.Format("[Настройка] {0}: {1}", s.Name, ex.Message));
                return false;
            }
        }

        public static void RestartExplorer(Logger logger)
        {
            try
            {
                Process[] list = Process.GetProcessesByName("explorer");
                for (int i = 0; i < list.Length; i++)
                {
                    try { list[i].Kill(); list[i].WaitForExit(3000); } catch { }
                }
                Process.Start("explorer.exe");
                if (logger != null) logger.Ok("Проводник (explorer.exe) перезапущен.");
            }
            catch (Exception ex)
            {
                if (logger != null) logger.Warn("Не удалось перезапустить explorer.exe: " + ex.Message);
            }
        }

        private static SettingEntry MakeBool(string key, string name, string cat, bool val, string trueText, string falseText, bool admin, bool restartExp, string hint)
        {
            return new SettingEntry
            {
                Key = key,
                Name = name,
                Category = cat,
                Value = val ? "true" : "false",
                ValueDisplay = val ? trueText : falseText,
                RequiresAdmin = admin,
                NeedsExplorerRestart = restartExp,
                DetailHint = hint ?? ""
            };
        }

        private static string GetActivePowerPlanGuid()
        {
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo
                {
                    FileName = "powercfg",
                    Arguments = "/getactivescheme",
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    CreateNoWindow = true
                };
                using (Process p = Process.Start(psi))
                {
                    if (p == null) return "381b4222-f694-41f0-9685-ff5bb260df2e";
                    string outStr = p.StandardOutput.ReadToEnd();
                    p.WaitForExit(3000);
                    System.Text.RegularExpressions.Match m = System.Text.RegularExpressions.Regex.Match(
                        outStr, @"[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}");
                    if (m.Success) return m.Value.ToLowerInvariant();
                }
            }
            catch { }
            return "381b4222-f694-41f0-9685-ff5bb260df2e";
        }

        private static string FriendlyPowerPlan(string guid)
        {
            string g = (guid ?? "").ToLowerInvariant();
            if (g == "8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c") return "Высокая производительность";
            if (g == "381b4222-f694-41f0-9685-ff5bb260df2e") return "Сбалансированная";
            if (g == "a1841308-3541-4fab-bc81-f71556f20b4a") return "Экономия энергии";
            if (g == "e9a42b02-d5df-448d-aa00-03f14749eb61") return "Максимальная производительность";
            return "Пользовательская";
        }

        private static int RunHidden(string exe, string args)
        {
            using (Process p = Process.Start(new ProcessStartInfo { FileName = exe, Arguments = args, UseShellExecute = false, CreateNoWindow = true }))
            {
                if (p == null) return -1;
                p.WaitForExit(8000);
                return p.ExitCode;
            }
        }

        private static bool KeyExists(RegistryKey root, string path)
        {
            try
            {
                using (RegistryKey k = root.OpenSubKey(path)) return k != null;
            }
            catch { return false; }
        }

        private static int GetDword(RegistryKey root, string path, string name, int def)
        {
            try
            {
                using (RegistryKey k = root.OpenSubKey(path))
                {
                    if (k == null) return def;
                    object v = k.GetValue(name);
                    if (v == null) return def;
                    int r;
                    return int.TryParse(v.ToString(), out r) ? r : def;
                }
            }
            catch { return def; }
        }

        private static string GetStr(RegistryKey root, string path, string name, string def)
        {
            try
            {
                using (RegistryKey k = root.OpenSubKey(path))
                {
                    if (k == null) return def;
                    object v = k.GetValue(name);
                    return v != null ? v.ToString() : def;
                }
            }
            catch { return def; }
        }

        private static void SetDword(RegistryKey root, string path, string name, int val)
        {
            using (RegistryKey k = root.CreateSubKey(path)) { if (k != null) k.SetValue(name, val, RegistryValueKind.DWord); }
        }

        private static void SetStr(RegistryKey root, string path, string name, string val)
        {
            using (RegistryKey k = root.CreateSubKey(path)) { if (k != null) k.SetValue(name, val, RegistryValueKind.String); }
        }

        private static void DeleteValueSafe(RegistryKey root, string path, string name)
        {
            try
            {
                using (RegistryKey k = root.OpenSubKey(path, true))
                {
                    if (k != null) k.DeleteValue(name, false);
                }
            }
            catch { }
        }
    }
}
