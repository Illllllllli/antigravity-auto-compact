# Antigravity Auto-Compact

**English** | [简体中文](README.zh-CN.md) | [繁體中文](README.zh-TW.md)

A lightweight, zero-dependency Windows system tray utility that automatically monitors your **Google Antigravity Desktop** conversations and triggers `/compact` once an idle (or background-waiting) thread crosses **200K context tokens** — keeping your quota burn out of the 2x long-context pricing tier.

---

## Why?

When running multiple concurrent agent threads in Antigravity Desktop:
- Crossing **200K input tokens** roughly **doubles (2×)** input and cache-read quota consumption per turn.
- Antigravity Desktop does not currently expose a user-configurable auto-compact threshold.
- Manually tracking and compacting 10+ concurrent threads breaks focus.

**Antigravity Auto-Compact** solves this with **zero token overhead** and **zero modifications** to Antigravity itself.

---

## Features

- **Zero-Token Local Monitoring**: Polls only the tail of local `~/.gemini/antigravity/brain/*/.system_generated/logs/transcript.jsonl` every 30s.
- **Exact UUID Targeting**: Uses native Windows UI Automation (UIA) to match sidebar links by conversation UUID — never confuses identically named threads across projects.
- **5-Second Non-Focus-Stealing Countdown**: Pops up a crisp native HiDPI dark warning card in the bottom-right corner without stealing keyboard focus, stays open with live progress during execution, and offers one-click **Cancel & Pause** or **Run Now**.
- **Real `/compact` Slash Command (IME-Proof)**: Uses Win32 `SendInput` (`KEYEVENTF_UNICODE`) to type `/compact` and press `Enter` so Antigravity actually converts it into a real slash command (even with Chinese/Japanese IME enabled).
- **Force-Send Queued Messages**: Optional automatic click on the "Send now" button if a background-waiting (`>_`) thread queues the message.
- **Seamless View Restore**: Automatically switches back to the exact original conversation (verified by `Document` URL UUID), restores your previous foreground app & cursor position, and re-minimizes Antigravity if it was minimized.
- **Single ~48 KB Zero-Dependency `.exe`**: Pure C# (.NET Framework 4.x built into Windows 10/11) — **no Python, no Node.js, no runtime install**. Includes Per-Monitor DPI v2 dark menu, trilingual UI (`en` / `zh-CN` / `zh-TW`), Fast/Visual speed mode toggle, live peak context status, pause/resume, and Start with Windows.

---

## Requirements

- **Windows 10 / 11** — that's it! (Uses Windows' built-in .NET Framework 4.x; **no Python or external runtime needed**.)

---

## Quick Start

### Option A: Download & Double-Click (Recommended)
1. Download **`AntigravityAutoCompact.exe`** from [Releases](https://github.com/Illllllllli/antigravity-auto-compact/releases/latest).
2. Double-click **`AntigravityAutoCompact.exe`** (`config.json` is created automatically on first run).

### Option B: Build from Source
1. Clone this repository and run `.\build.bat` (uses Windows' built-in `.NET` `csc.exe`, ~1 second):
   ```powershell
   git clone https://github.com/Illllllllli/antigravity-auto-compact.git
   cd antigravity-auto-compact
   .\build.bat
   ```
2. Run `AntigravityAutoCompact.exe`.

Right-click the green **`C`** icon in the system tray to:
- View live peak context & compaction count
- Switch between **Fast & Unobtrusive** and **Visual Confirm** modes
- Test the 5-second countdown popup
- Edit `config.json` (hot-reloaded automatically)
- Toggle **Start with Windows**

> **Tip**: Drag the green **`C`** icon out of the `^` overflow tray onto your Windows 11 taskbar, or enable **Antigravity Auto-Compact** under *Settings → Personalization → Taskbar → Other system tray icons*.

---

## Configuration (`config.json`)

Changes take effect automatically on the next scan cycle:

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

| Field | Description |
| :--- | :--- |
| `language` | `"auto"` (follows Windows UI), `"en"`, `"zh-CN"`, or `"zh-TW"` |
| `threshold_tokens` | Context token threshold to trigger compaction (default `200000`) |
| `poll_interval_sec` | How often to scan transcripts (default `30`s) |
| `min_idle_sec` | Minimum quiet time after the last completed model turn (default `25`s) |
| `countdown_sec` | Warning popup countdown before UI automation runs (default `5`s) |
| `cooldown_sec` | Snooze/cooldown per thread after compact or cancel (default `900`s) |
| `command_text` | Slash command to send (e.g. `"/compact"` or `"/compact continued"`) |
| `speed_mode` | `"fast"` (quick unobtrusive switch-back) or `"visual"` (holds ~1.8s so you see it compact before returning) |
| `force_send_queued` | Auto-click "Send now" if a background-waiting thread queues the command |
| `restore_previous_view` | Restore previous Antigravity chat, foreground window, and cursor position |

---

## Safety & Privacy

- 100% local — makes **zero** network requests.
- Does not patch Antigravity binaries, inspect auth tokens, or call undocumented APIs.
- Only reads your local `transcript.jsonl` token counts and interacts with the visible Antigravity desktop window via standard Windows Accessibility (UI Automation).

---

## Disclaimer

This project is an independent open-source utility created by **Illli** ([@Illllllllli](https://github.com/Illllllllli)) and is **not affiliated with, endorsed by, or officially connected to Google or Antigravity**. It automates local UI interactions via standard Windows Accessibility APIs — use at your own discretion.

## License

[MIT](LICENSE) © 2026 Illli
