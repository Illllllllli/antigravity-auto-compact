using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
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
        private readonly Dictionary<string, string> _tr;
        private readonly string _title;
        private readonly string _cmdText;
        private readonly int _countdownSec;
        private readonly bool _restoreView;
        private readonly Func<CompactExecResult> _execFn;

        private readonly Label _lblTitle;
        private readonly Label _lblSub;
        private readonly Panel _barBg;
        private readonly Panel _barFill;
        private readonly Panel _btnRow;
        private readonly Button _btnCancel;
        private readonly Button _btnNow;
        private readonly System.Windows.Forms.Timer _tickTimer;

        private Color _borderColor = Color.FromArgb(137, 180, 250);
        private string _phase = "countdown"; // countdown | running | done | cancelled
        private Stopwatch _phaseSw = new Stopwatch();
        private int _closeMs = 2500;
        private int _pulsePos = 0;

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
            _cmdText = cmdText;
            _countdownSec = Math.Max(1, countdownSec);
            _restoreView = restoreView;
            _execFn = execFn;

            float scale = 1.0f;
            using (Graphics g = CreateGraphics())
                scale = Math.Max(1.0f, g.DpiX / 96.0f);

            int w = (int)(430 * scale);
            int h = (int)(152 * scale);
            int padX = (int)(16 * scale);
            int barH = Math.Max(4, (int)(4 * scale));

            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            TopMost = true;
            ShowInTaskbar = false;
            BackColor = Color.FromArgb(30, 30, 46);
            Size = new Size(w, h);
            DoubleBuffered = true;

            Rectangle wa = Screen.PrimaryScreen.WorkingArea;
            Location = new Point(wa.Right - w - (int)(20 * scale), wa.Bottom - h - (int)(20 * scale));

            string fontName = _tr["font"];

            _lblTitle = new Label
            {
                Text = string.Format(_tr["popup_title"], title, ctxTokens / 1000),
                ForeColor = Color.FromArgb(205, 214, 244),
                BackColor = Color.Transparent,
                Font = new Font(fontName, 10f, FontStyle.Bold),
                AutoEllipsis = true,
                Location = new Point(padX, (int)(14 * scale)),
                Size = new Size(w - 2 * padX, (int)(24 * scale))
            };

            string subFmt = _restoreView ? _tr["popup_sub_restore"] : _tr["popup_sub_plain"];
            _lblSub = new Label
            {
                Text = string.Format(subFmt, _countdownSec, _cmdText),
                ForeColor = Color.FromArgb(186, 194, 222),
                BackColor = Color.Transparent,
                Font = new Font(fontName, 8.8f),
                AutoEllipsis = true,
                Location = new Point(padX, (int)(42 * scale)),
                Size = new Size(w - 2 * padX, (int)(22 * scale))
            };

            _barBg = new Panel
            {
                BackColor = Color.FromArgb(49, 50, 68),
                Location = new Point(padX, (int)(74 * scale)),
                Size = new Size(w - 2 * padX, barH)
            };

            _barFill = new Panel
            {
                BackColor = _borderColor,
                Location = new Point(0, 0),
                Size = new Size(w - 2 * padX, barH)
            };
            _barBg.Controls.Add(_barFill);

            _btnRow = new Panel
            {
                BackColor = Color.Transparent,
                Location = new Point(padX, (int)(92 * scale)),
                Size = new Size(w - 2 * padX, (int)(38 * scale))
            };

            _btnCancel = new Button
            {
                Text = _tr["btn_cancel"],
                FlatStyle = FlatStyle.Flat,
                BackColor = Color.FromArgb(69, 71, 90),
                ForeColor = Color.FromArgb(205, 214, 244),
                Font = new Font(fontName, 9f),
                Cursor = Cursors.Hand,
                AutoSize = true,
                Padding = new Padding((int)(8 * scale), (int)(2 * scale), (int)(8 * scale), (int)(2 * scale)),
                Location = new Point(0, 0)
            };
            _btnCancel.FlatAppearance.BorderSize = 0;
            _btnCancel.FlatAppearance.MouseOverBackColor = Color.FromArgb(88, 91, 112);
            _btnCancel.Click += (s, e) => OnCancel();

            _btnNow = new Button
            {
                Text = _tr["btn_now"],
                FlatStyle = FlatStyle.Flat,
                BackColor = Color.FromArgb(137, 180, 250),
                ForeColor = Color.FromArgb(17, 17, 27),
                Font = new Font(fontName, 9f, FontStyle.Bold),
                Cursor = Cursors.Hand,
                AutoSize = true,
                Padding = new Padding((int)(10 * scale), (int)(2 * scale), (int)(10 * scale), (int)(2 * scale))
            };
            _btnNow.FlatAppearance.BorderSize = 0;
            _btnNow.FlatAppearance.MouseOverBackColor = Color.FromArgb(180, 190, 254);
            _btnNow.Click += (s, e) => StartExecution();

            _btnRow.Controls.Add(_btnCancel);
            _btnRow.Controls.Add(_btnNow);

            Controls.Add(_lblTitle);
            Controls.Add(_lblSub);
            Controls.Add(_barBg);
            Controls.Add(_btnRow);

            // Position right button after layout
            Load += (s, e) =>
            {
                _btnNow.Location = new Point(_btnRow.Width - _btnNow.Width, 0);
                _phaseSw.Restart();
                _tickTimer.Start();
            };

            Click += (s, e) => { if (_phase == "done") Close(); };
            _lblTitle.Click += (s, e) => { if (_phase == "done") Close(); };
            _lblSub.Click += (s, e) => { if (_phase == "done") Close(); };

            KeyPreview = true;
            KeyDown += (s, e) =>
            {
                if (e.KeyCode == Keys.Escape) OnCancel();
            };

            _tickTimer = new System.Windows.Forms.Timer { Interval = 40 };
            _tickTimer.Tick += OnTick;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            using (var pen = new Pen(_borderColor, 2))
                e.Graphics.DrawRectangle(pen, 1, 1, Width - 2, Height - 2);
        }

        private void OnCancel()
        {
            if (_phase == "countdown")
            {
                _phase = "cancelled";
                Cancelled = true;
                _tickTimer.Stop();
                Close();
            }
            else if (_phase == "done")
            {
                _tickTimer.Stop();
                Close();
            }
        }

        private void StartExecution()
        {
            if (_phase != "countdown") return;
            _phase = "running";
            _btnRow.Visible = false;
            _borderColor = Color.FromArgb(203, 166, 247); // Mauve
            _barFill.BackColor = _borderColor;
            _lblTitle.ForeColor = _borderColor;
            _lblTitle.Text = string.Format(_tr["status_running"], _title);
            _lblSub.Text = string.Format(_tr["status_running_sub"], _cmdText);
            Invalidate();

            ThreadPool.QueueUserWorkItem(_ =>
            {
                CompactExecResult res;
                if (_execFn == null)
                {
                    Thread.Sleep(700);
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
            _phase = "done";
            ExecResult = res;
            _borderColor = res.Ok ? Color.FromArgb(166, 227, 161) : Color.FromArgb(249, 226, 175);
            _barFill.BackColor = _borderColor;
            _barFill.Location = new Point(0, 0);
            _barFill.Width = _barBg.Width;
            _lblTitle.ForeColor = _borderColor;
            _lblTitle.Text = string.Format(res.Ok ? _tr["status_ok"] : _tr["status_skip"], _title);
            _closeMs = res.Ok ? 2400 : 3000;
            _phaseSw.Restart();
            Invalidate();
        }

        private void OnTick(object sender, EventArgs e)
        {
            if (_phase == "countdown")
            {
                int totalMs = _countdownSec * 1000;
                int leftMs = Math.Max(0, totalMs - (int)_phaseSw.ElapsedMilliseconds);
                if (leftMs <= 0)
                {
                    StartExecution();
                    return;
                }
                int leftSec = (leftMs + 999) / 1000;
                string subFmt = _restoreView ? _tr["popup_sub_restore"] : _tr["popup_sub_plain"];
                _lblSub.Text = string.Format(subFmt, leftSec, _cmdText);
                _barFill.Location = new Point(0, 0);
                _barFill.Width = (int)(_barBg.Width * ((double)leftMs / totalMs));
            }
            else if (_phase == "running")
            {
                int bw = Math.Max(1, _barBg.Width);
                int seg = Math.Max(40, (int)(bw * 0.35));
                _pulsePos = (_pulsePos + Math.Max(8, bw / 28)) % (bw + seg);
                int x0 = _pulsePos - seg;
                int left = Math.Max(0, x0);
                int right = Math.Min(bw, x0 + seg);
                _barFill.Location = new Point(left, 0);
                _barFill.Width = Math.Max(0, right - left);
            }
            else if (_phase == "done")
            {
                int leftMs = Math.Max(0, _closeMs - (int)_phaseSw.ElapsedMilliseconds);
                if (leftMs <= 0)
                {
                    _tickTimer.Stop();
                    Close();
                    return;
                }
                int secLeft = Math.Max(1, (leftMs + 999) / 1000);
                string fmt = ExecResult.Ok ? _tr["status_ok_sub"] : _tr["status_skip_sub"];
                _lblSub.Text = string.Format(fmt, ExecResult.Detail, secLeft);
                _barFill.Location = new Point(0, 0);
                _barFill.Width = (int)(_barBg.Width * ((double)leftMs / _closeMs));
            }
        }
    }
}
