using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using VNTranslator.Models;
using VNTranslator.Native;

namespace VNTranslator.UI
{
    /// <summary>
    /// Transparent / opaque translation overlay window with:
    /// 1. WDA_EXCLUDEFROMCAPTURE so OCR NEVER sees the overlay content.
    /// 2. WS_EX_TRANSPARENT click-through toggle so clicks pass straight to the game underneath.
    /// 3. Smooth drag & resize in edit mode, completely chrome-free in click-through mode.
    /// </summary>
    public class OverlayWindow : Window
    {
        private readonly Border _outerBorder;
        private readonly Border _headerBar;
        private readonly TextBlock _headerTitle;
        private readonly OutlinedTextBlock _sourceTextBlock;
        private readonly OutlinedTextBlock _translatedTextBlock;
        private readonly TextBlock _statusBadge;
        private readonly Thumb _resizeThumb;

        private IntPtr _hwnd = IntPtr.Zero;
        private bool _clickThrough;
        private bool _captureExcluded;

        public event EventHandler RequestToggleClickThrough;
        public event EventHandler RequestOpenSettings;
        public event EventHandler BoundsChangedByUser;

        public bool IsCaptureExcluded
        {
            get { return _captureExcluded; }
        }

        public bool IsClickThrough
        {
            get { return _clickThrough; }
        }

        public OverlayWindow()
        {
            Title = "VN Translator Overlay";
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            Topmost = true;
            ShowInTaskbar = false;
            ResizeMode = ResizeMode.NoResize;
            MinWidth = 160;
            MinHeight = 64;

            _outerBorder = new Border
            {
                CornerRadius = new CornerRadius(10),
                BorderThickness = new Thickness(1.5),
                BorderBrush = new SolidColorBrush(Color.FromArgb(180, 56, 189, 248)),
                Background = new SolidColorBrush(Color.FromArgb(200, 15, 20, 30)),
                Padding = new Thickness(14, 10, 14, 10)
            };

            Grid rootGrid = new Grid();
            rootGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            rootGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            // Drag header (only shown when ClickThrough == false)
            _headerBar = new Border
            {
                Background = new SolidColorBrush(Color.FromArgb(165, 24, 34, 52)),
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(8, 4, 6, 4),
                Margin = new Thickness(0, 0, 0, 8),
                Cursor = Cursors.SizeAll
            };
            _headerBar.MouseLeftButtonDown += HeaderBar_MouseLeftButtonDown;

            DockPanel headerDock = new DockPanel();
            StackPanel headerButtons = new StackPanel { Orientation = Orientation.Horizontal };
            DockPanel.SetDock(headerButtons, Dock.Right);

            Button lockBtn = CreateMiniButton("🔒 鎖定穿透 (F8)");
            lockBtn.Click += delegate
            {
                if (RequestToggleClickThrough != null) RequestToggleClickThrough(this, EventArgs.Empty);
            };
            Button settingsBtn = CreateMiniButton("⚙ 控制面板");
            settingsBtn.Margin = new Thickness(6, 0, 0, 0);
            settingsBtn.Click += delegate
            {
                if (RequestOpenSettings != null) RequestOpenSettings(this, EventArgs.Empty);
            };
            headerButtons.Children.Add(lockBtn);
            headerButtons.Children.Add(settingsBtn);

            _headerTitle = new TextBlock
            {
                Text = "⠿ 拖曳調整翻譯框位置（可覆蓋在原對話框上）",
                Foreground = new SolidColorBrush(Color.FromRgb(186, 230, 253)),
                FontSize = 12,
                VerticalAlignment = VerticalAlignment.Center
            };

            headerDock.Children.Add(headerButtons);
            headerDock.Children.Add(_headerTitle);
            _headerBar.Child = headerDock;
            Grid.SetRow(_headerBar, 0);
            rootGrid.Children.Add(_headerBar);

            // Content area
            Grid contentGrid = new Grid();
            Grid.SetRow(contentGrid, 1);

            ScrollViewer scroller = new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Hidden,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
            };

            StackPanel textStack = new StackPanel { Orientation = Orientation.Vertical };

            _sourceTextBlock = new OutlinedTextBlock
            {
                Text = "",
                FontSize = 15,
                Fill = new SolidColorBrush(Color.FromRgb(203, 213, 225)),
                Stroke = Brushes.Black,
                StrokeThickness = 1.4,
                OutlineEnabled = true,
                Visibility = Visibility.Collapsed,
                Margin = new Thickness(0, 0, 0, 6)
            };

            _translatedTextBlock = new OutlinedTextBlock
            {
                Text = "翻譯顯示框已就緒。\n請先按 F11 框選遊戲對話範圍，調整此框位置後按 F8 開啟點擊穿透。",
                FontSize = 24,
                Fill = Brushes.White,
                Stroke = Brushes.Black,
                StrokeThickness = 2.0,
                OutlineEnabled = true
            };

            textStack.Children.Add(_sourceTextBlock);
            textStack.Children.Add(_translatedTextBlock);
            scroller.Content = textStack;
            contentGrid.Children.Add(scroller);

            // Subtle status pill at bottom-right (hidden when idle)
            _statusBadge = new TextBlock
            {
                Text = "",
                Foreground = new SolidColorBrush(Color.FromRgb(125, 211, 252)),
                Background = new SolidColorBrush(Color.FromArgb(140, 15, 23, 42)),
                Padding = new Thickness(6, 2, 6, 2),
                FontSize = 11,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Bottom,
                Visibility = Visibility.Collapsed
            };
            contentGrid.Children.Add(_statusBadge);

            // Resize thumb at bottom-right (only shown in edit mode)
            _resizeThumb = new Thumb
            {
                Width = 18,
                Height = 18,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Bottom,
                Cursor = Cursors.SizeNWSE,
                Template = CreateResizeGripTemplate()
            };
            _resizeThumb.DragDelta += ResizeThumb_DragDelta;
            _resizeThumb.DragCompleted += delegate
            {
                if (BoundsChangedByUser != null) BoundsChangedByUser(this, EventArgs.Empty);
            };
            contentGrid.Children.Add(_resizeThumb);

            rootGrid.Children.Add(contentGrid);
            _outerBorder.Child = rootGrid;
            Content = _outerBorder;

            SourceInitialized += OverlayWindow_SourceInitialized;
            MouseLeftButtonDown += OverlayWindow_MouseLeftButtonDown;
        }

        private static Button CreateMiniButton(string text)
        {
            return new Button
            {
                Content = text,
                FontSize = 11,
                Padding = new Thickness(7, 2, 7, 2),
                Foreground = Brushes.White,
                Background = new SolidColorBrush(Color.FromRgb(30, 58, 95)),
                BorderBrush = new SolidColorBrush(Color.FromRgb(56, 189, 248)),
                BorderThickness = new Thickness(1),
                Cursor = Cursors.Hand
            };
        }

        private static ControlTemplate CreateResizeGripTemplate()
        {
            ControlTemplate template = new ControlTemplate(typeof(Thumb));
            FrameworkElementFactory border = new FrameworkElementFactory(typeof(Border));
            border.SetValue(Border.BackgroundProperty, Brushes.Transparent);
            FrameworkElementFactory text = new FrameworkElementFactory(typeof(TextBlock));
            text.SetValue(TextBlock.TextProperty, "◢");
            text.SetValue(TextBlock.ForegroundProperty, new SolidColorBrush(Color.FromArgb(200, 56, 189, 248)));
            text.SetValue(TextBlock.FontSizeProperty, 13.0);
            text.SetValue(TextBlock.HorizontalAlignmentProperty, HorizontalAlignment.Right);
            text.SetValue(TextBlock.VerticalAlignmentProperty, VerticalAlignment.Bottom);
            border.AppendChild(text);
            template.VisualTree = border;
            return template;
        }

        private void OverlayWindow_SourceInitialized(object sender, EventArgs e)
        {
            WindowInteropHelper helper = new WindowInteropHelper(this);
            _hwnd = helper.Handle;

            // 1. Exclude from screen capture (WDA_EXCLUDEFROMCAPTURE) so OCR never reads our own text!
            _captureExcluded = Win32.SetExcludeFromCapture(_hwnd, true);

            // 2. Hide from Alt+Tab
            Win32.SetToolWindowStyle(_hwnd);

            // 3. Apply initial click-through state
            Win32.SetClickThrough(_hwnd, _clickThrough);
        }

        private void HeaderBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (!_clickThrough && e.LeftButton == MouseButtonState.Pressed)
            {
                try
                {
                    DragMove();
                    if (BoundsChangedByUser != null) BoundsChangedByUser(this, EventArgs.Empty);
                }
                catch { }
            }
        }

        private void OverlayWindow_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (!_clickThrough && e.LeftButton == MouseButtonState.Pressed && e.OriginalSource != _resizeThumb)
            {
                try
                {
                    DragMove();
                    if (BoundsChangedByUser != null) BoundsChangedByUser(this, EventArgs.Empty);
                }
                catch { }
            }
        }

        private void ResizeThumb_DragDelta(object sender, DragDeltaEventArgs e)
        {
            if (_clickThrough) return;
            double newW = Width + e.HorizontalChange;
            double newH = Height + e.VerticalChange;
            if (newW >= MinWidth) Width = newW;
            if (newH >= MinHeight) Height = newH;
        }

        public void ApplyConfig(AppConfig cfg)
        {
            if (cfg == null) return;

            Color bgBase = ParseColor(cfg.BackgroundColorHex, Color.FromRgb(15, 20, 30));
            byte alpha = (byte)Math.Round(Math.Max(0.0, Math.Min(1.0, cfg.BackgroundOpacity)) * 255.0);
            _outerBorder.Background = new SolidColorBrush(Color.FromArgb(alpha, bgBase.R, bgBase.G, bgBase.B));

            Color textCol = ParseColor(cfg.TextColorHex, Colors.White);
            Color outlineCol = ParseColor(cfg.OutlineColorHex, Colors.Black);
            FontFamily ff = new FontFamily(cfg.FontFamily);
            TextAlignment align = string.Equals(cfg.TextAlignment, "Center", StringComparison.OrdinalIgnoreCase)
                ? TextAlignment.Center
                : TextAlignment.Left;

            _translatedTextBlock.FontFamily = ff;
            _translatedTextBlock.FontSize = cfg.FontSize;
            _translatedTextBlock.Fill = new SolidColorBrush(textCol);
            _translatedTextBlock.Stroke = new SolidColorBrush(outlineCol);
            _translatedTextBlock.OutlineEnabled = cfg.TextOutlineEnabled;
            _translatedTextBlock.StrokeThickness = cfg.OutlineThickness;
            _translatedTextBlock.TextAlignment = align;

            _sourceTextBlock.FontFamily = ff;
            _sourceTextBlock.FontSize = Math.Max(12, cfg.FontSize * 0.65);
            _sourceTextBlock.Stroke = new SolidColorBrush(outlineCol);
            _sourceTextBlock.OutlineEnabled = cfg.TextOutlineEnabled;
            _sourceTextBlock.TextAlignment = align;
            _sourceTextBlock.Visibility = (cfg.ShowSourceTextInOverlay && !string.IsNullOrWhiteSpace(_sourceTextBlock.Text))
                ? Visibility.Visible
                : Visibility.Collapsed;

            SetClickThrough(cfg.ClickThrough);
        }

        public void SetClickThrough(bool enabled)
        {
            _clickThrough = enabled;
            IsHitTestVisible = !enabled;
            if (_hwnd != IntPtr.Zero)
            {
                Win32.SetClickThrough(_hwnd, enabled);
            }

            if (enabled)
            {
                _headerBar.Visibility = Visibility.Collapsed;
                _resizeThumb.Visibility = Visibility.Collapsed;
                _outerBorder.BorderThickness = new Thickness(0);
            }
            else
            {
                _headerBar.Visibility = Visibility.Visible;
                _resizeThumb.Visibility = Visibility.Visible;
                _outerBorder.BorderThickness = new Thickness(1.5);
                _outerBorder.BorderBrush = new SolidColorBrush(Color.FromArgb(190, 56, 189, 248));
            }
        }

        public void SetTranslationText(string sourceText, string translatedText, bool showSource)
        {
            _sourceTextBlock.Text = sourceText ?? string.Empty;
            _sourceTextBlock.Visibility = (showSource && !string.IsNullOrWhiteSpace(sourceText))
                ? Visibility.Visible
                : Visibility.Collapsed;

            _translatedTextBlock.Text = translatedText ?? string.Empty;
            _statusBadge.Visibility = Visibility.Collapsed;
        }

        public void SetStatusHint(string status, bool isError)
        {
            if (string.IsNullOrWhiteSpace(status))
            {
                _statusBadge.Visibility = Visibility.Collapsed;
                return;
            }
            _statusBadge.Text = status;
            _statusBadge.Foreground = isError
                ? new SolidColorBrush(Color.FromRgb(252, 165, 165))
                : new SolidColorBrush(Color.FromRgb(125, 211, 252));
            _statusBadge.Visibility = Visibility.Visible;
        }

        public void SetBoundsPhysical(int x, int y, int width, int height)
        {
            int w = Math.Max(160, width);
            int h = Math.Max(64, height);

            if (_hwnd != IntPtr.Zero)
            {
                Win32.SetWindowPos(_hwnd, Win32.HWND_TOPMOST, x, y, w, h, Win32.SWP_NOACTIVATE);
            }
            else
            {
                Left = x;
                Top = y;
                Width = w;
                Height = h;
            }
        }

        public Win32.RECT GetBoundsPhysical()
        {
            Win32.RECT r;
            if (_hwnd != IntPtr.Zero && Win32.GetWindowRect(_hwnd, out r))
            {
                return r;
            }
            r.Left = (int)Left;
            r.Top = (int)Top;
            r.Right = r.Left + (int)ActualWidth;
            r.Bottom = r.Top + (int)ActualHeight;
            return r;
        }

        public IntPtr GetHandle()
        {
            return _hwnd;
        }

        private static Color ParseColor(string hex, Color fallback)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(hex)) return fallback;
                object converted = ColorConverter.ConvertFromString(hex.Trim());
                if (converted is Color) return (Color)converted;
            }
            catch { }
            return fallback;
        }
    }
}
