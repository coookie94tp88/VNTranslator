using System;
using System.Drawing;
using System.Threading;
using System.Threading.Tasks;
using VNTranslator.Models;

namespace VNTranslator.Services
{
    public class TranslationEventArgs : EventArgs
    {
        public string SourceText { get; set; }
        public string TranslatedText { get; set; }
        public long ElapsedMs { get; set; }
        public string StatusMessage { get; set; }
        public bool IsError { get; set; }
    }

    /// <summary>
    /// Orchestrates periodic screen monitoring with Visual Novel typewriter debounce,
    /// OCR (WinRT or Vision LLM), deduplication, and LLM translation.
    /// </summary>
    public class TranslationCoordinator : IDisposable
    {
        private readonly ScreenCaptureService _capture;
        private readonly ImageChangeDetector _detector;
        private readonly WinRtOcrService _ocr;
        private readonly LlmTranslatorService _llm;

        private CancellationTokenSource _monitorCts;
        private CancellationTokenSource _activeTranslateCts;
        private readonly SemaphoreSlim _translateGate = new SemaphoreSlim(1, 1);

        private byte[] _lastProcessedFingerprint;
        private string _lastOcrText = string.Empty;

        public Func<AppConfig> ConfigProvider { get; set; }
        public Action<bool> FallbackHideOverlayAction { get; set; }

        public event EventHandler<TranslationEventArgs> TranslationUpdated;
        public event EventHandler<string> StatusChanged;

        public bool IsMonitoring
        {
            get { return _monitorCts != null && !_monitorCts.IsCancellationRequested; }
        }

        public TranslationCoordinator(
            ScreenCaptureService capture,
            ImageChangeDetector detector,
            WinRtOcrService ocr,
            LlmTranslatorService llm)
        {
            _capture = capture;
            _detector = detector;
            _ocr = ocr;
            _llm = llm;
        }

        public void ResetDeduplicationCache()
        {
            _lastProcessedFingerprint = null;
            _lastOcrText = string.Empty;
        }

        public void StartMonitoring()
        {
            if (IsMonitoring) return;
            _monitorCts = new CancellationTokenSource();
            CancellationToken token = _monitorCts.Token;
            RaiseStatus("自動監控中（等待畫面文字變化）...");
            Task.Run(delegate { return MonitorLoopAsync(token); });
        }

        public void StopMonitoring()
        {
            if (_monitorCts != null)
            {
                try { _monitorCts.Cancel(); } catch { }
                _monitorCts.Dispose();
                _monitorCts = null;
                RaiseStatus("已暫停自動監控");
            }
        }

        public async Task TriggerManualTranslateAsync()
        {
            AppConfig cfg = GetConfig();
            if (!cfg.HasCaptureRegion)
            {
                RaiseError("尚未選擇辨識範圍，請先按「框選辨識範圍」(F11)。");
                return;
            }

            using (Bitmap bmp = CaptureWithOptionalHide(cfg))
            {
                byte[] fp = _detector.ComputeFingerprint(bmp);
                await RunTranslatePipelineAsync(bmp, fp, cfg, true).ConfigureAwait(false);
            }
        }

        private async Task MonitorLoopAsync(CancellationToken ct)
        {
            byte[] pendingFingerprint = null;
            DateTime lastChangeUtc = DateTime.MinValue;

            while (!ct.IsCancellationRequested)
            {
                AppConfig cfg = GetConfig();
                int pollMs = Math.Max(150, cfg.PollIntervalMs);

                try
                {
                    if (!cfg.HasCaptureRegion)
                    {
                        await Task.Delay(pollMs, ct).ConfigureAwait(false);
                        continue;
                    }

                    using (Bitmap bmp = CaptureWithOptionalHide(cfg))
                    {
                        byte[] currentFp = _detector.ComputeFingerprint(bmp);

                        if (_lastProcessedFingerprint == null)
                        {
                            // First frame after starting monitor
                            pendingFingerprint = currentFp;
                            lastChangeUtc = DateTime.UtcNow;
                            _lastProcessedFingerprint = new byte[currentFp.Length]; // force trigger after stability delay
                        }
                        else if (pendingFingerprint != null)
                        {
                            double diffFromPending = _detector.ComputeMeanDiff(currentFp, pendingFingerprint);
                            if (diffFromPending >= cfg.PixelDiffThreshold)
                            {
                                // Dialogue is still animating (typewriter effect) -> reset stability timer
                                pendingFingerprint = currentFp;
                                lastChangeUtc = DateTime.UtcNow;
                            }
                            else
                            {
                                double stableMs = (DateTime.UtcNow - lastChangeUtc).TotalMilliseconds;
                                if (stableMs >= cfg.StabilityDelayMs)
                                {
                                    // Screen stabilized! Check if meaningfully different from last translated frame
                                    double diffFromLast = _detector.ComputeMeanDiff(currentFp, _lastProcessedFingerprint);
                                    pendingFingerprint = null;

                                    if (diffFromLast >= cfg.PixelDiffThreshold)
                                    {
                                        await RunTranslatePipelineAsync(bmp, currentFp, cfg, false).ConfigureAwait(false);
                                    }
                                }
                            }
                        }
                        else
                        {
                            double diffFromLast = _detector.ComputeMeanDiff(currentFp, _lastProcessedFingerprint);
                            if (diffFromLast >= cfg.PixelDiffThreshold)
                            {
                                // Detected new dialogue starting! Wait for it to stabilize.
                                pendingFingerprint = currentFp;
                                lastChangeUtc = DateTime.UtcNow;
                                if (cfg.StabilityDelayMs == 0)
                                {
                                    pendingFingerprint = null;
                                    await RunTranslatePipelineAsync(bmp, currentFp, cfg, false).ConfigureAwait(false);
                                }
                            }
                        }
                    }
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch (Exception ex)
                {
                    RaiseError("監控錯誤：" + ex.Message);
                }

                try
                {
                    await Task.Delay(pollMs, ct).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
            }
        }

        private Bitmap CaptureWithOptionalHide(AppConfig cfg)
        {
            if (cfg.FallbackHideOverlayOnCapture && FallbackHideOverlayAction != null)
            {
                FallbackHideOverlayAction(true);
                Thread.Sleep(35);
                try
                {
                    return _capture.CaptureRegion(cfg.CaptureX, cfg.CaptureY, cfg.CaptureWidth, cfg.CaptureHeight);
                }
                finally
                {
                    FallbackHideOverlayAction(false);
                }
            }

            // Primary path: WDA_EXCLUDEFROMCAPTURE hides the overlay from BitBlt automatically with zero flicker!
            return _capture.CaptureRegion(cfg.CaptureX, cfg.CaptureY, cfg.CaptureWidth, cfg.CaptureHeight);
        }

        private async Task RunTranslatePipelineAsync(Bitmap capturedBitmap, byte[] fingerprint, AppConfig cfg, bool forceManual)
        {
            // Cancel any stale in-flight request if a newer dialogue arrived
            if (_activeTranslateCts != null)
            {
                try { _activeTranslateCts.Cancel(); } catch { }
            }

            await _translateGate.WaitAsync().ConfigureAwait(false);
            CancellationTokenSource localCts = new CancellationTokenSource();
            _activeTranslateCts = localCts;

            try
            {
                bool isNoApi = NoApiTranslatorService.IsNoApiProvider(cfg.Provider);
                bool visionMode = !isNoApi && string.Equals(cfg.OcrMode, "VisionLLM", StringComparison.OrdinalIgnoreCase);

                if (visionMode)
                {
                    RaiseStatus("Vision LLM 辨識並翻譯中...");
                    byte[] pngBytes = _capture.EncodeToPngBytes(capturedBitmap, 1280);
                    LlmTranslationResult res = await _llm.TranslateImageAsync(pngBytes, cfg, localCts.Token).ConfigureAwait(false);
                    _lastProcessedFingerprint = fingerprint;

                    if (!string.IsNullOrWhiteSpace(res.TranslatedText))
                    {
                        RaiseUpdated(res.SourceText, res.TranslatedText, res.ElapsedMs,
                            string.Format("翻譯完成 ({0} ms)", res.ElapsedMs));
                    }
                    else if (forceManual)
                    {
                        RaiseStatus("畫面中未偵測到可翻譯文字");
                    }
                }
                else
                {
                    RaiseStatus("Windows OCR 辨識中...");
                    string recognized;
                    using (Bitmap prepared = _capture.PrepareForOcr(capturedBitmap, cfg.UpscaleForOcr))
                    {
                        recognized = await _ocr.RecognizeAsync(prepared, cfg.SourceLanguageTag, cfg.CleanJapaneseSpaces).ConfigureAwait(false);
                    }

                    _lastProcessedFingerprint = fingerprint;

                    if (string.IsNullOrWhiteSpace(recognized))
                    {
                        if (forceManual)
                        {
                            RaiseStatus("辨識範圍內未偵測到文字（可嘗試加大範圍或切換 Vision LLM）");
                        }
                        return;
                    }

                    if (!forceManual && string.Equals(recognized, _lastOcrText, StringComparison.Ordinal))
                    {
                        RaiseStatus("自動監控中（文字內容未變更）");
                        return;
                    }

                    _lastOcrText = recognized;
                    if (string.Equals(cfg.Provider, "FreeGoogle", StringComparison.OrdinalIgnoreCase))
                    {
                        RaiseStatus("Google 免費翻譯中...");
                    }
                    else if (string.Equals(cfg.Provider, "FreeBing", StringComparison.OrdinalIgnoreCase))
                    {
                        RaiseStatus("Bing 免費翻譯中...");
                    }
                    else if (string.Equals(cfg.Provider, "OfflineLocal", StringComparison.OrdinalIgnoreCase))
                    {
                        RaiseStatus("本機離線模型翻譯中...");
                    }
                    else
                    {
                        RaiseStatus("LLM 翻譯中...");
                    }

                    LlmTranslationResult res = await _llm.TranslateTextAsync(recognized, cfg, localCts.Token).ConfigureAwait(false);
                    RaiseUpdated(recognized, res.TranslatedText, res.ElapsedMs,
                        string.Format("翻譯完成 ({0} ms)", res.ElapsedMs));
                }
            }
            catch (OperationCanceledException)
            {
                // Superseded by newer frame
            }
            catch (Exception ex)
            {
                RaiseError(ex.Message);
            }
            finally
            {
                if (_activeTranslateCts == localCts)
                {
                    _activeTranslateCts = null;
                }
                localCts.Dispose();
                _translateGate.Release();
            }
        }

        private AppConfig GetConfig()
        {
            return ConfigProvider != null ? ConfigProvider() : new AppConfig();
        }

        private void RaiseStatus(string msg)
        {
            EventHandler<string> handler = StatusChanged;
            if (handler != null) handler(this, msg);
        }

        private void RaiseUpdated(string src, string translated, long ms, string status)
        {
            EventHandler<TranslationEventArgs> handler = TranslationUpdated;
            if (handler != null)
            {
                handler(this, new TranslationEventArgs
                {
                    SourceText = src,
                    TranslatedText = translated,
                    ElapsedMs = ms,
                    StatusMessage = status,
                    IsError = false
                });
            }
        }

        private void RaiseError(string message)
        {
            EventHandler<TranslationEventArgs> handler = TranslationUpdated;
            if (handler != null)
            {
                handler(this, new TranslationEventArgs
                {
                    SourceText = "",
                    TranslatedText = "",
                    ElapsedMs = 0,
                    StatusMessage = message,
                    IsError = true
                });
            }
        }

        public void Dispose()
        {
            StopMonitoring();
            if (_activeTranslateCts != null)
            {
                try { _activeTranslateCts.Cancel(); } catch { }
                _activeTranslateCts.Dispose();
                _activeTranslateCts = null;
            }
            _translateGate.Dispose();
        }
    }
}
