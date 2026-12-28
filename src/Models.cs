using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Windows;
using System.Windows.Media;

namespace ReWin
{
    public enum TaskState
    {
        Idle,
        Queued,
        Downloading,
        Installing,
        Done,
        DoneReboot,
        Skipped,
        Failed,
        Cancelled
    }

    public class ReWinSnapshot
    {
        public ReWinSnapshot()
        {
            SchemaVersion = "2.0";
            CapturedAt = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ");
            MachineName = Environment.MachineName;
            WindowsVersion = Environment.OSVersion.VersionString;
            Apps = new List<AppEntry>();
            Settings = new List<SettingEntry>();
            DevEnv = new DevEnvSnapshot();
        }

        public string SchemaVersion { get; set; }
        public string ProfileName { get; set; }
        public string CapturedAt { get; set; }
        public string MachineName { get; set; }
        public string WindowsVersion { get; set; }
        public List<AppEntry> Apps { get; set; }
        public List<SettingEntry> Settings { get; set; }
        public DevEnvSnapshot DevEnv { get; set; }
    }

    public class AppEntry : INotifyPropertyChanged
    {
        private bool _isSelected;
        private bool _isInstalled;
        private bool _isVisible;
        private TaskState _state;
        private string _statusText;
        private double _progress;
        private string _progressDetail;
        private string _version;

        public AppEntry()
        {
            Source = "winget";
            Profiles = new List<string>();
            _isSelected = true;
            _isVisible = true;
            _state = TaskState.Idle;
            _statusText = "";
            _progressDetail = "";
            _version = "";
        }

        // Serialized fields
        public string Id { get; set; }
        public string Name { get; set; }
        public string Category { get; set; }
        public string Source { get; set; } // winget | direct | github | zip
        public string WingetId { get; set; }
        public string DirectUrl { get; set; }
        public string GithubRepo { get; set; }
        public string AssetPattern { get; set; }
        public string SilentArgs { get; set; }
        public string Sha256 { get; set; }
        public string DetectName { get; set; }
        public string DetectPath { get; set; }
        public string ZipDir { get; set; }
        public string ZipExe { get; set; }
        public bool AddToPath { get; set; }
        public bool CreateShortcut { get; set; }
        public List<string> Profiles { get; set; }

        // Runtime UI state
        public bool IsSelected
        {
            get { return _isSelected; }
            set { if (_isSelected != value) { _isSelected = value; Notify("IsSelected"); } }
        }

        public bool IsInstalled
        {
            get { return _isInstalled; }
            set
            {
                if (_isInstalled != value)
                {
                    _isInstalled = value;
                    Notify("IsInstalled");
                    Notify("InstalledVisibility");
                }
            }
        }

        public bool IsVisible
        {
            get { return _isVisible; }
            set { if (_isVisible != value) { _isVisible = value; Notify("IsVisible"); } }
        }

        public TaskState State
        {
            get { return _state; }
            set
            {
                if (_state != value)
                {
                    _state = value;
                    Notify("State");
                    Notify("StatusBrush");
                    Notify("ProgressVisibility");
                }
            }
        }

        public string StatusText
        {
            get { return _statusText; }
            set { if (_statusText != value) { _statusText = value; Notify("StatusText"); } }
        }

        public double Progress
        {
            get { return _progress; }
            set { if (Math.Abs(_progress - value) > 0.05) { _progress = value; Notify("Progress"); } }
        }

        public string ProgressDetail
        {
            get { return _progressDetail; }
            set { if (_progressDetail != value) { _progressDetail = value; Notify("ProgressDetail"); } }
        }

        public string Version
        {
            get { return _version; }
            set { if (_version != value) { _version = value; Notify("Version"); } }
        }

        public string SourceLabel
        {
            get
            {
                string s = (Source ?? "winget").ToLowerInvariant();
                if (s == "winget") return (!string.IsNullOrWhiteSpace(DirectUrl) || !string.IsNullOrWhiteSpace(GithubRepo)) ? "Winget+" : "Winget";
                if (s == "github") return "GitHub";
                if (s == "direct") return "URL";
                if (s == "zip") return "ZIP";
                return s.ToUpperInvariant();
            }
        }

        public string Subtitle
        {
            get
            {
                if (!string.IsNullOrWhiteSpace(WingetId)) return WingetId;
                if (!string.IsNullOrWhiteSpace(GithubRepo)) return "github.com/" + GithubRepo;
                if (!string.IsNullOrWhiteSpace(DirectUrl)) return DirectUrl;
                return Category ?? "";
            }
        }

        public Visibility InstalledVisibility
        {
            get { return _isInstalled ? Visibility.Visible : Visibility.Collapsed; }
        }

        public Visibility ProgressVisibility
        {
            get
            {
                return (_state == TaskState.Downloading || _state == TaskState.Installing)
                    ? Visibility.Visible
                    : Visibility.Collapsed;
            }
        }

        public Brush StatusBrush
        {
            get
            {
                switch (_state)
                {
                    case TaskState.Done: return new SolidColorBrush(Color.FromRgb(52, 211, 153));
                    case TaskState.DoneReboot: return new SolidColorBrush(Color.FromRgb(251, 191, 36));
                    case TaskState.Failed: return new SolidColorBrush(Color.FromRgb(248, 113, 113));
                    case TaskState.Downloading:
                    case TaskState.Installing: return new SolidColorBrush(Color.FromRgb(96, 165, 250));
                    default: return new SolidColorBrush(Color.FromRgb(148, 163, 184));
                }
            }
        }

        public event PropertyChangedEventHandler PropertyChanged;
        public void Notify(string prop)
        {
            PropertyChangedEventHandler h = PropertyChanged;
            if (h != null) h(this, new PropertyChangedEventArgs(prop));
        }
    }

    public class SettingEntry : INotifyPropertyChanged
    {
        private bool _isSelected;
        private string _currentDisplay;
        private bool _matchesCurrent;
        private string _applyStatus;

        public SettingEntry()
        {
            _isSelected = true;
            _currentDisplay = "";
            _applyStatus = "";
        }

        // Serialized
        public string Key { get; set; }
        public string Name { get; set; }
        public string Category { get; set; }
        public string Value { get; set; }
        public string ValueDisplay { get; set; }
        public bool RequiresAdmin { get; set; }
        public bool NeedsExplorerRestart { get; set; }

        // Runtime diff UI
        public bool IsSelected
        {
            get { return _isSelected; }
            set { if (_isSelected != value) { _isSelected = value; Notify("IsSelected"); } }
        }

        public string CurrentDisplay
        {
            get { return _currentDisplay; }
            set { if (_currentDisplay != value) { _currentDisplay = value; Notify("CurrentDisplay"); Notify("DiffText"); } }
        }

        public bool MatchesCurrent
        {
            get { return _matchesCurrent; }
            set
            {
                if (_matchesCurrent != value)
                {
                    _matchesCurrent = value;
                    Notify("MatchesCurrent");
                    Notify("DiffText");
                    Notify("MatchBadge");
                    Notify("MatchBrush");
                }
            }
        }

        public string ApplyStatus
        {
            get { return _applyStatus; }
            set { if (_applyStatus != value) { _applyStatus = value; Notify("ApplyStatus"); } }
        }

        public string DiffText
        {
            get
            {
                if (string.IsNullOrEmpty(_currentDisplay)) return ValueDisplay ?? Value ?? "";
                if (_matchesCurrent) return ValueDisplay ?? Value ?? "";
                return string.Format("{0}  →  {1}", _currentDisplay, ValueDisplay ?? Value ?? "");
            }
        }

        public string MatchBadge
        {
            get
            {
                if (!string.IsNullOrEmpty(_applyStatus)) return _applyStatus;
                if (string.IsNullOrEmpty(_currentDisplay)) return ValueDisplay ?? Value ?? "";
                return _matchesCurrent ? "Совпадает" : "Изменится";
            }
        }

        public Brush MatchBrush
        {
            get
            {
                if (_applyStatus == "Применено") return new SolidColorBrush(Color.FromRgb(52, 211, 153));
                if (!string.IsNullOrEmpty(_applyStatus) && _applyStatus.StartsWith("Ошибка")) return new SolidColorBrush(Color.FromRgb(248, 113, 113));
                if (_matchesCurrent) return new SolidColorBrush(Color.FromRgb(52, 211, 153));
                return new SolidColorBrush(Color.FromRgb(96, 165, 250));
            }
        }

        public event PropertyChangedEventHandler PropertyChanged;
        public void Notify(string prop)
        {
            PropertyChangedEventHandler h = PropertyChanged;
            if (h != null) h(this, new PropertyChangedEventArgs(prop));
        }
    }

    public class DevEnvSnapshot
    {
        public DevEnvSnapshot()
        {
            VsCodeExtensions = new List<string>();
            UserPathEntries = new List<string>();
            RestoreGit = true;
            RestoreVsCodeExtensions = true;
            RestoreUserPath = true;
        }

        public string GitUserName { get; set; }
        public string GitUserEmail { get; set; }
        public string GitDefaultBranch { get; set; }
        public List<string> VsCodeExtensions { get; set; }
        public List<string> UserPathEntries { get; set; }

        // Runtime selection flags
        public bool RestoreGit { get; set; }
        public bool RestoreVsCodeExtensions { get; set; }
        public bool RestoreUserPath { get; set; }

        public bool HasAnyData
        {
            get
            {
                return !string.IsNullOrWhiteSpace(GitUserName) ||
                       !string.IsNullOrWhiteSpace(GitUserEmail) ||
                       (VsCodeExtensions != null && VsCodeExtensions.Count > 0) ||
                       (UserPathEntries != null && UserPathEntries.Count > 0);
            }
        }
    }

    public enum LogLevel { Info, Ok, Warn, Error }

    public class LogLine
    {
        public DateTime Time { get; set; }
        public LogLevel Level { get; set; }
        public string Text { get; set; }
        public string Formatted
        {
            get
            {
                string t = Level == LogLevel.Ok ? "OK" : Level == LogLevel.Warn ? "WARN" : Level == LogLevel.Error ? "ERR" : "INFO";
                return string.Format("[{0:HH:mm:ss}] [{1,-4}] {2}", Time, t, Text);
            }
        }
    }

    public class ApplySummary
    {
        public int AppsInstalled { get; set; }
        public int AppsSkipped { get; set; }
        public int AppsFailed { get; set; }
        public int RebootNeeded { get; set; }
        public int SettingsApplied { get; set; }
        public int SettingsSkipped { get; set; }
        public int SettingsFailed { get; set; }
        public int DevItemsRestored { get; set; }
        public bool Cancelled { get; set; }
        public string BackupPath { get; set; }
    }
}
