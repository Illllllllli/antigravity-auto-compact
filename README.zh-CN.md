# Antigravity Auto-Compact

[![Release](https://img.shields.io/github/v/release/Illllllllli/antigravity-auto-compact?style=flat-square&color=8be9fd)](https://github.com/Illllllllli/antigravity-auto-compact/releases/latest)
[![Platform](https://img.shields.io/badge/platform-Windows%2010%20%2F%2011-blue?style=flat-square)](https://github.com/Illllllllli/antigravity-auto-compact)
[![Zero Dependencies](https://img.shields.io/badge/.NET%204.x-~220%20KB%20single%20exe-50fa7b?style=flat-square)](https://github.com/Illllllllli/antigravity-auto-compact/releases/latest)
[![License](https://img.shields.io/github/license/Illllllllli/antigravity-auto-compact?style=flat-square)](LICENSE)

[English](README.md) | **简体中文** | [繁體中文](README.zh-TW.md)

一个极简、零第三方依赖的 Windows 系统托盘助手，专为 **Google Antigravity Desktop**（并原生集成 **ChatGPT Codex Desktop**）打造：

- **200K 自动 `/compact` 省额度** —— 自动监测闲置或后台等待中的对话，在跨入 **2×** 长上下文高价区前自动压缩。
- **双层用量与多机额度看板** —— 在一个面板里查看 **Antigravity**（`Gemini` / `Claude / GPT`）与本机 **ChatGPT Codex**（仅统计 OAuth 订阅额度，自动排除 API Key）的 5h / 周额度与分对话占比，支持多台电脑聚合与可选 **iOS 桌面小组件**。
- **跨应用双向精准桥接** —— 通过 `--bridge` 按精确会话 UUID 在 **Antigravity** 与 **ChatGPT Codex Desktop** 之间实时双向传话协作。

---

## 为什么要做它？

多线程并发用 AI 写代码时常见的三个痛点：
- 在 Antigravity 桌面端，上下文一旦跨过 **200K tokens**，每轮输入与缓存读取的额度消耗都会直接**翻倍（2×）**，而官方客户端暂无可配置的自动压缩阈值。
- 同时用 **Antigravity** 和 **ChatGPT Codex**，甚至多台 Windows 电脑一起跑时，很难一眼看出究竟是哪台机子、哪个对话吃掉了 5h / 周额度。
- 想让 Antigravity 里的审查线程和 Codex 里的开发线程直接沟通交接时，全靠人工来回复制粘贴非常打断心流。

**Antigravity Auto-Compact** 以 **0 模型额度消耗、0 客户端侵入、单文件 ~220 KB** 的方式一次解决以上全部问题。

---

## 核心特性

### 1. 自动 `/compact` 压缩引擎
- **零额度本地监测**：每 30 秒仅读取本地 `~/.gemini/antigravity/brain/*/.system_generated/logs/transcript.jsonl` 末尾，不调用任何 LLM。
- **按 UUID 精准定位**：通过 Windows 原生 UI Automation 读取侧边栏链接的对话 UUID，哪怕多个项目里都叫 `工作线程1` 也绝不点错。
- **真正触发 `/compact`（无视中文输入法）**：通过 Win32 `SendInput` (`KEYEVENTF_UNICODE`) 注入指令并回车锁定斜杠命令，绝不会被中文输入法把 `/` 打成 `、` 或变成纯文本。
- **多重防误触与环境兼容**：检测到输入框有未发送草稿时自动暂缓一轮；防重复输入 `/compact/compact`；自动唤醒并恢复未锁屏的 Windows 屏保（如气泡屏保 `Bubbles.scr`）；内置最小化/RDP 场景的零焦点 `PostMessage` + UIA 兜底。
- **排队自动强制发送 + 闭环校验**：遇到后台等待（`>_`）导致消息进入「排队消息」时自动点击强制发送，通过 UIA 与日志增长双重校验提交状态，未确认则 60 秒后智能复检。
- **无缝切回现场**：发完后按精确 UUID 校验切回原对话、恢复原前台窗口与鼠标位置；若原 Antigravity 处于最小化状态还会自动缩回。

### 2. 双层用量监控与多机额度聚合
- **按应用双层切换（`Antigravity` / `ChatGPT`）**：
  - **Antigravity**：区分 `Gemini` 与 `Claude / GPT` 双池，支持一键同步官方 5h / 周额度，并在**每次自动 `/compact` 时顺手零打扰搭车刷新**（5 分钟节流，重置时间过期立即刷新）；子代理对话自动标注归属主对话与角色。
  - **ChatGPT Codex**：自动读取本机 Codex 日志（`%USERPROFILE%\.codex` 或自定义 `codex_home`），实时展示官方 5h / 周额度与分对话占比，自动排除 API Key 对话。
- **多机额度聚合 + iOS 桌面小组件**：通过免费 Cloudflare Worker 中转（`/usage`）合并多台 Windows 电脑的 Antigravity 与 Codex 消耗，按 `[设备名]` 同色拆分展示明细；支持 `usage_sync_url` / `usage_sync_token` 独立配置，让副机只聚合额度、绝不覆盖主力机的 [iOS 桌面小组件](ios-widget/README.md)（`/push`）。

### 3. 跨应用精准消息桥接（Antigravity ↔ Codex Desktop）
- **按精确 UUID 寻址**：用 `--bridge list` 列出两端活跃对话，用 `--bridge send` 精准点对点投递。
- **发往 Codex 零界面干扰**：Antigravity → Codex 直接调用本地 `codex queue` 写入目标会话，不弹窗、不抢焦点。
- **发往 Antigravity 实时强制投递**：Codex → Antigravity 写入本地收件箱，由托盘守护进程串行化并跳过冷却立即强制发送。
- **防死循环与回复信封**：内置同一对会话 30 分钟内的最大互发轮次保护（`bridge_max_rounds`），并自动附带发送方身份与可直接执行的回复命令。

### 4. Win11 原生体验与自更新
- **悬浮控制面板（按项目分组）**：左键或右键点托盘绿色 **`C`** 图标弹出深色毛玻璃面板，支持下拉调整全局/单对话阈值（`100K`–`500K`）、单对话一键开关，以及独立 **用量** 标签页。
- **60 FPS 倒计时卡片**：右下角置顶弹出不抢焦点的圆角提醒卡片，支持一键 **取消并暂停** 或 **立即执行**。
- **应用内一键热更新**：启动时静默检查 GitHub Releases，发现新版可在应用内直接下载、校验 PE 签名并原地替换重启，`config.json` 完整保留。
- **单文件 ~220 KB 零依赖绿色版**：纯原生 C# 编写（直接利用 Windows 10/11 自带 .NET Framework 4.x，**无需 Python、无需 Node、无需任何运行库**），支持高分屏（Per-Monitor DPI v2）、三语界面与开机自启。

---

## 环境要求

- **Windows 10 / 11** —— 仅此而已！（无需安装 Python 或任何运行库）

---

## 快速开始

### 方式一：直接下载单文件运行（推荐）
1. 前往 [Releases](https://github.com/Illllllllli/antigravity-auto-compact/releases/latest) 直接下载 **`AntigravityAutoCompact.exe`**（~220 KB）。
2. 双击运行即可（首次启动会自动在同目录生成 `config.json`）。

### 方式二：从源码一键编译（约 1 秒）
```powershell
git clone https://github.com/Illllllllli/antigravity-auto-compact.git
cd antigravity-auto-compact
.\build.bat
.\AntigravityAutoCompact.exe
```

左键或右键任务栏右下角绿色 **`C`** 图标即可打开悬浮控制面板：
- **对话监控页**：按项目分组查看活跃对话实时上下文进度，调整全局或单对话阈值（`100K`–`500K`），或一键禁用指定对话。
- **用量统计页**：切换 **Antigravity**（`Gemini` / `Claude / GPT`）与 **ChatGPT**（`Codex`），查看官方 5h / 周额度与分对话占比，一键同步官方额度或切换单机 / 全部设备视图。

> **小技巧**：可直接把绿色 **`C`** 图标从 `^` 折叠区拖到外部任务栏，或在 **设置 → 个性化 → 任务栏 → 其他系统托盘图标** 中打开 **`Antigravity Auto-Compact`**。

---

## 跨应用精准桥接（`--bridge`）

让 Antigravity 与 ChatGPT Codex Desktop 按精确会话 UUID 直接互发消息（发往 Antigravity 需要托盘守护进程运行中；发往 Codex 需要系统已安装 Codex CLI / Codex Desktop）。

> **重要提示（PowerShell）**：由于 `AntigravityAutoCompact.exe` 是 Windows GUI (`WinExe`) 程序，在 PowerShell 中调用 `--bridge` 时**必须加上 `| Out-String`**，否则 PowerShell 不会等待子进程退出，输出也会丢失。

```powershell
# 1. 检查桥接状态（守护进程、Codex CLI、待处理收件箱）
& "D:\antigravity-auto-compact\AntigravityAutoCompact.exe" --bridge status | Out-String

# 2. 列出 Antigravity 与 Codex 两端活跃对话（可按项目关键词过滤）
& "D:\antigravity-auto-compact\AntigravityAutoCompact.exe" --bridge list --project MyApp | Out-String

# 3. 静默只读对方最近对话内容（零弹窗、不打扰对方、自动过滤巨型工具输出；可选 --include-tools / --max-chars 0 / --json）
& "D:\antigravity-auto-compact\AntigravityAutoCompact.exe" --bridge read `
  --app codex --id <目标UUID或前8位> --last 8 --out ".\peer.txt" | Out-String

# 4. 从 Antigravity 发消息给指定 Codex 会话（反向发给 Antigravity 则改 --to antigravity）
& "D:\antigravity-auto-compact\AntigravityAutoCompact.exe" --bridge send `
  --to codex --id <目标UUID或前8位> `
  --from-app antigravity --from-id <本方UUID> --from-title "审查者" `
  --kind review --file ".\message.md" | Out-String

# 5. 如需重置 30 分钟防死循环轮次计数
& "D:\antigravity-auto-compact\AntigravityAutoCompact.exe" --bridge reset | Out-String
```

- 长消息或包含中文/换行时推荐使用 `--file <UTF-8文件路径>` 避免命令行转义问题；短消息可直接用 `--message <文本>`。
- 只有看到输出以 `OK:` 开头（如 `OK:CODEX_QUEUED`、`OK:FORCE_SENT`、`OK:SENT`）才算投递成功。
- 建议将桥接调用规范写入 Antigravity 全局规则（`~/.gemini/config/rules/`）与 Codex 的 `AGENTS.md`，即可实现双方 Agent 自主协作、评估与交接。

---

## 多机额度聚合与 iOS 桌面小组件

两项功能共用 [`ios-widget/worker`](ios-widget/README.md) 里的免费 Cloudflare Worker 中转服务：
- **主力机**：配置 `sync_url`（`https://<你的Worker>.workers.dev/push`）与 `sync_token`，即可同时驱动 iOS 桌面小组件与多机额度聚合。
- **副机（仅聚合额度）**：把 `sync_url` / `sync_token` 留空，仅配置 `usage_sync_url`（`https://<你的Worker>.workers.dev/usage`）、`usage_sync_token`（与主力机一致）和 `device_name`，即可把本机 Antigravity + Codex 用量汇总到同一面板，且绝不覆盖主力机的 iPhone 小组件。

完整 3 步部署教程见 [ios-widget/README.md](ios-widget/README.md)。

---

## 配置说明（`config.json`）

修改保存后下一轮扫描自动生效，无需重启：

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

| 分类 | 字段 | 说明 |
| :--- | :--- | :--- |
| **自动压缩** | `language` | `"auto"`（跟随系统）、`"en"`、`"zh-CN"` 或 `"zh-TW"` |
| | `threshold_tokens` | 全局默认自动压缩上下文阈值（默认 `200000`） |
| | `poll_interval_sec` | 扫描间隔秒数（默认 `30`） |
| | `min_idle_sec` | 上一轮模型完成后至少静默多久才触发（默认 `25`） |
| | `countdown_sec` | 操作前端前的倒计时提醒秒数（默认 `5`） |
| | `cooldown_sec` | 单线程压缩后的免打扰冷却秒数（默认 `900`） |
| | `command_text` | 发送的斜杠指令（如 `"/compact"` 或 `"/compact 已压缩"`） |
| | `force_send_queued` | 进入排队消息时是否自动点击强制发送 |
| | `restore_previous_view` | 发送完成后是否自动切回原对话、原窗口与原鼠标位置 |
| | `thread_overrides` | 单对话独立规则（8 位 ID 或标题 → 自定义阈值，`0` 表示关闭），可直接在悬浮面板中点选 |
| **用量与同步** | `sync_url` / `sync_token` | 可选状态推送地址（`/push`）与 Bearer Token，仅用于 [iOS 桌面小组件](ios-widget/README.md)（留空则本机不推送小组件） |
| | `usage_sync_url` / `usage_sync_token` | 可选多机用量聚合地址（`/usage`）与 Bearer Token（留空默认沿用 `sync_url` / `sync_token`；填 `"off"` 可单独关闭多机聚合） |
| | `device_name` | 多机视图里本机的显示名称（如 `"笔记本"`，留空默认使用 Windows 计算机名） |
| | `codex_home` | 可选 Codex 数据目录（如 `"D:\\Codex\\.codex"`；留空自动读取环境变量 `CODEX_HOME`，再回退 `%USERPROFILE%\.codex`） |
| **跨应用桥接** | `bridge_enabled` | 是否启用 Antigravity ↔ Codex 跨应用 `--bridge` 传话功能（默认 `true`） |
| | `bridge_max_rounds` | 同一对会话 30 分钟内的防死循环最大自动互发轮次（默认 `6`，范围 `1`–`30`） |

---

## 远程桌面 (RDP) 与屏保说明

- **未锁屏 Windows 屏保**：压缩时会自动短暂唤醒屏保（如气泡屏保），执行完毕后再自动恢复，通宵挂机不受影响。（锁屏或系统休眠状态下 Windows 无法接收模拟输入。）
- **远程桌面 (RDP)**：关闭 RDP 窗口后会话会进入「已断开」状态，Windows 会静默丢弃所有模拟输入。请参考 [tools/rdp-keep-console](tools/rdp-keep-console/README.md#简体中文)，一键创建计划任务自动将断开的会话转回本地控制台。

---

## 安全与隐私

- **默认纯本地运行**：未配置同步地址时，唯一的外网请求仅用于按需检查 GitHub Releases（`api.github.com`）新版本。
- **同步仅发往用户自建节点**：仅当你主动填写 `sync_url` / `usage_sync_url` 时，才会向**你自己部署的** Cloudflare Worker 上报脱敏后的聚合元数据（对话标题、token 统计、额度百分比、设备名），绝不上传聊天正文、提示词、代码或登录凭据。
- **零客户端修改**：不修改 Antigravity / Codex 客户端文件、不读取账号凭据、不调用未公开接口，仅读取本地日志文件并通过 Windows 标准无障碍接口（UI Automation）与官方 `codex queue` 交互。

---

## 免责声明

本项目由 **Illli**（[@Illllllllli](https://github.com/Illllllllli)）独立开发并开源，**与 Google、Antigravity 或 OpenAI 官方无任何关联、背书或授权关系**。工具仅通过 Windows 标准无障碍接口（UI Automation）与官方本地命令行操作本地可见环境，请按需使用并自行承担风险。

## 开源协议

[MIT](LICENSE) © 2026 Illli
