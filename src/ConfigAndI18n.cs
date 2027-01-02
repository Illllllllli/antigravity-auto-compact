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
        public const string AppVersion = "2.7.1";
        public const string RepoLatestApi = "https://api.github.com/repos/Illllllllli/antigravity-auto-compact/releases/latest";
        public const string RepoReleasesUrl = "https://github.com/Illllllllli/antigravity-auto-compact/releases/latest";

        public string Language = "auto";
        public int ThresholdTokens = 200000;
        public int PollIntervalSec = 30;
        public int MinIdleSec = 25;
        public int CountdownSec = 5;
        public int CooldownSec = 900;
        public string CommandText = "/compact";
        public bool ForceSendQueued = true;
        public bool RestorePreviousView = true;
        public string SyncUrl = "";
        public string SyncToken = "";
        public string UsageSyncUrl = "";
        public string UsageSyncToken = "";
        public string CodexHome = "";
        public string DeviceId = "";
        public string DeviceName = "";
        public bool BridgeEnabled = true;
        public int BridgeMaxRounds = 6;
        public Dictionary<string, int> ThreadOverrides = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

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
            "  \"force_send_queued\": true,\r\n" +
            "  \"restore_previous_view\": true,\r\n" +
            "  \"sync_url\": \"\",\r\n" +
            "  \"sync_token\": \"\",\r\n" +
            "  \"usage_sync_url\": \"\",\r\n" +
            "  \"usage_sync_token\": \"\",\r\n" +
            "  \"codex_home\": \"\",\r\n" +
            "  \"device_name\": \"\",\r\n" +
            "  \"bridge_enabled\": true,\r\n" +
            "  \"bridge_max_rounds\": 6,\r\n" +
            "  \"thread_overrides\": {}\r\n" +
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
                cfg.ForceSendQueued = GetBool(dict, "force_send_queued", cfg.ForceSendQueued);
                cfg.RestorePreviousView = GetBool(dict, "restore_previous_view", cfg.RestorePreviousView);
                cfg.SyncUrl = GetStr(dict, "sync_url", cfg.SyncUrl).Trim();
                cfg.SyncToken = GetStr(dict, "sync_token", cfg.SyncToken).Trim();
                cfg.UsageSyncUrl = GetStr(dict, "usage_sync_url", cfg.UsageSyncUrl).Trim();
                cfg.UsageSyncToken = GetStr(dict, "usage_sync_token", cfg.UsageSyncToken).Trim();
                cfg.CodexHome = GetStr(dict, "codex_home", cfg.CodexHome).Trim();
                cfg.DeviceId = GetStr(dict, "device_id", cfg.DeviceId).Trim();
                cfg.DeviceName = GetStr(dict, "device_name", cfg.DeviceName).Trim();
                cfg.BridgeEnabled = GetBool(dict, "bridge_enabled", cfg.BridgeEnabled);
                cfg.BridgeMaxRounds = Math.Max(1, Math.Min(30, GetInt(dict, "bridge_max_rounds", cfg.BridgeMaxRounds)));

                object ovObj;
                if (dict.TryGetValue("thread_overrides", out ovObj) && ovObj != null)
                {
                    var ovDict = ovObj as Dictionary<string, object>;
                    if (ovDict != null)
                    {
                        foreach (var kv in ovDict)
                        {
                            if (string.IsNullOrEmpty(kv.Key) || kv.Value == null) continue;
                            int val;
                            if (int.TryParse(kv.Value.ToString(), out val))
                                cfg.ThreadOverrides[kv.Key.Trim()] = val <= 0 ? 0 : Math.Max(10000, val);
                        }
                    }
                }
            }
            catch { }
            return cfg;
        }

        public int GetEffectiveThreshold(string cid, string title)
        {
            if (ThreadOverrides != null && ThreadOverrides.Count > 0)
            {
                int val;
                if (!string.IsNullOrEmpty(cid))
                {
                    if (ThreadOverrides.TryGetValue(cid, out val)) return val;
                    if (cid.Length >= 8)
                    {
                        string shortId = cid.Substring(0, 8);
                        if (ThreadOverrides.TryGetValue(shortId, out val)) return val;
                    }
                }
                if (!string.IsNullOrEmpty(title) && ThreadOverrides.TryGetValue(title.Trim(), out val))
                    return val;
            }
            return ThresholdTokens;
        }

        public bool TryGetOverride(string cid, string title, out int value)
        {
            value = 0;
            if (ThreadOverrides == null || ThreadOverrides.Count == 0) return false;
            if (!string.IsNullOrEmpty(cid))
            {
                if (ThreadOverrides.TryGetValue(cid, out value)) return true;
                if (cid.Length >= 8 && ThreadOverrides.TryGetValue(cid.Substring(0, 8), out value)) return true;
            }
            if (!string.IsNullOrEmpty(title) && ThreadOverrides.TryGetValue(title.Trim(), out value))
                return true;
            return false;
        }

        private static string EscapeJsonStr(string s)
        {
            if (s == null) return "";
            return s.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\r", "\\r").Replace("\n", "\\n").Replace("\t", "\\t");
        }

        public static void Save(AppConfig cfg)
        {
            try
            {
                var sb = new StringBuilder();
                sb.Append("{\r\n");
                sb.AppendFormat("  \"language\": \"{0}\",\r\n", EscapeJsonStr(cfg.Language));
                sb.AppendFormat("  \"threshold_tokens\": {0},\r\n", cfg.ThresholdTokens);
                sb.AppendFormat("  \"poll_interval_sec\": {0},\r\n", cfg.PollIntervalSec);
                sb.AppendFormat("  \"min_idle_sec\": {0},\r\n", cfg.MinIdleSec);
                sb.AppendFormat("  \"countdown_sec\": {0},\r\n", cfg.CountdownSec);
                sb.AppendFormat("  \"cooldown_sec\": {0},\r\n", cfg.CooldownSec);
                sb.AppendFormat("  \"command_text\": \"{0}\",\r\n", EscapeJsonStr(cfg.CommandText));
                sb.AppendFormat("  \"force_send_queued\": {0},\r\n", cfg.ForceSendQueued ? "true" : "false");
                sb.AppendFormat("  \"restore_previous_view\": {0},\r\n", cfg.RestorePreviousView ? "true" : "false");
                sb.AppendFormat("  \"sync_url\": \"{0}\",\r\n", EscapeJsonStr(cfg.SyncUrl));
                sb.AppendFormat("  \"sync_token\": \"{0}\",\r\n", EscapeJsonStr(cfg.SyncToken));
                if (!string.IsNullOrEmpty(cfg.UsageSyncUrl))
                    sb.AppendFormat("  \"usage_sync_url\": \"{0}\",\r\n", EscapeJsonStr(cfg.UsageSyncUrl));
                if (!string.IsNullOrEmpty(cfg.UsageSyncToken))
                    sb.AppendFormat("  \"usage_sync_token\": \"{0}\",\r\n", EscapeJsonStr(cfg.UsageSyncToken));
                if (!string.IsNullOrEmpty(cfg.CodexHome))
                    sb.AppendFormat("  \"codex_home\": \"{0}\",\r\n", EscapeJsonStr(cfg.CodexHome));
                if (!string.IsNullOrEmpty(cfg.DeviceId))
                    sb.AppendFormat("  \"device_id\": \"{0}\",\r\n", EscapeJsonStr(cfg.DeviceId));
                if (!string.IsNullOrEmpty(cfg.DeviceName))
                    sb.AppendFormat("  \"device_name\": \"{0}\",\r\n", EscapeJsonStr(cfg.DeviceName));
                if (!cfg.BridgeEnabled)
                    sb.Append("  \"bridge_enabled\": false,\r\n");
                if (cfg.BridgeMaxRounds != 6)
                    sb.AppendFormat("  \"bridge_max_rounds\": {0},\r\n", cfg.BridgeMaxRounds);
                sb.Append("  \"thread_overrides\": {");
                if (cfg.ThreadOverrides != null && cfg.ThreadOverrides.Count > 0)
                {
                    sb.Append("\r\n");
                    int idx = 0;
                    foreach (var kv in cfg.ThreadOverrides)
                    {
                        idx++;
                        sb.AppendFormat("    \"{0}\": {1}{2}\r\n",
                            EscapeJsonStr(kv.Key), kv.Value, idx < cfg.ThreadOverrides.Count ? "," : "");
                    }
                    sb.Append("  }\r\n");
                }
                else
                {
                    sb.Append("}\r\n");
                }
                sb.Append("}\r\n");
                File.WriteAllText(ConfigPath, sb.ToString(), new UTF8Encoding(false));
            }
            catch { }
        }

        public static void SetThreadOverride(string cid, int? thresholdTokens)
        {
            EnsureExists();
            AppConfig cfg = Load();
            string shortId = (!string.IsNullOrEmpty(cid) && cid.Length >= 8) ? cid.Substring(0, 8).ToLowerInvariant() : cid;
            if (!string.IsNullOrEmpty(cid)) cfg.ThreadOverrides.Remove(cid);
            if (!string.IsNullOrEmpty(shortId)) cfg.ThreadOverrides.Remove(shortId);
            if (thresholdTokens.HasValue && !string.IsNullOrEmpty(shortId))
                cfg.ThreadOverrides[shortId] = thresholdTokens.Value <= 0 ? 0 : Math.Max(10000, thresholdTokens.Value);
            Save(cfg);
        }

        public string GetEffectiveDeviceId()
        {
            if (!string.IsNullOrEmpty(DeviceId)) return DeviceId.Trim();
            string seed = (Environment.MachineName ?? "pc") + "|" + (Environment.UserName ?? "user");
            uint h = 2166136261u;
            byte[] bytes = Encoding.UTF8.GetBytes(seed.ToLowerInvariant());
            for (int i = 0; i < bytes.Length; i++)
            {
                h ^= bytes[i];
                h *= 16777619u;
            }
            return "win-" + h.ToString("x8", CultureInfo.InvariantCulture);
        }

        public string GetEffectiveDeviceName()
        {
            if (!string.IsNullOrEmpty(DeviceName)) return DeviceName.Trim();
            return string.IsNullOrEmpty(Environment.MachineName) ? "This PC" : Environment.MachineName;
        }

        public string GetEffectiveCodexHome()
        {
            if (!string.IsNullOrEmpty(CodexHome))
                return Environment.ExpandEnvironmentVariables(CodexHome.Trim());

            string env = Environment.GetEnvironmentVariable("CODEX_HOME");
            if (string.IsNullOrEmpty(env))
                env = Environment.GetEnvironmentVariable("CODEX_HOME", EnvironmentVariableTarget.User);
            if (string.IsNullOrEmpty(env))
                env = Environment.GetEnvironmentVariable("CODEX_HOME", EnvironmentVariableTarget.Machine);
            if (!string.IsNullOrEmpty(env))
                return Environment.ExpandEnvironmentVariables(env.Trim());

            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".codex");
        }

        public string GetUsageSyncUrl()
        {
            string raw = !string.IsNullOrEmpty(UsageSyncUrl) ? UsageSyncUrl.Trim() : (SyncUrl ?? "").Trim();
            if (raw.Length == 0) return "";
            if (raw.Equals("off", StringComparison.OrdinalIgnoreCase) ||
                raw.Equals("none", StringComparison.OrdinalIgnoreCase) ||
                raw.Equals("disabled", StringComparison.OrdinalIgnoreCase))
                return "";
            string u = raw.TrimEnd('/');
            if (u.Length == 0) return "";
            if (u.EndsWith("/usage", StringComparison.OrdinalIgnoreCase)) return u;
            if (u.EndsWith("/push", StringComparison.OrdinalIgnoreCase))
                return u.Substring(0, u.Length - 5) + "/usage";
            if (u.EndsWith("/status", StringComparison.OrdinalIgnoreCase))
                return u.Substring(0, u.Length - 7) + "/usage";
            return u + "/usage";
        }

        public string GetUsageSyncToken()
        {
            if (!string.IsNullOrEmpty(UsageSyncToken)) return UsageSyncToken.Trim();
            return (SyncToken ?? "").Trim();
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

        private static double GetDouble(Dictionary<string, object> d, string k, double def)
        {
            object v;
            if (!d.TryGetValue(k, out v) || v == null) return def;
            double n;
            return double.TryParse(v.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out n) ? n : def;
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
                    { "threads_menu", "🎛  对话独立设置（阈值 / 禁用）" },
                    { "threads_empty", "（暂无近期活跃对话）" },
                    { "thread_default", "默认 ({0}K)" },
                    { "thread_disable", "🚫  关闭此对话自动压缩" },
                    { "thread_disabled_tag", "已关闭" },
                    { "test", "🔔  测试倒计时提醒弹窗" },
                    { "config", "⚙  打开配置 (config.json)" },
                    { "log", "📄  打开运行日志" },
                    { "autostart_on", "✓  开机自启（已开启）" },
                    { "autostart_off", "○  开机自启（未开启）" },
                    { "check_update", "🔄  检查更新 (v{0})" },
                    { "checking_update", "🔄  正在检查更新..." },
                    { "downloading_update", "⬇  正在下载更新 v{0}..." },
                    { "update_available_menu", "✨  发现新版本 v{0}（点此一键更新）" },
                    { "update_available_title", "发现新版本 v{0}" },
                    { "update_available_msg", "当前版本：v{0}\r\n最新版本：v{1}\r\n\r\n是否立即自动下载并重启更新？（配置文件会完整保留）" },
                    { "update_latest_msg", "当前已是最新版本 (v{0})。" },
                    { "update_err_msg", "检查更新失败，请检查网络连接。\r\n({0})" },
                    { "update_dl_err_msg", "自动下载更新失败：{0}\r\n\r\n是否改为打开浏览器手动下载？" },
                    { "update_balloon", "发现新版本 v{0}，右键托盘图标点击即可一键自动更新。" },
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
                    { "detail_draft", "检测到未发送草稿，已跳过本轮" },
                    { "detail_unverified", "未确认提交，60 秒后复检" },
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
                    { "threads_menu", "🎛  對話獨立設定（閾值 / 停用）" },
                    { "threads_empty", "（暫無近期活躍對話）" },
                    { "thread_default", "預設 ({0}K)" },
                    { "thread_disable", "🚫  關閉此對話自動壓縮" },
                    { "thread_disabled_tag", "已關閉" },
                    { "test", "🔔  測試倒數提醒彈窗" },
                    { "config", "⚙  開啟設定 (config.json)" },
                    { "log", "📄  開啟執行日誌" },
                    { "autostart_on", "✓  開機自動啟動（已開啟）" },
                    { "autostart_off", "○  開機自動啟動（未開啟）" },
                    { "check_update", "🔄  檢查更新 (v{0})" },
                    { "checking_update", "🔄  正在檢查更新..." },
                    { "downloading_update", "⬇  正在下載更新 v{0}..." },
                    { "update_available_menu", "✨  發現新版本 v{0}（點此一鍵更新）" },
                    { "update_available_title", "發現新版本 v{0}" },
                    { "update_available_msg", "目前版本：v{0}\r\n最新版本：v{1}\r\n\r\n是否立即自動下載並重啟更新？（設定檔會完整保留）" },
                    { "update_latest_msg", "目前已是最新版本 (v{0})。" },
                    { "update_err_msg", "檢查更新失敗，請檢查網路連線。\r\n({0})" },
                    { "update_dl_err_msg", "自動下載更新失敗：{0}\r\n\r\n是否改為開啟瀏覽器手動下載？" },
                    { "update_balloon", "發現新版本 v{0}，右鍵托盤圖示點擊即可一鍵自動更新。" },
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
                    { "detail_draft", "偵測到未傳送草稿，已略過本輪" },
                    { "detail_unverified", "未確認提交，60 秒後複檢" },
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
                { "threads_menu", "🎛  Per-Thread Thresholds / Disable" },
                { "threads_empty", "(No recent active threads)" },
                { "thread_default", "Default ({0}K)" },
                { "thread_disable", "🚫  Disable Auto-Compact" },
                { "thread_disabled_tag", "Disabled" },
                { "test", "🔔  Test Countdown Popup" },
                { "config", "⚙  Edit Config (config.json)" },
                { "log", "📄  Open Log" },
                { "autostart_on", "✓  Start with Windows (On)" },
                { "autostart_off", "○  Start with Windows (Off)" },
                { "check_update", "🔄  Check for Updates (v{0})" },
                { "checking_update", "🔄  Checking for updates..." },
                { "downloading_update", "⬇  Downloading update v{0}..." },
                { "update_available_menu", "✨  Update Available: v{0} (Click to Update)" },
                { "update_available_title", "Update Available: v{0}" },
                { "update_available_msg", "Current version: v{0}\r\nLatest version: v{1}\r\n\r\nDownload and restart to update automatically? (Your config.json will be preserved.)" },
                { "update_latest_msg", "You are already on the latest version (v{0})." },
                { "update_err_msg", "Failed to check for updates. Please check your network.\r\n({0})" },
                { "update_dl_err_msg", "Auto-download failed: {0}\r\n\r\nOpen the release page in your browser instead?" },
                { "update_balloon", "New version v{0} is available! Right-click the tray icon to auto-update." },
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
                { "detail_draft", "unsent draft detected, deferred 2m" },
                { "detail_unverified", "submission unverified, rechecking in 60s" },
                { "test_title", "Test Thread (No UI Click)" },
            };
        }
    }
}
