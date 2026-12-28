using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: AssemblyTitle("Antigravity Auto-Compact")]
[assembly: AssemblyDescription("Zero-dependency automatic 200K context watcher and /compact helper for Antigravity Desktop")]
[assembly: AssemblyProduct("Antigravity Auto-Compact")]
[assembly: AssemblyCompany("Illli")]
[assembly: AssemblyCopyright("Copyright (c) 2026 Illli")]
[assembly: AssemblyVersion("2.0.0.0")]

namespace AntigravityAutoCompact
{
    internal sealed class ModernDarkColorTable : ProfessionalColorTable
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

    internal sealed class ModernDarkRenderer : ToolStripProfessionalRenderer
    {
        public ModernDarkRenderer() : base(new ModernDarkColorTable())
        {
            RoundedEdges = false;
        }

        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            e.TextColor = e.Item.Enabled
                ? Color.FromArgb(205, 214, 244)
                : Color.FromArgb(147, 153, 178);
            base.OnRenderItemText(e);
        }
    }

    internal static class Program
    {
        private const string RunRegKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string RunAppName = "AntigravityAutoCompact";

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
            using (var bmp = new Bitmap(64, 64))
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                g.Clear(Color.Transparent);
                using (var b = new SolidBrush(bgColor))
                    g.FillEllipse(b, 4, 4, 56, 56);
                using (var f = new Font("Segoe UI", 28f, FontStyle.Bold, GraphicsUnit.Pixel))
                using (var tb = new SolidBrush(Color.FromArgb(17, 17, 27)))
                using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                    g.DrawString(label, f, tb, new RectangleF(0, 2, 64, 62), sf);
                return Icon.FromHandle(bmp.GetHicon());
            }
        }

        [STAThread]
        private static void Main(string[] args)
        {
            Native.EnableDpiAwareness();
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            AppConfig.EnsureExists();
            AppConfig cfg = AppConfig.Load();
            string lang = I18n.DetectLang(cfg.Language);
            Dictionary<string, string> tr = I18n.Get(lang);

            if (args.Length > 0 && args[0].Equals("--test-popup", StringComparison.OrdinalIgnoreCase))
            {
                using (var popup = new PopupForm(
                    tr["test_title"], 215000, cfg.CountdownSec, cfg.CommandText, cfg.RestorePreviousView, tr, null))
                {
                    popup.ShowDialog();
                }
                return;
            }

            bool createdNew;
            using (var mutex = new Mutex(true, "Global\\AntigravityAutoCompactWatcherTray", out createdNew))
            {
                if (!createdNew) return;

                // Hidden UI-thread message host for cross-thread Invoke
                var uiHost = new Form
                {
                    ShowInTaskbar = false,
                    FormBorderStyle = FormBorderStyle.FixedToolWindow,
                    Opacity = 0,
                    Size = new Size(1, 1),
                    StartPosition = FormStartPosition.Manual,
                    Location = new Point(-32000, -32000)
                };
                var unusedHandle = uiHost.Handle;

                Icon iconActive = CreateStatusIcon(Color.FromArgb(166, 227, 161), "C");
                Icon iconPaused = CreateStatusIcon(Color.FromArgb(249, 226, 175), "P");

                var tray = new NotifyIcon
                {
                    Icon = iconActive,
                    Text = tr["tip_init"],
                    Visible = true
                };

                var menu = new ContextMenuStrip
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
                var itemMode = makeItem(cfg.SpeedMode == "visual" ? tr["mode_visual"] : tr["mode_fast"], true);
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

                WatcherService watcher = null;
                Action refreshUi = () =>
                {
                    if (watcher == null) return;
                    if (watcher.IsPaused)
                    {
                        tray.Icon = iconPaused;
                        itemToggle.Text = tr["resume"];
                        itemStatus.Text = string.Format(tr["status_pause"], watcher.CompactedCount);
                        tray.Text = tr["tip_pause"];
                    }
                    else
                    {
                        tray.Icon = iconActive;
                        itemToggle.Text = tr["pause"];
                        itemStatus.Text = string.Format(tr["status_run"], watcher.MaxCtxK, watcher.CompactedCount, watcher.LastScan);
                        string tip = string.Format(tr["tip_run"], watcher.MaxCtxK, watcher.CompactedCount);
                        tray.Text = tip.Length > 63 ? tip.Substring(0, 63) : tip;
                    }
                };

                watcher = new WatcherService(uiHost, refreshUi);

                itemToggle.Click += (s, e) =>
                {
                    watcher.IsPaused = !watcher.IsPaused;
                };

                itemMode.Click += (s, e) =>
                {
                    AppConfig cur = AppConfig.Load();
                    string next = cur.SpeedMode == "visual" ? "fast" : "visual";
                    AppConfig.SetSpeedMode(next);
                    itemMode.Text = next == "visual" ? tr["mode_visual"] : tr["mode_fast"];
                };

                itemTest.Click += (s, e) =>
                {
                    AppConfig cur = AppConfig.Load();
                    var curTr = I18n.Get(I18n.DetectLang(cur.Language));
                    using (var popup = new PopupForm(
                        curTr["test_title"], 215000, cur.CountdownSec, cur.CommandText, cur.RestorePreviousView, curTr, null))
                    {
                        popup.ShowDialog();
                    }
                };

                itemConfig.Click += (s, e) =>
                {
                    AppConfig.EnsureExists();
                    try { Process.Start("notepad.exe", "\"" + AppConfig.ConfigPath + "\""); } catch { }
                };

                itemLog.Click += (s, e) =>
                {
                    try
                    {
                        if (!File.Exists(AppConfig.LogPath)) File.WriteAllText(AppConfig.LogPath, "");
                        Process.Start("notepad.exe", "\"" + AppConfig.LogPath + "\"");
                    }
                    catch { }
                };

                itemAutoStart.Click += (s, e) =>
                {
                    bool next = !IsAutoStartEnabled();
                    SetAutoStart(next);
                    itemAutoStart.Text = next ? tr["autostart_on"] : tr["autostart_off"];
                };

                itemExit.Click += (s, e) =>
                {
                    watcher.Stop();
                    tray.Visible = false;
                    tray.Dispose();
                    Application.Exit();
                };

                watcher.Start();
                Application.Run();
            }
        }
    }
}
