using System;
using System.Collections.Generic;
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
        public Action RequestRefresh;
        public Func<bool> IsAutoStart;
        public Action ToggleAutoStart;
        public Action ShowTestPopup;
        public Action OpenConfig;
        public Action OpenLog;
        public Action CheckUpdate;
        public Func<bool> IsCheckingUpdate;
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
        private int _scrollOffset;
        private int _maxScroll;
        private Point _mousePos = new Point(-999, -999);
        private bool _closing;
        public bool SuppressDeactivate;

        // Interactive hitboxes
        private RectangleF _rcPauseBtn;
        private RectangleF _rcVerBadge;
        private RectangleF _rcThreshCard;
        private RectangleF _rcAutoStartCard;
        private RectangleF _rcListArea;
        private readonly RectangleF[] _rcFooter = new RectangleF[5];

        private sealed class ListEntry
        {
            public bool IsHeader;
            public string GroupName;
            public int GroupCount;
            public ThreadSnapshot Snap;
            public float Y;
            public float Height;
        }
        private readonly List<ListEntry> _entries = new List<ListEntry>();

        private sealed class RowHit
        {
            public ThreadSnapshot Snap;
            public RectangleF RowRect;
            public RectangleF PillRect;
            public RectangleF SwitchRect;
        }
        private readonly List<RowHit> _rowHits = new List<RowHit>();

        // Inline overlay dropdown picker state
        private sealed class PickerOption
        {
            public string Label;
            public int? Value; // null = default (per-thread only)
            public bool Selected;
        }
        private bool _pickerOpen;
        private bool _pickerIsGlobal;
        private string _pickerTargetCid;
        private RectangleF _pickerRect;
        private readonly List<PickerOption> _pickerOptions = new List<PickerOption>();
        private readonly List<RectangleF> _pickerItemRects = new List<RectangleF>();

        private static readonly int[] ThresholdChoices = new[] { 100000, 150000, 200000, 250000, 300000, 350000, 400000, 500000 };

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

            int w = (int)(412 * _scale);
            int h = (int)(540 * _scale);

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
                if (_cb.RequestRefresh != null) _cb.RequestRefresh();
            };

            Deactivate += (s, e) => { if (!SuppressDeactivate) SafeClose(); };

            KeyPreview = true;
            KeyDown += (s, e) =>
            {
                if (e.KeyCode == Keys.Escape)
                {
                    if (_pickerOpen) { _pickerOpen = false; Invalidate(); }
                    else SafeClose();
                }
            };

            _refreshTimer = new System.Windows.Forms.Timer { Interval = 1500 };
            _refreshTimer.Tick += (s, e) =>
            {
                if (!_pickerOpen)
                {
                    if (_cb.RequestRefresh != null) _cb.RequestRefresh();
                    ReloadData();
                    Invalidate();
                }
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
                int colorRef = (0x5A << 16) | (0x47 << 8) | 0x45; // #45475A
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

            // Clean 2-card quick control row (Global Threshold + Auto-Start)
            float cardGap = 10f * s;
            float cardW = (innerW - cardGap) / 2f;
            float cardY = 74f * s;
            float cardH = 48f * s;
            _rcThreshCard = new RectangleF(pad, cardY, cardW, cardH);
            _rcAutoStartCard = new RectangleF(pad + cardW + cardGap, cardY, cardW, cardH);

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
                if (item.InSidebar) sidebarOnly.Add(item);
            var source = sidebarOnly.Count > 0 ? sidebarOnly : all;

            // Group by Project name
            string standaloneName = T("其他对话", "其他對話", "Other Conversations");
            var groups = new Dictionary<string, List<ThreadSnapshot>>(StringComparer.OrdinalIgnoreCase);
            foreach (var snap in source)
            {
                string key = string.IsNullOrEmpty(snap.Project) ? standaloneName : snap.Project;
                List<ThreadSnapshot> list;
                if (!groups.TryGetValue(key, out list))
                {
                    list = new List<ThreadSnapshot>();
                    groups[key] = list;
                }
                list.Add(snap);
            }

            // Sort projects: named projects first (by highest peak ctx desc), standalone last
            var groupKeys = new List<string>(groups.Keys);
            groupKeys.Sort((a, b) =>
            {
                bool aOther = string.Equals(a, standaloneName, StringComparison.OrdinalIgnoreCase);
                bool bOther = string.Equals(b, standaloneName, StringComparison.OrdinalIgnoreCase);
                if (aOther != bOther) return aOther ? 1 : -1;
                int aMax = 0, bMax = 0;
                foreach (var x in groups[a]) if (x.CtxTokens > aMax) aMax = x.CtxTokens;
                foreach (var x in groups[b]) if (x.CtxTokens > bMax) bMax = x.CtxTokens;
                return bMax.CompareTo(aMax);
            });

            _entries.Clear();
            float s = _scale;
            float hdrH = 26f * s;
            float rowH = 46f * s;
            float curY = 4f * s;

            foreach (string gk in groupKeys)
            {
                var list = groups[gk];
                list.Sort((a, b) => b.CtxTokens.CompareTo(a.CtxTokens));
                _entries.Add(new ListEntry
                {
                    IsHeader = true,
                    GroupName = gk,
                    GroupCount = list.Count,
                    Y = curY,
                    Height = hdrH
                });
                curY += hdrH;

                foreach (var snap in list)
                {
                    _entries.Add(new ListEntry
                    {
                        IsHeader = false,
                        GroupName = gk,
                        Snap = snap,
                        Y = curY,
                        Height = rowH
                    });
                    curY += rowH;
                }
                curY += 4f * s;
            }

            _maxScroll = Math.Max(0, (int)Math.Ceiling(curY - _rcListArea.Height));
            if (_scrollOffset > _maxScroll) _scrollOffset = _maxScroll;
            if (_scrollOffset < 0) _scrollOffset = 0;
        }

        private void OpenGlobalPicker()
        {
            _pickerIsGlobal = true;
            _pickerTargetCid = null;
            _pickerOptions.Clear();
            foreach (int v in ThresholdChoices)
            {
                _pickerOptions.Add(new PickerOption
                {
                    Label = (v / 1000) + "K tokens",
                    Value = v,
                    Selected = (_cfg.ThresholdTokens == v)
                });
            }
            LayoutPicker(_rcThreshCard, 136f * _scale);
            _pickerOpen = true;
            Invalidate();
        }

        private void OpenThreadPicker(ThreadSnapshot snap, RectangleF anchor)
        {
            _pickerIsGlobal = false;
            _pickerTargetCid = snap.Cid;
            _pickerOptions.Clear();

            int ov;
            bool hasOv = _cfg.TryGetOverride(snap.Cid, snap.Title, out ov);
            _pickerOptions.Add(new PickerOption
            {
                Label = T("默认 (" + (_cfg.ThresholdTokens / 1000) + "K)", "預設 (" + (_cfg.ThresholdTokens / 1000) + "K)", "Default (" + (_cfg.ThresholdTokens / 1000) + "K)"),
                Value = null,
                Selected = !hasOv
            });
            foreach (int v in ThresholdChoices)
            {
                _pickerOptions.Add(new PickerOption
                {
                    Label = (v / 1000) + "K",
                    Value = v,
                    Selected = (hasOv && ov == v)
                });
            }
            LayoutPicker(anchor, 118f * _scale);
            _pickerOpen = true;
            Invalidate();
        }

        private void LayoutPicker(RectangleF anchor, float width)
        {
            float s = _scale;
            float itemH = 26f * s;
            float padV = 6f * s;
            float totalH = _pickerOptions.Count * itemH + padV * 2f;

            float x = Math.Max(10f * s, Math.Min(Width - width - 10f * s, anchor.Right - width));
            float y = anchor.Bottom + 4f * s;
            if (y + totalH > Height - 10f * s)
                y = Math.Max(10f * s, anchor.Y - totalH - 4f * s);

            _pickerRect = new RectangleF(x, y, width, totalH);
            _pickerItemRects.Clear();
            for (int i = 0; i < _pickerOptions.Count; i++)
                _pickerItemRects.Add(new RectangleF(x + 4f * s, y + padV + i * itemH, width - 8f * s, itemH));
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            if (_pickerOpen) return;
            if (_maxScroll <= 0) return;
            int step = (int)(38 * _scale);
            _scrollOffset -= Math.Sign(e.Delta) * step;
            if (_scrollOffset < 0) _scrollOffset = 0;
            if (_scrollOffset > _maxScroll) _scrollOffset = _maxScroll;
            Invalidate();
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            _mousePos = e.Location;
            bool hand = false;

            if (_pickerOpen)
            {
                for (int i = 0; i < _pickerItemRects.Count; i++)
                    if (_pickerItemRects[i].Contains(_mousePos)) { hand = true; break; }
            }
            else
            {
                hand = _rcPauseBtn.Contains(_mousePos) ||
                       _rcVerBadge.Contains(_mousePos) ||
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

            // Handle overlay dropdown picker first
            if (_pickerOpen)
            {
                if (_pickerRect.Contains(pt) && e.Button == MouseButtons.Left)
                {
                    for (int i = 0; i < _pickerItemRects.Count; i++)
                    {
                        if (_pickerItemRects[i].Contains(pt))
                        {
                            var opt = _pickerOptions[i];
                            if (_pickerIsGlobal && opt.Value.HasValue)
                            {
                                _cfg.ThresholdTokens = opt.Value.Value;
                                AppConfig.Save(_cfg);
                            }
                            else if (!_pickerIsGlobal && !string.IsNullOrEmpty(_pickerTargetCid))
                            {
                                AppConfig.SetThreadOverride(_pickerTargetCid, opt.Value);
                            }
                            _pickerOpen = false;
                            ReloadData();
                            Invalidate();
                            return;
                        }
                    }
                }
                _pickerOpen = false;
                Invalidate();
                return;
            }

            if (e.Button != MouseButtons.Left) return;

            if (_rcPauseBtn.Contains(pt)) { _cb.TogglePause(); Invalidate(); return; }
            if (_rcVerBadge.Contains(pt)) { _cb.CheckUpdate(); Invalidate(); return; }
            if (_rcThreshCard.Contains(pt)) { OpenGlobalPicker(); return; }
            if (_rcAutoStartCard.Contains(pt)) { _cb.ToggleAutoStart(); Invalidate(); return; }

            if (_rcFooter[0].Contains(pt))
            {
                SuppressDeactivate = true;
                try { _cb.ShowTestPopup(); }
                finally { SuppressDeactivate = false; if (!IsDisposed) Activate(); }
                return;
            }
            if (_rcFooter[1].Contains(pt)) { _cb.OpenConfig(); return; }
            if (_rcFooter[2].Contains(pt)) { _cb.OpenLog(); return; }
            if (_rcFooter[3].Contains(pt)) { _cb.CheckUpdate(); Invalidate(); return; }
            if (_rcFooter[4].Contains(pt)) { SafeClose(); _cb.ExitApp(); return; }

            if (_rcListArea.Contains(pt))
            {
                foreach (var rh in _rowHits)
                {
                    if (rh.SwitchRect.Contains(pt))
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
                        OpenThreadPicker(rh.Snap, rh.PillRect);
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

        private void DrawQuickCard(Graphics g, RectangleF rc, string title, string value, Color accent, bool active, bool showChevron)
        {
            bool hov = !_pickerOpen && rc.Contains(_mousePos);
            Color bg = hov ? Color.FromArgb(44, 46, 66)
                     : active ? Color.FromArgb(34, 36, 52)
                     : Color.FromArgb(29, 30, 44);
            Color border = hov ? Color.FromArgb(120, accent)
                         : active ? Color.FromArgb(75, accent)
                         : Color.FromArgb(52, 55, 76);

            using (var p = RoundedRect(rc, 8f * _scale))
            using (var b = new SolidBrush(bg))
            using (var pen = new Pen(border, 1f))
            {
                g.FillPath(b, p);
                g.DrawPath(pen, p);
            }

            float px = 12f * _scale;
            using (var fLbl = new Font(_fontName, 7.8f))
            using (var fVal = new Font(_fontName, 9.2f, FontStyle.Bold))
            using (var bLbl = new SolidBrush(Color.FromArgb(147, 153, 178)))
            using (var bVal = new SolidBrush(active ? accent : Color.FromArgb(205, 214, 244)))
            using (var sf = new StringFormat { Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap })
            {
                g.DrawString(title, fLbl, bLbl, new RectangleF(rc.X + px, rc.Y + 6f * _scale, rc.Width - 2f * px, 15f * _scale), sf);
                string disp = showChevron ? (value + "  ▾") : value;
                g.DrawString(disp, fVal, bVal, new RectangleF(rc.X + px, rc.Y + 23f * _scale, rc.Width - 2f * px, 19f * _scale), sf);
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

            // 2. Header
            float dotSz = 9f * s;
            using (var halo = new SolidBrush(Color.FromArgb(55, statusAccent)))
                g.FillEllipse(halo, pad - 3f * s, 21f * s, dotSz + 6f * s, dotSz + 6f * s);
            using (var dot = new SolidBrush(statusAccent))
                g.FillEllipse(dot, pad, 24f * s, dotSz, dotSz);

            using (var fTitle = new Font(_fontName, 10.5f, FontStyle.Bold))
            using (var bTitle = new SolidBrush(Color.FromArgb(236, 239, 244)))
                g.DrawString("Auto-Compact", fTitle, bTitle, pad + 16f * s, 17f * s);

            string updVer = _cb.GetAvailableUpdateVer();
            bool hasUpd = !string.IsNullOrEmpty(updVer);
            string verTxt = hasUpd ? ("✨ v" + updVer) : ("v" + AppConfig.AppVersion);
            Color verColor = hasUpd ? Color.FromArgb(166, 227, 161) : Color.FromArgb(147, 153, 178);
            bool hovVer = !_pickerOpen && _rcVerBadge.Contains(_mousePos);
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

            bool hovPause = !_pickerOpen && _rcPauseBtn.Contains(_mousePos);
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

            // 3. Two-card quick control row
            DrawQuickCard(g, _rcThreshCard,
                T("全局默认阈值", "全域預設閾值", "Default Threshold"),
                (_cfg.ThresholdTokens / 1000) + "K tokens",
                blueAccent, true, true);

            bool autoStart = _cb.IsAutoStart();
            DrawQuickCard(g, _rcAutoStartCard,
                T("开机自启", "開機自啟", "Start with Windows"),
                autoStart ? T("● 已开启", "● 已開啟", "● Enabled") : T("○ 未开启", "○ 未開啟", "○ Off"),
                Color.FromArgb(166, 227, 161), autoStart, false);

            // 4. Section header
            using (var fSec = new Font(_fontName, 8.2f, FontStyle.Bold))
            using (var bSec = new SolidBrush(Color.FromArgb(166, 173, 200)))
                g.DrawString(
                    T("活跃对话（按项目分组 · 下拉选阈值 · 开关禁用）", "活躍對話（按專案分組 · 下拉選閾值 · 開關停用）", "Active Threads (By Project · Pick Limit · Toggle)"),
                    fSec, bSec, pad, 131f * s);

            // 5. Scrollable grouped thread list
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

            if (_entries.Count == 0)
            {
                using (var fEmpty = new Font(_fontName, 8.8f))
                using (var bEmpty = new SolidBrush(Color.FromArgb(127, 132, 156)))
                using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                    g.DrawString(T("暂无近期活跃对话", "暫無近期活躍對話", "No active threads yet"), fEmpty, bEmpty, _rcListArea, sf);
            }
            else
            {
                for (int i = 0; i < _entries.Count; i++)
                {
                    var ent = _entries[i];
                    float y = _rcListArea.Y + ent.Y - _scrollOffset;
                    if (y + ent.Height < _rcListArea.Y || y > _rcListArea.Bottom) continue;

                    if (ent.IsHeader)
                    {
                        float hx = _rcListArea.X + 10f * s;
                        using (var fGrp = new Font(_fontName, 7.9f, FontStyle.Bold))
                        using (var bGrp = new SolidBrush(Color.FromArgb(137, 180, 250)))
                        using (var bCnt = new SolidBrush(Color.FromArgb(115, 120, 145)))
                        using (var sf = new StringFormat { LineAlignment = StringAlignment.Center, FormatFlags = StringFormatFlags.NoWrap })
                        {
                            string gLabel = ent.GroupName;
                            SizeF sz = g.MeasureString(gLabel, fGrp);
                            g.DrawString(gLabel, fGrp, bGrp, new RectangleF(hx, y, Math.Min(sz.Width + 6f, _rcListArea.Width - 60f * s), ent.Height), sf);
                            g.DrawString("· " + ent.GroupCount, fGrp, bCnt, new RectangleF(hx + Math.Min(sz.Width + 4f, _rcListArea.Width - 56f * s), y, 40f * s, ent.Height), sf);
                            using (var sep = new Pen(Color.FromArgb(32, 137, 180, 250), 1f))
                                g.DrawLine(sep, hx + Math.Min(sz.Width + 34f * s, _rcListArea.Width - 20f * s), y + ent.Height / 2f, _rcListArea.Right - 10f * s, y + ent.Height / 2f);
                        }
                        continue;
                    }

                    var snap = ent.Snap;
                    var rowRc = new RectangleF(_rcListArea.X + 5f * s, y + 2f * s, _rcListArea.Width - 10f * s, ent.Height - 4f * s);
                    bool rowHov = !_pickerOpen && rowRc.Contains(_mousePos);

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

                    float swW = 32f * s, swH = 17f * s;
                    var swRc = new RectangleF(rowRc.Right - swW - 8f * s, rowRc.Y + (rowRc.Height - swH) / 2f, swW, swH);

                    float pillW = 60f * s, pillH = 22f * s;
                    var pillRc = new RectangleF(swRc.X - pillW - 8f * s, rowRc.Y + (rowRc.Height - pillH) / 2f, pillW, pillH);

                    float ctxW = 42f * s;
                    var ctxRc = new RectangleF(pillRc.X - ctxW - 4f * s, rowRc.Y + 5f * s, ctxW, 20f * s);

                    float leftX = rowRc.X + 8f * s;
                    float titleW = Math.Max(40f * s, ctxRc.X - leftX - 4f * s);

                    using (var fT = new Font(_fontName, 8.7f, FontStyle.Bold))
                    using (var bT = new SolidBrush(disabled ? Color.FromArgb(115, 120, 142) : Color.FromArgb(224, 230, 248)))
                    using (var sf = new StringFormat { Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap })
                        g.DrawString(snap.Title, fT, bT, new RectangleF(leftX, rowRc.Y + 4f * s, titleW, 18f * s), sf);

                    float barX = leftX;
                    float barY = rowRc.Y + 27f * s;
                    float barW = Math.Max(30f * s, titleW - 4f * s);
                    float barH = Math.Max(3.5f, 3.8f * s);
                    double ratio = Math.Min(1.0, (double)snap.CtxTokens / Math.Max(10000, effThresh));
                    Color barCol = disabled ? Color.FromArgb(88, 91, 112)
                                 : ratio >= 0.95 ? Color.FromArgb(243, 139, 168)
                                 : ratio >= 0.75 ? Color.FromArgb(249, 226, 175)
                                 : Color.FromArgb(166, 227, 161);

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

                    using (var fCtx = new Font(_fontName, 8.3f, FontStyle.Bold))
                    using (var bCtx = new SolidBrush(barCol))
                    using (var sf = new StringFormat { Alignment = StringAlignment.Far, LineAlignment = StringAlignment.Center })
                        g.DrawString((snap.CtxTokens / 1000) + "K", fCtx, bCtx, ctxRc, sf);

                    bool hovPill = !_pickerOpen && pillRc.Contains(_mousePos);
                    string pillTxt = disabled ? T("禁用", "停用", "Off")
                                   : hasOv ? (ovVal / 1000) + "K ▾"
                                   : T("默认 ▾", "預設 ▾", "Def ▾");
                    Color pillCol = disabled ? Color.FromArgb(127, 132, 156)
                                  : hasOv ? mauveAccent
                                  : blueAccent;
                    using (var pp = RoundedRect(pillRc, 6f * s))
                    using (var pb = new SolidBrush(Color.FromArgb(hovPill ? 55 : 28, pillCol)))
                    using (var ppen = new Pen(Color.FromArgb(hovPill ? 160 : 85, pillCol), 1f))
                    using (var pf = new Font(_fontName, 7.7f, hasOv ? FontStyle.Bold : FontStyle.Regular))
                    using (var pt = new SolidBrush(pillCol))
                    using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                    {
                        g.FillPath(pb, pp);
                        g.DrawPath(ppen, pp);
                        g.DrawString(pillTxt, pf, pt, pillRc, sf);
                    }

                    bool hovSw = !_pickerOpen && swRc.Contains(_mousePos);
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
            bool checkingUpd = _cb.IsCheckingUpdate != null && _cb.IsCheckingUpdate();
            string[] fLabels = new[]
            {
                T("测试弹窗", "測試彈窗", "Test"),
                T("配置", "設定", "Config"),
                T("日志", "日誌", "Log"),
                checkingUpd ? T("检查中...", "檢查中...", "Checking...")
                    : (hasUpd ? T("✨ 更新", "✨ 更新", "✨ Update") : T("检查更新", "檢查更新", "Update")),
                T("退出", "結束", "Exit")
            };
            for (int i = 0; i < 5; i++)
            {
                bool hov = !_pickerOpen && _rcFooter[i].Contains(_mousePos);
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

            // 7. Inline overlay dropdown picker (painted on top, never deactivates form)
            if (_pickerOpen)
            {
                // Soft shadow behind dropdown
                var shRc = new RectangleF(_pickerRect.X + 2f * s, _pickerRect.Y + 4f * s, _pickerRect.Width, _pickerRect.Height);
                using (var sp = RoundedRect(shRc, 9f * s))
                using (var sb = new SolidBrush(Color.FromArgb(115, 0, 0, 0)))
                    g.FillPath(sb, sp);

                using (var pp = RoundedRect(_pickerRect, 9f * s))
                using (var pb = new SolidBrush(Color.FromArgb(36, 38, 56)))
                using (var ppen = new Pen(Color.FromArgb(95, 137, 180, 250), 1f))
                {
                    g.FillPath(pb, pp);
                    g.DrawPath(ppen, pp);
                }

                using (var fOpt = new Font(_fontName, 8.4f, FontStyle.Regular))
                using (var fOptBold = new Font(_fontName, 8.4f, FontStyle.Bold))
                using (var sf = new StringFormat { LineAlignment = StringAlignment.Center, FormatFlags = StringFormatFlags.NoWrap })
                {
                    for (int i = 0; i < _pickerOptions.Count; i++)
                    {
                        var opt = _pickerOptions[i];
                        var irc = _pickerItemRects[i];
                        bool hov = irc.Contains(_mousePos);
                        if (hov || opt.Selected)
                        {
                            using (var ip = RoundedRect(irc, 6f * s))
                            using (var ib = new SolidBrush(hov ? Color.FromArgb(56, 60, 86) : Color.FromArgb(44, 48, 70)))
                                g.FillPath(ib, ip);
                        }
                        Color fg = opt.Selected ? blueAccent : Color.FromArgb(220, 226, 244);
                        using (var tb = new SolidBrush(fg))
                        {
                            string txt = (opt.Selected ? "✓  " : "    ") + opt.Label;
                            g.DrawString(txt, opt.Selected ? fOptBold : fOpt, tb, new RectangleF(irc.X + 6f * s, irc.Y, irc.Width - 10f * s, irc.Height), sf);
                        }
                    }
                }
            }
        }
    }
}
