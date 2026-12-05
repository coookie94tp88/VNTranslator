# VNTranslator — Windows 視覺小說即時螢幕翻譯器

![Platform](https://img.shields.io/badge/Platform-Windows%2010%20%2F%2011%20(x64)-0078D6?style=flat-square)
![Framework](https://img.shields.io/badge/.NET%20Framework-4.8%20WPF-512BD4?style=flat-square)
![License](https://img.shields.io/badge/License-MIT-10B981?style=flat-square)

專為**日文視覺小說（Visual Novel）**與多國語言遊戲／應用程式設計的 Windows 原生即時螢幕辨識翻譯工具。  
可直接將透明或不透明翻譯框**覆蓋在原遊戲對話框正上方**，同時確保 **OCR 絕對不會辨識到自己的翻譯內容**，且滑鼠點擊完全穿透至下層遊戲、不影響操作。

---

## 核心特色

- **防自我辨識穿透截圖（零閃爍）**  
  採用 Windows 10 2004+ / Windows 11 原生 `SetWindowDisplayAffinity(WDA_EXCLUDEFROMCAPTURE)`，翻譯顯示框與辨識範圍紅框對螢幕截圖 API 完全「隱形」、但對使用者清晰可見。即使將 **100% 不透明翻譯框**直接蓋在原日文對話框上，OCR 依然只會讀取底層遊戲文字。（另提供舊系統備援選項「截圖時暫時隱藏翻譯框」）
- **透明／不透明自由調整 ＋ 一鍵點擊穿透（Click-Through）**  
  支援 `0%`（全透明浮動字幕 ＋ 向量描邊文字）到 `100%`（完全不透明遮蓋原文）即時調整；按 **`F8`**（或 **`Ctrl+Shift+L`**）切換 `WS_EX_TRANSPARENT` 點擊穿透，開啟後滑鼠點擊與滾輪直接操作下層遊戲，關閉後可自由拖曳與縮放。
- **多元翻譯引擎：免 API Key、完全離線、以及各大 LLM API**
  - **免 API Key 免費線上翻譯（開箱即用）**：內建 **Google 免費翻譯**（附 MyMemory 備援）與 **Microsoft / Bing 免費翻譯**，支援專有名詞對照表保護。
  - **完全離線本機翻譯（免網路、免 API）**：內建 **Argos NMT** 離線神經網路翻譯引擎（`OfflineLocal`），搭配 Windows 原生離線 OCR 與一鍵安裝精靈，可全程斷網翻譯。
  - **LLM API 模式**：原生支援 **Google Gemini**、**OpenAI / DeepSeek / OpenRouter / Ollama / LM Studio（OpenAI 相容）** 與 **Anthropic Claude**，內建**對話上下文記憶**與**角色名／專有名詞對照表**。
- **雙模式螢幕辨識（OCR）＋ 支援多國語言**
  - **Windows 原生 OCR（離線免費極速）**：直接呼叫 `Windows.Media.Ocr`（含 2 倍放大前處理與自動去除中日文多餘空白）。
  - **Vision LLM 直接讀圖翻譯**：直接將截圖交由多模態 LLM（如 `gemini-2.5-flash`、`gpt-4o-mini`）辨識並翻譯，支援任意語言、直書（縦書き）、藝術字體與振假名（ふりがな）。
- **專為視覺小說打造的工作流**
  - 全螢幕多螢幕 High-DPI 框選工具（**`F11`**）＋ 一鍵「**📐 翻譯框覆蓋至範圍**」。
  - **打字機穩定防抖延遲**：等待遊戲對話文字逐字顯示完成才觸發翻譯，避免只翻半句或浪費額度。
  - **低階全域鍵盤掛鉤（`WH_KEYBOARD_LL`）** ＋ 系統匣圖示，在遊戲內隨時操作快捷鍵；另內建「**🛡 以系統管理員身分重啟**」支援以管理員執行的舊遊戲／Locale Emulator。

---

## 系統需求

- **作業系統**：Windows 10 (版本 2004 以上) 或 Windows 11（64 位元）
- **執行環境**：Windows 內建 .NET Framework 4.8（**無需額外安裝 .NET SDK 或執行時期**）
- **Windows OCR 語言套件**（選用）：若使用本機 Windows OCR 辨識日文，請確認 Windows「設定 → 時間與語言 → 語言」已安裝日文套件；或改用 **Vision LLM** 模式即可不限語言套件。
- **Python 3.10–3.13**（選用）：僅在使用「`OfflineLocal` 本機完全離線翻譯」時需要。

---

## 建置與執行

本專案使用 Windows 內建的 .NET Framework 64 位元 C# 編譯器（`csc.exe`），無需安裝 Visual Studio 或任何 NuGet 套件即可於數秒內完成編譯：

```powershell
git clone https://github.com/<你的帳號>/VNTranslator.git
cd VNTranslator
powershell -ExecutionPolicy Bypass -File .\build.ps1
```

編譯成功後會在專案根目錄產生獨立執行檔 `VNTranslator.exe`，直接雙擊即可啟動。

> 程式執行時會自動在同目錄產生 `config.json` 儲存你的設定（已列入 `.gitignore`，不會被上傳至 GitHub，確保 API Key 安全）。設定欄位範例可參考 [`config.example.json`](./config.example.json)。

---

## 快速上手（日文視覺小說推薦流程）

1. 啟動 `VNTranslator.exe`。
2. 開啟「**🤖 翻譯引擎 / API 與多語設定**」分頁：
   - **免設定立即體驗**：於「快速預設」選擇 **✨ Google 免費翻譯（免 API Key）** 或 **✨ Microsoft / Bing 免費翻譯**。
   - **追求最高翻譯品質**：選擇 **Google Gemini / OpenAI / DeepSeek / Claude / Ollama**，填入 API Key 並點擊「**🔌 測試翻譯**」。
   - **完全離線不連網**：選擇 **💻 本機完全離線翻譯（Argos NMT）**，首次使用點擊「**📦 安裝離線翻譯模型**」下載語言包。
3. 開啟日文視覺小說（建議使用**視窗模式**或**無邊框全螢幕模式**）。
4. 按 **`F11`** 拖曳框選遊戲底部的日文對話框。
5. 點擊「**📐 翻譯框覆蓋至範圍**」，並在「**🎨 翻譯框透明/穿透外觀**」挑選透明字幕、半透明框或不透明遮蓋原文樣式。
6. 按 **`F8`** 開啟點擊穿透，再按 **`F10`** 開啟自動監控——即可直接開始遊玩！

---

## 全域快捷鍵

| 快捷鍵 | 功能 |
| :--- | :--- |
| **`F8`** 或 **`Ctrl + Shift + L`** | 切換「點擊穿透模式」（開啟：滑鼠直接操作遊戲；關閉：拖曳與調整翻譯框大小） |
| **`F9`** | 手動立即擷取並翻譯一次 |
| **`F10`** | 開始 / 暫停自動監控翻譯（含打字機防抖延遲） |
| **`F11`** | 重新手動框選螢幕 OCR 辨識範圍 |
| **`F12`** | 顯示 / 隱藏翻譯框 |

---

## 常見問題（FAQ）

- **在遊戲視窗裡按 `F8`–`F12` 沒反應？**  
  若遊戲透過 Locale Emulator 或以「系統管理員身分」啟動，Windows UIPI 安全機制會阻擋一般權限程式的全域快捷鍵。請在「🎨 外觀」分頁底部點擊「**🛡 以系統管理員身分重啟**」。
- **翻譯框擋不到獨佔全螢幕（Exclusive Fullscreen）遊戲？**  
  請將遊戲顯示模式切換為「視窗模式」或「無邊框視窗（Borderless Windowed）」，這是所有 Windows 疊加層視窗的標準需求。
- **使用本機 Windows OCR 時提示缺少語言套件？**  
  請前往 Windows「設定 → 時間與語言 → 語言與地區」新增對應語言（例如日本語），或直接切換至 **Vision LLM** 模式。

---

## 專案結構

```text
VNTranslator/
├── build.ps1                             # 零相依一鍵編譯腳本（輸出 VNTranslator.exe）
├── config.example.json                   # 設定檔範例（不含任何私密金鑰）
├── LICENSE                               # MIT 授權條款
├── README.md                             # 專案說明文件
├── scripts/
│   ├── offline_translate.py              # 本機離線翻譯背景工作程式（Argos NMT）
│   └── install_offline_model.ps1         # 離線翻譯模型一鍵安裝精靈
└── src/
    ├── app.manifest                      # Per-Monitor V2 DPI 感知清單
    ├── Program.cs                        # 程式進入點（DPI 與 TLS 1.2/1.3 初始化）
    ├── Models/
    │   └── AppConfig.cs                  # 設定資料模型與 JSON 讀寫
    ├── Native/
    │   └── Win32.cs                      # P/Invoke（WDA_EXCLUDEFROMCAPTURE、WS_EX_TRANSPARENT、WH_KEYBOARD_LL）
    ├── Services/
    │   ├── GlobalHotkeyService.cs        # 低階全域鍵盤掛鉤與防連點去重
    │   ├── ImageChangeDetector.cs        # 畫面亮度指紋差異偵測（打字機防抖用）
    │   ├── LlmTranslatorService.cs       # 多平台 LLM API 客戶端（Gemini / OpenAI / Anthropic）
    │   ├── NoApiTranslatorService.cs     # 免 API（Google / Bing）與本機離線翻譯服務
    │   ├── ScreenCaptureService.cs       # 高 DPI 實體像素截圖與 OCR 前處理
    │   ├── TranslationCoordinator.cs     # 自動監控、防抖、OCR 與翻譯協調器
    │   └── WinRtOcrService.cs            # Windows 原生 WinRT OCR 封裝與日文空白清理
    └── UI/
        ├── ControlPanelWindow.cs         # 主控制面板、全域熱鍵宿主與系統匣圖示
        ├── OutlinedTextBlock.cs          # 支援清晰向量描邊的 WPF 文字元件
        ├── OverlayWindow.cs              # 透明/不透明、點擊穿透、防截圖翻譯顯示框
        ├── RegionPreviewWindow.cs        # 可選辨識範圍紅框（同樣具備防截圖與穿透）
        └── RegionSelectorWindow.cs       # 多螢幕 DPI 感知框選工具
```

---

## 授權條款

本專案採用 [MIT License](./LICENSE) 授權。
