using System;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;

namespace VNTranslator.Models
{
    public class AppConfig
    {
        // --- LLM Provider Settings ---
        // "OpenAI" (OpenAI-compatible: OpenAI, DeepSeek, Groq, OpenRouter, Ollama, LM Studio)
        // "Gemini" (Google Gemini REST API)
        // "Anthropic" (Claude Messages API)
        public string Provider { get; set; }
        public string ApiBaseUrl { get; set; }
        public string ApiKey { get; set; }
        public string Model { get; set; }
        public double Temperature { get; set; }
        public int TimeoutSeconds { get; set; }

        // --- OCR & Language Settings ---
        // "WindowsOCR" (Offline WinRT OCR -> LLM text translation)
        // "VisionLLM"  (Multimodal LLM directly reads image & translates)
        public string OcrMode { get; set; }
        public string SourceLanguageTag { get; set; }
        public string SourceLanguageName { get; set; }
        public string TargetLanguageName { get; set; }
        public bool UpscaleForOcr { get; set; }
        public bool CleanJapaneseSpaces { get; set; }

        // --- Visual Novel Context & Prompt ---
        public int ContextHistoryCount { get; set; }
        public string GlossaryText { get; set; }
        public string CustomSystemPrompt { get; set; }

        // --- Capture Region (Physical Screen Pixels) ---
        public int CaptureX { get; set; }
        public int CaptureY { get; set; }
        public int CaptureWidth { get; set; }
        public int CaptureHeight { get; set; }
        public bool HasCaptureRegion { get; set; }

        // --- Auto Monitor & Debounce ---
        public bool AutoMonitorEnabled { get; set; }
        public int PollIntervalMs { get; set; }
        public int StabilityDelayMs { get; set; }
        public double PixelDiffThreshold { get; set; }
        public bool FallbackHideOverlayOnCapture { get; set; }

        // --- Overlay Appearance & Behavior (Physical Screen Pixels for Window Position) ---
        public int OverlayX { get; set; }
        public int OverlayY { get; set; }
        public int OverlayWidth { get; set; }
        public int OverlayHeight { get; set; }
        public bool ClickThrough { get; set; }
        public bool OverlayVisible { get; set; }
        public double BackgroundOpacity { get; set; }
        public string BackgroundColorHex { get; set; }
        public string TextColorHex { get; set; }
        public string OutlineColorHex { get; set; }
        public bool TextOutlineEnabled { get; set; }
        public double OutlineThickness { get; set; }
        public string FontFamily { get; set; }
        public double FontSize { get; set; }
        public bool ShowSourceTextInOverlay { get; set; }
        public string TextAlignment { get; set; } // "Left", "Center"

        public AppConfig()
        {
            Provider = "Gemini";
            ApiBaseUrl = "https://generativelanguage.googleapis.com/v1beta";
            ApiKey = "";
            Model = "gemini-2.5-flash";
            Temperature = 0.2;
            TimeoutSeconds = 30;

            OcrMode = "WindowsOCR";
            SourceLanguageTag = "ja";
            SourceLanguageName = "日文 (Japanese)";
            TargetLanguageName = "繁體中文 (Traditional Chinese)";
            UpscaleForOcr = true;
            CleanJapaneseSpaces = true;

            ContextHistoryCount = 6;
            GlossaryText = "";
            CustomSystemPrompt =
                "你是一位專業的視覺小說（Visual Novel）與遊戲在地化翻譯師。\n" +
                "請將來源文字自然、流暢且忠實地翻譯成目標語言，保留角色語氣、口癖、敬語與情感。\n" +
                "規則：\n" +
                "1. 只輸出翻譯結果本身，不要加任何解釋、註解、前後綴或引號以外的多餘文字。\n" +
                "2. 如果原文包含角色名稱（如「櫻：……」或兩行結構），請保持對應格式。\n" +
                "3. 修正輕微的 OCR 錯字，但不要憑空捏造內容。\n" +
                "4. 若畫面中沒有任何可翻譯的文字，請只輸出空字串。";

            CaptureX = 200;
            CaptureY = 650;
            CaptureWidth = 900;
            CaptureHeight = 220;
            HasCaptureRegion = false;

            AutoMonitorEnabled = false;
            PollIntervalMs = 350;
            StabilityDelayMs = 450;
            PixelDiffThreshold = 2.0;
            FallbackHideOverlayOnCapture = false;

            OverlayX = 200;
            OverlayY = 650;
            OverlayWidth = 900;
            OverlayHeight = 220;
            ClickThrough = false;
            OverlayVisible = true;
            BackgroundOpacity = 0.78;
            BackgroundColorHex = "#0F141E";
            TextColorHex = "#FFFFFF";
            OutlineColorHex = "#000000";
            TextOutlineEnabled = true;
            OutlineThickness = 2.0;
            FontFamily = "Microsoft JhengHei UI";
            FontSize = 24.0;
            ShowSourceTextInOverlay = false;
            TextAlignment = "Left";
        }

        public static string GetDefaultConfigPath()
        {
            string baseDir = AppDomain.CurrentDomain.BaseDirectory;
            return Path.Combine(baseDir, "config.json");
        }

        public static AppConfig Load(string path)
        {
            try
            {
                if (File.Exists(path))
                {
                    string json = File.ReadAllText(path, Encoding.UTF8);
                    JavaScriptSerializer ser = new JavaScriptSerializer();
                    AppConfig loaded = ser.Deserialize<AppConfig>(json);
                    if (loaded != null)
                    {
                        loaded.Sanitize();
                        return loaded;
                    }
                }
            }
            catch
            {
                // Fall back to defaults on corrupted config
            }
            return new AppConfig();
        }

        public void Save(string path)
        {
            Sanitize();
            JavaScriptSerializer ser = new JavaScriptSerializer();
            string raw = ser.Serialize(this);
            string formatted = FormatJson(raw);
            File.WriteAllText(path, formatted, Encoding.UTF8);
        }

        public void Sanitize()
        {
            if (string.IsNullOrWhiteSpace(Provider)) Provider = "Gemini";
            if (string.IsNullOrWhiteSpace(OcrMode)) OcrMode = "WindowsOCR";
            if (string.IsNullOrWhiteSpace(SourceLanguageTag)) SourceLanguageTag = "ja";
            if (string.IsNullOrWhiteSpace(SourceLanguageName)) SourceLanguageName = "日文 (Japanese)";
            if (string.IsNullOrWhiteSpace(TargetLanguageName)) TargetLanguageName = "繁體中文 (Traditional Chinese)";
            if (string.IsNullOrWhiteSpace(FontFamily)) FontFamily = "Microsoft JhengHei UI";
            if (string.IsNullOrWhiteSpace(BackgroundColorHex)) BackgroundColorHex = "#0F141E";
            if (string.IsNullOrWhiteSpace(TextColorHex)) TextColorHex = "#FFFFFF";
            if (string.IsNullOrWhiteSpace(OutlineColorHex)) OutlineColorHex = "#000000";
            if (string.IsNullOrWhiteSpace(TextAlignment)) TextAlignment = "Left";
            if (FontSize < 10) FontSize = 10;
            if (FontSize > 72) FontSize = 72;
            if (BackgroundOpacity < 0.0) BackgroundOpacity = 0.0;
            if (BackgroundOpacity > 1.0) BackgroundOpacity = 1.0;
            if (PollIntervalMs < 150) PollIntervalMs = 150;
            if (StabilityDelayMs < 0) StabilityDelayMs = 0;
            if (PixelDiffThreshold < 0.2) PixelDiffThreshold = 0.2;
            if (ContextHistoryCount < 0) ContextHistoryCount = 0;
            if (ContextHistoryCount > 20) ContextHistoryCount = 20;
            if (TimeoutSeconds < 5) TimeoutSeconds = 5;
            if (OverlayWidth < 120) OverlayWidth = 120;
            if (OverlayHeight < 50) OverlayHeight = 50;
            if (CaptureWidth < 20) CaptureWidth = 20;
            if (CaptureHeight < 20) CaptureHeight = 20;
        }

        private static string FormatJson(string json)
        {
            StringBuilder sb = new StringBuilder();
            bool inQuotes = false;
            bool escaped = false;
            int indent = 0;
            for (int i = 0; i < json.Length; i++)
            {
                char c = json[i];
                if (escaped)
                {
                    sb.Append(c);
                    escaped = false;
                    continue;
                }
                if (c == '\\' && inQuotes)
                {
                    sb.Append(c);
                    escaped = true;
                    continue;
                }
                if (c == '"')
                {
                    inQuotes = !inQuotes;
                    sb.Append(c);
                    continue;
                }
                if (!inQuotes)
                {
                    if (c == '{' || c == '[')
                    {
                        sb.Append(c);
                        sb.AppendLine();
                        indent++;
                        sb.Append(' ', indent * 2);
                    }
                    else if (c == '}' || c == ']')
                    {
                        sb.AppendLine();
                        indent = Math.Max(0, indent - 1);
                        sb.Append(' ', indent * 2);
                        sb.Append(c);
                    }
                    else if (c == ',')
                    {
                        sb.Append(c);
                        sb.AppendLine();
                        sb.Append(' ', indent * 2);
                    }
                    else if (c == ':')
                    {
                        sb.Append(": ");
                    }
                    else if (!char.IsWhiteSpace(c))
                    {
                        sb.Append(c);
                    }
                }
                else
                {
                    sb.Append(c);
                }
            }
            return sb.ToString();
        }
    }
}
