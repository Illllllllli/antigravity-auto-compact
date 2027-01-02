# Antigravity Auto-Compact

[English](README.md) | **简体中文** | [繁體中文](README.zh-TW.md)

一个极简、零第三方依赖的 Windows 系统托盘小工具：自动监测 **Google Antigravity Desktop** 中所有对话的上下文长度，在闲置或后台等待（`>_`）且跨过 **200K** 时自动触发 `/compact`，避免多线程并发踩进 2× 长上下文高价区，显著节省额度。

---

## 为什么要做它？

在 Antigravity 桌面端多开线程并发干活时：
- 上下文一旦跨过 **200K tokens**，每轮输入与缓存读取的额度消耗都会直接**翻倍（2×）**；
- 桌面端目前不支持自定义自动压缩阈值；
- 开十几个线程时靠人工一个个盯、一个个 `/compact` 极其打断心流。

**Antigravity Auto-Compact** 以 **0 模型额度消耗、0 客户端侵入** 的方式自动帮你把上下文压回舒适区。

---

## 核心特性

- **零额度本地监测**：每 30 秒仅读取本地 `~/.gemini/antigravity/brain/*/.system_generated/logs/transcript.jsonl` 末尾，不调用任何 LLM。
- **按 UUID 精准定位**：通过 Windows 原生 UI Automation 读取侧边栏链接的对话 UUID，哪怕多个项目里都叫 `工作线程1` 也绝不点错。
- **60 FPS Win11 圆角深色提醒卡片**：右下角置顶弹出不抢键盘焦点的原生圆角卡片，采用 60 FPS 渐变胶囊进度条与呼吸状态灯，执行过程中保持流光进度反馈，随时可点 **取消并暂停** 或 **立即执行**。
- **Win11 悬浮控制面板（按项目分组）**：左键或右键点托盘图标弹出深色悬浮面板，自动按项目分组展示活跃对话与实时上下文进度条，支持 **下拉列表选择全局/单对话阈值（100K–500K）** 与 **单对话一键禁用开关**。
- **真正触发 `/compact`（无视中文输入法）**：通过 Win32 原生 `SendInput` (`KEYEVENTF_UNICODE`) 注入 `/compact` 并回车锁定斜杠指令，绝不会被中文输入法把 `/` 打成 `、` 或变成纯文本。
- **排队自动强制发送 + 闭环校验**：遇到后台等待（`>_`）导致消息进入「排队消息」时自动点击强制发送（支持重新测距双次补点），通过 UIA `TextPattern` 与排队横幅双重校验提交状态，未确认则 60 秒后智能复检。
- **无缝切回现场**：发完后按精确 UUID 校验切回原对话、恢复原前台软件与原鼠标位置；若原 Antigravity 处于最小化状态还会自动缩回。
- **应用内一键自动更新**：启动时后台静默检查 GitHub Releases，发现新版后可在应用内直接下载、校验 PE 签名并原地热替换重启，无需跳转浏览器，配置完整保留。
- **双层用量与额度监控面板（Antigravity + ChatGPT Codex）**：顶部按应用切换 **Antigravity**（`Gemini` / `Claude / GPT`，支持一键同步官方 5h/周额度，且每次自动 `/compact` 时顺手零打扰搭车刷新）与 **ChatGPT**（自动读取本机 **Codex Desktop** 对话日志的官方 5h/周额度与分对话占比，自动排除 API Key 对话）。
- **多机额度聚合 + 可选 iOS 桌面小组件**：通过免费 Cloudflare Worker 中转（`/usage`）合并多台 Windows 电脑的 Antigravity 与 Codex 额度消耗，按 `[设备名]` 同色拆分展示明细；支持 `usage_sync_url` / `usage_sync_token` 独立配置，让副机只聚合额度、不覆盖主力机的 [iOS 桌面小组件](ios-widget/README.md)（`/push`）。
- **跨应用精准消息桥接（Antigravity ↔ ChatGPT Codex Desktop）**：通过 `--bridge list` / `--bridge send` 按精确会话 UUID 在 Antigravity 与 Codex Desktop 之间实时双向传话（发往 Codex 走本地 `codex queue` 零界面干扰；发往 Antigravity 走守护进程实时强制发送），内置防死循环轮次上限与结构化回复信封。
- **单文件 ~90 KB 零依赖绿色版**：纯原生 C# 编写（直接利用 Windows 10/11 自带的 .NET Framework 4.x，**无需 Python、无需 Node、无需任何运行库**），支持高分屏（Per-Monitor DPI v2）、三语自动适配与开机自启。

---

## 环境要求

- **Windows 10 / 11** —— 仅此而已！（无需安装 Python 或任何运行库）

---

## 快速开始

### 方式一：直接下载单文件运行（推荐）
1. 前往 [Releases](https://github.com/Illllllllli/antigravity-auto-compact/releases/latest) 直接下载 **`AntigravityAutoCompact.exe`**（仅 ~90 KB）。
2. 双击运行即可（首次启动会自动在同目录生成 `config.json`）。

### 方式二：从源码一键编译
1. 克隆仓库并运行 `.\build.bat`（调用 Windows 自带 `.NET` 编译器，约 1 秒）：
   ```powershell
   git clone https://github.com/Illllllllli/antigravity-auto-compact.git
   cd antigravity-auto-compact
   .\build.bat
   ```
2. 双击运行 `AntigravityAutoCompact.exe`。

左键或右键任务栏右下角绿色 **`C`** 图标，弹出悬浮控制面板即可：
- 按项目分组查看所有活跃对话的实时上下文进度
- 通过下拉列表调整**全局默认阈值**或**单个对话的独立阈值**，或一键开关禁用指定对话
- 一键暂停/恢复监控、测试 60 FPS 倒计时弹窗、编辑 `config.json`、查看日志、开关开机自启或**一键检查并自动更新**

> **小技巧**：可以直接把绿色 **`C`** 图标从 `^` 折叠区拖到外部任务栏，或在 **设置 → 个性化 → 任务栏 → 其他系统托盘图标** 中打开 **`Antigravity Auto-Compact`**。

---

## 配置说明（`config.json`）

修改后下一轮扫描自动生效，无需重启：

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

| 字段 | 说明 |
| :--- | :--- |
| `language` | `"auto"`（跟随系统）、`"en"`、`"zh-CN"` 或 `"zh-TW"` |
| `threshold_tokens` | 全局默认自动压缩上下文阈值（默认 `200000`） |
| `poll_interval_sec` | 扫描间隔秒数（默认 `30`） |
| `min_idle_sec` | 上一轮模型完成后至少静默多久才触发（默认 `25`） |
| `countdown_sec` | 操作前端前的倒计时提醒秒数（默认 `5`） |
| `cooldown_sec` | 单线程压缩后的免打扰冷却秒数（默认 `900`） |
| `command_text` | 发送的斜杠指令（如 `"/compact"` 或 `"/compact 已压缩"`） |
| `force_send_queued` | 进入排队消息时是否自动点击强制发送 |
| `restore_previous_view` | 发送完成后是否自动切回原对话、原窗口与原鼠标位置 |
| `thread_overrides` | 单对话独立规则（8 位 ID 或标题 → 自定义阈值，`0` 表示关闭），可直接在悬浮面板中点选 |
| `sync_url` / `sync_token` | 可选状态推送地址（`/push`）与 Bearer Token，仅用于 [iOS 桌面小组件](ios-widget/README.md)（留空则本机不推送小组件） |
| `usage_sync_url` / `usage_sync_token` | 可选多机用量聚合地址（`/usage`）与 Bearer Token（留空默认沿用 `sync_url` / `sync_token`；填 `"off"` 可单独关闭多机聚合） |
| `device_name` | 多机视图里本机的显示名称（如 `"笔记本"`，留空默认使用 Windows 计算机名） |
| `codex_home` | 可选 Codex 数据目录（如 `"D:\\Codex\\.codex"`；留空自动读取环境变量 `CODEX_HOME`，再回退 `%USERPROFILE%\.codex`） |
| `bridge_enabled` | 是否启用 Antigravity ↔ Codex 跨应用 `--bridge` 传话功能（默认 `true`） |
| `bridge_max_rounds` | 同一对会话 30 分钟内的防死循环最大自动互发轮次（默认 `6`） |

---

## 通过远程桌面 (RDP) 使用

关闭 RDP 窗口后会话变为「已断开」，Windows 会静默丢弃所有模拟输入，导致 `/compact` 无法发送。请参考 [tools/rdp-keep-console](tools/rdp-keep-console/README.md#简体中文)，一键创建计划任务，自动将断开的会话转回本地控制台。

---

## 安全与隐私

- 100% 本地监控运行，唯一的外网请求仅用于按需检查 GitHub Releases（`api.github.com`）新版本。
- 不修改 Antigravity 客户端文件、不读取账号凭据、不调用未公开接口。
- 仅读取本地对话日志的 token 计数，并通过 Windows 标准无障碍接口（UI Automation）与可见窗口交互。

---

## 免责声明

本项目由 **Illli**（[@Illllllllli](https://github.com/Illllllllli)）独立开发并开源，**与 Google 或 Antigravity 官方无任何关联、背书或授权关系**。工具仅通过 Windows 标准无障碍接口（UI Automation）操作本地可见界面，请按需使用并自行承担风险。

## 开源协议

[MIT](LICENSE) © 2026 Illli
