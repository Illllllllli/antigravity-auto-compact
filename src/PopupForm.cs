using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace AntigravityAutoCompact
{
    internal sealed class CompactExecResult
    {
        public bool Ok;
        public string Detail;
        public string Tag;
    }

    internal sealed class PopupForm : Form
    {
        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

        private const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
        private const int DWMWA_BORDER_COLOR = 34;
        private const int DWMWCP_ROUND = 2;

        private readonly Dictionary<string, string> _tr;
        private readonly string _title;
        private readonly int _ctxK;
        private readonly string _cmdText;
        private readonly int _countdownSec;
        private readonly bool _restoreView;
        private readonly Func<CompactExecResult> _execFn;

        private readonly System.Windows.Forms.Timer _animTimer;
        private readonly Stopwatch _animSw = new Stopwatch();
        private readonly Stopwatch _phaseSw = new Stopwatch();
        private readonly Stopwatch _fadeSw = new Stopwatch();

        private readonly float _scale;
        private int _targetY;
        private readonly int _slideOffset;
        private readonly string _fontName;

        private readonly RectangleF _btnCancelRect;
        private readonly RectangleF _btnNowRect;
        private readonly RectangleF _barRect;

        private bool _hoverCancel;
        private bool _hoverNow;
        private bool _pressCancel;
        private bool _pressNow;

        private string _phase = "countdown"; // countdown | running | done | closing
        private int _closeMs = 2400;
        private bool _closingStarted;

        public bool Cancelled { get; private set; }
        public CompactExecResult ExecResult { get; private set; }

        protected override bool ShowWithoutActivation
        {
            get { return true; }
        }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= 0x00000008; // WS_EX_TOPMOST
                cp.ExStyle |= 0x00000080; // WS_EX_TOOLWINDOW (hide from Alt+Tab)
                cp.ClassStyle |= 0x00020000; // CS_DROPSHADOW (Win10 fallback)
                return cp;
            }
        }

        public PopupForm(
            string title,
            int ctxTokens,
            int countdownSec,
            string cmdText,
            bool restoreView,
            Dictionary<string, string> tr,
            Func<CompactExecResult> execFn)
        {
            _tr = tr;
            _title = title;
            _ctxK = ctxTokens / 1000;
            _cmdText = cmdText;
            _countdownSec = Math.Max(1, countdownSec);
            _restoreView = restoreView;
            _execFn = execFn;
            _fontName = _tr["font"];

            using (Graphics g = CreateGraphics())
                _scale = Math.Max(1.0f, g.DpiX / 96.0f);

            int w = (int)(424 * _scale);
            int h = (int)(154 * _scale);
            float padX = 18f * _scale;
            float barH = Math.Max(5f, 5.5f * _scale);
            float btnH = 32f * _scale;
            float btnY = h - padX - btnH + 2f * _scale;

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
            BackColor = Color.FromArgb(24, 25, 38);
            Size = new Size(w, h);
            Opacity = 0.0;

            Rectangle wa = Screen.PrimaryScreen.WorkingArea;
            _slideOffset = (int)(16 * _scale);
            _targetY = wa.Bottom - h - (int)(20 * _scale);
            Location = new Point(wa.Right - w - (int)(20 * _scale), _targetY + _slideOffset);

            _barRect = new RectangleF(padX, 79f * _scale, w - 2f * padX, barH);

            // Measure buttons for crisp pill sizing
            float cancelW, nowW;
            using (var g = CreateGraphics())
            using (var fBtn = new Font(_fontName, 8.8f, FontStyle.Regular))
            using (var fBtnBold = new Font(_fontName, 8.8f, FontStyle.Bold))
            {
                cancelW = Math.Max(92f * _scale, g.MeasureString(_tr["btn_cancel"], fBtn).Width + 26f * _scale);
                nowW = Math.Max(88f * _scale, g.MeasureString(_tr["btn_now"], fBtnBold).Width + 28f * _scale);
            }
            _btnCancelRect = new RectangleF(padX, btnY, cancelW, btnH);
            _btnNowRect = new RectangleF(w - padX - nowW, btnY, nowW, btnH);

            Load += (s, e) =>
            {
                ApplyDwmStyling(GetAccentPrimary());
                _animSw.Restart();
                _phaseSw.Restart();
                _animTimer.Start();
            };

            KeyPreview = true;
            KeyDown += (s, e) =>
            {
                if (e.KeyCode == Keys.Escape) OnCancel();
            };

            // 60 FPS smooth animation loop
            _animTimer = new System.Windows.Forms.Timer { Interval = 16 };
            _animTimer.Tick += OnTick;
        }

        private void ApplyDwmStyling(Color borderAccent)
        {
            try
            {
                int pref = DWMWCP_ROUND;
                DwmSetWindowAttribute(Handle, DWMWA_WINDOW_CORNER_PREFERENCE, ref pref, sizeof(int));
                // Subtle muted version of accent for native Win11 1px border (COLORREF = 0x00BBGGRR)
                int r = (borderAccent.R * 45 + 36 * 55) / 100;
                int g = (borderAccent.G * 45 + 38 * 55) / 100;
                int b = (borderAccent.B * 45 + 54 * 55) / 100;
                int colorRef = (b << 16) | (g << 8) | r;
                DwmSetWindowAttribute(Handle, DWMWA_BORDER_COLOR, ref colorRef, sizeof(int));
            }
            catch { }
        }

        private Color GetAccentPrimary()
        {
            if (_phase == "running") return Color.FromArgb(203, 166, 247); // Mauve
            if (_phase == "done")
                return (ExecResult != null && ExecResult.Ok)
                    ? Color.FromArgb(166, 227, 161) // Emerald
                    : Color.FromArgb(249, 226, 175); // Amber
            return Color.FromArgb(137, 180, 250); // Sapphire Blue
        }

        private Color GetAccentSecondary()
        {
            if (_phase == "running") return Color.FromArgb(137, 180, 250);
            if (_phase == "done")
                return (ExecResult != null && ExecResult.Ok)
                    ? Color.FromArgb(148, 226, 213) // Teal
                    : Color.FromArgb(250, 179, 135); // Peach
            return Color.FromArgb(116, 199, 236); // Sky
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (_phase == "countdown")
            {
                bool hc = _btnCancelRect.Contains(e.Location);
                bool hn = _btnNowRect.Contains(e.Location);
                if (hc != _hoverCancel || hn != _hoverNow)
                {
                    _hoverCancel = hc;
                    _hoverNow = hn;
                    Cursor = (hc || hn) ? Cursors.Hand : Cursors.Default;
                    Invalidate();
                }
            }
            else if (_phase == "done")
            {
                Cursor = Cursors.Hand;
            }
            else
            {
                Cursor = Cursors.Default;
            }
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (_hoverCancel || _hoverNow || _pressCancel || _pressNow)
            {
                _hoverCancel = _hoverNow = _pressCancel = _pressNow = false;
                Cursor = Cursors.Default;
                Invalidate();
            }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            if (_phase == "countdown")
            {
                _pressCancel = _btnCancelRect.Contains(e.Location);
                _pressNow = _btnNowRect.Contains(e.Location);
                Invalidate();
            }
            else if (_phase == "done")
            {
                BeginFadeClose();
            }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (e.Button != MouseButtons.Left) return;
            if (_phase == "countdown")
            {
                bool fireCancel = _pressCancel && _btnCancelRect.Contains(e.Location);
                bool fireNow = _pressNow && _btnNowRect.Contains(e.Location);
                _pressCancel = _pressNow = false;
                Invalidate();
                if (fireCancel) OnCancel();
                else if (fireNow) StartExecution();
            }
        }

        private void OnCancel()
        {
            if (_phase == "countdown")
            {
                Cancelled = true;
                BeginFadeClose();
            }
            else if (_phase == "done")
            {
                BeginFadeClose();
            }
        }

        private void BeginFadeClose()
        {
            if (_closingStarted) return;
            _closingStarted = true;
            _phase = "closing";
            _fadeSw.Restart();
        }

        private void StartExecution()
        {
            if (_phase != "countdown") return;
            _phase = "running";
            _hoverCancel = _hoverNow = _pressCancel = _pressNow = false;
            Cursor = Cursors.Default;
            _phaseSw.Restart();

            if (_execFn != null)
            {
                // Move off-screen and drop TopMost while executing UI automation so this popup
                // never intercepts clicks or steals focus on 1024x768 / compact screens.
                // (Do NOT call Hide(), which would prematurely exit ShowDialog().)
                TopMost = false;
                Location = new Point(-32000, -32000);
            }
            else
            {
                ApplyDwmStyling(GetAccentPrimary());
                Invalidate();
            }

            ThreadPool.QueueUserWorkItem(_ =>
            {
                CompactExecResult res;
                if (_execFn == null)
                {
                    Thread.Sleep(1100);
                    res = new CompactExecResult { Ok = true, Detail = _tr["detail_sent"], Tag = "TEST" };
                }
                else
                {
                    res = _execFn();
                }

                try
                {
                    if (!IsDisposed)
                        BeginInvoke((Action)(() => FinishAndClose(res)));
                }
                catch { }
            });
        }

        private void FinishAndClose(CompactExecResult res)
        {
            if (_closingStarted) return;
            _phase = "done";
            ExecResult = res;
            _closeMs = res.Ok ? 2400 : 3200;
            _phaseSw.Restart();
            if (_execFn != null)
            {
                Rectangle wa = Screen.PrimaryScreen.WorkingArea;
                _targetY = wa.Bottom - Height - (int)(20 * _scale);
                TopMost = true;
                Location = new Point(wa.Right - Width - (int)(20 * _scale), _targetY);
                Opacity = 0.97;
            }
            ApplyDwmStyling(GetAccentPrimary());
            Invalidate();
        }

        private void OnTick(object sender, EventArgs e)
        {
            // Keep popup off-screen while real UI automation is running
            if (_phase == "running" && _execFn != null)
                return;

            // Entrance slide-up + fade-in (180ms cubic ease-out)
            if (!_closingStarted && _animSw.ElapsedMilliseconds <= 210)
            {
                double t = Math.Min(1.0, _animSw.ElapsedMilliseconds / 180.0);
                double ease = 1.0 - Math.Pow(1.0 - t, 3.0);
                Opacity = 0.97 * ease;
                int y = _targetY + (int)Math.Round(_slideOffset * (1.0 - ease));
                if (Location.Y != y) Location = new Point(Location.X, y);
            }
            else if (!_closingStarted && Opacity < 0.97)
            {
                Opacity = 0.97;
                if (Location.Y != _targetY) Location = new Point(Location.X, _targetY);
            }

            if (_phase == "closing")
            {
                double t = Math.Min(1.0, _fadeSw.ElapsedMilliseconds / 150.0);
                Opacity = Math.Max(0.0, 0.97 * (1.0 - t));
                if (t >= 1.0)
                {
                    _animTimer.Stop();
                    Close();
                }
                return;
            }

            if (_phase == "countdown")
            {
                if (_phaseSw.ElapsedMilliseconds >= _countdownSec * 1000)
                {
                    StartExecution();
                    return;
                }
            }
            else if (_phase == "done")
            {
                if (_phaseSw.ElapsedMilliseconds >= _closeMs)
                {
                    BeginFadeClose();
                    return;
                }
            }

            Invalidate();
        }

        private static GraphicsPath CreateRoundedRect(RectangleF r, float radius)
        {
            var path = new GraphicsPath();
            float d = Math.Min(radius * 2f, Math.Min(r.Width, r.Height));
            if (d <= 0.5f)
            {
                path.AddRectangle(r);
                return path;
            }
            path.AddArc(r.X, r.Y, d, d, 180, 90);
            path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

            Color accent1 = GetAccentPrimary();
            Color accent2 = GetAccentSecondary();
            float padX = 18f * _scale;
            double elapsedSec = _animSw.Elapsed.TotalSeconds;

            // 1. Deep layered card background gradient
            var fullRect = new RectangleF(0, 0, Width, Height);
            using (var bgBrush = new LinearGradientBrush(
                new PointF(0, 0), new PointF(0, Height),
                Color.FromArgb(30, 31, 46),
                Color.FromArgb(20, 21, 33)))
            {
                g.FillRectangle(bgBrush, fullRect);
            }

            // 2. Soft ambient corner glow tinted to current phase accent
            using (var glowPath = new GraphicsPath())
            {
                float glowR = 140f * _scale;
                glowPath.AddEllipse(-glowR * 0.35f, -glowR * 0.45f, glowR, glowR);
                using (var pgb = new PathGradientBrush(glowPath))
                {
                    pgb.CenterColor = Color.FromArgb(28, accent1);
                    pgb.SurroundColors = new[] { Color.FromArgb(0, accent1) };
                    g.FillPath(pgb, glowPath);
                }
            }

            // 3. Subtle top specular hairline + inner frame
            using (var topPen = new Pen(Color.FromArgb(22, 255, 255, 255), 1f))
                g.DrawLine(topPen, 0, 0.5f, Width, 0.5f);
            using (var borderPen = new Pen(Color.FromArgb(38, accent1), 1f))
                g.DrawRectangle(borderPen, 0.5f, 0.5f, Width - 1f, Height - 1f);

            // 4. Header row: pulsing status dot + title + right pill badge
            float dotSize = 9f * _scale;
            float dotX = padX;
            float dotY = 23f * _scale;
            double pulse = 0.5 + 0.5 * Math.Sin(elapsedSec * (_phase == "running" ? 6.5 : 3.2));
            float haloPad = (float)((2.5 + 2.2 * pulse) * _scale);
            using (var haloBrush = new SolidBrush(Color.FromArgb((int)(40 + 45 * pulse), accent1)))
                g.FillEllipse(haloBrush, dotX - haloPad, dotY - haloPad, dotSize + haloPad * 2f, dotSize + haloPad * 2f);
            using (var dotBrush = new SolidBrush(accent1))
                g.FillEllipse(dotBrush, dotX, dotY, dotSize, dotSize);

            // Pill badge text
            string badgeText;
            if (_phase == "countdown") badgeText = _ctxK + "K";
            else if (_phase == "running") badgeText = "···";
            else badgeText = (ExecResult != null && ExecResult.Ok) ? "✓" : "!";

            float badgeW, badgeH = 22f * _scale;
            using (var fBadge = new Font(_fontName, 8.2f, FontStyle.Bold))
            {
                badgeW = Math.Max(34f * _scale, g.MeasureString(badgeText, fBadge).Width + 16f * _scale);
                var badgeRect = new RectangleF(Width - padX - badgeW, 16.5f * _scale, badgeW, badgeH);
                using (var bp = CreateRoundedRect(badgeRect, badgeH / 2f))
                using (var bb = new SolidBrush(Color.FromArgb(36, accent1)))
                using (var bpen = new Pen(Color.FromArgb(90, accent1), 1f))
                using (var tb = new SolidBrush(accent1))
                using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                {
                    g.FillPath(bb, bp);
                    g.DrawPath(bpen, bp);
                    g.DrawString(badgeText, fBadge, tb, badgeRect, sf);
                }
            }

            // Title text
            string titleText;
            if (_phase == "countdown")
                titleText = string.Format(_tr["popup_title"], _title, _ctxK);
            else if (_phase == "running")
                titleText = string.Format(_tr["status_running"], _title);
            else
                titleText = string.Format((ExecResult != null && ExecResult.Ok) ? _tr["status_ok"] : _tr["status_skip"], _title);

            float titleX = dotX + dotSize + 10f * _scale;
            float titleW = (Width - padX - badgeW - 10f * _scale) - titleX;
            var titleRect = new RectangleF(titleX, 15.5f * _scale, Math.Max(40f, titleW), 24f * _scale);
            using (var fTitle = new Font(_fontName, 10f, FontStyle.Bold))
            using (var tb = new SolidBrush(_phase == "countdown" ? Color.FromArgb(236, 239, 244) : accent1))
            using (var sf = new StringFormat { Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap, LineAlignment = StringAlignment.Center })
            {
                g.DrawString(titleText, fTitle, tb, titleRect, sf);
            }

            // 5. Subtitle row
            string subText;
            if (_phase == "countdown")
            {
                int leftMs = Math.Max(0, _countdownSec * 1000 - (int)_phaseSw.ElapsedMilliseconds);
                int leftSec = Math.Max(1, (leftMs + 999) / 1000);
                string subFmt = _restoreView ? _tr["popup_sub_restore"] : _tr["popup_sub_plain"];
                subText = string.Format(subFmt, leftSec, _cmdText);
            }
            else if (_phase == "running")
            {
                subText = string.Format(_tr["status_running_sub"], _cmdText);
            }
            else
            {
                int leftMs = Math.Max(0, _closeMs - (int)_phaseSw.ElapsedMilliseconds);
                int leftSec = Math.Max(1, (leftMs + 999) / 1000);
                string fmt = (ExecResult != null && ExecResult.Ok) ? _tr["status_ok_sub"] : _tr["status_skip_sub"];
                string det = ExecResult != null ? ExecResult.Detail : "";
                subText = string.Format(fmt, det, leftSec);
            }

            var subRect = new RectangleF(padX, 46f * _scale, Width - 2f * padX, 22f * _scale);
            using (var fSub = new Font(_fontName, 8.7f, FontStyle.Regular))
            using (var sb = new SolidBrush(Color.FromArgb(166, 173, 200)))
            using (var sf = new StringFormat { Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap, LineAlignment = StringAlignment.Center })
            {
                g.DrawString(subText, fSub, sb, subRect, sf);
            }

            // 6. Silky 60 FPS capsule progress bar
            float barR = _barRect.Height / 2f;
            using (var trackPath = CreateRoundedRect(_barRect, barR))
            using (var trackBrush = new SolidBrush(Color.FromArgb(40, 42, 60)))
            {
                g.FillPath(trackBrush, trackPath);
            }

            if (_phase == "countdown" || _phase == "done")
            {
                double total = (_phase == "countdown") ? (_countdownSec * 1000.0) : (double)_closeMs;
                double ratio = Math.Max(0.0, Math.Min(1.0, 1.0 - (_phaseSw.Elapsed.TotalMilliseconds / total)));
                float fillW = (float)(_barRect.Width * ratio);
                if (fillW > 1.5f)
                {
                    var fillRect = new RectangleF(_barRect.X, _barRect.Y, fillW, _barRect.Height);
                    using (var fillPath = CreateRoundedRect(fillRect, barR))
                    using (var grad = new LinearGradientBrush(
                        new PointF(_barRect.X, _barRect.Y),
                        new PointF(_barRect.Right, _barRect.Y),
                        accent2, accent1))
                    {
                        g.FillPath(grad, fillPath);
                    }
                    // Subtle glowing tip at the leading edge
                    float tipR = _barRect.Height * 0.9f;
                    float tipX = _barRect.X + fillW - tipR * 0.5f;
                    float tipY = _barRect.Y + (_barRect.Height - tipR) * 0.5f;
                    using (var tipBrush = new SolidBrush(Color.FromArgb(130, 255, 255, 255)))
                        g.FillEllipse(tipBrush, tipX, tipY, tipR, tipR);
                }
            }
            else if (_phase == "running")
            {
                // Smooth sine-eased comet gliding back and forth
                double cyc = (1.0 - Math.Cos(_phaseSw.Elapsed.TotalSeconds * 3.4)) * 0.5;
                float segW = _barRect.Width * 0.34f;
                float segX = _barRect.X + (float)((_barRect.Width - segW) * cyc);
                var segRect = new RectangleF(segX, _barRect.Y, segW, _barRect.Height);
                using (var segPath = CreateRoundedRect(segRect, barR))
                using (var grad = new LinearGradientBrush(
                    new PointF(segRect.X, segRect.Y),
                    new PointF(segRect.Right, segRect.Y),
                    Color.FromArgb(100, accent2), accent1))
                {
                    var blend = new ColorBlend(3);
                    blend.Colors = new[] { Color.FromArgb(60, accent2), accent1, Color.FromArgb(60, accent2) };
                    blend.Positions = new[] { 0f, 0.5f, 1f };
                    grad.InterpolationColors = blend;
                    g.FillPath(grad, segPath);
                }
            }

            // 7. Custom rounded pill buttons (only in countdown phase)
            if (_phase == "countdown")
            {
                float btnR = 7f * _scale;
                // Secondary button: Cancel & Pause
                Color cBg = _pressCancel ? Color.FromArgb(64, 67, 92)
                          : _hoverCancel ? Color.FromArgb(52, 54, 76)
                          : Color.FromArgb(39, 41, 58);
                using (var p = CreateRoundedRect(_btnCancelRect, btnR))
                using (var b = new SolidBrush(cBg))
                using (var pen = new Pen(Color.FromArgb(_hoverCancel ? 115 : 70, 147, 153, 178), 1f))
                using (var f = new Font(_fontName, 8.8f, FontStyle.Regular))
                using (var tb = new SolidBrush(Color.FromArgb(205, 214, 244)))
                using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                {
                    g.FillPath(b, p);
                    g.DrawPath(pen, p);
                    g.DrawString(_tr["btn_cancel"], f, tb, _btnCancelRect, sf);
                }

                // Primary button: Run Now
                Color n1 = _pressNow ? Color.FromArgb(116, 162, 236)
                         : _hoverNow ? Color.FromArgb(166, 200, 255)
                         : Color.FromArgb(137, 180, 250);
                Color n2 = _pressNow ? Color.FromArgb(98, 178, 218)
                         : _hoverNow ? Color.FromArgb(138, 216, 248)
                         : Color.FromArgb(116, 199, 236);
                using (var p = CreateRoundedRect(_btnNowRect, btnR))
                using (var b = new LinearGradientBrush(
                    new PointF(_btnNowRect.X, _btnNowRect.Y),
                    new PointF(_btnNowRect.Right, _btnNowRect.Bottom),
                    n1, n2))
                using (var f = new Font(_fontName, 8.8f, FontStyle.Bold))
                using (var tb = new SolidBrush(Color.FromArgb(17, 17, 27)))
                using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                {
                    g.FillPath(b, p);
                    g.DrawString(_tr["btn_now"], f, tb, _btnNowRect, sf);
                }
            }
        }
    }
}
