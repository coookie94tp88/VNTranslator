using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using VNTranslator.Models;

namespace VNTranslator.Services
{
    /// <summary>
    /// Provides translation modes that require NO paid LLM API key:
    /// 1. FreeGoogle  - Free Google Translate web endpoint (no API key, 100+ languages, MyMemory fallback)
    /// 2. FreeBing    - Free Microsoft Edge Translator endpoint (no API key, natural ja->zh-Hant)
    /// 3. OfflineLocal - 100% offline local neural translation via persistent Python/Argos worker (no internet!)
    /// </summary>
    public class NoApiTranslatorService : IDisposable
    {
        private readonly HttpClient _http;
        private readonly JavaScriptSerializer _json = new JavaScriptSerializer();

        // Bing Edge free JWT cache
        private string _bingToken;
        private DateTime _bingTokenExpiryUtc = DateTime.MinValue;
        private readonly SemaphoreSlim _bingTokenLock = new SemaphoreSlim(1, 1);

        // Persistent offline Python worker
        private Process _offlineProc;
        private StreamWriter _offlineStdin;
        private StreamReader _offlineStdout;
        private readonly SemaphoreSlim _offlineLock = new SemaphoreSlim(1, 1);

        public NoApiTranslatorService() : this(null)
        {
        }

        public NoApiTranslatorService(HttpMessageHandler handler)
        {
            _http = handler != null ? new HttpClient(handler) : new HttpClient();
            _http.Timeout = TimeSpan.FromSeconds(30);
            _http.DefaultRequestHeaders.TryAddWithoutValidation(
                "User-Agent",
                "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/126.0.0.0 Safari/537.36");
            _json.MaxJsonLength = 16 * 1024 * 1024;
        }

        public static bool IsNoApiProvider(string provider)
        {
            if (string.IsNullOrWhiteSpace(provider)) return false;
            string p = provider.Trim();
            return string.Equals(p, "FreeGoogle", StringComparison.OrdinalIgnoreCase)
                || string.Equals(p, "FreeBing", StringComparison.OrdinalIgnoreCase)
                || string.Equals(p, "OfflineLocal", StringComparison.OrdinalIgnoreCase);
        }

        public async Task<LlmTranslationResult> TranslateAsync(string sourceText, AppConfig config, CancellationToken ct)
        {
            if (string.IsNullOrWhiteSpace(sourceText))
            {
                return new LlmTranslationResult { SourceText = "", TranslatedText = "", ElapsedMs = 0 };
            }

            Stopwatch sw = Stopwatch.StartNew();
            List<KeyValuePair<string, string>> glossary = ParseGlossary(config.GlossaryText);
            Dictionary<string, string> tokenMap;
            string preparedText = ApplyGlossaryPlaceholders(sourceText, glossary, out tokenMap);

            string provider = (config.Provider ?? "FreeGoogle").Trim();
            string translated;

            if (string.Equals(provider, "FreeBing", StringComparison.OrdinalIgnoreCase))
            {
                translated = await TranslateViaFreeBingAsync(preparedText, config, ct).ConfigureAwait(false);
            }
            else if (string.Equals(provider, "OfflineLocal", StringComparison.OrdinalIgnoreCase))
            {
                translated = await TranslateViaOfflineLocalAsync(preparedText, config, ct).ConfigureAwait(false);
            }
            else
            {
                translated = await TranslateViaFreeGoogleAsync(preparedText, config, ct).ConfigureAwait(false);
            }

            translated = RestoreGlossaryPlaceholders(translated, tokenMap);
            sw.Stop();

            return new LlmTranslationResult
            {
                SourceText = sourceText,
                TranslatedText = (translated ?? string.Empty).Trim(),
                ElapsedMs = sw.ElapsedMilliseconds
            };
        }

        // === 1. Free Google Translate (No API Key) ===
        private async Task<string> TranslateViaFreeGoogleAsync(string text, AppConfig config, CancellationToken ct)
        {
            string sl = MapToGoogleCode(config.SourceLanguageTag, config.SourceLanguageName, true);
            string tl = MapToGoogleCode("", config.TargetLanguageName, false);

            string url = string.Format(
                "https://translate.googleapis.com/translate_a/single?client=gtx&sl={0}&tl={1}&dt=t&q={2}",
                Uri.EscapeDataString(sl),
                Uri.EscapeDataString(tl),
                Uri.EscapeDataString(text));

            try
            {
                using (HttpRequestMessage req = new HttpRequestMessage(HttpMethod.Get, url))
                using (HttpResponseMessage resp = await _http.SendAsync(req, ct).ConfigureAwait(false))
                {
                    string body = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
                    if (!resp.IsSuccessStatusCode)
                    {
                        throw new InvalidOperationException("Google 免費翻譯 HTTP " + (int)resp.StatusCode);
                    }
                    return ParseGoogleFreeResponse(body);
                }
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch
            {
                // Fall through to MyMemory free endpoint outside catch (C# 5 compatibility)
            }

            return await TranslateViaMyMemoryAsync(text, sl, tl, ct).ConfigureAwait(false);
        }

        public string ParseGoogleFreeResponse(string json)
        {
            object rootObj = _json.DeserializeObject(json);
            IList root = rootObj as IList;
            if (root == null || root.Count == 0)
            {
                throw new InvalidOperationException("Google 免費翻譯回傳格式異常。");
            }

            IList segments = root[0] as IList;
            if (segments == null) return string.Empty;

            StringBuilder sb = new StringBuilder();
            foreach (object segObj in segments)
            {
                IList seg = segObj as IList;
                if (seg != null && seg.Count > 0 && seg[0] is string)
                {
                    sb.Append((string)seg[0]);
                }
            }
            return sb.ToString();
        }

        private async Task<string> TranslateViaMyMemoryAsync(string text, string sl, string tl, CancellationToken ct)
        {
            string langPair = string.Format("{0}|{1}", sl == "auto" ? "ja" : sl, tl);
            string url = string.Format(
                "https://api.mymemory.translated.net/get?q={0}&langpair={1}",
                Uri.EscapeDataString(text),
                Uri.EscapeDataString(langPair));

            using (HttpRequestMessage req = new HttpRequestMessage(HttpMethod.Get, url))
            using (HttpResponseMessage resp = await _http.SendAsync(req, ct).ConfigureAwait(false))
            {
                string body = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
                if (!resp.IsSuccessStatusCode)
                {
                    throw new InvalidOperationException("免費翻譯備援請求失敗 HTTP " + (int)resp.StatusCode);
                }

                Dictionary<string, object> root = _json.Deserialize<Dictionary<string, object>>(body);
                if (root != null && root.ContainsKey("responseData"))
                {
                    Dictionary<string, object> rd = root["responseData"] as Dictionary<string, object>;
                    if (rd != null && rd.ContainsKey("translatedText") && rd["translatedText"] is string)
                    {
                        return (string)rd["translatedText"];
                    }
                }
                throw new InvalidOperationException("免費翻譯回傳內容為空。");
            }
        }

        // === 2. Free Microsoft Edge / Bing Translator (No API Key) ===
        private async Task<string> TranslateViaFreeBingAsync(string text, AppConfig config, CancellationToken ct)
        {
            string token = await GetBingEdgeTokenAsync(ct).ConfigureAwait(false);
            string sl = MapToBingCode(config.SourceLanguageTag, config.SourceLanguageName, true);
            string tl = MapToBingCode("", config.TargetLanguageName, false);

            string fromParam = string.IsNullOrEmpty(sl) ? "" : ("&from=" + Uri.EscapeDataString(sl));
            string url = string.Format(
                "https://api-edge.cognitive.microsofttranslator.com/translate?api-version=3.0{0}&to={1}",
                fromParam,
                Uri.EscapeDataString(tl));

            object[] payload = new object[]
            {
                new Dictionary<string, object> { { "Text", text } }
            };
            string bodyJson = _json.Serialize(payload);

            using (HttpRequestMessage req = new HttpRequestMessage(HttpMethod.Post, url))
            {
                req.Headers.TryAddWithoutValidation("Authorization", "Bearer " + token);
                req.Content = new StringContent(bodyJson, Encoding.UTF8, "application/json");

                using (HttpResponseMessage resp = await _http.SendAsync(req, ct).ConfigureAwait(false))
                {
                    string respText = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
                    if (resp.StatusCode == HttpStatusCode.Unauthorized)
                    {
                        _bingToken = null;
                        _bingTokenExpiryUtc = DateTime.MinValue;
                    }
                    if (!resp.IsSuccessStatusCode)
                    {
                        throw new InvalidOperationException("Bing 免費翻譯 HTTP " + (int)resp.StatusCode + ": " + respText);
                    }
                    return ParseBingFreeResponse(respText);
                }
            }
        }

        private async Task<string> GetBingEdgeTokenAsync(CancellationToken ct)
        {
            await _bingTokenLock.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                if (!string.IsNullOrEmpty(_bingToken) && DateTime.UtcNow < _bingTokenExpiryUtc)
                {
                    return _bingToken;
                }

                using (HttpRequestMessage req = new HttpRequestMessage(HttpMethod.Get, "https://edge.microsoft.com/translate/auth"))
                using (HttpResponseMessage resp = await _http.SendAsync(req, ct).ConfigureAwait(false))
                {
                    string token = (await resp.Content.ReadAsStringAsync().ConfigureAwait(false) ?? "").Trim();
                    if (!resp.IsSuccessStatusCode || string.IsNullOrEmpty(token))
                    {
                        throw new InvalidOperationException("無法取得 Microsoft 免費翻譯憑證 (HTTP " + (int)resp.StatusCode + ")。");
                    }
                    _bingToken = token;
                    _bingTokenExpiryUtc = DateTime.UtcNow.AddMinutes(8);
                    return _bingToken;
                }
            }
            finally
            {
                _bingTokenLock.Release();
            }
        }

        public string ParseBingFreeResponse(string json)
        {
            object rootObj = _json.DeserializeObject(json);
            IList root = rootObj as IList;
            if (root == null || root.Count == 0)
            {
                throw new InvalidOperationException("Bing 免費翻譯回傳格式異常。");
            }

            Dictionary<string, object> first = root[0] as Dictionary<string, object>;
            if (first == null || !first.ContainsKey("translations")) return string.Empty;

            IList translations = first["translations"] as IList;
            if (translations == null || translations.Count == 0) return string.Empty;

            Dictionary<string, object> tr0 = translations[0] as Dictionary<string, object>;
            if (tr0 != null && tr0.ContainsKey("text") && tr0["text"] is string)
            {
                return (string)tr0["text"];
            }
            return string.Empty;
        }

        // === 3. 100% Offline Local Neural Translation (Argos Translate Python Worker) ===
        private async Task<string> TranslateViaOfflineLocalAsync(string text, AppConfig config, CancellationToken ct)
        {
            string sl = MapToArgosCode(config.SourceLanguageTag, config.SourceLanguageName, true);
            string tl = MapToArgosCode("", config.TargetLanguageName, false);

            await _offlineLock.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                EnsureOfflineWorkerStarted();

                Dictionary<string, object> reqObj = new Dictionary<string, object>
                {
                    { "text", text },
                    { "from", sl },
                    { "to", tl }
                };
                string reqLine = _json.Serialize(reqObj);
                await _offlineStdin.WriteLineAsync(reqLine).ConfigureAwait(false);
                await _offlineStdin.FlushAsync().ConfigureAwait(false);

                string respLine = await _offlineStdout.ReadLineAsync().ConfigureAwait(false);
                if (string.IsNullOrEmpty(respLine))
                {
                    StopOfflineWorker();
                    throw new InvalidOperationException("本機離線翻譯背景程式已意外終止。請先點擊「📦 安裝離線翻譯模型」確認環境正常。");
                }

                Dictionary<string, object> resp = _json.Deserialize<Dictionary<string, object>>(respLine);
                if (resp != null && resp.ContainsKey("ok") && resp["ok"] is bool && (bool)resp["ok"])
                {
                    return resp.ContainsKey("text") && resp["text"] is string ? (string)resp["text"] : string.Empty;
                }

                string err = (resp != null && resp.ContainsKey("error") && resp["error"] is string)
                    ? (string)resp["error"]
                    : "未知的本機離線翻譯錯誤";
                throw new InvalidOperationException(err);
            }
            finally
            {
                _offlineLock.Release();
            }
        }

        private void EnsureOfflineWorkerStarted()
        {
            if (_offlineProc != null && !_offlineProc.HasExited)
            {
                return;
            }

            StopOfflineWorker();

            string pythonExe = FindPythonExecutable();
            if (string.IsNullOrEmpty(pythonExe))
            {
                throw new InvalidOperationException(
                    "找不到可用的 Python 執行檔。若要使用完全離線翻譯，請安裝 Python 並點擊「📦 安裝離線翻譯模型」；或直接改用免安裝的「Google / Bing 免費翻譯（免 API Key）」。");
            }

            string scriptPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "scripts", "offline_translate.py");
            if (!File.Exists(scriptPath))
            {
                throw new InvalidOperationException("找不到離線翻譯腳本：" + scriptPath);
            }

            ProcessStartInfo psi = new ProcessStartInfo
            {
                FileName = pythonExe,
                Arguments = string.Format("-u \"{0}\"", scriptPath),
                UseShellExecute = false,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8
            };
            psi.EnvironmentVariables["PYTHONIOENCODING"] = "utf-8";

            _offlineProc = Process.Start(psi);
            _offlineStdin = new StreamWriter(_offlineProc.StandardInput.BaseStream, new UTF8Encoding(false));
            _offlineStdout = _offlineProc.StandardOutput;
        }

        public static string FindPythonExecutable()
        {
            List<string> localAppRoots = new List<string>();
            string envLocal = Environment.GetEnvironmentVariable("LOCALAPPDATA");
            if (!string.IsNullOrEmpty(envLocal)) localAppRoots.Add(envLocal);
            string sfLocal = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (!string.IsNullOrEmpty(sfLocal) && !localAppRoots.Contains(sfLocal)) localAppRoots.Add(sfLocal);
            string userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            if (!string.IsNullOrEmpty(userProfile))
            {
                string profLocal = Path.Combine(userProfile, @"AppData\Local");
                if (!localAppRoots.Contains(profLocal)) localAppRoots.Add(profLocal);
            }

            foreach (string root in localAppRoots)
            {
                string[] versions = new[] { "Python313", "Python312", "Python311", "Python310" };
                foreach (string ver in versions)
                {
                    string exe = Path.Combine(root, @"Programs\Python", ver, "python.exe");
                    if (File.Exists(exe)) return exe;
                }

                string pyRoot = Path.Combine(root, @"Programs\Python");
                if (Directory.Exists(pyRoot))
                {
                    foreach (string dir in Directory.GetDirectories(pyRoot, "Python*"))
                    {
                        string exe = Path.Combine(dir, "python.exe");
                        if (File.Exists(exe)) return exe;
                    }
                }
            }

            string[] globalCandidates = new[]
            {
                @"C:\Python313\python.exe",
                @"C:\Python312\python.exe",
                @"C:\Python311\python.exe",
                @"C:\Python310\python.exe"
            };
            foreach (string path in globalCandidates)
            {
                if (File.Exists(path)) return path;
            }

            string pathEnv = Environment.GetEnvironmentVariable("PATH") ?? "";
            foreach (string entry in pathEnv.Split(';'))
            {
                if (string.IsNullOrWhiteSpace(entry)) continue;
                if (entry.IndexOf("WindowsApps", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                string exe = Path.Combine(entry.Trim(), "python.exe");
                if (File.Exists(exe)) return exe;
            }

            return null;
        }

        private void StopOfflineWorker()
        {
            try
            {
                if (_offlineStdin != null) { _offlineStdin.Dispose(); _offlineStdin = null; }
            }
            catch { }
            try
            {
                if (_offlineProc != null)
                {
                    if (!_offlineProc.HasExited) _offlineProc.Kill();
                    _offlineProc.Dispose();
                    _offlineProc = null;
                }
            }
            catch { }
            _offlineStdout = null;
        }

        // === Language Mapping Helpers ===
        public static string MapToGoogleCode(string tag, string name, bool isSource)
        {
            string combined = ((tag ?? "") + " " + (name ?? "")).ToLowerInvariant();
            if (combined.Contains("繁體") || combined.Contains("traditional") || combined.Contains("zh-hant") || combined.Contains("zh-tw")) return "zh-TW";
            if (combined.Contains("簡體") || combined.Contains("simplified") || combined.Contains("zh-hans") || combined.Contains("zh-cn")) return "zh-CN";
            if (combined.Contains("日文") || combined.Contains("日本") || combined.Contains("japanese") || Regex.IsMatch(combined, @"\bja\b")) return "ja";
            if (combined.Contains("英文") || combined.Contains("english") || Regex.IsMatch(combined, @"\ben\b") || combined.Contains("en-")) return "en";
            if (combined.Contains("韓") || combined.Contains("korean") || Regex.IsMatch(combined, @"\bko\b")) return "ko";
            if (combined.Contains("法") || combined.Contains("french") || Regex.IsMatch(combined, @"\bfr\b")) return "fr";
            if (combined.Contains("德") || combined.Contains("german") || Regex.IsMatch(combined, @"\bde\b")) return "de";
            if (combined.Contains("西") || combined.Contains("spanish") || Regex.IsMatch(combined, @"\bes\b")) return "es";
            if (combined.Contains("俄") || combined.Contains("russian") || Regex.IsMatch(combined, @"\bru\b")) return "ru";
            return isSource ? "auto" : "zh-TW";
        }

        public static string MapToBingCode(string tag, string name, bool isSource)
        {
            string g = MapToGoogleCode(tag, name, isSource);
            if (g == "zh-TW") return "zh-Hant";
            if (g == "zh-CN") return "zh-Hans";
            if (g == "auto") return "";
            return g;
        }

        public static string MapToArgosCode(string tag, string name, bool isSource)
        {
            string g = MapToGoogleCode(tag, name, isSource);
            if (g == "zh-TW") return "zt";
            if (g == "zh-CN") return "zh";
            if (g == "auto") return "ja";
            return g;
        }

        // === Glossary Placeholder Preservation ===
        public static List<KeyValuePair<string, string>> ParseGlossary(string glossaryText)
        {
            List<KeyValuePair<string, string>> list = new List<KeyValuePair<string, string>>();
            if (string.IsNullOrWhiteSpace(glossaryText)) return list;

            string[] lines = glossaryText.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            foreach (string rawLine in lines)
            {
                string line = rawLine.Trim();
                if (line.Length == 0 || line.StartsWith("#")) continue;
                int eq = line.IndexOf('=');
                if (eq <= 0 || eq >= line.Length - 1) continue;
                string src = line.Substring(0, eq).Trim();
                string dst = line.Substring(eq + 1).Trim();
                if (src.Length > 0 && dst.Length > 0)
                {
                    list.Add(new KeyValuePair<string, string>(src, dst));
                }
            }

            // Replace longer terms first so substrings don't shadow full names
            list.Sort(delegate(KeyValuePair<string, string> a, KeyValuePair<string, string> b)
            {
                return b.Key.Length.CompareTo(a.Key.Length);
            });
            return list;
        }

        public static string ApplyGlossaryPlaceholders(
            string text,
            List<KeyValuePair<string, string>> glossary,
            out Dictionary<string, string> tokenMap)
        {
            tokenMap = new Dictionary<string, string>();
            if (string.IsNullOrEmpty(text) || glossary == null || glossary.Count == 0)
            {
                return text;
            }

            string result = text;
            for (int i = 0; i < glossary.Count; i++)
            {
                string src = glossary[i].Key;
                if (result.IndexOf(src, StringComparison.Ordinal) >= 0)
                {
                    string token = string.Format("ZXQ{0}X", i);
                    tokenMap[token] = glossary[i].Value;
                    result = result.Replace(src, token);
                }
            }
            return result;
        }

        public static string RestoreGlossaryPlaceholders(string translated, Dictionary<string, string> tokenMap)
        {
            if (string.IsNullOrEmpty(translated) || tokenMap == null || tokenMap.Count == 0)
            {
                return translated;
            }

            string result = translated;
            foreach (KeyValuePair<string, string> kv in tokenMap)
            {
                result = Regex.Replace(result, Regex.Escape(kv.Key), kv.Value, RegexOptions.IgnoreCase);
            }
            return result;
        }

        public void Dispose()
        {
            StopOfflineWorker();
            _bingTokenLock.Dispose();
            _offlineLock.Dispose();
            _http.Dispose();
        }
    }
}
