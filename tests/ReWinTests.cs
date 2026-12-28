using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace ReWin
{
    public static class ReWinTests
    {
        private static int _pass = 0;
        private static int _fail = 0;

        public static int Main(string[] args)
        {
            Console.OutputEncoding = Encoding.UTF8;
            Console.WriteLine("=== ReWin Automated Test Suite ===");

            Run("1. Live Windows settings capture, DetailHint & diff engine", TestSettingsCaptureAndDiff);
            Run("2. Snapshot JSON v2.1 round-trip (UTF-8, Debloat, Dotfiles, Features, Multi-DevEnv)", TestSnapshotJsonRoundTrip);
            Run("3. Winget export JSON parser", TestWingetExportParser);
            Run("4. Installer binary signature detector (ASCII + UTF-16)", TestInstallerInspector);
            Run("5. GitHub Releases asset matcher", TestGitHubMatcher);
            Run("6. End-to-end HTTP download, retry, SHA-256, silent install & skip", TestEndToEndApply);
            Run("7. Portable ZIP extraction & Zip Slip security", TestPortableZipSecurity);
            Run("8. Remote URL / GitHub Blob / Gist resolver & HTTP snapshot loader", TestRemoteSnapshotResolver);
            Run("9. Dotfiles Diff, secret sanitizer, private-key guard & backup restore", TestDotfilesEngine);
            Run("10. Debloat Appx catalog matching & Diff", TestDebloatMatching);
            Run("11. Multi-package managers parsers (Scoop, npm, pip, dotnet tool)", TestMultiPackageParsers);
            Run("12. Offline USB cache build & zero-network SHA-256 install", TestOfflineUsbCache);
            Run("13. Reboot-resilience checkpoint save/load/clear", TestResumeCheckpoint);
            Run("14. autounattend.xml generator & XML escaping", TestAutounattendGenerator);

            Console.WriteLine(string.Format("\nResults: {0} passed, {1} failed", _pass, _fail));
            return _fail == 0 ? 0 : 1;
        }

        private static void Run(string name, Action fn)
        {
            try { fn(); _pass++; Console.WriteLine("[PASS] " + name); }
            catch (Exception ex) { _fail++; Console.WriteLine("[FAIL] " + name + " -> " + ex.Message); }
        }

        private static void Assert(bool cond, string msg)
        {
            if (!cond) throw new Exception("Assertion failed: " + msg);
        }

        private static void TestSettingsCaptureAndDiff()
        {
            List<SettingEntry> captured = SettingsEngine.CaptureCurrentSettings();
            Assert(captured.Count >= 22, "Expected >= 22 Windows settings, got " + captured.Count);
            for (int i = 0; i < captured.Count; i++)
            {
                Assert(!string.IsNullOrWhiteSpace(captured[i].DetailHint), "Missing DetailHint on " + captured[i].Key);
            }

            SettingsEngine.ComputeDiffAgainstCurrent(captured);
            for (int i = 0; i < captured.Count; i++)
            {
                Assert(captured[i].MatchesCurrent, "Captured live setting should match current: " + captured[i].Key);
                Assert(!captured[i].IsSelected, "Matching setting should auto-deselect in Diff");
            }

            SettingEntry flipped = new SettingEntry
            {
                Key = "explorer.show_extensions",
                Name = "Расширения файлов",
                Value = captured[0].Value == "true" ? "false" : "true",
                ValueDisplay = captured[0].Value == "true" ? "Скрыты" : "Показаны"
            };
            SettingsEngine.ComputeDiffAgainstCurrent(new List<SettingEntry> { flipped });
            Assert(!flipped.MatchesCurrent, "Flipped setting should NOT match current");
            Assert(flipped.IsSelected, "Changed setting should auto-select in Diff");
            Assert(flipped.DiffText.Contains("→"), "DiffText should show arrow transition");
            Assert(!string.IsNullOrWhiteSpace(flipped.DetailHint), "Diff should hydrate DetailHint automatically");
        }

        private static void TestSnapshotJsonRoundTrip()
        {
            ReWinSnapshot snap = new ReWinSnapshot
            {
                ProfileName = "Основной ПК",
                Apps = JsonCodec.LoadEmbeddedPresets(),
                Settings = SettingsEngine.CaptureCurrentSettings(),
                Debloat = new List<DebloatEntry>
                {
                    new DebloatEntry { Id = "bing_news", Name = "Bing News", PackagePattern = "Microsoft.BingNews", ShouldRemove = true }
                },
                Dotfiles = new List<DotfileEntry>
                {
                    new DotfileEntry { Id = "wt", Name = "Windows Terminal", TargetPath = @"%USERPROFILE%\test.json", Content = "{\"theme\":\"dark\"}" }
                },
                WindowsFeatures = new List<FeatureEntry>
                {
                    new FeatureEntry { Key = "DeveloperMode", Name = "Developer Mode", Enabled = true, RequiresAdmin = true }
                },
                PostCommands = new List<string> { "Write-Output 'Hello ReWin'" },
                DevEnv = new DevEnvSnapshot
                {
                    GitUserName = "Lasck",
                    GitUserEmail = "test@example.com",
                    VsCodeExtensions = new List<string> { "ms-python.python", "esbenp.prettier-vscode" },
                    UserPathEntries = new List<string> { "%USERPROFILE%\\bin" },
                    ScoopBuckets = new List<string> { "extras" },
                    ScoopPackages = new List<string> { "ripgrep", "extras/lazygit" },
                    NpmGlobalPackages = new List<string> { "typescript" },
                    PipPackages = new List<string> { "ruff" },
                    DotnetTools = new List<string> { "dotnet-ef" },
                    UserFonts = new List<string> { "JetBrainsMonoNerdFont-Regular.ttf" }
                }
            };

            string json = JsonCodec.SerializeSnapshot(snap);
            Assert(json.Contains("Основной ПК"), "UTF-8 Cyrillic preserved");
            Assert(!json.Contains("\\u041e"), "No ugly unicode escapes");

            ReWinSnapshot back = JsonCodec.DeserializeSnapshot(json);
            Assert(back.Apps.Count == snap.Apps.Count, "Apps count mismatch");
            Assert(back.Settings.Count == snap.Settings.Count, "Settings count mismatch");
            Assert(back.Debloat.Count == 1 && back.Debloat[0].ShouldRemove, "Debloat round-trip mismatch");
            Assert(back.Dotfiles.Count == 1 && back.Dotfiles[0].Content.Contains("dark"), "Dotfiles round-trip mismatch");
            Assert(back.WindowsFeatures.Count == 1 && back.WindowsFeatures[0].Key == "DeveloperMode", "WindowsFeatures round-trip mismatch");
            Assert(back.PostCommands.Count == 1, "PostCommands round-trip mismatch");
            Assert(back.DevEnv.GitUserName == "Lasck", "GitUserName mismatch");
            Assert(back.DevEnv.ScoopPackages.Count == 2 && back.DevEnv.NpmGlobalPackages[0] == "typescript", "Multi-DevEnv mismatch");
            Assert(back.DevEnv.PipPackages[0] == "ruff" && back.DevEnv.DotnetTools[0] == "dotnet-ef", "Pip/Dotnet mismatch");
            Assert(back.DevEnv.UserFonts.Count == 1, "UserFonts mismatch");
        }

        private static void TestWingetExportParser()
        {
            string sample = @"{
                ""Sources"": [
                    {
                        ""Packages"": [
                            { ""PackageIdentifier"": ""Google.Chrome"" },
                            { ""PackageIdentifier"": ""Valve.Steam"" },
                            { ""PackageIdentifier"": ""Microsoft.VisualStudioCode"" }
                        ]
                    }
                ]
            }";
            List<string> ids = SystemInspector.ParseWingetExportJson(sample);
            Assert(ids.Count == 3 && ids[1] == "Valve.Steam", "Winget export parse mismatch");
        }

        private static void TestInstallerInspector()
        {
            string tmp = Path.Combine(Path.GetTempPath(), "ReWinInsp_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tmp);
            try
            {
                string utf16Inno = Path.Combine(tmp, "inno_u16.exe");
                File.WriteAllBytes(utf16Inno, Encoding.Unicode.GetBytes("MZ...Inno Setup Setup Data (6.3)"));
                Assert(InstallerInspector.DetectKind(utf16Inno) == InstallerKind.InnoSetup, "UTF-16 Inno not detected");

                string nsis = Path.Combine(tmp, "nsis.exe");
                File.WriteAllBytes(nsis, Encoding.ASCII.GetBytes("MZ...NullsoftInst"));
                Assert(InstallerInspector.DetectKind(nsis) == InstallerKind.Nsis, "NSIS not detected");

                string exe, args;
                InstallerKind kind;
                InstallerInspector.BuildCommand(Path.Combine(tmp, "pkg.msi"), "", out exe, out args, out kind);
                Assert(kind == InstallerKind.Msi && exe == "msiexec.exe" && args.Contains("/qn /norestart"), "MSI command failed");
            }
            finally { try { Directory.Delete(tmp, true); } catch { } }
        }

        private static void TestGitHubMatcher()
        {
            string sample = @"{ ""tag_name"": ""v3.1.0"", ""assets"": [
                { ""name"": ""App-arm64.exe"", ""browser_download_url"": ""https://x/arm.exe"" },
                { ""name"": ""App-x64.exe"", ""browser_download_url"": ""https://x/x64.exe"" }
            ]}";
            GitHubAsset a = ApplyEngine.ParseGitHubRelease(sample, @"App-x64\.exe$");
            Assert(a.Tag == "v3.1.0" && a.Url == "https://x/x64.exe", "GitHub match failed");
        }

        private static void TestEndToEndApply()
        {
            string tmp = Path.Combine(Path.GetTempPath(), "ReWinE2E_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tmp);
            try
            {
                string marker = Path.Combine(tmp, "done.txt");
                string exe = CompileMockInnoInstaller(tmp, marker);
                byte[] payload = File.ReadAllBytes(exe);
                string sha = ApplyEngine.ComputeSha256(exe);

                int reqs = 0;
                TcpListener tcp = new TcpListener(IPAddress.Loopback, 0);
                tcp.Start();
                int port = ((IPEndPoint)tcp.LocalEndpoint).Port;
                CancellationTokenSource cts = new CancellationTokenSource();

                Task.Run(delegate
                {
                    while (!cts.IsCancellationRequested)
                    {
                        try
                        {
                            if (!tcp.Pending()) { Thread.Sleep(15); continue; }
                            using (TcpClient c = tcp.AcceptTcpClient())
                            using (NetworkStream ns = c.GetStream())
                            {
                                byte[] buf = new byte[2048];
                                ns.Read(buf, 0, buf.Length);
                                int n = Interlocked.Increment(ref reqs);
                                if (n == 1)
                                {
                                    byte[] err = Encoding.ASCII.GetBytes("HTTP/1.1 503 Busy\r\nContent-Length: 4\r\nConnection: close\r\n\r\nWait");
                                    ns.Write(err, 0, err.Length);
                                }
                                else
                                {
                                    byte[] hdr = Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Length: " + payload.Length + "\r\nConnection: close\r\n\r\n");
                                    ns.Write(hdr, 0, hdr.Length);
                                    ns.Write(payload, 0, payload.Length);
                                }
                                ns.Flush();
                            }
                        }
                        catch { }
                    }
                });

                try
                {
                    Logger log = new Logger(Path.Combine(tmp, "logs"));
                    ApplyEngine eng = new ApplyEngine(log, null);
                    AppEntry app = new AppEntry
                    {
                        Id = "mock_app",
                        Name = "Mock App",
                        Source = "direct",
                        DirectUrl = string.Format("http://127.0.0.1:{0}/setup.exe", port),
                        Sha256 = sha,
                        DetectPath = marker,
                        IsSelected = true
                    };

                    ApplySummary s1 = eng.ApplySnapshotAsync(new List<AppEntry> { app }, new List<SettingEntry>(), null, false, true, null, CancellationToken.None).GetAwaiter().GetResult();
                    Assert(s1.AppsInstalled == 1 && s1.AppsFailed == 0 && reqs >= 2, "Expected install + retry");
                    Assert(File.Exists(marker) && File.ReadAllText(marker).Contains("/VERYSILENT"), "Inno UTF-16 silent args not passed");

                    ApplySummary s2 = eng.ApplySnapshotAsync(new List<AppEntry> { app }, new List<SettingEntry>(), null, false, true, null, CancellationToken.None).GetAwaiter().GetResult();
                    Assert(s2.AppsSkipped == 1 && s2.AppsInstalled == 0, "Expected skip on second run");
                }
                finally { cts.Cancel(); tcp.Stop(); }
            }
            finally { try { Directory.Delete(tmp, true); } catch { } }
        }

        private static void TestPortableZipSecurity()
        {
            string tmp = Path.Combine(Path.GetTempPath(), "ReWinZip_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tmp);
            try
            {
                string evil = Path.Combine(tmp, "evil.zip");
                using (ZipArchive z = ZipFile.Open(evil, ZipArchiveMode.Create))
                {
                    using (StreamWriter sw = new StreamWriter(z.CreateEntry("../../pwn.txt").Open())) sw.Write("x");
                }
                ApplyEngine eng = new ApplyEngine(new Logger(Path.Combine(tmp, "logs")), null);
                bool blocked = false;
                try { eng.ExtractZipPortable(new AppEntry { Id = "t", Name = "T", Source = "zip" }, evil, Path.Combine(tmp, "out")); }
                catch (IOException) { blocked = true; }
                Assert(blocked, "Zip Slip not blocked");
            }
            finally { try { Directory.Delete(tmp, true); } catch { } }
        }

        private static void TestRemoteSnapshotResolver()
        {
            string gid;
            string raw = JsonCodec.NormalizeRemoteUrl("https://github.com/Lasckuer/ReWin/blob/main/my.rewin.json", out gid);
            Assert(gid == null && raw == "https://raw.githubusercontent.com/Lasckuer/ReWin/main/my.rewin.json", "GitHub blob -> raw failed: " + raw);

            string gistApi = JsonCodec.NormalizeRemoteUrl("gist:abc123def", out gid);
            Assert(gid == "abc123def" && gistApi == "https://api.github.com/gists/abc123def", "gist: shorthand failed");

            string gistUrl = JsonCodec.NormalizeRemoteUrl("https://gist.github.com/Lasckuer/99887766", out gid);
            Assert(gid == "99887766" && gistUrl == "https://api.github.com/gists/99887766", "gist.github.com URL failed");

            string sampleGist = @"{ ""files"": { ""readme.md"": { ""content"": ""hi"" }, ""pc.rewin.json"": { ""content"": ""{\""profileName\"":\""Из Gist\""}"" } } }";
            string extracted = JsonCodec.ExtractJsonFromGistResponse(sampleGist);
            ReWinSnapshot parsed = JsonCodec.DeserializeSnapshot(extracted);
            Assert(parsed.ProfileName == "Из Gist", "Gist extraction failed");

            // End-to-end local HTTP remote snapshot fetch
            byte[] snapBytes = Encoding.UTF8.GetBytes(JsonCodec.SerializeSnapshot(new ReWinSnapshot { ProfileName = "Удалённый снимок" }));
            TcpListener tcp = new TcpListener(IPAddress.Loopback, 0);
            tcp.Start();
            int port = ((IPEndPoint)tcp.LocalEndpoint).Port;
            CancellationTokenSource cts = new CancellationTokenSource();
            Task.Run(delegate
            {
                try
                {
                    using (TcpClient c = tcp.AcceptTcpClient())
                    using (NetworkStream ns = c.GetStream())
                    {
                        byte[] buf = new byte[1024];
                        ns.Read(buf, 0, buf.Length);
                        byte[] hdr = Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Type: application/json\r\nContent-Length: " + snapBytes.Length + "\r\nConnection: close\r\n\r\n");
                        ns.Write(hdr, 0, hdr.Length);
                        ns.Write(snapBytes, 0, snapBytes.Length);
                        ns.Flush();
                    }
                }
                catch { }
            });
            try
            {
                ReWinSnapshot remote = JsonCodec.LoadSnapshotFromUrlAsync(string.Format("http://127.0.0.1:{0}/pc.rewin.json", port), CancellationToken.None).GetAwaiter().GetResult();
                Assert(remote.ProfileName == "Удалённый снимок", "Remote HTTP load failed");
            }
            finally { cts.Cancel(); tcp.Stop(); }
        }

        private static void TestDotfilesEngine()
        {
            // Secret sanitization in .gitconfig
            string dirty = "[url \"https://user:ghp_SECRET123@github.com/\"]\n\tinsteadOf = git://github.com/";
            string clean = DotfilesEngine.SanitizeGitConfig(dirty);
            Assert(!clean.Contains("ghp_SECRET123") && clean.Contains("https://github.com/"), "Git secret sanitizer failed: " + clean);

            // Private key overwrite must be blocked
            string err;
            DotfileEntry evilKey = new DotfileEntry { Id = "key", Name = "SSH Key", TargetPath = @"%TEMP%\id_ed25519", Content = "bad" };
            Assert(!DotfilesEngine.RestoreDotfile(evilKey, null, out err), "SSH private key write should be blocked");

            // Traversal outside profile/temp must be blocked
            Assert(DotfilesEngine.ExpandAndValidateTargetPath(@"C:\Windows\System32\evil.txt") == null, "System path should be rejected");
            Assert(DotfilesEngine.ExpandAndValidateTargetPath(@"%USERPROFILE%\..\evil.txt") == null, "Path traversal should be rejected");

            // Safe restore + backup + Diff
            string tmp = Path.Combine(Path.GetTempPath(), "ReWinDot_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tmp);
            try
            {
                string filePath = Path.Combine(tmp, "settings.json");
                File.WriteAllText(filePath, "{\"fontSize\": 12}", Encoding.UTF8);

                DotfileEntry entry = new DotfileEntry
                {
                    Id = "test_cfg",
                    Name = "Test Config",
                    TargetPath = filePath,
                    Content = "{\"fontSize\": 14}"
                };

                DotfilesEngine.ComputeDiffAgainstCurrent(new List<DotfileEntry> { entry });
                Assert(entry.ExistsLocally && !entry.MatchesCurrent && entry.IsSelected, "Dotfile Diff should detect change");

                string bDir = Path.Combine(tmp, "bak");
                Assert(DotfilesEngine.RestoreDotfile(entry, null, out err, bDir), "Dotfile restore failed: " + err);
                Assert(File.ReadAllText(filePath, Encoding.UTF8) == "{\"fontSize\": 14}", "Updated content mismatch");
                Assert(Directory.GetFiles(bDir).Length == 1, "Backup file not created before overwrite");

                DotfilesEngine.ComputeDiffAgainstCurrent(new List<DotfileEntry> { entry });
                Assert(entry.MatchesCurrent && !entry.IsSelected, "Dotfile should match after restore");
            }
            finally { try { Directory.Delete(tmp, true); } catch { } }
        }

        private static void TestDebloatMatching()
        {
            HashSet<string> installed = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                "Microsoft.BingNews",
                "Clipchamp.Clipchamp",
                "Microsoft.WindowsTerminal"
            };
            Assert(DebloatEngine.MatchesInstalled("Microsoft.BingNews", installed), "Should match BingNews");
            Assert(!DebloatEngine.MatchesInstalled("Microsoft.Copilot", installed), "Should NOT match absent Copilot");
            Assert(DebloatEngine.GetCatalog().Count >= 12, "Debloat catalog too small");
        }

        private static void TestMultiPackageParsers()
        {
            string scoopSample = @"{ ""buckets"": [{""Name"":""main""},{""Name"":""extras""}], ""apps"": [{""Name"":""git"",""Source"":""main""},{""Name"":""lazygit"",""Source"":""extras""}] }";
            List<string> buckets, apps;
            DevEnvEngine.ParseScoopExportJson(scoopSample, out buckets, out apps);
            Assert(buckets.Count == 1 && buckets[0] == "extras", "Scoop buckets parse failed");
            Assert(apps.Count == 2 && apps[0] == "git" && apps[1] == "extras/lazygit", "Scoop apps parse failed");

            string npmSample = @"{ ""dependencies"": { ""npm"": {""version"":""10.0""}, ""typescript"": {""version"":""5.5""}, ""pnpm"": {""version"":""9.0""} } }";
            List<string> npm = DevEnvEngine.ParseNpmGlobalJson(npmSample);
            Assert(npm.Count == 2 && !npm.Contains("npm") && npm.Contains("typescript"), "npm parse failed");

            string pipSample = @"[ {""name"":""pip""}, {""name"":""ruff""}, {""name"":""black""} ]";
            List<string> pip = DevEnvEngine.ParsePipListJson(pipSample);
            Assert(pip.Count == 2 && !pip.Contains("pip") && pip.Contains("ruff"), "pip parse failed");

            string dotnetSample = "Package Id      Version      Commands\r\n--------------------------------------\r\ndotnet-ef       8.0.0        dotnet-ef\r\ndotnet-format   5.1.0        dotnet-format\r\n";
            List<string> dt = DevEnvEngine.ParseDotnetToolsOutput(dotnetSample);
            Assert(dt.Count == 2 && dt[0] == "dotnet-ef", "dotnet tool parse failed");
        }

        private static void TestOfflineUsbCache()
        {
            string tmp = Path.Combine(Path.GetTempPath(), "ReWinCache_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tmp);
            try
            {
                string marker = Path.Combine(tmp, "offline_done.txt");
                string exe = CompileMockInnoInstaller(tmp, marker);
                byte[] payload = File.ReadAllBytes(exe);

                TcpListener tcp = new TcpListener(IPAddress.Loopback, 0);
                tcp.Start();
                int port = ((IPEndPoint)tcp.LocalEndpoint).Port;
                CancellationTokenSource cts = new CancellationTokenSource();

                Task.Run(delegate
                {
                    while (!cts.IsCancellationRequested)
                    {
                        try
                        {
                            if (!tcp.Pending()) { Thread.Sleep(15); continue; }
                            using (TcpClient c = tcp.AcceptTcpClient())
                            using (NetworkStream ns = c.GetStream())
                            {
                                byte[] buf = new byte[1024];
                                ns.Read(buf, 0, buf.Length);
                                byte[] hdr = Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Length: " + payload.Length + "\r\nConnection: close\r\n\r\n");
                                ns.Write(hdr, 0, hdr.Length);
                                ns.Write(payload, 0, payload.Length);
                                ns.Flush();
                            }
                        }
                        catch { }
                    }
                });

                Logger log = new Logger(Path.Combine(tmp, "logs"));
                ApplyEngine eng = new ApplyEngine(log, null);
                AppEntry app = new AppEntry
                {
                    Id = "offline_mock",
                    Name = "Offline Mock",
                    Source = "direct",
                    DirectUrl = string.Format("http://127.0.0.1:{0}/offline_setup.exe", port),
                    DetectPath = marker,
                    IsSelected = true
                };

                string cacheDir = Path.Combine(tmp, "usb_cache");
                OfflineCacheResult cr = eng.PrepareOfflineCacheAsync(new List<AppEntry> { app }, cacheDir, null, CancellationToken.None).GetAwaiter().GetResult();
                Assert(cr.CachedCount == 1 && cr.FailedCount == 0 && File.Exists(cr.ManifestPath), "Offline cache build failed");

                // KILL the HTTP server completely to prove zero-network installation from USB cache!
                cts.Cancel();
                tcp.Stop();

                ApplyOptions opts = new ApplyOptions
                {
                    WingetAvailable = false,
                    SkipInstalled = true,
                    CacheDirectories = new List<string> { cacheDir }
                };
                ApplySummary sum = eng.ApplyFullSnapshotAsync(
                    new List<AppEntry> { app },
                    null, null, null, null, null, null,
                    opts, null, CancellationToken.None).GetAwaiter().GetResult();

                Assert(sum.AppsInstalled == 1 && sum.AppsFailed == 0, "Offline cache install failed");
                Assert(File.Exists(marker) && File.ReadAllText(marker).Contains("/VERYSILENT"), "Offline cached installer did not run silently");
            }
            finally { try { Directory.Delete(tmp, true); } catch { } }
        }

        private static void TestResumeCheckpoint()
        {
            string tmp = Path.Combine(Path.GetTempPath(), "ReWinResume_" + Guid.NewGuid().ToString("N") + ".json");
            try
            {
                ResumeCheckpoint cp = new ResumeCheckpoint
                {
                    SnapshotPath = @"D:\my.rewin.json",
                    CompletedAppIds = new List<string> { "chrome", "vscode" },
                    SettingsDone = true,
                    DebloatDone = false
                };
                ResumeManager.SaveCheckpoint(cp, tmp);
                ResumeCheckpoint back = ResumeManager.LoadCheckpoint(tmp);
                Assert(back != null && back.SnapshotPath == @"D:\my.rewin.json", "Checkpoint path mismatch");
                Assert(back.CompletedAppIds.Count == 2 && back.SettingsDone && !back.DebloatDone, "Checkpoint flags mismatch");

                ResumeManager.ClearCheckpoint(tmp, false);
                Assert(!File.Exists(tmp), "Checkpoint was not cleared");
            }
            finally { try { if (File.Exists(tmp)) File.Delete(tmp); } catch { } }
        }

        private static void TestAutounattendGenerator()
        {
            string xml = AutomationExporter.GenerateAutounattendXml("my-pc.rewin.json", true, true, "Lasck & Dev");
            Assert(xml.Contains("BypassTPMCheck"), "Missing Win11 TPM bypass");
            Assert(xml.Contains("BypassNRO"), "Missing MS Account BypassNRO");
            Assert(xml.Contains("FirstLogonCommands"), "Missing FirstLogonCommands");
            Assert(xml.Contains("Lasck &amp; Dev"), "XML escaping failed for username");
            Assert(xml.Contains("my-pc.rewin.json"), "Snapshot filename missing in autounattend.xml");

            string remoteXml = AutomationExporter.GenerateAutounattendXml("https://example.com/pc.rewin.json", false, true, "Admin");
            Assert(!remoteXml.Contains("BypassTPMCheck"), "BypassTPMCheck should be omitted when disabled");
            Assert(remoteXml.Contains("https://example.com/pc.rewin.json"), "Remote URL missing in autounattend.xml");
        }

        private static string CompileMockInnoInstaller(string tmpDir, string markerPath)
        {
            string src = Path.Combine(tmpDir, "mock.cs");
            string exe = Path.Combine(tmpDir, "mock.exe");
            File.WriteAllText(src,
                "using System.IO; class M { static string S = \"Inno Setup Setup Data\"; static int Main(string[] a) { File.WriteAllText(@\"" +
                markerPath.Replace("\"", "\"\"") + "\", string.Join(\" \", a) + S.Length); return 0; } }", Encoding.UTF8);
            string csc = @"C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe";
            var cr = ApplyEngine.RunProcessCaptureAsync(csc, "/nologo /out:\"" + exe + "\" \"" + src + "\"", CancellationToken.None).GetAwaiter().GetResult();
            Assert(cr.ExitCode == 0 && File.Exists(exe), "Mock exe compile failed");
            return exe;
        }
    }
}
