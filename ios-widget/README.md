# iOS Home Screen Widget (Scriptable + Cloudflare Worker)

Monitor your Antigravity Desktop conversations' live token usage right from your iPhone Home Screen — **100% free**, no Mac, no Xcode, and no Apple Developer account required.

> **Note on iOS refresh rate**: iOS `WidgetKit` throttles automatic background refreshes to ~15–30 minutes to save battery. Tap the widget anytime to refresh immediately.

---

## 3-Step Setup

### Step 1: Deploy the Free Cloudflare Worker Relay (~2 minutes)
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

### Step 2: Enable Sync in `AntigravityAutoCompact` (`config.json`)
Open `config.json` from the tray dashboard (**Config**) and fill in `sync_url` and `sync_token`:
```json
{
  "sync_url": "https://antigravity-compact-relay.<your-subdomain>.workers.dev/push",
  "sync_token": "YOUR_SYNC_TOKEN"
}
```
Save `config.json` — the watcher automatically starts pushing a tiny ~1 KB snapshot every 30s (no restart needed).

> **Cloudflare KV Free Tier Protection**: By default, the Worker throttles normal KV writes to at most once every **95 seconds** (so a 30s poll cadence writes every ~120s → ~720 writes/24h), leaving headroom for immediate post-compaction `force` pushes (5s anti-spam floor) while staying safely under Cloudflare KV's 1,000 writes/day free limit and well inside the widget's 5-minute offline threshold. You can override this via the `MIN_WRITE_INTERVAL_SEC` environment variable (`0` to disable on paid plans).

### Step 3: Add the Widget on iPhone
1. Install the free **Scriptable** app from the iOS App Store.
2. Create a new script, paste [`AntigravityWidget.js`](AntigravityWidget.js), and edit the top two lines (`STATUS_URL` ending with `/status` and `SYNC_TOKEN`).
3. Tap **Run** once to preview, then long-press your iPhone Home Screen → **+** → **Scriptable** (Small / Medium / Large) → select the script!

---

## Multi-Device Quota Aggregation (`/usage`, v2.6.0+)

The same Cloudflare Worker also exposes `POST /usage` and `GET /usage` to aggregate Antigravity (`Gemini` / `Claude / GPT`) and local ChatGPT `Codex` usage across multiple Windows PCs without interfering with the iOS widget:

- **Primary PC**: keep `sync_url` (`.../push`) and `sync_token` set — it handles both the iOS widget and multi-device usage sync automatically.
- **Secondary PC (usage aggregation only, without overwriting the primary PC's iOS widget)**: leave `sync_url` and `sync_token` empty, and set `usage_sync_url` (`.../usage`), `usage_sync_token` (same token as primary PC), and an optional `device_name`:
  ```json
  {
    "sync_url": "",
    "sync_token": "",
    "usage_sync_url": "https://antigravity-compact-relay.<your-subdomain>.workers.dev/usage",
    "usage_sync_token": "YOUR_SYNC_TOKEN",
    "device_name": "Laptop"
  }
  ```
- **Per-device KV throttle**: `POST /usage` defaults to at most 1 write every **300 seconds** per device (`MIN_USAGE_WRITE_INTERVAL_SEC`), keeping KV writes well within the free tier.
