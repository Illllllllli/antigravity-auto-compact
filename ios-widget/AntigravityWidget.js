// ============================================================
// Antigravity Auto-Compact — iOS Scriptable Home Screen Widget
// Supports Small, Medium, and Large iOS Widgets
// ============================================================

// 1. Replace with your Cloudflare Worker URL & SYNC_TOKEN:
const STATUS_URL = "https://antigravity-compact-relay.YOUR-SUBDOMAIN.workers.dev/status";
const SYNC_TOKEN = "REPLACE_WITH_YOUR_SYNC_TOKEN";

// Optional: set "zh" or "en"
const LANG = "zh";

// Catppuccin Mocha palette
const C = {
  bgTop:    new Color("#1E1F2E"),
  bgBot:    new Color("#141521"),
  cardBg:   new Color("#242638"),
  track:    new Color("#31334A"),
  text:     new Color("#ECEFF4"),
  sub:      new Color("#9399B2"),
  blue:     new Color("#89B4FA"),
  green:    new Color("#A6E3A1"),
  amber:    new Color("#F9E2AF"),
  coral:    new Color("#F38BA8"),
  mauve:    new Color("#CBA6F7"),
  muted:    new Color("#6C7086"),
};

function relativeTime(isoStr) {
  if (!isoStr) return LANG === "zh" ? "无数据" : "No data";
  const sec = Math.max(0, Math.floor((Date.now() - Date.parse(isoStr)) / 1000));
  if (sec < 60) return LANG === "zh" ? "刚刚" : "just now";
  const min = Math.floor(sec / 60);
  if (min < 60) return LANG === "zh" ? `${min}分钟前` : `${min}m ago`;
  const hr = Math.floor(min / 60);
  return LANG === "zh" ? `${hr}小时前` : `${hr}h ago`;
}

function drawPillBar(ratio, fillColor, width, height) {
  const dc = new DrawContext();
  dc.size = new Size(width, height);
  dc.opaque = false;
  dc.respectScreenScale = true;

  const r = height / 2;
  const trackPath = new Path();
  trackPath.addRoundedRect(new Rect(0, 0, width, height), r, r);
  dc.addPath(trackPath);
  dc.setFillColor(C.track);
  dc.fillPath();

  const fw = Math.max(0, Math.min(width, width * ratio));
  if (fw > 1.5) {
    const fillPath = new Path();
    fillPath.addRoundedRect(new Rect(0, 0, Math.max(height, fw), height), r, r);
    dc.addPath(fillPath);
    dc.setFillColor(fillColor);
    dc.fillPath();
  }
  return dc.getImage();
}

function colorFor(ctxK, threshK, disabled) {
  if (disabled) return C.muted;
  const ratio = ctxK / Math.max(10, threshK);
  if (ratio >= 0.95) return C.coral;
  if (ratio >= 0.75) return C.amber;
  return C.green;
}

async function fetchStatus() {
  const req = new Request(STATUS_URL);
  req.timeoutInterval = 8;
  req.headers = { Authorization: `Bearer ${SYNC_TOKEN}` };
  return await req.loadJSON();
}

async function createWidget() {
  const fam = config.widgetFamily || "medium";
  const w = new ListWidget();
  const grad = new LinearGradient();
  grad.colors = [C.bgTop, C.bgBot];
  grad.locations = [0, 1];
  w.backgroundGradient = grad;
  w.setPadding(14, 15, 13, 15);
  // Suggest refresh every 15 minutes (iOS minimum)
  w.refreshAfterDate = new Date(Date.now() + 15 * 60 * 1000);

  let data = null;
  let errText = null;
  try {
    data = await fetchStatus();
  } catch (e) {
    errText = String(e.message || e);
  }

  // Header
  const hdr = w.addStack();
  hdr.centerAlignContent();

  const ageSec = data && data.updated_at ? (Date.now() - Date.parse(data.updated_at)) / 1000 : 99999;
  const offline = !data || ageSec > 300;
  const dotCol = errText ? C.coral : offline ? C.muted : data.paused ? C.amber : C.green;

  const dot = hdr.addText("● ");
  dot.font = Font.boldSystemFont(10);
  dot.textColor = dotCol;

  const title = hdr.addText(fam === "small" ? "Auto-Compact" : "Antigravity Tokens");
  title.font = Font.boldSystemFont(fam === "small" ? 12 : 13.5);
  title.textColor = C.text;
  title.lineLimit = 1;

  hdr.addSpacer();

  if (data && !errText) {
    const peak = hdr.addText(`${data.max_ctx_k || 0}K`);
    peak.font = Font.boldMonospacedSystemFont(11.5);
    peak.textColor = colorFor(data.max_ctx_k || 0, data.default_threshold_k || 200, false);
  }

  // Sub-header status line
  w.addSpacer(2);
  const sub = w.addStack();
  sub.centerAlignContent();
  let subStr;
  if (errText) {
    subStr = LANG === "zh" ? "连接失败 · 请检查 Token/URL" : "Connection error";
  } else if (offline) {
    subStr = LANG === "zh"
      ? `PC 离线 · ${relativeTime(data.updated_at)}`
      : `PC offline · ${relativeTime(data.updated_at)}`;
  } else {
    const st = data.paused
      ? (LANG === "zh" ? "已暂停" : "Paused")
      : (LANG === "zh" ? "监控中" : "Live");
    const cmp = LANG === "zh" ? `已压 ${data.compacted_count || 0} 次` : `${data.compacted_count || 0} compacted`;
    subStr = `${st} · ${cmp} · ${relativeTime(data.updated_at)}`;
  }
  const subTxt = sub.addText(subStr);
  subTxt.font = Font.systemFont(10);
  subTxt.textColor = C.sub;
  subTxt.lineLimit = 1;

  w.addSpacer(fam === "small" ? 8 : 10);

  const threads = (data && Array.isArray(data.threads)) ? data.threads : [];
  if (threads.length === 0) {
    const empty = w.addText(LANG === "zh" ? "暂无活跃对话" : "No active conversations");
    empty.font = Font.systemFont(12);
    empty.textColor = C.sub;
    w.addSpacer();
    return w;
  }

  const maxRows = fam === "small" ? 3 : fam === "medium" ? 4 : 9;
  const barWidth = fam === "small" ? 125 : 295;
  const barHeight = fam === "small" ? 4 : 5;

  const shown = threads.slice(0, maxRows);
  for (let i = 0; i < shown.length; i++) {
    const t = shown[i];
    const col = colorFor(t.ctx_k, t.threshold_k || 200, t.disabled);
    const ratio = Math.min(1, t.ctx_k / Math.max(10, t.threshold_k || 200));

    const row = w.addStack();
    row.centerAlignContent();

    // Project tag on medium/large
    if (fam !== "small" && t.project) {
      const pTag = row.addText(`[${t.project}] `);
      pTag.font = Font.mediumSystemFont(10.5);
      pTag.textColor = C.blue;
      pTag.lineLimit = 1;
    }

    const name = row.addText(t.title || t.cid);
    name.font = Font.semiboldSystemFont(fam === "small" ? 11 : 11.5);
    name.textColor = t.disabled ? C.muted : C.text;
    name.lineLimit = 1;

    row.addSpacer();

    const valStr = fam === "small"
      ? `${t.ctx_k}K`
      : (t.disabled ? `${t.ctx_k}K (Off)` : `${t.ctx_k}K / ${t.threshold_k}K`);
    const val = row.addText(valStr);
    val.font = Font.boldMonospacedSystemFont(fam === "small" ? 10.5 : 11);
    val.textColor = col;

    w.addSpacer(3);
    const barImg = w.addImage(drawPillBar(ratio, col, barWidth, barHeight));
    barImg.imageSize = new Size(barWidth, barHeight);

    if (i < shown.length - 1) w.addSpacer(fam === "small" ? 6 : 7);
  }

  w.addSpacer();
  return w;
}

const widget = await createWidget();
if (config.runsInWidget) {
  Script.setWidget(widget);
} else {
  await widget.presentMedium();
}
Script.complete();
