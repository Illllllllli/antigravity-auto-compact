# iOS Home Screen Widget & Multi-Device Usage Relay

[English](#english) | [简体中文](#简体中文)

---

## English

Monitor your Antigravity Desktop conversations' live token usage right from your iPhone Home Screen — and optionally aggregate **Antigravity + ChatGPT Codex** quota usage across multiple Windows PCs — **100% free**, with no Mac, no Xcode, and no Apple Developer account required.

> **Note on iOS refresh rate**: iOS `WidgetKit` throttles automatic background refreshes to ~15–30 minutes to save battery. Tap the widget anytime to refresh immediately.

### 3-Step Setup

#### Step 1: Deploy the Free Cloudflare Worker Relay (~2 minutes)
1. Install Wrangler (or paste `worker/worker.js` directly in the Cloudflare Dashboard):
   ```bash
   cd ios-widget/worker
   npx wrangler kv namespace create STATUS_KV
   ```
2. Copy the returned `id` into `ios-widget/worker/wrangler.jsonc`.
3. Set your private sync token & deploy:
   ```bash
   npx wrangler secret put SYNC_TOKEN
   npx wrangler deploy
   ```
   You'll get a URL like `https://antigravity-compact-relay.<your-subdomain>.workers.dev`.

#### Step 2: Enable Sync in `AntigravityAutoCompact` (`config.json`)
Open `config.json` from the tray dashboard (**Config**) and fill in `sync_url` and `sync_token`:
```json
{
  "sync_url": "https://antigravity-compact-relay.<your-subdomain>.workers.dev/push",
  "sync_token": "YOUR_SYNC_TOKEN"
}
```
Save `config.json` — the watcher automatically starts pushing a tiny ~1 KB snapshot every 30s (no restart needed).

> **Cloudflare KV Free Tier Protection**: By default, the Worker throttles normal KV writes to at most once every **95 seconds** (so a 30s poll cadence writes every ~120s → ~720 writes/24h), leaving headroom for immediate post-compaction `force` pushes (5s anti-spam floor) while staying safely under Cloudflare KV's 1,000 writes/day free limit and well inside the widget's 5-minute offline threshold. You can override this via the `MIN_WRITE_INTERVAL_SEC` environment variable (`0` to disable on paid plans).

#### Step 3: Add the Widget on iPhone
1. Install the free **Scriptable** app from the iOS App Store.
2. Create a new script, paste [`AntigravityWidget.js`](AntigravityWidget.js), and edit the top two lines (`STATUS_URL` ending with `/status` and `SYNC_TOKEN`).
3. Tap **Run** once to preview, then long-press your iPhone Home Screen → **+** → **Scriptable** (Small / Medium / Large) → select the script!

### Multi-Device Quota Aggregation (`/usage`, v2.6.0+)

The same Cloudflare Worker also exposes `POST /usage` and `GET /usage` to merge Antigravity (`Gemini` / `Claude & GPT`) and local ChatGPT `Codex` usage across multiple Windows PCs without interfering with your iOS widget:

- **Primary PC**: Keep `sync_url` (`.../push`) and `sync_token` set — it powers both the iOS widget and multi-device usage aggregation automatically.
- **Secondary PCs (usage aggregation only, without overwriting the primary PC's iOS widget)**: Leave `sync_url` and `sync_token` empty, and set `usage_sync_url` (`.../usage`), `usage_sync_token` (same token as primary PC), and an optional `device_name`:
  ```json
  {
    "sync_url": "",
    "sync_token": "",
    "usage_sync_url": "https://antigravity-compact-relay.<your-subdomain>.workers.dev/usage",
    "usage_sync_token": "YOUR_SYNC_TOKEN",
    "device_name": "Laptop"
  }
  ```
- **Sync cadence & KV protection**: Normal `/usage` pushes run every **5 minutes** (and immediately after a `/compact` or official quota refresh); the Worker enforces a default **300s** per-device KV throttle (`MIN_USAGE_WRITE_INTERVAL_SEC`) to stay well within Cloudflare's free tier.

---

## 简体中文

通过免费 **Cloudflare Worker + Scriptable** 在 iPhone 主屏幕实时查看 Antigravity 对话上下文，并可共用同一个 Worker 实现多台 Windows 电脑的 **Antigravity + ChatGPT Codex** 额度汇总（无需 Mac、Xcode 或苹果开发者账号）。

### 3 步快速部署
1. **部署 Worker**：进入 `ios-widget/worker`，运行 `npx wrangler kv namespace create STATUS_KV`，将返回的 `id` 填入 `wrangler.jsonc`，执行 `npx wrangler secret put SYNC_TOKEN` 设置你的私密 Token 后 `npx wrangler deploy`。
2. **在主力机填写 `config.json`**：
   - `sync_url` 填 `https://<你的Worker>.workers.dev/push`
   - `sync_token` 填刚才设置的 Token
   - 保存后自动生效（同时驱动 iOS 小组件与多机额度聚合）。
3. **在 iPhone 添加小组件**：App Store 安装免费 **Scriptable** → 新建脚本粘贴 [`AntigravityWidget.js`](AntigravityWidget.js) → 修改顶部 `STATUS_URL`（以 `/status` 结尾）和 `SYNC_TOKEN` → 在主屏幕添加 Scriptable 小组件并选中该脚本即可。

### 多台电脑聚合额度（不覆盖主力机 iOS 小组件）
在副机（如笔记本）的 `config.json` 中，把 `sync_url` 和 `sync_token` 留空，只填写多机用量字段：
```json
{
  "sync_url": "",
  "sync_token": "",
  "usage_sync_url": "https://<你的Worker>.workers.dev/usage",
  "usage_sync_token": "与主力机一致的 Token",
  "device_name": "笔记本"
}
```
保存后，所有同 Token 设备的 **Antigravity** 与 **ChatGPT Codex** 消耗会在托盘面板「用量 → 全部」中自动合并，并按 `[设备名]` 同色展示明细。
