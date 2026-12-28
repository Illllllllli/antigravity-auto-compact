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
- **提前 5 秒不抢焦提醒 + 执行中状态反馈**：右下角置顶弹出原生高清深色倒计时卡片（不抢键盘焦点），执行过程中保持显示进度并在完成后提示关闭，随时可点 **取消并暂停** 或 **立即执行**。
- **真正触发 `/compact`（无视中文输入法）**：通过 Win32 原生 `SendInput` (`KEYEVENTF_UNICODE`) 注入 `/compact` 并回车锁定斜杠指令，绝不会被中文输入法把 `/` 打成 `、` 或变成纯文本。
- **排队自动强制发送**：遇到后台等待（`>_`）导致消息进入「排队消息」时，可选自动点击强制发送按钮。
- **无缝切回现场**：发完后按精确 UUID 校验切回原对话、恢复原前台软件（如 Unity / Blender / 浏览器）与原鼠标位置；若原 Antigravity 处于最小化状态还会自动缩回。
- **单文件 ~48 KB 零依赖绿色版**：纯原生 C# 编写（直接利用 Windows 10/11 自带的 .NET Framework 4.x，**无需 Python、无需 Node、无需任何运行库**），支持高分屏（Per-Monitor DPI v2）、深色右键菜单、三语自动适配、**极速无感 / 可见确认**一键切换与开机自启。

---

## 环境要求

- **Windows 10 / 11** —— 仅此而已！（无需安装 Python 或任何运行库）

---

## 快速开始

### 方式一：直接下载单文件运行（推荐）
1. 前往 [Releases](https://github.com/Illllllllli/antigravity-auto-compact/releases/latest) 直接下载 **`AntigravityAutoCompact.exe`**（仅 ~48 KB）。
2. 双击运行即可（首次启动会自动在同目录生成 `config.json`）。

### 方式二：从源码一键编译
1. 克隆仓库并运行 `.\build.bat`（调用 Windows 自带 `.NET` 编译器，约 1 秒）：
   ```powershell
   git clone https://github.com/Illllllllli/antigravity-auto-compact.git
   cd antigravity-auto-compact
   .\build.bat
   ```
2. 双击运行 `AntigravityAutoCompact.exe`。

右键任务栏右下角绿色 **`C`** 图标即可：
- 查看当前最高上下文与已压缩次数
- 一键切换 **极速无感 / 可见确认** 模式
- 测试 5 秒倒计时弹窗
- 打开并编辑 `config.json`（保存后自动热生效）
- 开关 **开机自启**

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
  "speed_mode": "fast",
  "force_send_queued": true,
  "restore_previous_view": true
}
```

| 字段 | 说明 |
| :--- | :--- |
| `language` | `"auto"`（跟随系统）、`"en"`、`"zh-CN"` 或 `"zh-TW"` |
| `threshold_tokens` | 触发自动压缩的上下文阈值（默认 `200000`） |
| `poll_interval_sec` | 扫描间隔秒数（默认 `30`） |
| `min_idle_sec` | 上一轮模型完成后至少静默多久才触发（默认 `25`） |
| `countdown_sec` | 操作前端前的倒计时提醒秒数（默认 `5`） |
| `cooldown_sec` | 单线程压缩或取消后的免打扰冷却秒数（默认 `900`） |
| `command_text` | 发送的斜杠指令（如 `"/compact"` 或 `"/compact 已压缩"`） |
| `speed_mode` | `"fast"`（极速无感，发完秒切回）或 `"visual"`（可见确认，发完停留约 1.8 秒让你看清后再切回），也可在托盘右键一键切换 |
| `force_send_queued` | 进入排队消息时是否自动点击强制发送 |
| `restore_previous_view` | 发送完成后是否自动切回原对话、原窗口与原鼠标位置 |

---

## 安全与隐私

- 100% 本地运行，**零网络请求**。
- 不修改 Antigravity 客户端文件、不读取账号凭据、不调用未公开接口。
- 仅读取本地对话日志的 token 计数，并通过 Windows 标准无障碍接口（UI Automation）与可见窗口交互。

---

## 免责声明

本项目由 **Illli**（[@Illllllllli](https://github.com/Illllllllli)）独立开发并开源，**与 Google 或 Antigravity 官方无任何关联、背书或授权关系**。工具仅通过 Windows 标准无障碍接口（UI Automation）操作本地可见界面，请按需使用并自行承担风险。

## 开源协议

[MIT](LICENSE) © 2026 Illli
