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
- **60 FPS Win11 Glass Countdown Toast**: Pops up a native rounded dark card with a silky 60 FPS gradient progress bar in the bottom-right corner without stealing keyboard focus, stays open with a shimmering progress indicator during execution, and offers one-click **Cancel & Pause** or **Run Now**.
- **Modern Floating Control Panel (Project-Grouped)**: Left- or right-click the tray icon to open a sleek Win11 popover dashboard showing active conversations **grouped by project**, live context progress bars, **dropdown threshold pickers** (global & per-thread), and **1-click per-thread enable/disable switches**.
- **Real `/compact` Slash Command (IME-Proof)**: Uses Win32 `SendInput` (`KEYEVENTF_UNICODE`) to type `/compact` and press `Enter` so Antigravity actually converts it into a real slash command (even with Chinese/Japanese IME enabled).
- **Force-Send Queued Messages & Closed-Loop Verification**: Automatically clicks the "Send now" button (with fresh-coordinate retry) if a background-waiting (`>_`) thread queues the message, verifies via UIA `TextPattern` & queued-banner checks, and smartly rechecks after 60s if unverified.
- **Seamless View Restore**: Automatically switches back to the exact original conversation (verified by `Document` URL UUID), restores your previous foreground app & cursor position, and re-minimizes Antigravity if it was minimized.
- **One-Click In-Place Self-Update**: Silently checks GitHub Releases on startup and supports one-click in-app download, PE signature verification, and seamless restart without leaving your desktop.
- **Two-Level Usage & Quota Dashboard (Antigravity + ChatGPT Codex)**: Track 5h & weekly quota share per conversation across **Antigravity** (`Gemini` / `Claude / GPT` with 1-click official quota sync + zero-interruption auto-refresh piggybacked on `/compact`) and local **ChatGPT Codex Desktop** (`Codex` ChatGPT OAuth sessions read directly from local rollout logs, automatically excluding API-key turns).
- **Multi-Device Quota Aggregation & Optional iOS Widget**: Merge Antigravity + Codex usage across multiple Windows PCs through the free Cloudflare Worker relay (`/usage`), with color-matched per-device thread breakdown and independent `usage_sync_url` / `usage_sync_token` fields so secondary PCs can aggregate quota without overwriting your primary [iOS Home Screen Widget](ios-widget/README.md) (`/push`).
- **Cross-App Bidirectional Bridge (Antigravity ↔ ChatGPT Codex Desktop)**: Use `--bridge list` / `--bridge send` to route real-time messages by exact conversation UUID between Antigravity and Codex Desktop (`codex queue` zero-UI delivery for Codex; serialized real-time force-send for Antigravity), with anti-loop round limits and structured reply envelopes.
- **Single ~90 KB Zero-Dependency `.exe`**: Pure C# (.NET Framework 4.x built into Windows 10/11) — **no Python, no Node.js, no runtime install**, Per-Monitor DPI v2, trilingual UI (`en` / `zh-CN` / `zh-TW`), and Start with Windows.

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

Click (left or right) the green **`C`** icon in the system tray to open the floating control panel:
- View live peak context, compaction count, and active threads **grouped by project**
- Pick global or per-thread thresholds from a dropdown (`100K`–`500K`), or toggle individual threads off
- Pause/resume monitoring, test the countdown toast, open `config.json` / logs, toggle **Start with Windows**, or **one-click self-update**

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
  "force_send_queued": true,
  "restore_previous_view": true,
  "thread_overrides": {}
}
```

| Field | Description |
| :--- | :--- |
| `language` | `"auto"` (follows Windows UI), `"en"`, `"zh-CN"`, or `"zh-TW"` |
| `threshold_tokens` | Global default context token threshold to trigger compaction (default `200000`) |
| `poll_interval_sec` | How often to scan transcripts (default `30`s) |
| `min_idle_sec` | Minimum quiet time after the last completed model turn (default `25`s) |
| `countdown_sec` | Warning popup countdown before UI automation runs (default `5`s) |
| `cooldown_sec` | Snooze/cooldown per thread after compact (default `900`s) |
| `command_text` | Slash command to send (e.g. `"/compact"` or `"/compact continued"`) |
| `force_send_queued` | Auto-click "Send now" if a background-waiting thread queues the command |
| `restore_previous_view` | Restore previous Antigravity chat, foreground window, and cursor position |
| `thread_overrides` | Per-conversation map (`8-char ID` or exact title → custom token threshold, or `0` to disable); editable directly in the tray dashboard |
| `sync_url` / `sync_token` | Optional HTTPS endpoint (`/push`) & Bearer token for the [iOS Widget](ios-widget/README.md) (leave empty to disable widget push) |
| `usage_sync_url` / `usage_sync_token` | Optional multi-device quota aggregation endpoint (`/usage`) & Bearer token (defaults to `sync_url` / `sync_token` if omitted; set `usage_sync_url` to `"off"` to disable) |
| `device_name` | Optional display name for this PC in multi-device usage view (defaults to Windows computer name) |
| `codex_home` | Optional path to local Codex directory (e.g. `"D:\\Codex\\.codex"`; auto-detects `CODEX_HOME` env var, then `%USERPROFILE%\.codex`) |
| `bridge_enabled` | Enable cross-app `--bridge` messaging between Antigravity and Codex Desktop (default `true`) |
| `bridge_max_rounds` | Anti-loop round cap per conversation pair within 30 minutes (default `6`) |

---

## Using via Remote Desktop (RDP)

Closing an RDP window leaves the session *Disconnected*, where Windows silently drops all simulated input, so `/compact` is never typed. See [tools/rdp-keep-console](tools/rdp-keep-console/README.md) for a one-click Scheduled Task that moves the disconnected session to the local console automatically.

---

## Safety & Privacy

- 100% local operation — the **only** optional outbound request is checking GitHub Releases (`api.github.com`) for new versions.
- Does not patch Antigravity binaries, inspect auth tokens, or call undocumented APIs.
- Only reads your local `transcript.jsonl` token counts and interacts with the visible Antigravity desktop window via standard Windows Accessibility (UI Automation).

---

## Disclaimer

This project is an independent open-source utility created by **Illli** ([@Illllllllli](https://github.com/Illllllllli)) and is **not affiliated with, endorsed by, or officially connected to Google or Antigravity**. It automates local UI interactions via standard Windows Accessibility APIs — use at your own discretion.

## License

[MIT](LICENSE) © 2026 Illli
