using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace AntigravityAutoCompact
{
    internal sealed class DashboardCallbacks
    {
        public Func<bool> IsPaused;
        public Action TogglePause;
        public Func<int> GetMaxCtxK;
        public Func<int> GetCompactedCount;
        public Func<string> GetLastScan;
        public Func<List<ThreadSnapshot>> GetThreads;
        public Func<bool> IsAutoStart;
        public Action ToggleAutoStart;
        public Action ShowTestPopup;
        public Action OpenConfig;
        public Action OpenLog;
        public Action CheckUpdate;
        public Func<string> GetAvailableUpdateVer;
        public Action ExitApp;
    }

    internal sealed class DashboardForm : Form
    {
        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

        private const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
        private const int DWMWA_BORDER_COLOR = 34;
        private const int DWMWCP_ROUND = 2;

        private readonly DashboardCallbacks _cb;
        private readonly string _lang;
        private readonly string _fontName;
        private readonly float _scale;
        private readonly System.Windows.Forms.Timer _refreshTimer;

        private AppConfig _cfg;
        private List<ThreadSnapshot> _threads = new List<ThreadSnapshot>();
        private int _scrollOffset;
        private int _maxScroll;
        private Point _mousePos = new Point(-999, -999);
        private bool _closing;

        // Interactive hitboxes
        private RectangleF _rcPauseBtn;
        private RectangleF _rcVerBadge;
        private RectangleF _rcModeCard;
        private RectangleF _rcThreshCard;
        private RectangleF _rcAutoStartCard;
        private RectangleF _rcListArea;
        private readonly RectangleF[] _rcFooter = new RectangleF[5];

        private sealed class RowHit
        {
            public ThreadSnapshot Snap;
            public RectangleF RowRect;
            public RectangleF PillRect;
            public RectangleF SwitchRect;
        }
        private readonly List<RowHit> _rowHits = new List<RowHit>();

        private static readonly int[] GlobalPresets = new[] { 150000, 200000, 250000, 300000 };
        private static readonly int[] ThreadPresets = new[] { 150000, 200000, 250000, 300000, 400000 };

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= 0x00000008; // WS_EX_TOPMOST
                cp.ExStyle |= 0x00000080; // WS_EX_TOOLWINDOW
                cp.ClassStyle |= 0x00020000; // CS_DROPSHADOW
                return cp;
            }
        }

        public DashboardForm(DashboardCallbacks cb)
        {
            _cb = cb;
            _cfg = AppConfig.Load();
            _lang = I18n.DetectLang(_cfg.Language);
            _fontName = I18n.Get(_lang)["font"];

            using (Graphics g = CreateGraphics())
                _scale = Math.Max(1.0f, g.DpiX / 96.0f);

            int w = (int)(404 * _scale);
            int h = (int)(516 * _scale);

            SetStyle(
                ControlStyles.AllPaintingInWmPaint |
                ControlStyles.UserPaint |
                ControlStyles.OptimizedDoubleBuffer |
                ControlStyles.ResizeRedraw,
                true);

            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            TopMost = true;
            ShowInTaskbar = false;
            BackColor = Color.FromArgb(22, 23, 35);
            Size = new Size(w, h);

            Rectangle wa = Screen.PrimaryScreen.WorkingArea;
            Location = new Point(wa.Right - w - (int)(14 * _scale), wa.Bottom - h - (int)(12 * _scale));

            ComputeStaticLayout();
            ReloadData();

            Load += (s, e) =>
            {
                ApplyDwmStyling();
                Activate();
            };

            Deactivate += (s, e) => SafeClose();

            KeyPreview = true;
            KeyDown += (s, e) =>
            {
                if (e.KeyCode == Keys.Escape) SafeClose();
            };

            _refreshTimer = new System.Windows.Forms.Timer { Interval = 1000 };
            _refreshTimer.Tick += (s, e) =>
            {
                ReloadData();
                Invalidate();
            };
            _refreshTimer.Start();
        }

        private void SafeClose()
        {
            if (_closing || IsDisposed) return;
            _closing = true;
            _refreshTimer.Stop();
            Close();
        }

        private void ApplyDwmStyling()
        {
            try
            {
                int pref = DWMWCP_ROUND;
                DwmSetWindowAttribute(Handle, DWMWA_WINDOW_CORNER_PREFERENCE, ref pref, sizeof(int));
                int colorRef = (0x5A << 16) | (0x47 << 8) | 0x45; // #45475A subtle Win11 border
                DwmSetWindowAttribute(Handle, DWMWA_BORDER_COLOR, ref colorRef, sizeof(int));
            }
            catch { }
        }

        private string T(string zhCn, string zhTw, string en)
        {
            if (_lang == "zh-CN") return zhCn;
            if (_lang == "zh-TW") return zhTw;
            return en;
        }

        private void ComputeStaticLayout()
        {
            float s = _scale;
            float pad = 16f * s;
            float innerW = Width - 2f * pad;

            _rcPauseBtn = new RectangleF(Width - pad - 80f * s, 16f * s, 80f * s, 28f * s);
            _rcVerBadge = new RectangleF(pad + 132f * s, 18f * s, 74f * s, 21f * s);

            float cardGap = 8f * s;
            float cardW = (innerW - 2f * cardGap) / 3f;
            float cardY = 74f * s;
            float cardH = 48f * s;
            _rcModeCard = new RectangleF(pad, cardY, cardW, cardH);
            _rcThreshCard = new RectangleF(pad + cardW + cardGap, cardY, cardW, cardH);
            _rcAutoStartCard = new RectangleF(pad + (cardW + cardGap) * 2f, cardY, cardW, cardH);

            float listTop = 152f * s;
            float footerH = 46f * s;
            float listBottom = Height - footerH - 8f * s;
            _rcListArea = new RectangleF(pad, listTop, innerW, Math.Max(80f * s, listBottom - listTop));

            float fBtnY = Height - footerH + 7f * s;
            float fBtnH = 30f * s;
            float fGap = 6f * s;
            float fBtnW = (innerW - 4f * fGap) / 5f;
            for (int i = 0; i < 5; i++)
                _rcFooter[i] = new RectangleF(pad + i * (fBtnW + fGap), fBtnY, fBtnW, fBtnH);
        }

        private void ReloadData()
        {
            _cfg = AppConfig.Load();
            var all = _cb.GetThreads();
            var sidebarOnly = new List<ThreadSnapshot>();
            foreach (var item in all)
            {
                if (item.InSidebar) sidebarOnly.Add(item);
            }
            _threads = sidebarOnly.Count > 0 ? sidebarOnly : all;

            float rowH = 48f * _scale;
            float totalH = _threads.Count * rowH;
            _maxScroll = Math.Max(0, (int)Math.Ceiling(totalH - _rcListArea.Height));
            if (_scrollOffset > _maxScroll) _scrollOffset = _maxScroll;
            if (_scrollOffset < 0) _scrollOffset = 0;
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            if (_maxScroll <= 0) return;
            int step = (int)(36 * _scale);
            _scrollOffset -= Math.Sign(e.Delta) * step;
            if (_scrollOffset < 0) _scrollOffset = 0;
            if (_scrollOffset > _maxScroll) _scrollOffset = _maxScroll;
            Invalidate();
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            _mousePos = e.Location;
            bool hand = _rcPauseBtn.Contains(_mousePos) ||
                        _rcVerBadge.Contains(_mousePos) ||
                        _rcModeCard.Contains(_mousePos) ||
                        _rcThreshCard.Contains(_mousePos) ||
                        _rcAutoStartCard.Contains(_mousePos);
            if (!hand)
            {
                for (int i = 0; i < 5; i++)
                    if (_rcFooter[i].Contains(_mousePos)) { hand = true; break; }
            }
            if (!hand && _rcListArea.Contains(_mousePos))
            {
                foreach (var rh in _rowHits)
                {
                    if (rh.PillRect.Contains(_mousePos) || rh.SwitchRect.Contains(_mousePos))
                    {
                        hand = true;
                        break;
                    }
                }
            }
            Cursor = hand ? Cursors.Hand : Cursors.Default;
            Invalidate();
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            _mousePos = new Point(-999, -999);
            Cursor = Cursors.Default;
            Invalidate();
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            PointF pt = e.Location;

            if (e.Button == MouseButtons.Left)
            {
                if (_rcPauseBtn.Contains(pt))
                {
                    _cb.TogglePause();
                    Invalidate();
                    return;
                }
                if (_rcVerBadge.Contains(pt))
                {
                    SafeClose();
                    _cb.CheckUpdate();
                    return;
                }
                if (_rcModeCard.Contains(pt))
                {
                    string next = _cfg.SpeedMode == "visual" ? "fast" : "visual";
                    AppConfig.SetSpeedMode(next);
                    ReloadData();
                    Invalidate();
                    return;
                }
                if (_rcThreshCard.Contains(pt))
                {
                    int idx = Array.IndexOf(GlobalPresets, _cfg.ThresholdTokens);
                    int nextVal = GlobalPresets[(idx + 1) % GlobalPresets.Length];
                    _cfg.ThresholdTokens = nextVal;
                    AppConfig.Save(_cfg);
                    ReloadData();
                    Invalidate();
                    return;
                }
                if (_rcAutoStartCard.Contains(pt))
                {
                    _cb.ToggleAutoStart();
                    Invalidate();
                    return;
                }

                // Footer buttons: Test | Config | Log | Update | Exit
                if (_rcFooter[0].Contains(pt)) { SafeClose(); _cb.ShowTestPopup(); return; }
                if (_rcFooter[1].Contains(pt)) { SafeClose(); _cb.OpenConfig(); return; }
                if (_rcFooter[2].Contains(pt)) { SafeClose(); _cb.OpenLog(); return; }
                if (_rcFooter[3].Contains(pt)) { SafeClose(); _cb.CheckUpdate(); return; }
                if (_rcFooter[4].Contains(pt)) { SafeClose(); _cb.ExitApp(); return; }
            }

            // Per-thread row interactions
            if (_rcListArea.Contains(pt))
            {
                foreach (var rh in _rowHits)
                {
                    if (rh.SwitchRect.Contains(pt) && e.Button == MouseButtons.Left)
                    {
                        int ov;
                        bool hasOv = _cfg.TryGetOverride(rh.Snap.Cid, rh.Snap.Title, out ov);
                        bool isDisabled = hasOv && ov <= 0;
                        AppConfig.SetThreadOverride(rh.Snap.Cid, isDisabled ? (int?)null : 0);
                        ReloadData();
                        Invalidate();
                        return;
                    }
                    if (rh.PillRect.Contains(pt))
                    {
                        if (e.Button == MouseButtons.Right)
                        {
                            AppConfig.SetThreadOverride(rh.Snap.Cid, null);
                        }
                        else if (e.Button == MouseButtons.Left)
                        {
                            int ov;
                            bool hasOv = _cfg.TryGetOverride(rh.Snap.Cid, rh.Snap.Title, out ov);
                            if (!hasOv || ov <= 0)
                            {
                                AppConfig.SetThreadOverride(rh.Snap.Cid, ThreadPresets[0]);
                            }
                            else
                            {
                                int idx = Array.IndexOf(ThreadPresets, ov);
                                if (idx < 0 || idx == ThreadPresets.Length - 1)
                                    AppConfig.SetThreadOverride(rh.Snap.Cid, null); // back to default
                                else
                                    AppConfig.SetThreadOverride(rh.Snap.Cid, ThreadPresets[idx + 1]);
                            }
                        }
                        ReloadData();
                        Invalidate();
                        return;
                    }
                }
            }
        }

        private static GraphicsPath RoundedRect(RectangleF r, float radius)
        {
            var path = new GraphicsPath();
            float d = Math.Min(radius * 2f, Math.Min(r.Width, r.Height));
            if (d <= 0.5f) { path.AddRectangle(r); return path; }
            path.AddArc(r.X, r.Y, d, d, 180, 90);
            path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }

        private void DrawQuickCard(Graphics g, RectangleF rc, string title, string value, Color accent, bool active)
        {
            bool hov = rc.Contains(_mousePos);
            Color bg = hov ? Color.FromArgb(44, 46, 66)
                     : active ? Color.FromArgb(34, 36, 52)
                     : Color.FromArgb(29, 30, 44);
            Color border = hov ? Color.FromArgb(110, accent)
                         : active ? Color.FromArgb(75, accent)
                         : Color.FromArgb(52, 55, 76);

            using (var p = RoundedRect(rc, 8f * _scale))
            using (var b = new SolidBrush(bg))
            using (var pen = new Pen(border, 1f))
            {
                g.FillPath(b, p);
                g.DrawPath(pen, p);
            }

            float px = 10f * _scale;
            using (var fLbl = new Font(_fontName, 7.6f))
            using (var fVal = new Font(_fontName, 8.8f, FontStyle.Bold))
            using (var bLbl = new SolidBrush(Color.FromArgb(147, 153, 178)))
            using (var bVal = new SolidBrush(active ? accent : Color.FromArgb(205, 214, 244)))
            using (var sf = new StringFormat { Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap })
            {
                g.DrawString(title, fLbl, bLbl, new RectangleF(rc.X + px, rc.Y + 7f * _scale, rc.Width - 2f * px, 15f * _scale), sf);
                g.DrawString(value, fVal, bVal, new RectangleF(rc.X + px, rc.Y + 23f * _scale, rc.Width - 2f * px, 18f * _scale), sf);
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

            float s = _scale;
            float pad = 16f * s;
            bool paused = _cb.IsPaused();
            Color statusAccent = paused ? Color.FromArgb(249, 226, 175) : Color.FromArgb(166, 227, 161);
            Color blueAccent = Color.FromArgb(137, 180, 250);
            Color mauveAccent = Color.FromArgb(203, 166, 247);

            // 1. Background gradient
            using (var bg = new LinearGradientBrush(
                new PointF(0, 0), new PointF(0, Height),
                Color.FromArgb(30, 31, 46),
                Color.FromArgb(19, 20, 31)))
            {
                g.FillRectangle(bg, 0, 0, Width, Height);
            }
            using (var topPen = new Pen(Color.FromArgb(24, 255, 255, 255), 1f))
                g.DrawLine(topPen, 0, 0.5f, Width, 0.5f);

            // 2. Header: status dot + title + version/update pill + pause pill
            float dotSz = 9f * s;
            using (var halo = new SolidBrush(Color.FromArgb(55, statusAccent)))
                g.FillEllipse(halo, pad - 3f * s, 21f * s, dotSz + 6f * s, dotSz + 6f * s);
            using (var dot = new SolidBrush(statusAccent))
                g.FillEllipse(dot, pad, 24f * s, dotSz, dotSz);

            using (var fTitle = new Font(_fontName, 10.5f, FontStyle.Bold))
            using (var bTitle = new SolidBrush(Color.FromArgb(236, 239, 244)))
                g.DrawString("Auto-Compact", fTitle, bTitle, pad + 16f * s, 17f * s);

            // Version / Update available badge
            string updVer = _cb.GetAvailableUpdateVer();
            bool hasUpd = !string.IsNullOrEmpty(updVer);
            string verTxt = hasUpd ? ("✨ v" + updVer) : ("v" + AppConfig.AppVersion);
            Color verColor = hasUpd ? Color.FromArgb(166, 227, 161) : Color.FromArgb(147, 153, 178);
            bool hovVer = _rcVerBadge.Contains(_mousePos);
            using (var fVer = new Font(_fontName, 7.6f, FontStyle.Bold))
            {
                float vw = Math.Max(46f * s, g.MeasureString(verTxt, fVer).Width + 14f * s);
                _rcVerBadge = new RectangleF(pad + 130f * s, 18.5f * s, vw, 20f * s);
                using (var vp = RoundedRect(_rcVerBadge, 10f * s))
                using (var vb = new SolidBrush(Color.FromArgb(hasUpd ? (hovVer ? 60 : 40) : (hovVer ? 48 : 28), verColor)))
                using (var vpen = new Pen(Color.FromArgb(hasUpd ? 130 : 65, verColor), 1f))
                using (var vt = new SolidBrush(verColor))
                using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                {
                    g.FillPath(vb, vp);
                    g.DrawPath(vpen, vp);
                    g.DrawString(verTxt, fVer, vt, _rcVerBadge, sf);
                }
            }

            // Subtitle stats
            string subStr = paused
                ? T("已暂停监控 · 已压缩 " + _cb.GetCompactedCount() + " 次",
                    "已暫停監控 · 已壓縮 " + _cb.GetCompactedCount() + " 次",
                    "Paused · Compacted " + _cb.GetCompactedCount())
                : T("监控中 · 峰值 " + _cb.GetMaxCtxK() + "K · 已压缩 " + _cb.GetCompactedCount() + " 次",
                    "監控中 · 峰值 " + _cb.GetMaxCtxK() + "K · 已壓縮 " + _cb.GetCompactedCount() + " 次",
                    "Watching · Peak " + _cb.GetMaxCtxK() + "K · Compacted " + _cb.GetCompactedCount());
            using (var fSub = new Font(_fontName, 8.2f))
            using (var bSub = new SolidBrush(Color.FromArgb(147, 153, 178)))
                g.DrawString(subStr, fSub, bSub, pad, 44f * s);

            // Pause / Resume pill button
            bool hovPause = _rcPauseBtn.Contains(_mousePos);
            Color pBg = paused
                ? (hovPause ? Color.FromArgb(182, 236, 178) : Color.FromArgb(166, 227, 161))
                : (hovPause ? Color.FromArgb(54, 57, 80) : Color.FromArgb(40, 42, 60));
            Color pFg = paused ? Color.FromArgb(17, 17, 27) : Color.FromArgb(205, 214, 244);
            string pTxt = paused ? T("▶ 恢复", "▶ 恢復", "▶ Resume") : T("⏸ 暂停", "⏸ 暫停", "⏸ Pause");
            using (var pp = RoundedRect(_rcPauseBtn, 14f * s))
            using (var pb = new SolidBrush(pBg))
            using (var ppen = new Pen(paused ? Color.Transparent : Color.FromArgb(72, 147, 153, 178), 1f))
            using (var pf = new Font(_fontName, 8.4f, FontStyle.Bold))
            using (var ptb = new SolidBrush(pFg))
            using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
            {
                g.FillPath(pb, pp);
                if (!paused) g.DrawPath(ppen, pp);
                g.DrawString(pTxt, pf, ptb, _rcPauseBtn, sf);
            }

            // 3. Quick control cards
            bool isFast = _cfg.SpeedMode != "visual";
            DrawQuickCard(g, _rcModeCard,
                T("执行模式", "執行模式", "Speed Mode"),
                isFast ? T("⚡ 极速无感", "⚡ 極速無感", "⚡ Fast") : T("👁 可见确认", "👁 可見確認", "👁 Visual"),
                isFast ? blueAccent : mauveAccent, true);

            DrawQuickCard(g, _rcThreshCard,
                T("默认阈值 (点切换)", "預設閾值 (點切換)", "Global Limit"),
                (_cfg.ThresholdTokens / 1000) + "K tokens",
                blueAccent, true);

            bool autoStart = _cb.IsAutoStart();
            DrawQuickCard(g, _rcAutoStartCard,
                T("开机自启", "開機自啟", "Auto-Start"),
                autoStart ? T("● 已开启", "● 已開啟", "● On") : T("○ 未开启", "○ 未開啟", "○ Off"),
                Color.FromArgb(166, 227, 161), autoStart);

            // 4. Section header for Per-Thread controls
            using (var fSec = new Font(_fontName, 8.2f, FontStyle.Bold))
            using (var bSec = new SolidBrush(Color.FromArgb(166, 173, 200)))
                g.DrawString(
                    T("活跃对话独立控制（点数值调阈值 · 开关禁用）", "活躍對話獨立控制（點數值調閾值 · 開關停用）", "Active Threads (Click limit · Toggle switch)"),
                    fSec, bSec, pad, 131f * s);

            // 5. Scrollable thread list
            _rowHits.Clear();
            using (var listBg = RoundedRect(_rcListArea, 10f * s))
            using (var lb = new SolidBrush(Color.FromArgb(24, 25, 38)))
            using (var lpen = new Pen(Color.FromArgb(46, 48, 66), 1f))
            {
                g.FillPath(lb, listBg);
                g.DrawPath(lpen, listBg);
            }

            GraphicsState clipState = g.Save();
            g.SetClip(_rcListArea);

            if (_threads.Count == 0)
            {
                using (var fEmpty = new Font(_fontName, 8.8f))
                using (var bEmpty = new SolidBrush(Color.FromArgb(127, 132, 156)))
                using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                    g.DrawString(T("暂无近期活跃对话", "暫無近期活躍對話", "No active threads yet"), fEmpty, bEmpty, _rcListArea, sf);
            }
            else
            {
                float rowH = 48f * s;
                float rowPad = 6f * s;
                for (int i = 0; i < _threads.Count; i++)
                {
                    float y = _rcListArea.Y + i * rowH - _scrollOffset;
                    if (y + rowH < _rcListArea.Y || y > _rcListArea.Bottom) continue;

                    var snap = _threads[i];
                    var rowRc = new RectangleF(_rcListArea.X + 4f * s, y + 3f * s, _rcListArea.Width - 8f * s, rowH - 6f * s);
                    bool rowHov = rowRc.Contains(_mousePos);

                    int ovVal;
                    bool hasOv = _cfg.TryGetOverride(snap.Cid, snap.Title, out ovVal);
                    bool disabled = hasOv && ovVal <= 0;
                    int effThresh = disabled ? _cfg.ThresholdTokens : (hasOv ? ovVal : _cfg.ThresholdTokens);

                    if (rowHov)
                    {
                        using (var rp = RoundedRect(rowRc, 7f * s))
                        using (var rb = new SolidBrush(Color.FromArgb(35, 37, 54)))
                            g.FillPath(rb, rp);
                    }

                    // Switch on far right (32x17 pill)
                    float swW = 32f * s, swH = 17f * s;
                    var swRc = new RectangleF(rowRc.Right - swW - 8f * s, rowRc.Y + (rowRc.Height - swH) / 2f, swW, swH);

                    // Threshold pill to left of switch
                    float pillW = 52f * s, pillH = 22f * s;
                    var pillRc = new RectangleF(swRc.X - pillW - 8f * s, rowRc.Y + (rowRc.Height - pillH) / 2f, pillW, pillH);

                    // Token count to left of pill
                    float ctxW = 42f * s;
                    var ctxRc = new RectangleF(pillRc.X - ctxW - 4f * s, rowRc.Y + 6f * s, ctxW, 20f * s);

                    // Title + ID on left
                    float leftX = rowRc.X + rowPad + 2f * s;
                    float titleW = Math.Max(40f * s, ctxRc.X - leftX - 4f * s);
                    string titleDisp = snap.Title;

                    using (var fT = new Font(_fontName, 8.8f, FontStyle.Bold))
                    using (var bT = new SolidBrush(disabled ? Color.FromArgb(115, 120, 142) : Color.FromArgb(224, 230, 248)))
                    using (var sf = new StringFormat { Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap })
                        g.DrawString(titleDisp, fT, bT, new RectangleF(leftX, rowRc.Y + 5f * s, titleW, 18f * s), sf);

                    // Mini progress bar + short ID underneath
                    float barX = leftX;
                    float barY = rowRc.Y + 28f * s;
                    float barW = Math.Max(30f * s, titleW - 4f * s);
                    float barH = Math.Max(3.5f, 3.8f * s);
                    double ratio = Math.Min(1.0, (double)snap.CtxTokens / Math.Max(10000, effThresh));
                    Color barCol = disabled ? Color.FromArgb(88, 91, 112)
                                 : ratio >= 0.95 ? Color.FromArgb(243, 139, 168) // Coral red
                                 : ratio >= 0.75 ? Color.FromArgb(249, 226, 175) // Amber
                                 : Color.FromArgb(166, 227, 161); // Green

                    using (var tp = RoundedRect(new RectangleF(barX, barY, barW, barH), barH / 2f))
                    using (var tb = new SolidBrush(Color.FromArgb(44, 46, 66)))
                        g.FillPath(tb, tp);
                    float fw = (float)(barW * ratio);
                    if (fw > 1.5f)
                    {
                        using (var fp = RoundedRect(new RectangleF(barX, barY, fw, barH), barH / 2f))
                        using (var fb = new SolidBrush(barCol))
                            g.FillPath(fb, fp);
                    }

                    // Token count text
                    using (var fCtx = new Font(_fontName, 8.4f, FontStyle.Bold))
                    using (var bCtx = new SolidBrush(barCol))
                    using (var sf = new StringFormat { Alignment = StringAlignment.Far, LineAlignment = StringAlignment.Center })
                        g.DrawString((snap.CtxTokens / 1000) + "K", fCtx, bCtx, ctxRc, sf);

                    // Threshold pill
                    bool hovPill = pillRc.Contains(_mousePos);
                    string pillTxt = disabled ? T("禁用", "停用", "Off")
                                   : hasOv ? (ovVal / 1000) + "K"
                                   : T("默认", "預設", "Def");
                    Color pillCol = disabled ? Color.FromArgb(127, 132, 156)
                                  : hasOv ? mauveAccent
                                  : blueAccent;
                    using (var pp = RoundedRect(pillRc, 6f * s))
                    using (var pb = new SolidBrush(Color.FromArgb(hovPill ? 55 : 28, pillCol)))
                    using (var ppen = new Pen(Color.FromArgb(hovPill ? 160 : 85, pillCol), 1f))
                    using (var pf = new Font(_fontName, 7.8f, hasOv ? FontStyle.Bold : FontStyle.Regular))
                    using (var pt = new SolidBrush(pillCol))
                    using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                    {
                        g.FillPath(pb, pp);
                        g.DrawPath(ppen, pp);
                        g.DrawString(pillTxt, pf, pt, pillRc, sf);
                    }

                    // Toggle switch
                    bool hovSw = swRc.Contains(_mousePos);
                    Color swBg = disabled
                        ? (hovSw ? Color.FromArgb(78, 81, 102) : Color.FromArgb(60, 62, 82))
                        : (hovSw ? Color.FromArgb(182, 236, 178) : Color.FromArgb(166, 227, 161));
                    using (var sp = RoundedRect(swRc, swH / 2f))
                    using (var sb = new SolidBrush(swBg))
                        g.FillPath(sb, sp);

                    float knob = swH - 4f * s;
                    float kx = disabled ? (swRc.X + 2f * s) : (swRc.Right - knob - 2f * s);
                    float ky = swRc.Y + 2f * s;
                    using (var kb = new SolidBrush(disabled ? Color.FromArgb(186, 194, 222) : Color.FromArgb(17, 17, 27)))
                        g.FillEllipse(kb, kx, ky, knob, knob);

                    _rowHits.Add(new RowHit { Snap = snap, RowRect = rowRc, PillRect = pillRc, SwitchRect = swRc });
                }

                // Subtle scrollbar thumb if scrollable
                if (_maxScroll > 0)
                {
                    float trackH = _rcListArea.Height - 12f * s;
                    float thumbH = Math.Max(24f * s, trackH * (_rcListArea.Height / (_rcListArea.Height + _maxScroll)));
                    float thumbY = _rcListArea.Y + 6f * s + (trackH - thumbH) * ((float)_scrollOffset / _maxScroll);
                    var thumbRc = new RectangleF(_rcListArea.Right - 4.5f * s, thumbY, 3f * s, thumbH);
                    using (var tp = RoundedRect(thumbRc, 1.5f * s))
                    using (var tb = new SolidBrush(Color.FromArgb(90, 147, 153, 178)))
                        g.FillPath(tb, tp);
                }
            }

            g.Restore(clipState);

            // 6. Footer action bar
            string[] fLabels = new[]
            {
                T("测试弹窗", "測試彈窗", "Test"),
                T("配置", "設定", "Config"),
                T("日志", "日誌", "Log"),
                hasUpd ? T("✨ 更新", "✨ 更新", "✨ Update") : T("检查更新", "檢查更新", "Update"),
                T("退出", "結束", "Exit")
            };
            for (int i = 0; i < 5; i++)
            {
                bool hov = _rcFooter[i].Contains(_mousePos);
                bool isExit = (i == 4);
                bool isUpdHit = (i == 3 && hasUpd);
                Color fg = isExit ? (hov ? Color.FromArgb(243, 139, 168) : Color.FromArgb(205, 150, 165))
                         : isUpdHit ? Color.FromArgb(166, 227, 161)
                         : (hov ? Color.FromArgb(236, 239, 244) : Color.FromArgb(166, 173, 200));
                Color bg = hov
                    ? (isExit ? Color.FromArgb(45, 243, 139, 168) : Color.FromArgb(44, 46, 66))
                    : (isUpdHit ? Color.FromArgb(32, 166, 227, 161) : Color.FromArgb(30, 31, 46));
                using (var fp = RoundedRect(_rcFooter[i], 7f * s))
                using (var fb = new SolidBrush(bg))
                using (var fpen = new Pen(Color.FromArgb(hov ? 80 : 40, fg), 1f))
                using (var ff = new Font(_fontName, 8.0f, (isUpdHit || hov) ? FontStyle.Bold : FontStyle.Regular))
                using (var ft = new SolidBrush(fg))
                using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                {
                    g.FillPath(fb, fp);
                    g.DrawPath(fpen, fp);
                    g.DrawString(fLabels[i], ff, ft, _rcFooter[i], sf);
                }
            }
        }
    }
}
