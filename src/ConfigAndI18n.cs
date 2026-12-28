using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;

namespace AntigravityAutoCompact
{
    internal sealed class AppConfig
    {
        public string Language = "auto";
        public int ThresholdTokens = 200000;
        public int PollIntervalSec = 30;
        public int MinIdleSec = 25;
        public int CountdownSec = 5;
        public int CooldownSec = 900;
        public string CommandText = "/compact";
        public string SpeedMode = "fast";
        public bool ForceSendQueued = true;
        public bool RestorePreviousView = true;

        public static readonly string BaseDir = AppDomain.CurrentDomain.BaseDirectory;
        public static readonly string ConfigPath = Path.Combine(BaseDir, "config.json");
        public static readonly string LogPath = Path.Combine(BaseDir, "auto_compact.log");

        private static readonly string DefaultJson =
            "{\r\n" +
            "  \"language\": \"auto\",\r\n" +
            "  \"threshold_tokens\": 200000,\r\n" +
            "  \"poll_interval_sec\": 30,\r\n" +
            "  \"min_idle_sec\": 25,\r\n" +
            "  \"countdown_sec\": 5,\r\n" +
            "  \"cooldown_sec\": 900,\r\n" +
            "  \"command_text\": \"/compact\",\r\n" +
            "  \"speed_mode\": \"fast\",\r\n" +
            "  \"force_send_queued\": true,\r\n" +
            "  \"restore_previous_view\": true\r\n" +
            "}\r\n";

        public static void EnsureExists()
        {
            try
            {
                if (!File.Exists(ConfigPath))
                    File.WriteAllText(ConfigPath, DefaultJson, new UTF8Encoding(false));
            }
            catch { }
        }

        public static AppConfig Load()
        {
            var cfg = new AppConfig();
            try
            {
                if (!File.Exists(ConfigPath)) return cfg;
                string raw = File.ReadAllText(ConfigPath, Encoding.UTF8);
                var ser = new JavaScriptSerializer();
                var dict = ser.Deserialize<Dictionary<string, object>>(raw);
                if (dict == null) return cfg;

                cfg.Language = GetStr(dict, "language", cfg.Language);
                cfg.ThresholdTokens = Math.Max(10000, GetInt(dict, "threshold_tokens", cfg.ThresholdTokens));
                cfg.PollIntervalSec = Math.Max(5, GetInt(dict, "poll_interval_sec", cfg.PollIntervalSec));
                cfg.MinIdleSec = Math.Max(5, GetInt(dict, "min_idle_sec", cfg.MinIdleSec));
                cfg.CountdownSec = Math.Max(1, GetInt(dict, "countdown_sec", cfg.CountdownSec));
                cfg.CooldownSec = Math.Max(60, GetInt(dict, "cooldown_sec", cfg.CooldownSec));
                string cmd = GetStr(dict, "command_text", cfg.CommandText).Trim();
                cfg.CommandText = string.IsNullOrEmpty(cmd) ? "/compact" : cmd;
                string sm = GetStr(dict, "speed_mode", cfg.SpeedMode).Trim().ToLowerInvariant();
                cfg.SpeedMode = (sm == "visual") ? "visual" : "fast";
                cfg.ForceSendQueued = GetBool(dict, "force_send_queued", cfg.ForceSendQueued);
                cfg.RestorePreviousView = GetBool(dict, "restore_previous_view", cfg.RestorePreviousView);
            }
            catch { }
            return cfg;
        }

        public static void SetSpeedMode(string mode)
        {
            EnsureExists();
            try
            {
                string raw = File.ReadAllText(ConfigPath, Encoding.UTF8);
                if (System.Text.RegularExpressions.Regex.IsMatch(raw, "\"speed_mode\"\\s*:\\s*\"[^\"]+\""))
                    raw = System.Text.RegularExpressions.Regex.Replace(raw, "\"speed_mode\"\\s*:\\s*\"[^\"]+\"", "\"speed_mode\": \"" + mode + "\"");
                else
                    raw = raw.TrimEnd().TrimEnd('}') + ",\r\n  \"speed_mode\": \"" + mode + "\"\r\n}\r\n";
                File.WriteAllText(ConfigPath, raw, new UTF8Encoding(false));
            }
            catch { }
        }

        private static string GetStr(Dictionary<string, object> d, string k, string def)
        {
            object v;
            return (d.TryGetValue(k, out v) && v != null) ? v.ToString() : def;
        }

        private static int GetInt(Dictionary<string, object> d, string k, int def)
        {
            object v;
            if (!d.TryGetValue(k, out v) || v == null) return def;
            int n;
            return int.TryParse(v.ToString(), out n) ? n : def;
        }

        private static bool GetBool(Dictionary<string, object> d, string k, bool def)
        {
            object v;
            if (!d.TryGetValue(k, out v) || v == null) return def;
            if (v is bool) return (bool)v;
            bool b;
            return bool.TryParse(v.ToString(), out b) ? b : def;
        }
    }

    internal static class Logger
    {
        private static readonly object Sync = new object();

        public static void Log(string msg)
        {
            lock (Sync)
            {
                try
                {
                    string line = string.Format("[{0:yyyy-MM-dd HH:mm:ss}] {1}{2}", DateTime.Now, msg, Environment.NewLine);
                    File.AppendAllText(AppConfig.LogPath, line, new UTF8Encoding(false));
                }
                catch { }
            }
        }
    }

    internal static class I18n
    {
        public static string DetectLang(string pref)
        {
            if (pref == "en" || pref == "zh-CN" || pref == "zh-TW") return pref;
            string ui = CultureInfo.CurrentUICulture.Name.ToLowerInvariant();
            if (ui.StartsWith("zh-tw") || ui.StartsWith("zh-hk") || ui.StartsWith("zh-mo") || ui.Contains("hant"))
                return "zh-TW";
            if (ui.StartsWith("zh"))
                return "zh-CN";
            return "en";
        }

        public static Dictionary<string, string> Get(string lang)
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
                    { "popup_title", "即将自动压缩：{0}（{1}K）" },
                    { "popup_sub_restore", "{0} 秒后切过去发送 {1}，完成后自动切回原对话..." },
                    { "popup_sub_plain", "{0} 秒后切到 Antigravity 发送 {1}..." },
                    { "btn_cancel", "取消并暂停" },
                    { "btn_now", "立即执行" },
                    { "status_running", "正在执行压缩：{0}..." },
                    { "status_running_sub", "正在发送 {0} 并切回原对话，请稍候..." },
                    { "status_ok", "✓ 已触发压缩：{0}" },
                    { "status_ok_sub", "已完成（{0}），{1} 秒后自动关闭" },
                    { "status_skip", "已跳过：{0}" },
                    { "status_skip_sub", "{0}，{1} 秒后自动关闭" },
                    { "detail_sent", "已直接提交" },
                    { "detail_force", "已强制发送" },
                    { "detail_changed", "对话状态已变化" },
                    { "detail_unverified", "未确认提交，60 秒后自动重试" },
                    { "test_title", "测试线程（不会操作界面）" },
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
                    { "popup_title", "即將自動壓縮：{0}（{1}K）" },
                    { "popup_sub_restore", "{0} 秒後切換過去傳送 {1}，完成後自動切回原對話..." },
                    { "popup_sub_plain", "{0} 秒後切到 Antigravity 傳送 {1}..." },
                    { "btn_cancel", "取消並暫停" },
                    { "btn_now", "立即執行" },
                    { "status_running", "正在執行壓縮：{0}..." },
                    { "status_running_sub", "正在傳送 {0} 並切回原對話，請稍候..." },
                    { "status_ok", "✓ 已觸發壓縮：{0}" },
                    { "status_ok_sub", "已完成（{0}），{1} 秒後自動關閉" },
                    { "status_skip", "已略過：{0}" },
                    { "status_skip_sub", "{0}，{1} 秒後自動關閉" },
                    { "detail_sent", "已直接提交" },
                    { "detail_force", "已強制傳送" },
                    { "detail_changed", "對話狀態已變更" },
                    { "detail_unverified", "未確認提交，60 秒後自動重試" },
                    { "test_title", "測試執行緒（不會操作介面）" },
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
                { "popup_title", "Auto-compacting: {0} ({1}K)" },
                { "popup_sub_restore", "Sending {1} in {0}s, then restoring your previous view..." },
                { "popup_sub_plain", "Sending {1} in {0}s..." },
                { "btn_cancel", "Cancel & Pause" },
                { "btn_now", "Run Now" },
                { "status_running", "Compacting {0}..." },
                { "status_running_sub", "Sending {0} via UI Automation, please wait..." },
                { "status_ok", "✓ Compact sent: {0}" },
                { "status_ok_sub", "Done ({0}). Closing in {1}s..." },
                { "status_skip", "Skipped: {0}" },
                { "status_skip_sub", "{0}. Closing in {1}s..." },
                { "detail_sent", "submitted" },
                { "detail_force", "force-sent" },
                { "detail_changed", "thread state changed" },
                { "detail_unverified", "submission unverified, retrying in 60s" },
                { "test_title", "Test Thread (No UI Click)" },
            };
        }
    }
}
