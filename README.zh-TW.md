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
- **60 FPS Win11 圓角深色提醒卡片**：右下角置頂彈出不搶鍵盤焦點的原生圓角卡片，採用 60 FPS 漸層膠囊進度條與呼吸狀態燈，執行期間保持流光進度回饋，隨時可點選 **取消並暫停** 或 **立即執行**。
- **Win11 懸浮控制面板（按專案分組）**：左鍵或右鍵點系統匣圖示彈出深色懸浮面板，自動按專案分組顯示活躍對話與即時上下文進度條，支援 **下拉清單選擇全域/單對話閾值（100K–500K）** 與 **單對話一鍵停用開關**。
- **真正觸發 `/compact`（不受中文輸入法影響）**：透過 Win32 原生 `SendInput` (`KEYEVENTF_UNICODE`) 注入 `/compact` 並按 Enter 鎖定斜線指令，絕不會被中文輸入法把 `/` 打成 `、` 或變成純文字。
- **排隊自動強制傳送 + 閉環校驗**：遇到背景等待（`>_`）導致訊息進入「排隊訊息」時自動點擊強制傳送（支援重新測距雙次補點），透過 UIA `TextPattern` 與排隊橫幅雙重校驗提交狀態，未確認則 60 秒後智慧複檢。
- **無縫切回原畫面**：傳送完成後依精準 UUID 驗證切回原對話、還原原前景視窗與滑鼠座標；若原 Antigravity 為最小化狀態也會自動縮回。
- **應用內一鍵自動更新**：啟動時背景靜默檢查 GitHub Releases，發現新版後可直接於應用內下載、驗證 PE 簽章並原地熱替換重啟，無需跳轉瀏覽器，設定完整保留。
- **雙層用量與額度監控面板（Antigravity + ChatGPT Codex）**：頂部依應用切換 **Antigravity**（`Gemini` / `Claude / GPT`，支援一鍵同步官方 5h/週額度，且每次自動 `/compact` 時順手零打擾搭車刷新）與 **ChatGPT**（自動讀取本機 **Codex Desktop** 對話日誌的官方 5h/週額度與分對話占比，自動排除 API Key 對話）。
- **多機額度聚合 + 可選 iOS 桌面小工具**：透過免費 Cloudflare Worker 中轉（`/usage`）合併多台 Windows 電腦的 Antigravity 與 Codex 額度消耗，依 `[裝置名]` 同色拆分顯示明細；支援 `usage_sync_url` / `usage_sync_token` 獨立設定，讓副機只聚合額度、不覆蓋主力機的 [iOS 桌面小工具](ios-widget/README.md)（`/push`）。
- **跨應用精準訊息橋接（Antigravity ↔ ChatGPT Codex Desktop）**：透過 `--bridge list` / `--bridge send` 依精確工作階段 UUID 在 Antigravity 與 Codex Desktop 之間即時雙向傳話（發往 Codex 走本機 `codex queue` 零介面干擾；發往 Antigravity 走背景服務即時強制傳送），內建防死循環輪次上限與結構化回覆信封。
- **單檔 ~90 KB 零相依綠色版**：純原生 C# 撰寫（直接使用 Windows 10/11 內建的 .NET Framework 4.x，**無需 Python、無需 Node、無需任何執行環境**），支援高 DPI（Per-Monitor DPI v2）、三語自動適配與開機自動啟動。

---

## 系統需求

- **Windows 10 / 11** —— 就這樣！（無需安裝 Python 或任何執行環境）

---

## 快速開始

### 方式一：直接下載單檔執行（推薦）
1. 前往 [Releases](https://github.com/Illllllllli/antigravity-auto-compact/releases/latest) 直接下載 **`AntigravityAutoCompact.exe`**（約 90 KB）。
2. 雙擊執行即可（首次啟動會自動於同資料夾建立 `config.json`）。

### 方式二：從原始碼一鍵編譯
1. 複製本儲存庫並執行 `.\build.bat`（使用 Windows 內建 `.NET` 編譯器，約 1 秒）：
   ```powershell
   git clone https://github.com/Illllllllli/antigravity-auto-compact.git
   cd antigravity-auto-compact
   .\build.bat
   ```
2. 雙擊執行 `AntigravityAutoCompact.exe`。

左鍵或右鍵點擊工作列右下角綠色 **`C`** 圖示，彈出懸浮控制面板即可：
- 按專案分組檢視所有活躍對話的即時上下文進度
- 透過下拉清單調整**全域預設閾值**或**單一對話的獨立閾值**，或一鍵開關停用指定對話
- 一鍵暫停/恢復監控、測試 60 FPS 倒數彈窗、編輯 `config.json`、查看日誌、切換開機自啟或**一鍵檢查並自動更新**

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
  "force_send_queued": true,
  "restore_previous_view": true,
  "thread_overrides": {}
}
```

| 欄位 | 說明 |
| :--- | :--- |
| `language` | `"auto"`（跟隨系統）、`"en"`、`"zh-CN"` 或 `"zh-TW"` |
| `threshold_tokens` | 全域預設自動壓縮上下文閾值（預設 `200000`） |
| `poll_interval_sec` | 掃描間隔秒數（預設 `30`） |
| `min_idle_sec` | 上一輪模型完成後至少靜默多久才觸發（預設 `25`） |
| `countdown_sec` | 操作前端前的倒數提醒秒數（預設 `5`） |
| `cooldown_sec` | 單一執行緒壓縮後的冷卻秒數（預設 `900`） |
| `command_text` | 傳送的斜線指令（例如 `"/compact"` 或 `"/compact 已壓縮"`） |
| `force_send_queued` | 進入排隊訊息時是否自動點擊強制傳送 |
| `restore_previous_view` | 傳送完成後是否自動切回原對話、原視窗與原滑鼠位置 |
| `thread_overrides` | 單對話獨立規則（8 位 ID 或標題 → 自訂閾值，`0` 表示停用），可直接於懸浮面板點選 |
| `sync_url` / `sync_token` | 可選狀態推送網址（`/push`）與 Bearer Token，僅供 [iOS 桌面小工具](ios-widget/README.md) 使用（留空則本機不推送小工具） |
| `usage_sync_url` / `usage_sync_token` | 可選多機用量聚合網址（`/usage`）與 Bearer Token（留空預設沿用 `sync_url` / `sync_token`；填 `"off"` 可單獨關閉多機聚合） |
| `device_name` | 多機檢視中本機的顯示名稱（例如 `"筆電"`，留空預設使用 Windows 電腦名稱） |
| `codex_home` | 可選 Codex 資料目錄（例如 `"D:\\Codex\\.codex"`；留空自動讀取環境變數 `CODEX_HOME`，再回退 `%USERPROFILE%\.codex`） |
| `bridge_enabled` | 是否啟用 Antigravity ↔ Codex 跨應用 `--bridge` 傳話功能（預設 `true`） |
| `bridge_max_rounds` | 同一組工作階段 30 分鐘內的防死循環最大自動互傳輪次（預設 `6`） |

---

## 透過遠端桌面 (RDP) 使用

關閉 RDP 視窗後工作階段會變成「已中斷連線」，Windows 會靜默丟棄所有模擬輸入，導致 `/compact` 無法送出。請參考 [tools/rdp-keep-console](tools/rdp-keep-console/README.md#繁體中文)，一鍵建立排程工作，自動將中斷的工作階段轉回本機主控台。

---

## 安全與隱私

- 100% 本地監控執行，唯一的外網請求僅用於按需檢查 GitHub Releases（`api.github.com`）新版本。
- 不修改 Antigravity 客戶端檔案、不讀取帳號憑證、不呼叫未公開介面。
- 僅讀取本地對話日誌的 token 統計，並透過 Windows 標準無障礙介面（UI Automation）與可見視窗互動。

---

## 免責聲明

本專案由 **Illli**（[@Illllllllli](https://github.com/Illllllllli)）獨立開發並開源，**與 Google 或 Antigravity 官方無任何關聯、背書或授權關係**。工具僅透過 Windows 標準無障礙介面（UI Automation）操作本地可見視窗，請依需求使用並自行承擔風險。

## 授權條款

[MIT](LICENSE) © 2026 Illli
