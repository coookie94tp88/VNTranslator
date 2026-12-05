using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using VNTranslator.Models;
using VNTranslator.Native;
using VNTranslator.Services;

namespace VNTranslator.UI
{
    public class ControlPanelWindow : Window
    {
        private const int HOTKEY_CLICK_THROUGH = 9001;
        private const int HOTKEY_TRANSLATE_NOW = 9002;
        private const int HOTKEY_TOGGLE_MONITOR = 9003;
        private const int HOTKEY_SELECT_REGION = 9004;
        private const int HOTKEY_TOGGLE_OVERLAY = 9005;
        private const int HOTKEY_CLICK_THROUGH_ALT = 9006;

        private const uint VK_F8 = 0x77;
        private const uint VK_F9 = 0x78;
        private const uint VK_F10 = 0x79;
        private const uint VK_F11 = 0x7A;
        private const uint VK_F12 = 0x7B;
        private const uint VK_L = 0x4C;

        private readonly string _configPath;
        private readonly AppConfig _config;
        private readonly ScreenCaptureService _capture;
        private readonly ImageChangeDetector _detector;
        private readonly WinRtOcrService _ocr;
        private readonly LlmTranslatorService _llm;
        private readonly TranslationCoordinator _coordinator;
        private readonly GlobalHotkeyService _globalHotkeys;
        private readonly OverlayWindow _overlay;
        private readonly RegionPreviewWindow _regionPreview;

        private System.Windows.Forms.NotifyIcon _trayIcon;
        private HwndSource _hwndSource;
        private bool _suppressUiEvents;
        private bool _isExiting;

        // Top action buttons
        private Button _btnMonitor;
        private Button _btnClickThrough;
        private Button _btnToggleOverlay;
        private CheckBox _chkShowRegionFrame;

        // Live tab controls
        private TextBlock _lblStatus;
        private TextBlock _lblCaptureGuard;
        private TextBlock _lblRegionInfo;
        private TextBox _txtLastSource;
        private TextBox _txtLastTranslation;
        private TextBox _txtHistoryLog;

        // API & OCR tab controls
        private ComboBox _cmbPreset;
        private ComboBox _cmbProvider;
        private TextBox _txtBaseUrl;
        private PasswordBox _pwdApiKey;
        private TextBox _txtApiKeyPlain;
        private CheckBox _chkShowApiKey;
        private TextBox _txtModel;
        private TextBlock _lblNoApiHint;
        private Button _btnInstallOffline;
        private ComboBox _cmbOcrMode;
        private ComboBox _cmbSourceLang;
        private ComboBox _cmbTargetLang;
        private CheckBox _chkUpscaleOcr;
        private CheckBox _chkCleanJaSpaces;
        private TextBox _txtPollMs;
        private TextBox _txtStabilityMs;
        private TextBox _txtDiffThreshold;
        private TextBox _txtHistoryCount;
        private TextBox _txtGlossary;
        private TextBox _txtSystemPrompt;

        // Appearance tab controls
        private Slider _sldOpacity;
        private TextBlock _lblOpacityVal;
        private TextBox _txtBgColor;
        private TextBox _txtTextColor;
        private TextBox _txtOutlineColor;
        private CheckBox _chkOutline;
        private Slider _sldOutlineThick;
        private ComboBox _cmbFontFamily;
        private Slider _sldFontSize;
        private TextBlock _lblFontSizeVal;
        private ComboBox _cmbAlignment;
        private CheckBox _chkShowSourceInOverlay;
        private CheckBox _chkFallbackHide;

        // Theme brushes
        private static readonly SolidColorBrush BgWindow = new SolidColorBrush(System.Windows.Media.Color.FromRgb(15, 23, 42));
        private static readonly SolidColorBrush BgCard = new SolidColorBrush(System.Windows.Media.Color.FromRgb(30, 41, 59));
        private static readonly SolidColorBrush BgInput = new SolidColorBrush(System.Windows.Media.Color.FromRgb(17, 24, 39));
        private static readonly SolidColorBrush BorderSubtle = new SolidColorBrush(System.Windows.Media.Color.FromRgb(51, 65, 85));
        private static readonly SolidColorBrush TextPrimary = new SolidColorBrush(System.Windows.Media.Color.FromRgb(241, 245, 249));
        private static readonly SolidColorBrush TextMuted = new SolidColorBrush(System.Windows.Media.Color.FromRgb(148, 163, 184));
        private static readonly SolidColorBrush AccentCyan = new SolidColorBrush(System.Windows.Media.Color.FromRgb(14, 165, 233));
        private static readonly SolidColorBrush AccentGreen = new SolidColorBrush(System.Windows.Media.Color.FromRgb(16, 185, 129));
        private static readonly SolidColorBrush AccentAmber = new SolidColorBrush(System.Windows.Media.Color.FromRgb(245, 158, 11));
        private static readonly SolidColorBrush AccentRose = new SolidColorBrush(System.Windows.Media.Color.FromRgb(225, 29, 72));

        public ControlPanelWindow()
        {
            _configPath = AppConfig.GetDefaultConfigPath();
            _config = AppConfig.Load(_configPath);

            _capture = new ScreenCaptureService();
            _detector = new ImageChangeDetector();
            _ocr = new WinRtOcrService();
            _llm = new LlmTranslatorService();
            _coordinator = new TranslationCoordinator(_capture, _detector, _ocr, _llm);
            _coordinator.ConfigProvider = delegate { return _config; };
            _coordinator.FallbackHideOverlayAction = FallbackHideOverlay;
            _coordinator.TranslationUpdated += Coordinator_TranslationUpdated;
            _coordinator.StatusChanged += Coordinator_StatusChanged;

            _globalHotkeys = new GlobalHotkeyService(Dispatcher);
            _globalHotkeys.HotkeyTriggered += GlobalHotkeys_HotkeyTriggered;

            _overlay = new OverlayWindow();
            _overlay.RequestToggleClickThrough += delegate { ToggleClickThrough(); };
            _overlay.RequestOpenSettings += delegate { RestoreFromTray(); };
            _overlay.BoundsChangedByUser += delegate { SyncOverlayBoundsToConfig(); SaveConfigSafe(); };
            _overlay.PreviewKeyDown += Window_PreviewKeyDown;

            _regionPreview = new RegionPreviewWindow();

            Title = "VN 螢幕即時翻譯器 (LLM + 透明穿透覆蓋)";
            Width = 760;
            Height = 720;
            MinWidth = 680;
            MinHeight = 580;
            Background = BgWindow;
            Foreground = TextPrimary;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            FontFamily = new System.Windows.Media.FontFamily("Microsoft JhengHei UI");

            BuildVisualTree();
            LoadConfigIntoUi();
            InitTrayIcon();

            PreviewKeyDown += Window_PreviewKeyDown;
            SourceInitialized += ControlPanelWindow_SourceInitialized;
            Loaded += ControlPanelWindow_Loaded;
            Closing += ControlPanelWindow_Closing;
        }

        private void BuildVisualTree()
        {
            Grid root = new Grid { Margin = new Thickness(14) };
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Action toolbar
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) }); // Tabs
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Footer status bar

            // === Top Action Bar ===
            Border topBar = new Border
            {
                Background = BgCard,
                BorderBrush = BorderSubtle,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(10),
                Margin = new Thickness(0, 0, 0, 10)
            };

            WrapPanel actions = new WrapPanel { Orientation = Orientation.Horizontal };

            Button btnRegion = CreateActionButton("🎯 框選範圍 (F11)", AccentCyan);
            btnRegion.Click += delegate { SelectCaptureRegion(); };

            Button btnAlign = CreateActionButton("📐 翻譯框覆蓋至範圍", new SolidColorBrush(System.Windows.Media.Color.FromRgb(71, 85, 105)));
            btnAlign.ToolTip = "將翻譯顯示框精準對齊並覆蓋在剛才框選的遊戲對話框上方（不影響截圖辨識）";
            btnAlign.Click += delegate { AlignOverlayToCaptureRegion(); };

            _btnMonitor = CreateActionButton("▶ 開始自動監控 (F10)", AccentGreen);
            _btnMonitor.Click += delegate { ToggleAutoMonitor(); };

            Button btnNow = CreateActionButton("⚡ 立即翻譯 (F9)", new SolidColorBrush(System.Windows.Media.Color.FromRgb(99, 102, 241)));
            btnNow.Click += delegate { TriggerManualTranslate(); };

            _btnClickThrough = CreateActionButton("🖱 點擊穿透：關 (F8)", AccentAmber);
            _btnClickThrough.Click += delegate { ToggleClickThrough(); };

            _btnToggleOverlay = CreateActionButton("👁 隱藏翻譯框 (F12)", new SolidColorBrush(System.Windows.Media.Color.FromRgb(51, 65, 85)));
            _btnToggleOverlay.Click += delegate { ToggleOverlayVisibility(); };

            actions.Children.Add(btnRegion);
            actions.Children.Add(btnAlign);
            actions.Children.Add(_btnMonitor);
            actions.Children.Add(btnNow);
            actions.Children.Add(_btnClickThrough);
            actions.Children.Add(_btnToggleOverlay);

            topBar.Child = actions;
            Grid.SetRow(topBar, 0);
            root.Children.Add(topBar);

            // === Main Tabs ===
            TabControl tabs = new TabControl
            {
                Background = BgWindow,
                BorderBrush = BorderSubtle,
                Foreground = TextPrimary
            };

            tabs.Items.Add(BuildLiveTab());
            tabs.Items.Add(BuildApiAndOcrTab());
            tabs.Items.Add(BuildAppearanceTab());

            Grid.SetRow(tabs, 1);
            root.Children.Add(tabs);

            // === Footer Status Bar ===
            Border footer = new Border
            {
                Background = BgCard,
                BorderBrush = BorderSubtle,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(10, 6, 10, 6),
                Margin = new Thickness(0, 10, 0, 0)
            };

            DockPanel footerDock = new DockPanel();
            _lblCaptureGuard = new TextBlock
            {
                Text = "🛡 防截圖保護檢查中...",
                Foreground = new SolidColorBrush(System.Windows.Media.Color.FromRgb(52, 211, 153)),
                FontSize = 12,
                VerticalAlignment = VerticalAlignment.Center
            };
            DockPanel.SetDock(_lblCaptureGuard, Dock.Right);

            _lblStatus = new TextBlock
            {
                Text = "就緒。請先設定 API Key 並按 F11 框選對話範圍。",
                Foreground = TextPrimary,
                FontSize = 12,
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis
            };

            footerDock.Children.Add(_lblCaptureGuard);
            footerDock.Children.Add(_lblStatus);
            footer.Child = footerDock;
            Grid.SetRow(footer, 2);
            root.Children.Add(footer);

            Content = root;
        }

        private TabItem BuildLiveTab()
        {
            TabItem tab = new TabItem { Header = " 📺 即時監控與紀錄 " };
            Grid grid = new Grid { Margin = new Thickness(10) };
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            // Region info card
            Border regionCard = CreateCard();
            DockPanel regionDock = new DockPanel();

            StackPanel rightControls = new StackPanel { Orientation = Orientation.Horizontal };
            DockPanel.SetDock(rightControls, Dock.Right);

            _chkShowRegionFrame = new CheckBox
            {
                Content = "顯示辨識範圍紅框",
                Foreground = TextPrimary,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 10, 0)
            };
            _chkShowRegionFrame.Checked += delegate { UpdateRegionPreviewWindow(); };
            _chkShowRegionFrame.Unchecked += delegate { UpdateRegionPreviewWindow(); };

            Button btnTestOcr = CreateSmallButton("🧪 僅測試螢幕 OCR");
            btnTestOcr.Click += delegate { RunOcrOnlyTest(); };

            Button btnClearCtx = CreateSmallButton("🧹 清除上下文記憶");
            btnClearCtx.Margin = new Thickness(6, 0, 0, 0);
            btnClearCtx.Click += delegate
            {
                _llm.ClearHistory();
                _coordinator.ResetDeduplicationCache();
                SetStatus("已清除對話上下文與快取。");
            };

            rightControls.Children.Add(_chkShowRegionFrame);
            rightControls.Children.Add(btnTestOcr);
            rightControls.Children.Add(btnClearCtx);

            _lblRegionInfo = new TextBlock
            {
                Text = "辨識範圍：尚未設定（請按 F11 框選）",
                Foreground = TextPrimary,
                VerticalAlignment = VerticalAlignment.Center,
                FontSize = 13
            };

            regionDock.Children.Add(rightControls);
            regionDock.Children.Add(_lblRegionInfo);
            regionCard.Child = regionDock;
            Grid.SetRow(regionCard, 0);
            grid.Children.Add(regionCard);

            // Current Source & Translation side-by-side
            Grid currentGrid = new Grid { Margin = new Thickness(0, 10, 0, 10) };
            currentGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            currentGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(10) });
            currentGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            Border srcCard = CreateCard();
            StackPanel srcStack = new StackPanel();
            srcStack.Children.Add(CreateSectionLabel("最新 OCR 原文"));
            _txtLastSource = CreateMultilineReadOnlyBox(105);
            srcStack.Children.Add(_txtLastSource);
            srcCard.Child = srcStack;
            Grid.SetColumn(srcCard, 0);
            currentGrid.Children.Add(srcCard);

            Border trCard = CreateCard();
            StackPanel trStack = new StackPanel();
            trStack.Children.Add(CreateSectionLabel("最新 LLM 翻譯結果"));
            _txtLastTranslation = CreateMultilineReadOnlyBox(105);
            trStack.Children.Add(_txtLastTranslation);
            trCard.Child = trStack;
            Grid.SetColumn(trCard, 2);
            currentGrid.Children.Add(trCard);

            Grid.SetRow(currentGrid, 1);
            grid.Children.Add(currentGrid);

            // History log
            Border logCard = CreateCard();
            Grid logGrid = new Grid();
            logGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            logGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            DockPanel logHeader = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
            Button btnClearLog = CreateSmallButton("清空紀錄");
            DockPanel.SetDock(btnClearLog, Dock.Right);
            btnClearLog.Click += delegate { _txtHistoryLog.Clear(); };
            logHeader.Children.Add(btnClearLog);
            logHeader.Children.Add(CreateSectionLabel("翻譯歷程紀錄"));
            Grid.SetRow(logHeader, 0);
            logGrid.Children.Add(logHeader);

            _txtHistoryLog = new TextBox
            {
                IsReadOnly = true,
                TextWrapping = TextWrapping.Wrap,
                AcceptsReturn = true,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Background = BgInput,
                Foreground = TextPrimary,
                BorderBrush = BorderSubtle,
                Padding = new Thickness(8),
                FontSize = 12.5
            };
            Grid.SetRow(_txtHistoryLog, 1);
            logGrid.Children.Add(_txtHistoryLog);

            logCard.Child = logGrid;
            Grid.SetRow(logCard, 2);
            grid.Children.Add(logCard);

            tab.Content = grid;
            return tab;
        }

        private TabItem BuildApiAndOcrTab()
        {
            TabItem tab = new TabItem { Header = " 🤖 翻譯引擎 / API 與多語設定 " };
            ScrollViewer sv = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            StackPanel panel = new StackPanel { Margin = new Thickness(10) };

            // --- LLM API / No-API Card ---
            Border apiCard = CreateCard();
            StackPanel apiStack = new StackPanel();
            apiStack.Children.Add(CreateSectionLabel("翻譯引擎設定（支援免 API 免費翻譯、完全離線翻譯、以及各大 LLM API）"));

            Grid apiGrid = CreateFormGrid();
            int row = 0;

            _cmbPreset = CreateDarkComboBox(new[]
            {
                "✨ Google 免費翻譯（免 API Key，開箱即用）",
                "✨ Microsoft / Bing 免費翻譯（免 API Key）",
                "💻 本機完全離線翻譯（免網路、免 API，Argos NMT）",
                "Google Gemini（推薦 LLM：高速且支援 Vision 讀圖）",
                "OpenAI (GPT-4o-mini / GPT-4o)",
                "DeepSeek (deepseek-chat)",
                "OpenRouter (多模型聚合)",
                "Anthropic Claude",
                "Ollama / LM Studio 本地 LLM (免 API Key)",
                "自訂 OpenAI 相容 API"
            });
            _cmbPreset.SelectionChanged += PresetCombo_SelectionChanged;
            AddFormRow(apiGrid, row++, "快速預設：", _cmbPreset);

            _cmbProvider = CreateDarkComboBox(new[] { "FreeGoogle", "FreeBing", "OfflineLocal", "Gemini", "OpenAI", "Anthropic" });
            _cmbProvider.SelectionChanged += delegate { SaveUiToConfig(); UpdateProviderFieldStates(); };
            AddFormRow(apiGrid, row++, "翻譯引擎：", _cmbProvider);

            _lblNoApiHint = new TextBlock
            {
                Text = "",
                Foreground = new SolidColorBrush(System.Windows.Media.Color.FromRgb(52, 211, 153)),
                FontSize = 12,
                TextWrapping = TextWrapping.Wrap,
                Visibility = Visibility.Collapsed
            };
            AddFormRow(apiGrid, row++, "", _lblNoApiHint);

            _txtBaseUrl = CreateDarkTextBox();
            _txtBaseUrl.LostFocus += delegate { SaveUiToConfig(); };
            AddFormRow(apiGrid, row++, "API Base URL：", _txtBaseUrl);

            Grid keyGrid = new Grid();
            keyGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            keyGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            _pwdApiKey = new PasswordBox
            {
                Background = BgInput,
                Foreground = TextPrimary,
                BorderBrush = BorderSubtle,
                Padding = new Thickness(7, 5, 7, 5),
                FontSize = 13
            };
            _pwdApiKey.PasswordChanged += delegate
            {
                if (!_suppressUiEvents)
                {
                    _txtApiKeyPlain.Text = _pwdApiKey.Password;
                    SaveUiToConfig();
                }
            };
            _txtApiKeyPlain = CreateDarkTextBox();
            _txtApiKeyPlain.Visibility = Visibility.Collapsed;
            _txtApiKeyPlain.TextChanged += delegate
            {
                if (!_suppressUiEvents && _txtApiKeyPlain.Visibility == Visibility.Visible)
                {
                    _pwdApiKey.Password = _txtApiKeyPlain.Text;
                    SaveUiToConfig();
                }
            };

            _chkShowApiKey = new CheckBox
            {
                Content = "顯示",
                Foreground = TextMuted,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(8, 0, 0, 0)
            };
            _chkShowApiKey.Checked += delegate
            {
                _txtApiKeyPlain.Text = _pwdApiKey.Password;
                _pwdApiKey.Visibility = Visibility.Collapsed;
                _txtApiKeyPlain.Visibility = Visibility.Visible;
            };
            _chkShowApiKey.Unchecked += delegate
            {
                _pwdApiKey.Password = _txtApiKeyPlain.Text;
                _txtApiKeyPlain.Visibility = Visibility.Collapsed;
                _pwdApiKey.Visibility = Visibility.Visible;
            };

            Grid.SetColumn(_pwdApiKey, 0);
            Grid.SetColumn(_txtApiKeyPlain, 0);
            Grid.SetColumn(_chkShowApiKey, 1);
            keyGrid.Children.Add(_pwdApiKey);
            keyGrid.Children.Add(_txtApiKeyPlain);
            keyGrid.Children.Add(_chkShowApiKey);
            AddFormRow(apiGrid, row++, "API Key：", keyGrid);

            Grid modelRow = new Grid();
            modelRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            modelRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            modelRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            _txtModel = CreateDarkTextBox();
            _txtModel.LostFocus += delegate { SaveUiToConfig(); };
            Button btnTestApi = CreateSmallButton("🔌 測試翻譯");
            btnTestApi.Margin = new Thickness(8, 0, 0, 0);
            btnTestApi.Click += delegate { RunApiTest(); };

            _btnInstallOffline = CreateSmallButton("📦 安裝離線翻譯模型");
            _btnInstallOffline.Margin = new Thickness(6, 0, 0, 0);
            _btnInstallOffline.Background = new SolidColorBrush(System.Windows.Media.Color.FromRgb(14, 116, 144));
            _btnInstallOffline.Visibility = Visibility.Collapsed;
            _btnInstallOffline.Click += delegate { LaunchOfflineModelInstaller(); };

            Grid.SetColumn(_txtModel, 0);
            Grid.SetColumn(btnTestApi, 1);
            Grid.SetColumn(_btnInstallOffline, 2);
            modelRow.Children.Add(_txtModel);
            modelRow.Children.Add(btnTestApi);
            modelRow.Children.Add(_btnInstallOffline);
            AddFormRow(apiGrid, row++, "模型名稱 (Model)：", modelRow);

            apiStack.Children.Add(apiGrid);
            apiCard.Child = apiStack;
            panel.Children.Add(apiCard);

            // --- OCR & Language Card ---
            Border ocrCard = CreateCard();
            ocrCard.Margin = new Thickness(0, 10, 0, 0);
            StackPanel ocrStack = new StackPanel();
            ocrStack.Children.Add(CreateSectionLabel("螢幕文字辨識 (OCR) 與多國語言"));

            Grid ocrGrid = CreateFormGrid();
            int r2 = 0;

            _cmbOcrMode = CreateDarkComboBox(new[]
            {
                "WindowsOCR - 本機 Windows OCR（極速免費）+ LLM 翻譯",
                "VisionLLM - 多模態 LLM 直接讀圖翻譯（支援所有語言 / 直書 / 藝術字）"
            });
            _cmbOcrMode.SelectionChanged += delegate { SaveUiToConfig(); };
            AddFormRow(ocrGrid, r2++, "辨識模式：", _cmbOcrMode);

            List<string> sourceOptions = BuildSourceLanguageOptions();
            _cmbSourceLang = CreateDarkComboBox(sourceOptions.ToArray());
            _cmbSourceLang.IsEditable = true;
            _cmbSourceLang.SelectionChanged += delegate { SaveUiToConfig(); };
            _cmbSourceLang.LostFocus += delegate { SaveUiToConfig(); };
            AddFormRow(ocrGrid, r2++, "來源語言：", _cmbSourceLang);

            _cmbTargetLang = CreateDarkComboBox(new[]
            {
                "繁體中文 (Traditional Chinese)",
                "簡體中文 (Simplified Chinese)",
                "English",
                "日本語 (Japanese)",
                "한국어 (Korean)",
                "Español",
                "Français",
                "Deutsch"
            });
            _cmbTargetLang.IsEditable = true;
            _cmbTargetLang.SelectionChanged += delegate { SaveUiToConfig(); };
            _cmbTargetLang.LostFocus += delegate { SaveUiToConfig(); };
            AddFormRow(ocrGrid, r2++, "目標語言：", _cmbTargetLang);

            StackPanel ocrFlags = new StackPanel { Orientation = Orientation.Horizontal };
            _chkUpscaleOcr = new CheckBox { Content = "OCR 前自動放大 2 倍（提升小字辨識率）", Foreground = TextPrimary, Margin = new Thickness(0, 0, 16, 0) };
            _chkUpscaleOcr.Click += delegate { SaveUiToConfig(); };
            _chkCleanJaSpaces = new CheckBox { Content = "自動移除日/中文多餘空白", Foreground = TextPrimary };
            _chkCleanJaSpaces.Click += delegate { SaveUiToConfig(); };
            ocrFlags.Children.Add(_chkUpscaleOcr);
            ocrFlags.Children.Add(_chkCleanJaSpaces);
            AddFormRow(ocrGrid, r2++, "前處理選項：", ocrFlags);

            ocrStack.Children.Add(ocrGrid);
            ocrCard.Child = ocrStack;
            panel.Children.Add(ocrCard);

            // --- VN Timing, Context & Glossary Card ---
            Border vnCard = CreateCard();
            vnCard.Margin = new Thickness(0, 10, 0, 0);
            StackPanel vnStack = new StackPanel();
            vnStack.Children.Add(CreateSectionLabel("視覺小說最佳化（打字機防抖、上下文記憶、專有名詞）"));

            Grid vnGrid = CreateFormGrid();
            int r3 = 0;

            StackPanel timingRow = new StackPanel { Orientation = Orientation.Horizontal };
            timingRow.Children.Add(CreateInlineLabel("偵測間隔(ms)："));
            _txtPollMs = CreateDarkTextBox(65);
            _txtPollMs.LostFocus += delegate { SaveUiToConfig(); };
            timingRow.Children.Add(_txtPollMs);

            timingRow.Children.Add(CreateInlineLabel("  打字機穩定延遲(ms)："));
            _txtStabilityMs = CreateDarkTextBox(65);
            _txtStabilityMs.ToolTip = "等待畫面文字停止跳動幾毫秒後再翻譯，避免只翻到半句話";
            _txtStabilityMs.LostFocus += delegate { SaveUiToConfig(); };
            timingRow.Children.Add(_txtStabilityMs);

            timingRow.Children.Add(CreateInlineLabel("  變化靈敏度："));
            _txtDiffThreshold = CreateDarkTextBox(55);
            _txtDiffThreshold.ToolTip = "畫面亮度平均差異閾值（預設 2.0，越小越敏感）";
            _txtDiffThreshold.LostFocus += delegate { SaveUiToConfig(); };
            timingRow.Children.Add(_txtDiffThreshold);

            AddFormRow(vnGrid, r3++, "自動監控參數：", timingRow);

            _txtHistoryCount = CreateDarkTextBox(70);
            _txtHistoryCount.HorizontalAlignment = HorizontalAlignment.Left;
            _txtHistoryCount.ToolTip = "保留最近幾句對話給 LLM 參考，維持角色語氣與人稱代名詞一致";
            _txtHistoryCount.LostFocus += delegate { SaveUiToConfig(); };
            AddFormRow(vnGrid, r3++, "上下文記憶句數：", _txtHistoryCount);

            _txtGlossary = new TextBox
            {
                Height = 68,
                AcceptsReturn = true,
                TextWrapping = TextWrapping.Wrap,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Background = BgInput,
                Foreground = TextPrimary,
                BorderBrush = BorderSubtle,
                Padding = new Thickness(7),
                FontSize = 12.5,
                ToolTip = "每行一組，例如：\n桜=櫻\n先輩=學長"
            };
            _txtGlossary.LostFocus += delegate { SaveUiToConfig(); };
            AddFormRow(vnGrid, r3++, "專有名詞表：", _txtGlossary);

            _txtSystemPrompt = new TextBox
            {
                Height = 96,
                AcceptsReturn = true,
                TextWrapping = TextWrapping.Wrap,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Background = BgInput,
                Foreground = TextPrimary,
                BorderBrush = BorderSubtle,
                Padding = new Thickness(7),
                FontSize = 12
            };
            _txtSystemPrompt.LostFocus += delegate { SaveUiToConfig(); };
            AddFormRow(vnGrid, r3++, "翻譯提示詞：", _txtSystemPrompt);

            vnStack.Children.Add(vnGrid);
            vnCard.Child = vnStack;
            panel.Children.Add(vnCard);

            sv.Content = panel;
            tab.Content = sv;
            return tab;
        }

        private TabItem BuildAppearanceTab()
        {
            TabItem tab = new TabItem { Header = " 🎨 翻譯框透明/穿透外觀 " };
            ScrollViewer sv = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            StackPanel panel = new StackPanel { Margin = new Thickness(10) };

            // Quick visual presets
            Border presetCard = CreateCard();
            StackPanel presetStack = new StackPanel();
            presetStack.Children.Add(CreateSectionLabel("快速外觀模式（立即套用預覽）"));

            WrapPanel presetBtns = new WrapPanel { Margin = new Thickness(0, 4, 0, 0) };
            Button pTransparent = CreateSmallButton("✨ 全透明字幕模式 (0% 背景 + 粗描邊)");
            pTransparent.Margin = new Thickness(0, 0, 8, 6);
            pTransparent.Click += delegate { ApplyAppearancePreset(0.0, "#0F141E", "#FFFFFF", true, 2.4); };

            Button pTranslucent = CreateSmallButton("🌙 半透明視覺小說框 (78% 背景)");
            pTranslucent.Margin = new Thickness(0, 0, 8, 6);
            pTranslucent.Click += delegate { ApplyAppearancePreset(0.78, "#0F141E", "#FFFFFF", true, 1.8); };

            Button pOpaque = CreateSmallButton("⬛ 完全不透明遮蓋原文框 (100% 背景)");
            pOpaque.Margin = new Thickness(0, 0, 8, 6);
            pOpaque.Click += delegate { ApplyAppearancePreset(1.0, "#101622", "#F8FAFC", false, 0.0); };

            presetBtns.Children.Add(pTransparent);
            presetBtns.Children.Add(pTranslucent);
            presetBtns.Children.Add(pOpaque);
            presetStack.Children.Add(presetBtns);
            presetCard.Child = presetStack;
            panel.Children.Add(presetCard);

            // Detailed appearance settings
            Border styleCard = CreateCard();
            styleCard.Margin = new Thickness(0, 10, 0, 0);
            StackPanel styleStack = new StackPanel();
            styleStack.Children.Add(CreateSectionLabel("背景透明度與字體設定"));

            Grid g = CreateFormGrid();
            int r = 0;

            DockPanel opDock = new DockPanel();
            _lblOpacityVal = new TextBlock { Width = 48, Foreground = TextPrimary, TextAlignment = TextAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(_lblOpacityVal, Dock.Right);
            _sldOpacity = new Slider { Minimum = 0, Maximum = 100, TickFrequency = 1, IsSnapToTickEnabled = true, VerticalAlignment = VerticalAlignment.Center };
            _sldOpacity.ValueChanged += delegate
            {
                if (_suppressUiEvents) return;
                _lblOpacityVal.Text = string.Format("{0}%", (int)_sldOpacity.Value);
                SaveUiToConfig();
            };
            opDock.Children.Add(_lblOpacityVal);
            opDock.Children.Add(_sldOpacity);
            AddFormRow(g, r++, "背景不透明度：", opDock);

            StackPanel colorRow = new StackPanel { Orientation = Orientation.Horizontal };
            colorRow.Children.Add(CreateInlineLabel("背景色："));
            _txtBgColor = CreateDarkTextBox(85);
            _txtBgColor.LostFocus += delegate { SaveUiToConfig(); };
            colorRow.Children.Add(_txtBgColor);
            colorRow.Children.Add(CreateInlineLabel("  文字色："));
            _txtTextColor = CreateDarkTextBox(85);
            _txtTextColor.LostFocus += delegate { SaveUiToConfig(); };
            colorRow.Children.Add(_txtTextColor);
            colorRow.Children.Add(CreateInlineLabel("  描邊色："));
            _txtOutlineColor = CreateDarkTextBox(85);
            _txtOutlineColor.LostFocus += delegate { SaveUiToConfig(); };
            colorRow.Children.Add(_txtOutlineColor);
            AddFormRow(g, r++, "顏色 (Hex)：", colorRow);

            _cmbFontFamily = CreateDarkComboBox(new[]
            {
                "Microsoft JhengHei UI",
                "Microsoft JhengHei",
                "Yu Gothic UI",
                "Meiryo UI",
                "Noto Sans TC",
                "Segoe UI",
                "MingLiU"
            });
            _cmbFontFamily.IsEditable = true;
            _cmbFontFamily.SelectionChanged += delegate { SaveUiToConfig(); };
            _cmbFontFamily.LostFocus += delegate { SaveUiToConfig(); };
            AddFormRow(g, r++, "字體：", _cmbFontFamily);

            DockPanel fsDock = new DockPanel();
            _lblFontSizeVal = new TextBlock { Width = 48, Foreground = TextPrimary, TextAlignment = TextAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(_lblFontSizeVal, Dock.Right);
            _sldFontSize = new Slider { Minimum = 14, Maximum = 54, TickFrequency = 1, IsSnapToTickEnabled = true, VerticalAlignment = VerticalAlignment.Center };
            _sldFontSize.ValueChanged += delegate
            {
                if (_suppressUiEvents) return;
                _lblFontSizeVal.Text = string.Format("{0} px", (int)_sldFontSize.Value);
                SaveUiToConfig();
            };
            fsDock.Children.Add(_lblFontSizeVal);
            fsDock.Children.Add(_sldFontSize);
            AddFormRow(g, r++, "字體大小：", fsDock);

            StackPanel outlineRow = new StackPanel { Orientation = Orientation.Horizontal };
            _chkOutline = new CheckBox { Content = "啟用文字描邊（透明背景時強烈建議開啟）", Foreground = TextPrimary, VerticalAlignment = VerticalAlignment.Center };
            _chkOutline.Click += delegate { SaveUiToConfig(); };
            outlineRow.Children.Add(_chkOutline);
            outlineRow.Children.Add(CreateInlineLabel("  粗細："));
            _sldOutlineThick = new Slider { Width = 110, Minimum = 0.5, Maximum = 4.0, TickFrequency = 0.5, IsSnapToTickEnabled = true, VerticalAlignment = VerticalAlignment.Center };
            _sldOutlineThick.ValueChanged += delegate { if (!_suppressUiEvents) SaveUiToConfig(); };
            outlineRow.Children.Add(_sldOutlineThick);
            AddFormRow(g, r++, "文字描邊：", outlineRow);

            _cmbAlignment = CreateDarkComboBox(new[] { "Left - 靠左對齊（適合對話框）", "Center - 置中對齊（適合字幕）" });
            _cmbAlignment.SelectionChanged += delegate { SaveUiToConfig(); };
            AddFormRow(g, r++, "文字對齊：", _cmbAlignment);

            _chkShowSourceInOverlay = new CheckBox
            {
                Content = "在翻譯框內同時顯示辨識出的原文（雙語對照）",
                Foreground = TextPrimary
            };
            _chkShowSourceInOverlay.Click += delegate { SaveUiToConfig(); };
            AddFormRow(g, r++, "顯示選項：", _chkShowSourceInOverlay);

            _chkFallbackHide = new CheckBox
            {
                Content = "截圖時暫時隱藏翻譯框（備援模式：僅在極少數不支援 WDA 的系統才需勾選）",
                Foreground = TextMuted
            };
            _chkFallbackHide.Click += delegate { SaveUiToConfig(); };
            AddFormRow(g, r++, "防自我辨識備援：", _chkFallbackHide);

            styleStack.Children.Add(g);
            styleCard.Child = styleStack;
            panel.Children.Add(styleCard);

            // Hotkey cheat sheet
            Border hkCard = CreateCard();
            hkCard.Margin = new Thickness(0, 10, 0, 0);
            StackPanel hkStack = new StackPanel();
            hkStack.Children.Add(CreateSectionLabel("全域快捷鍵一覽（在遊戲全螢幕 / 無邊框視窗中皆可直接使用）"));
            hkStack.Children.Add(new TextBlock
            {
                Text =
                    "• F8 或 Ctrl+Shift+L：切換「點擊穿透模式」（開啟後滑鼠直接點擊遊戲；關閉後可拖曳與調整翻譯框）\n" +
                    "• F9 ：手動立即擷取並翻譯一次\n" +
                    "• F10：開始 / 暫停「自動監控翻譯」（偵測對話變更並等待打字機結束）\n" +
                    "• F11：重新手動框選螢幕 OCR 辨識範圍\n" +
                    "• F12：顯示 / 隱藏翻譯框\n" +
                    "※ 若視覺小說以「系統管理員身分」啟動（例如使用 Locale Emulator），Windows 安全機制會阻擋一般權限的快捷鍵，請點下方按鈕以系統管理員身分重啟本程式。",
                Foreground = TextMuted,
                FontSize = 12.5,
                LineHeight = 22
            });
            Button btnAdmin = CreateSmallButton("🛡 以系統管理員身分重啟（若遊戲為管理員權限導致快捷鍵無效）");
            btnAdmin.HorizontalAlignment = HorizontalAlignment.Left;
            btnAdmin.Margin = new Thickness(0, 8, 0, 0);
            btnAdmin.Click += delegate { RestartAsAdministrator(); };
            hkStack.Children.Add(btnAdmin);
            hkCard.Child = hkStack;
            panel.Children.Add(hkCard);

            sv.Content = panel;
            tab.Content = sv;
            return tab;
        }

        private List<string> BuildSourceLanguageOptions()
        {
            List<string> items = new List<string>();
            HashSet<string> seenTags = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (OcrLanguageInfo info in _ocr.GetAvailableLanguages())
            {
                items.Add(string.Format("{0} | {1}", info.Tag, info.DisplayName));
                seenTags.Add(info.Tag);
            }

            string[][] common = new string[][]
            {
                new[] { "ja", "日文 (Japanese)" },
                new[] { "en-US", "英文 (English)" },
                new[] { "ko", "韓文 (Korean)" },
                new[] { "zh-Hans", "簡體中文 (Simplified Chinese)" },
                new[] { "zh-Hant", "繁體中文 (Traditional Chinese)" },
                new[] { "fr", "法文 (French)" },
                new[] { "de", "德文 (German)" },
                new[] { "es", "西班牙文 (Spanish)" },
                new[] { "ru", "俄文 (Russian)" }
            };

            foreach (string[] pair in common)
            {
                if (!seenTags.Contains(pair[0]))
                {
                    items.Add(string.Format("{0} | {1} [建議 Vision LLM 或安裝 Windows 語言包]", pair[0], pair[1]));
                }
            }
            return items;
        }

        private void LoadConfigIntoUi()
        {
            _suppressUiEvents = true;
            try
            {
                _cmbProvider.SelectedItem = _config.Provider;
                if (_cmbProvider.SelectedIndex < 0) _cmbProvider.SelectedIndex = 0;

                _txtBaseUrl.Text = _config.ApiBaseUrl ?? "";
                _pwdApiKey.Password = _config.ApiKey ?? "";
                _txtApiKeyPlain.Text = _config.ApiKey ?? "";
                _txtModel.Text = _config.Model ?? "";

                _cmbOcrMode.SelectedIndex = string.Equals(_config.OcrMode, "VisionLLM", StringComparison.OrdinalIgnoreCase) ? 1 : 0;

                // Select matching source language item
                bool matchedSrc = false;
                for (int i = 0; i < _cmbSourceLang.Items.Count; i++)
                {
                    string item = _cmbSourceLang.Items[i].ToString();
                    if (item.StartsWith(_config.SourceLanguageTag + " |", StringComparison.OrdinalIgnoreCase))
                    {
                        _cmbSourceLang.SelectedIndex = i;
                        matchedSrc = true;
                        break;
                    }
                }
                if (!matchedSrc)
                {
                    _cmbSourceLang.Text = string.Format("{0} | {1}", _config.SourceLanguageTag, _config.SourceLanguageName);
                }

                _cmbTargetLang.Text = _config.TargetLanguageName;
                _chkUpscaleOcr.IsChecked = _config.UpscaleForOcr;
                _chkCleanJaSpaces.IsChecked = _config.CleanJapaneseSpaces;

                _txtPollMs.Text = _config.PollIntervalMs.ToString();
                _txtStabilityMs.Text = _config.StabilityDelayMs.ToString();
                _txtDiffThreshold.Text = _config.PixelDiffThreshold.ToString("0.0");
                _txtHistoryCount.Text = _config.ContextHistoryCount.ToString();
                _txtGlossary.Text = _config.GlossaryText ?? "";
                _txtSystemPrompt.Text = _config.CustomSystemPrompt ?? "";

                _sldOpacity.Value = Math.Round(_config.BackgroundOpacity * 100.0);
                _lblOpacityVal.Text = string.Format("{0}%", (int)_sldOpacity.Value);
                _txtBgColor.Text = _config.BackgroundColorHex;
                _txtTextColor.Text = _config.TextColorHex;
                _txtOutlineColor.Text = _config.OutlineColorHex;
                _chkOutline.IsChecked = _config.TextOutlineEnabled;
                _sldOutlineThick.Value = _config.OutlineThickness;
                _cmbFontFamily.Text = _config.FontFamily;
                _sldFontSize.Value = _config.FontSize;
                _lblFontSizeVal.Text = string.Format("{0} px", (int)_sldFontSize.Value);
                _cmbAlignment.SelectedIndex = string.Equals(_config.TextAlignment, "Center", StringComparison.OrdinalIgnoreCase) ? 1 : 0;
                _chkShowSourceInOverlay.IsChecked = _config.ShowSourceTextInOverlay;
                _chkFallbackHide.IsChecked = _config.FallbackHideOverlayOnCapture;

                UpdateRegionInfoLabel();
                UpdateProviderFieldStates();
            }
            finally
            {
                _suppressUiEvents = false;
            }
        }

        private void SaveUiToConfig()
        {
            if (_suppressUiEvents) return;

            _config.Provider = _cmbProvider.SelectedItem != null ? _cmbProvider.SelectedItem.ToString() : "Gemini";
            _config.ApiBaseUrl = _txtBaseUrl.Text.Trim();
            _config.ApiKey = (_chkShowApiKey.IsChecked == true ? _txtApiKeyPlain.Text : _pwdApiKey.Password).Trim();
            _config.Model = _txtModel.Text.Trim();

            _config.OcrMode = _cmbOcrMode.SelectedIndex == 1 ? "VisionLLM" : "WindowsOCR";

            string srcText = _cmbSourceLang.Text ?? "ja | 日文 (Japanese)";
            string[] parts = srcText.Split('|');
            if (parts.Length >= 2)
            {
                _config.SourceLanguageTag = parts[0].Trim();
                _config.SourceLanguageName = parts[1].Split('[')[0].Trim();
            }
            else
            {
                _config.SourceLanguageTag = srcText.Trim();
                _config.SourceLanguageName = srcText.Trim();
            }

            _config.TargetLanguageName = string.IsNullOrWhiteSpace(_cmbTargetLang.Text)
                ? "繁體中文 (Traditional Chinese)"
                : _cmbTargetLang.Text.Trim();

            _config.UpscaleForOcr = _chkUpscaleOcr.IsChecked == true;
            _config.CleanJapaneseSpaces = _chkCleanJaSpaces.IsChecked == true;

            int parsedInt;
            if (int.TryParse(_txtPollMs.Text, out parsedInt)) _config.PollIntervalMs = parsedInt;
            if (int.TryParse(_txtStabilityMs.Text, out parsedInt)) _config.StabilityDelayMs = parsedInt;
            if (int.TryParse(_txtHistoryCount.Text, out parsedInt)) _config.ContextHistoryCount = parsedInt;

            double parsedDouble;
            if (double.TryParse(_txtDiffThreshold.Text, out parsedDouble)) _config.PixelDiffThreshold = parsedDouble;

            _config.GlossaryText = _txtGlossary.Text;
            _config.CustomSystemPrompt = _txtSystemPrompt.Text;

            _config.BackgroundOpacity = _sldOpacity.Value / 100.0;
            _config.BackgroundColorHex = _txtBgColor.Text.Trim();
            _config.TextColorHex = _txtTextColor.Text.Trim();
            _config.OutlineColorHex = _txtOutlineColor.Text.Trim();
            _config.TextOutlineEnabled = _chkOutline.IsChecked == true;
            _config.OutlineThickness = _sldOutlineThick.Value;
            _config.FontFamily = string.IsNullOrWhiteSpace(_cmbFontFamily.Text) ? "Microsoft JhengHei UI" : _cmbFontFamily.Text.Trim();
            _config.FontSize = _sldFontSize.Value;
            _config.TextAlignment = _cmbAlignment.SelectedIndex == 1 ? "Center" : "Left";
            _config.ShowSourceTextInOverlay = _chkShowSourceInOverlay.IsChecked == true;
            _config.FallbackHideOverlayOnCapture = _chkFallbackHide.IsChecked == true;

            _config.Sanitize();
            _overlay.ApplyConfig(_config);
            SaveConfigSafe();
        }

        private void PresetCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_suppressUiEvents || _cmbPreset.SelectedIndex < 0) return;

            _suppressUiEvents = true;
            try
            {
                switch (_cmbPreset.SelectedIndex)
                {
                    case 0: // Free Google Translate
                        _cmbProvider.SelectedItem = "FreeGoogle";
                        _cmbOcrMode.SelectedIndex = 0;
                        break;
                    case 1: // Free Bing Translate
                        _cmbProvider.SelectedItem = "FreeBing";
                        _cmbOcrMode.SelectedIndex = 0;
                        break;
                    case 2: // Offline Local Argos NMT
                        _cmbProvider.SelectedItem = "OfflineLocal";
                        _cmbOcrMode.SelectedIndex = 0;
                        break;
                    case 3: // Gemini
                        _cmbProvider.SelectedItem = "Gemini";
                        _txtBaseUrl.Text = "https://generativelanguage.googleapis.com/v1beta";
                        _txtModel.Text = "gemini-2.5-flash";
                        break;
                    case 4: // OpenAI
                        _cmbProvider.SelectedItem = "OpenAI";
                        _txtBaseUrl.Text = "https://api.openai.com/v1";
                        _txtModel.Text = "gpt-4o-mini";
                        break;
                    case 5: // DeepSeek
                        _cmbProvider.SelectedItem = "OpenAI";
                        _txtBaseUrl.Text = "https://api.deepseek.com/v1";
                        _txtModel.Text = "deepseek-chat";
                        break;
                    case 6: // OpenRouter
                        _cmbProvider.SelectedItem = "OpenAI";
                        _txtBaseUrl.Text = "https://openrouter.ai/api/v1";
                        _txtModel.Text = "google/gemini-2.5-flash";
                        break;
                    case 7: // Anthropic
                        _cmbProvider.SelectedItem = "Anthropic";
                        _txtBaseUrl.Text = "https://api.anthropic.com/v1";
                        _txtModel.Text = "claude-haiku-4-5";
                        break;
                    case 8: // Ollama local
                        _cmbProvider.SelectedItem = "OpenAI";
                        _txtBaseUrl.Text = "http://localhost:11434/v1";
                        _txtModel.Text = "qwen2.5:7b";
                        break;
                    case 9: // Custom OpenAI-compat
                        _cmbProvider.SelectedItem = "OpenAI";
                        break;
                }
            }
            finally
            {
                _suppressUiEvents = false;
            }
            SaveUiToConfig();
            UpdateProviderFieldStates();
        }

        private void UpdateProviderFieldStates()
        {
            string provider = _cmbProvider.SelectedItem != null ? _cmbProvider.SelectedItem.ToString() : "Gemini";
            bool isNoApi = NoApiTranslatorService.IsNoApiProvider(provider);
            bool isOffline = string.Equals(provider, "OfflineLocal", StringComparison.OrdinalIgnoreCase);

            _txtBaseUrl.IsEnabled = !isNoApi;
            _pwdApiKey.IsEnabled = !isNoApi;
            _txtApiKeyPlain.IsEnabled = !isNoApi;
            _chkShowApiKey.IsEnabled = !isNoApi;
            _txtModel.IsEnabled = !isNoApi;
            _txtBaseUrl.Opacity = isNoApi ? 0.45 : 1.0;
            _pwdApiKey.Opacity = isNoApi ? 0.45 : 1.0;
            _txtApiKeyPlain.Opacity = isNoApi ? 0.45 : 1.0;
            _txtModel.Opacity = isNoApi ? 0.45 : 1.0;

            _btnInstallOffline.Visibility = isOffline ? Visibility.Visible : Visibility.Collapsed;

            if (isOffline)
            {
                _lblNoApiHint.Text = "💻 本機完全離線模式：無需網路、無需 API Key（搭配 Windows OCR）。首次使用請按右側「📦 安裝離線翻譯模型」下載日/英/繁中離線模型。";
                _lblNoApiHint.Visibility = Visibility.Visible;
            }
            else if (isNoApi)
            {
                _lblNoApiHint.Text = "✅ 免 API Key 模式：不需申請帳號或填寫金鑰，搭配 Windows OCR 即可免費即時翻譯（仍支援下方專有名詞對照表）。";
                _lblNoApiHint.Visibility = Visibility.Visible;
            }
            else
            {
                _lblNoApiHint.Visibility = Visibility.Collapsed;
            }
        }

        private void LaunchOfflineModelInstaller()
        {
            string scriptPath = System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "scripts", "install_offline_model.ps1");
            if (!System.IO.File.Exists(scriptPath))
            {
                MessageBox.Show(this, "找不到安裝腳本：\n" + scriptPath, "錯誤", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            try
            {
                System.Diagnostics.ProcessStartInfo psi = new System.Diagnostics.ProcessStartInfo
                {
                    FileName = "powershell.exe",
                    Arguments = string.Format("-ExecutionPolicy Bypass -File \"{0}\"", scriptPath),
                    UseShellExecute = true
                };
                System.Diagnostics.Process.Start(psi);
                SetStatus("已啟動本機離線翻譯模型安裝精靈，安裝完成後即可點「🔌 測試翻譯」。");
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "無法啟動安裝精靈：\n" + ex.Message, "錯誤", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private void ApplyAppearancePreset(double opacity, string bgHex, string txtHex, bool outline, double outlineThick)
        {
            _suppressUiEvents = true;
            try
            {
                _sldOpacity.Value = Math.Round(opacity * 100.0);
                _lblOpacityVal.Text = string.Format("{0}%", (int)_sldOpacity.Value);
                _txtBgColor.Text = bgHex;
                _txtTextColor.Text = txtHex;
                _chkOutline.IsChecked = outline;
                _sldOutlineThick.Value = Math.Max(0.5, outlineThick);
            }
            finally
            {
                _suppressUiEvents = false;
            }
            SaveUiToConfig();
            SetStatus("已套用翻譯框外觀預設。");
        }

        private void ControlPanelWindow_SourceInitialized(object sender, EventArgs e)
        {
            IntPtr hwnd = new WindowInteropHelper(this).Handle;
            _hwndSource = HwndSource.FromHwnd(hwnd);
            if (_hwndSource != null)
            {
                _hwndSource.AddHook(WndProc);
            }

            RegisterHotKeys(hwnd);
        }

        private void ControlPanelWindow_Loaded(object sender, RoutedEventArgs e)
        {
            _overlay.Show();
            _overlay.SetBoundsPhysical(_config.OverlayX, _config.OverlayY, _config.OverlayWidth, _config.OverlayHeight);
            _overlay.ApplyConfig(_config);
            if (!_config.OverlayVisible)
            {
                _overlay.Hide();
            }

            if (_overlay.IsCaptureExcluded)
            {
                _lblCaptureGuard.Text = "🛡 防自我辨識：已啟用 WDA_EXCLUDEFROMCAPTURE（零閃爍穿透截圖）";
                _lblCaptureGuard.Foreground = new SolidColorBrush(System.Windows.Media.Color.FromRgb(52, 211, 153));
            }
            else
            {
                _lblCaptureGuard.Text = "⚠ WDA 不可用，已建議啟用「截圖時暫時隱藏翻譯框」";
                _lblCaptureGuard.Foreground = AccentAmber;
                _config.FallbackHideOverlayOnCapture = true;
                _chkFallbackHide.IsChecked = true;
            }

            UpdateToolbarButtonStates();
            if (_config.AutoMonitorEnabled && _config.HasCaptureRegion)
            {
                _coordinator.StartMonitoring();
                UpdateToolbarButtonStates();
            }
        }

        private void RegisterHotKeys(IntPtr hwnd)
        {
            // Primary: Global Low-Level Keyboard Hook (never conflicts with other apps or Windows F12 lock)
            bool hookOk = _globalHotkeys.Start();

            // Secondary backup: Win32 RegisterHotKey (including Ctrl+Shift+L for laptops with Fn-lock on F8)
            bool f8Ok = Win32.RegisterHotKey(hwnd, HOTKEY_CLICK_THROUGH, Win32.MOD_NOREPEAT, VK_F8);
            Win32.RegisterHotKey(hwnd, HOTKEY_TRANSLATE_NOW, Win32.MOD_NOREPEAT, VK_F9);
            Win32.RegisterHotKey(hwnd, HOTKEY_TOGGLE_MONITOR, Win32.MOD_NOREPEAT, VK_F10);
            Win32.RegisterHotKey(hwnd, HOTKEY_SELECT_REGION, Win32.MOD_NOREPEAT, VK_F11);
            Win32.RegisterHotKey(hwnd, HOTKEY_TOGGLE_OVERLAY, Win32.MOD_NOREPEAT, VK_F12);
            Win32.RegisterHotKey(hwnd, HOTKEY_CLICK_THROUGH_ALT, Win32.MOD_CONTROL | Win32.MOD_SHIFT | Win32.MOD_NOREPEAT, VK_L);

            if (!hookOk && !f8Ok)
            {
                SetStatus("⚠ F8 快捷鍵可能被其他程式佔用，請改用 Ctrl+Shift+L 或按「以系統管理員身分重啟」。");
            }
        }

        private void UnregisterHotKeys()
        {
            _globalHotkeys.Stop();
            if (_hwndSource == null) return;
            IntPtr hwnd = _hwndSource.Handle;
            Win32.UnregisterHotKey(hwnd, HOTKEY_CLICK_THROUGH);
            Win32.UnregisterHotKey(hwnd, HOTKEY_TRANSLATE_NOW);
            Win32.UnregisterHotKey(hwnd, HOTKEY_TOGGLE_MONITOR);
            Win32.UnregisterHotKey(hwnd, HOTKEY_SELECT_REGION);
            Win32.UnregisterHotKey(hwnd, HOTKEY_TOGGLE_OVERLAY);
            Win32.UnregisterHotKey(hwnd, HOTKEY_CLICK_THROUGH_ALT);
        }

        private void GlobalHotkeys_HotkeyTriggered(object sender, HotkeyAction action)
        {
            switch (action)
            {
                case HotkeyAction.ToggleClickThrough:
                    ToggleClickThrough();
                    break;
                case HotkeyAction.TranslateNow:
                    TriggerManualTranslate();
                    break;
                case HotkeyAction.ToggleAutoMonitor:
                    ToggleAutoMonitor();
                    break;
                case HotkeyAction.SelectRegion:
                    SelectCaptureRegion();
                    break;
                case HotkeyAction.ToggleOverlayVisibility:
                    ToggleOverlayVisibility();
                    break;
            }
        }

        private void Window_PreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
        {
            System.Windows.Input.Key key = (e.Key == System.Windows.Input.Key.System) ? e.SystemKey : e.Key;
            switch (key)
            {
                case System.Windows.Input.Key.F8:
                    e.Handled = true;
                    _globalHotkeys.NotifyAction(HotkeyAction.ToggleClickThrough);
                    break;
                case System.Windows.Input.Key.F9:
                    e.Handled = true;
                    _globalHotkeys.NotifyAction(HotkeyAction.TranslateNow);
                    break;
                case System.Windows.Input.Key.F10:
                    e.Handled = true;
                    _globalHotkeys.NotifyAction(HotkeyAction.ToggleAutoMonitor);
                    break;
                case System.Windows.Input.Key.F11:
                    e.Handled = true;
                    _globalHotkeys.NotifyAction(HotkeyAction.SelectRegion);
                    break;
                case System.Windows.Input.Key.F12:
                    e.Handled = true;
                    _globalHotkeys.NotifyAction(HotkeyAction.ToggleOverlayVisibility);
                    break;
            }
        }

        private void RestartAsAdministrator()
        {
            try
            {
                string exePath = System.Diagnostics.Process.GetCurrentProcess().MainModule.FileName;
                System.Diagnostics.ProcessStartInfo psi = new System.Diagnostics.ProcessStartInfo(exePath)
                {
                    UseShellExecute = true,
                    Verb = "runas"
                };
                System.Diagnostics.Process.Start(psi);
                ExitApplication();
            }
            catch (Exception ex)
            {
                SetStatus("無法以系統管理員重啟：" + ex.Message);
            }
        }

        private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg == Win32.WM_HOTKEY)
            {
                int id = wParam.ToInt32();
                handled = true;
                switch (id)
                {
                    case HOTKEY_CLICK_THROUGH:
                    case HOTKEY_CLICK_THROUGH_ALT:
                        _globalHotkeys.NotifyAction(HotkeyAction.ToggleClickThrough);
                        break;
                    case HOTKEY_TRANSLATE_NOW:
                        _globalHotkeys.NotifyAction(HotkeyAction.TranslateNow);
                        break;
                    case HOTKEY_TOGGLE_MONITOR:
                        _globalHotkeys.NotifyAction(HotkeyAction.ToggleAutoMonitor);
                        break;
                    case HOTKEY_SELECT_REGION:
                        _globalHotkeys.NotifyAction(HotkeyAction.SelectRegion);
                        break;
                    case HOTKEY_TOGGLE_OVERLAY:
                        _globalHotkeys.NotifyAction(HotkeyAction.ToggleOverlayVisibility);
                        break;
                }
            }
            return IntPtr.Zero;
        }

        private void SelectCaptureRegion()
        {
            bool wasMonitoring = _coordinator.IsMonitoring;
            if (wasMonitoring) _coordinator.StopMonitoring();

            bool prevPreview = _regionPreview.IsVisible;
            if (prevPreview) _regionPreview.Hide();

            RegionSelectorWindow selector = new RegionSelectorWindow();
            bool? ok = selector.ShowDialog();
            if (ok == true && selector.SelectedRegionPhysical.HasValue)
            {
                Rectangle rect = selector.SelectedRegionPhysical.Value;
                _config.CaptureX = rect.X;
                _config.CaptureY = rect.Y;
                _config.CaptureWidth = rect.Width;
                _config.CaptureHeight = rect.Height;
                _config.HasCaptureRegion = true;
                _coordinator.ResetDeduplicationCache();
                SaveConfigSafe();
                UpdateRegionInfoLabel();
                SetStatus(string.Format("已更新辨識範圍：({0}, {1}) {2} × {3} px", rect.X, rect.Y, rect.Width, rect.Height));
            }

            UpdateRegionPreviewWindow();
            if (wasMonitoring) _coordinator.StartMonitoring();
            UpdateToolbarButtonStates();
        }

        private void AlignOverlayToCaptureRegion()
        {
            if (!_config.HasCaptureRegion)
            {
                SetStatus("尚未設定辨識範圍，請先按「框選範圍」(F11)。");
                return;
            }

            _config.OverlayX = _config.CaptureX;
            _config.OverlayY = _config.CaptureY;
            _config.OverlayWidth = _config.CaptureWidth;
            _config.OverlayHeight = _config.CaptureHeight;

            if (!_overlay.IsVisible)
            {
                _overlay.Show();
                _config.OverlayVisible = true;
            }

            _overlay.SetBoundsPhysical(_config.OverlayX, _config.OverlayY, _config.OverlayWidth, _config.OverlayHeight);
            SaveConfigSafe();
            UpdateToolbarButtonStates();
            SetStatus("已將翻譯框精準覆蓋至辨識範圍上方（OCR 截圖會自動忽略翻譯框內容）。");
        }

        private void ToggleClickThrough()
        {
            _config.ClickThrough = !_config.ClickThrough;
            _overlay.SetClickThrough(_config.ClickThrough);
            SaveConfigSafe();
            UpdateToolbarButtonStates();

            if (_config.ClickThrough)
            {
                SetStatus("🖱 點擊穿透已開啟：滑鼠將直接點擊下層遊戲（按 F8 可隨時解除並調整翻譯框）。");
            }
            else
            {
                SetStatus("🔓 點擊穿透已關閉：現在可拖曳或縮放翻譯框。");
            }
        }

        private void ToggleAutoMonitor()
        {
            if (!_config.HasCaptureRegion)
            {
                SetStatus("請先按 F11 框選要辨識的對話框範圍。");
                return;
            }

            if (_coordinator.IsMonitoring)
            {
                _coordinator.StopMonitoring();
                _config.AutoMonitorEnabled = false;
            }
            else
            {
                _coordinator.ResetDeduplicationCache();
                _coordinator.StartMonitoring();
                _config.AutoMonitorEnabled = true;
            }
            SaveConfigSafe();
            UpdateToolbarButtonStates();
        }

        private void ToggleOverlayVisibility()
        {
            _config.OverlayVisible = !_config.OverlayVisible;
            if (_config.OverlayVisible)
            {
                _overlay.Show();
            }
            else
            {
                _overlay.Hide();
            }
            SaveConfigSafe();
            UpdateToolbarButtonStates();
        }

        private void TriggerManualTranslate()
        {
            if (!_config.OverlayVisible)
            {
                _config.OverlayVisible = true;
                _overlay.Show();
                UpdateToolbarButtonStates();
            }
            _overlay.SetStatusHint("翻譯中...", false);
            Task.Run(delegate { return _coordinator.TriggerManualTranslateAsync(); });
        }

        private async void RunOcrOnlyTest()
        {
            if (!_config.HasCaptureRegion)
            {
                SetStatus("請先按 F11 框選辨識範圍再測試 OCR。");
                return;
            }

            SetStatus("正在測試螢幕 OCR（驗證是否正確擷取下層文字且忽略翻譯框）...");
            try
            {
                string result = await Task.Run(async delegate
                {
                    using (Bitmap bmp = _capture.CaptureRegion(_config.CaptureX, _config.CaptureY, _config.CaptureWidth, _config.CaptureHeight))
                    using (Bitmap prepared = _capture.PrepareForOcr(bmp, _config.UpscaleForOcr))
                    {
                        return await _ocr.RecognizeAsync(prepared, _config.SourceLanguageTag, _config.CleanJapaneseSpaces).ConfigureAwait(false);
                    }
                });

                _txtLastSource.Text = string.IsNullOrWhiteSpace(result) ? "(未辨識到任何文字)" : result;
                SetStatus(string.IsNullOrWhiteSpace(result)
                    ? "OCR 測試完成：範圍內沒有偵測到文字。"
                    : string.Format("OCR 測試成功！辨識字數：{0}", result.Length));
            }
            catch (Exception ex)
            {
                SetStatus("OCR 測試失敗：" + ex.Message);
            }
        }

        private async void RunApiTest()
        {
            SaveUiToConfig();
            SetStatus("正在測試 LLM API 連線...");
            try
            {
                using (CancellationTokenSource cts = new CancellationTokenSource())
                {
                    string reply = await _llm.TestConnectionAsync(_config, cts.Token);
                    SetStatus("API 測試成功！回傳：" + reply);
                    MessageBox.Show(this, "API 連線成功！\n測試原文：こんにちは！接続テストです。\n模型回傳：" + reply,
                        "連線測試成功", MessageBoxButton.OK, MessageBoxImage.Information);
                }
            }
            catch (Exception ex)
            {
                SetStatus("API 測試失敗：" + ex.Message);
                MessageBox.Show(this, "API 連線失敗：\n" + ex.Message,
                    "連線測試失敗", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private void FallbackHideOverlay(bool hide)
        {
            Dispatcher.Invoke(delegate
            {
                if (hide)
                {
                    if (_overlay.IsVisible) _overlay.Opacity = 0.0;
                }
                else
                {
                    _overlay.Opacity = 1.0;
                }
            });
        }

        private void Coordinator_StatusChanged(object sender, string msg)
        {
            Dispatcher.BeginInvoke(new Action(delegate
            {
                SetStatus(msg);
                if (msg.Contains("中..."))
                {
                    _overlay.SetStatusHint(msg, false);
                }
            }));
        }

        private void Coordinator_TranslationUpdated(object sender, TranslationEventArgs e)
        {
            Dispatcher.BeginInvoke(new Action(delegate
            {
                if (e.IsError)
                {
                    SetStatus("⚠ " + e.StatusMessage);
                    _overlay.SetStatusHint("⚠ " + e.StatusMessage, true);
                    AppendLog("[錯誤] " + e.StatusMessage);
                    return;
                }

                _txtLastSource.Text = e.SourceText;
                _txtLastTranslation.Text = e.TranslatedText;
                _overlay.SetTranslationText(e.SourceText, e.TranslatedText, _config.ShowSourceTextInOverlay);
                SetStatus(e.StatusMessage);

                StringBuilder logEntry = new StringBuilder();
                logEntry.AppendFormat("[{0}] ({1}ms)", DateTime.Now.ToString("HH:mm:ss"), e.ElapsedMs).AppendLine();
                if (!string.IsNullOrWhiteSpace(e.SourceText))
                {
                    logEntry.AppendLine("原文：" + e.SourceText.Replace("\r\n", " ").Replace("\n", " "));
                }
                logEntry.AppendLine("譯文：" + e.TranslatedText);
                logEntry.AppendLine("----------------------------------------");
                AppendLog(logEntry.ToString());
            }));
        }

        private void AppendLog(string entry)
        {
            _txtHistoryLog.AppendText(entry + Environment.NewLine);
            if (_txtHistoryLog.Text.Length > 24000)
            {
                _txtHistoryLog.Text = _txtHistoryLog.Text.Substring(_txtHistoryLog.Text.Length - 18000);
            }
            _txtHistoryLog.ScrollToEnd();
        }

        private void UpdateRegionInfoLabel()
        {
            if (_config.HasCaptureRegion)
            {
                _lblRegionInfo.Text = string.Format("辨識範圍：X={0}, Y={1}, 寬={2}, 高={3} px",
                    _config.CaptureX, _config.CaptureY, _config.CaptureWidth, _config.CaptureHeight);
            }
            else
            {
                _lblRegionInfo.Text = "辨識範圍：尚未設定（請按 F11 框選）";
            }
        }

        private void UpdateRegionPreviewWindow()
        {
            if (_chkShowRegionFrame.IsChecked == true && _config.HasCaptureRegion)
            {
                if (!_regionPreview.IsVisible) _regionPreview.Show();
                _regionPreview.SetRegionPhysical(_config.CaptureX, _config.CaptureY, _config.CaptureWidth, _config.CaptureHeight);
            }
            else
            {
                if (_regionPreview.IsVisible) _regionPreview.Hide();
            }
        }

        private void UpdateToolbarButtonStates()
        {
            if (_coordinator.IsMonitoring)
            {
                _btnMonitor.Content = "⏸ 暫停監控 (F10)";
                _btnMonitor.Background = AccentRose;
            }
            else
            {
                _btnMonitor.Content = "▶ 開始自動監控 (F10)";
                _btnMonitor.Background = AccentGreen;
            }

            if (_config.ClickThrough)
            {
                _btnClickThrough.Content = "🖱 點擊穿透：開 (F8)";
                _btnClickThrough.Background = AccentCyan;
            }
            else
            {
                _btnClickThrough.Content = "🖱 點擊穿透：關 (F8)";
                _btnClickThrough.Background = AccentAmber;
            }

            _btnToggleOverlay.Content = _config.OverlayVisible ? "👁 隱藏翻譯框 (F12)" : "👁 顯示翻譯框 (F12)";
        }

        private void SyncOverlayBoundsToConfig()
        {
            Win32.RECT r = _overlay.GetBoundsPhysical();
            if (r.Width >= 120 && r.Height >= 50)
            {
                _config.OverlayX = r.Left;
                _config.OverlayY = r.Top;
                _config.OverlayWidth = r.Width;
                _config.OverlayHeight = r.Height;
            }
        }

        private void SaveConfigSafe()
        {
            try
            {
                _config.Save(_configPath);
            }
            catch { }
        }

        private void SetStatus(string text)
        {
            _lblStatus.Text = text;
        }

        private void InitTrayIcon()
        {
            _trayIcon = new System.Windows.Forms.NotifyIcon
            {
                Icon = SystemIcons.Application,
                Text = "VN 螢幕即時翻譯器 (F8 穿透 / F10 監控)",
                Visible = true
            };

            System.Windows.Forms.ContextMenuStrip menu = new System.Windows.Forms.ContextMenuStrip();
            menu.Items.Add("開啟控制面板", null, delegate { RestoreFromTray(); });
            menu.Items.Add("切換點擊穿透 (F8)", null, delegate { Dispatcher.Invoke(new Action(ToggleClickThrough)); });
            menu.Items.Add("立即翻譯一次 (F9)", null, delegate { Dispatcher.Invoke(new Action(TriggerManualTranslate)); });
            menu.Items.Add("開始/暫停自動監控 (F10)", null, delegate { Dispatcher.Invoke(new Action(ToggleAutoMonitor)); });
            menu.Items.Add("框選辨識範圍 (F11)", null, delegate { Dispatcher.Invoke(new Action(SelectCaptureRegion)); });
            menu.Items.Add(new System.Windows.Forms.ToolStripSeparator());
            menu.Items.Add("完全結束程式", null, delegate { ExitApplication(); });

            _trayIcon.ContextMenuStrip = menu;
            _trayIcon.DoubleClick += delegate { Dispatcher.Invoke(new Action(RestoreFromTray)); };
        }

        private void RestoreFromTray()
        {
            Show();
            WindowState = WindowState.Normal;
            Activate();
        }

        private void ExitApplication()
        {
            _isExiting = true;
            Dispatcher.Invoke(new Action(Close));
        }

        private void ControlPanelWindow_Closing(object sender, System.ComponentModel.CancelEventArgs e)
        {
            if (!_isExiting)
            {
                // Ask or just exit cleanly? Let's exit cleanly when user clicks X so no orphan background process surprises them.
                _isExiting = true;
            }

            SyncOverlayBoundsToConfig();
            SaveUiToConfig();
            UnregisterHotKeys();
            _globalHotkeys.Dispose();

            _coordinator.Dispose();
            _llm.Dispose();

            if (_trayIcon != null)
            {
                _trayIcon.Visible = false;
                _trayIcon.Dispose();
                _trayIcon = null;
            }

            try { _regionPreview.Close(); } catch { }
            try { _overlay.Close(); } catch { }
        }

        // --- UI Builder Helpers ---
        private static Button CreateActionButton(string text, System.Windows.Media.Brush bg)
        {
            return new Button
            {
                Content = text,
                Background = bg,
                Foreground = System.Windows.Media.Brushes.White,
                BorderThickness = new Thickness(0),
                Padding = new Thickness(11, 7, 11, 7),
                Margin = new Thickness(0, 0, 7, 5),
                FontSize = 12.5,
                FontWeight = FontWeights.SemiBold,
                Cursor = System.Windows.Input.Cursors.Hand
            };
        }

        private static Button CreateSmallButton(string text)
        {
            return new Button
            {
                Content = text,
                Background = new SolidColorBrush(System.Windows.Media.Color.FromRgb(51, 65, 85)),
                Foreground = System.Windows.Media.Brushes.White,
                BorderBrush = new SolidColorBrush(System.Windows.Media.Color.FromRgb(71, 85, 105)),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(10, 4, 10, 4),
                FontSize = 12,
                Cursor = System.Windows.Input.Cursors.Hand
            };
        }

        private static Border CreateCard()
        {
            return new Border
            {
                Background = BgCard,
                BorderBrush = BorderSubtle,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(12)
            };
        }

        private static TextBlock CreateSectionLabel(string text)
        {
            return new TextBlock
            {
                Text = text,
                Foreground = new SolidColorBrush(System.Windows.Media.Color.FromRgb(125, 211, 252)),
                FontWeight = FontWeights.Bold,
                FontSize = 13,
                Margin = new Thickness(0, 0, 0, 8)
            };
        }

        private static TextBlock CreateInlineLabel(string text)
        {
            return new TextBlock
            {
                Text = text,
                Foreground = TextMuted,
                VerticalAlignment = VerticalAlignment.Center,
                FontSize = 12.5
            };
        }

        private static TextBox CreateDarkTextBox(double width = double.NaN)
        {
            TextBox tb = new TextBox
            {
                Background = BgInput,
                Foreground = TextPrimary,
                BorderBrush = BorderSubtle,
                CaretBrush = System.Windows.Media.Brushes.White,
                Padding = new Thickness(7, 5, 7, 5),
                FontSize = 13
            };
            if (!double.IsNaN(width)) tb.Width = width;
            return tb;
        }

        private static TextBox CreateMultilineReadOnlyBox(double height)
        {
            return new TextBox
            {
                Height = height,
                IsReadOnly = true,
                TextWrapping = TextWrapping.Wrap,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Background = BgInput,
                Foreground = TextPrimary,
                BorderBrush = BorderSubtle,
                Padding = new Thickness(8),
                FontSize = 13
            };
        }

        private static ComboBox CreateDarkComboBox(string[] items)
        {
            ComboBox cb = new ComboBox
            {
                FontSize = 13,
                Padding = new Thickness(6, 4, 6, 4)
            };
            foreach (string item in items)
            {
                cb.Items.Add(item);
            }
            return cb;
        }

        private static Grid CreateFormGrid()
        {
            Grid g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(135) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            return g;
        }

        private static void AddFormRow(Grid grid, int rowIndex, string label, UIElement control)
        {
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            TextBlock lbl = new TextBlock
            {
                Text = label,
                Foreground = TextMuted,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 5, 8, 5),
                FontSize = 12.5
            };
            Grid.SetRow(lbl, rowIndex);
            Grid.SetColumn(lbl, 0);
            grid.Children.Add(lbl);

            FrameworkElement fe = control as FrameworkElement;
            if (fe != null) fe.Margin = new Thickness(0, 4, 0, 4);
            Grid.SetRow(control, rowIndex);
            Grid.SetColumn(control, 1);
            grid.Children.Add(control);
        }
    }
}
