using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace VNTranslator.Services
{
    /// <summary>
    /// Fast perceptual change detector using downsampled grayscale thumbnails.
    /// Used both to avoid redundant OCR/LLM calls and to detect when visual novel
    /// typewriter animation has finished rendering.
    /// </summary>
    public class ImageChangeDetector
    {
        private const int ThumbWidth = 64;
        private const int ThumbHeight = 32;

        public byte[] ComputeFingerprint(Bitmap bitmap)
        {
            if (bitmap == null) throw new ArgumentNullException("bitmap");

            using (Bitmap small = new Bitmap(ThumbWidth, ThumbHeight, PixelFormat.Format24bppRgb))
            using (Graphics g = Graphics.FromImage(small))
            {
                g.InterpolationMode = InterpolationMode.Bilinear;
                g.DrawImage(bitmap, 0, 0, ThumbWidth, ThumbHeight);

                Rectangle rect = new Rectangle(0, 0, ThumbWidth, ThumbHeight);
                BitmapData data = small.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format24bppRgb);
                try
                {
                    int stride = data.Stride;
                    byte[] raw = new byte[stride * ThumbHeight];
                    Marshal.Copy(data.Scan0, raw, 0, raw.Length);

                    byte[] gray = new byte[ThumbWidth * ThumbHeight];
                    int idx = 0;
                    for (int y = 0; y < ThumbHeight; y++)
                    {
                        int rowOffset = y * stride;
                        for (int x = 0; x < ThumbWidth; x++)
                        {
                            int px = rowOffset + x * 3;
                            byte b = raw[px];
                            byte gCol = raw[px + 1];
                            byte r = raw[px + 2];
                            // Standard luminance approximation
                            gray[idx++] = (byte)((r * 77 + gCol * 150 + b * 29) >> 8);
                        }
                    }
                    return gray;
                }
                finally
                {
                    small.UnlockBits(data);
                }
            }
        }

        /// <summary>
        /// Returns mean absolute pixel luminance difference (0.0 to 255.0).
        /// </summary>
        public double ComputeMeanDiff(byte[] a, byte[] b)
        {
            if (a == null || b == null || a.Length != b.Length)
            {
                return 255.0;
            }

            long total = 0;
            for (int i = 0; i < a.Length; i++)
            {
                int diff = a[i] - b[i];
                if (diff < 0) diff = -diff;
                total += diff;
            }
            return (double)total / a.Length;
        }
    }
}
