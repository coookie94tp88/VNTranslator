using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Windows.Foundation;
using Windows.Globalization;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Storage.Streams;

namespace VNTranslator.Services
{
    public class OcrLanguageInfo
    {
        public string Tag { get; set; }
        public string DisplayName { get; set; }

        public override string ToString()
        {
            return string.Format("{0} ({1})", DisplayName, Tag);
        }
    }

    public class WinRtOcrService
    {
        private static readonly Regex CjkSpaceRegex = new Regex(
            @"(?<=[\u3000-\u303F\u3040-\u309F\u30A0-\u30FF\u4E00-\u9FFF\uFF00-\uFFEF])\s+(?=[\u3000-\u303F\u3040-\u309F\u30A0-\u30FF\u4E00-\u9FFF\uFF00-\uFFEF])",
            RegexOptions.Compiled);

        public List<OcrLanguageInfo> GetAvailableLanguages()
        {
            List<OcrLanguageInfo> list = new List<OcrLanguageInfo>();
            try
            {
                IReadOnlyList<Language> langs = OcrEngine.AvailableRecognizerLanguages;
                foreach (Language lang in langs)
                {
                    list.Add(new OcrLanguageInfo
                    {
                        Tag = lang.LanguageTag,
                        DisplayName = lang.DisplayName
                    });
                }
            }
            catch
            {
                // Ignore if WinRT OCR unavailable
            }
            return list;
        }

        public async Task<string> RecognizeAsync(Bitmap bitmap, string languageTag, bool cleanJapaneseSpaces)
        {
            if (bitmap == null) throw new ArgumentNullException("bitmap");

            OcrEngine engine = CreateEngine(languageTag);
            if (engine == null)
            {
                throw new InvalidOperationException(
                    string.Format("Windows OCR 尚未安裝語言套件「{0}」。請在 Windows 設定 -> 時間與語言 新增語言，或改用「Vision LLM 直接讀圖翻譯」模式。", languageTag));
            }

            byte[] pngBytes;
            using (MemoryStream ms = new MemoryStream())
            {
                bitmap.Save(ms, ImageFormat.Png);
                pngBytes = ms.ToArray();
            }

            using (InMemoryRandomAccessStream winrtStream = new InMemoryRandomAccessStream())
            {
                using (DataWriter writer = new DataWriter(winrtStream.GetOutputStreamAt(0)))
                {
                    writer.WriteBytes(pngBytes);
                    await AwaitWinRt(writer.StoreAsync()).ConfigureAwait(false);
                    await AwaitWinRt(writer.FlushAsync()).ConfigureAwait(false);
                    writer.DetachStream();
                }

                winrtStream.Seek(0);
                BitmapDecoder decoder = await AwaitWinRt(BitmapDecoder.CreateAsync(winrtStream)).ConfigureAwait(false);
                using (SoftwareBitmap softwareBitmap = await AwaitWinRt(decoder.GetSoftwareBitmapAsync(
                    BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied)).ConfigureAwait(false))
                {
                    OcrResult result = await AwaitWinRt(engine.RecognizeAsync(softwareBitmap)).ConfigureAwait(false);
                    if (result == null || result.Lines == null || result.Lines.Count == 0)
                    {
                        return string.Empty;
                    }

                    StringBuilder sb = new StringBuilder();
                    foreach (OcrLine line in result.Lines)
                    {
                        string text = line.Text;
                        if (string.IsNullOrWhiteSpace(text)) continue;

                        if (cleanJapaneseSpaces)
                        {
                            text = CleanCjkSpaces(text);
                        }

                        if (sb.Length > 0) sb.AppendLine();
                        sb.Append(text.Trim());
                    }
                    return sb.ToString().Trim();
                }
            }
        }

        private static Task<T> AwaitWinRt<T>(IAsyncOperation<T> op)
        {
            TaskCompletionSource<T> tcs = new TaskCompletionSource<T>();
            op.Completed = delegate(IAsyncOperation<T> asyncInfo, AsyncStatus status)
            {
                try
                {
                    if (status == AsyncStatus.Completed)
                    {
                        tcs.TrySetResult(asyncInfo.GetResults());
                    }
                    else if (status == AsyncStatus.Canceled)
                    {
                        tcs.TrySetCanceled();
                    }
                    else
                    {
                        Exception err = asyncInfo.ErrorCode;
                        tcs.TrySetException(err != null ? err : new InvalidOperationException("WinRT OCR 非同步呼叫失敗。"));
                    }
                }
                catch (Exception ex)
                {
                    tcs.TrySetException(ex);
                }
            };
            return tcs.Task;
        }

        public static string CleanCjkSpaces(string input)
        {
            if (string.IsNullOrEmpty(input)) return string.Empty;
            string cleaned = CjkSpaceRegex.Replace(input, "");
            cleaned = Regex.Replace(cleaned, @"\s+([。、！？「」『』（）…・!?])", "$1");
            cleaned = Regex.Replace(cleaned, @"([「『（！？!?])\s+(?=[\u3000-\u30FF\u4E00-\u9FFF])", "$1");
            return cleaned;
        }

        private static OcrEngine CreateEngine(string languageTag)
        {
            if (!string.IsNullOrWhiteSpace(languageTag))
            {
                try
                {
                    Language requested = new Language(languageTag);
                    if (OcrEngine.IsLanguageSupported(requested))
                    {
                        return OcrEngine.TryCreateFromLanguage(requested);
                    }
                }
                catch
                {
                    // Fallback to prefix match
                }

                string prefix = languageTag.Split('-')[0].ToLowerInvariant();
                foreach (Language lang in OcrEngine.AvailableRecognizerLanguages)
                {
                    if (lang.LanguageTag.ToLowerInvariant().StartsWith(prefix))
                    {
                        return OcrEngine.TryCreateFromLanguage(lang);
                    }
                }
            }

            return OcrEngine.TryCreateFromUserProfileLanguages();
        }
    }
}
