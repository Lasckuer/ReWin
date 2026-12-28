using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace ReWin
{
    public static class DevEnvEngine
    {
        public static DevEnvSnapshot Capture()
        {
            DevEnvSnapshot env = new DevEnvSnapshot();

            // 1. Git global identity
            env.GitUserName = RunQuickStdout("git", "config --global --get user.name");
            env.GitUserEmail = RunQuickStdout("git", "config --global --get user.email");
            env.GitDefaultBranch = RunQuickStdout("git", "config --global --get init.defaultBranch");

            // 2. VS Code extensions
            string codeOut = RunQuickStdout("cmd.exe", "/c code --list-extensions");
            if (!string.IsNullOrWhiteSpace(codeOut))
            {
                string[] lines = codeOut.Split(new char[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
                for (int i = 0; i < lines.Length; i++)
                {
                    string ext = lines[i].Trim();
                    if (ext.Contains(".") && !ext.Contains(" ")) env.VsCodeExtensions.Add(ext);
                }
            }

            // 3. Custom User PATH entries (excluding volatile/WindowsApps noise)
            string userPath = Environment.GetEnvironmentVariable("Path", EnvironmentVariableTarget.User) ?? "";
            string[] parts = userPath.Split(new char[] { ';' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < parts.Length; i++)
            {
                string p = parts[i].Trim();
                if (p.Length < 3) continue;
                string lower = p.ToLowerInvariant();
                if (lower.Contains("windowsapps") || lower.Contains("\\temp")) continue;
                string userProf = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                if (!string.IsNullOrEmpty(userProf) && p.StartsWith(userProf, StringComparison.OrdinalIgnoreCase))
                {
                    p = "%USERPROFILE%" + p.Substring(userProf.Length);
                }
                if (!env.UserPathEntries.Contains(p)) env.UserPathEntries.Add(p);
            }

            // 4. Multi-package managers (captured automatically if installed)
            string scoopJson = RunQuickStdout("cmd.exe", "/c scoop export");
            if (!string.IsNullOrWhiteSpace(scoopJson))
            {
                List<string> buckets, apps;
                ParseScoopExportJson(scoopJson, out buckets, out apps);
                env.ScoopBuckets = buckets;
                env.ScoopPackages = apps;
            }

            string npmJson = RunQuickStdout("cmd.exe", "/c npm list -g --depth=0 --json");
            if (!string.IsNullOrWhiteSpace(npmJson))
            {
                env.NpmGlobalPackages = ParseNpmGlobalJson(npmJson);
            }

            string pipJson = RunQuickStdout("cmd.exe", "/c pip list --not-required --format=json");
            if (!string.IsNullOrWhiteSpace(pipJson))
            {
                env.PipPackages = ParsePipListJson(pipJson);
            }

            string dotnetOut = RunQuickStdout("dotnet", "tool list -g");
            if (!string.IsNullOrWhiteSpace(dotnetOut))
            {
                env.DotnetTools = ParseDotnetToolsOutput(dotnetOut);
            }

            // 5. User-installed fonts (e.g., Nerd Fonts)
            try
            {
                string fontsDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "Windows", "Fonts");
                if (Directory.Exists(fontsDir))
                {
                    string[] fontFiles = Directory.GetFiles(fontsDir);
                    for (int i = 0; i < fontFiles.Length; i++)
                    {
                        string ext = (Path.GetExtension(fontFiles[i]) ?? "").ToLowerInvariant();
                        if (ext == ".ttf" || ext == ".otf" || ext == ".ttc")
                        {
                            string fn = Path.GetFileName(fontFiles[i]);
                            if (!env.UserFonts.Contains(fn)) env.UserFonts.Add(fn);
                        }
                    }
                    env.UserFonts.Sort(StringComparer.OrdinalIgnoreCase);
                }
            }
            catch { }

            return env;
        }

        public static void ParseScoopExportJson(string json, out List<string> buckets, out List<string> packages)
        {
            buckets = new List<string>();
            packages = new List<string>();
            try
            {
                JavaScriptSerializer js = new JavaScriptSerializer { MaxJsonLength = 5 * 1024 * 1024 };
                Dictionary<string, object> root = js.Deserialize<Dictionary<string, object>>(json);
                if (root == null) return;

                ArrayList bArr = JsonCodec.Arr(root, "buckets");
                if (bArr != null)
                {
                    for (int i = 0; i < bArr.Count; i++)
                    {
                        Dictionary<string, object> b = bArr[i] as Dictionary<string, object>;
                        if (b == null) continue;
                        string name = JsonCodec.Str(b, "Name", "");
                        if (!string.IsNullOrWhiteSpace(name) && !string.Equals(name, "main", StringComparison.OrdinalIgnoreCase))
                            buckets.Add(name);
                    }
                }

                ArrayList aArr = JsonCodec.Arr(root, "apps");
                if (aArr != null)
                {
                    for (int i = 0; i < aArr.Count; i++)
                    {
                        Dictionary<string, object> a = aArr[i] as Dictionary<string, object>;
                        if (a == null) continue;
                        string name = JsonCodec.Str(a, "Name", "");
                        string source = JsonCodec.Str(a, "Source", "");
                        if (string.IsNullOrWhiteSpace(name)) continue;
                        string entry = (!string.IsNullOrWhiteSpace(source) && !string.Equals(source, "main", StringComparison.OrdinalIgnoreCase))
                            ? (source + "/" + name)
                            : name;
                        if (!packages.Contains(entry)) packages.Add(entry);
                    }
                }
            }
            catch { }
        }

        public static List<string> ParseNpmGlobalJson(string json)
        {
            List<string> list = new List<string>();
            try
            {
                JavaScriptSerializer js = new JavaScriptSerializer { MaxJsonLength = 5 * 1024 * 1024 };
                Dictionary<string, object> root = js.Deserialize<Dictionary<string, object>>(json);
                if (root == null) return list;
                Dictionary<string, object> deps = JsonCodec.Dict(root, "dependencies");
                if (deps == null) return list;
                foreach (string pkg in deps.Keys)
                {
                    if (string.Equals(pkg, "npm", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(pkg, "corepack", StringComparison.OrdinalIgnoreCase))
                        continue;
                    list.Add(pkg);
                }
                list.Sort(StringComparer.OrdinalIgnoreCase);
            }
            catch { }
            return list;
        }

        public static List<string> ParsePipListJson(string json)
        {
            List<string> list = new List<string>();
            try
            {
                JavaScriptSerializer js = new JavaScriptSerializer { MaxJsonLength = 5 * 1024 * 1024 };
                ArrayList arr = js.Deserialize<ArrayList>(json);
                if (arr == null) return list;
                for (int i = 0; i < arr.Count; i++)
                {
                    Dictionary<string, object> d = arr[i] as Dictionary<string, object>;
                    if (d == null) continue;
                    string name = JsonCodec.Str(d, "name", "");
                    if (string.IsNullOrWhiteSpace(name)) continue;
                    string l = name.ToLowerInvariant();
                    if (l == "pip" || l == "setuptools" || l == "wheel") continue;
                    list.Add(name);
                }
                list.Sort(StringComparer.OrdinalIgnoreCase);
            }
            catch { }
            return list;
        }

        public static List<string> ParseDotnetToolsOutput(string stdout)
        {
            List<string> list = new List<string>();
            if (string.IsNullOrWhiteSpace(stdout)) return list;
            string[] lines = stdout.Split(new char[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            bool pastHeader = false;
            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i].Trim();
                if (line.StartsWith("---")) { pastHeader = true; continue; }
                if (!pastHeader || line.Length == 0) continue;
                string[] cols = line.Split(new char[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                if (cols.Length >= 1 && !list.Contains(cols[0])) list.Add(cols[0]);
            }
            return list;
        }

        public static async Task<int> RestoreAsync(DevEnvSnapshot env, Logger logger, CancellationToken ct)
        {
            if (env == null) return 0;
            int restored = 0;

            // 1. Git global config
            if (env.RestoreGit && (!string.IsNullOrWhiteSpace(env.GitUserName) || !string.IsNullOrWhiteSpace(env.GitUserEmail)))
            {
                try
                {
                    if (!string.IsNullOrWhiteSpace(env.GitUserName))
                    {
                        await ApplyEngine.RunProcessCaptureAsync("git", string.Format("config --global user.name \"{0}\"", env.GitUserName), ct);
                        restored++;
                    }
                    if (!string.IsNullOrWhiteSpace(env.GitUserEmail))
                    {
                        await ApplyEngine.RunProcessCaptureAsync("git", string.Format("config --global user.email \"{0}\"", env.GitUserEmail), ct);
                        restored++;
                    }
                    if (!string.IsNullOrWhiteSpace(env.GitDefaultBranch))
                    {
                        await ApplyEngine.RunProcessCaptureAsync("git", string.Format("config --global init.defaultBranch \"{0}\"", env.GitDefaultBranch), ct);
                    }
                    if (logger != null) logger.Ok("Восстановлен Git-профиль: " + env.GitUserName + " <" + env.GitUserEmail + ">");
                }
                catch (Exception ex)
                {
                    if (logger != null) logger.Warn("Не удалось восстановить Git-профиль (Git не установлен?): " + ex.Message);
                }
            }

            // 2. VS Code extensions
            if (env.RestoreVsCodeExtensions && env.VsCodeExtensions != null && env.VsCodeExtensions.Count > 0)
            {
                for (int i = 0; i < env.VsCodeExtensions.Count; i++)
                {
                    ct.ThrowIfCancellationRequested();
                    string ext = env.VsCodeExtensions[i];
                    try
                    {
                        ApplyEngine.ProcessResult r = await ApplyEngine.RunProcessCaptureAsync("cmd.exe", "/c code --install-extension " + ext + " --force", ct);
                        if (r.ExitCode == 0)
                        {
                            restored++;
                            if (logger != null) logger.Ok("[VS Code] Установлено расширение: " + ext);
                        }
                    }
                    catch (Exception ex)
                    {
                        if (logger != null) logger.Warn("[VS Code] Не удалось установить " + ext + ": " + ex.Message);
                        break;
                    }
                }
            }

            // 3. User PATH
            if (env.RestoreUserPath && env.UserPathEntries != null && env.UserPathEntries.Count > 0)
            {
                try
                {
                    string current = Environment.GetEnvironmentVariable("Path", EnvironmentVariableTarget.User) ?? "";
                    List<string> existing = new List<string>(current.Split(new char[] { ';' }, StringSplitOptions.RemoveEmptyEntries));
                    bool changed = false;

                    for (int i = 0; i < env.UserPathEntries.Count; i++)
                    {
                        string expanded = Environment.ExpandEnvironmentVariables(env.UserPathEntries[i]).Trim().TrimEnd('\\');
                        bool found = false;
                        for (int j = 0; j < existing.Count; j++)
                        {
                            if (string.Equals(existing[j].Trim().TrimEnd('\\'), expanded, StringComparison.OrdinalIgnoreCase))
                            {
                                found = true;
                                break;
                            }
                        }
                        if (!found)
                        {
                            existing.Add(expanded);
                            changed = true;
                            restored++;
                        }
                    }

                    if (changed)
                    {
                        Environment.SetEnvironmentVariable("Path", string.Join(";", existing.ToArray()), EnvironmentVariableTarget.User);
                        if (logger != null) logger.Ok("Обновлён пользовательский PATH.");
                    }
                }
                catch (Exception ex)
                {
                    if (logger != null) logger.Warn("Ошибка восстановления PATH: " + ex.Message);
                }
            }

            // 4. Scoop buckets & packages
            if (env.RestoreScoop && env.ScoopPackages != null && env.ScoopPackages.Count > 0)
            {
                try
                {
                    if (env.ScoopBuckets != null)
                    {
                        for (int i = 0; i < env.ScoopBuckets.Count; i++)
                        {
                            ct.ThrowIfCancellationRequested();
                            await ApplyEngine.RunProcessCaptureAsync("cmd.exe", "/c scoop bucket add " + env.ScoopBuckets[i], ct);
                        }
                    }
                    for (int i = 0; i < env.ScoopPackages.Count; i++)
                    {
                        ct.ThrowIfCancellationRequested();
                        string pkg = env.ScoopPackages[i];
                        ApplyEngine.ProcessResult r = await ApplyEngine.RunProcessCaptureAsync("cmd.exe", "/c scoop install " + pkg, ct);
                        if (r.ExitCode == 0) { restored++; if (logger != null) logger.Ok("[Scoop] Установлен: " + pkg); }
                    }
                }
                catch (Exception ex)
                {
                    if (logger != null) logger.Warn("[Scoop] Пропущено (Scoop не установлен?): " + ex.Message);
                }
            }

            // 5. npm global packages
            if (env.RestoreNpm && env.NpmGlobalPackages != null && env.NpmGlobalPackages.Count > 0)
            {
                for (int i = 0; i < env.NpmGlobalPackages.Count; i++)
                {
                    ct.ThrowIfCancellationRequested();
                    string pkg = env.NpmGlobalPackages[i];
                    try
                    {
                        ApplyEngine.ProcessResult r = await ApplyEngine.RunProcessCaptureAsync("cmd.exe", "/c npm install -g " + pkg, ct);
                        if (r.ExitCode == 0) { restored++; if (logger != null) logger.Ok("[npm -g] Установлен: " + pkg); }
                    }
                    catch (Exception ex)
                    {
                        if (logger != null) logger.Warn("[npm -g] Ошибка (" + pkg + "): " + ex.Message);
                        break;
                    }
                }
            }

            // 6. pip packages
            if (env.RestorePip && env.PipPackages != null && env.PipPackages.Count > 0)
            {
                for (int i = 0; i < env.PipPackages.Count; i++)
                {
                    ct.ThrowIfCancellationRequested();
                    string pkg = env.PipPackages[i];
                    try
                    {
                        ApplyEngine.ProcessResult r = await ApplyEngine.RunProcessCaptureAsync("cmd.exe", "/c pip install --user " + pkg, ct);
                        if (r.ExitCode == 0) { restored++; if (logger != null) logger.Ok("[pip] Установлен: " + pkg); }
                    }
                    catch (Exception ex)
                    {
                        if (logger != null) logger.Warn("[pip] Ошибка (" + pkg + "): " + ex.Message);
                        break;
                    }
                }
            }

            // 7. dotnet global tools
            if (env.RestoreDotnetTools && env.DotnetTools != null && env.DotnetTools.Count > 0)
            {
                for (int i = 0; i < env.DotnetTools.Count; i++)
                {
                    ct.ThrowIfCancellationRequested();
                    string tool = env.DotnetTools[i];
                    try
                    {
                        ApplyEngine.ProcessResult r = await ApplyEngine.RunProcessCaptureAsync("dotnet", "tool install -g " + tool, ct);
                        if (r.ExitCode == 0) { restored++; if (logger != null) logger.Ok("[dotnet tool] Установлен: " + tool); }
                    }
                    catch (Exception ex)
                    {
                        if (logger != null) logger.Warn("[dotnet tool] Ошибка (" + tool + "): " + ex.Message);
                        break;
                    }
                }
            }

            return restored;
        }

        private static string RunQuickStdout(string exe, string args)
        {
            try
            {
                using (Process p = Process.Start(new ProcessStartInfo
                {
                    FileName = exe,
                    Arguments = args,
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    CreateNoWindow = true
                }))
                {
                    if (p == null) return "";
                    string s = p.StandardOutput.ReadToEnd().Trim();
                    if (!p.WaitForExit(5000)) { try { p.Kill(); } catch { } return ""; }
                    return p.ExitCode == 0 ? s : "";
                }
            }
            catch { return ""; }
        }
    }
}
