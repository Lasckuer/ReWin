using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace ReWin
{
    public static class JsonCodec
    {
        public static void SaveSnapshot(string path, ReWinSnapshot snapshot)
        {
            string dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);
            File.WriteAllText(path, SerializeSnapshot(snapshot), new UTF8Encoding(false));
        }

        public static ReWinSnapshot LoadSnapshot(string path)
        {
            string json = File.ReadAllText(path, Encoding.UTF8);
            return DeserializeSnapshot(json);
        }

        public static bool IsRemoteSnapshotRef(string input)
        {
            if (string.IsNullOrWhiteSpace(input)) return false;
            string s = input.Trim();
            return s.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
                   s.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ||
                   s.StartsWith("gist:", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// Converts GitHub blob URLs to raw.githubusercontent.com and identifies GitHub Gist IDs.
        /// </summary>
        public static string NormalizeRemoteUrl(string input, out string gistId)
        {
            gistId = null;
            string s = (input ?? "").Trim();
            if (s.StartsWith("gist:", StringComparison.OrdinalIgnoreCase))
            {
                gistId = s.Substring(5).Trim().Trim('/');
                return "https://api.github.com/gists/" + gistId;
            }

            // https://gist.github.com/user/<id> -> GitHub Gist API
            if (s.IndexOf("gist.github.com/", StringComparison.OrdinalIgnoreCase) >= 0 &&
                s.IndexOf("gist.githubusercontent.com/", StringComparison.OrdinalIgnoreCase) < 0)
            {
                try
                {
                    Uri u = new Uri(s);
                    string[] segs = u.AbsolutePath.Trim('/').Split('/');
                    if (segs.Length >= 1)
                    {
                        gistId = segs[segs.Length - 1];
                        if (string.Equals(gistId, "raw", StringComparison.OrdinalIgnoreCase) && segs.Length >= 2)
                            gistId = segs[segs.Length - 2];
                        return "https://api.github.com/gists/" + gistId;
                    }
                }
                catch { }
            }

            // https://github.com/owner/repo/blob/branch/path -> https://raw.githubusercontent.com/owner/repo/branch/path
            if (s.IndexOf("github.com/", StringComparison.OrdinalIgnoreCase) >= 0 &&
                s.IndexOf("/blob/", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                int idx = s.IndexOf("github.com/", StringComparison.OrdinalIgnoreCase);
                string rest = s.Substring(idx + "github.com/".Length);
                int blobIdx = rest.IndexOf("/blob/", StringComparison.OrdinalIgnoreCase);
                if (blobIdx > 0)
                {
                    string prefix = rest.Substring(0, blobIdx);
                    string suffix = rest.Substring(blobIdx + "/blob/".Length);
                    return "https://raw.githubusercontent.com/" + prefix + "/" + suffix;
                }
            }

            return s;
        }

        public static string ExtractJsonFromGistResponse(string gistApiJson)
        {
            JavaScriptSerializer js = new JavaScriptSerializer { MaxJsonLength = 20 * 1024 * 1024 };
            Dictionary<string, object> root = js.Deserialize<Dictionary<string, object>>(gistApiJson);
            if (root == null) throw new InvalidDataException("Некорректный ответ GitHub Gist API.");

            Dictionary<string, object> files = Dict(root, "files");
            if (files == null || files.Count == 0) throw new InvalidDataException("В Gist нет файлов.");

            string fallbackContent = null;
            foreach (KeyValuePair<string, object> kv in files)
            {
                Dictionary<string, object> f = kv.Value as Dictionary<string, object>;
                if (f == null) continue;
                string content = Str(f, "content", "");
                if (string.IsNullOrWhiteSpace(content)) continue;

                if (kv.Key.EndsWith(".rewin.json", StringComparison.OrdinalIgnoreCase)) return content;
                if (kv.Key.EndsWith(".json", StringComparison.OrdinalIgnoreCase) && fallbackContent == null) fallbackContent = content;
                if (fallbackContent == null) fallbackContent = content;
            }

            if (!string.IsNullOrWhiteSpace(fallbackContent)) return fallbackContent;
            throw new InvalidDataException("В Gist не найден JSON-файл снимка.");
        }

        public static async Task<ReWinSnapshot> LoadSnapshotFromUrlAsync(string input, CancellationToken ct)
        {
            try { ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12 | (SecurityProtocolType)3072; }
            catch { ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12; }

            string gistId;
            string url = NormalizeRemoteUrl(input, out gistId);

            using (HttpClientHandler handler = new HttpClientHandler
            {
                AllowAutoRedirect = true,
                AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate
            })
            using (HttpClient http = new HttpClient(handler))
            {
                http.Timeout = TimeSpan.FromSeconds(30);
                http.DefaultRequestHeaders.UserAgent.ParseAdd("ReWin/2.1 (+https://github.com/Lasckuer/ReWin)");
                if (!string.IsNullOrEmpty(gistId))
                    http.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");

                using (HttpResponseMessage resp = await http.GetAsync(url, ct))
                {
                    if (!resp.IsSuccessStatusCode)
                        throw new Exception("HTTP " + (int)resp.StatusCode + " при загрузке снимка: " + url);
                    string body = await resp.Content.ReadAsStringAsync();
                    if (!string.IsNullOrEmpty(gistId))
                        body = ExtractJsonFromGistResponse(body);
                    return DeserializeSnapshot(body);
                }
            }
        }

        public static List<AppEntry> LoadEmbeddedPresets()
        {
            Assembly asm = Assembly.GetExecutingAssembly();
            Stream s = asm.GetManifestResourceStream("presets.json");
            if (s == null)
            {
                string[] names = asm.GetManifestResourceNames();
                for (int i = 0; i < names.Length; i++)
                {
                    if (names[i].EndsWith("presets.json", StringComparison.OrdinalIgnoreCase))
                    {
                        s = asm.GetManifestResourceStream(names[i]);
                        break;
                    }
                }
            }
            if (s == null) return new List<AppEntry>();

            using (s)
            using (StreamReader sr = new StreamReader(s, Encoding.UTF8))
            {
                ReWinSnapshot snap = DeserializeSnapshot(sr.ReadToEnd());
                return snap.Apps ?? new List<AppEntry>();
            }
        }

        public static string SerializeSnapshot(ReWinSnapshot snap)
        {
            Dictionary<string, object> root = new Dictionary<string, object>();
            root["schemaVersion"] = snap.SchemaVersion ?? "2.1";
            root["profileName"] = snap.ProfileName ?? ("Windows Snapshot — " + Environment.MachineName);
            root["capturedAt"] = snap.CapturedAt ?? DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ");
            root["machineName"] = snap.MachineName ?? Environment.MachineName;
            root["windowsVersion"] = snap.WindowsVersion ?? Environment.OSVersion.VersionString;

            List<object> appsList = new List<object>();
            if (snap.Apps != null)
            {
                for (int i = 0; i < snap.Apps.Count; i++)
                {
                    AppEntry a = snap.Apps[i];
                    Dictionary<string, object> d = new Dictionary<string, object>();
                    d["id"] = a.Id ?? "";
                    d["name"] = a.Name ?? "";
                    if (!string.IsNullOrWhiteSpace(a.Category)) d["category"] = a.Category;
                    d["source"] = a.Source ?? "winget";
                    if (!string.IsNullOrWhiteSpace(a.WingetId)) d["wingetId"] = a.WingetId;
                    if (!string.IsNullOrWhiteSpace(a.DirectUrl)) d["directUrl"] = a.DirectUrl;
                    if (!string.IsNullOrWhiteSpace(a.GithubRepo)) d["githubRepo"] = a.GithubRepo;
                    if (!string.IsNullOrWhiteSpace(a.AssetPattern)) d["assetPattern"] = a.AssetPattern;
                    if (!string.IsNullOrWhiteSpace(a.SilentArgs)) d["silentArgs"] = a.SilentArgs;
                    if (!string.IsNullOrWhiteSpace(a.Sha256)) d["sha256"] = a.Sha256;
                    if (!string.IsNullOrWhiteSpace(a.DetectName)) d["detectName"] = a.DetectName;
                    if (!string.IsNullOrWhiteSpace(a.DetectPath)) d["detectPath"] = a.DetectPath;
                    if (!string.IsNullOrWhiteSpace(a.ZipDir)) d["zipDir"] = a.ZipDir;
                    if (!string.IsNullOrWhiteSpace(a.ZipExe)) d["zipExe"] = a.ZipExe;
                    if (a.AddToPath) d["addToPath"] = true;
                    if (a.CreateShortcut) d["createShortcut"] = true;
                    if (a.Profiles != null && a.Profiles.Count > 0) d["profiles"] = a.Profiles;
                    appsList.Add(d);
                }
            }
            root["apps"] = appsList;

            List<object> settingsList = new List<object>();
            if (snap.Settings != null)
            {
                for (int i = 0; i < snap.Settings.Count; i++)
                {
                    SettingEntry se = snap.Settings[i];
                    Dictionary<string, object> d = new Dictionary<string, object>();
                    d["key"] = se.Key ?? "";
                    d["name"] = se.Name ?? "";
                    d["category"] = se.Category ?? "Система";
                    d["value"] = se.Value ?? "";
                    d["valueDisplay"] = se.ValueDisplay ?? se.Value ?? "";
                    if (se.RequiresAdmin) d["requiresAdmin"] = true;
                    if (se.NeedsExplorerRestart) d["needsExplorerRestart"] = true;
                    settingsList.Add(d);
                }
            }
            root["settings"] = settingsList;

            if (snap.Debloat != null && snap.Debloat.Count > 0)
            {
                List<object> debList = new List<object>();
                for (int i = 0; i < snap.Debloat.Count; i++)
                {
                    DebloatEntry db = snap.Debloat[i];
                    Dictionary<string, object> d = new Dictionary<string, object>();
                    d["id"] = db.Id ?? "";
                    d["name"] = db.Name ?? "";
                    d["packagePattern"] = db.PackagePattern ?? "";
                    if (!string.IsNullOrWhiteSpace(db.Category)) d["category"] = db.Category;
                    d["shouldRemove"] = db.ShouldRemove;
                    debList.Add(d);
                }
                root["debloat"] = debList;
            }

            if (snap.Dotfiles != null && snap.Dotfiles.Count > 0)
            {
                List<object> dotList = new List<object>();
                for (int i = 0; i < snap.Dotfiles.Count; i++)
                {
                    DotfileEntry df = snap.Dotfiles[i];
                    Dictionary<string, object> d = new Dictionary<string, object>();
                    d["id"] = df.Id ?? "";
                    d["name"] = df.Name ?? "";
                    d["targetPath"] = df.TargetPath ?? "";
                    d["content"] = df.Content ?? "";
                    dotList.Add(d);
                }
                root["dotfiles"] = dotList;
            }

            if (snap.WindowsFeatures != null && snap.WindowsFeatures.Count > 0)
            {
                List<object> featList = new List<object>();
                for (int i = 0; i < snap.WindowsFeatures.Count; i++)
                {
                    FeatureEntry fe = snap.WindowsFeatures[i];
                    Dictionary<string, object> d = new Dictionary<string, object>();
                    d["key"] = fe.Key ?? "";
                    d["name"] = fe.Name ?? "";
                    d["enabled"] = fe.Enabled;
                    if (fe.RequiresAdmin) d["requiresAdmin"] = true;
                    featList.Add(d);
                }
                root["windowsFeatures"] = featList;
            }

            if (snap.PostCommands != null && snap.PostCommands.Count > 0)
            {
                root["postCommands"] = snap.PostCommands;
            }

            Dictionary<string, object> dev = new Dictionary<string, object>();
            if (snap.DevEnv != null)
            {
                if (!string.IsNullOrWhiteSpace(snap.DevEnv.GitUserName)) dev["gitUserName"] = snap.DevEnv.GitUserName;
                if (!string.IsNullOrWhiteSpace(snap.DevEnv.GitUserEmail)) dev["gitUserEmail"] = snap.DevEnv.GitUserEmail;
                if (!string.IsNullOrWhiteSpace(snap.DevEnv.GitDefaultBranch)) dev["gitDefaultBranch"] = snap.DevEnv.GitDefaultBranch;
                if (snap.DevEnv.VsCodeExtensions != null && snap.DevEnv.VsCodeExtensions.Count > 0) dev["vsCodeExtensions"] = snap.DevEnv.VsCodeExtensions;
                if (snap.DevEnv.UserPathEntries != null && snap.DevEnv.UserPathEntries.Count > 0) dev["userPathEntries"] = snap.DevEnv.UserPathEntries;
                if (snap.DevEnv.ScoopBuckets != null && snap.DevEnv.ScoopBuckets.Count > 0) dev["scoopBuckets"] = snap.DevEnv.ScoopBuckets;
                if (snap.DevEnv.ScoopPackages != null && snap.DevEnv.ScoopPackages.Count > 0) dev["scoopPackages"] = snap.DevEnv.ScoopPackages;
                if (snap.DevEnv.NpmGlobalPackages != null && snap.DevEnv.NpmGlobalPackages.Count > 0) dev["npmGlobalPackages"] = snap.DevEnv.NpmGlobalPackages;
                if (snap.DevEnv.PipPackages != null && snap.DevEnv.PipPackages.Count > 0) dev["pipPackages"] = snap.DevEnv.PipPackages;
                if (snap.DevEnv.DotnetTools != null && snap.DevEnv.DotnetTools.Count > 0) dev["dotnetTools"] = snap.DevEnv.DotnetTools;
                if (snap.DevEnv.UserFonts != null && snap.DevEnv.UserFonts.Count > 0) dev["userFonts"] = snap.DevEnv.UserFonts;
            }
            root["devEnv"] = dev;

            StringBuilder sb = new StringBuilder();
            WritePretty(sb, root, 0);
            sb.AppendLine();
            return sb.ToString();
        }

        public static ReWinSnapshot DeserializeSnapshot(string json)
        {
            JavaScriptSerializer js = new JavaScriptSerializer();
            js.MaxJsonLength = 20 * 1024 * 1024;
            Dictionary<string, object> root = js.Deserialize<Dictionary<string, object>>(json);
            if (root == null) throw new InvalidDataException("Некорректный JSON-файл снимка.");

            ReWinSnapshot snap = new ReWinSnapshot();
            snap.SchemaVersion = Str(root, "schemaVersion", "2.0");
            snap.ProfileName = Str(root, "profileName", "Снимок Windows");
            snap.CapturedAt = Str(root, "capturedAt", "");
            snap.MachineName = Str(root, "machineName", "");
            snap.WindowsVersion = Str(root, "windowsVersion", "");

            ArrayList appsRaw = Arr(root, "apps");
            if (appsRaw != null)
            {
                for (int i = 0; i < appsRaw.Count; i++)
                {
                    Dictionary<string, object> d = appsRaw[i] as Dictionary<string, object>;
                    if (d == null) continue;
                    snap.Apps.Add(new AppEntry
                    {
                        Id = Str(d, "id", "app_" + i),
                        Name = Str(d, "name", Str(d, "wingetId", "Unnamed")),
                        Category = Str(d, "category", "Программы"),
                        Source = Str(d, "source", Str(d, "sourceType", "winget")),
                        WingetId = Str(d, "wingetId", ""),
                        DirectUrl = Str(d, "directUrl", ""),
                        GithubRepo = Str(d, "githubRepo", ""),
                        AssetPattern = Str(d, "assetPattern", ""),
                        SilentArgs = Str(d, "silentArgs", ""),
                        Sha256 = Str(d, "sha256", ""),
                        DetectName = Str(d, "detectName", ""),
                        DetectPath = Str(d, "detectPath", ""),
                        ZipDir = Str(d, "zipDir", ""),
                        ZipExe = Str(d, "zipExe", ""),
                        AddToPath = Bool(d, "addToPath", false),
                        CreateShortcut = Bool(d, "createShortcut", false),
                        Profiles = StrList(d, "profiles"),
                        IsSelected = true
                    });
                }
            }

            ArrayList setRaw = Arr(root, "settings");
            if (setRaw != null)
            {
                for (int i = 0; i < setRaw.Count; i++)
                {
                    Dictionary<string, object> d = setRaw[i] as Dictionary<string, object>;
                    if (d == null) continue;
                    snap.Settings.Add(new SettingEntry
                    {
                        Key = Str(d, "key", ""),
                        Name = Str(d, "name", ""),
                        Category = Str(d, "category", "Система"),
                        Value = Str(d, "value", ""),
                        ValueDisplay = Str(d, "valueDisplay", Str(d, "value", "")),
                        RequiresAdmin = Bool(d, "requiresAdmin", false),
                        NeedsExplorerRestart = Bool(d, "needsExplorerRestart", false),
                        IsSelected = true
                    });
                }
            }

            ArrayList debRaw = Arr(root, "debloat");
            if (debRaw != null)
            {
                for (int i = 0; i < debRaw.Count; i++)
                {
                    Dictionary<string, object> d = debRaw[i] as Dictionary<string, object>;
                    if (d == null) continue;
                    bool rem = Bool(d, "shouldRemove", true);
                    snap.Debloat.Add(new DebloatEntry
                    {
                        Id = Str(d, "id", "deb_" + i),
                        Name = Str(d, "name", Str(d, "packagePattern", "")),
                        PackagePattern = Str(d, "packagePattern", ""),
                        Category = Str(d, "category", "Встроенные"),
                        ShouldRemove = rem,
                        IsSelected = rem
                    });
                }
            }

            ArrayList dotRaw = Arr(root, "dotfiles");
            if (dotRaw != null)
            {
                for (int i = 0; i < dotRaw.Count; i++)
                {
                    Dictionary<string, object> d = dotRaw[i] as Dictionary<string, object>;
                    if (d == null) continue;
                    snap.Dotfiles.Add(new DotfileEntry
                    {
                        Id = Str(d, "id", "dot_" + i),
                        Name = Str(d, "name", Str(d, "targetPath", "")),
                        TargetPath = Str(d, "targetPath", ""),
                        Content = Str(d, "content", ""),
                        IsSelected = true
                    });
                }
            }

            ArrayList featRaw = Arr(root, "windowsFeatures");
            if (featRaw != null)
            {
                for (int i = 0; i < featRaw.Count; i++)
                {
                    Dictionary<string, object> d = featRaw[i] as Dictionary<string, object>;
                    if (d == null) continue;
                    bool en = Bool(d, "enabled", true);
                    snap.WindowsFeatures.Add(new FeatureEntry
                    {
                        Key = Str(d, "key", ""),
                        Name = Str(d, "name", Str(d, "key", "")),
                        Enabled = en,
                        RequiresAdmin = Bool(d, "requiresAdmin", true),
                        IsSelected = en
                    });
                }
            }

            snap.PostCommands = StrList(root, "postCommands");

            Dictionary<string, object> devRaw = Dict(root, "devEnv");
            if (devRaw != null)
            {
                snap.DevEnv.GitUserName = Str(devRaw, "gitUserName", "");
                snap.DevEnv.GitUserEmail = Str(devRaw, "gitUserEmail", "");
                snap.DevEnv.GitDefaultBranch = Str(devRaw, "gitDefaultBranch", "");
                snap.DevEnv.VsCodeExtensions = StrList(devRaw, "vsCodeExtensions");
                snap.DevEnv.UserPathEntries = StrList(devRaw, "userPathEntries");
                snap.DevEnv.ScoopBuckets = StrList(devRaw, "scoopBuckets");
                snap.DevEnv.ScoopPackages = StrList(devRaw, "scoopPackages");
                snap.DevEnv.NpmGlobalPackages = StrList(devRaw, "npmGlobalPackages");
                snap.DevEnv.PipPackages = StrList(devRaw, "pipPackages");
                snap.DevEnv.DotnetTools = StrList(devRaw, "dotnetTools");
                snap.DevEnv.UserFonts = StrList(devRaw, "userFonts");
            }

            return snap;
        }

        // UTF-8 pretty JSON writer preserving Cyrillic cleanly
        public static void WritePretty(StringBuilder sb, object val, int indent)
        {
            if (val == null) { sb.Append("null"); return; }
            if (val is bool) { sb.Append(((bool)val) ? "true" : "false"); return; }
            if (val is int || val is long || val is double || val is float || val is decimal)
            {
                sb.Append(Convert.ToString(val, CultureInfo.InvariantCulture));
                return;
            }
            string s = val as string;
            if (s != null) { WriteEscaped(sb, s); return; }

            IDictionary<string, object> dict = val as IDictionary<string, object>;
            if (dict != null)
            {
                if (dict.Count == 0) { sb.Append("{}"); return; }
                sb.AppendLine("{");
                int i = 0;
                foreach (KeyValuePair<string, object> kv in dict)
                {
                    Indent(sb, indent + 2);
                    WriteEscaped(sb, kv.Key);
                    sb.Append(": ");
                    WritePretty(sb, kv.Value, indent + 2);
                    if (i < dict.Count - 1) sb.Append(",");
                    sb.AppendLine();
                    i++;
                }
                Indent(sb, indent);
                sb.Append("}");
                return;
            }

            IEnumerable seq = val as IEnumerable;
            if (seq != null)
            {
                List<object> items = new List<object>();
                foreach (object o in seq) items.Add(o);
                if (items.Count == 0) { sb.Append("[]"); return; }

                bool compact = items.Count <= 5;
                for (int i = 0; i < items.Count && compact; i++)
                {
                    if (items[i] is IDictionary<string, object> || (items[i] is IEnumerable && !(items[i] is string)))
                        compact = false;
                    string strItem = items[i] as string;
                    if (strItem != null && strItem.Length > 48) compact = false;
                }

                if (compact)
                {
                    sb.Append("[");
                    for (int i = 0; i < items.Count; i++)
                    {
                        if (i > 0) sb.Append(", ");
                        WritePretty(sb, items[i], indent);
                    }
                    sb.Append("]");
                }
                else
                {
                    sb.AppendLine("[");
                    for (int i = 0; i < items.Count; i++)
                    {
                        Indent(sb, indent + 2);
                        WritePretty(sb, items[i], indent + 2);
                        if (i < items.Count - 1) sb.Append(",");
                        sb.AppendLine();
                    }
                    Indent(sb, indent);
                    sb.Append("]");
                }
            }
        }

        private static void WriteEscaped(StringBuilder sb, string s)
        {
            sb.Append('"');
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                switch (c)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\b': sb.Append("\\b"); break;
                    case '\f': sb.Append("\\f"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (c < 0x20) sb.AppendFormat("\\u{0:x4}", (int)c);
                        else sb.Append(c);
                        break;
                }
            }
            sb.Append('"');
        }

        private static void Indent(StringBuilder sb, int n)
        {
            for (int i = 0; i < n; i++) sb.Append(' ');
        }

        public static string Str(Dictionary<string, object> d, string key, string def)
        {
            object v;
            return (d.TryGetValue(key, out v) && v != null) ? v.ToString() : def;
        }

        public static bool Bool(Dictionary<string, object> d, string key, bool def)
        {
            object v;
            if (d.TryGetValue(key, out v) && v != null)
            {
                if (v is bool) return (bool)v;
                bool b;
                if (bool.TryParse(v.ToString(), out b)) return b;
            }
            return def;
        }

        public static Dictionary<string, object> Dict(Dictionary<string, object> d, string key)
        {
            object v;
            return d.TryGetValue(key, out v) ? v as Dictionary<string, object> : null;
        }

        public static ArrayList Arr(Dictionary<string, object> d, string key)
        {
            object v;
            return d.TryGetValue(key, out v) ? v as ArrayList : null;
        }

        public static List<string> StrList(Dictionary<string, object> d, string key)
        {
            List<string> res = new List<string>();
            ArrayList a = Arr(d, key);
            if (a != null)
            {
                for (int i = 0; i < a.Count; i++)
                    if (a[i] != null) res.Add(a[i].ToString());
            }
            return res;
        }
    }
}
