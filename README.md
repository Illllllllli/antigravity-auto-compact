# Antigravity Auto-Compact

[![Release](https://img.shields.io/github/v/release/Illllllllli/antigravity-auto-compact?style=flat-square&color=8be9fd)](https://github.com/Illllllllli/antigravity-auto-compact/releases/latest)
[![Platform](https://img.shields.io/badge/platform-Windows%2010%20%2F%2011-blue?style=flat-square)](https://github.com/Illllllllli/antigravity-auto-compact)
[![Zero Dependencies](https://img.shields.io/badge/.NET%204.x-~220%20KB%20single%20exe-50fa7b?style=flat-square)](https://github.com/Illllllllli/antigravity-auto-compact/releases/latest)
[![License](https://img.shields.io/github/license/Illllllllli/antigravity-auto-compact?style=flat-square)](LICENSE)

**English** | [简体中文](README.zh-CN.md) | [繁體中文](README.zh-TW.md)

A lightweight, zero-dependency Windows system tray companion for **Google Antigravity Desktop** (with built-in **ChatGPT Codex Desktop** integration):

- **Auto `/compact` at 200K** — automatically compacts idle or background-waiting threads before they enter the **2×** long-context quota tier.
- **Two-Level Usage & Quota Dashboard** — tracks 5h & weekly quota share per conversation across **Antigravity** (`Gemini` / `Claude & GPT`) and local **ChatGPT Codex** (OAuth sessions only, excluding API-key runs), with multi-PC aggregation and optional **iOS Home Screen Widget**.
- **Cross-App Bidirectional Bridge** — routes exact UUID-targeted real-time messages between **Antigravity** and **ChatGPT Codex Desktop** via `--bridge`.

---

## Why?

When running multiple concurrent AI coding threads:
- Crossing **200K input tokens** in Antigravity Desktop roughly **doubles (2×)** input and cache-read quota consumption per turn, and there is no built-in configurable auto-compact threshold.
- Running agents across both **Antigravity** and **ChatGPT Codex** — or across multiple Windows PCs — makes it hard to tell which thread or machine is burning your 5h / weekly quota.
- Coordinating work between an Antigravity thread and a Codex Desktop thread manually requires constant copy-pasting.

**Antigravity Auto-Compact** solves all three with **zero LLM token overhead**, **zero client patching**, and a **single ~220 KB `.exe`**.

---

## Features

### 1. Auto-Compact Engine
- **Zero-Token Local Monitoring**: Polls only the tail of local `~/.gemini/antigravity/brain/*/.system_generated/logs/transcript.jsonl` every 30s.
- **Exact UUID Targeting**: Matches sidebar links by conversation UUID via Windows UI Automation (UIA) — never confuses identically named threads across projects.
- **IME-Proof `/compact` Injection**: Uses Win32 `SendInput` (`KEYEVENTF_UNICODE`) so `/compact` always registers as a true slash command even with CJK IMEs active.
- **Smart Safety Gates**: Pauses cleanly when an unsent user draft is detected in the input box; prevents duplicate `/compact/compact` typing; wakes & restores unlocked Windows screensavers (e.g., `Bubbles.scr`); includes a zero-focus `PostMessage` + UIA fallback for minimized/RDP sessions.
- **Force-Send & Closed-Loop Verification**: Auto-clicks "Send now" when a background-waiting (`>_`) thread queues the command, verifies submission via UIA + transcript growth, and rechecks after 60s if unverified.
- **Seamless View Restore**: Switches back to the exact original conversation (verified by `Document` URL UUID), restores your previous foreground window & cursor position, and re-minimizes Antigravity if it was minimized.

### 2. Usage & Multi-Device Quota Monitor
- **Two-Level App Switcher (`Antigravity` / `ChatGPT`)**:
  - **Antigravity**: Tracks `Gemini` and `Claude & GPT` pools separately with 1-click official 5h/weekly quota sync — plus **zero-interruption auto-refresh piggybacked on `/compact`** (5-minute throttle or immediate on expired reset). Subagent threads automatically display their parent conversation and role.
  - **ChatGPT Codex**: Reads local Codex rollout logs (`%USERPROFILE%\.codex` or custom `codex_home`), extracts official 5h/weekly rate limits and per-thread share, and automatically excludes API-key sessions.
- **Multi-Device Aggregation & iOS Widget**: Merge Antigravity + Codex usage across multiple Windows PCs via a free Cloudflare Worker (`/usage`), with color-matched `[DeviceName]` thread breakdown and independent `usage_sync_url` / `usage_sync_token` settings so secondary PCs never overwrite your primary PC's [iOS Home Screen Widget](ios-widget/README.md) (`/push`).

### 3. Cross-App Bidirectional Bridge (Antigravity ↔ Codex Desktop)
- **Exact UUID Routing**: Discover threads across both apps with `--bridge list` and send real-time messages with `--bridge send`.
- **Zero-UI Codex Delivery**: Antigravity → Codex uses `codex queue` directly without touching the Codex UI or stealing focus.
- **Serialized Real-Time Antigravity Delivery**: Codex → Antigravity enqueues into the tray daemon and delivers immediately via force-send (bypassing idle cooldowns).
- **Anti-Loop & Structured Envelopes**: Enforces a per-pair 30-minute round cap (`bridge_max_rounds`) and wraps each message with sender metadata and a ready-to-run reply command.

### 4. Native Win11 UX & Self-Update
- **Modern Floating Tray Dashboard**: Left- or right-click the green **`C`** tray icon for a Win11 dark glass popover grouped by project, with dropdown thresholds (`100K`–`500K`), per-thread enable/disable switches, and a dedicated **Usage** tab.
- **60 FPS Countdown Toast**: Non-focus-stealing bottom-right rounded card with a smooth progress bar and 1-click **Cancel & Pause** or **Run Now**.
- **One-Click In-Place Self-Update**: Silently checks GitHub Releases on startup and supports in-app download, PE signature check, and seamless restart while preserving `config.json`.
- **Single ~220 KB Zero-Dependency `.exe`**: Pure C# built against Windows' built-in .NET Framework 4.x — **no Python, no Node.js, no runtime install**, Per-Monitor DPI v2, trilingual UI (`en` / `zh-CN` / `zh-TW`), and Start with Windows.

---

## Requirements

- **Windows 10 / 11** — that's it! (Uses Windows' built-in .NET Framework 4.x; no Python or external runtime needed.)

---

## Quick Start

### Option A: Download & Double-Click (Recommended)
1. Download **`AntigravityAutoCompact.exe`** from [Releases](https://github.com/Illllllllli/antigravity-auto-compact/releases/latest).
2. Double-click **`AntigravityAutoCompact.exe`** (`config.json` is created automatically on first run).

### Option B: Build from Source (~1s)
```powershell
git clone https://github.com/Illllllllli/antigravity-auto-compact.git
cd antigravity-auto-compact
.\build.bat
.\AntigravityAutoCompact.exe
```

Click (left or right) the green **`C`** icon in the system tray to open the floating dashboard:
- **Threads tab**: View live peak context, compaction count, and active threads grouped by project; set global or per-thread thresholds (`100K`–`500K`) or toggle threads off.
- **Usage tab**: Switch between **Antigravity** (`Gemini` / `Claude & GPT`) and **ChatGPT** (`Codex`), view 5h / weekly quota bars and per-thread breakdown, sync official quota, or toggle single-device vs. all-device view.

> **Tip**: Drag the green **`C`** icon out of the `^` overflow tray onto your Windows 11 taskbar, or enable **Antigravity Auto-Compact** under *Settings → Personalization → Taskbar → Other system tray icons*.

---

## Cross-App Bridge (`--bridge`)

Let Antigravity and ChatGPT Codex Desktop message each other directly by exact conversation UUID (requires the tray daemon running for Antigravity delivery, and `codex` CLI on `PATH` or installed in Codex Desktop for Codex delivery).

> **Important (PowerShell)**: Because `AntigravityAutoCompact.exe` is a Windows GUI (`WinExe`) binary, **always pipe to `| Out-String`** in PowerShell so the shell waits for completion, prints UTF-8 output, and preserves `$LASTEXITCODE`.

```powershell
# 1. Check bridge status (daemon, codex CLI, pending inbox)
& "D:\antigravity-auto-compact\AntigravityAutoCompact.exe" --bridge status | Out-String

# 2. List active conversations across Antigravity & Codex (optional --project filter)
& "D:\antigravity-auto-compact\AntigravityAutoCompact.exe" --bridge list --project MyApp | Out-String

# 3. Read recent turns from another thread silently (zero UI focus, zero token burn on the peer)
& "D:\antigravity-auto-compact\AntigravityAutoCompact.exe" --bridge read `
  --app codex --id <target-uuid-or-8char-prefix> --last 8 --out ".\peer.txt" | Out-String

# 4. Send a message from Antigravity to a Codex thread (or vice versa with --to antigravity)
& "D:\antigravity-auto-compact\AntigravityAutoCompact.exe" --bridge send `
  --to codex --id <target-uuid-or-8char-prefix> `
  --from-app antigravity --from-id <your-uuid> --from-title "Reviewer" `
  --kind review --file ".\message.md" | Out-String

# 5. Reset the 30-minute anti-loop round counter if needed
& "D:\antigravity-auto-compact\AntigravityAutoCompact.exe" --bridge reset | Out-String
```

- Use `--file <path>` (UTF-8) for multi-line or Chinese messages to avoid shell quoting issues; `--message <text>` works for short one-liners.
- Delivery succeeds only when output starts with `OK:` (`OK:CODEX_QUEUED`, `OK:FORCE_SENT`, `OK:SENT`, etc.).
- You can add a short instruction block to your Antigravity global rules (`~/.gemini/config/rules/`) and Codex `AGENTS.md` so both agents know how to call `--bridge list` and `--bridge send` autonomously.

---

## Multi-Device Quota Aggregation & iOS Widget

Both features share the same free Cloudflare Worker relay in [`ios-widget/worker`](ios-widget/README.md):
- **Primary PC**: Set `sync_url` (`https://<your-worker>.workers.dev/push`) and `sync_token` to power both the iOS Home Screen Widget and multi-device quota aggregation.
- **Secondary PCs (aggregation only)**: Leave `sync_url` / `sync_token` empty and set `usage_sync_url` (`https://<your-worker>.workers.dev/usage`), `usage_sync_token`, and `device_name` — their Antigravity + Codex usage merges into the dashboard without overwriting your iPhone widget.

See [ios-widget/README.md](ios-widget/README.md) for the 3-step Worker & Scriptable setup.

---

## Configuration (`config.json`)

Changes take effect automatically on the next scan cycle (no restart required):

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

| Category | Field | Description |
| :--- | :--- | :--- |
| **Compaction** | `language` | `"auto"` (follows Windows UI), `"en"`, `"zh-CN"`, or `"zh-TW"` |
| | `threshold_tokens` | Global default context token threshold to trigger compaction (default `200000`) |
| | `poll_interval_sec` | Scan interval in seconds (default `30`) |
| | `min_idle_sec` | Minimum quiet time after the last completed turn (default `25`) |
| | `countdown_sec` | Warning toast countdown before UI automation runs (default `5`) |
| | `cooldown_sec` | Per-thread cooldown after compaction (default `900`) |
| | `command_text` | Slash command to send (e.g. `"/compact"` or `"/compact continued"`) |
| | `force_send_queued` | Auto-click "Send now" if a background-waiting thread queues the command |
| | `restore_previous_view` | Restore previous Antigravity chat, foreground window, and cursor position |
| | `thread_overrides` | Per-conversation map (`8-char ID` or exact title → custom threshold, or `0` to disable); editable directly in the tray dashboard |
| **Sync & Usage** | `sync_url` / `sync_token` | Optional HTTPS endpoint (`/push`) & Bearer token for the [iOS Widget](ios-widget/README.md) (leave empty to disable widget push) |
| | `usage_sync_url` / `usage_sync_token` | Optional multi-device quota endpoint (`/usage`) & Bearer token (defaults to `sync_url` / `sync_token` if omitted; set `usage_sync_url` to `"off"` to disable) |
| | `device_name` | Optional display name for this PC in multi-device usage view (defaults to Windows computer name) |
| | `codex_home` | Optional local Codex data directory (e.g. `"D:\\Codex\\.codex"`; auto-detects `CODEX_HOME`, then `%USERPROFILE%\.codex`) |
| **Bridge** | `bridge_enabled` | Enable cross-app `--bridge` messaging between Antigravity and Codex Desktop (default `true`) |
| | `bridge_max_rounds` | Anti-loop round cap per conversation pair within 30 minutes (default `6`, range `1`–`30`) |

---

## Remote Desktop (RDP) & Screensavers

- **Unlocked Windows Screensavers**: Automatically woken and cleanly restored after compaction so overnight runs keep working with screensavers like *Bubbles* enabled. (Locked/sleep sessions cannot accept Windows UI input.)
- **Remote Desktop (RDP)**: Closing an RDP window leaves the session *Disconnected*, where Windows drops simulated input. See [tools/rdp-keep-console](tools/rdp-keep-console/README.md) for a one-click Scheduled Task that hands disconnected RDP sessions back to the local console automatically.

---

## Safety & Privacy

- **Local by default**: Without sync configured, the only outbound request is checking GitHub Releases (`api.github.com`) for new versions.
- **Self-hosted sync only**: When you opt into `sync_url` or `usage_sync_url`, only anonymized metadata (thread titles, token counts, quota percentages, and device name) is sent to **your own** Cloudflare Worker — never chat messages, prompts, source code, or auth tokens.
- **Zero client modification**: Does not patch Antigravity or Codex binaries, read credentials, or call undocumented APIs. Interacts strictly via local log files, standard Windows UI Automation, and the official `codex queue` CLI.

---

## Disclaimer

This project is an independent open-source utility created by **Illli** ([@Illllllllli](https://github.com/Illllllllli)) and is **not affiliated with, endorsed by, or officially connected to Google, Antigravity, or OpenAI**. It automates local UI interactions via standard Windows Accessibility APIs — use at your own discretion.

## License

[MIT](LICENSE) © 2026 Illli
