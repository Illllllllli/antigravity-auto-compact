using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.IO;
using System.Net;
using System.Reflection;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: AssemblyTitle("Antigravity Auto-Compact")]
[assembly: AssemblyDescription("Zero-dependency automatic 200K context watcher and /compact helper for Antigravity Desktop")]
[assembly: AssemblyProduct("Antigravity Auto-Compact")]
[assembly: AssemblyCompany("Illli")]
[assembly: AssemblyCopyright("Copyright (c) 2026 Illli")]
[assembly: AssemblyVersion("2.7.1.0")]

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

        private static Version ParseSemver(string tag)
        {
            if (string.IsNullOrEmpty(tag)) return new Version(0, 0, 0);
            string s = tag.Trim().TrimStart('v', 'V');
            int dash = s.IndexOf('-');
            if (dash > 0) s = s.Substring(0, dash);
            string[] parts = s.Split('.');
            int maj = 0, min = 0, pat = 0;
            if (parts.Length > 0) int.TryParse(parts[0], out maj);
            if (parts.Length > 1) int.TryParse(parts[1], out min);
            if (parts.Length > 2) int.TryParse(parts[2], out pat);
            return new Version(maj, min, pat);
        }

        private static bool TryFetchLatestRelease(out string latestVer, out string releaseUrl, out string exeDownloadUrl, out string errMsg)
        {
            latestVer = null;
            releaseUrl = AppConfig.RepoReleasesUrl;
            exeDownloadUrl = null;
            errMsg = null;
            try
            {
                ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072 | SecurityProtocolType.Tls;
                var req = (HttpWebRequest)WebRequest.Create(AppConfig.RepoLatestApi);
                req.UserAgent = "AntigravityAutoCompact/" + AppConfig.AppVersion;
                req.Accept = "application/vnd.github+json";
                req.Timeout = 10000;
                req.ReadWriteTimeout = 10000;
                using (var resp = (HttpWebResponse)req.GetResponse())
                using (var sr = new StreamReader(resp.GetResponseStream()))
                {
                    string json = sr.ReadToEnd();
                    var ser = new JavaScriptSerializer { MaxJsonLength = 8 * 1024 * 1024 };
                    var dict = ser.Deserialize<Dictionary<string, object>>(json);
                    if (dict != null)
                    {
                        object tagObj, urlObj, assetsObj;
                        if (dict.TryGetValue("tag_name", out tagObj) && tagObj != null)
                            latestVer = tagObj.ToString().Trim().TrimStart('v', 'V');
                        if (dict.TryGetValue("html_url", out urlObj) && urlObj != null && !string.IsNullOrEmpty(urlObj.ToString()))
                            releaseUrl = urlObj.ToString();
                        if (dict.TryGetValue("assets", out assetsObj) && assetsObj != null)
                        {
                            var arr = assetsObj as System.Collections.IEnumerable;
                            if (arr != null && !(assetsObj is string))
                            {
                                foreach (object a in arr)
                                {
                                    var ad = a as Dictionary<string, object>;
                                    if (ad == null) continue;
                                    object nObj, dlObj;
                                    if (ad.TryGetValue("name", out nObj) && nObj != null &&
                                        nObj.ToString().Equals("AntigravityAutoCompact.exe", StringComparison.OrdinalIgnoreCase) &&
                                        ad.TryGetValue("browser_download_url", out dlObj) && dlObj != null)
                                    {
                                        exeDownloadUrl = dlObj.ToString();
                                        break;
                                    }
                                }
                            }
                        }
                    }
                }
                return !string.IsNullOrEmpty(latestVer);
            }
            catch (Exception ex)
            {
                errMsg = ex.Message;
                return false;
            }
        }

        private static bool DownloadUpdateExe(string downloadUrl, string destPath, out string errMsg)
        {
            errMsg = null;
            try
            {
                ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072 | SecurityProtocolType.Tls;
                var req = (HttpWebRequest)WebRequest.Create(downloadUrl);
                req.UserAgent = "AntigravityAutoCompact/" + AppConfig.AppVersion;
                req.AllowAutoRedirect = true;
                req.Timeout = 20000;
                req.ReadWriteTimeout = 30000;
                using (var resp = (HttpWebResponse)req.GetResponse())
                using (var stream = resp.GetResponseStream())
                using (var fs = new FileStream(destPath, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    byte[] buf = new byte[16384];
                    int read;
                    while ((read = stream.Read(buf, 0, buf.Length)) > 0)
                        fs.Write(buf, 0, read);
                }

                // Verify PE header ("MZ") and minimum size (> 20 KB) before replacing
                var fi = new FileInfo(destPath);
                if (!fi.Exists || fi.Length < 20480)
                {
                    try { File.Delete(destPath); } catch { }
                    errMsg = "Downloaded file too small";
                    return false;
                }
                using (var fs = new FileStream(destPath, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    int b0 = fs.ReadByte();
                    int b1 = fs.ReadByte();
                    if (b0 != 'M' || b1 != 'Z')
                    {
                        fs.Close();
                        try { File.Delete(destPath); } catch { }
                        errMsg = "Invalid executable signature";
                        return false;
                    }
                }
                return true;
            }
            catch (Exception ex)
            {
                try { if (File.Exists(destPath)) File.Delete(destPath); } catch { }
                errMsg = ex.Message;
                return false;
            }
        }

        private static void LaunchSelfReplaceAndExit(string currentExe, string newExe, WatcherService watcher, NotifyIcon tray)
        {
            string batPath = Path.Combine(Path.GetTempPath(), "agy_compact_selfupdate.cmd");
            string script =
                "@echo off\r\n" +
                "setlocal\r\n" +
                "for /L %%i in (1,1,30) do (\r\n" +
                "  move /y \"" + newExe + "\" \"" + currentExe + "\" >nul 2>&1\r\n" +
                "  if not exist \"" + newExe + "\" goto :relaunch\r\n" +
                "  ping -n 2 127.0.0.1 >nul\r\n" +
                ")\r\n" +
                ":relaunch\r\n" +
                "start \"\" \"" + currentExe + "\"\r\n" +
                "del \"%~f0\" >nul 2>&1\r\n";
            File.WriteAllText(batPath, script, System.Text.Encoding.Default);

            var psi = new ProcessStartInfo
            {
                FileName = "cmd.exe",
                Arguments = "/c \"" + batPath + "\"",
                WindowStyle = ProcessWindowStyle.Hidden,
                CreateNoWindow = true,
                UseShellExecute = false
            };
            Process.Start(psi);

            watcher.Stop();
            tray.Visible = false;
            tray.Dispose();
            Application.Exit();
        }

        [STAThread]
        private static void Main(string[] args)
        {
            if (args.Length > 0 && args[0].Equals("--bridge", StringComparison.OrdinalIgnoreCase))
            {
                Environment.ExitCode = BridgeEngine.RunCli(args);
                return;
            }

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

                WatcherService watcher = null;
                Action refreshUi = () =>
                {
                    if (watcher == null) return;
                    if (watcher.IsPaused)
                    {
                        tray.Icon = iconPaused;
                        tray.Text = tr["tip_pause"];
                    }
                    else
                    {
                        tray.Icon = iconActive;
                        string tip = string.Format(tr["tip_run"], watcher.MaxCtxK, watcher.CompactedCount);
                        tray.Text = tip.Length > 63 ? tip.Substring(0, 63) : tip;
                    }
                };

                watcher = new WatcherService(uiHost, refreshUi);

                string foundUpdateUrl = null;
                string foundUpdateExeUrl = null;
                string foundUpdateVer = null;
                bool updateBusy = false;

                Action<string, string, string> startAutoUpdate = (ver, exeUrl, relUrl) =>
                {
                    if (string.IsNullOrEmpty(exeUrl))
                    {
                        try { Process.Start(relUrl); } catch { }
                        return;
                    }
                    if (updateBusy) return;
                    updateBusy = true;
                    tray.ShowBalloonTip(4000, "Antigravity Auto-Compact", string.Format(tr["downloading_update"], ver), ToolTipIcon.Info);
                    ThreadPool.QueueUserWorkItem(_ =>
                    {
                        string curExe = Application.ExecutablePath;
                        string newExe = curExe + ".new";
                        string dlErr;
                        bool dlOk = DownloadUpdateExe(exeUrl, newExe, out dlErr);
                        try
                        {
                            uiHost.BeginInvoke((Action)(() =>
                            {
                                updateBusy = false;
                                if (dlOk)
                                {
                                    Logger.Log(string.Format("Self-updating from v{0} to v{1}", AppConfig.AppVersion, ver));
                                    LaunchSelfReplaceAndExit(curExe, newExe, watcher, tray);
                                }
                                else
                                {
                                    var fallback = MessageBox.Show(
                                        string.Format(tr["update_dl_err_msg"], dlErr ?? "unknown"),
                                        string.Format(tr["update_available_title"], ver),
                                        MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
                                    if (fallback == DialogResult.Yes)
                                    {
                                        try { Process.Start(relUrl); } catch { }
                                    }
                                }
                            }));
                        }
                        catch { }
                    });
                };

                DashboardForm activeDashboard = null;
                Func<string, string, MessageBoxButtons, MessageBoxIcon, DialogResult> showMsgKeepDash = (msg, title, btns, icon) =>
                {
                    if (activeDashboard != null && !activeDashboard.IsDisposed)
                        activeDashboard.SuppressDeactivate = true;
                    try
                    {
                        return MessageBox.Show(msg, title, btns, icon);
                    }
                    finally
                    {
                        if (activeDashboard != null && !activeDashboard.IsDisposed)
                        {
                            activeDashboard.SuppressDeactivate = false;
                            activeDashboard.Activate();
                            activeDashboard.Invalidate();
                        }
                    }
                };

                Action<bool> runUpdateCheck = (silent) =>
                {
                    if (updateBusy) return;
                    if (!silent && !string.IsNullOrEmpty(foundUpdateVer))
                    {
                        var r = showMsgKeepDash(
                            string.Format(tr["update_available_msg"], AppConfig.AppVersion, foundUpdateVer),
                            string.Format(tr["update_available_title"], foundUpdateVer),
                            MessageBoxButtons.YesNo, MessageBoxIcon.Information);
                        if (r == DialogResult.Yes)
                            startAutoUpdate(foundUpdateVer, foundUpdateExeUrl, foundUpdateUrl);
                        return;
                    }
                    updateBusy = true;
                    ThreadPool.QueueUserWorkItem(_ =>
                    {
                        string latestVer, relUrl, exeUrl, err;
                        bool ok = TryFetchLatestRelease(out latestVer, out relUrl, out exeUrl, out err);
                        try
                        {
                            uiHost.BeginInvoke((Action)(() =>
                            {
                                updateBusy = false;
                                if (!ok)
                                {
                                    if (!silent)
                                        showMsgKeepDash(string.Format(tr["update_err_msg"], err ?? "unknown"),
                                            "Antigravity Auto-Compact", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                                    return;
                                }

                                Version vCur = ParseSemver(AppConfig.AppVersion);
                                Version vNew = ParseSemver(latestVer);
                                if (vNew > vCur)
                                {
                                    foundUpdateVer = latestVer;
                                    foundUpdateUrl = relUrl;
                                    foundUpdateExeUrl = exeUrl;
                                    if (silent)
                                    {
                                        tray.ShowBalloonTip(6000,
                                            string.Format(tr["update_available_title"], latestVer),
                                            string.Format(tr["update_balloon"], latestVer),
                                            ToolTipIcon.Info);
                                    }
                                    else
                                    {
                                        var r = showMsgKeepDash(
                                            string.Format(tr["update_available_msg"], AppConfig.AppVersion, latestVer),
                                            string.Format(tr["update_available_title"], latestVer),
                                            MessageBoxButtons.YesNo, MessageBoxIcon.Information);
                                        if (r == DialogResult.Yes)
                                            startAutoUpdate(latestVer, exeUrl, relUrl);
                                    }
                                }
                                else if (!silent)
                                {
                                    showMsgKeepDash(
                                        string.Format(tr["update_latest_msg"], AppConfig.AppVersion),
                                        "Antigravity Auto-Compact", MessageBoxButtons.OK, MessageBoxIcon.Information);
                                }
                            }));
                        }
                        catch { }
                    });
                };

                // Silent background update check 5s after startup
                ThreadPool.QueueUserWorkItem(_ =>
                {
                    Thread.Sleep(5000);
                    runUpdateCheck(true);
                });

                var callbacks = new DashboardCallbacks
                {
                    IsPaused = () => watcher.IsPaused,
                    TogglePause = () => { watcher.IsPaused = !watcher.IsPaused; },
                    GetMaxCtxK = () => watcher.MaxCtxK,
                    GetCompactedCount = () => watcher.CompactedCount,
                    GetLastScan = () => watcher.LastScan,
                    GetThreads = () => watcher.GetRecentThreads(),
                    GetUsageSummary = () => watcher.GetUsageSummary(),
                    IsSyncingQuota = () => watcher.IsSyncingQuota,
                    SyncOfficialQuota = (cbDone) => watcher.SyncOfficialQuotaAsync(cbDone),
                    RefreshCloudUsage = (force, cbDone) => watcher.RefreshCloudUsageAsync(force, cbDone),
                    RequestRefresh = () => watcher.RefreshSnapshotsAsync(),
                    IsAutoStart = IsAutoStartEnabled,
                    ToggleAutoStart = () => SetAutoStart(!IsAutoStartEnabled()),
                    ShowTestPopup = () =>
                    {
                        AppConfig cur = AppConfig.Load();
                        var curTr = I18n.Get(I18n.DetectLang(cur.Language));
                        using (var popup = new PopupForm(
                            curTr["test_title"], 215000, cur.CountdownSec, cur.CommandText, cur.RestorePreviousView, curTr, null))
                        {
                            popup.ShowDialog();
                        }
                    },
                    OpenConfig = () =>
                    {
                        AppConfig.EnsureExists();
                        try { Process.Start("notepad.exe", "\"" + AppConfig.ConfigPath + "\""); } catch { }
                    },
                    OpenLog = () =>
                    {
                        try
                        {
                            if (!File.Exists(AppConfig.LogPath)) File.WriteAllText(AppConfig.LogPath, "");
                            Process.Start("notepad.exe", "\"" + AppConfig.LogPath + "\"");
                        }
                        catch { }
                    },
                    CheckUpdate = () => runUpdateCheck(false),
                    IsCheckingUpdate = () => updateBusy,
                    GetAvailableUpdateVer = () => foundUpdateVer,
                    ExitApp = () =>
                    {
                        watcher.Stop();
                        tray.Visible = false;
                        tray.Dispose();
                        Application.Exit();
                    }
                };

                Action toggleDashboard = () =>
                {
                    if (activeDashboard != null && !activeDashboard.IsDisposed)
                    {
                        activeDashboard.Close();
                        activeDashboard = null;
                        return;
                    }
                    activeDashboard = new DashboardForm(callbacks);
                    activeDashboard.FormClosed += (s2, e2) => { activeDashboard = null; };
                    activeDashboard.Show();
                    Native.SetForegroundWindow(activeDashboard.Handle);
                };

                tray.MouseUp += (s, e) =>
                {
                    if (e.Button == MouseButtons.Left || e.Button == MouseButtons.Right)
                        toggleDashboard();
                };

                tray.BalloonTipClicked += (s, e) =>
                {
                    if (!string.IsNullOrEmpty(foundUpdateVer))
                        runUpdateCheck(false);
                };

                watcher.Start();
                Application.Run();
            }
        }
    }
}
