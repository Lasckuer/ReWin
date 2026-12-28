using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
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

        // Apply mode data
        private ReWinSnapshot _loadedSnapshot;
        private string _loadedSnapshotPath;
        private readonly ObservableCollection<AppEntry> _applyApps = new ObservableCollection<AppEntry>();
        private readonly ObservableCollection<SettingEntry> _applySettings = new ObservableCollection<SettingEntry>();

        // Top chrome
        private Button _tabCaptureBtn;
        private Button _tabApplyBtn;
        private Border _adminPill;
        private TextBlock _adminPillText;
        private Border _wingetPill;
        private TextBlock _wingetPillText;
        private Button _logToggleBtn;

        // Views
        private Grid _captureRoot;
        private Border _captureHero;
        private Grid _captureResults;
        private Button _scanBtn;
        private TextBlock _scanHintText;
        private TextBox _captureSearchBox;
        private TextBox _customNameBox;
        private TextBox _customUrlBox;
        private TextBlock _captureAppsCount;
        private TextBlock _captureSettingsCount;
        private TextBlock _captureDevText;
        private TextBlock _captureFooterSummary;
        private Button _saveSnapshotBtn;

        private Grid _applyRoot;
        private Border _applyDropzone;
        private Grid _applyWorkspace;
        private TextBlock _applyMetaTitle;
        private TextBlock _applyMetaSub;
        private TextBlock _applyAppsHeader;
        private TextBlock _applySettingsHeader;
        private CheckBox _chkSkipInstalled;
        private CheckBox _chkRestoreGit;
        private CheckBox _chkRestoreVscode;
        private CheckBox _chkRestorePath;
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

        public MainWindow(string startupMode, string startupFile, bool startupAuto)
        {
            _startupMode = startupMode;
            _startupFile = startupFile;
            _startupAuto = startupAuto;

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
            Width = 1040;
            Height = 700;
            MinWidth = 880;
            MinHeight = 580;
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

            // Auto-load snapshot if passed via CLI or sitting right next to ReWin.exe
            string candidate = _startupFile;
            if (string.IsNullOrWhiteSpace(candidate))
            {
                string[] adjacent = Directory.GetFiles(AppDomain.CurrentDomain.BaseDirectory, "*.rewin.json");
                if (adjacent.Length > 0) candidate = adjacent[0];
            }

            if (!string.IsNullOrWhiteSpace(candidate) && File.Exists(candidate))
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
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(60) }); // Minimal top bar
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) }); // Active view
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Collapsible log drawer

            // TOP BAR
            Border topBar = BuildTopBar();
            Grid.SetRow(topBar, 0);
            root.Children.Add(topBar);

            // MAIN VIEW HOST
            Grid host = new Grid { Margin = new Thickness(24, 14, 24, 18) };
            Grid.SetRow(host, 1);

            _captureRoot = BuildCaptureView();
            _applyRoot = BuildApplyView();
            host.Children.Add(_captureRoot);
            host.Children.Add(_applyRoot);
            root.Children.Add(host);

            // COLLAPSIBLE LOG DRAWER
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

            // Left: Minimal Brand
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

            // Center: Segmented Navigation Pill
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

            // Right: Compact Status + Log toggle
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

            // Hero State (before scan)
            _captureHero = new Border
            {
                Background = (Brush)FindResource("BgSurface"),
                BorderBrush = (Brush)FindResource("BorderLine"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(16),
                Padding = new Thickness(44, 48, 44, 48),
                MaxWidth = 620,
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
                Text = "ReWin просканирует установленные программы, настройки Проводника, тему, панель задач, скорость и акселерацию мыши, схему питания, Git-профиль и расширения VS Code — и сохранит всё в один переносимый .rewin.json файл.",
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

            // Results State (after scan)
            _captureResults = new Grid { Visibility = Visibility.Collapsed };
            _captureResults.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            _captureResults.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            Grid cols = new Grid();
            cols.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.15, GridUnitType.Star) });
            cols.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(16) });
            cols.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            // Left Card: Captured Apps + Quick Add URL/GitHub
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

            // Inline "+ Add custom URL / GitHub" strip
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
            addG.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(120) });
            addG.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(6) });
            addG.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            addG.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(6) });
            addG.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            _customNameBox = new TextBox { Style = (Style)FindResource("CleanInput"), Padding = new Thickness(8, 5, 8, 5), FontSize = 11.5, Text = "", ToolTip = "Название программы" };
            _customUrlBox = new TextBox { Style = (Style)FindResource("CleanInput"), Padding = new Thickness(8, 5, 8, 5), FontSize = 11.5, Text = "", ToolTip = "Прямая ссылка (.exe/.msi/.zip) или GitHub owner/repo" };
            Button addBtn = new Button { Content = "+ Добавить URL / GitHub", Style = (Style)FindResource("SubtleBtn"), Padding = new Thickness(10, 5, 10, 5), FontSize = 11.5 };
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

            // Right Card: Captured Windows Settings + DevEnv
            Border setCard = MakeSectionCard();
            Grid setGrid = new Grid();
            setGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            setGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            setGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            _captureSettingsCount = new TextBlock { Text = "Настройки Windows", FontSize = 14, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 10) };
            Grid.SetRow(_captureSettingsCount, 0);
            setGrid.Children.Add(_captureSettingsCount);

            ScrollViewer capSetScroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            capSetScroll.Content = new ItemsControl { ItemsSource = _captureSettings, ItemTemplate = CreateSettingTemplate() };
            Grid.SetRow(capSetScroll, 1);
            setGrid.Children.Add(capSetScroll);

            Border devBox = new Border
            {
                Background = (Brush)FindResource("BgCanvas"),
                BorderBrush = (Brush)FindResource("BorderLine"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(9),
                Padding = new Thickness(12, 9, 12, 9),
                Margin = new Thickness(0, 10, 0, 0)
            };
            _captureDevText = new TextBlock { FontSize = 11.5, Foreground = (Brush)FindResource("TextSecondary"), TextWrapping = TextWrapping.Wrap };
            devBox.Child = _captureDevText;
            Grid.SetRow(devBox, 2);
            setGrid.Children.Add(devBox);

            setCard.Child = setGrid;
            Grid.SetColumn(setCard, 2);
            cols.Children.Add(setCard);

            Grid.SetRow(cols, 0);
            _captureResults.Children.Add(cols);

            // Capture Footer Bar
            Grid foot = new Grid { Margin = new Thickness(0, 14, 0, 0) };
            foot.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            foot.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            _captureFooterSummary = new TextBlock { FontSize = 13, Foreground = (Brush)FindResource("TextSecondary"), VerticalAlignment = VerticalAlignment.Center };
            StackPanel footBtns = new StackPanel { Orientation = Orientation.Horizontal };
            Button rescanBtn = new Button { Content = "Пересканировать", Style = (Style)FindResource("SubtleBtn"), Margin = new Thickness(0, 0, 8, 0) };
            rescanBtn.Click += async delegate { await RunCaptureScanAsync(); };
            _saveSnapshotBtn = new Button { Content = "Сохранить снимок (.rewin.json)", Style = (Style)FindResource("PrimaryBtn") };
            _saveSnapshotBtn.Click += OnSaveSnapshotClick;
            footBtns.Children.Add(rescanBtn);
            footBtns.Children.Add(_saveSnapshotBtn);

            Grid.SetColumn(_captureFooterSummary, 0);
            Grid.SetColumn(footBtns, 1);
            foot.Children.Add(_captureFooterSummary);
            foot.Children.Add(footBtns);
            Grid.SetRow(foot, 1);
            _captureResults.Children.Add(foot);

            g.Children.Add(_captureResults);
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
                Padding = new Thickness(40, 44, 40, 40),
                MaxWidth = 680,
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
                Text = "ReWin сравнит снимок с этой Windows, покажет отличия и в 1 клик восстановит программы и настройки.",
                FontSize = 13,
                Foreground = (Brush)FindResource("TextSecondary"),
                TextAlignment = TextAlignment.Center,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 22)
            });

            Button pickBtn = new Button
            {
                Content = "Выбрать файл снимка...",
                Style = (Style)FindResource("PrimaryBtn"),
                Padding = new Thickness(24, 11, 24, 11),
                HorizontalAlignment = HorizontalAlignment.Center
            };
            pickBtn.Click += OnPickSnapshotFileClick;
            dzSp.Children.Add(pickBtn);

            // Divider + Quick Presets
            dzSp.Children.Add(new TextBlock
            {
                Text = "или начни с готового пресета для чистой Windows",
                FontSize = 11.5,
                Foreground = (Brush)FindResource("TextMuted"),
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 26, 0, 12)
            });

            StackPanel presetRow = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
            presetRow.Children.Add(MakePresetButton("Базовый", "base"));
            presetRow.Children.Add(MakePresetButton("Игровой", "gaming"));
            presetRow.Children.Add(MakePresetButton("Разработка", "dev"));
            dzSp.Children.Add(presetRow);

            _applyDropzone.Child = dzSp;
            g.Children.Add(_applyDropzone);

            // Workspace State (Diff & Install)
            _applyWorkspace = new Grid { Visibility = Visibility.Collapsed };
            _applyWorkspace.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Snapshot header
            _applyWorkspace.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) }); // 2-col Diff
            _applyWorkspace.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Action bar

            // Snapshot meta header
            Grid meta = new Grid { Margin = new Thickness(0, 0, 0, 12) };
            meta.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            meta.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            StackPanel metaLeft = new StackPanel();
            _applyMetaTitle = new TextBlock { FontSize = 16, FontWeight = FontWeights.SemiBold, Foreground = (Brush)FindResource("TextPrimary") };
            _applyMetaSub = new TextBlock { FontSize = 12, Foreground = (Brush)FindResource("TextMuted"), Margin = new Thickness(0, 2, 0, 0) };
            metaLeft.Children.Add(_applyMetaTitle);
            metaLeft.Children.Add(_applyMetaSub);

            StackPanel metaRight = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            _chkSkipInstalled = new CheckBox { Content = "Пропускать установленные", IsChecked = true, Margin = new Thickness(0, 0, 12, 0) };
            Button otherFileBtn = new Button { Content = "Другой файл", Style = (Style)FindResource("SubtleBtn") };
            otherFileBtn.Click += OnPickSnapshotFileClick;
            metaRight.Children.Add(_chkSkipInstalled);
            metaRight.Children.Add(otherFileBtn);

            Grid.SetColumn(metaLeft, 0);
            Grid.SetColumn(metaRight, 1);
            meta.Children.Add(metaLeft);
            meta.Children.Add(metaRight);
            Grid.SetRow(meta, 0);
            _applyWorkspace.Children.Add(meta);

            // 2-Column Diff Area
            Grid diffCols = new Grid();
            diffCols.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.15, GridUnitType.Star) });
            diffCols.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(16) });
            diffCols.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            Border appCol = MakeSectionCard();
            Grid appColG = new Grid();
            appColG.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            appColG.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            _applyAppsHeader = new TextBlock { Text = "Программы", FontSize = 13.5, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 10) };
            Grid.SetRow(_applyAppsHeader, 0);
            appColG.Children.Add(_applyAppsHeader);
            ScrollViewer appScroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            appScroll.Content = new ItemsControl { ItemsSource = _applyApps, ItemTemplate = CreateCompactAppTemplate() };
            Grid.SetRow(appScroll, 1);
            appColG.Children.Add(appScroll);
            appCol.Child = appColG;
            Grid.SetColumn(appCol, 0);
            diffCols.Children.Add(appCol);

            Border setCol = MakeSectionCard();
            Grid setColG = new Grid();
            setColG.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            setColG.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            setColG.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            _applySettingsHeader = new TextBlock { Text = "Настройки Windows (Diff)", FontSize = 13.5, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 10) };
            Grid.SetRow(_applySettingsHeader, 0);
            setColG.Children.Add(_applySettingsHeader);
            ScrollViewer setScroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            setScroll.Content = new ItemsControl { ItemsSource = _applySettings, ItemTemplate = CreateSettingTemplate() };
            Grid.SetRow(setScroll, 1);
            setColG.Children.Add(setScroll);

            _applyDevCard = new Border
            {
                Background = (Brush)FindResource("BgCanvas"),
                BorderBrush = (Brush)FindResource("BorderLine"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(9),
                Padding = new Thickness(12, 9, 12, 9),
                Margin = new Thickness(0, 10, 0, 0),
                Visibility = Visibility.Collapsed
            };
            StackPanel devSp = new StackPanel();
            _chkRestoreGit = new CheckBox { Margin = new Thickness(0, 0, 0, 4) };
            _chkRestoreVscode = new CheckBox { Margin = new Thickness(0, 0, 0, 4) };
            _chkRestorePath = new CheckBox();
            devSp.Children.Add(_chkRestoreGit);
            devSp.Children.Add(_chkRestoreVscode);
            devSp.Children.Add(_chkRestorePath);
            _applyDevCard.Child = devSp;
            Grid.SetRow(_applyDevCard, 2);
            setColG.Children.Add(_applyDevCard);

            setCol.Child = setColG;
            Grid.SetColumn(setCol, 2);
            diffCols.Children.Add(setCol);

            Grid.SetRow(diffCols, 1);
            _applyWorkspace.Children.Add(diffCols);

            // Bottom Apply Bar
            Grid foot = new Grid { Margin = new Thickness(0, 14, 0, 0) };
            foot.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            foot.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            StackPanel progSp = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 20, 0) };
            _applyFooterStatus = new TextBlock { Text = "Готово к применению", FontSize = 12.5, Foreground = (Brush)FindResource("TextSecondary"), Margin = new Thickness(0, 0, 0, 6) };
            _applyProgressBar = new ProgressBar { Minimum = 0, Maximum = 100, Value = 0 };
            progSp.Children.Add(_applyFooterStatus);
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
            return g;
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
                <TextBlock Text=""{Binding DiffText}"" FontSize=""11"" Foreground=""#94A3B8"" Margin=""0,1,8,0""/>
            </StackPanel>
            <Border Grid.Column=""2"" Background=""#1A2130"" CornerRadius=""5"" Padding=""7,3"" VerticalAlignment=""Center"">
                <TextBlock Text=""{Binding MatchBadge}"" FontSize=""10.5"" FontWeight=""Medium"" Foreground=""{Binding MatchBrush}""/>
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

        public async Task RunCaptureScanAsync()
        {
            if (_isBusy) return;
            _isBusy = true;
            _scanBtn.IsEnabled = false;
            _scanBtn.Content = "Сканирование системы...";
            _scanHintText.Text = "Читаем установленные программы, реестр Windows и среду разработки...";

            try
            {
                List<AppEntry> apps = await SystemInspector.CaptureInstalledAppsAsync(_presets, _logger, CancellationToken.None);
                List<SettingEntry> settings = await Task.Run(delegate { return SettingsEngine.CaptureCurrentSettings(); });
                DevEnvSnapshot dev = await Task.Run(delegate { return DevEnvEngine.Capture(); });

                _capturedSnapshot = new ReWinSnapshot
                {
                    ProfileName = "Снимок " + Environment.MachineName,
                    CapturedAt = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ"),
                    MachineName = Environment.MachineName,
                    WindowsVersion = Environment.OSVersion.VersionString,
                    Apps = apps,
                    Settings = settings,
                    DevEnv = dev
                };

                _captureApps.Clear();
                for (int i = 0; i < apps.Count; i++)
                {
                    apps[i].PropertyChanged += delegate { UpdateCaptureFooter(); };
                    _captureApps.Add(apps[i]);
                }

                _captureSettings.Clear();
                for (int i = 0; i < settings.Count; i++)
                {
                    settings[i].PropertyChanged += delegate { UpdateCaptureFooter(); };
                    _captureSettings.Add(settings[i]);
                }

                List<string> devParts = new List<string>();
                if (!string.IsNullOrWhiteSpace(dev.GitUserName) || !string.IsNullOrWhiteSpace(dev.GitUserEmail))
                    devParts.Add("Git: " + dev.GitUserName + " <" + dev.GitUserEmail + ">");
                if (dev.VsCodeExtensions.Count > 0)
                    devParts.Add("VS Code: " + dev.VsCodeExtensions.Count + " расш.");
                if (dev.UserPathEntries.Count > 0)
                    devParts.Add("PATH: " + dev.UserPathEntries.Count + " путей");
                _captureDevText.Text = devParts.Count > 0
                    ? "Среда разработки (включится в снимок): " + string.Join("  ·  ", devParts.ToArray())
                    : "Среда разработки: Git / VS Code не обнаружены.";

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
            _captureAppsCount.Text = string.Format("Программы ({0} / {1})", aSel, _captureApps.Count);
            _captureSettingsCount.Text = string.Format("Настройки Windows ({0} / {1})", sSel, _captureSettings.Count);
            _captureFooterSummary.Text = string.Format("В снимок попадёт: {0} программ, {1} настроек", aSel, sSel);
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

            ReWinSnapshot toSave = new ReWinSnapshot
            {
                ProfileName = _capturedSnapshot.ProfileName,
                CapturedAt = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ"),
                MachineName = Environment.MachineName,
                WindowsVersion = Environment.OSVersion.VersionString,
                Apps = _captureApps.Where(a => a.IsSelected).ToList(),
                Settings = _captureSettings.Where(s => s.IsSelected).ToList(),
                DevEnv = _capturedSnapshot.DevEnv
            };

            JsonCodec.SaveSnapshot(dlg.FileName, toSave);
            _logger.Ok("Снимок сохранён: " + dlg.FileName);
            MessageBox.Show(
                "Снимок успешно сохранён!\n\nПоложите этот файл рядом с ReWin.exe на флешку — на новой чистой Windows программа подхватит его автоматически.",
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
                new SettingEntry { Key = "system.ads_off", Name = "Советы и реклама Windows", Category = "Система", Value = "true", ValueDisplay = "Отключены", NeedsExplorerRestart = true }
            };
            if (profileKey == "gaming")
            {
                idealSettings.Add(new SettingEntry { Key = "input.mouse_accel", Name = "Акселерация мыши (точность)", Category = "Ввод", Value = "false", ValueDisplay = "Выключена" });
                idealSettings.Add(new SettingEntry { Key = "system.game_mode", Name = "Игровой режим Windows", Category = "Система", Value = "true", ValueDisplay = "Включён" });
            }
            if (profileKey == "dev")
            {
                idealSettings.Add(new SettingEntry { Key = "explorer.show_hidden", Name = "Скрытые файлы и папки", Category = "Проводник", Value = "true", ValueDisplay = "Показаны", NeedsExplorerRestart = true });
                idealSettings.Add(new SettingEntry { Key = "system.long_paths", Name = "Длинные пути (> 260 символов)", Category = "Система", Value = "true", ValueDisplay = "Включены", RequiresAdmin = true });
            }

            ReWinSnapshot snap = new ReWinSnapshot
            {
                ProfileName = "Пресет: " + title,
                MachineName = "Встроенный пресет",
                Apps = picked,
                Settings = idealSettings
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

            await Task.Run(delegate { SettingsEngine.ComputeDiffAgainstCurrent(snap.Settings); });
            _applySettings.Clear();
            int diffs = 0;
            for (int i = 0; i < snap.Settings.Count; i++)
            {
                if (!snap.Settings[i].MatchesCurrent) diffs++;
                _applySettings.Add(snap.Settings[i]);
            }

            _applyMetaTitle.Text = snap.ProfileName ?? sourceLabel;
            _applyMetaSub.Text = string.Format("{0}  ·  {1} программ ({2} уже есть)  ·  {3} отличий в настройках",
                sourceLabel, snap.Apps.Count, alreadyInst, diffs);

            _applyAppsHeader.Text = string.Format("Программы ({0} к установке, {1} уже есть)", snap.Apps.Count - alreadyInst, alreadyInst);
            _applySettingsHeader.Text = string.Format("Настройки Windows ({0} изменится из {1})", diffs, snap.Settings.Count);

            if (snap.DevEnv != null && snap.DevEnv.HasAnyData)
            {
                _applyDevCard.Visibility = Visibility.Visible;
                bool hasGit = !string.IsNullOrWhiteSpace(snap.DevEnv.GitUserName) || !string.IsNullOrWhiteSpace(snap.DevEnv.GitUserEmail);
                _chkRestoreGit.Visibility = hasGit ? Visibility.Visible : Visibility.Collapsed;
                _chkRestoreGit.IsChecked = hasGit;
                _chkRestoreGit.Content = "Восстановить Git (" + snap.DevEnv.GitUserName + " <" + snap.DevEnv.GitUserEmail + ">)";

                bool hasVsc = snap.DevEnv.VsCodeExtensions != null && snap.DevEnv.VsCodeExtensions.Count > 0;
                _chkRestoreVscode.Visibility = hasVsc ? Visibility.Visible : Visibility.Collapsed;
                _chkRestoreVscode.IsChecked = hasVsc;
                _chkRestoreVscode.Content = string.Format("Установить расширения VS Code ({0})", hasVsc ? snap.DevEnv.VsCodeExtensions.Count : 0);

                bool hasPath = snap.DevEnv.UserPathEntries != null && snap.DevEnv.UserPathEntries.Count > 0;
                _chkRestorePath.Visibility = hasPath ? Visibility.Visible : Visibility.Collapsed;
                _chkRestorePath.IsChecked = hasPath;
                _chkRestorePath.Content = string.Format("Восстановить User PATH ({0} путей)", hasPath ? snap.DevEnv.UserPathEntries.Count : 0);
            }
            else
            {
                _applyDevCard.Visibility = Visibility.Collapsed;
            }

            _applyDropzone.Visibility = Visibility.Collapsed;
            _applyWorkspace.Visibility = Visibility.Visible;
            _applyFooterStatus.Text = "Готово к применению · перед изменением настроек создастся авто-бэкап";
            _applyProgressBar.Value = 0;
        }

        private async Task RunApplyFlowAsync()
        {
            if (_isBusy || _loadedSnapshot == null) return;

            List<AppEntry> selApps = _applyApps.Where(a => a.IsSelected).ToList();
            List<SettingEntry> selSettings = _applySettings.Where(s => s.IsSelected).ToList();
            DevEnvSnapshot dev = _loadedSnapshot.DevEnv;
            if (dev != null)
            {
                dev.RestoreGit = _chkRestoreGit.IsChecked == true;
                dev.RestoreVsCodeExtensions = _chkRestoreVscode.IsChecked == true;
                dev.RestoreUserPath = _chkRestorePath.IsChecked == true;
            }

            if (selApps.Count == 0 && selSettings.Count == 0 && (dev == null || !dev.HasAnyData))
            {
                MessageBox.Show("Всё уже совпадает или ничего не выбрано.", "ReWin", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            if (!_isAdmin && !_startupAuto)
            {
                MessageBoxResult r = MessageBox.Show(
                    "Рекомендуется запуск с правами администратора — тогда установщики пройдут полностью тихо без окон UAC.\n\nПерезапустить как Администратор?",
                    "Права администратора", MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
                if (r == MessageBoxResult.Cancel) return;
                if (r == MessageBoxResult.Yes) { ElevateCurrent(); return; }
            }

            _isBusy = true;
            _cts = new CancellationTokenSource();
            _applyRunBtn.IsEnabled = false;
            _applyCancelBtn.Visibility = Visibility.Visible;

            try
            {
                ApplySummary sum = await _engine.ApplySnapshotAsync(
                    selApps,
                    selSettings,
                    dev,
                    _wingetAvailable,
                    _chkSkipInstalled.IsChecked == true,
                    delegate(double pct, string status)
                    {
                        Dispatcher.BeginInvoke(new Action(delegate
                        {
                            _applyProgressBar.Value = pct;
                            _applyFooterStatus.Text = status;
                        }));
                    },
                    _cts.Token);

                if (!_startupAuto)
                {
                    string msg = string.Format(
                        "Готово!\n\nПрограмм установлено: {0}\nПропущено: {1}\nОшибок: {2}\nНастроек применено: {3}\nСреда (Git/VS Code/PATH): {4}",
                        sum.AppsInstalled, sum.AppsSkipped, sum.AppsFailed, sum.SettingsApplied, sum.DevItemsRestored);
                    if (sum.RebootNeeded > 0) msg += "\n\nДля части программ рекомендуется перезагрузка.";
                    MessageBox.Show(msg, "ReWin — Итоги", MessageBoxButton.OK, sum.AppsFailed > 0 ? MessageBoxImage.Warning : MessageBoxImage.Information);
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

        /// <summary>
        /// Renders the live WPF window visual into a crisp PNG (used for automated visual verification & README showcase).
        /// </summary>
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
