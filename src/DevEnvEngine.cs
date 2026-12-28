using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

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
                // Make portable across usernames by substituting %USERPROFILE%
                string userProf = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                if (!string.IsNullOrEmpty(userProf) && p.StartsWith(userProf, StringComparison.OrdinalIgnoreCase))
                {
                    p = "%USERPROFILE%" + p.Substring(userProf.Length);
                }
                if (!env.UserPathEntries.Contains(p)) env.UserPathEntries.Add(p);
            }

            return env;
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
                    if (!p.WaitForExit(4000)) { try { p.Kill(); } catch { } return ""; }
                    return p.ExitCode == 0 ? s : "";
                }
            }
            catch { return ""; }
        }
    }
}
