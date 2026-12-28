using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: AssemblyTitle("Antigravity Auto-Compact")]
[assembly: AssemblyDescription("Automatic 200K context watcher and /compact helper for Antigravity Desktop")]
[assembly: AssemblyProduct("Antigravity Auto-Compact")]
[assembly: AssemblyCompany("Illli")]
[assembly: AssemblyCopyright("Copyright (c) 2026 Illli")]
[assembly: AssemblyVersion("1.0.0.0")]

namespace AntigravityAutoCompact
{
    public class ModernDarkColorTable : ProfessionalColorTable
    {
        public override Color MenuBorder { get { return Color.FromArgb(69, 71, 90); } }
        public override Color MenuItemBorder { get { return Color.FromArgb(69, 71, 90); } }
        public override Color MenuItemSelected { get { return Color.FromArgb(49, 50, 68); } }
        public override Color MenuItemSelectedGradientBegin { get { return Color.FromArgb(49, 50, 68); } }
        public override Color MenuItemSelectedGradientEnd { get { return Color.FromArgb(49, 50, 68); } }
        public override Color ToolStripDropDownBackground { get { return Color.FromArgb(30, 30, 46); } }
        public override Color ImageMarginGradientBegin { get { return Color.FromArgb(30, 30, 46); } }
        public override Color ImageMarginGradientMiddle { get { return Color.FromArgb(30, 30, 46); } }
        public override Color ImageMarginGradientEnd { get { return Color.FromArgb(30, 30, 46); } }
        public override Color SeparatorDark { get { return Color.FromArgb(58, 60, 78); } }
        public override Color SeparatorLight { get { return Color.FromArgb(30, 30, 46); } }
    }

    public class ModernDarkRenderer : ToolStripProfessionalRenderer
    {
        public ModernDarkRenderer() : base(new ModernDarkColorTable())
        {
            this.RoundedEdges = false;
        }

        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            e.TextColor = e.Item.Enabled
                ? Color.FromArgb(205, 214, 244)
                : Color.FromArgb(147, 153, 178);
            base.OnRenderItemText(e);
        }
    }

    static class Program
    {
        private const string RunRegKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string RunAppName = "AntigravityAutoCompact";

        [DllImport("user32.dll")]
        private static extern bool SetProcessDpiAwarenessContext(IntPtr dpiFlag);

        private static string DetectLang(string configPath)
        {
            string pref = "auto";
            if (File.Exists(configPath))
            {
                try
                {
                    string raw = File.ReadAllText(configPath, Encoding.UTF8);
                    pref = ExtractJsonValue(raw, "language", "auto");
                }
                catch { }
            }
            if (pref == "en" || pref == "zh-CN" || pref == "zh-TW") return pref;

            string ui = CultureInfo.CurrentUICulture.Name.ToLowerInvariant();
            if (ui.StartsWith("zh-tw") || ui.StartsWith("zh-hk") || ui.StartsWith("zh-mo") || ui.Contains("hant"))
                return "zh-TW";
            if (ui.StartsWith("zh"))
                return "zh-CN";
            return "en";
        }

        private static Dictionary<string, string> GetStrings(string lang)
        {
            if (lang == "zh-CN")
            {
                return new Dictionary<string, string>
                {
                    { "font", "Microsoft YaHei UI" },
                    { "init", "监控中 · 初始化..." },
                    { "pause", "⏸  暂停监控" },
                    { "resume", "▶  恢复监控" },
                    { "mode_fast", "⚡  模式：极速无感（点此切可见确认）" },
                    { "mode_visual", "👁  模式：可见确认（点此切极速无感）" },
                    { "test", "🔔  测试倒计时提醒弹窗" },
                    { "config", "⚙  打开配置 (config.json)" },
                    { "log", "📄  打开运行日志" },
                    { "autostart_on", "✓  开机自启（已开启）" },
                    { "autostart_off", "○  开机自启（未开启）" },
                    { "exit", "✕  退出" },
                    { "status_run", "监控中 · 最高 {0}K · 已压缩 {1} 次 ({2})" },
                    { "status_pause", "已暂停 · 已压缩 {0} 次" },
                    { "tip_run", "Auto-Compact: 监控中 | 最高{0}K | 已压{1}次" },
                    { "tip_pause", "Antigravity Auto-Compact: 已暂停" },
                    { "tip_init", "Antigravity Auto-Compact: 监控中" },
                };
            }
            if (lang == "zh-TW")
            {
                return new Dictionary<string, string>
                {
                    { "font", "Microsoft JhengHei UI" },
                    { "init", "監控中 · 初始化..." },
                    { "pause", "⏸  暫停監控" },
                    { "resume", "▶  恢復監控" },
                    { "mode_fast", "⚡  模式：極速無感（點此切可見確認）" },
                    { "mode_visual", "👁  模式：可見確認（點此切極速無感）" },
                    { "test", "🔔  測試倒數提醒彈窗" },
                    { "config", "⚙  開啟設定 (config.json)" },
                    { "log", "📄  開啟執行日誌" },
                    { "autostart_on", "✓  開機自動啟動（已開啟）" },
                    { "autostart_off", "○  開機自動啟動（未開啟）" },
                    { "exit", "✕  結束" },
                    { "status_run", "監控中 · 最高 {0}K · 已壓縮 {1} 次 ({2})" },
                    { "status_pause", "已暫停 · 已壓縮 {0} 次" },
                    { "tip_run", "Auto-Compact: 監控中 | 最高{0}K | 已壓{1}次" },
                    { "tip_pause", "Antigravity Auto-Compact: 已暫停" },
                    { "tip_init", "Antigravity Auto-Compact: 監控中" },
                };
            }
            return new Dictionary<string, string>
            {
                { "font", "Segoe UI" },
                { "init", "Watching · Initializing..." },
                { "pause", "⏸  Pause Watcher" },
                { "resume", "▶  Resume Watcher" },
                { "mode_fast", "⚡  Mode: Fast & Unobtrusive (Switch to Visual)" },
                { "mode_visual", "👁  Mode: Visual Confirm (Switch to Fast)" },
                { "test", "🔔  Test Countdown Popup" },
                { "config", "⚙  Edit Config (config.json)" },
                { "log", "📄  Open Log" },
                { "autostart_on", "✓  Start with Windows (On)" },
                { "autostart_off", "○  Start with Windows (Off)" },
                { "exit", "✕  Exit" },
                { "status_run", "Watching · Peak {0}K · Compacted {1} ({2})" },
                { "status_pause", "Paused · Compacted {0}" },
                { "tip_run", "Auto-Compact: Peak {0}K | Compacted {1}" },
                { "tip_pause", "Antigravity Auto-Compact: Paused" },
                { "tip_init", "Antigravity Auto-Compact: Watching" },
            };
        }

        private static bool IsAutoStartEnabled()
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RunRegKey, false))
                    return key != null && key.GetValue(RunAppName) != null;
            }
            catch { return false; }
        }

        private static void SetAutoStart(bool enable)
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RunRegKey, true))
                {
                    if (key == null) return;
                    if (enable)
                        key.SetValue(RunAppName, "\"" + Application.ExecutablePath + "\"");
                    else
                        key.DeleteValue(RunAppName, false);
                }
            }
            catch { }
        }

        private static Icon CreateStatusIcon(Color bgColor, string label)
        {
            Bitmap bmp = new Bitmap(64, 64);
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                g.Clear(Color.Transparent);
                using (SolidBrush b = new SolidBrush(bgColor))
                    g.FillEllipse(b, 4, 4, 56, 56);
                using (Font f = new Font("Segoe UI", 28f, FontStyle.Bold, GraphicsUnit.Pixel))
                using (SolidBrush tb = new SolidBrush(Color.FromArgb(17, 17, 27)))
                using (StringFormat sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                    g.DrawString(label, f, tb, new RectangleF(0, 2, 64, 62), sf);
            }
            return Icon.FromHandle(bmp.GetHicon());
        }

        private static string ExtractJsonValue(string json, string key, string fallback)
        {
            var m = Regex.Match(json, "\"" + key + "\"\\s*:\\s*\"?([^\",}\\r\\n]+)\"?");
            return m.Success ? m.Groups[1].Value.Trim() : fallback;
        }

        private static string GetSpeedMode(string configPath)
        {
            if (File.Exists(configPath))
            {
                try
                {
                    string raw = File.ReadAllText(configPath, Encoding.UTF8);
                    string v = ExtractJsonValue(raw, "speed_mode", "fast").ToLowerInvariant();
                    return v == "visual" ? "visual" : "fast";
                }
                catch { }
            }
            return "fast";
        }

        private static void SetSpeedMode(string configPath, string mode)
        {
            try
            {
                if (!File.Exists(configPath)) return;
                string raw = File.ReadAllText(configPath, Encoding.UTF8);
                if (Regex.IsMatch(raw, "\"speed_mode\"\\s*:\\s*\"[^\"]+\""))
                    raw = Regex.Replace(raw, "\"speed_mode\"\\s*:\\s*\"[^\"]+\"", "\"speed_mode\": \"" + mode + "\"");
                else
                    raw = raw.TrimEnd().TrimEnd('}') + ",\r\n  \"speed_mode\": \"" + mode + "\"\r\n}\r\n";
                File.WriteAllText(configPath, raw, new UTF8Encoding(false));
            }
            catch { }
        }

        [STAThread]
        static void Main()
        {
            try { SetProcessDpiAwarenessContext(new IntPtr(-4)); } catch { }
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            bool createdNew;
            using (Mutex mutex = new Mutex(true, "Global\\AntigravityAutoCompactWatcherTray", out createdNew))
            {
                if (!createdNew) return;

                string baseDir = AppDomain.CurrentDomain.BaseDirectory;
                string watcherPy = Path.Combine(baseDir, "watcher.py");
                string configFile = Path.Combine(baseDir, "config.json");
                string pauseFlag = Path.Combine(baseDir, "paused.flag");
                string statusFile = Path.Combine(baseDir, "status.json");
                string logFile = Path.Combine(baseDir, "auto_compact.log");

                string lang = DetectLang(configFile);
                var tr = GetStrings(lang);

                try { if (File.Exists(pauseFlag)) File.Delete(pauseFlag); } catch { }

                Icon iconActive = CreateStatusIcon(Color.FromArgb(166, 227, 161), "C");
                Icon iconPaused = CreateStatusIcon(Color.FromArgb(249, 226, 175), "P");

                ProcessStartInfo psi = new ProcessStartInfo
                {
                    FileName = "pythonw.exe",
                    Arguments = string.Format("\"{0}\"", watcherPy),
                    WorkingDirectory = baseDir,
                    UseShellExecute = false,
                    CreateNoWindow = true
                };

                Process watcherProc = null;
                try { watcherProc = Process.Start(psi); } catch { }

                NotifyIcon tray = new NotifyIcon
                {
                    Icon = iconActive,
                    Text = tr["tip_init"],
                    Visible = true
                };

                ContextMenuStrip menu = new ContextMenuStrip
                {
                    Renderer = new ModernDarkRenderer(),
                    ShowImageMargin = false,
                    Font = new Font(tr["font"], 9.5f),
                    Padding = new Padding(4, 6, 4, 6)
                };

                Func<string, bool, ToolStripMenuItem> makeItem = (text, enabled) =>
                    new ToolStripMenuItem(text)
                    {
                        Enabled = enabled,
                        Padding = new Padding(10, 6, 14, 6)
                    };

                var itemStatus = makeItem(tr["init"], false);
                var itemToggle = makeItem(tr["pause"], true);
                var itemMode = makeItem(GetSpeedMode(configFile) == "visual" ? tr["mode_visual"] : tr["mode_fast"], true);
                var itemTest = makeItem(tr["test"], true);
                var itemConfig = makeItem(tr["config"], true);
                var itemLog = makeItem(tr["log"], true);
                var itemAutoStart = makeItem(IsAutoStartEnabled() ? tr["autostart_on"] : tr["autostart_off"], true);
                var itemExit = makeItem(tr["exit"], true);

                menu.Items.Add(itemStatus);
                menu.Items.Add(new ToolStripSeparator());
                menu.Items.Add(itemToggle);
                menu.Items.Add(itemMode);
                menu.Items.Add(itemTest);
                menu.Items.Add(itemConfig);
                menu.Items.Add(itemLog);
                menu.Items.Add(itemAutoStart);
                menu.Items.Add(new ToolStripSeparator());
                menu.Items.Add(itemExit);

                tray.ContextMenuStrip = menu;

                itemMode.Click += (s, e) =>
                {
                    string next = GetSpeedMode(configFile) == "visual" ? "fast" : "visual";
                    SetSpeedMode(configFile, next);
                    itemMode.Text = next == "visual" ? tr["mode_visual"] : tr["mode_fast"];
                };

                itemToggle.Click += (s, e) =>
                {
                    if (File.Exists(pauseFlag))
                    {
                        try { File.Delete(pauseFlag); } catch { }
                        itemToggle.Text = tr["pause"];
                        tray.Icon = iconActive;
                        tray.Text = tr["tip_init"];
                    }
                    else
                    {
                        try { File.WriteAllText(pauseFlag, "paused"); } catch { }
                        itemToggle.Text = tr["resume"];
                        tray.Icon = iconPaused;
                        tray.Text = tr["tip_pause"];
                    }
                };

                itemTest.Click += (s, e) =>
                {
                    try
                    {
                        Process.Start(new ProcessStartInfo
                        {
                            FileName = "pythonw.exe",
                            Arguments = string.Format("\"{0}\" --test-popup", watcherPy),
                            WorkingDirectory = baseDir,
                            UseShellExecute = false,
                            CreateNoWindow = true
                        });
                    }
                    catch { }
                };

                itemConfig.Click += (s, e) =>
                {
                    try { Process.Start("notepad.exe", "\"" + configFile + "\""); } catch { }
                };

                itemLog.Click += (s, e) =>
                {
                    try
                    {
                        if (!File.Exists(logFile)) File.WriteAllText(logFile, "");
                        Process.Start("notepad.exe", "\"" + logFile + "\"");
                    }
                    catch { }
                };

                itemAutoStart.Click += (s, e) =>
                {
                    bool next = !IsAutoStartEnabled();
                    SetAutoStart(next);
                    itemAutoStart.Text = next ? tr["autostart_on"] : tr["autostart_off"];
                };

                System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer { Interval = 5000 };

                itemExit.Click += (s, e) =>
                {
                    timer.Stop();
                    tray.Visible = false;
                    tray.Dispose();
                    try
                    {
                        if (watcherProc != null && !watcherProc.HasExited)
                            watcherProc.Kill();
                    }
                    catch { }
                    try { if (File.Exists(pauseFlag)) File.Delete(pauseFlag); } catch { }
                    Application.Exit();
                };

                timer.Tick += (s, e) =>
                {
                    bool isPaused = File.Exists(pauseFlag);
                    if (File.Exists(statusFile))
                    {
                        try
                        {
                            string raw = File.ReadAllText(statusFile, Encoding.UTF8);
                            string maxK = ExtractJsonValue(raw, "max_ctx_k", "0");
                            string cnt = ExtractJsonValue(raw, "compacted_count", "0");
                            string scan = ExtractJsonValue(raw, "last_scan", "");
                            if (isPaused)
                            {
                                itemStatus.Text = string.Format(tr["status_pause"], cnt);
                                tray.Text = tr["tip_pause"];
                            }
                            else
                            {
                                itemStatus.Text = string.Format(tr["status_run"], maxK, cnt, scan);
                                string tip = string.Format(tr["tip_run"], maxK, cnt);
                                tray.Text = tip.Length > 63 ? tip.Substring(0, 63) : tip;
                            }
                        }
                        catch { }
                    }
                    try
                    {
                        if (watcherProc == null || watcherProc.HasExited)
                            watcherProc = Process.Start(psi);
                    }
                    catch { }
                };
                timer.Start();

                Application.Run();
            }
        }
    }
}
