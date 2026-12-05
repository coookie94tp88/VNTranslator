using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using VNTranslator.Native;

namespace VNTranslator.UI
{
    /// <summary>
    /// Optional click-through, capture-excluded visual indicator showing the active OCR region.
    /// Because it uses WDA_EXCLUDEFROMCAPTURE + WS_EX_TRANSPARENT, it never interferes with OCR or game clicks.
    /// </summary>
    public class RegionPreviewWindow : Window
    {
        private IntPtr _hwnd = IntPtr.Zero;

        public RegionPreviewWindow()
        {
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            Topmost = true;
            ShowInTaskbar = false;
            ResizeMode = ResizeMode.NoResize;
            IsHitTestVisible = false;

            Grid root = new Grid();
            Rectangle dashedRect = new Rectangle
            {
                Stroke = new SolidColorBrush(Color.FromRgb(251, 113, 133)),
                StrokeThickness = 2.0,
                StrokeDashArray = new DoubleCollection { 5, 3 },
                Fill = Brushes.Transparent
            };

            Border tag = new Border
            {
                Background = new SolidColorBrush(Color.FromArgb(200, 190, 18, 60)),
                CornerRadius = new CornerRadius(3),
                Padding = new Thickness(5, 1, 5, 1),
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Top,
                Child = new TextBlock
                {
                    Text = "OCR 辨識範圍",
                    Foreground = Brushes.White,
                    FontSize = 10,
                    FontWeight = FontWeights.SemiBold
                }
            };

            root.Children.Add(dashedRect);
            root.Children.Add(tag);
            Content = root;

            SourceInitialized += OnSourceInitialized;
        }

        private void OnSourceInitialized(object sender, EventArgs e)
        {
            _hwnd = new WindowInteropHelper(this).Handle;
            Win32.SetExcludeFromCapture(_hwnd, true);
            Win32.SetToolWindowStyle(_hwnd);
            Win32.SetClickThrough(_hwnd, true);
        }

        public void SetRegionPhysical(int x, int y, int width, int height)
        {
            int w = Math.Max(20, width);
            int h = Math.Max(20, height);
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
    }
}
