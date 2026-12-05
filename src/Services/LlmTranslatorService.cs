using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using VNTranslator.Models;

namespace VNTranslator.Services
{
    public class TranslationTurn
    {
        public string Source { get; set; }
        public string Translation { get; set; }
    }

    public class LlmTranslationResult
    {
        public string SourceText { get; set; }
        public string TranslatedText { get; set; }
        public long ElapsedMs { get; set; }
    }

    public class LlmTranslatorService : IDisposable
    {
        private readonly HttpClient _http;
        private readonly NoApiTranslatorService _noApi;
        private readonly object _historyLock = new object();
        private readonly List<TranslationTurn> _history = new List<TranslationTurn>();
        private readonly JavaScriptSerializer _json = new JavaScriptSerializer();

        public LlmTranslatorService() : this(null)
        {
        }

        public LlmTranslatorService(HttpMessageHandler handler)
        {
            _http = handler != null ? new HttpClient(handler) : new HttpClient();
            _http.Timeout = TimeSpan.FromSeconds(120);
            _noApi = new NoApiTranslatorService(handler);
            _json.MaxJsonLength = 32 * 1024 * 1024;
        }

        public void ClearHistory()
        {
            lock (_historyLock)
            {
                _history.Clear();
            }
        }

        public int GetHistoryCount()
        {
            lock (_historyLock)
            {
                return _history.Count;
            }
        }

        public void AddHistory(string source, string translation, int maxCount)
        {
            if (maxCount <= 0 || string.IsNullOrWhiteSpace(translation)) return;
            lock (_historyLock)
            {
                _history.Add(new TranslationTurn
                {
                    Source = source ?? string.Empty,
                    Translation = translation
                });
                while (_history.Count > maxCount)
                {
                    _history.RemoveAt(0);
                }
            }
        }

        private List<TranslationTurn> SnapshotHistory(int maxCount)
        {
            List<TranslationTurn> copy = new List<TranslationTurn>();
            if (maxCount <= 0) return copy;
            lock (_historyLock)
            {
                int start = Math.Max(0, _history.Count - maxCount);
                for (int i = start; i < _history.Count; i++)
                {
                    copy.Add(_history[i]);
                }
            }
            return copy;
        }

        public string BuildSystemPrompt(AppConfig config, bool visionMode)
        {
            StringBuilder sb = new StringBuilder();
            if (!string.IsNullOrWhiteSpace(config.CustomSystemPrompt))
            {
                sb.AppendLine(config.CustomSystemPrompt.Trim());
            }
            else
            {
                sb.AppendLine("你是一位專業的視覺小說翻譯師，請將來源文字自然流暢地翻譯成目標語言，只輸出譯文。");
            }

            sb.AppendLine();
            sb.AppendFormat("來源語言：{0}", config.SourceLanguageName).AppendLine();
            sb.AppendFormat("目標語言：{0}", config.TargetLanguageName).AppendLine();

            if (visionMode)
            {
                sb.AppendLine("目前為圖片辨識模式：請直接辨識圖片中的對話文字並翻譯成目標語言。忽略非對話的遊戲 UI 按鈕（如 AUTO、SKIP、SAVE、LOAD、LOG 等）。若圖片中沒有對話文字，只回覆空字串。");
            }

            if (!string.IsNullOrWhiteSpace(config.GlossaryText))
            {
                sb.AppendLine();
                sb.AppendLine("專有名詞 / 角色名稱對照表（請務必遵守）：");
                sb.AppendLine(config.GlossaryText.Trim());
            }

            return sb.ToString().Trim();
        }

        public async Task<LlmTranslationResult> TranslateTextAsync(
            string sourceText,
            AppConfig config,
            CancellationToken ct)
        {
            if (string.IsNullOrWhiteSpace(sourceText))
            {
                return new LlmTranslationResult { SourceText = "", TranslatedText = "", ElapsedMs = 0 };
            }

            if (NoApiTranslatorService.IsNoApiProvider(config.Provider))
            {
                return await _noApi.TranslateAsync(sourceText, config, ct).ConfigureAwait(false);
            }

            EnsureApiConfigured(config);

            System.Diagnostics.Stopwatch sw = System.Diagnostics.Stopwatch.StartNew();
            string systemPrompt = BuildSystemPrompt(config, false);
            List<TranslationTurn> history = SnapshotHistory(config.ContextHistoryCount);

            string translated;
            string provider = (config.Provider ?? "OpenAI").Trim();

            if (string.Equals(provider, "Gemini", StringComparison.OrdinalIgnoreCase))
            {
                translated = await CallGeminiAsync(systemPrompt, history, sourceText, null, config, ct).ConfigureAwait(false);
            }
            else if (string.Equals(provider, "Anthropic", StringComparison.OrdinalIgnoreCase))
            {
                translated = await CallAnthropicAsync(systemPrompt, history, sourceText, null, config, ct).ConfigureAwait(false);
            }
            else
            {
                translated = await CallOpenAiCompatibleAsync(systemPrompt, history, sourceText, null, config, ct).ConfigureAwait(false);
            }

            sw.Stop();
            translated = (translated ?? string.Empty).Trim();
            AddHistory(sourceText, translated, config.ContextHistoryCount);

            return new LlmTranslationResult
            {
                SourceText = sourceText,
                TranslatedText = translated,
                ElapsedMs = sw.ElapsedMilliseconds
            };
        }

        public async Task<LlmTranslationResult> TranslateImageAsync(
            byte[] pngBytes,
            AppConfig config,
            CancellationToken ct)
        {
            if (pngBytes == null || pngBytes.Length == 0)
            {
                return new LlmTranslationResult { SourceText = "", TranslatedText = "", ElapsedMs = 0 };
            }

            if (NoApiTranslatorService.IsNoApiProvider(config.Provider))
            {
                throw new InvalidOperationException("免 API / 離線翻譯模式請使用「WindowsOCR」螢幕文字辨識模式（不支援 Vision LLM 直接讀圖）。");
            }

            EnsureApiConfigured(config);

            System.Diagnostics.Stopwatch sw = System.Diagnostics.Stopwatch.StartNew();
            string systemPrompt = BuildSystemPrompt(config, true);
            List<TranslationTurn> history = SnapshotHistory(config.ContextHistoryCount);
            string base64 = Convert.ToBase64String(pngBytes);
            string userInstruction = string.Format(
                "請辨識這張遊戲截圖中的{0}對話文字，並直接輸出自然流暢的{1}翻譯（只輸出譯文）。",
                config.SourceLanguageName,
                config.TargetLanguageName);

            string translated;
            string provider = (config.Provider ?? "OpenAI").Trim();

            if (string.Equals(provider, "Gemini", StringComparison.OrdinalIgnoreCase))
            {
                translated = await CallGeminiAsync(systemPrompt, history, userInstruction, base64, config, ct).ConfigureAwait(false);
            }
            else if (string.Equals(provider, "Anthropic", StringComparison.OrdinalIgnoreCase))
            {
                translated = await CallAnthropicAsync(systemPrompt, history, userInstruction, base64, config, ct).ConfigureAwait(false);
            }
            else
            {
                translated = await CallOpenAiCompatibleAsync(systemPrompt, history, userInstruction, base64, config, ct).ConfigureAwait(false);
            }

            sw.Stop();
            translated = (translated ?? string.Empty).Trim();
            AddHistory("[截圖對話]", translated, config.ContextHistoryCount);

            return new LlmTranslationResult
            {
                SourceText = "[Vision LLM 讀圖]",
                TranslatedText = translated,
                ElapsedMs = sw.ElapsedMilliseconds
            };
        }

        public async Task<string> TestConnectionAsync(AppConfig config, CancellationToken ct)
        {
            if (!NoApiTranslatorService.IsNoApiProvider(config.Provider))
            {
                EnsureApiConfigured(config);
            }
            AppConfig testCfg = new AppConfig
            {
                Provider = config.Provider,
                ApiBaseUrl = config.ApiBaseUrl,
                ApiKey = config.ApiKey,
                Model = config.Model,
                Temperature = 0.0,
                TimeoutSeconds = config.TimeoutSeconds,
                SourceLanguageTag = "ja",
                SourceLanguageName = "日文 (Japanese)",
                TargetLanguageName = "繁體中文 (Traditional Chinese)",
                ContextHistoryCount = 0,
                CustomSystemPrompt = "只輸出翻譯結果。"
            };

            LlmTranslationResult res = await TranslateTextAsync("こんにちは！接続テストです。", testCfg, ct).ConfigureAwait(false);
            return res.TranslatedText;
        }

        private static void EnsureApiConfigured(AppConfig config)
        {
            if (string.IsNullOrWhiteSpace(config.Model))
            {
                throw new InvalidOperationException("尚未設定模型名稱 (Model)。");
            }

            bool isLocal = !string.IsNullOrWhiteSpace(config.ApiBaseUrl) &&
                           (config.ApiBaseUrl.IndexOf("localhost", StringComparison.OrdinalIgnoreCase) >= 0 ||
                            config.ApiBaseUrl.IndexOf("127.0.0.1", StringComparison.OrdinalIgnoreCase) >= 0);

            if (!isLocal && string.IsNullOrWhiteSpace(config.ApiKey))
            {
                throw new InvalidOperationException("尚未輸入 API Key。請在控制面板填寫 API Key 後再試一次。");
            }
        }

        private async Task<string> CallOpenAiCompatibleAsync(
            string systemPrompt,
            List<TranslationTurn> history,
            string userText,
            string base64Png,
            AppConfig config,
            CancellationToken ct)
        {
            string baseUrl = string.IsNullOrWhiteSpace(config.ApiBaseUrl)
                ? "https://api.openai.com/v1"
                : config.ApiBaseUrl.Trim().TrimEnd('/');

            string endpoint = baseUrl.EndsWith("/chat/completions", StringComparison.OrdinalIgnoreCase)
                ? baseUrl
                : baseUrl + "/chat/completions";

            List<object> messages = new List<object>();
            messages.Add(new Dictionary<string, object>
            {
                { "role", "system" },
                { "content", systemPrompt }
            });

            foreach (TranslationTurn turn in history)
            {
                if (!string.IsNullOrWhiteSpace(turn.Source))
                {
                    messages.Add(new Dictionary<string, object> { { "role", "user" }, { "content", turn.Source } });
                }
                if (!string.IsNullOrWhiteSpace(turn.Translation))
                {
                    messages.Add(new Dictionary<string, object> { { "role", "assistant" }, { "content", turn.Translation } });
                }
            }

            if (string.IsNullOrEmpty(base64Png))
            {
                messages.Add(new Dictionary<string, object>
                {
                    { "role", "user" },
                    { "content", userText }
                });
            }
            else
            {
                List<object> contentParts = new List<object>();
                contentParts.Add(new Dictionary<string, object>
                {
                    { "type", "text" },
                    { "text", userText }
                });
                contentParts.Add(new Dictionary<string, object>
                {
                    { "type", "image_url" },
                    { "image_url", new Dictionary<string, object> { { "url", "data:image/png;base64," + base64Png } } }
                });
                messages.Add(new Dictionary<string, object>
                {
                    { "role", "user" },
                    { "content", contentParts }
                });
            }

            Dictionary<string, object> payload = new Dictionary<string, object>
            {
                { "model", config.Model.Trim() },
                { "messages", messages },
                { "temperature", config.Temperature }
            };

            string body = _json.Serialize(payload);
            using (HttpRequestMessage req = new HttpRequestMessage(HttpMethod.Post, endpoint))
            {
                if (!string.IsNullOrWhiteSpace(config.ApiKey))
                {
                    req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", config.ApiKey.Trim());
                }
                req.Content = new StringContent(body, Encoding.UTF8, "application/json");

                string responseJson = await SendWithTimeoutAsync(req, config.TimeoutSeconds, ct).ConfigureAwait(false);
                return ParseOpenAiResponse(responseJson);
            }
        }

        private async Task<string> CallGeminiAsync(
            string systemPrompt,
            List<TranslationTurn> history,
            string userText,
            string base64Png,
            AppConfig config,
            CancellationToken ct)
        {
            string baseUrl = string.IsNullOrWhiteSpace(config.ApiBaseUrl)
                ? "https://generativelanguage.googleapis.com/v1beta"
                : config.ApiBaseUrl.Trim().TrimEnd('/');

            string model = config.Model.Trim();
            if (model.StartsWith("models/", StringComparison.OrdinalIgnoreCase))
            {
                model = model.Substring("models/".Length);
            }

            string endpoint = string.Format("{0}/models/{1}:generateContent", baseUrl, Uri.EscapeDataString(model));

            List<object> contents = new List<object>();
            foreach (TranslationTurn turn in history)
            {
                if (!string.IsNullOrWhiteSpace(turn.Source))
                {
                    contents.Add(new Dictionary<string, object>
                    {
                        { "role", "user" },
                        { "parts", new object[] { new Dictionary<string, object> { { "text", turn.Source } } } }
                    });
                }
                if (!string.IsNullOrWhiteSpace(turn.Translation))
                {
                    contents.Add(new Dictionary<string, object>
                    {
                        { "role", "model" },
                        { "parts", new object[] { new Dictionary<string, object> { { "text", turn.Translation } } } }
                    });
                }
            }

            List<object> currentParts = new List<object>();
            currentParts.Add(new Dictionary<string, object> { { "text", userText } });
            if (!string.IsNullOrEmpty(base64Png))
            {
                currentParts.Add(new Dictionary<string, object>
                {
                    {
                        "inlineData", new Dictionary<string, object>
                        {
                            { "mimeType", "image/png" },
                            { "data", base64Png }
                        }
                    }
                });
            }

            contents.Add(new Dictionary<string, object>
            {
                { "role", "user" },
                { "parts", currentParts }
            });

            Dictionary<string, object> payload = new Dictionary<string, object>
            {
                {
                    "systemInstruction", new Dictionary<string, object>
                    {
                        { "parts", new object[] { new Dictionary<string, object> { { "text", systemPrompt } } } }
                    }
                },
                { "contents", contents },
                {
                    "generationConfig", new Dictionary<string, object>
                    {
                        { "temperature", config.Temperature }
                    }
                }
            };

            string body = _json.Serialize(payload);
            using (HttpRequestMessage req = new HttpRequestMessage(HttpMethod.Post, endpoint))
            {
                if (!string.IsNullOrWhiteSpace(config.ApiKey))
                {
                    req.Headers.TryAddWithoutValidation("x-goog-api-key", config.ApiKey.Trim());
                }
                req.Content = new StringContent(body, Encoding.UTF8, "application/json");

                string responseJson = await SendWithTimeoutAsync(req, config.TimeoutSeconds, ct).ConfigureAwait(false);
                return ParseGeminiResponse(responseJson);
            }
        }

        private async Task<string> CallAnthropicAsync(
            string systemPrompt,
            List<TranslationTurn> history,
            string userText,
            string base64Png,
            AppConfig config,
            CancellationToken ct)
        {
            string baseUrl = string.IsNullOrWhiteSpace(config.ApiBaseUrl)
                ? "https://api.anthropic.com/v1"
                : config.ApiBaseUrl.Trim().TrimEnd('/');

            string endpoint = baseUrl.EndsWith("/messages", StringComparison.OrdinalIgnoreCase)
                ? baseUrl
                : baseUrl + "/messages";

            List<object> messages = new List<object>();
            foreach (TranslationTurn turn in history)
            {
                if (!string.IsNullOrWhiteSpace(turn.Source) && !string.IsNullOrWhiteSpace(turn.Translation))
                {
                    messages.Add(new Dictionary<string, object> { { "role", "user" }, { "content", turn.Source } });
                    messages.Add(new Dictionary<string, object> { { "role", "assistant" }, { "content", turn.Translation } });
                }
            }

            if (string.IsNullOrEmpty(base64Png))
            {
                messages.Add(new Dictionary<string, object>
                {
                    { "role", "user" },
                    { "content", userText }
                });
            }
            else
            {
                List<object> contentParts = new List<object>();
                contentParts.Add(new Dictionary<string, object>
                {
                    { "type", "image" },
                    {
                        "source", new Dictionary<string, object>
                        {
                            { "type", "base64" },
                            { "media_type", "image/png" },
                            { "data", base64Png }
                        }
                    }
                });
                contentParts.Add(new Dictionary<string, object>
                {
                    { "type", "text" },
                    { "text", userText }
                });
                messages.Add(new Dictionary<string, object>
                {
                    { "role", "user" },
                    { "content", contentParts }
                });
            }

            Dictionary<string, object> payload = new Dictionary<string, object>
            {
                { "model", config.Model.Trim() },
                { "max_tokens", 1024 },
                { "temperature", config.Temperature },
                { "system", systemPrompt },
                { "messages", messages }
            };

            string body = _json.Serialize(payload);
            using (HttpRequestMessage req = new HttpRequestMessage(HttpMethod.Post, endpoint))
            {
                req.Headers.TryAddWithoutValidation("x-api-key", config.ApiKey.Trim());
                req.Headers.TryAddWithoutValidation("anthropic-version", "2023-06-01");
                req.Content = new StringContent(body, Encoding.UTF8, "application/json");

                string responseJson = await SendWithTimeoutAsync(req, config.TimeoutSeconds, ct).ConfigureAwait(false);
                return ParseAnthropicResponse(responseJson);
            }
        }

        private async Task<string> SendWithTimeoutAsync(HttpRequestMessage req, int timeoutSeconds, CancellationToken ct)
        {
            using (CancellationTokenSource timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct))
            {
                timeoutCts.CancelAfter(TimeSpan.FromSeconds(Math.Max(5, timeoutSeconds)));
                HttpResponseMessage resp;
                try
                {
                    resp = await _http.SendAsync(req, timeoutCts.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    if (ct.IsCancellationRequested) throw;
                    throw new TimeoutException(string.Format("LLM API 請求逾時（超過 {0} 秒）。", timeoutSeconds));
                }

                using (resp)
                {
                    string text = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
                    if (!resp.IsSuccessStatusCode)
                    {
                        string detail = ExtractErrorMessage(text);
                        string hint = "";
                        if (resp.StatusCode == HttpStatusCode.Unauthorized || resp.StatusCode == HttpStatusCode.Forbidden)
                        {
                            hint = "（請檢查 API Key 是否正確）";
                        }
                        else if ((int)resp.StatusCode == 429)
                        {
                            hint = "（已達 API 速率或額度上限，請稍後再試）";
                        }
                        throw new InvalidOperationException(
                            string.Format("API 錯誤 HTTP {0}{1}: {2}", (int)resp.StatusCode, hint, detail));
                    }
                    return text;
                }
            }
        }

        private string ParseOpenAiResponse(string json)
        {
            Dictionary<string, object> root = _json.Deserialize<Dictionary<string, object>>(json);
            object choicesObj;
            if (root == null || !root.TryGetValue("choices", out choicesObj))
            {
                throw new InvalidOperationException("OpenAI API 回傳格式異常：缺少 choices。");
            }

            System.Collections.IList choices = choicesObj as System.Collections.IList;
            if (choices == null || choices.Count == 0) return string.Empty;

            Dictionary<string, object> first = choices[0] as Dictionary<string, object>;
            if (first == null) return string.Empty;

            object msgObj;
            if (first.TryGetValue("message", out msgObj))
            {
                Dictionary<string, object> msg = msgObj as Dictionary<string, object>;
                if (msg != null && msg.ContainsKey("content"))
                {
                    object content = msg["content"];
                    if (content is string) return (string)content;
                }
            }
            return string.Empty;
        }

        private string ParseGeminiResponse(string json)
        {
            Dictionary<string, object> root = _json.Deserialize<Dictionary<string, object>>(json);
            object candObj;
            if (root == null || !root.TryGetValue("candidates", out candObj))
            {
                throw new InvalidOperationException("Gemini API 回傳格式異常：缺少 candidates。");
            }

            System.Collections.IList candidates = candObj as System.Collections.IList;
            if (candidates == null || candidates.Count == 0) return string.Empty;

            Dictionary<string, object> first = candidates[0] as Dictionary<string, object>;
            if (first == null || !first.ContainsKey("content")) return string.Empty;

            Dictionary<string, object> content = first["content"] as Dictionary<string, object>;
            if (content == null || !content.ContainsKey("parts")) return string.Empty;

            System.Collections.IList parts = content["parts"] as System.Collections.IList;
            if (parts == null) return string.Empty;

            StringBuilder sb = new StringBuilder();
            foreach (object partObj in parts)
            {
                Dictionary<string, object> part = partObj as Dictionary<string, object>;
                if (part != null && part.ContainsKey("text") && part["text"] is string)
                {
                    sb.Append((string)part["text"]);
                }
            }
            return sb.ToString();
        }

        private string ParseAnthropicResponse(string json)
        {
            Dictionary<string, object> root = _json.Deserialize<Dictionary<string, object>>(json);
            object contentObj;
            if (root == null || !root.TryGetValue("content", out contentObj))
            {
                throw new InvalidOperationException("Anthropic API 回傳格式異常：缺少 content。");
            }

            System.Collections.IList blocks = contentObj as System.Collections.IList;
            if (blocks == null) return string.Empty;

            StringBuilder sb = new StringBuilder();
            foreach (object blockObj in blocks)
            {
                Dictionary<string, object> block = blockObj as Dictionary<string, object>;
                if (block != null && block.ContainsKey("text") && block["text"] is string)
                {
                    sb.Append((string)block["text"]);
                }
            }
            return sb.ToString();
        }

        private string ExtractErrorMessage(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return "(無詳細訊息)";
            try
            {
                Dictionary<string, object> obj = _json.Deserialize<Dictionary<string, object>>(raw);
                if (obj != null && obj.ContainsKey("error"))
                {
                    Dictionary<string, object> err = obj["error"] as Dictionary<string, object>;
                    if (err != null && err.ContainsKey("message") && err["message"] is string)
                    {
                        return (string)err["message"];
                    }
                    if (obj["error"] is string)
                    {
                        return (string)obj["error"];
                    }
                }
            }
            catch
            {
                // Ignore parse failure
            }
            return raw.Length > 260 ? raw.Substring(0, 260) + "..." : raw;
        }

        public void Dispose()
        {
            _noApi.Dispose();
            _http.Dispose();
        }
    }
}
