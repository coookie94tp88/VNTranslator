using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using VNTranslator.Native;

namespace VNTranslator.Services
{
    public class ScreenCaptureService
    {
        /// <summary>
        /// Captures a rectangle in physical screen coordinates.
        /// Any window with WDA_EXCLUDEFROMCAPTURE is automatically invisible to CopyFromScreen!
        /// </summary>
        public Bitmap CaptureRegion(int x, int y, int width, int height)
        {
            if (width <= 0 || height <= 0)
            {
                throw new ArgumentException("Capture width and height must be positive.");
            }

            Win32.RECT vScreen = Win32.GetVirtualScreenRect();
            int clampedX = Math.Max(vScreen.Left, Math.Min(x, vScreen.Right - 1));
            int clampedY = Math.Max(vScreen.Top, Math.Min(y, vScreen.Bottom - 1));
            int clampedW = Math.Max(1, Math.Min(width, vScreen.Right - clampedX));
            int clampedH = Math.Max(1, Math.Min(height, vScreen.Bottom - clampedY));

            Bitmap bmp = new Bitmap(clampedW, clampedH, PixelFormat.Format32bppArgb);
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.CopyFromScreen(clampedX, clampedY, 0, 0, new Size(clampedW, clampedH), CopyPixelOperation.SourceCopy);
            }
            return bmp;
        }

        /// <summary>
        /// Upscales small regions (2x bicubic) so Windows OCR reads small visual novel fonts much more reliably.
        /// </summary>
        public Bitmap PrepareForOcr(Bitmap source, bool upscale)
        {
            if (!upscale || source.Width >= 1400 || source.Height >= 600)
            {
                return new Bitmap(source);
            }

            int scale = (source.Height < 120) ? 2 : 2;
            int targetW = source.Width * scale;
            int targetH = source.Height * scale;

            Bitmap resized = new Bitmap(targetW, targetH, PixelFormat.Format32bppArgb);
            using (Graphics g = Graphics.FromImage(resized))
            {
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.SmoothingMode = SmoothingMode.HighQuality;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.DrawImage(source, 0, 0, targetW, targetH);
            }
            return resized;
        }

        /// <summary>
        /// Encodes a bitmap to PNG bytes for Vision LLM APIs (downscaling huge captures to save bandwidth/tokens).
        /// </summary>
        public byte[] EncodeToPngBytes(Bitmap source, int maxWidth)
        {
            Bitmap toEncode = source;
            bool ownsCopy = false;

            if (maxWidth > 0 && source.Width > maxWidth)
            {
                double ratio = (double)maxWidth / source.Width;
                int newH = Math.Max(1, (int)Math.Round(source.Height * ratio));
                toEncode = new Bitmap(maxWidth, newH, PixelFormat.Format24bppRgb);
                ownsCopy = true;
                using (Graphics g = Graphics.FromImage(toEncode))
                {
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    g.DrawImage(source, 0, 0, maxWidth, newH);
                }
            }

            try
            {
                using (MemoryStream ms = new MemoryStream())
                {
                    toEncode.Save(ms, ImageFormat.Png);
                    return ms.ToArray();
                }
            }
            finally
            {
                if (ownsCopy)
                {
                    toEncode.Dispose();
                }
            }
        }
    }
}
