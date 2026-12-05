using System;
using System.Drawing;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using VNTranslator.Native;

namespace VNTranslator.UI
{
    /// <summary>
    /// Full-virtual-screen snipping overlay for manually dragging an OCR capture rectangle.
    /// Returns exact physical screen coordinates (multi-monitor & Per-Monitor DPI safe).
    /// </summary>
    public class RegionSelectorWindow : Window
    {
        private readonly Canvas _canvas;
        private readonly System.Windows.Shapes.Rectangle _selectionRect;
        private readonly Border _dimInfoPill;
        private readonly TextBlock _dimInfoText;

        private bool _dragging;
        private System.Windows.Point _startDip;
        private System.Windows.Point _startPhysical;

        public System.Drawing.Rectangle? SelectedRegionPhysical { get; private set; }

        public RegionSelectorWindow()
        {
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = new SolidColorBrush(System.Windows.Media.Color.FromArgb(95, 0, 0, 0));
            Topmost = true;
            ShowInTaskbar = false;
            ResizeMode = ResizeMode.NoResize;
            Cursor = Cursors.Cross;

            _canvas = new Canvas { Background = System.Windows.Media.Brushes.Transparent };

            Border hintBanner = new Border
            {
                Background = new SolidColorBrush(System.Windows.Media.Color.FromArgb(220, 15, 23, 42)),
                BorderBrush = new SolidColorBrush(System.Windows.Media.Color.FromRgb(56, 189, 248)),
                BorderThickness = new Thickness(1.5),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(16, 10, 16, 10)
            };
            hintBanner.Child = new TextBlock
            {
                Text = "🎯 按住滑鼠左鍵拖曳框選要辨識文字的對話框範圍（按 Esc 取消）",
                Foreground = System.Windows.Media.Brushes.White,
                FontSize = 15,
                FontWeight = FontWeights.SemiBold
            };
            Canvas.SetLeft(hintBanner, 32);
            Canvas.SetTop(hintBanner, 28);
            _canvas.Children.Add(hintBanner);

            _selectionRect = new System.Windows.Shapes.Rectangle
            {
                Stroke = new SolidColorBrush(System.Windows.Media.Color.FromRgb(56, 189, 248)),
                StrokeThickness = 2.5,
                Fill = new SolidColorBrush(System.Windows.Media.Color.FromArgb(45, 56, 189, 248)),
                Visibility = Visibility.Collapsed
            };
            _canvas.Children.Add(_selectionRect);

            _dimInfoText = new TextBlock
            {
                Foreground = System.Windows.Media.Brushes.White,
                FontSize = 12,
                FontWeight = FontWeights.Bold
            };
            _dimInfoPill = new Border
            {
                Background = new SolidColorBrush(System.Windows.Media.Color.FromArgb(220, 14, 116, 144)),
                CornerRadius = new CornerRadius(4),
                Padding = new Thickness(6, 2, 6, 2),
                Child = _dimInfoText,
                Visibility = Visibility.Collapsed
            };
            _canvas.Children.Add(_dimInfoPill);

            Content = _canvas;

            SourceInitialized += OnSourceInitialized;
            MouseLeftButtonDown += OnMouseDown;
            MouseMove += OnMouseMove;
            MouseLeftButtonUp += OnMouseUp;
            KeyDown += OnKeyDown;
        }

        private void OnSourceInitialized(object sender, EventArgs e)
        {
            IntPtr hwnd = new WindowInteropHelper(this).Handle;
            Win32.SetExcludeFromCapture(hwnd, true);
            Win32.RECT vScreen = Win32.GetVirtualScreenRect();
            Win32.SetWindowPos(hwnd, Win32.HWND_TOPMOST, vScreen.Left, vScreen.Top, vScreen.Width, vScreen.Height, Win32.SWP_SHOWWINDOW);
        }

        private void OnKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Escape)
            {
                SelectedRegionPhysical = null;
                DialogResult = false;
                Close();
            }
        }

        private void OnMouseDown(object sender, MouseButtonEventArgs e)
        {
            _dragging = true;
            _startDip = e.GetPosition(_canvas);
            _startPhysical = PointToScreen(_startDip);
            CaptureMouse();

            Canvas.SetLeft(_selectionRect, _startDip.X);
            Canvas.SetTop(_selectionRect, _startDip.Y);
            _selectionRect.Width = 0;
            _selectionRect.Height = 0;
            _selectionRect.Visibility = Visibility.Visible;
            _dimInfoPill.Visibility = Visibility.Visible;
        }

        private void OnMouseMove(object sender, MouseEventArgs e)
        {
            if (!_dragging) return;

            System.Windows.Point currentDip = e.GetPosition(_canvas);
            double left = Math.Min(_startDip.X, currentDip.X);
            double top = Math.Min(_startDip.Y, currentDip.Y);
            double width = Math.Abs(currentDip.X - _startDip.X);
            double height = Math.Abs(currentDip.Y - _startDip.Y);

            Canvas.SetLeft(_selectionRect, left);
            Canvas.SetTop(_selectionRect, top);
            _selectionRect.Width = width;
            _selectionRect.Height = height;

            System.Windows.Point curPhys = PointToScreen(currentDip);
            int pxW = (int)Math.Abs(curPhys.X - _startPhysical.X);
            int pxH = (int)Math.Abs(curPhys.Y - _startPhysical.Y);
            _dimInfoText.Text = string.Format("{0} × {1} px", pxW, pxH);
            Canvas.SetLeft(_dimInfoPill, left);
            Canvas.SetTop(_dimInfoPill, Math.Max(4, top - 26));
        }

        private void OnMouseUp(object sender, MouseButtonEventArgs e)
        {
            if (!_dragging) return;
            _dragging = false;
            ReleaseMouseCapture();

            System.Windows.Point endDip = e.GetPosition(_canvas);
            System.Windows.Point endPhysical = PointToScreen(endDip);

            int x = (int)Math.Round(Math.Min(_startPhysical.X, endPhysical.X));
            int y = (int)Math.Round(Math.Min(_startPhysical.Y, endPhysical.Y));
            int w = (int)Math.Round(Math.Abs(endPhysical.X - _startPhysical.X));
            int h = (int)Math.Round(Math.Abs(endPhysical.Y - _startPhysical.Y));

            if (w >= 20 && h >= 16)
            {
                SelectedRegionPhysical = new System.Drawing.Rectangle(x, y, w, h);
                DialogResult = true;
            }
            else
            {
                SelectedRegionPhysical = null;
                DialogResult = false;
            }
            Close();
        }
    }
}
