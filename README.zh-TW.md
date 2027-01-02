# Antigravity Auto-Compact

[![Release](https://img.shields.io/github/v/release/Illllllllli/antigravity-auto-compact?style=flat-square&color=8be9fd)](https://github.com/Illllllllli/antigravity-auto-compact/releases/latest)
[![Platform](https://img.shields.io/badge/platform-Windows%2010%20%2F%2011-blue?style=flat-square)](https://github.com/Illllllllli/antigravity-auto-compact)
[![Zero Dependencies](https://img.shields.io/badge/.NET%204.x-~220%20KB%20single%20exe-50fa7b?style=flat-square)](https://github.com/Illllllllli/antigravity-auto-compact/releases/latest)
[![License](https://img.shields.io/github/license/Illllllllli/antigravity-auto-compact?style=flat-square)](LICENSE)

[English](README.md) | [简体中文](README.zh-CN.md) | **繁體中文**

一個極簡、零第三方相依套件的 Windows 系統匣助手，專為 **Google Antigravity Desktop**（並原生整合 **ChatGPT Codex Desktop**）打造：

- **200K 自動 `/compact` 省額度** —— 自動監控閒置或背景等待中的對話，在跨入 **2×** 長上下文高價區前自動壓縮。
- **雙層用量與多機額度看板** —— 在單一面板中檢視 **Antigravity**（`Gemini` / `Claude / GPT`）與本機 **ChatGPT Codex**（僅統計 OAuth 訂閱額度，自動排除 API Key）的 5h / 週額度與分對話占比，支援多台電腦聚合與可選 **iOS 桌面小工具**。
- **跨應用雙向精準橋接** —— 透過 `--bridge` 依精確工作階段 UUID 在 **Antigravity** 與 **ChatGPT Codex Desktop** 之間即時雙向傳話協作。

---

## 為什麼要做它？

多執行緒併發使用 AI 寫程式時常見的三個痛點：
- 在 Antigravity 桌面端，上下文一旦跨過 **200K tokens**，每輪輸入與快取讀取的額度消耗就會直接**翻倍（2×）**，而官方客戶端尚未提供可自訂的自動壓縮閾值。
- 同時使用 **Antigravity** 與 **ChatGPT Codex**，甚至在多台 Windows 電腦上併行時，很難一眼看出究竟是哪台機器、哪個對話耗掉了 5h / 週額度。
- 想讓 Antigravity 裡的審查執行緒與 Codex 裡的開發執行緒直接溝通交接時，靠人工來回複製貼上非常打斷專注。

**Antigravity Auto-Compact** 以 **0 模型額度消耗、0 客戶端侵入、單檔 ~220 KB** 的方式一次解決以上所有問題。

---

## 核心特色

### 1. 自動 `/compact` 壓縮引擎
- **零額度本地監控**：每 30 秒僅讀取本地 `~/.gemini/antigravity/brain/*/.system_generated/logs/transcript.jsonl` 尾端，不呼叫任何模型。
- **依 UUID 精準定位**：透過 Windows 原生 UI Automation 讀取側邊欄連結的對話 UUID，即使不同專案有同名對話也絕不點錯。
- **真正觸發 `/compact`（不受中文輸入法影響）**：透過 Win32 `SendInput` (`KEYEVENTF_UNICODE`) 注入指令並按 Enter 鎖定斜線命令，絕不會被中文輸入法把 `/` 打成 `、` 或變成純文字。
- **多重防誤觸與環境相容**：偵測到輸入框有未送出草稿時自動暫緩一輪；防止重複輸入 `/compact/compact`；自動喚醒並還原未鎖定的 Windows 螢幕保護程式（如氣泡屏保 `Bubbles.scr`）；內建最小化/RDP 情境的零焦點 `PostMessage` + UIA 備援。
- **排隊自動強制傳送 + 閉環校驗**：遇到背景等待（`>_`）導致訊息進入「排隊訊息」時自動點擊強制傳送，透過 UIA 與日誌增長雙重校驗提交狀態，未確認則 60 秒後智慧複檢。
- **無縫切回原畫面**：傳送完成後依精準 UUID 驗證切回原對話、還原原前景視窗與滑鼠座標；若原 Antigravity 為最小化狀態也會自動縮回。

### 2. 雙層用量監控與多機額度聚合
- **依應用雙層切換（`Antigravity` / `ChatGPT`）**：
  - **Antigravity**：區分 `Gemini` 與 `Claude / GPT` 雙池，支援一鍵同步官方 5h / 週額度，並於**每次自動 `/compact` 時順手零打擾搭車刷新**（5 分鐘節流，重設時間到期立即刷新）；子代理對話自動標註歸屬主對話與角色。
  - **ChatGPT Codex**：自動讀取本機 Codex 日誌（`%USERPROFILE%\.codex` 或自訂 `codex_home`），即時顯示官方 5h / 週額度與分對話占比，自動排除 API Key 對話。
- **多機額度聚合 + iOS 桌面小工具**：透過免費 Cloudflare Worker 中轉（`/usage`）合併多台 Windows 電腦的 Antigravity 與 Codex 消耗，依 `[裝置名]` 同色拆分顯示明細；支援 `usage_sync_url` / `usage_sync_token` 獨立設定，讓副機只聚合額度、絕不覆蓋主力機的 [iOS 桌面小工具](ios-widget/README.md)（`/push`）。

### 3. 跨應用精準訊息橋接（Antigravity ↔ Codex Desktop）
- **依精確 UUID 尋址**：使用 `--bridge list` 列出兩端活躍對話，使用 `--bridge send` 精準點對點投遞。
- **發往 Codex 零介面干擾**：Antigravity → Codex 直接呼叫本機 `codex queue` 寫入目標工作階段，不彈窗、不搶焦點。
- **發往 Antigravity 即時強制投遞**：Codex → Antigravity 寫入本機收件匣，由系統匣背景服務串列化並跳過冷卻立即強制傳送。
- **防死循環與回覆信封**：內建同一組工作階段 30 分鐘內的最大互傳輪次保護（`bridge_max_rounds`），並自動附上發送方身分與可直接執行的回覆指令。

### 4. Win11 原生體驗與自動更新
- **懸浮控制面板（按專案分組）**：左鍵或右鍵點系統匣綠色 **`C`** 圖示彈出深色毛玻璃面板，支援下拉調整全域/單對話閾值（`100K`–`500K`）、單對話一鍵開關，以及獨立 **用量** 分頁。
- **60 FPS 倒數提醒卡片**：右下角置頂彈出不搶焦點的圓角卡片，支援一鍵 **取消並暫停** 或 **立即執行**。
- **應用內一鍵熱更新**：啟動時靜默檢查 GitHub Releases，發現新版可直接於應用內下載、驗證 PE 簽章並原地替換重啟，`config.json` 完整保留。
- **單檔 ~220 KB 零相依綠色版**：純原生 C# 撰寫（直接使用 Windows 10/11 內建的 .NET Framework 4.x，**無需 Python、無需 Node、無需任何執行環境**），支援高 DPI（Per-Monitor DPI v2）、三語介面與開機自動啟動。

---

## 系統需求

- **Windows 10 / 11** —— 就這樣！（無需安裝 Python 或任何執行環境）

---

## 快速開始

### 方式一：直接下載單檔執行（推薦）
1. 前往 [Releases](https://github.com/Illllllllli/antigravity-auto-compact/releases/latest) 直接下載 **`AntigravityAutoCompact.exe`**（約 220 KB）。
2. 雙擊執行即可（首次啟動會自動於同資料夾建立 `config.json`）。

### 方式二：從原始碼一鍵編譯（約 1 秒）
```powershell
git clone https://github.com/Illllllllli/antigravity-auto-compact.git
cd antigravity-auto-compact
.\build.bat
.\AntigravityAutoCompact.exe
```

左鍵或右鍵點擊工作列右下角綠色 **`C`** 圖示即可開啟懸浮控制面板：
- **對話監控頁**：按專案分組檢視活躍對話即時上下文進度，調整全域或單對話閾值（`100K`–`500K`），或一鍵停用指定對話。
- **用量統計頁**：切換 **Antigravity**（`Gemini` / `Claude / GPT`）與 **ChatGPT**（`Codex`），檢視官方 5h / 週額度與分對話占比，一鍵同步官方額度或切換單機 / 全部裝置檢視。

> **小技巧**：可直接把綠色 **`C`** 圖示從 `^` 折疊區拖曳到外部工作列，或在 **設定 → 個人化 → 工作列 → 其他系統匣圖示** 中開啟 **`Antigravity Auto-Compact`**。

---

## 跨應用精準橋接（`--bridge`）

讓 Antigravity 與 ChatGPT Codex Desktop 依精確工作階段 UUID 直接互傳訊息（發往 Antigravity 需要系統匣背景服務運行中；發往 Codex 需要系統已安裝 Codex CLI / Codex Desktop）。

> **重要提示（PowerShell）**：由於 `AntigravityAutoCompact.exe` 是 Windows GUI (`WinExe`) 程式，在 PowerShell 中呼叫 `--bridge` 時**務必加上 `| Out-String`**，否則 PowerShell 不會等待子程序結束，輸出也會遺失。

```powershell
# 1. 檢查橋接狀態（背景服務、Codex CLI、待處理收件匣）
& "D:\antigravity-auto-compact\AntigravityAutoCompact.exe" --bridge status | Out-String

# 2. 列出 Antigravity 與 Codex 兩端活躍對話（可依專案關鍵字過濾）
& "D:\antigravity-auto-compact\AntigravityAutoCompact.exe" --bridge list --project MyApp | Out-String

# 3. 靜默唯讀對方最近對話內容（零彈窗、不打擾對方、自動過濾巨型工具輸出；可選 --include-tools / --max-chars 0 / --json）
& "D:\antigravity-auto-compact\AntigravityAutoCompact.exe" --bridge read `
  --app codex --id <目標UUID或前8碼> --last 8 --out ".\peer.txt" | Out-String

# 4. 從 Antigravity 發訊息給指定 Codex 工作階段（反向發給 Antigravity 則改 --to antigravity）
& "D:\antigravity-auto-compact\AntigravityAutoCompact.exe" --bridge send `
  --to codex --id <目標UUID或前8碼> `
  --from-app antigravity --from-id <本方UUID> --from-title "審查者" `
  --kind review --file ".\message.md" | Out-String

# 5. 如需重設 30 分鐘防死循環輪次計數
& "D:\antigravity-auto-compact\AntigravityAutoCompact.exe" --bridge reset | Out-String
```

- 長訊息或包含中文/換行時建議使用 `--file <UTF-8檔案路徑>` 避免命令列跳脫問題；短訊息可直接用 `--message <文字>`。
- 只有看到輸出以 `OK:` 開頭（例如 `OK:CODEX_QUEUED`、`OK:FORCE_SENT`、`OK:SENT`）才代表投遞成功。
- 建議將橋接呼叫規範寫入 Antigravity 全域規則（`~/.gemini/config/rules/`）與 Codex 的 `AGENTS.md`，即可讓雙方 Agent 自主協作、評估與交接。

---

## 多機額度聚合與 iOS 桌面小工具

兩項功能共用 [`ios-widget/worker`](ios-widget/README.md) 中的免費 Cloudflare Worker 中轉服務：
- **主力機**：設定 `sync_url`（`https://<你的Worker>.workers.dev/push`）與 `sync_token`，即可同時驅動 iOS 桌面小工具與多機額度聚合。
- **副機（僅聚合額度）**：將 `sync_url` / `sync_token` 留空，僅設定 `usage_sync_url`（`https://<你的Worker>.workers.dev/usage`）、`usage_sync_token`（與主力機相同）和 `device_name`，即可將本機 Antigravity + Codex 用量彙整到同一面板，且絕不覆蓋主力機的 iPhone 小工具。

完整 3 步驟部署教學請見 [ios-widget/README.md](ios-widget/README.md)。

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
  "sync_url": "",
  "sync_token": "",
  "usage_sync_url": "",
  "usage_sync_token": "",
  "codex_home": "",
  "device_name": "",
  "bridge_enabled": true,
  "bridge_max_rounds": 6,
  "thread_overrides": {}
}
```

| 分類 | 欄位 | 說明 |
| :--- | :--- | :--- |
| **自動壓縮** | `language` | `"auto"`（跟隨系統）、`"en"`、`"zh-CN"` 或 `"zh-TW"` |
| | `threshold_tokens` | 全域預設自動壓縮上下文閾值（預設 `200000`） |
| | `poll_interval_sec` | 掃描間隔秒數（預設 `30`） |
| | `min_idle_sec` | 上一輪模型完成後至少靜默多久才觸發（預設 `25`） |
| | `countdown_sec` | 操作前端前的倒數提醒秒數（預設 `5`） |
| | `cooldown_sec` | 單一執行緒壓縮後的冷卻秒數（預設 `900`） |
| | `command_text` | 傳送的斜線指令（例如 `"/compact"` 或 `"/compact 已壓縮"`） |
| | `force_send_queued` | 進入排隊訊息時是否自動點擊強制傳送 |
| | `restore_previous_view` | 傳送完成後是否自動切回原對話、原視窗與滑鼠座標 |
| | `thread_overrides` | 單對話獨立規則（8 碼 ID 或標題 → 自訂閾值，`0` 表示停用），可直接於懸浮面板點選 |
| **用量與同步** | `sync_url` / `sync_token` | 可選狀態推送網址（`/push`）與 Bearer Token，僅供 [iOS 桌面小工具](ios-widget/README.md) 使用（留空則本機不推送小工具） |
| | `usage_sync_url` / `usage_sync_token` | 可選多機用量聚合網址（`/usage`）與 Bearer Token（留空預設沿用 `sync_url` / `sync_token`；填 `"off"` 可單獨關閉多機聚合） |
| | `device_name` | 多機檢視中本機的顯示名稱（例如 `"筆電"`，留空預設使用 Windows 電腦名稱） |
| | `codex_home` | 可選 Codex 資料目錄（例如 `"D:\\Codex\\.codex"`；留空自動讀取環境變數 `CODEX_HOME`，再回退 `%USERPROFILE%\.codex`） |
| **跨應用橋接** | `bridge_enabled` | 是否啟用 Antigravity ↔ Codex 跨應用 `--bridge` 傳話功能（預設 `true`） |
| | `bridge_max_rounds` | 同一組工作階段 30 分鐘內的防死循環最大自動互傳輪次（預設 `6`，範圍 `1`–`30`） |

---

## 遠端桌面 (RDP) 與螢幕保護程式說明

- **未鎖定 Windows 螢幕保護程式**：壓縮時會自動短暫喚醒屏保（如氣泡屏保），執行完畢後再自動恢復，通宵掛機不受影響。（鎖定螢幕或系統睡眠狀態下 Windows 無法接收模擬輸入。）
- **遠端桌面 (RDP)**：關閉 RDP 視窗後工作階段會進入「已中斷連線」狀態，Windows 會靜默丟棄所有模擬輸入。請參考 [tools/rdp-keep-console](tools/rdp-keep-console/README.md#繁體中文)，一鍵建立排程工作自動將中斷的工作階段轉回本機主控台。

---

## 安全與隱私

- **預設純本地執行**：未設定同步網址時，唯一的外網請求僅用於按需檢查 GitHub Releases（`api.github.com`）新版本。
- **同步僅發往使用者自建節點**：僅當你主動填寫 `sync_url` / `usage_sync_url` 時，才會向**你自己部署的** Cloudflare Worker 上報去識別化的彙整中繼資料（對話標題、token 統計、額度百分比、裝置名），絕不上傳聊天正文、提示詞、程式碼或登入憑證。
- **零客戶端修改**：不修改 Antigravity / Codex 客戶端檔案、不讀取帳號憑證、不呼叫未公開介面，僅讀取本地日誌檔案並透過 Windows 標準無障礙介面（UI Automation）與官方 `codex queue` 互動。

---

## 免責聲明

本專案由 **Illli**（[@Illllllllli](https://github.com/Illllllllli)）獨立開發並開源，**與 Google、Antigravity 或 OpenAI 官方無任何關聯、背書或授權關係**。工具僅透過 Windows 標準無障礙介面（UI Automation）與官方本機命令列操作本地可見環境，請依需求使用並自行承擔風險。

## 授權條款

[MIT](LICENSE) © 2026 Illli
