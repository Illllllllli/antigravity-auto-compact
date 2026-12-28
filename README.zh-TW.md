# Antigravity Auto-Compact

[English](README.md) | [简体中文](README.zh-CN.md) | **繁體中文**

一個極簡、零第三方相依套件的 Windows 系統匣小工具：自動監控 **Google Antigravity Desktop** 中所有對話的上下文長度，在閒置或背景等待（`>_`）且超過 **200K** 時自動觸發 `/compact`，避免多執行緒併發跨入 2× 長上下文高價區，顯著節省額度。

---

## 為什麼要做它？

在 Antigravity 桌面端同時開啟多個代理執行緒開發時：
- 上下文一旦跨過 **200K tokens**，每輪輸入與快取讀取的額度消耗就會直接**翻倍（2×）**；
- 桌面端目前尚未開放自訂自動壓縮閾值；
- 開十幾個執行緒時靠人工逐一檢查並輸入 `/compact` 非常打斷專注。

**Antigravity Auto-Compact** 以 **0 模型額度消耗、0 客戶端侵入** 的方式，自動幫你把上下文維持在最佳水位。

---

## 核心特色

- **零額度本地監控**：每 30 秒僅讀取本地 `~/.gemini/antigravity/brain/*/.system_generated/logs/transcript.jsonl` 尾端，不呼叫任何模型。
- **依 UUID 精準定位**：透過 Windows 原生 UI Automation 讀取側邊欄連結的對話 UUID，即使不同專案有同名對話也絕不點錯。
- **提前 5 秒不搶焦提醒 + 執行中狀態回饋**：右下角置頂彈出原生高解析度深色倒數卡片（不搶鍵盤焦點），執行期間持續顯示進度並於完成後提示關閉，隨時可點選 **取消並暫停** 或 **立即執行**。
- **真正觸發 `/compact`（不受中文輸入法影響）**：透過 Win32 原生 `SendInput` (`KEYEVENTF_UNICODE`) 注入 `/compact` 並按 Enter 鎖定斜線指令，絕不會被中文輸入法把 `/` 打成 `、` 或變成純文字。
- **排隊自動強制傳送**：遇到背景等待（`>_`）導致訊息進入「排隊訊息」時，可選擇自動點擊強制傳送按鈕。
- **無縫切回原畫面**：傳送完成後依精準 UUID 驗證切回原對話、還原原前景視窗（如 Unity / Blender / 瀏覽器）與滑鼠座標；若原 Antigravity 為最小化狀態也會自動縮回。
- **單檔 ~48 KB 零相依綠色版**：純原生 C# 撰寫（直接使用 Windows 10/11 內建的 .NET Framework 4.x，**無需 Python、無需 Node、無需任何執行環境**），支援高 DPI（Per-Monitor DPI v2）、深色右鍵選單、三語自動適配、**極速無感 / 可見確認**一鍵切換與開機自動啟動。

---

## 系統需求

- **Windows 10 / 11** —— 就這樣！（無需安裝 Python 或任何執行環境）

---

## 快速開始

### 方式一：直接下載單檔執行（推薦）
1. 前往 [Releases](https://github.com/Illllllllli/antigravity-auto-compact/releases/latest) 直接下載 **`AntigravityAutoCompact.exe`**（約 48 KB）。
2. 雙擊執行即可（首次啟動會自動於同資料夾建立 `config.json`）。

### 方式二：從原始碼一鍵編譯
1. 複製本儲存庫並執行 `.\build.bat`（使用 Windows 內建 `.NET` 編譯器，約 1 秒）：
   ```powershell
   git clone https://github.com/Illllllllli/antigravity-auto-compact.git
   cd antigravity-auto-compact
   .\build.bat
   ```
2. 雙擊執行 `AntigravityAutoCompact.exe`。

在工作列右下角綠色 **`C`** 圖示上按右鍵即可：
- 查看目前最高上下文與已壓縮次數
- 一鍵切換 **極速無感 / 可見確認** 模式
- 測試 5 秒倒數提醒彈窗
- 開啟並編輯 `config.json`（儲存後自動熱生效）
- 切換 **開機自動啟動**

> **小技巧**：可直接把綠色 **`C`** 圖示從 `^` 折疊區拖曳到外部工作列，或在 **設定 → 個人化 → 工作列 → 其他系統匣圖示** 中開啟 **`Antigravity Auto-Compact`**。

---

## 設定說明（`config.json`）

修改儲存後下一輪掃描自動生效，無需重新啟動：

```json
{
  "language": "auto",
  "threshold_tokens": 200000,
  "poll_interval_sec": 30,
  "min_idle_sec": 25,
  "countdown_sec": 5,
  "cooldown_sec": 900,
  "command_text": "/compact",
  "speed_mode": "fast",
  "force_send_queued": true,
  "restore_previous_view": true
}
```

| 欄位 | 說明 |
| :--- | :--- |
| `language` | `"auto"`（跟隨系統）、`"en"`、`"zh-CN"` 或 `"zh-TW"` |
| `threshold_tokens` | 觸發自動壓縮的上下文閾值（預設 `200000`） |
| `poll_interval_sec` | 掃描間隔秒數（預設 `30`） |
| `min_idle_sec` | 上一輪模型完成後至少靜默多久才觸發（預設 `25`） |
| `countdown_sec` | 操作前端前的倒數提醒秒數（預設 `5`） |
| `cooldown_sec` | 單一執行緒壓縮或取消後的冷卻秒數（預設 `900`） |
| `command_text` | 傳送的斜線指令（例如 `"/compact"` 或 `"/compact 已壓縮"`） |
| `speed_mode` | `"fast"`（極速無感，傳完立即切回）或 `"visual"`（可見確認，傳完停留約 1.8 秒讓你確認後再切回），也可於系統匣右鍵一鍵切換 |
| `force_send_queued` | 進入排隊訊息時是否自動點擊強制傳送 |
| `restore_previous_view` | 傳送完成後是否自動切回原對話、原視窗與原滑鼠位置 |

---

## 安全與隱私

- 100% 本地執行，**零網路連線請求**。
- 不修改 Antigravity 客戶端檔案、不讀取帳號憑證、不呼叫未公開介面。
- 僅讀取本地對話日誌的 token 統計，並透過 Windows 標準無障礙介面（UI Automation）與可見視窗互動。

---

## 免責聲明

本專案由 **Illli**（[@Illllllllli](https://github.com/Illllllllli)）獨立開發並開源，**與 Google 或 Antigravity 官方無任何關聯、背書或授權關係**。工具僅透過 Windows 標準無障礙介面（UI Automation）操作本地可見視窗，請依需求使用並自行承擔風險。

## 授權條款

[MIT](LICENSE) © 2026 Illli
