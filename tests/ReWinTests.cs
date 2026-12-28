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

            Run("1. Live Windows settings capture & diff engine", TestSettingsCaptureAndDiff);
            Run("2. Snapshot JSON round-trip with UTF-8 Cyrillic & DevEnv", TestSnapshotJsonRoundTrip);
            Run("3. Winget export JSON parser", TestWingetExportParser);
            Run("4. Installer binary signature detector (ASCII + UTF-16)", TestInstallerInspector);
            Run("5. GitHub Releases asset matcher", TestGitHubMatcher);
            Run("6. End-to-end HTTP download, retry, SHA-256, silent install & skip", TestEndToEndApply);
            Run("7. Portable ZIP extraction & Zip Slip security", TestPortableZipSecurity);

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
            Assert(captured.Count >= 18, "Expected >= 18 Windows settings, got " + captured.Count);

            // Exact clone should report 100% matching
            SettingsEngine.ComputeDiffAgainstCurrent(captured);
            for (int i = 0; i < captured.Count; i++)
            {
                Assert(captured[i].MatchesCurrent, "Captured live setting should match current: " + captured[i].Key);
                Assert(!captured[i].IsSelected, "Matching setting should auto-deselect in Diff");
            }

            // Flipping a value should produce a real Diff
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
        }

        private static void TestSnapshotJsonRoundTrip()
        {
            ReWinSnapshot snap = new ReWinSnapshot
            {
                ProfileName = "Основной ПК",
                Apps = JsonCodec.LoadEmbeddedPresets(),
                Settings = SettingsEngine.CaptureCurrentSettings(),
                DevEnv = new DevEnvSnapshot
                {
                    GitUserName = "Lasck",
                    GitUserEmail = "test@example.com",
                    VsCodeExtensions = new List<string> { "ms-python.python", "esbenp.prettier-vscode" },
                    UserPathEntries = new List<string> { "%USERPROFILE%\\bin" }
                }
            };

            string json = JsonCodec.SerializeSnapshot(snap);
            Assert(json.Contains("Основной ПК"), "UTF-8 Cyrillic preserved");
            Assert(!json.Contains("\\u041e"), "No ugly unicode escapes");

            ReWinSnapshot back = JsonCodec.DeserializeSnapshot(json);
            Assert(back.Apps.Count == snap.Apps.Count, "Apps count mismatch");
            Assert(back.Settings.Count == snap.Settings.Count, "Settings count mismatch");
            Assert(back.DevEnv.GitUserName == "Lasck", "GitUserName mismatch");
            Assert(back.DevEnv.VsCodeExtensions.Count == 2, "VsCodeExtensions mismatch");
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
                string src = Path.Combine(tmp, "mock.cs");
                string exe = Path.Combine(tmp, "mock.exe");
                File.WriteAllText(src,
                    "using System.IO; class M { static string S = \"Inno Setup Setup Data\"; static int Main(string[] a) { File.WriteAllText(@\"" +
                    marker.Replace("\"", "\"\"") + "\", string.Join(\" \", a) + S.Length); return 0; } }", Encoding.UTF8);

                string csc = @"C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe";
                var cr = ApplyEngine.RunProcessCaptureAsync(csc, "/nologo /out:\"" + exe + "\" \"" + src + "\"", CancellationToken.None).GetAwaiter().GetResult();
                Assert(cr.ExitCode == 0 && File.Exists(exe), "Mock exe compile failed");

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
    }
}
