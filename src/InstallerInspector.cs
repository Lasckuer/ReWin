using System;
using System.Diagnostics;
using System.IO;
using System.Text;

namespace ReWin
{
    public enum InstallerKind
    {
        Msi,
        Msix,
        Zip,
        InnoSetup,
        Nsis,
        WixBurn,
        InstallShield,
        Squirrel,
        SevenZipSfx,
        UnknownExe
    }

    public enum ExitOutcome
    {
        Success,
        SuccessReboot,
        AlreadyInstalled,
        RetryBusy,
        Failed
    }

    public static class InstallerInspector
    {
        private static readonly byte[][] InnoSigs = DualEncoding(new string[] { "Inno Setup Setup Data", "JR.Inno.Setup", "InnoSetupLdrWindow" });
        private static readonly byte[][] NsisSigs = DualEncoding(new string[] { "NullsoftInst", "Nullsoft.NSIS" });
        private static readonly byte[][] WixSigs = DualEncoding(new string[] { ".wixburn", "WixBurn" });
        private static readonly byte[][] IsSigs = DualEncoding(new string[] { "InstallShield", "ISSetupStream" });
        private static readonly byte[][] SquirrelSigs = DualEncoding(new string[] { "Squirrel.Windows", "SquirrelTemp" });
        private static readonly byte[][] SevenZipSigs = DualEncoding(new string[] { ";!@Install@!UTF-8!", "7zS.sfx" });

        private static byte[][] DualEncoding(string[] markers)
        {
            byte[][] res = new byte[markers.Length * 2][];
            for (int i = 0; i < markers.Length; i++)
            {
                res[i * 2] = Encoding.ASCII.GetBytes(markers[i]);
                res[i * 2 + 1] = Encoding.Unicode.GetBytes(markers[i]);
            }
            return res;
        }

        public static InstallerKind DetectKind(string filePath)
        {
            if (string.IsNullOrWhiteSpace(filePath)) return InstallerKind.UnknownExe;
            string ext = (Path.GetExtension(filePath) ?? "").ToLowerInvariant();
            if (ext == ".msi") return InstallerKind.Msi;
            if (ext == ".msix" || ext == ".msixbundle" || ext == ".appx") return InstallerKind.Msix;
            if (ext == ".zip") return InstallerKind.Zip;
            if (!File.Exists(filePath)) return InstallerKind.UnknownExe;

            try
            {
                FileVersionInfo v = FileVersionInfo.GetVersionInfo(filePath);
                string meta = string.Format("{0} {1} {2} {3}", v.FileDescription ?? "", v.ProductName ?? "", v.Comments ?? "", v.CompanyName ?? "");
                if (meta.IndexOf("Inno Setup", StringComparison.OrdinalIgnoreCase) >= 0) return InstallerKind.InnoSetup;
                if (meta.IndexOf("Nullsoft", StringComparison.OrdinalIgnoreCase) >= 0) return InstallerKind.Nsis;
                if (meta.IndexOf("InstallShield", StringComparison.OrdinalIgnoreCase) >= 0) return InstallerKind.InstallShield;
                if (meta.IndexOf("Squirrel", StringComparison.OrdinalIgnoreCase) >= 0) return InstallerKind.Squirrel;
            }
            catch { }

            try
            {
                using (FileStream fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    int headLen = (int)Math.Min(fs.Length, 3 * 1024 * 1024);
                    byte[] head = new byte[headLen];
                    int r1 = ReadExact(fs, head, headLen);
                    InstallerKind k = Match(head, r1);
                    if (k != InstallerKind.UnknownExe) return k;

                    if (fs.Length > headLen)
                    {
                        int tailLen = (int)Math.Min(fs.Length - headLen, 512 * 1024);
                        fs.Seek(fs.Length - tailLen, SeekOrigin.Begin);
                        byte[] tail = new byte[tailLen];
                        int r2 = ReadExact(fs, tail, tailLen);
                        return Match(tail, r2);
                    }
                }
            }
            catch { }
            return InstallerKind.UnknownExe;
        }

        public static string DefaultSilentArgs(InstallerKind kind)
        {
            switch (kind)
            {
                case InstallerKind.Msi: return "/qn /norestart";
                case InstallerKind.InnoSetup: return "/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /SP-";
                case InstallerKind.Nsis: return "/S";
                case InstallerKind.WixBurn: return "/quiet /norestart";
                case InstallerKind.InstallShield: return "/s /v\"/qn /norestart\"";
                case InstallerKind.Squirrel: return "--silent";
                case InstallerKind.SevenZipSfx: return "-y";
                default: return "/S";
            }
        }

        public static void BuildCommand(string filePath, string customArgs, out string exe, out string args, out InstallerKind kind)
        {
            kind = DetectKind(filePath);
            string flags = !string.IsNullOrWhiteSpace(customArgs) ? customArgs.Trim() : DefaultSilentArgs(kind);

            if (kind == InstallerKind.Msi)
            {
                exe = "msiexec.exe";
                args = string.Format("/i \"{0}\" {1}", filePath, flags);
            }
            else if (kind == InstallerKind.Msix)
            {
                exe = "powershell.exe";
                args = string.Format("-NoProfile -ExecutionPolicy Bypass -Command \"Add-AppxPackage -Path '{0}'\"", filePath.Replace("'", "''"));
            }
            else
            {
                exe = filePath;
                args = flags;
            }
        }

        public static ExitOutcome InterpretExitCode(int code, bool isWinget)
        {
            if (code == 0) return ExitOutcome.Success;
            if (code == 3010 || code == 1641) return ExitOutcome.SuccessReboot;
            if (code == 1618) return ExitOutcome.RetryBusy;
            if (isWinget && (code == -1978335189 || code == -1978335188 || code == -1978335212 || code == -1978335135))
                return ExitOutcome.AlreadyInstalled;
            return ExitOutcome.Failed;
        }

        private static InstallerKind Match(byte[] buf, int len)
        {
            if (HasAny(buf, len, InnoSigs)) return InstallerKind.InnoSetup;
            if (HasAny(buf, len, NsisSigs)) return InstallerKind.Nsis;
            if (HasAny(buf, len, WixSigs)) return InstallerKind.WixBurn;
            if (HasAny(buf, len, IsSigs)) return InstallerKind.InstallShield;
            if (HasAny(buf, len, SquirrelSigs)) return InstallerKind.Squirrel;
            if (HasAny(buf, len, SevenZipSigs)) return InstallerKind.SevenZipSfx;
            return InstallerKind.UnknownExe;
        }

        private static bool HasAny(byte[] hay, int len, byte[][] needles)
        {
            for (int i = 0; i < needles.Length; i++)
                if (Find(hay, len, needles[i]) >= 0) return true;
            return false;
        }

        private static int Find(byte[] hay, int len, byte[] needle)
        {
            int limit = len - needle.Length;
            if (limit < 0 || needle.Length == 0) return -1;
            byte first = needle[0];
            for (int i = 0; i <= limit; i++)
            {
                if (hay[i] != first) continue;
                bool ok = true;
                for (int j = 1; j < needle.Length; j++) { if (hay[i + j] != needle[j]) { ok = false; break; } }
                if (ok) return i;
            }
            return -1;
        }

        private static int ReadExact(Stream s, byte[] buf, int count)
        {
            int total = 0;
            while (total < count)
            {
                int n = s.Read(buf, total, count - total);
                if (n <= 0) break;
                total += n;
            }
            return total;
        }
    }
}
