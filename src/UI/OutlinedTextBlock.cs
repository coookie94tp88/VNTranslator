using System;
using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace VNTranslator.UI
{
    /// <summary>
    /// Renders crisp outlined (stroked) wrapped text in WPF so subtitles stay
    /// readable even when the overlay background is 100% transparent.
    /// </summary>
    public class OutlinedTextBlock : FrameworkElement
    {
        public static readonly DependencyProperty TextProperty =
            DependencyProperty.Register("Text", typeof(string), typeof(OutlinedTextBlock),
                new FrameworkPropertyMetadata(string.Empty,
                    FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender,
                    OnFormattedTextInvalidated));

        public static readonly DependencyProperty FillProperty =
            DependencyProperty.Register("Fill", typeof(Brush), typeof(OutlinedTextBlock),
                new FrameworkPropertyMetadata(Brushes.White, FrameworkPropertyMetadataOptions.AffectsRender));

        public static readonly DependencyProperty StrokeProperty =
            DependencyProperty.Register("Stroke", typeof(Brush), typeof(OutlinedTextBlock),
                new FrameworkPropertyMetadata(Brushes.Black, FrameworkPropertyMetadataOptions.AffectsRender));

        public static readonly DependencyProperty StrokeThicknessProperty =
            DependencyProperty.Register("StrokeThickness", typeof(double), typeof(OutlinedTextBlock),
                new FrameworkPropertyMetadata(2.0, FrameworkPropertyMetadataOptions.AffectsRender));

        public static readonly DependencyProperty OutlineEnabledProperty =
            DependencyProperty.Register("OutlineEnabled", typeof(bool), typeof(OutlinedTextBlock),
                new FrameworkPropertyMetadata(true, FrameworkPropertyMetadataOptions.AffectsRender));

        public static readonly DependencyProperty FontFamilyProperty =
            DependencyProperty.Register("FontFamily", typeof(FontFamily), typeof(OutlinedTextBlock),
                new FrameworkPropertyMetadata(new FontFamily("Microsoft JhengHei UI"),
                    FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender,
                    OnFormattedTextInvalidated));

        public static readonly DependencyProperty FontSizeProperty =
            DependencyProperty.Register("FontSize", typeof(double), typeof(OutlinedTextBlock),
                new FrameworkPropertyMetadata(24.0,
                    FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender,
                    OnFormattedTextInvalidated));

        public static readonly DependencyProperty FontWeightProperty =
            DependencyProperty.Register("FontWeight", typeof(FontWeight), typeof(OutlinedTextBlock),
                new FrameworkPropertyMetadata(FontWeights.SemiBold,
                    FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender,
                    OnFormattedTextInvalidated));

        public static readonly DependencyProperty TextAlignmentProperty =
            DependencyProperty.Register("TextAlignment", typeof(TextAlignment), typeof(OutlinedTextBlock),
                new FrameworkPropertyMetadata(TextAlignment.Left,
                    FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender,
                    OnFormattedTextInvalidated));

        private FormattedText _formattedText;
        private Geometry _textGeometry;
        private double _lastMaxWidth = -1;

        public string Text
        {
            get { return (string)GetValue(TextProperty); }
            set { SetValue(TextProperty, value); }
        }

        public Brush Fill
        {
            get { return (Brush)GetValue(FillProperty); }
            set { SetValue(FillProperty, value); }
        }

        public Brush Stroke
        {
            get { return (Brush)GetValue(StrokeProperty); }
            set { SetValue(StrokeProperty, value); }
        }

        public double StrokeThickness
        {
            get { return (double)GetValue(StrokeThicknessProperty); }
            set { SetValue(StrokeThicknessProperty, value); }
        }

        public bool OutlineEnabled
        {
            get { return (bool)GetValue(OutlineEnabledProperty); }
            set { SetValue(OutlineEnabledProperty, value); }
        }

        public FontFamily FontFamily
        {
            get { return (FontFamily)GetValue(FontFamilyProperty); }
            set { SetValue(FontFamilyProperty, value); }
        }

        public double FontSize
        {
            get { return (double)GetValue(FontSizeProperty); }
            set { SetValue(FontSizeProperty, value); }
        }

        public FontWeight FontWeight
        {
            get { return (FontWeight)GetValue(FontWeightProperty); }
            set { SetValue(FontWeightProperty, value); }
        }

        public TextAlignment TextAlignment
        {
            get { return (TextAlignment)GetValue(TextAlignmentProperty); }
            set { SetValue(TextAlignmentProperty, value); }
        }

        private static void OnFormattedTextInvalidated(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            OutlinedTextBlock ctrl = (OutlinedTextBlock)d;
            ctrl._formattedText = null;
            ctrl._textGeometry = null;
            ctrl._lastMaxWidth = -1;
        }

        private void EnsureFormattedText(double maxWidth)
        {
            double effectiveWidth = double.IsInfinity(maxWidth) || maxWidth <= 0 ? 10000 : maxWidth;
            if (_formattedText != null && Math.Abs(_lastMaxWidth - effectiveWidth) < 0.5)
            {
                return;
            }

            _lastMaxWidth = effectiveWidth;
            string text = Text ?? string.Empty;
            Typeface typeface = new Typeface(FontFamily, FontStyles.Normal, FontWeight, FontStretches.Normal);

            double pixelsPerDip = 1.0;
            try
            {
                pixelsPerDip = VisualTreeHelper.GetDpi(this).PixelsPerDip;
            }
            catch { }

            _formattedText = new FormattedText(
                text,
                CultureInfo.CurrentUICulture,
                FlowDirection.LeftToRight,
                typeface,
                FontSize,
                Brushes.Black,
                pixelsPerDip);

            _formattedText.MaxTextWidth = effectiveWidth;
            _formattedText.TextAlignment = TextAlignment;
            _formattedText.Trimming = TextTrimming.None;
            _textGeometry = null;
        }

        protected override Size MeasureOverride(Size availableSize)
        {
            EnsureFormattedText(availableSize.Width);
            double w = double.IsInfinity(availableSize.Width) ? _formattedText.Width : Math.Min(availableSize.Width, Math.Max(_formattedText.Width, availableSize.Width));
            double h = Math.Ceiling(_formattedText.Height) + (OutlineEnabled ? StrokeThickness * 2 : 0) + 4;
            return new Size(Math.Max(0, w), Math.Max(0, h));
        }

        protected override void OnRender(DrawingContext drawingContext)
        {
            if (string.IsNullOrEmpty(Text)) return;

            double renderWidth = ActualWidth > 1 ? ActualWidth : 10000;
            EnsureFormattedText(renderWidth);

            if (OutlineEnabled && StrokeThickness > 0.1)
            {
                if (_textGeometry == null)
                {
                    _textGeometry = _formattedText.BuildGeometry(new Point(0, 0));
                }
                Pen pen = new Pen(Stroke, StrokeThickness * 2.0);
                pen.LineJoin = PenLineJoin.Round;
                drawingContext.DrawGeometry(null, pen, _textGeometry);
                drawingContext.DrawGeometry(Fill, null, _textGeometry);
            }
            else
            {
                _formattedText.SetForegroundBrush(Fill);
                drawingContext.DrawText(_formattedText, new Point(0, 0));
            }
        }
    }
}
