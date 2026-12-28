using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace ReWin
{
    public class GitHubAsset
    {
        public string Url { get; set; }
        public string FileName { get; set; }
        public string Tag { get; set; }
    }

    public class ApplyEngine
    {
        private readonly Logger _logger;
        private readonly Action<Action> _ui;
        private readonly HttpClient _http;
        private readonly string _downloadDir;
        private const int MaxParallelDownloads = 3;
        private const int DefaultRetries = 2;

        public ApplyEngine(Logger logger, Action<Action> uiDispatch)
        {
            _logger = logger;
            _ui = uiDispatch ?? (a => a());

            try { ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12 | (SecurityProtocolType)3072; }
            catch { ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12; }
            ServicePointManager.DefaultConnectionLimit = 16;

            _downloadDir = Path.Combine(Path.GetTempPath(), "ReWin", "downloads");
            Directory.CreateDirectory(_downloadDir);

            HttpClientHandler h = new HttpClientHandler
            {
                AllowAutoRedirect = true,
                AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate
            };
            _http = new HttpClient(h);
            _http.Timeout = TimeSpan.FromMinutes(20);
            _http.DefaultRequestHeaders.UserAgent.ParseAdd("ReWin/2.0 (+https://github.com/Lasckuer/ReWin)");
        }

        public string DownloadDir { get { return _downloadDir; } }

        private void Ui(Action a) { _ui(a); }

        public async Task<ApplySummary> ApplySnapshotAsync(
            List<AppEntry> selectedApps,
            List<SettingEntry> selectedSettings,
            DevEnvSnapshot devEnv,
            bool wingetAvailable,
            bool skipInstalled,
            Action<double, string> onOverall,
            CancellationToken ct)
        {
            ApplySummary sum = new ApplySummary();
            int totalSteps = selectedApps.Count + selectedSettings.Count + (devEnv != null && devEnv.HasAnyData ? 1 : 0);
            int doneSteps = 0;

            Action<string> tick = delegate(string msg)
            {
                double pct = totalSteps > 0 ? Math.Min(100.0, doneSteps * 100.0 / totalSteps) : 100.0;
                if (onOverall != null) onOverall(pct, msg);
            };

            _logger.Info(string.Format("=== ReWin: программ={0}, настроек={1} ===", selectedApps.Count, selectedSettings.Count));

            // 0. Automatic safety backup before modifying Windows settings
            if (selectedSettings.Count > 0)
            {
                sum.BackupPath = SettingsEngine.SaveSafetyBackup(_logger);
            }

            // 1. Pre-check already installed apps
            List<string> regSnap = SystemInspector.GetInstalledRegistryNames();
            List<AppEntry> queue = new List<AppEntry>();

            for (int i = 0; i < selectedApps.Count; i++)
            {
                AppEntry app = selectedApps[i];
                bool inst = SystemInspector.IsAppInstalled(app, regSnap);
                Ui(delegate { app.IsInstalled = inst; });

                if (inst && skipInstalled)
                {
                    Ui(delegate { app.State = TaskState.Skipped; app.StatusText = "Уже установлено"; app.Progress = 100; });
                    _logger.Info("[Пропуск] " + app.Name);
                    sum.AppsSkipped++;
                    doneSteps++;
                    tick("Пропуск: " + app.Name);
                }
                else
                {
                    Ui(delegate { app.State = TaskState.Queued; app.StatusText = "В очереди"; app.Progress = 0; app.ProgressDetail = ""; });
                    queue.Add(app);
                }
            }

            // 2. Parallel download for direct/github/zip apps
            ConcurrentDictionary<string, string> files = new ConcurrentDictionary<string, string>();
            ConcurrentDictionary<string, string> dlErrors = new ConcurrentDictionary<string, string>();
            List<AppEntry> toDownload = new List<AppEntry>();

            for (int i = 0; i < queue.Count; i++)
            {
                AppEntry app = queue[i];
                bool wingetPrimary = string.Equals(app.Source, "winget", StringComparison.OrdinalIgnoreCase) && wingetAvailable && !string.IsNullOrWhiteSpace(app.WingetId);
                if (!wingetPrimary && (!string.IsNullOrWhiteSpace(app.DirectUrl) || !string.IsNullOrWhiteSpace(app.GithubRepo)))
                {
                    toDownload.Add(app);
                }
            }

            if (toDownload.Count > 0 && !ct.IsCancellationRequested)
            {
                tick(string.Format("Загрузка файлов ({0})...", toDownload.Count));
                SemaphoreSlim sem = new SemaphoreSlim(MaxParallelDownloads);
                List<Task> tasks = new List<Task>();

                for (int i = 0; i < toDownload.Count; i++)
                {
                    AppEntry app = toDownload[i];
                    tasks.Add(Task.Run(async delegate
                    {
                        await sem.WaitAsync(ct);
                        try
                        {
                            string p = await DownloadAppWithRetriesAsync(app, DefaultRetries, ct);
                            files[app.Id] = p;
                        }
                        catch (OperationCanceledException)
                        {
                            Ui(delegate { app.State = TaskState.Cancelled; app.StatusText = "Отменено"; });
                        }
                        catch (Exception ex)
                        {
                            dlErrors[app.Id] = ex.Message;
                            _logger.Error("Загрузка " + app.Name + ": " + ex.Message);
                        }
                        finally { sem.Release(); }
                    }));
                }

                try { await Task.WhenAll(tasks.ToArray()); }
                catch (OperationCanceledException) { }
            }

            // 3. Sequential installation (zero msiexec 1618 collisions)
            for (int i = 0; i < queue.Count; i++)
            {
                if (ct.IsCancellationRequested) { sum.Cancelled = true; break; }
                AppEntry app = queue[i];
                tick(string.Format("Установка ({0}/{1}): {2}", i + 1, queue.Count, app.Name));

                string dlErr;
                if (dlErrors.TryGetValue(app.Id, out dlErr))
                {
                    Ui(delegate { app.State = TaskState.Failed; app.StatusText = "Ошибка загрузки"; });
                    sum.AppsFailed++;
                    doneSteps++;
                    continue;
                }

                try
                {
                    string prePath = null;
                    files.TryGetValue(app.Id, out prePath);
                    TaskState st = await InstallSingleAppAsync(app, prePath, wingetAvailable, ct);
                    if (st == TaskState.Done) sum.AppsInstalled++;
                    else if (st == TaskState.DoneReboot) { sum.AppsInstalled++; sum.RebootNeeded++; }
                    else if (st == TaskState.Skipped) sum.AppsSkipped++;
                    else if (st == TaskState.Cancelled) { sum.Cancelled = true; break; }
                    else sum.AppsFailed++;
                }
                catch (OperationCanceledException)
                {
                    Ui(delegate { app.State = TaskState.Cancelled; app.StatusText = "Отменено"; });
                    sum.Cancelled = true;
                    break;
                }
                catch (Exception ex)
                {
                    _logger.Error("Установка " + app.Name + ": " + ex.Message);
                    Ui(delegate { app.State = TaskState.Failed; app.StatusText = "Ошибка"; });
                    sum.AppsFailed++;
                }

                doneSteps++;
                tick("Обработано: " + app.Name);
            }

            // 4. Apply Windows settings
            bool needExplorerRestart = false;
            if (!ct.IsCancellationRequested && selectedSettings.Count > 0)
            {
                for (int i = 0; i < selectedSettings.Count; i++)
                {
                    if (ct.IsCancellationRequested) { sum.Cancelled = true; break; }
                    SettingEntry se = selectedSettings[i];
                    tick("Настройка: " + se.Name);

                    string err;
                    bool ok = SettingsEngine.ApplySetting(se, _logger, out err);
                    if (ok)
                    {
                        sum.SettingsApplied++;
                        if (se.NeedsExplorerRestart) needExplorerRestart = true;
                        Ui(delegate { se.ApplyStatus = "Применено"; se.MatchesCurrent = true; });
                    }
                    else
                    {
                        sum.SettingsFailed++;
                        Ui(delegate { se.ApplyStatus = "Ошибка: " + (err ?? "отказ"); });
                    }
                    doneSteps++;
                }

                if (needExplorerRestart)
                {
                    SettingsEngine.RestartExplorer(_logger);
                }
            }

            // 5. Restore Dev Environment (Git, VS Code extensions, User PATH)
            if (!ct.IsCancellationRequested && devEnv != null && devEnv.HasAnyData)
            {
                tick("Восстановление среды (Git / VS Code / PATH)...");
                sum.DevItemsRestored = await DevEnvEngine.RestoreAsync(devEnv, _logger, ct);
                doneSteps++;
            }

            tick(sum.Cancelled ? "Отменено" : "Готово");
            _logger.Ok(string.Format("=== Итого: программ +{0} (пропущено {1}, ошибок {2}) · настроек {3} · среда {4} ===",
                sum.AppsInstalled, sum.AppsSkipped, sum.AppsFailed, sum.SettingsApplied, sum.DevItemsRestored));

            return sum;
        }

        private async Task<TaskState> InstallSingleAppAsync(AppEntry app, string localFile, bool wingetAvailable, CancellationToken ct)
        {
            string src = (app.Source ?? "winget").ToLowerInvariant();
            bool hasFallback = !string.IsNullOrWhiteSpace(app.DirectUrl) || !string.IsNullOrWhiteSpace(app.GithubRepo);

            if (src == "winget")
            {
                if (wingetAvailable && !string.IsNullOrWhiteSpace(app.WingetId))
                {
                    TaskState r = await InstallViaWingetAsync(app, ct);
                    if (r == TaskState.Done || r == TaskState.DoneReboot || r == TaskState.Skipped || r == TaskState.Cancelled) return r;
                    if (!hasFallback) return TaskState.Failed;
                    _logger.Warn(app.Name + ": Winget не сработал, переход на резервную загрузку...");
                    localFile = await DownloadAppWithRetriesAsync(app, DefaultRetries, ct);
                }
                else if (hasFallback)
                {
                    if (string.IsNullOrWhiteSpace(localFile))
                        localFile = await DownloadAppWithRetriesAsync(app, DefaultRetries, ct);
                }
                else
                {
                    Ui(delegate { app.State = TaskState.Failed; app.StatusText = "Нужен Winget"; });
                    return TaskState.Failed;
                }
            }

            if (src == "zip" || (localFile != null && localFile.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)))
            {
                if (string.IsNullOrWhiteSpace(localFile))
                    localFile = await DownloadAppWithRetriesAsync(app, DefaultRetries, ct);

                Ui(delegate { app.State = TaskState.Installing; app.StatusText = "Распаковка ZIP..."; app.Progress = 70; });
                string dest = ExtractZipPortable(app, localFile);
                _logger.Ok(app.Name + " распакован -> " + dest);
                Ui(delegate { app.State = TaskState.Done; app.IsInstalled = true; app.StatusText = "Распаковано"; app.Progress = 100; });
                return TaskState.Done;
            }

            if (string.IsNullOrWhiteSpace(localFile))
                localFile = await DownloadAppWithRetriesAsync(app, DefaultRetries, ct);

            return await RunLocalInstallerAsync(app, localFile, ct);
        }

        private async Task<TaskState> InstallViaWingetAsync(AppEntry app, CancellationToken ct)
        {
            for (int attempt = 0; attempt <= DefaultRetries; attempt++)
            {
                ct.ThrowIfCancellationRequested();
                if (attempt > 0) await Task.Delay(attempt * 4000, ct);

                Ui(delegate { app.State = TaskState.Installing; app.StatusText = "Winget..."; app.Progress = 45; });
                string args = string.Format("install --id \"{0}\" --exact --silent --accept-package-agreements --accept-source-agreements --disable-interactivity", app.WingetId);
                _logger.Info("[Winget] " + app.Name + " (" + app.WingetId + ")");

                ProcessResult r = await RunProcessCaptureAsync("winget", args, ct);
                ExitOutcome o = InstallerInspector.InterpretExitCode(r.ExitCode, true);

                if (o == ExitOutcome.Success || o == ExitOutcome.SuccessReboot)
                {
                    bool rb = o == ExitOutcome.SuccessReboot;
                    _logger.Ok(app.Name + " установлена через Winget");
                    Ui(delegate { app.State = rb ? TaskState.DoneReboot : TaskState.Done; app.IsInstalled = true; app.StatusText = rb ? "Установлено (рестарт)" : "Установлено"; app.Progress = 100; });
                    return rb ? TaskState.DoneReboot : TaskState.Done;
                }
                if (o == ExitOutcome.AlreadyInstalled)
                {
                    Ui(delegate { app.State = TaskState.Skipped; app.IsInstalled = true; app.StatusText = "Уже актуально"; app.Progress = 100; });
                    return TaskState.Skipped;
                }
                _logger.Warn(string.Format("[Winget] {0} код {1}", app.Name, r.ExitCode));
            }
            Ui(delegate { app.State = TaskState.Failed; app.StatusText = "Ошибка Winget"; });
            return TaskState.Failed;
        }

        private async Task<TaskState> RunLocalInstallerAsync(AppEntry app, string filePath, CancellationToken ct)
        {
            string exe, args;
            InstallerKind kind;
            InstallerInspector.BuildCommand(filePath, app.SilentArgs, out exe, out args, out kind);

            for (int attempt = 0; attempt <= DefaultRetries; attempt++)
            {
                ct.ThrowIfCancellationRequested();
                if (attempt > 0) await Task.Delay(attempt * 5000, ct);

                Ui(delegate { app.State = TaskState.Installing; app.StatusText = "Установка (" + kind + ")..."; app.Progress = 85; });
                _logger.Info(string.Format("[Install] {0} [{1}] -> {2} {3}", app.Name, kind, exe, args));

                ProcessResult r = await RunProcessCaptureAsync(exe, args, ct);
                ExitOutcome o = InstallerInspector.InterpretExitCode(r.ExitCode, false);

                if (o == ExitOutcome.Success || o == ExitOutcome.SuccessReboot)
                {
                    bool rb = o == ExitOutcome.SuccessReboot;
                    _logger.Ok(app.Name + " установлена (код " + r.ExitCode + ")");
                    Ui(delegate { app.State = rb ? TaskState.DoneReboot : TaskState.Done; app.IsInstalled = true; app.StatusText = rb ? "Установлено (рестарт)" : "Установлено"; app.Progress = 100; });
                    return rb ? TaskState.DoneReboot : TaskState.Done;
                }
                if (o == ExitOutcome.RetryBusy)
                {
                    _logger.Warn(app.Name + ": msiexec занят (1618), повтор...");
                    continue;
                }
                _logger.Warn(string.Format("[Install] {0}: код {1}", app.Name, r.ExitCode));
            }

            Ui(delegate { app.State = TaskState.Failed; app.StatusText = "Ошибка установки"; });
            return TaskState.Failed;
        }

        public async Task<string> DownloadAppWithRetriesAsync(AppEntry app, int retries, CancellationToken ct)
        {
            Exception last = null;
            for (int attempt = 0; attempt <= retries; attempt++)
            {
                ct.ThrowIfCancellationRequested();
                try
                {
                    if (attempt > 0) await Task.Delay(attempt * 3000, ct);
                    string url = app.DirectUrl;
                    string suggested = null;

                    if (!string.IsNullOrWhiteSpace(app.GithubRepo) &&
                        (string.Equals(app.Source, "github", StringComparison.OrdinalIgnoreCase) || string.IsNullOrWhiteSpace(url)))
                    {
                        GitHubAsset asset = await ResolveGitHubLatestAsync(app.GithubRepo, app.AssetPattern, ct);
                        url = asset.Url;
                        suggested = asset.FileName;
                        Ui(delegate { app.Version = asset.Tag; });
                        _logger.Info("[GitHub] " + app.Name + " -> " + asset.Tag + " (" + asset.FileName + ")");
                    }

                    if (string.IsNullOrWhiteSpace(url)) throw new InvalidOperationException("Не указан URL для скачивания.");
                    string fileName = SafeFileName(app.Id, url, suggested);
                    string target = Path.Combine(_downloadDir, fileName);

                    Ui(delegate { app.State = TaskState.Downloading; app.StatusText = "Загрузка..."; app.Progress = 0; });
                    return await DownloadFileAsync(url, target, app.Sha256, delegate(double pct, string detail)
                    {
                        Ui(delegate { app.Progress = pct; app.ProgressDetail = detail; });
                    }, ct);
                }
                catch (OperationCanceledException) { throw; }
                catch (Exception ex) { last = ex; }
            }
            throw last ?? new Exception("Сбой загрузки.");
        }

        public async Task<GitHubAsset> ResolveGitHubLatestAsync(string repo, string pattern, CancellationToken ct)
        {
            string api = string.Format("https://api.github.com/repos/{0}/releases/latest", repo.Trim('/'));
            using (HttpRequestMessage req = new HttpRequestMessage(HttpMethod.Get, api))
            {
                req.Headers.Accept.ParseAdd("application/vnd.github+json");
                using (HttpResponseMessage resp = await _http.SendAsync(req, ct))
                {
                    if (!resp.IsSuccessStatusCode) throw new Exception("GitHub API HTTP " + (int)resp.StatusCode);
                    return ParseGitHubRelease(await resp.Content.ReadAsStringAsync(), pattern);
                }
            }
        }

        public static GitHubAsset ParseGitHubRelease(string json, string pattern)
        {
            JavaScriptSerializer js = new JavaScriptSerializer { MaxJsonLength = 5 * 1024 * 1024 };
            Dictionary<string, object> root = js.Deserialize<Dictionary<string, object>>(json);
            if (root == null) throw new Exception("Некорректный ответ GitHub API.");

            string tag = root.ContainsKey("tag_name") && root["tag_name"] != null ? root["tag_name"].ToString() : "";
            ArrayList assets = root.ContainsKey("assets") ? root["assets"] as ArrayList : null;
            if (assets == null || assets.Count == 0) throw new Exception("Нет файлов в релизе GitHub.");

            Regex rx = !string.IsNullOrWhiteSpace(pattern) ? new Regex(pattern, RegexOptions.IgnoreCase) : null;
            GitHubAsset fallback = null;

            for (int i = 0; i < assets.Count; i++)
            {
                Dictionary<string, object> a = assets[i] as Dictionary<string, object>;
                if (a == null) continue;
                string name = a.ContainsKey("name") && a["name"] != null ? a["name"].ToString() : "";
                string dl = a.ContainsKey("browser_download_url") && a["browser_download_url"] != null ? a["browser_download_url"].ToString() : "";
                if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(dl)) continue;

                if (rx != null)
                {
                    if (rx.IsMatch(name)) return new GitHubAsset { Url = dl, FileName = name, Tag = tag };
                }
                else
                {
                    string l = name.ToLowerInvariant();
                    if ((l.EndsWith(".exe") || l.EndsWith(".msi") || l.EndsWith(".zip")) && !l.Contains("arm") && !l.Contains("sha256"))
                    {
                        if (l.Contains("64")) return new GitHubAsset { Url = dl, FileName = name, Tag = tag };
                        if (fallback == null) fallback = new GitHubAsset { Url = dl, FileName = name, Tag = tag };
                    }
                }
            }
            if (fallback != null) return fallback;
            throw new Exception("Не найден подходящий asset в релизе GitHub.");
        }

        public async Task<string> DownloadFileAsync(string url, string targetPath, string expectedSha256, Action<double, string> onProg, CancellationToken ct)
        {
            using (HttpResponseMessage resp = await _http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct))
            {
                if (!resp.IsSuccessStatusCode) throw new Exception("HTTP " + (int)resp.StatusCode);
                targetPath = RefineExtension(targetPath, resp);
                string part = targetPath + ".part";
                long total = resp.Content.Headers.ContentLength.HasValue ? resp.Content.Headers.ContentLength.Value : -1;

                using (Stream net = await resp.Content.ReadAsStreamAsync())
                using (FileStream fs = new FileStream(part, FileMode.Create, FileAccess.Write, FileShare.None, 81920, true))
                {
                    byte[] buf = new byte[81920];
                    long readTotal = 0;
                    Stopwatch sw = Stopwatch.StartNew();
                    long lastMs = 0;

                    while (true)
                    {
                        int n = await net.ReadAsync(buf, 0, buf.Length, ct);
                        if (n == 0) break;
                        await fs.WriteAsync(buf, 0, n, ct);
                        readTotal += n;

                        if (onProg != null && sw.ElapsedMilliseconds - lastMs >= 150)
                        {
                            lastMs = sw.ElapsedMilliseconds;
                            double mbps = (readTotal / (1024.0 * 1024.0)) / Math.Max(0.1, sw.Elapsed.TotalSeconds);
                            if (total > 0)
                                onProg(Math.Min(100.0, readTotal * 100.0 / total), string.Format("{0:F0}% · {1:F1} МБ/с", readTotal * 100.0 / total, mbps));
                            else
                                onProg(50.0, string.Format("{0:F1} МБ · {1:F1} МБ/с", readTotal / (1024.0 * 1024.0), mbps));
                        }
                    }
                }

                if (!string.IsNullOrWhiteSpace(expectedSha256))
                {
                    string actual = ComputeSha256(part);
                    if (!string.Equals(actual, expectedSha256.Trim(), StringComparison.OrdinalIgnoreCase))
                    {
                        try { File.Delete(part); } catch { }
                        throw new Exception("Не совпал SHA-256: " + actual);
                    }
                }

                if (File.Exists(targetPath)) File.Delete(targetPath);
                File.Move(part, targetPath);
                if (onProg != null) onProg(100.0, "Готово");
                return targetPath;
            }
        }

        public string ExtractZipPortable(AppEntry app, string zipPath, string customRoot = null)
        {
            string root = !string.IsNullOrWhiteSpace(customRoot)
                ? customRoot
                : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "ReWin");
            string dest = Path.Combine(root, string.IsNullOrWhiteSpace(app.ZipDir) ? SystemInspector.MakeSafeId(app.Id) : app.ZipDir);
            Directory.CreateDirectory(dest);

            string fullRoot = Path.GetFullPath(dest);
            using (ZipArchive z = ZipFile.OpenRead(zipPath))
            {
                foreach (ZipArchiveEntry e in z.Entries)
                {
                    if (string.IsNullOrEmpty(e.Name)) continue;
                    string outPath = Path.GetFullPath(Path.Combine(dest, e.FullName));
                    if (!outPath.StartsWith(fullRoot, StringComparison.OrdinalIgnoreCase))
                        throw new IOException("Zip Slip blocked: " + e.FullName);
                    string dir = Path.GetDirectoryName(outPath);
                    if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                    e.ExtractToFile(outPath, true);
                }
            }

            if (app.CreateShortcut && !string.IsNullOrWhiteSpace(app.ZipExe))
            {
                string exeFull = Path.Combine(dest, app.ZipExe);
                if (File.Exists(exeFull)) CreateShortcut(app.Name, exeFull, dest);
            }

            if (app.AddToPath)
            {
                string cur = Environment.GetEnvironmentVariable("Path", EnvironmentVariableTarget.User) ?? "";
                if (cur.IndexOf(dest, StringComparison.OrdinalIgnoreCase) < 0)
                    Environment.SetEnvironmentVariable("Path", string.IsNullOrWhiteSpace(cur) ? dest : cur.TrimEnd(';') + ";" + dest, EnvironmentVariableTarget.User);
            }
            return dest;
        }

        private void CreateShortcut(string name, string targetExe, string workDir)
        {
            try
            {
                string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "ReWin");
                Directory.CreateDirectory(dir);
                string lnk = Path.Combine(dir, SystemInspector.MakeSafeId(name) + ".lnk");
                Type t = Type.GetTypeFromProgID("WScript.Shell");
                if (t == null) return;
                object sh = Activator.CreateInstance(t);
                object sc = t.InvokeMember("CreateShortcut", System.Reflection.BindingFlags.InvokeMethod, null, sh, new object[] { lnk });
                sc.GetType().InvokeMember("TargetPath", System.Reflection.BindingFlags.SetProperty, null, sc, new object[] { targetExe });
                sc.GetType().InvokeMember("WorkingDirectory", System.Reflection.BindingFlags.SetProperty, null, sc, new object[] { workDir });
                sc.GetType().InvokeMember("Save", System.Reflection.BindingFlags.InvokeMethod, null, sc, null);
            }
            catch { }
        }

        public static string ComputeSha256(string path)
        {
            using (SHA256 sha = SHA256.Create())
            using (FileStream fs = File.OpenRead(path))
            {
                byte[] h = sha.ComputeHash(fs);
                StringBuilder sb = new StringBuilder(64);
                for (int i = 0; i < h.Length; i++) sb.AppendFormat("{0:x2}", h[i]);
                return sb.ToString();
            }
        }

        public class ProcessResult
        {
            public int ExitCode { get; set; }
            public string StdOut { get; set; }
            public string StdErr { get; set; }
        }

        public static async Task<ProcessResult> RunProcessCaptureAsync(string exe, string args, CancellationToken ct)
        {
            StringBuilder o = new StringBuilder();
            StringBuilder e = new StringBuilder();
            Process p = new Process();
            p.StartInfo = new ProcessStartInfo
            {
                FileName = exe,
                Arguments = args ?? "",
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8
            };
            p.OutputDataReceived += delegate(object s, DataReceivedEventArgs a) { if (a.Data != null) lock (o) { o.AppendLine(a.Data); } };
            p.ErrorDataReceived += delegate(object s, DataReceivedEventArgs a) { if (a.Data != null) lock (e) { e.AppendLine(a.Data); } };
            p.Start();
            p.BeginOutputReadLine();
            p.BeginErrorReadLine();

            CancellationTokenRegistration reg = ct.Register(delegate { try { if (!p.HasExited) p.Kill(); } catch { } });
            int code = await Task.Run(delegate
            {
                try { p.WaitForExit(); return p.ExitCode; }
                finally { reg.Dispose(); p.Dispose(); }
            });
            ct.ThrowIfCancellationRequested();
            return new ProcessResult { ExitCode = code, StdOut = o.ToString(), StdErr = e.ToString() };
        }

        private static string SafeFileName(string id, string url, string suggested)
        {
            string name = suggested;
            if (string.IsNullOrWhiteSpace(name))
            {
                try { name = Path.GetFileName(new Uri(url).LocalPath); } catch { name = ""; }
            }
            if (string.IsNullOrWhiteSpace(name) || !name.Contains(".")) name = SystemInspector.MakeSafeId(id) + ".exe";
            char[] bad = Path.GetInvalidFileNameChars();
            for (int i = 0; i < bad.Length; i++) name = name.Replace(bad[i], '_');
            return SystemInspector.MakeSafeId(id) + "_" + name;
        }

        private static string RefineExtension(string target, HttpResponseMessage resp)
        {
            string ext = (Path.GetExtension(target) ?? "").ToLowerInvariant();
            if (ext == ".exe" || ext == ".msi" || ext == ".zip" || ext == ".msix") return target;
            string cd = resp.Content.Headers.ContentDisposition != null
                ? (resp.Content.Headers.ContentDisposition.FileNameStar ?? resp.Content.Headers.ContentDisposition.FileName)
                : null;
            if (!string.IsNullOrWhiteSpace(cd))
            {
                string ce = (Path.GetExtension(cd.Trim('"', ' ')) ?? "").ToLowerInvariant();
                if (ce == ".exe" || ce == ".msi" || ce == ".zip" || ce == ".msix") return Path.ChangeExtension(target, ce);
            }
            return target;
        }
    }
}
