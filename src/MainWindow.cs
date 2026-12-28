using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace ReWin
{
    public class MainWindow : Window
    {
        private readonly Logger _logger;
        private readonly ApplyEngine _engine;
        private readonly List<AppEntry> _presets;

        private bool _isAdmin;
        private bool _wingetAvailable;
        private string _wingetVersion;
        private bool _isBusy;
        private CancellationTokenSource _cts;

        // Capture mode data
        private ReWinSnapshot _capturedSnapshot;
        private readonly ObservableCollection<AppEntry> _captureApps = new ObservableCollection<AppEntry>();
        private readonly ObservableCollection<SettingEntry> _captureSettings = new ObservableCollection<SettingEntry>();
        private readonly ObservableCollection<DebloatEntry> _captureDebloat = new ObservableCollection<DebloatEntry>();
        private readonly ObservableCollection<DotfileEntry> _captureDotfiles = new ObservableCollection<DotfileEntry>();
        private readonly ObservableCollection<FeatureEntry> _captureFeatures = new ObservableCollection<FeatureEntry>();

        // Apply mode data
        private ReWinSnapshot _loadedSnapshot;
        private string _loadedSnapshotPath;
        private ResumeCheckpoint _activeResumeCheckpoint;
        private readonly ObservableCollection<AppEntry> _applyApps = new ObservableCollection<AppEntry>();
        private readonly ObservableCollection<SettingEntry> _applySettings = new ObservableCollection<SettingEntry>();
        private readonly ObservableCollection<DebloatEntry> _applyDebloat = new ObservableCollection<DebloatEntry>();
        private readonly ObservableCollection<DotfileEntry> _applyDotfiles = new ObservableCollection<DotfileEntry>();
        private readonly ObservableCollection<FeatureEntry> _applyFeatures = new ObservableCollection<FeatureEntry>();

        // Top chrome
        private Button _tabCaptureBtn;
        private Button _tabApplyBtn;
        private Border _adminPill;
        private TextBlock _adminPillText;
        private Border _wingetPill;
        private TextBlock _wingetPillText;
        private Button _logToggleBtn;

        // Capture view controls
        private Grid _captureRoot;
        private Border _captureHero;
        private Grid _captureResults;
        private Button _scanBtn;
        private TextBlock _scanHintText;
        private TextBox _captureSearchBox;
        private TextBox _customNameBox;
        private TextBox _customUrlBox;
        private TextBlock _captureAppsCount;
        private Button _capSubSettingsBtn;
        private Button _capSubDebloatBtn;
        private Button _capSubDotfilesBtn;
        private Button _capSubEnvBtn;
        private UIElement _capSubSettingsPane;
        private UIElement _capSubDebloatPane;
        private UIElement _capSubDotfilesPane;
        private UIElement _capSubEnvPane;
        private TextBlock _captureDevText;
        private TextBox _capturePostCmdBox;
        private TextBlock _captureFooterSummary;
        private Button _saveSnapshotBtn;

        // Apply view controls
        private Grid _applyRoot;
        private Border _applyDropzone;
        private TextBox _remoteUrlBox;
        private Button _remoteLoadBtn;
        private Button _dropzoneRollbackBtn;
        private Grid _applyWorkspace;
        private TextBlock _applyMetaTitle;
        private TextBlock _applyMetaSub;
        private TextBlock _applyAppsHeader;
        private Button _appSubSettingsBtn;
        private Button _appSubDebloatBtn;
        private Button _appSubDotfilesBtn;
        private Button _appSubEnvBtn;
        private UIElement _appSubSettingsPane;
        private UIElement _appSubDebloatPane;
        private UIElement _appSubDotfilesPane;
        private UIElement _appSubEnvPane;
        private CheckBox _chkSkipInstalled;
        private CheckBox _chkRestorePoint;
        private CheckBox _chkRestoreGit;
        private CheckBox _chkRestoreVscode;
        private CheckBox _chkRestorePath;
        private CheckBox _chkRestoreScoop;
        private CheckBox _chkRestoreNpm;
        private CheckBox _chkRestorePip;
        private CheckBox _chkRestoreDotnet;
        private CheckBox _chkRunPostCommands;
        private TextBlock _applyPostCommandsPreview;
        private Border _applyDevCard;
        private TextBlock _applyFooterStatus;
        private ProgressBar _applyProgressBar;
        private Button _applyRunBtn;
        private Button _applyCancelBtn;

        // Collapsible log drawer
        private Border _logDrawer;
        private RichTextBox _logBox;

        private readonly string _startupMode;
        private readonly string _startupFile;
        private readonly bool _startupAuto;
        private readonly bool _startupResume;
        private readonly bool _startupRestorePoint;
        private readonly bool _startupRunPostCommands;

        public MainWindow(string startupMode, string startupFile, bool startupAuto)
            : this(startupMode, startupFile, startupAuto, false, false, false)
        {
        }

        public MainWindow(string startupMode, string startupFile, bool startupAuto, bool startupResume, bool startupRestorePoint, bool startupRunPostCommands)
        {
            _startupMode = startupMode;
            _startupFile = startupFile;
            _startupAuto = startupAuto;
            _startupResume = startupResume;
            _startupRestorePoint = startupRestorePoint;
            _startupRunPostCommands = startupRunPostCommands;

            Resources.MergedDictionaries.Add(ThemeResources.Load());

            _logger = new Logger(null);
            _engine = new ApplyEngine(_logger, delegate(Action a)
            {
                if (Dispatcher.CheckAccess()) a();
                else Dispatcher.BeginInvoke(a);
            });
            _presets = JsonCodec.LoadEmbeddedPresets();
            _isAdmin = SystemInspector.IsAdministrator();

            Title = "ReWin";
            Width = 1080;
            Height = 720;
            MinWidth = 900;
            MinHeight = 600;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Background = (Brush)FindResource("BgCanvas");
            Foreground = (Brush)FindResource("TextPrimary");
            FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI");
            AllowDrop = true;
            DragOver += OnWindowDragOver;
            Drop += OnWindowDrop;

            SourceInitialized += delegate { DwmHelper.ApplyModernDarkChrome(this); };

            BuildLayout();
            _logger.SetSink(AppendLog);
            Loaded += OnLoaded;
        }

        private async void OnLoaded(object sender, RoutedEventArgs e)
        {
            await Task.Run(delegate
            {
                _wingetVersion = SystemInspector.GetWingetVersion();
                _wingetAvailable = !string.IsNullOrWhiteSpace(_wingetVersion);
            });
            UpdateTopPills();
            UpdateBackupButtonState();

            if (_chkRestorePoint != null)
                _chkRestorePoint.IsChecked = _startupRestorePoint || _isAdmin;

            // Check for unfinished Reboot Resilience checkpoint
            ResumeCheckpoint cp = ResumeManager.LoadCheckpoint();
            if (cp != null && !string.IsNullOrWhiteSpace(cp.SnapshotPath) && File.Exists(cp.SnapshotPath))
            {
                bool shouldResume = _startupResume;
                if (!shouldResume && string.IsNullOrWhiteSpace(_startupFile))
                {
                    MessageBoxResult r = MessageBox.Show(
                        "Обнаружена незавершённая установка после перезагрузки (" + Path.GetFileName(cp.SnapshotPath) + ").\n\nПродолжить с места остановки?",
                        "ReWin — Продолжение", MessageBoxButton.YesNo, MessageBoxImage.Question);
                    if (r == MessageBoxResult.Yes) shouldResume = true;
                    else ResumeManager.ClearCheckpoint();
                }

                if (shouldResume)
                {
                    _activeResumeCheckpoint = cp;
                    SwitchMode("apply");
                    await LoadSnapshotIntoApplyAsync(cp.SnapshotPath);
                    await RunApplyFlowAsync();
                    return;
                }
            }

            // Auto-load remote URL/Gist or local snapshot if passed via CLI or sitting next to ReWin.exe
            string candidate = _startupFile;
            if (string.IsNullOrWhiteSpace(candidate))
            {
                string[] adjacent = Directory.GetFiles(AppDomain.CurrentDomain.BaseDirectory, "*.rewin.json");
                if (adjacent.Length > 0) candidate = adjacent[0];
            }

            if (!string.IsNullOrWhiteSpace(candidate) && JsonCodec.IsRemoteSnapshotRef(candidate))
            {
                SwitchMode("apply");
                await LoadRemoteSnapshotIntoApplyAsync(candidate);
                if (_startupAuto) await RunApplyFlowAsync();
            }
            else if (!string.IsNullOrWhiteSpace(candidate) && File.Exists(candidate))
            {
                SwitchMode("apply");
                await LoadSnapshotIntoApplyAsync(candidate);
                if (_startupAuto) await RunApplyFlowAsync();
            }
            else if (string.Equals(_startupMode, "apply", StringComparison.OrdinalIgnoreCase))
            {
                SwitchMode("apply");
            }
            else
            {
                SwitchMode("capture");
            }
        }

        private void BuildLayout()
        {
            Grid root = new Grid { Background = (Brush)FindResource("BgCanvas") };
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(60) });
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            Border topBar = BuildTopBar();
            Grid.SetRow(topBar, 0);
            root.Children.Add(topBar);

            Grid host = new Grid { Margin = new Thickness(24, 14, 24, 18) };
            Grid.SetRow(host, 1);

            _captureRoot = BuildCaptureView();
            _applyRoot = BuildApplyView();
            host.Children.Add(_captureRoot);
            host.Children.Add(_applyRoot);
            root.Children.Add(host);

            _logDrawer = BuildLogDrawer();
            Grid.SetRow(_logDrawer, 2);
            root.Children.Add(_logDrawer);

            Content = root;
        }

        private Border BuildTopBar()
        {
            Border bar = new Border
            {
                Background = (Brush)FindResource("BgCanvas"),
                BorderBrush = (Brush)FindResource("BorderLine"),
                BorderThickness = new Thickness(0, 0, 0, 1),
                Padding = new Thickness(24, 0, 24, 0)
            };

            Grid g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            StackPanel brand = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            Border mark = new Border
            {
                Width = 28,
                Height = 28,
                CornerRadius = new CornerRadius(7),
                Background = (Brush)FindResource("Accent"),
                Margin = new Thickness(0, 0, 10, 0),
                Child = new TextBlock
                {
                    Text = "R",
                    FontSize = 15,
                    FontWeight = FontWeights.Bold,
                    Foreground = Brushes.White,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                }
            };
            brand.Children.Add(mark);
            brand.Children.Add(new TextBlock
            {
                Text = "ReWin",
                FontSize = 16,
                FontWeight = FontWeights.SemiBold,
                Foreground = (Brush)FindResource("TextPrimary"),
                VerticalAlignment = VerticalAlignment.Center
            });

            Border segWrap = new Border
            {
                Background = (Brush)FindResource("BgSurface"),
                BorderBrush = (Brush)FindResource("BorderLine"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(9),
                Padding = new Thickness(3),
                VerticalAlignment = VerticalAlignment.Center
            };
            StackPanel segRow = new StackPanel { Orientation = Orientation.Horizontal };
            _tabCaptureBtn = new Button { Content = "Снимок системы", Style = (Style)FindResource("SegmentBtn") };
            _tabCaptureBtn.Click += delegate { SwitchMode("capture"); };
            _tabApplyBtn = new Button { Content = "Применить снимок", Style = (Style)FindResource("SegmentBtn") };
            _tabApplyBtn.Click += delegate { SwitchMode("apply"); };
            segRow.Children.Add(_tabCaptureBtn);
            segRow.Children.Add(_tabApplyBtn);
            segWrap.Child = segRow;

            StackPanel right = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };

            _adminPillText = new TextBlock { FontSize = 11.5, FontWeight = FontWeights.Medium };
            _adminPill = new Border
            {
                CornerRadius = new CornerRadius(11),
                Padding = new Thickness(10, 4, 10, 4),
                Margin = new Thickness(0, 0, 8, 0),
                Child = _adminPillText
            };
            _adminPill.MouseLeftButtonUp += delegate { if (!_isAdmin) ElevateCurrent(); };

            _wingetPillText = new TextBlock { FontSize = 11.5, Text = "Winget...", Foreground = (Brush)FindResource("TextMuted") };
            _wingetPill = new Border
            {
                CornerRadius = new CornerRadius(11),
                Padding = new Thickness(10, 4, 10, 4),
                Margin = new Thickness(0, 0, 8, 0),
                Background = (Brush)FindResource("BgSurface"),
                Child = _wingetPillText
            };

            _logToggleBtn = new Button { Content = "Лог", Style = (Style)FindResource("SubtleBtn"), Padding = new Thickness(10, 4, 10, 4), FontSize = 11.5 };
            _logToggleBtn.Click += delegate
            {
                _logDrawer.Visibility = _logDrawer.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
            };

            right.Children.Add(_adminPill);
            right.Children.Add(_wingetPill);
            right.Children.Add(_logToggleBtn);

            Grid.SetColumn(brand, 0);
            Grid.SetColumn(segWrap, 1);
            Grid.SetColumn(right, 2);
            g.Children.Add(brand);
            g.Children.Add(segWrap);
            g.Children.Add(right);

            bar.Child = g;
            return bar;
        }

        // ========================= MODE 1: CAPTURE THIS WINDOWS =========================
        private Grid BuildCaptureView()
        {
            Grid g = new Grid();

            // Hero State
            _captureHero = new Border
            {
                Background = (Brush)FindResource("BgSurface"),
                BorderBrush = (Brush)FindResource("BorderLine"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(16),
                Padding = new Thickness(44, 48, 44, 48),
                MaxWidth = 650,
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Center
            };

            StackPanel heroSp = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
            Border badge = new Border
            {
                Background = (Brush)FindResource("AccentSoft"),
                CornerRadius = new CornerRadius(14),
                Padding = new Thickness(12, 4, 12, 4),
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 0, 0, 16),
                Child = new TextBlock { Text = "SNAPSHOT & RESTORE", FontSize = 10.5, FontWeight = FontWeights.SemiBold, Foreground = (Brush)FindResource("Accent") }
            };
            heroSp.Children.Add(badge);

            heroSp.Children.Add(new TextBlock
            {
                Text = "Скопируй свою Windows в один файл",
                FontSize = 24,
                FontWeight = FontWeights.SemiBold,
                Foreground = (Brush)FindResource("TextPrimary"),
                TextAlignment = TextAlignment.Center,
                Margin = new Thickness(0, 0, 0, 10)
            });

            heroSp.Children.Add(new TextBlock
            {
                Text = "ReWin просканирует программы, 24 настройки Windows (Проводник, тема, мышь, Copilot/Recall), удалённый bloatware, конфиги (Terminal, VS Code, PowerShell, Git), компоненты WSL/Sandbox и среду разработки (Scoop, npm, pip, dotnet) — и сохранит всё в один .rewin.json.",
                FontSize = 13.5,
                Foreground = (Brush)FindResource("TextSecondary"),
                TextAlignment = TextAlignment.Center,
                TextWrapping = TextWrapping.Wrap,
                LineHeight = 21,
                Margin = new Thickness(0, 0, 0, 26)
            });

            _scanBtn = new Button
            {
                Content = "Сканировать эту Windows",
                Style = (Style)FindResource("PrimaryBtn"),
                Padding = new Thickness(28, 12, 28, 12),
                FontSize = 14,
                HorizontalAlignment = HorizontalAlignment.Center
            };
            _scanBtn.Click += async delegate { await RunCaptureScanAsync(); };
            heroSp.Children.Add(_scanBtn);

            _scanHintText = new TextBlock
            {
                Text = "Занимает 3–8 секунд · ничего не изменяет в системе",
                FontSize = 11.5,
                Foreground = (Brush)FindResource("TextMuted"),
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 14, 0, 0)
            };
            heroSp.Children.Add(_scanHintText);

            _captureHero.Child = heroSp;
            g.Children.Add(_captureHero);

            // Results State
            _captureResults = new Grid { Visibility = Visibility.Collapsed };
            _captureResults.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            _captureResults.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            Grid cols = new Grid();
            cols.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.1, GridUnitType.Star) });
            cols.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(16) });
            cols.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.05, GridUnitType.Star) });

            // Left Card: Captured Apps + Inline Add
            Border appsCard = MakeSectionCard();
            Grid appsGrid = new Grid();
            appsGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            appsGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            appsGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            appsGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            Grid appsHead = new Grid { Margin = new Thickness(0, 0, 0, 10) };
            appsHead.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            appsHead.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            _captureAppsCount = new TextBlock { Text = "Программы", FontSize = 14, FontWeight = FontWeights.SemiBold };
            StackPanel selBtns = new StackPanel { Orientation = Orientation.Horizontal };
            Button bAll = new Button { Content = "Все", Style = (Style)FindResource("SubtleBtn"), Padding = new Thickness(8, 3, 8, 3), FontSize = 11, Margin = new Thickness(0, 0, 4, 0) };
            bAll.Click += delegate { foreach (AppEntry a in _captureApps) a.IsSelected = true; UpdateCaptureFooter(); };
            Button bNone = new Button { Content = "Ничего", Style = (Style)FindResource("SubtleBtn"), Padding = new Thickness(8, 3, 8, 3), FontSize = 11 };
            bNone.Click += delegate { foreach (AppEntry a in _captureApps) a.IsSelected = false; UpdateCaptureFooter(); };
            selBtns.Children.Add(bAll);
            selBtns.Children.Add(bNone);
            Grid.SetColumn(_captureAppsCount, 0);
            Grid.SetColumn(selBtns, 1);
            appsHead.Children.Add(_captureAppsCount);
            appsHead.Children.Add(selBtns);
            Grid.SetRow(appsHead, 0);
            appsGrid.Children.Add(appsHead);

            _captureSearchBox = new TextBox { Style = (Style)FindResource("CleanInput"), Margin = new Thickness(0, 0, 0, 10), ToolTip = "Поиск по найденным программам" };
            _captureSearchBox.TextChanged += delegate
            {
                string q = (_captureSearchBox.Text ?? "").Trim().ToLowerInvariant();
                for (int i = 0; i < _captureApps.Count; i++)
                    _captureApps[i].IsVisible = string.IsNullOrEmpty(q) || _captureApps[i].Name.ToLowerInvariant().Contains(q) || _captureApps[i].Subtitle.ToLowerInvariant().Contains(q);
            };
            Grid.SetRow(_captureSearchBox, 1);
            appsGrid.Children.Add(_captureSearchBox);

            ScrollViewer capAppsScroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            capAppsScroll.Content = new ItemsControl { ItemsSource = _captureApps, ItemTemplate = CreateCompactAppTemplate() };
            Grid.SetRow(capAppsScroll, 2);
            appsGrid.Children.Add(capAppsScroll);

            // Inline "+ Add custom URL / GitHub"
            Border addBar = new Border
            {
                Background = (Brush)FindResource("BgCanvas"),
                BorderBrush = (Brush)FindResource("BorderLine"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(9),
                Padding = new Thickness(8),
                Margin = new Thickness(0, 10, 0, 0)
            };
            Grid addG = new Grid();
            addG.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(110) });
            addG.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(6) });
            addG.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            addG.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(6) });
            addG.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            _customNameBox = new TextBox { Style = (Style)FindResource("CleanInput"), Padding = new Thickness(8, 5, 8, 5), FontSize = 11.5, ToolTip = "Название программы" };
            _customUrlBox = new TextBox { Style = (Style)FindResource("CleanInput"), Padding = new Thickness(8, 5, 8, 5), FontSize = 11.5, ToolTip = "Прямая ссылка (.exe/.msi/.zip) или GitHub owner/repo" };
            Button addBtn = new Button { Content = "+ URL / GitHub", Style = (Style)FindResource("SubtleBtn"), Padding = new Thickness(10, 5, 10, 5), FontSize = 11.5 };
            addBtn.Click += OnAddCustomAppClick;

            Grid.SetColumn(_customNameBox, 0);
            Grid.SetColumn(_customUrlBox, 2);
            Grid.SetColumn(addBtn, 4);
            addG.Children.Add(_customNameBox);
            addG.Children.Add(_customUrlBox);
            addG.Children.Add(addBtn);
            addBar.Child = addG;
            Grid.SetRow(addBar, 3);
            appsGrid.Children.Add(addBar);

            appsCard.Child = appsGrid;
            Grid.SetColumn(appsCard, 0);
            cols.Children.Add(appsCard);

            // Right Card: 4-tabbed Settings / Debloat / Dotfiles / Features+DevEnv
            Border rightCard = MakeSectionCard();
            Grid rightGrid = new Grid();
            rightGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            rightGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            Border subBar = MakeSubTabBar(
                out _capSubSettingsBtn, "Настройки",
                out _capSubDebloatBtn, "Деблоат",
                out _capSubDotfilesBtn, "Конфиги",
                out _capSubEnvBtn, "Среда",
                SwitchCaptureSubTab);
            Grid.SetRow(subBar, 0);
            rightGrid.Children.Add(subBar);

            Grid subHost = new Grid();
            ScrollViewer s1 = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            s1.Content = new ItemsControl { ItemsSource = _captureSettings, ItemTemplate = CreateSettingTemplate() };
            _capSubSettingsPane = s1;

            ScrollViewer s2 = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Visibility = Visibility.Collapsed };
            s2.Content = new ItemsControl { ItemsSource = _captureDebloat, ItemTemplate = CreateDebloatTemplate() };
            _capSubDebloatPane = s2;

            ScrollViewer s3 = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Visibility = Visibility.Collapsed };
            s3.Content = new ItemsControl { ItemsSource = _captureDotfiles, ItemTemplate = CreateDotfileTemplate() };
            _capSubDotfilesPane = s3;

            ScrollViewer s4 = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Visibility = Visibility.Collapsed };
            StackPanel envSp = new StackPanel();
            envSp.Children.Add(new TextBlock { Text = "Компоненты Windows (WSL2 / Sandbox / DevMode)", FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = (Brush)FindResource("TextSecondary"), Margin = new Thickness(0, 0, 0, 6) });
            envSp.Children.Add(new ItemsControl { ItemsSource = _captureFeatures, ItemTemplate = CreateFeatureTemplate() });

            Border devInfoBox = new Border
            {
                Background = (Brush)FindResource("BgCanvas"),
                BorderBrush = (Brush)FindResource("BorderLine"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(9),
                Padding = new Thickness(12, 9, 12, 9),
                Margin = new Thickness(0, 8, 4, 8)
            };
            _captureDevText = new TextBlock { FontSize = 11.5, Foreground = (Brush)FindResource("TextSecondary"), TextWrapping = TextWrapping.Wrap, LineHeight = 18 };
            devInfoBox.Child = _captureDevText;
            envSp.Children.Add(devInfoBox);

            envSp.Children.Add(new TextBlock { Text = "Post-команды PowerShell (по одной на строку, опционально)", FontSize = 11.5, Foreground = (Brush)FindResource("TextMuted"), Margin = new Thickness(0, 4, 0, 4) });
            _capturePostCmdBox = new TextBox
            {
                Style = (Style)FindResource("CleanInput"),
                AcceptsReturn = true,
                Height = 64,
                FontFamily = new FontFamily("Consolas"),
                FontSize = 11.5,
                Margin = new Thickness(0, 0, 4, 0),
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                ToolTip = "Необязательные команды PowerShell, которые выполнятся после применения снимка (с подтверждением)"
            };
            envSp.Children.Add(_capturePostCmdBox);
            s4.Content = envSp;
            _capSubEnvPane = s4;

            subHost.Children.Add(_capSubSettingsPane);
            subHost.Children.Add(_capSubDebloatPane);
            subHost.Children.Add(_capSubDotfilesPane);
            subHost.Children.Add(_capSubEnvPane);
            Grid.SetRow(subHost, 1);
            rightGrid.Children.Add(subHost);

            rightCard.Child = rightGrid;
            Grid.SetColumn(rightCard, 2);
            cols.Children.Add(rightCard);

            Grid.SetRow(cols, 0);
            _captureResults.Children.Add(cols);

            // Capture Footer Bar
            Grid foot = new Grid { Margin = new Thickness(0, 14, 0, 0) };
            foot.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            foot.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            _captureFooterSummary = new TextBlock { FontSize = 12.5, Foreground = (Brush)FindResource("TextSecondary"), VerticalAlignment = VerticalAlignment.Center };
            StackPanel footBtns = new StackPanel { Orientation = Orientation.Horizontal };
            Button rescanBtn = new Button { Content = "Пересканировать", Style = (Style)FindResource("SubtleBtn"), Margin = new Thickness(0, 0, 6, 0) };
            rescanBtn.Click += async delegate { await RunCaptureScanAsync(); };
            Button capCacheBtn = new Button { Content = "Офлайн-кэш", Style = (Style)FindResource("SubtleBtn"), Margin = new Thickness(0, 0, 6, 0), ToolTip = "Скачать все Direct/GitHub/ZIP установщики в папку cache для установки без интернета" };
            capCacheBtn.Click += async delegate { await RunPrepareCacheAsync(_captureApps.Where(a => a.IsSelected).ToList(), null); };
            Button capUnattendBtn = new Button { Content = "autounattend.xml", Style = (Style)FindResource("SubtleBtn"), Margin = new Thickness(0, 0, 6, 0), ToolTip = "Сгенерировать autounattend.xml для автозапуска ReWin после чистой установки Windows" };
            capUnattendBtn.Click += delegate { ExportAutounattendFile(Environment.MachineName.ToLowerInvariant() + ".rewin.json"); };
            _saveSnapshotBtn = new Button { Content = "Сохранить снимок", Style = (Style)FindResource("PrimaryBtn") };
            _saveSnapshotBtn.Click += OnSaveSnapshotClick;

            footBtns.Children.Add(rescanBtn);
            footBtns.Children.Add(capCacheBtn);
            footBtns.Children.Add(capUnattendBtn);
            footBtns.Children.Add(_saveSnapshotBtn);

            Grid.SetColumn(_captureFooterSummary, 0);
            Grid.SetColumn(footBtns, 1);
            foot.Children.Add(_captureFooterSummary);
            foot.Children.Add(footBtns);
            Grid.SetRow(foot, 1);
            _captureResults.Children.Add(foot);

            g.Children.Add(_captureResults);
            SwitchCaptureSubTab(0);
            return g;
        }

        // ========================= MODE 2: APPLY SNAPSHOT =========================
        private Grid BuildApplyView()
        {
            Grid g = new Grid();

            // Dropzone / Starter state
            _applyDropzone = new Border
            {
                Background = (Brush)FindResource("BgSurface"),
                BorderBrush = (Brush)FindResource("BorderStrong"),
                BorderThickness = new Thickness(1.5),
                CornerRadius = new CornerRadius(16),
                Padding = new Thickness(38, 38, 38, 34),
                MaxWidth = 700,
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Center
            };

            StackPanel dzSp = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
            dzSp.Children.Add(new TextBlock
            {
                Text = "Перетащи .rewin.json сюда",
                FontSize = 22,
                FontWeight = FontWeights.SemiBold,
                Foreground = (Brush)FindResource("TextPrimary"),
                TextAlignment = TextAlignment.Center,
                Margin = new Thickness(0, 0, 0, 8)
            });
            dzSp.Children.Add(new TextBlock
            {
                Text = "ReWin сравнит снимок с этой Windows (программы, настройки, деблоат, конфиги, WSL/Sandbox) и восстановит всё в 1 клик.",
                FontSize = 13,
                Foreground = (Brush)FindResource("TextSecondary"),
                TextAlignment = TextAlignment.Center,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 20)
            });

            StackPanel primaryRow = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
            Button pickBtn = new Button
            {
                Content = "Выбрать файл снимка...",
                Style = (Style)FindResource("PrimaryBtn"),
                Padding = new Thickness(24, 11, 24, 11),
                Margin = new Thickness(0, 0, 8, 0)
            };
            pickBtn.Click += OnPickSnapshotFileClick;
            _dropzoneRollbackBtn = new Button
            {
                Content = "Откатить бэкап",
                Style = (Style)FindResource("SubtleBtn"),
                Padding = new Thickness(16, 11, 16, 11),
                ToolTip = "Открыть сохранённый авто-бэкап настроек в режиме Diff для отката"
            };
            _dropzoneRollbackBtn.Click += async delegate { await OpenBackupRollbackAsync(); };
            primaryRow.Children.Add(pickBtn);
            primaryRow.Children.Add(_dropzoneRollbackBtn);
            dzSp.Children.Add(primaryRow);

            // Inline Remote URL / GitHub Gist Loader
            Border urlBar = new Border
            {
                Background = (Brush)FindResource("BgCanvas"),
                BorderBrush = (Brush)FindResource("BorderLine"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(8),
                Margin = new Thickness(0, 18, 0, 0),
                Width = 560
            };
            Grid urlG = new Grid();
            urlG.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            urlG.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(8) });
            urlG.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            _remoteUrlBox = new TextBox
            {
                Style = (Style)FindResource("CleanInput"),
                Padding = new Thickness(10, 6, 10, 6),
                FontSize = 12,
                ToolTip = "Прямой URL на .rewin.json, ссылка GitHub или gist:<id>"
            };
            _remoteLoadBtn = new Button { Content = "Загрузить URL / Gist", Style = (Style)FindResource("SubtleBtn"), Padding = new Thickness(12, 6, 12, 6) };
            _remoteLoadBtn.Click += async delegate
            {
                string u = (_remoteUrlBox.Text ?? "").Trim();
                if (string.IsNullOrWhiteSpace(u))
                {
                    MessageBox.Show("Вставьте URL (https://..., GitHub blob/raw или gist:<id>).", "ReWin", MessageBoxButton.OK, MessageBoxImage.Information);
                    return;
                }
                await LoadRemoteSnapshotIntoApplyAsync(u);
            };
            Grid.SetColumn(_remoteUrlBox, 0);
            Grid.SetColumn(_remoteLoadBtn, 2);
            urlG.Children.Add(_remoteUrlBox);
            urlG.Children.Add(_remoteLoadBtn);
            urlBar.Child = urlG;
            dzSp.Children.Add(urlBar);

            dzSp.Children.Add(new TextBlock
            {
                Text = "Вставь прямую ссылку, GitHub URL или gist:<id> — флешка не обязательна",
                FontSize = 11,
                Foreground = (Brush)FindResource("TextMuted"),
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 6, 0, 0)
            });

            // Quick Presets
            dzSp.Children.Add(new TextBlock
            {
                Text = "или начни с готового пресета для чистой Windows",
                FontSize = 11.5,
                Foreground = (Brush)FindResource("TextMuted"),
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 22, 0, 10)
            });

            StackPanel presetRow = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
            presetRow.Children.Add(MakePresetButton("Базовый", "base"));
            presetRow.Children.Add(MakePresetButton("Игровой", "gaming"));
            presetRow.Children.Add(MakePresetButton("Разработка", "dev"));
            dzSp.Children.Add(presetRow);

            _applyDropzone.Child = dzSp;
            g.Children.Add(_applyDropzone);

            // Workspace State (Diff & Apply)
            _applyWorkspace = new Grid { Visibility = Visibility.Collapsed };
            _applyWorkspace.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            _applyWorkspace.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            _applyWorkspace.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            // Meta header
            Grid meta = new Grid { Margin = new Thickness(0, 0, 0, 12) };
            meta.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            meta.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            StackPanel metaLeft = new StackPanel();
            _applyMetaTitle = new TextBlock { FontSize = 16, FontWeight = FontWeights.SemiBold, Foreground = (Brush)FindResource("TextPrimary") };
            _applyMetaSub = new TextBlock { FontSize = 12, Foreground = (Brush)FindResource("TextMuted"), Margin = new Thickness(0, 2, 0, 0) };
            metaLeft.Children.Add(_applyMetaTitle);
            metaLeft.Children.Add(_applyMetaSub);

            StackPanel metaRight = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            Button cacheBtn = new Button { Content = "Офлайн-кэш", Style = (Style)FindResource("SubtleBtn"), Padding = new Thickness(10, 5, 10, 5), FontSize = 11.5, Margin = new Thickness(0, 0, 6, 0), ToolTip = "Скачать установщики снимка в папку cache для офлайн-развёртывания" };
            cacheBtn.Click += async delegate { await RunPrepareCacheAsync(_applyApps.Where(a => a.IsSelected).ToList(), _loadedSnapshotPath); };
            Button rollbackBtn = new Button { Content = "Откат", Style = (Style)FindResource("SubtleBtn"), Padding = new Thickness(10, 5, 10, 5), FontSize = 11.5, Margin = new Thickness(0, 0, 6, 0), ToolTip = "Открыть сохранённый бэкап для отката настроек" };
            rollbackBtn.Click += async delegate { await OpenBackupRollbackAsync(); };
            Button unattendBtn = new Button { Content = "autounattend.xml", Style = (Style)FindResource("SubtleBtn"), Padding = new Thickness(10, 5, 10, 5), FontSize = 11.5, Margin = new Thickness(0, 0, 6, 0) };
            unattendBtn.Click += delegate { ExportAutounattendFile(_loadedSnapshotPath ?? "snapshot.rewin.json"); };
            Button otherFileBtn = new Button { Content = "Другой", Style = (Style)FindResource("SubtleBtn"), Padding = new Thickness(10, 5, 10, 5), FontSize = 11.5 };
            otherFileBtn.Click += delegate { _applyWorkspace.Visibility = Visibility.Collapsed; _applyDropzone.Visibility = Visibility.Visible; UpdateBackupButtonState(); };

            metaRight.Children.Add(cacheBtn);
            metaRight.Children.Add(rollbackBtn);
            metaRight.Children.Add(unattendBtn);
            metaRight.Children.Add(otherFileBtn);

            Grid.SetColumn(metaLeft, 0);
            Grid.SetColumn(metaRight, 1);
            meta.Children.Add(metaLeft);
            meta.Children.Add(metaRight);
            Grid.SetRow(meta, 0);
            _applyWorkspace.Children.Add(meta);

            // 2-Column Diff Area
            Grid diffCols = new Grid();
            diffCols.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.1, GridUnitType.Star) });
            diffCols.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(16) });
            diffCols.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.05, GridUnitType.Star) });

            Border appCol = MakeSectionCard();
            Grid appColG = new Grid();
            appColG.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            appColG.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            Grid appHead = new Grid { Margin = new Thickness(0, 0, 0, 10) };
            appHead.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            appHead.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            _applyAppsHeader = new TextBlock { Text = "Программы", FontSize = 13.5, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
            _chkSkipInstalled = new CheckBox { Content = "Пропускать установленные", IsChecked = true, FontSize = 11.5 };
            Grid.SetColumn(_applyAppsHeader, 0);
            Grid.SetColumn(_chkSkipInstalled, 1);
            appHead.Children.Add(_applyAppsHeader);
            appHead.Children.Add(_chkSkipInstalled);
            Grid.SetRow(appHead, 0);
            appColG.Children.Add(appHead);

            ScrollViewer appScroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            appScroll.Content = new ItemsControl { ItemsSource = _applyApps, ItemTemplate = CreateCompactAppTemplate() };
            Grid.SetRow(appScroll, 1);
            appColG.Children.Add(appScroll);
            appCol.Child = appColG;
            Grid.SetColumn(appCol, 0);
            diffCols.Children.Add(appCol);

            // Right Diff Card with 4 sub-tabs
            Border rightCol = MakeSectionCard();
            Grid rightColG = new Grid();
            rightColG.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            rightColG.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            Border appSubBar = MakeSubTabBar(
                out _appSubSettingsBtn, "Настройки",
                out _appSubDebloatBtn, "Деблоат",
                out _appSubDotfilesBtn, "Конфиги",
                out _appSubEnvBtn, "Среда",
                SwitchApplySubTab);
            Grid.SetRow(appSubBar, 0);
            rightColG.Children.Add(appSubBar);

            Grid appSubHost = new Grid();
            ScrollViewer a1 = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            a1.Content = new ItemsControl { ItemsSource = _applySettings, ItemTemplate = CreateSettingTemplate() };
            _appSubSettingsPane = a1;

            ScrollViewer a2 = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Visibility = Visibility.Collapsed };
            a2.Content = new ItemsControl { ItemsSource = _applyDebloat, ItemTemplate = CreateDebloatTemplate() };
            _appSubDebloatPane = a2;

            ScrollViewer a3 = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Visibility = Visibility.Collapsed };
            a3.Content = new ItemsControl { ItemsSource = _applyDotfiles, ItemTemplate = CreateDotfileTemplate() };
            _appSubDotfilesPane = a3;

            ScrollViewer a4 = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Visibility = Visibility.Collapsed };
            StackPanel applyEnvSp = new StackPanel();
            applyEnvSp.Children.Add(new TextBlock { Text = "Компоненты Windows (Diff)", FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = (Brush)FindResource("TextSecondary"), Margin = new Thickness(0, 0, 0, 6) });
            applyEnvSp.Children.Add(new ItemsControl { ItemsSource = _applyFeatures, ItemTemplate = CreateFeatureTemplate() });

            _applyDevCard = new Border
            {
                Background = (Brush)FindResource("BgCanvas"),
                BorderBrush = (Brush)FindResource("BorderLine"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(9),
                Padding = new Thickness(12, 10, 12, 10),
                Margin = new Thickness(0, 8, 4, 8),
                Visibility = Visibility.Collapsed
            };
            StackPanel devSp = new StackPanel();
            _chkRestoreGit = new CheckBox { Margin = new Thickness(0, 0, 0, 5) };
            _chkRestoreVscode = new CheckBox { Margin = new Thickness(0, 0, 0, 5) };
            _chkRestorePath = new CheckBox { Margin = new Thickness(0, 0, 0, 5) };
            _chkRestoreScoop = new CheckBox { Margin = new Thickness(0, 0, 0, 5) };
            _chkRestoreNpm = new CheckBox { Margin = new Thickness(0, 0, 0, 5) };
            _chkRestorePip = new CheckBox { Margin = new Thickness(0, 0, 0, 5) };
            _chkRestoreDotnet = new CheckBox { Margin = new Thickness(0, 0, 0, 5) };
            _chkRunPostCommands = new CheckBox { Margin = new Thickness(0, 4, 0, 4), Foreground = (Brush)FindResource("Amber") };
            _applyPostCommandsPreview = new TextBlock { FontFamily = new FontFamily("Consolas"), FontSize = 10.5, Foreground = (Brush)FindResource("TextMuted"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(24, 0, 0, 0) };

            devSp.Children.Add(_chkRestoreGit);
            devSp.Children.Add(_chkRestoreVscode);
            devSp.Children.Add(_chkRestorePath);
            devSp.Children.Add(_chkRestoreScoop);
            devSp.Children.Add(_chkRestoreNpm);
            devSp.Children.Add(_chkRestorePip);
            devSp.Children.Add(_chkRestoreDotnet);
            devSp.Children.Add(_chkRunPostCommands);
            devSp.Children.Add(_applyPostCommandsPreview);
            _applyDevCard.Child = devSp;
            applyEnvSp.Children.Add(_applyDevCard);

            a4.Content = applyEnvSp;
            _appSubEnvPane = a4;

            appSubHost.Children.Add(_appSubSettingsPane);
            appSubHost.Children.Add(_appSubDebloatPane);
            appSubHost.Children.Add(_appSubDotfilesPane);
            appSubHost.Children.Add(_appSubEnvPane);
            Grid.SetRow(appSubHost, 1);
            rightColG.Children.Add(appSubHost);

            rightCol.Child = rightColG;
            Grid.SetColumn(rightCol, 2);
            diffCols.Children.Add(rightCol);

            Grid.SetRow(diffCols, 1);
            _applyWorkspace.Children.Add(diffCols);

            // Bottom Apply Bar
            Grid foot = new Grid { Margin = new Thickness(0, 14, 0, 0) };
            foot.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            foot.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            StackPanel progSp = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 18, 0) };
            Grid statusRow = new Grid { Margin = new Thickness(0, 0, 0, 6) };
            statusRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            statusRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            _applyFooterStatus = new TextBlock { Text = "Готово к применению", FontSize = 12, Foreground = (Brush)FindResource("TextSecondary"), VerticalAlignment = VerticalAlignment.Center };
            _chkRestorePoint = new CheckBox { Content = "Точка восстановления Windows", FontSize = 11.5, ToolTip = "Создать точку восстановления Windows перед применением (нужны права Администратора)" };
            Grid.SetColumn(_applyFooterStatus, 0);
            Grid.SetColumn(_chkRestorePoint, 1);
            statusRow.Children.Add(_applyFooterStatus);
            statusRow.Children.Add(_chkRestorePoint);

            _applyProgressBar = new ProgressBar { Minimum = 0, Maximum = 100, Value = 0 };
            progSp.Children.Add(statusRow);
            progSp.Children.Add(_applyProgressBar);

            StackPanel btns = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            _applyCancelBtn = new Button { Content = "Отмена", Style = (Style)FindResource("DangerBtn"), Visibility = Visibility.Collapsed, Margin = new Thickness(0, 0, 8, 0) };
            _applyCancelBtn.Click += delegate { if (_cts != null) _cts.Cancel(); };
            _applyRunBtn = new Button { Content = "Применить на эту Windows", Style = (Style)FindResource("PrimaryBtn") };
            _applyRunBtn.Click += async delegate { await RunApplyFlowAsync(); };
            btns.Children.Add(_applyCancelBtn);
            btns.Children.Add(_applyRunBtn);

            Grid.SetColumn(progSp, 0);
            Grid.SetColumn(btns, 1);
            foot.Children.Add(progSp);
            foot.Children.Add(btns);
            Grid.SetRow(foot, 2);
            _applyWorkspace.Children.Add(foot);

            g.Children.Add(_applyWorkspace);
            SwitchApplySubTab(0);
            return g;
        }

        private Border MakeSubTabBar(
            out Button b0, string l0,
            out Button b1, string l1,
            out Button b2, string l2,
            out Button b3, string l3,
            Action<int> onSwitch)
        {
            Border wrap = new Border
            {
                Background = (Brush)FindResource("BgCanvas"),
                BorderBrush = (Brush)FindResource("BorderLine"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(3),
                Margin = new Thickness(0, 0, 0, 10)
            };
            Grid g = new Grid();
            for (int i = 0; i < 4; i++) g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            b0 = MakeSubTabBtn(l0, 0, onSwitch);
            b1 = MakeSubTabBtn(l1, 1, onSwitch);
            b2 = MakeSubTabBtn(l2, 2, onSwitch);
            b3 = MakeSubTabBtn(l3, 3, onSwitch);

            Grid.SetColumn(b0, 0);
            Grid.SetColumn(b1, 1);
            Grid.SetColumn(b2, 2);
            Grid.SetColumn(b3, 3);
            g.Children.Add(b0);
            g.Children.Add(b1);
            g.Children.Add(b2);
            g.Children.Add(b3);
            wrap.Child = g;
            return wrap;
        }

        private Button MakeSubTabBtn(string label, int index, Action<int> onSwitch)
        {
            Button b = new Button
            {
                Content = label,
                Style = (Style)FindResource("SegmentBtn"),
                Padding = new Thickness(8, 5, 8, 5),
                FontSize = 11.5
            };
            b.Click += delegate { onSwitch(index); };
            return b;
        }

        private void SwitchCaptureSubTab(int idx)
        {
            SetSubTabActive(idx,
                new Button[] { _capSubSettingsBtn, _capSubDebloatBtn, _capSubDotfilesBtn, _capSubEnvBtn },
                new UIElement[] { _capSubSettingsPane, _capSubDebloatPane, _capSubDotfilesPane, _capSubEnvPane });
        }

        private void SwitchApplySubTab(int idx)
        {
            SetSubTabActive(idx,
                new Button[] { _appSubSettingsBtn, _appSubDebloatBtn, _appSubDotfilesBtn, _appSubEnvBtn },
                new UIElement[] { _appSubSettingsPane, _appSubDebloatPane, _appSubDotfilesPane, _appSubEnvPane });
        }

        private void SetSubTabActive(int idx, Button[] btns, UIElement[] panes)
        {
            Brush activeBg = (Brush)FindResource("BgHover");
            Brush activeFg = (Brush)FindResource("TextPrimary");
            Brush mutedFg = (Brush)FindResource("TextSecondary");

            for (int i = 0; i < btns.Length; i++)
            {
                bool active = (i == idx);
                if (btns[i] != null)
                {
                    btns[i].Background = active ? activeBg : Brushes.Transparent;
                    btns[i].Foreground = active ? activeFg : mutedFg;
                }
                if (panes[i] != null)
                {
                    panes[i].Visibility = active ? Visibility.Visible : Visibility.Collapsed;
                }
            }
        }

        private Button MakePresetButton(string title, string profileKey)
        {
            Button b = new Button
            {
                Content = title,
                Style = (Style)FindResource("SubtleBtn"),
                Margin = new Thickness(4, 0, 4, 0),
                Padding = new Thickness(16, 8, 16, 8)
            };
            b.Click += async delegate { await LoadPresetIntoApplyAsync(title, profileKey); };
            return b;
        }

        private Border BuildLogDrawer()
        {
            Border drawer = new Border
            {
                Height = 165,
                Background = (Brush)FindResource("BgSurface"),
                BorderBrush = (Brush)FindResource("BorderLine"),
                BorderThickness = new Thickness(0, 1, 0, 0),
                Padding = new Thickness(18, 8, 18, 10),
                Visibility = Visibility.Collapsed
            };

            Grid g = new Grid();
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            Grid head = new Grid { Margin = new Thickness(0, 0, 0, 6) };
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            head.Children.Add(new TextBlock { Text = "Журнал операций", FontSize = 11.5, FontWeight = FontWeights.SemiBold, Foreground = (Brush)FindResource("TextMuted"), VerticalAlignment = VerticalAlignment.Center });

            StackPanel acts = new StackPanel { Orientation = Orientation.Horizontal };
            Button openFile = new Button { Content = "Открыть файл", Style = (Style)FindResource("SubtleBtn"), Padding = new Thickness(8, 3, 8, 3), FontSize = 11, Margin = new Thickness(0, 0, 6, 0) };
            openFile.Click += delegate
            {
                if (!string.IsNullOrEmpty(_logger.LogFilePath) && File.Exists(_logger.LogFilePath))
                    Process.Start(new ProcessStartInfo(_logger.LogFilePath) { UseShellExecute = true });
            };
            Button closeBtn = new Button { Content = "Скрыть", Style = (Style)FindResource("SubtleBtn"), Padding = new Thickness(8, 3, 8, 3), FontSize = 11 };
            closeBtn.Click += delegate { _logDrawer.Visibility = Visibility.Collapsed; };
            acts.Children.Add(openFile);
            acts.Children.Add(closeBtn);
            Grid.SetColumn(acts, 1);
            head.Children.Add(acts);
            Grid.SetRow(head, 0);
            g.Children.Add(head);

            _logBox = new RichTextBox
            {
                IsReadOnly = true,
                Background = (Brush)FindResource("BgInput"),
                BorderBrush = (Brush)FindResource("BorderLine"),
                BorderThickness = new Thickness(1),
                Foreground = (Brush)FindResource("TextSecondary"),
                FontFamily = new FontFamily("Consolas"),
                FontSize = 11.5,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto
            };
            _logBox.Document.PagePadding = new Thickness(6, 4, 6, 4);
            Grid.SetRow(_logBox, 1);
            g.Children.Add(_logBox);

            drawer.Child = g;
            return drawer;
        }

        private Border MakeSectionCard()
        {
            return new Border
            {
                Background = (Brush)FindResource("BgSurface"),
                BorderBrush = (Brush)FindResource("BorderLine"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(12),
                Padding = new Thickness(14)
            };
        }

        // ========================= DATA TEMPLATES =========================
        private DataTemplate CreateCompactAppTemplate()
        {
            const string xaml = @"
<DataTemplate xmlns=""http://schemas.microsoft.com/winfx/2006/xaml/presentation""
              xmlns:x=""http://schemas.microsoft.com/winfx/2006/xaml"">
    <Border Margin=""0,0,4,6"" Padding=""10,8"" CornerRadius=""8""
            Background=""#141925"" BorderBrush=""#1F2736"" BorderThickness=""1"">
        <Border.Style>
            <Style TargetType=""Border"">
                <Setter Property=""Visibility"" Value=""Visible""/>
                <Style.Triggers>
                    <DataTrigger Binding=""{Binding IsVisible}"" Value=""False"">
                        <Setter Property=""Visibility"" Value=""Collapsed""/>
                    </DataTrigger>
                    <Trigger Property=""IsMouseOver"" Value=""True"">
                        <Setter Property=""Background"" Value=""#1A2130""/>
                    </Trigger>
                </Style.Triggers>
            </Style>
        </Border.Style>
        <Grid>
            <Grid.RowDefinitions>
                <RowDefinition Height=""Auto""/>
                <RowDefinition Height=""Auto""/>
            </Grid.RowDefinitions>
            <Grid Grid.Row=""0"">
                <Grid.ColumnDefinitions>
                    <ColumnDefinition Width=""Auto""/>
                    <ColumnDefinition Width=""*""/>
                    <ColumnDefinition Width=""Auto""/>
                </Grid.ColumnDefinitions>
                <CheckBox Grid.Column=""0"" IsChecked=""{Binding IsSelected, Mode=TwoWay}"" VerticalAlignment=""Center"" Margin=""0,0,8,0""/>
                <StackPanel Grid.Column=""1"" VerticalAlignment=""Center"">
                    <StackPanel Orientation=""Horizontal"">
                        <TextBlock Text=""{Binding Name}"" FontSize=""13"" FontWeight=""Medium"" Foreground=""#F3F6FB""/>
                        <TextBlock Text=""{Binding Version}"" FontSize=""11"" Foreground=""#5B8DEF"" Margin=""6,1,0,0""/>
                    </StackPanel>
                    <TextBlock Text=""{Binding Subtitle}"" FontSize=""11"" Foreground=""#5C6B84"" TextTrimming=""CharacterEllipsis""/>
                </StackPanel>
                <StackPanel Grid.Column=""2"" Orientation=""Horizontal"" VerticalAlignment=""Center"">
                    <Border Background=""#102822"" CornerRadius=""5"" Padding=""6,2"" Margin=""0,0,5,0"" Visibility=""{Binding InstalledVisibility}"">
                        <TextBlock Text=""Есть"" FontSize=""10.5"" FontWeight=""SemiBold"" Foreground=""#34D399""/>
                    </Border>
                    <Border Background=""#1A2130"" CornerRadius=""5"" Padding=""6,2"">
                        <TextBlock Text=""{Binding SourceLabel}"" FontSize=""10.5"" Foreground=""#94A3B8""/>
                    </Border>
                </StackPanel>
            </Grid>
            <StackPanel Grid.Row=""1"" Margin=""25,6,0,0"">
                <StackPanel.Style>
                    <Style TargetType=""StackPanel"">
                        <Setter Property=""Visibility"" Value=""Visible""/>
                        <Style.Triggers>
                            <DataTrigger Binding=""{Binding StatusText}"" Value="""">
                                <Setter Property=""Visibility"" Value=""Collapsed""/>
                            </DataTrigger>
                        </Style.Triggers>
                    </Style>
                </StackPanel.Style>
                <Grid Margin=""0,0,0,3"">
                    <Grid.ColumnDefinitions>
                        <ColumnDefinition Width=""*""/>
                        <ColumnDefinition Width=""Auto""/>
                    </Grid.ColumnDefinitions>
                    <TextBlock Grid.Column=""0"" Text=""{Binding StatusText}"" FontSize=""11"" Foreground=""{Binding StatusBrush}""/>
                    <TextBlock Grid.Column=""1"" Text=""{Binding ProgressDetail}"" FontSize=""10.5"" Foreground=""#94A3B8""/>
                </Grid>
                <ProgressBar Value=""{Binding Progress}"" Minimum=""0"" Maximum=""100"" Visibility=""{Binding ProgressVisibility}""/>
            </StackPanel>
        </Grid>
    </Border>
</DataTemplate>";
            return (DataTemplate)XamlReader.Parse(xaml);
        }

        private DataTemplate CreateSettingTemplate()
        {
            const string xaml = @"
<DataTemplate xmlns=""http://schemas.microsoft.com/winfx/2006/xaml/presentation""
              xmlns:x=""http://schemas.microsoft.com/winfx/2006/xaml"">
    <Border Margin=""0,0,4,6"" Padding=""10,8"" CornerRadius=""8""
            Background=""#141925"" BorderBrush=""#1F2736"" BorderThickness=""1""
            ToolTip=""{Binding DetailHint}"">
        <Grid>
            <Grid.ColumnDefinitions>
                <ColumnDefinition Width=""Auto""/>
                <ColumnDefinition Width=""*""/>
                <ColumnDefinition Width=""Auto""/>
            </Grid.ColumnDefinitions>
            <CheckBox Grid.Column=""0"" IsChecked=""{Binding IsSelected, Mode=TwoWay}"" VerticalAlignment=""Center"" Margin=""0,0,8,0""/>
            <StackPanel Grid.Column=""1"" VerticalAlignment=""Center"">
                <TextBlock Text=""{Binding Name}"" FontSize=""12.5"" FontWeight=""Medium"" Foreground=""#F3F6FB""/>
                <TextBlock Text=""{Binding DiffText}"" FontSize=""11"" Foreground=""#94A3B8"" Margin=""0,1,8,0""/>
                <TextBlock Text=""{Binding DetailHint}"" FontSize=""9.5"" FontFamily=""Consolas"" Foreground=""#4E5D75"" TextTrimming=""CharacterEllipsis"" Margin=""0,2,8,0""/>
            </StackPanel>
            <Border Grid.Column=""2"" Background=""#1A2130"" CornerRadius=""5"" Padding=""7,3"" VerticalAlignment=""Center"">
                <TextBlock Text=""{Binding MatchBadge}"" FontSize=""10.5"" FontWeight=""Medium"" Foreground=""{Binding MatchBrush}""/>
            </Border>
        </Grid>
    </Border>
</DataTemplate>";
            return (DataTemplate)XamlReader.Parse(xaml);
        }

        private DataTemplate CreateDebloatTemplate()
        {
            const string xaml = @"
<DataTemplate xmlns=""http://schemas.microsoft.com/winfx/2006/xaml/presentation""
              xmlns:x=""http://schemas.microsoft.com/winfx/2006/xaml"">
    <Border Margin=""0,0,4,6"" Padding=""10,8"" CornerRadius=""8""
            Background=""#141925"" BorderBrush=""#1F2736"" BorderThickness=""1"">
        <Grid>
            <Grid.ColumnDefinitions>
                <ColumnDefinition Width=""Auto""/>
                <ColumnDefinition Width=""*""/>
                <ColumnDefinition Width=""Auto""/>
            </Grid.ColumnDefinitions>
            <CheckBox Grid.Column=""0"" IsChecked=""{Binding IsSelected, Mode=TwoWay}"" VerticalAlignment=""Center"" Margin=""0,0,8,0""/>
            <StackPanel Grid.Column=""1"" VerticalAlignment=""Center"">
                <TextBlock Text=""{Binding Name}"" FontSize=""12.5"" FontWeight=""Medium"" Foreground=""#F3F6FB""/>
                <TextBlock Text=""{Binding DiffText}"" FontSize=""10.5"" Foreground=""#94A3B8"" TextTrimming=""CharacterEllipsis"" Margin=""0,1,8,0""/>
            </StackPanel>
            <Border Grid.Column=""2"" Background=""#1A2130"" CornerRadius=""5"" Padding=""7,3"" VerticalAlignment=""Center"">
                <TextBlock Text=""{Binding StatusBadge}"" FontSize=""10.5"" FontWeight=""Medium"" Foreground=""{Binding StatusBrush}""/>
            </Border>
        </Grid>
    </Border>
</DataTemplate>";
            return (DataTemplate)XamlReader.Parse(xaml);
        }

        private DataTemplate CreateDotfileTemplate()
        {
            const string xaml = @"
<DataTemplate xmlns=""http://schemas.microsoft.com/winfx/2006/xaml/presentation""
              xmlns:x=""http://schemas.microsoft.com/winfx/2006/xaml"">
    <Border Margin=""0,0,4,6"" Padding=""10,8"" CornerRadius=""8""
            Background=""#141925"" BorderBrush=""#1F2736"" BorderThickness=""1"">
        <Grid>
            <Grid.ColumnDefinitions>
                <ColumnDefinition Width=""Auto""/>
                <ColumnDefinition Width=""*""/>
                <ColumnDefinition Width=""Auto""/>
            </Grid.ColumnDefinitions>
            <CheckBox Grid.Column=""0"" IsChecked=""{Binding IsSelected, Mode=TwoWay}"" VerticalAlignment=""Center"" Margin=""0,0,8,0""/>
            <StackPanel Grid.Column=""1"" VerticalAlignment=""Center"">
                <TextBlock Text=""{Binding Name}"" FontSize=""12.5"" FontWeight=""Medium"" Foreground=""#F3F6FB""/>
                <TextBlock Text=""{Binding DiffText}"" FontSize=""10.5"" FontFamily=""Consolas"" Foreground=""#94A3B8"" TextTrimming=""CharacterEllipsis"" Margin=""0,1,8,0""/>
            </StackPanel>
            <Border Grid.Column=""2"" Background=""#1A2130"" CornerRadius=""5"" Padding=""7,3"" VerticalAlignment=""Center"">
                <TextBlock Text=""{Binding StatusBadge}"" FontSize=""10.5"" FontWeight=""Medium"" Foreground=""{Binding StatusBrush}""/>
            </Border>
        </Grid>
    </Border>
</DataTemplate>";
            return (DataTemplate)XamlReader.Parse(xaml);
        }

        private DataTemplate CreateFeatureTemplate()
        {
            const string xaml = @"
<DataTemplate xmlns=""http://schemas.microsoft.com/winfx/2006/xaml/presentation""
              xmlns:x=""http://schemas.microsoft.com/winfx/2006/xaml"">
    <Border Margin=""0,0,4,6"" Padding=""10,8"" CornerRadius=""8""
            Background=""#141925"" BorderBrush=""#1F2736"" BorderThickness=""1""
            ToolTip=""{Binding DetailHint}"">
        <Grid>
            <Grid.ColumnDefinitions>
                <ColumnDefinition Width=""Auto""/>
                <ColumnDefinition Width=""*""/>
                <ColumnDefinition Width=""Auto""/>
            </Grid.ColumnDefinitions>
            <CheckBox Grid.Column=""0"" IsChecked=""{Binding IsSelected, Mode=TwoWay}"" VerticalAlignment=""Center"" Margin=""0,0,8,0""/>
            <StackPanel Grid.Column=""1"" VerticalAlignment=""Center"">
                <TextBlock Text=""{Binding Name}"" FontSize=""12.5"" FontWeight=""Medium"" Foreground=""#F3F6FB""/>
                <TextBlock Text=""{Binding DiffText}"" FontSize=""11"" Foreground=""#94A3B8"" Margin=""0,1,8,0""/>
            </StackPanel>
            <Border Grid.Column=""2"" Background=""#1A2130"" CornerRadius=""5"" Padding=""7,3"" VerticalAlignment=""Center"">
                <TextBlock Text=""{Binding StatusBadge}"" FontSize=""10.5"" FontWeight=""Medium"" Foreground=""{Binding StatusBrush}""/>
            </Border>
        </Grid>
    </Border>
</DataTemplate>";
            return (DataTemplate)XamlReader.Parse(xaml);
        }

        // ========================= ACTIONS & LOGIC =========================
        private void SwitchMode(string mode)
        {
            bool isCapture = mode == "capture";
            _captureRoot.Visibility = isCapture ? Visibility.Visible : Visibility.Collapsed;
            _applyRoot.Visibility = isCapture ? Visibility.Collapsed : Visibility.Visible;

            Brush activeBg = (Brush)FindResource("BgHover");
            Brush activeFg = (Brush)FindResource("TextPrimary");
            Brush mutedFg = (Brush)FindResource("TextSecondary");

            _tabCaptureBtn.Background = isCapture ? activeBg : Brushes.Transparent;
            _tabCaptureBtn.Foreground = isCapture ? activeFg : mutedFg;
            _tabApplyBtn.Background = !isCapture ? activeBg : Brushes.Transparent;
            _tabApplyBtn.Foreground = !isCapture ? activeFg : mutedFg;
        }

        private void UpdateTopPills()
        {
            if (_isAdmin)
            {
                _adminPill.Background = (Brush)FindResource("GreenSoft");
                _adminPillText.Foreground = (Brush)FindResource("Green");
                _adminPillText.Text = "Админ";
                _adminPill.Cursor = Cursors.Arrow;
            }
            else
            {
                _adminPill.Background = (Brush)FindResource("AmberSoft");
                _adminPillText.Foreground = (Brush)FindResource("Amber");
                _adminPillText.Text = "Запустить как Админ ↗";
                _adminPill.Cursor = Cursors.Hand;
            }

            if (_wingetAvailable)
            {
                _wingetPill.Background = (Brush)FindResource("GreenSoft");
                _wingetPillText.Foreground = (Brush)FindResource("Green");
                _wingetPillText.Text = "Winget " + _wingetVersion;
            }
            else
            {
                _wingetPill.Background = (Brush)FindResource("AmberSoft");
                _wingetPillText.Foreground = (Brush)FindResource("Amber");
                _wingetPillText.Text = "Без Winget";
            }
        }

        private void UpdateBackupButtonState()
        {
            if (_dropzoneRollbackBtn == null) return;
            List<BackupInfo> backups = SettingsEngine.ListBackups();
            _dropzoneRollbackBtn.IsEnabled = backups.Count > 0;
            _dropzoneRollbackBtn.Content = backups.Count > 0
                ? string.Format("Откатить бэкап ({0})", backups.Count)
                : "Нет бэкапов";
        }

        public async Task RunCaptureScanAsync()
        {
            if (_isBusy) return;
            _isBusy = true;
            _scanBtn.IsEnabled = false;
            _scanBtn.Content = "Сканирование системы...";
            _scanHintText.Text = "Читаем программы, реестр, Appx, конфиги, WSL/Sandbox и пакетные менеджеры...";

            try
            {
                List<AppEntry> apps = await SystemInspector.CaptureInstalledAppsAsync(_presets, _logger, CancellationToken.None);
                List<SettingEntry> settings = await Task.Run(delegate { return SettingsEngine.CaptureCurrentSettings(); });
                List<DebloatEntry> debloat = await Task.Run(delegate { return DebloatEngine.CaptureCurrentDebloat(); });
                List<DotfileEntry> dotfiles = await Task.Run(delegate { return DotfilesEngine.CaptureDotfiles(); });
                List<FeatureEntry> features = await Task.Run(delegate { return WindowsFeaturesEngine.CaptureCurrentFeatures(); });
                DevEnvSnapshot dev = await Task.Run(delegate { return DevEnvEngine.Capture(); });

                _capturedSnapshot = new ReWinSnapshot
                {
                    ProfileName = "Снимок " + Environment.MachineName,
                    CapturedAt = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ"),
                    MachineName = Environment.MachineName,
                    WindowsVersion = Environment.OSVersion.VersionString,
                    Apps = apps,
                    Settings = settings,
                    Debloat = debloat,
                    Dotfiles = dotfiles,
                    WindowsFeatures = features,
                    DevEnv = dev
                };

                _captureApps.Clear();
                for (int i = 0; i < apps.Count; i++) { apps[i].PropertyChanged += delegate { UpdateCaptureFooter(); }; _captureApps.Add(apps[i]); }
                _captureSettings.Clear();
                for (int i = 0; i < settings.Count; i++) { settings[i].PropertyChanged += delegate { UpdateCaptureFooter(); }; _captureSettings.Add(settings[i]); }
                _captureDebloat.Clear();
                for (int i = 0; i < debloat.Count; i++) { debloat[i].PropertyChanged += delegate { UpdateCaptureFooter(); }; _captureDebloat.Add(debloat[i]); }
                _captureDotfiles.Clear();
                for (int i = 0; i < dotfiles.Count; i++) { dotfiles[i].PropertyChanged += delegate { UpdateCaptureFooter(); }; _captureDotfiles.Add(dotfiles[i]); }
                _captureFeatures.Clear();
                for (int i = 0; i < features.Count; i++) { features[i].PropertyChanged += delegate { UpdateCaptureFooter(); }; _captureFeatures.Add(features[i]); }

                List<string> devParts = new List<string>();
                if (!string.IsNullOrWhiteSpace(dev.GitUserName) || !string.IsNullOrWhiteSpace(dev.GitUserEmail))
                    devParts.Add("Git: " + dev.GitUserName + " <" + dev.GitUserEmail + ">");
                if (dev.VsCodeExtensions.Count > 0) devParts.Add("VS Code: " + dev.VsCodeExtensions.Count + " расш.");
                if (dev.ScoopPackages.Count > 0) devParts.Add("Scoop: " + dev.ScoopPackages.Count);
                if (dev.NpmGlobalPackages.Count > 0) devParts.Add("npm -g: " + dev.NpmGlobalPackages.Count);
                if (dev.PipPackages.Count > 0) devParts.Add("pip: " + dev.PipPackages.Count);
                if (dev.DotnetTools.Count > 0) devParts.Add("dotnet tool: " + dev.DotnetTools.Count);
                if (dev.UserPathEntries.Count > 0) devParts.Add("PATH: " + dev.UserPathEntries.Count);
                if (dev.UserFonts.Count > 0) devParts.Add("Шрифты: " + dev.UserFonts.Count);

                _captureDevText.Text = devParts.Count > 0
                    ? "Среда разработки (включится в снимок):\n" + string.Join("  ·  ", devParts.ToArray())
                    : "Среда разработки: Git / VS Code / Scoop / npm / pip не обнаружены.";

                _captureHero.Visibility = Visibility.Collapsed;
                _captureResults.Visibility = Visibility.Visible;
                UpdateCaptureFooter();
            }
            catch (Exception ex)
            {
                _logger.Error("Ошибка сканирования: " + ex.Message);
                MessageBox.Show("Ошибка сканирования: " + ex.Message, "ReWin", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                _isBusy = false;
                _scanBtn.IsEnabled = true;
                _scanBtn.Content = "Сканировать эту Windows";
            }
        }

        private void UpdateCaptureFooter()
        {
            int aSel = _captureApps.Count(a => a.IsSelected);
            int sSel = _captureSettings.Count(s => s.IsSelected);
            int dSel = _captureDebloat.Count(d => d.IsSelected);
            int dfSel = _captureDotfiles.Count(f => f.IsSelected);
            int fSel = _captureFeatures.Count(f => f.IsSelected);

            _captureAppsCount.Text = string.Format("Программы ({0} / {1})", aSel, _captureApps.Count);
            _capSubSettingsBtn.Content = string.Format("Настройки ({0})", sSel);
            _capSubDebloatBtn.Content = string.Format("Деблоат ({0})", dSel);
            _capSubDotfilesBtn.Content = string.Format("Конфиги ({0})", dfSel);
            _capSubEnvBtn.Content = string.Format("Среда ({0})", fSel);
            _captureFooterSummary.Text = string.Format("В снимок: {0} прог · {1} настр · {2} деблоат · {3} конф", aSel, sSel, dSel, dfSel);
        }

        private void OnAddCustomAppClick(object sender, RoutedEventArgs e)
        {
            string url = (_customUrlBox.Text ?? "").Trim();
            string name = (_customNameBox.Text ?? "").Trim();
            if (string.IsNullOrWhiteSpace(url))
            {
                MessageBox.Show("Укажите прямую ссылку (.exe/.msi/.zip) или GitHub-репозиторий (owner/repo).", "ReWin", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            AppEntry custom = new AppEntry { IsSelected = true, Category = "Своё" };
            if (url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            {
                bool isZip = url.EndsWith(".zip", StringComparison.OrdinalIgnoreCase);
                custom.Source = isZip ? "zip" : "direct";
                custom.DirectUrl = url;
                if (string.IsNullOrWhiteSpace(name))
                {
                    try { name = Path.GetFileNameWithoutExtension(new Uri(url).LocalPath); } catch { name = "Custom App"; }
                }
            }
            else if (url.Contains("/") && !url.Contains(" "))
            {
                custom.Source = "github";
                custom.GithubRepo = url.Trim('/');
                if (string.IsNullOrWhiteSpace(name)) name = url.Split('/').Last();
            }
            else
            {
                custom.Source = "winget";
                custom.WingetId = url;
                if (string.IsNullOrWhiteSpace(name)) name = url;
            }

            custom.Name = name;
            custom.Id = SystemInspector.MakeSafeId(name) + "_" + (_captureApps.Count + 1);
            custom.PropertyChanged += delegate { UpdateCaptureFooter(); };
            _captureApps.Insert(0, custom);
            _customNameBox.Text = "";
            _customUrlBox.Text = "";
            UpdateCaptureFooter();
        }

        private void OnSaveSnapshotClick(object sender, RoutedEventArgs e)
        {
            if (_capturedSnapshot == null) return;
            SaveFileDialog dlg = new SaveFileDialog
            {
                Title = "Сохранить снимок Windows",
                FileName = Environment.MachineName.ToLowerInvariant() + ".rewin.json",
                Filter = "Снимок ReWin (*.rewin.json)|*.rewin.json|JSON (*.json)|*.json"
            };
            if (dlg.ShowDialog() != true) return;

            List<DebloatEntry> selectedDebloat = new List<DebloatEntry>();
            foreach (DebloatEntry d in _captureDebloat)
            {
                if (d.IsSelected)
                {
                    selectedDebloat.Add(new DebloatEntry
                    {
                        Id = d.Id,
                        Name = d.Name,
                        PackagePattern = d.PackagePattern,
                        Category = d.Category,
                        ShouldRemove = true
                    });
                }
            }

            List<FeatureEntry> selectedFeatures = new List<FeatureEntry>();
            foreach (FeatureEntry f in _captureFeatures)
            {
                if (f.IsSelected)
                {
                    selectedFeatures.Add(new FeatureEntry
                    {
                        Key = f.Key,
                        Name = f.Name,
                        Enabled = true,
                        RequiresAdmin = f.RequiresAdmin
                    });
                }
            }

            List<string> postCmds = new List<string>();
            if (_capturePostCmdBox != null && !string.IsNullOrWhiteSpace(_capturePostCmdBox.Text))
            {
                string[] lines = _capturePostCmdBox.Text.Split(new char[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
                for (int i = 0; i < lines.Length; i++)
                {
                    string l = lines[i].Trim();
                    if (l.Length > 0) postCmds.Add(l);
                }
            }

            ReWinSnapshot toSave = new ReWinSnapshot
            {
                ProfileName = _capturedSnapshot.ProfileName,
                CapturedAt = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ"),
                MachineName = Environment.MachineName,
                WindowsVersion = Environment.OSVersion.VersionString,
                Apps = _captureApps.Where(a => a.IsSelected).ToList(),
                Settings = _captureSettings.Where(s => s.IsSelected).ToList(),
                Debloat = selectedDebloat,
                Dotfiles = _captureDotfiles.Where(df => df.IsSelected).ToList(),
                WindowsFeatures = selectedFeatures,
                PostCommands = postCmds,
                DevEnv = _capturedSnapshot.DevEnv
            };

            JsonCodec.SaveSnapshot(dlg.FileName, toSave);
            _logger.Ok("Снимок сохранён: " + dlg.FileName);
            MessageBox.Show(
                "Снимок успешно сохранён!\n\nПоложите его рядом с ReWin.exe на флешку или загрузите в GitHub Gist — на чистой Windows ReWin подхватит его автоматически.",
                "ReWin — Снимок готов", MessageBoxButton.OK, MessageBoxImage.Information);
        }

        private async void OnPickSnapshotFileClick(object sender, RoutedEventArgs e)
        {
            if (_isBusy) return;
            OpenFileDialog dlg = new OpenFileDialog
            {
                Title = "Открыть снимок ReWin",
                Filter = "Снимок ReWin (*.rewin.json;*.json)|*.rewin.json;*.json|Все файлы (*.*)|*.*"
            };
            if (dlg.ShowDialog() == true)
            {
                await LoadSnapshotIntoApplyAsync(dlg.FileName);
            }
        }

        private async Task OpenBackupRollbackAsync()
        {
            if (_isBusy) return;
            List<BackupInfo> backups = SettingsEngine.ListBackups();
            if (backups.Count == 0)
            {
                MessageBox.Show("Сохранённых авто-бэкапов пока нет.\nОни создаются автоматически в %LOCALAPPDATA%\\ReWin\\backups\\ перед применением настроек.", "ReWin — Откат", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            if (backups.Count == 1)
            {
                await LoadSnapshotIntoApplyAsync(backups[0].Path);
                return;
            }

            OpenFileDialog dlg = new OpenFileDialog
            {
                Title = "Выберите бэкап для отката (откроется в режиме Diff)",
                InitialDirectory = SettingsEngine.GetBackupsDirectory(),
                Filter = "Бэкап ReWin (*.rewin.json)|*.rewin.json"
            };
            if (dlg.ShowDialog() == true)
            {
                await LoadSnapshotIntoApplyAsync(dlg.FileName);
            }
        }

        public async Task LoadSnapshotIntoApplyAsync(string path)
        {
            try
            {
                ReWinSnapshot snap = JsonCodec.LoadSnapshot(path);
                _loadedSnapshotPath = path;
                await PopulateApplyWorkspaceAsync(snap, Path.GetFileName(path));
            }
            catch (Exception ex)
            {
                MessageBox.Show("Не удалось открыть снимок: " + ex.Message, "ReWin", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        public async Task LoadRemoteSnapshotIntoApplyAsync(string urlOrGist)
        {
            if (_isBusy) return;
            _isBusy = true;
            if (_remoteLoadBtn != null) { _remoteLoadBtn.IsEnabled = false; _remoteLoadBtn.Content = "Загрузка..."; }
            try
            {
                _logger.Info("Загрузка снимка по URL/Gist: " + urlOrGist);
                ReWinSnapshot snap = await JsonCodec.LoadSnapshotFromUrlAsync(urlOrGist, CancellationToken.None);
                // Save a local copy in temp so reboot-resume can reference it if needed
                string localCopy = Path.Combine(Path.GetTempPath(), "ReWin", "remote_snapshot.rewin.json");
                JsonCodec.SaveSnapshot(localCopy, snap);
                _loadedSnapshotPath = localCopy;
                await PopulateApplyWorkspaceAsync(snap, urlOrGist);
                _logger.Ok("Снимок загружен из сети: " + (snap.ProfileName ?? urlOrGist));
            }
            catch (Exception ex)
            {
                _logger.Error("Ошибка загрузки по URL/Gist: " + ex.Message);
                MessageBox.Show("Не удалось загрузить снимок по URL/Gist:\n" + ex.Message, "ReWin", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                _isBusy = false;
                if (_remoteLoadBtn != null) { _remoteLoadBtn.IsEnabled = true; _remoteLoadBtn.Content = "Загрузить URL / Gist"; }
            }
        }

        public async Task LoadPresetIntoApplyAsync(string title, string profileKey)
        {
            List<AppEntry> picked = _presets.Where(p => p.Profiles != null && p.Profiles.Any(x => string.Equals(x, profileKey, StringComparison.OrdinalIgnoreCase))).ToList();
            List<SettingEntry> idealSettings = new List<SettingEntry>
            {
                new SettingEntry { Key = "explorer.show_extensions", Name = "Расширения файлов", Category = "Проводник", Value = "true", ValueDisplay = "Показаны", NeedsExplorerRestart = true },
                new SettingEntry { Key = "explorer.launch_to", Name = "Стартовая папка Проводника", Category = "Проводник", Value = "this_pc", ValueDisplay = "Этот компьютер", NeedsExplorerRestart = true },
                new SettingEntry { Key = "explorer.classic_context_menu", Name = "Классическое меню ПКМ (Win 11)", Category = "Проводник", Value = "true", ValueDisplay = "Включено", NeedsExplorerRestart = true },
                new SettingEntry { Key = "theme.apps", Name = "Тема приложений", Category = "Оформление", Value = "true", ValueDisplay = "Тёмная", NeedsExplorerRestart = true },
                new SettingEntry { Key = "theme.system", Name = "Тема системы", Category = "Оформление", Value = "true", ValueDisplay = "Тёмная", NeedsExplorerRestart = true },
                new SettingEntry { Key = "input.sticky_keys_off", Name = "Отключить залипание клавиш (5×Shift)", Category = "Ввод", Value = "true", ValueDisplay = "Отключено" },
                new SettingEntry { Key = "system.clipboard_history", Name = "История буфера обмена (Win + V)", Category = "Система", Value = "true", ValueDisplay = "Включена" },
                new SettingEntry { Key = "system.ads_off", Name = "Советы и реклама Windows", Category = "Система", Value = "true", ValueDisplay = "Отключены", NeedsExplorerRestart = true },
                new SettingEntry { Key = "privacy.copilot_off", Name = "Windows Copilot", Category = "Приватность", Value = "true", ValueDisplay = "Отключён", NeedsExplorerRestart = true },
                new SettingEntry { Key = "privacy.bing_search_off", Name = "Веб-поиск Bing в Пуске", Category = "Приватность", Value = "true", ValueDisplay = "Отключён", NeedsExplorerRestart = true }
            };

            List<DebloatEntry> presetDebloat = new List<DebloatEntry>
            {
                new DebloatEntry { Id = "bing_news", Name = "Microsoft News (Bing News)", PackagePattern = "Microsoft.BingNews", ShouldRemove = true },
                new DebloatEntry { Id = "solitaire", Name = "Microsoft Solitaire Collection", PackagePattern = "Microsoft.MicrosoftSolitaireCollection", ShouldRemove = true },
                new DebloatEntry { Id = "clipchamp", Name = "Clipchamp (Видеоредактор)", PackagePattern = "Clipchamp.Clipchamp", ShouldRemove = true },
                new DebloatEntry { Id = "getstarted", Name = "Советы (Microsoft Tips)", PackagePattern = "Microsoft.Getstarted", ShouldRemove = true }
            };

            List<FeatureEntry> presetFeatures = new List<FeatureEntry>();

            if (profileKey == "gaming")
            {
                idealSettings.Add(new SettingEntry { Key = "input.mouse_accel", Name = "Акселерация мыши (точность)", Category = "Ввод", Value = "false", ValueDisplay = "Выключена" });
                idealSettings.Add(new SettingEntry { Key = "system.game_mode", Name = "Игровой режим Windows", Category = "Система", Value = "true", ValueDisplay = "Включён" });
            }
            if (profileKey == "dev")
            {
                idealSettings.Add(new SettingEntry { Key = "explorer.show_hidden", Name = "Скрытые файлы и папки", Category = "Проводник", Value = "true", ValueDisplay = "Показаны", NeedsExplorerRestart = true });
                idealSettings.Add(new SettingEntry { Key = "system.long_paths", Name = "Длинные пути (> 260 символов)", Category = "Система", Value = "true", ValueDisplay = "Включены", RequiresAdmin = true });
                presetFeatures.Add(new FeatureEntry { Key = "DeveloperMode", Name = "Режим разработчика (Developer Mode)", Enabled = true, RequiresAdmin = true });
                presetFeatures.Add(new FeatureEntry { Key = "Microsoft-Windows-Subsystem-Linux", Name = "WSL (Подсистема Windows для Linux)", Enabled = true, RequiresAdmin = true });
                presetFeatures.Add(new FeatureEntry { Key = "VirtualMachinePlatform", Name = "Платформа виртуальных машин (WSL2)", Enabled = true, RequiresAdmin = true });
            }

            ReWinSnapshot snap = new ReWinSnapshot
            {
                ProfileName = "Пресет: " + title,
                MachineName = "Встроенный пресет",
                Apps = picked,
                Settings = idealSettings,
                Debloat = presetDebloat,
                WindowsFeatures = presetFeatures
            };
            _loadedSnapshotPath = null;
            await PopulateApplyWorkspaceAsync(snap, "Пресет «" + title + "»");
        }

        private async Task PopulateApplyWorkspaceAsync(ReWinSnapshot snap, string sourceLabel)
        {
            _loadedSnapshot = snap;
            List<string> regSnap = await Task.Run(delegate { return SystemInspector.GetInstalledRegistryNames(); });

            _applyApps.Clear();
            int alreadyInst = 0;
            for (int i = 0; i < snap.Apps.Count; i++)
            {
                AppEntry a = snap.Apps[i];
                a.IsInstalled = SystemInspector.IsAppInstalled(a, regSnap);
                if (a.IsInstalled) alreadyInst++;
                a.IsSelected = !a.IsInstalled;
                _applyApps.Add(a);
            }

            await Task.Run(delegate
            {
                SettingsEngine.ComputeDiffAgainstCurrent(snap.Settings);
                DebloatEngine.ComputeDiffAgainstCurrent(snap.Debloat);
                DotfilesEngine.ComputeDiffAgainstCurrent(snap.Dotfiles);
                WindowsFeaturesEngine.ComputeDiffAgainstCurrent(snap.WindowsFeatures);
            });

            _applySettings.Clear();
            int setDiffs = 0;
            for (int i = 0; i < snap.Settings.Count; i++)
            {
                if (!snap.Settings[i].MatchesCurrent) setDiffs++;
                _applySettings.Add(snap.Settings[i]);
            }

            _applyDebloat.Clear();
            int debTodo = 0;
            for (int i = 0; i < snap.Debloat.Count; i++)
            {
                if (snap.Debloat[i].IsSelected) debTodo++;
                _applyDebloat.Add(snap.Debloat[i]);
            }

            _applyDotfiles.Clear();
            int dotTodo = 0;
            for (int i = 0; i < snap.Dotfiles.Count; i++)
            {
                if (!snap.Dotfiles[i].MatchesCurrent) dotTodo++;
                _applyDotfiles.Add(snap.Dotfiles[i]);
            }

            _applyFeatures.Clear();
            int featTodo = 0;
            for (int i = 0; i < snap.WindowsFeatures.Count; i++)
            {
                if (!snap.WindowsFeatures[i].MatchesCurrent) featTodo++;
                _applyFeatures.Add(snap.WindowsFeatures[i]);
            }

            _applyMetaTitle.Text = snap.ProfileName ?? sourceLabel;
            _applyMetaSub.Text = string.Format("{0}  ·  {1} прог ({2} есть)  ·  {3} настр  ·  {4} деблоат  ·  {5} конф  ·  {6} комп",
                sourceLabel, snap.Apps.Count, alreadyInst, setDiffs, debTodo, dotTodo, featTodo);

            _applyAppsHeader.Text = string.Format("Программы ({0} к установке, {1} уже есть)", snap.Apps.Count - alreadyInst, alreadyInst);
            _appSubSettingsBtn.Content = string.Format("Настройки ({0})", setDiffs);
            _appSubDebloatBtn.Content = string.Format("Деблоат ({0})", debTodo);
            _appSubDotfilesBtn.Content = string.Format("Конфиги ({0})", dotTodo);

            bool hasPost = snap.PostCommands != null && snap.PostCommands.Count > 0;
            bool hasDev = (snap.DevEnv != null && snap.DevEnv.HasAnyData) || hasPost;
            _appSubEnvBtn.Content = string.Format("Среда ({0})", featTodo + (hasDev ? 1 : 0));

            if (hasDev)
            {
                _applyDevCard.Visibility = Visibility.Visible;
                DevEnvSnapshot d = snap.DevEnv ?? new DevEnvSnapshot();

                SetupDevChk(_chkRestoreGit, !string.IsNullOrWhiteSpace(d.GitUserName) || !string.IsNullOrWhiteSpace(d.GitUserEmail),
                    "Git: " + d.GitUserName + " <" + d.GitUserEmail + ">");
                SetupDevChk(_chkRestoreVscode, d.VsCodeExtensions != null && d.VsCodeExtensions.Count > 0,
                    string.Format("Расширения VS Code ({0})", d.VsCodeExtensions != null ? d.VsCodeExtensions.Count : 0));
                SetupDevChk(_chkRestorePath, d.UserPathEntries != null && d.UserPathEntries.Count > 0,
                    string.Format("User PATH ({0} путей)", d.UserPathEntries != null ? d.UserPathEntries.Count : 0));
                SetupDevChk(_chkRestoreScoop, d.ScoopPackages != null && d.ScoopPackages.Count > 0,
                    string.Format("Scoop пакеты ({0})", d.ScoopPackages != null ? d.ScoopPackages.Count : 0));
                SetupDevChk(_chkRestoreNpm, d.NpmGlobalPackages != null && d.NpmGlobalPackages.Count > 0,
                    string.Format("npm глобальные пакеты ({0})", d.NpmGlobalPackages != null ? d.NpmGlobalPackages.Count : 0));
                SetupDevChk(_chkRestorePip, d.PipPackages != null && d.PipPackages.Count > 0,
                    string.Format("pip пакеты ({0})", d.PipPackages != null ? d.PipPackages.Count : 0));
                SetupDevChk(_chkRestoreDotnet, d.DotnetTools != null && d.DotnetTools.Count > 0,
                    string.Format("dotnet global tools ({0})", d.DotnetTools != null ? d.DotnetTools.Count : 0));

                _chkRunPostCommands.Visibility = hasPost ? Visibility.Visible : Visibility.Collapsed;
                _chkRunPostCommands.IsChecked = _startupRunPostCommands && hasPost;
                _chkRunPostCommands.Content = string.Format("Выполнить Post-команды ({0}) — проверьте перед запуском", hasPost ? snap.PostCommands.Count : 0);
                _applyPostCommandsPreview.Visibility = hasPost ? Visibility.Visible : Visibility.Collapsed;
                _applyPostCommandsPreview.Text = hasPost ? string.Join("\n", snap.PostCommands.ToArray()) : "";
            }
            else
            {
                _applyDevCard.Visibility = Visibility.Collapsed;
            }

            _applyDropzone.Visibility = Visibility.Collapsed;
            _applyWorkspace.Visibility = Visibility.Visible;
            _applyFooterStatus.Text = "Готово к применению · перед правками сохранится авто-бэкап";
            _applyProgressBar.Value = 0;
        }

        private static void SetupDevChk(CheckBox chk, bool visible, string text)
        {
            chk.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
            chk.IsChecked = visible;
            chk.Content = text;
        }

        private async Task RunPrepareCacheAsync(List<AppEntry> apps, string snapshotPath)
        {
            if (_isBusy) return;
            if (apps == null || apps.Count == 0)
            {
                MessageBox.Show("Нет выбранных программ для офлайн-кэша.", "ReWin — Офлайн-кэш", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            string baseDir = !string.IsNullOrWhiteSpace(snapshotPath) && File.Exists(snapshotPath)
                ? Path.GetDirectoryName(Path.GetFullPath(snapshotPath))
                : AppDomain.CurrentDomain.BaseDirectory;
            string cacheDir = Path.Combine(baseDir, "cache");

            _isBusy = true;
            _cts = new CancellationTokenSource();
            _logDrawer.Visibility = Visibility.Visible;
            _logger.Info("Подготовка офлайн-кэша в " + cacheDir + "...");

            try
            {
                OfflineCacheResult res = await _engine.PrepareOfflineCacheAsync(apps, cacheDir, delegate(double pct, string status)
                {
                    Dispatcher.BeginInvoke(new Action(delegate
                    {
                        if (_applyProgressBar != null) _applyProgressBar.Value = pct;
                        if (_applyFooterStatus != null) _applyFooterStatus.Text = status;
                    }));
                }, _cts.Token);

                MessageBox.Show(
                    string.Format("Офлайн-кэш готов!\n\nСохранено установщиков: {0}\nТолько Winget (пропущено): {1}\nОшибок: {2}\n\nПапка: {3}\n\nПросто скопируйте папку cache рядом с ReWin.exe на флешку — установка пройдёт без интернета.",
                        res.CachedCount, res.SkippedCount, res.FailedCount, res.CacheDir),
                    "ReWin — Офлайн-кэш", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                _logger.Error("Ошибка офлайн-кэша: " + ex.Message);
                MessageBox.Show("Ошибка создания офлайн-кэша: " + ex.Message, "ReWin", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                _isBusy = false;
                if (_cts != null) { _cts.Dispose(); _cts = null; }
            }
        }

        private void ExportAutounattendFile(string snapshotRef)
        {
            SaveFileDialog dlg = new SaveFileDialog
            {
                Title = "Сохранить autounattend.xml для чистой установки Windows",
                FileName = "autounattend.xml",
                Filter = "Windows Unattend XML (*.xml)|*.xml"
            };
            if (dlg.ShowDialog() != true) return;

            string xml = AutomationExporter.GenerateAutounattendXml(snapshotRef, true, true, Environment.UserName);
            File.WriteAllText(dlg.FileName, xml, new UTF8Encoding(false));
            _logger.Ok("Сохранён autounattend.xml: " + dlg.FileName);
            MessageBox.Show(
                "autounattend.xml успешно создан!\n\nПоложите autounattend.xml, ReWin.exe и ваш .rewin.json в корень загрузочной флешки Windows — после установки Windows ReWin запустится автоматически.",
                "ReWin — autounattend.xml", MessageBoxButton.OK, MessageBoxImage.Information);
        }

        private async Task RunApplyFlowAsync()
        {
            if (_isBusy || _loadedSnapshot == null) return;

            List<AppEntry> selApps = _applyApps.Where(a => a.IsSelected).ToList();
            List<SettingEntry> selSettings = _applySettings.Where(s => s.IsSelected).ToList();
            List<DebloatEntry> selDebloat = _applyDebloat.Where(d => d.IsSelected).ToList();
            List<DotfileEntry> selDotfiles = _applyDotfiles.Where(df => df.IsSelected).ToList();
            List<FeatureEntry> selFeatures = _applyFeatures.Where(f => f.IsSelected).ToList();

            DevEnvSnapshot dev = _loadedSnapshot.DevEnv;
            if (dev != null)
            {
                dev.RestoreGit = _chkRestoreGit.IsChecked == true;
                dev.RestoreVsCodeExtensions = _chkRestoreVscode.IsChecked == true;
                dev.RestoreUserPath = _chkRestorePath.IsChecked == true;
                dev.RestoreScoop = _chkRestoreScoop.IsChecked == true;
                dev.RestoreNpm = _chkRestoreNpm.IsChecked == true;
                dev.RestorePip = _chkRestorePip.IsChecked == true;
                dev.RestoreDotnetTools = _chkRestoreDotnet.IsChecked == true;
            }
            bool runPost = _chkRunPostCommands.IsChecked == true && _loadedSnapshot.PostCommands != null && _loadedSnapshot.PostCommands.Count > 0;

            if (selApps.Count == 0 && selSettings.Count == 0 && selDebloat.Count == 0 &&
                selDotfiles.Count == 0 && selFeatures.Count == 0 && !runPost &&
                (dev == null || !dev.HasAnyData))
            {
                MessageBox.Show("Всё уже совпадает или ничего не выбрано.", "ReWin", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            if (!_isAdmin && !_startupAuto)
            {
                MessageBoxResult r = MessageBox.Show(
                    "Рекомендуется запуск с правами администратора — тогда установщики, компоненты WSL/Sandbox и точка восстановления пройдут полностью тихо.\n\nПерезапустить как Администратор?",
                    "Права администратора", MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
                if (r == MessageBoxResult.Cancel) return;
                if (r == MessageBoxResult.Yes) { ElevateCurrent(); return; }
            }

            _isBusy = true;
            _cts = new CancellationTokenSource();
            _applyRunBtn.IsEnabled = false;
            _applyCancelBtn.Visibility = Visibility.Visible;

            ApplyOptions opts = new ApplyOptions
            {
                WingetAvailable = _wingetAvailable,
                SkipInstalled = _chkSkipInstalled.IsChecked == true,
                CreateRestorePoint = _chkRestorePoint.IsChecked == true,
                RunPostCommands = runPost,
                SnapshotPathForResume = _loadedSnapshotPath,
                ExistingCheckpoint = _activeResumeCheckpoint
            };

            try
            {
                ApplySummary sum = await _engine.ApplyFullSnapshotAsync(
                    selApps,
                    selSettings,
                    selDebloat,
                    selDotfiles,
                    selFeatures,
                    dev,
                    _loadedSnapshot.PostCommands,
                    opts,
                    delegate(double pct, string status)
                    {
                        Dispatcher.BeginInvoke(new Action(delegate
                        {
                            _applyProgressBar.Value = pct;
                            _applyFooterStatus.Text = status;
                        }));
                    },
                    _cts.Token);

                _activeResumeCheckpoint = null;
                UpdateBackupButtonState();

                if (!_startupAuto)
                {
                    string msg = string.Format(
                        "Готово!\n\nПрограмм: +{0} (пропущено {1}, ошибок {2})\nНастроек: {3}\nДеблоат (удалено): {4}\nКонфигов (dotfiles): {5}\nКомпонентов Windows: {6}\nСреда разработки: {7}",
                        sum.AppsInstalled, sum.AppsSkipped, sum.AppsFailed, sum.SettingsApplied,
                        sum.DebloatRemoved, sum.DotfilesRestored, sum.FeaturesApplied, sum.DevItemsRestored);
                    if (sum.PostCommandsRun > 0) msg += "\nPost-команд выполнено: " + sum.PostCommandsRun;
                    if (sum.RestorePointCreated) msg += "\n✓ Точка восстановления Windows создана";

                    if (sum.RebootNeeded > 0)
                    {
                        msg += "\n\nДля завершения установки требуется перезагрузка Windows.";
                        if (sum.AppsFailed > 0 && !string.IsNullOrWhiteSpace(_loadedSnapshotPath))
                        {
                            MessageBoxResult rb = MessageBox.Show(
                                msg + "\n\nЗарегистрировать автопродолжение ReWin (RunOnce) после перезагрузки?",
                                "ReWin — Перезагрузка", MessageBoxButton.YesNo, MessageBoxImage.Question);
                            if (rb == MessageBoxResult.Yes)
                            {
                                ResumeManager.RegisterRunOnce(Process.GetCurrentProcess().MainModule.FileName, _logger);
                            }
                        }
                        else
                        {
                            MessageBox.Show(msg, "ReWin — Итоги", MessageBoxButton.OK, MessageBoxImage.Information);
                        }
                    }
                    else
                    {
                        MessageBox.Show(msg, "ReWin — Итоги", MessageBoxButton.OK, sum.AppsFailed > 0 ? MessageBoxImage.Warning : MessageBoxImage.Information);
                    }
                }
            }
            finally
            {
                _isBusy = false;
                _applyRunBtn.IsEnabled = true;
                _applyCancelBtn.Visibility = Visibility.Collapsed;
                if (_cts != null) { _cts.Dispose(); _cts = null; }
            }
        }

        private void ElevateCurrent()
        {
            string args = "";
            if (!string.IsNullOrWhiteSpace(_loadedSnapshotPath) && File.Exists(_loadedSnapshotPath))
                args = "apply \"" + _loadedSnapshotPath + "\"";
            if (SystemInspector.RestartAsAdmin(args)) Close();
        }

        private void OnWindowDragOver(object sender, DragEventArgs e)
        {
            if (e.Data.GetDataPresent(DataFormats.FileDrop))
            {
                string[] files = (string[])e.Data.GetData(DataFormats.FileDrop);
                if (files != null && files.Length > 0 && files[0].EndsWith(".json", StringComparison.OrdinalIgnoreCase))
                {
                    e.Effects = DragDropEffects.Copy;
                    e.Handled = true;
                    return;
                }
            }
            e.Effects = DragDropEffects.None;
            e.Handled = true;
        }

        private async void OnWindowDrop(object sender, DragEventArgs e)
        {
            if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return;
            string[] files = (string[])e.Data.GetData(DataFormats.FileDrop);
            if (files != null && files.Length > 0 && files[0].EndsWith(".json", StringComparison.OrdinalIgnoreCase))
            {
                SwitchMode("apply");
                await LoadSnapshotIntoApplyAsync(files[0]);
            }
        }

        private void AppendLog(LogLine line)
        {
            Action a = delegate
            {
                if (_logBox == null) return;
                Paragraph p = new Paragraph { Margin = new Thickness(0, 1, 0, 1) };
                Run r = new Run(line.Formatted);
                if (line.Level == LogLevel.Ok) r.Foreground = (Brush)FindResource("Green");
                else if (line.Level == LogLevel.Warn) r.Foreground = (Brush)FindResource("Amber");
                else if (line.Level == LogLevel.Error) r.Foreground = (Brush)FindResource("Red");
                else r.Foreground = (Brush)FindResource("TextSecondary");
                p.Inlines.Add(r);
                _logBox.Document.Blocks.Add(p);
                _logBox.ScrollToEnd();
            };
            if (Dispatcher.CheckAccess()) a();
            else Dispatcher.BeginInvoke(a);
        }

        public void SaveVisualScreenshot(string pngPath)
        {
            UpdateLayout();
            FrameworkElement fe = Content as FrameworkElement;
            if (fe == null) return;
            int w = Math.Max(1, (int)Math.Round(fe.ActualWidth));
            int h = Math.Max(1, (int)Math.Round(fe.ActualHeight));
            RenderTargetBitmap rtb = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
            rtb.Render(fe);
            PngBitmapEncoder enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(rtb));
            string dir = Path.GetDirectoryName(pngPath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            using (FileStream fs = File.Create(pngPath)) enc.Save(fs);
        }
    }
}
