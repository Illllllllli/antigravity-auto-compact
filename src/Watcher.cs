using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace AntigravityAutoCompact
{
    internal sealed class TranscriptInfo
    {
        public int CtxTokens;
        public bool IsIdle;
        public bool IsCompacted;
        public double MtimeAgeSec;
    }

    internal sealed class CandidateItem
    {
        public int CtxTokens;
        public string Cid;
        public double MtimeAgeSec;
        public int EffectiveThreshold;
    }

    internal sealed class ThreadSnapshot
    {
        public string Cid;
        public string CidShort;
        public string Title;
        public string Project;
        public bool InSidebar;
        public bool IsIdle;
        public int CtxTokens;
        public double MtimeAgeSec;
    }

    internal sealed class WatcherService
    {
        private static readonly string BrainDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            ".gemini", "antigravity", "brain");

        private readonly Control _uiHost;
        private readonly Action _onStatusChanged;
        private readonly Dictionary<string, DateTime> _cooldownUntil = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);
        private readonly object _snapLock = new object();
        private readonly TokenStatsStore _statsStore = new TokenStatsStore();
        private readonly CodexStatsStore _codexStore = new CodexStatsStore();
        private readonly MultiDeviceUsageSync _multiSync = new MultiDeviceUsageSync();
        private UsageSummarySnapshot _localUsage = new UsageSummarySnapshot { ComputedAtLocal = DateTime.Now };
        private UsageSummarySnapshot _mergedUsage = new UsageSummarySnapshot { ComputedAtLocal = DateTime.Now };
        private List<ThreadSnapshot> _recentThreads = new List<ThreadSnapshot>();
        private Dictionary<string, SidebarInfo> _cachedSidebar = new Dictionary<string, SidebarInfo>(StringComparer.OrdinalIgnoreCase);
        private DateTime _lastTitleFetchUtc = DateTime.MinValue;

        private volatile bool _stopRequested;
        private volatile bool _paused;
        private int _refreshing;
        private int _syncingQuota;
        private Thread _thread;

        public void RefreshSnapshotsAsync()
        {
            if (Interlocked.CompareExchange(ref _refreshing, 1, 0) != 0) return;
            ThreadPool.QueueUserWorkItem(_ =>
            {
                try
                {
                    AppConfig cfg = AppConfig.Load();
                    var snapshots = new List<ThreadSnapshot>();
                    int maxCtxAll = 0;
                    int maxCtxSidebar = 0;
                    bool hasSidebar = false;
                    if (Directory.Exists(BrainDir))
                    {
                        foreach (string dir in Directory.GetDirectories(BrainDir))
                        {
                            string fp = Path.Combine(dir, ".system_generated", "logs", "transcript.jsonl");
                            if (!File.Exists(fp)) continue;
                            string cid = Path.GetFileName(dir).ToLowerInvariant();
                            var info = InspectTranscript(fp, cfg.MinIdleSec);
                            if (info == null) continue;

                            SidebarInfo sbInfo = null;
                            var sbMap = _cachedSidebar;
                            bool inSidebar = sbMap.TryGetValue(cid, out sbInfo) && sbInfo != null && !string.IsNullOrEmpty(sbInfo.Title);
                            string cachedTitle = inSidebar ? sbInfo.Title : null;
                            string cachedProject = (inSidebar && !string.IsNullOrEmpty(sbInfo.Project)) ? sbInfo.Project : "";
                            string cidShort = cid.Substring(0, Math.Min(8, cid.Length));
                            snapshots.Add(new ThreadSnapshot
                            {
                                Cid = cid,
                                CidShort = cidShort,
                                Title = inSidebar ? cachedTitle : cidShort,
                                Project = cachedProject,
                                InSidebar = inSidebar,
                                IsIdle = info.IsIdle,
                                CtxTokens = info.CtxTokens,
                                MtimeAgeSec = info.MtimeAgeSec
                            });
                            if (inSidebar) hasSidebar = true;
                            int effThresh = cfg.GetEffectiveThreshold(cid, cachedTitle);
                            if (effThresh > 0)
                            {
                                if (info.CtxTokens > maxCtxAll) maxCtxAll = info.CtxTokens;
                                if (inSidebar && info.CtxTokens > maxCtxSidebar) maxCtxSidebar = info.CtxTokens;
                            }
                        }
                    }
                    snapshots.Sort((a, b) => b.CtxTokens.CompareTo(a.CtxTokens));
                    lock (_snapLock)
                        _recentThreads = snapshots;
                    MaxCtxK = (hasSidebar ? maxCtxSidebar : maxCtxAll) / 1000;
                    LastScan = DateTime.Now.ToString("HH:mm:ss");
                    RefreshAllUsage(cfg, false);
                    NotifyStatus();
                }
                catch { }
                finally
                {
                    Interlocked.Exchange(ref _refreshing, 0);
                }
            });
        }

        public List<ThreadSnapshot> GetRecentThreads()
        {
            lock (_snapLock)
                return new List<ThreadSnapshot>(_recentThreads);
        }

        public UsageSummarySnapshot GetUsageSummary()
        {
            lock (_snapLock)
                return _mergedUsage;
        }

        private UsageSummarySnapshot BuildLocalUsage(AppConfig cfg)
        {
            var agSnap = _statsStore.Refresh(BrainDir, _cachedSidebar);
            DateTime codexOffAt;
            string codexPlan, codexAuth, codexHome;
            _codexStore.Refresh(cfg.GetEffectiveCodexHome());
            var codexPool = _codexStore.GetLatest(out codexOffAt, out codexPlan, out codexAuth, out codexHome);
            agSnap.Codex = codexPool;
            agSnap.CodexOfficialFetchedAtUtc = codexOffAt;
            agSnap.CodexPlanName = codexPlan;
            agSnap.CodexAuthMode = codexAuth;
            agSnap.CodexHome = codexHome;
            return agSnap;
        }

        private void RebuildMergedFromLocal(AppConfig cfg)
        {
            UsageSummarySnapshot local;
            lock (_snapLock)
                local = _localUsage;
            var merged = _multiSync.MergeSnapshot(cfg, local);
            lock (_snapLock)
                _mergedUsage = merged;
        }

        private void RefreshAllUsage(AppConfig cfg, bool forceCloudPush)
        {
            var local = BuildLocalUsage(cfg);
            var merged = _multiSync.MergeSnapshot(cfg, local);
            lock (_snapLock)
            {
                _localUsage = local;
                _mergedUsage = merged;
            }
            _multiSync.SyncIfNeededAsync(cfg, local, forceCloudPush, () =>
            {
                try { RebuildMergedFromLocal(AppConfig.Load()); } catch { }
            });
        }

        public void RefreshCloudUsageAsync(bool force, Action onDone)
        {
            ThreadPool.QueueUserWorkItem(_ =>
            {
                try
                {
                    AppConfig cfg = AppConfig.Load();
                    var local = BuildLocalUsage(cfg);
                    var merged = _multiSync.MergeSnapshot(cfg, local);
                    lock (_snapLock)
                    {
                        _localUsage = local;
                        _mergedUsage = merged;
                    }
                    if (force)
                    {
                        _multiSync.SyncIfNeededAsync(cfg, local, true, () =>
                        {
                            try { RebuildMergedFromLocal(AppConfig.Load()); } catch { }
                            if (onDone != null)
                            {
                                try
                                {
                                    if (_uiHost != null && !_uiHost.IsDisposed && _uiHost.IsHandleCreated)
                                        _uiHost.BeginInvoke(onDone);
                                }
                                catch { }
                            }
                        });
                    }
                    else
                    {
                        _multiSync.FetchRemoteAsync(cfg, false, () =>
                        {
                            try { RebuildMergedFromLocal(AppConfig.Load()); } catch { }
                            if (onDone != null)
                            {
                                try
                                {
                                    if (_uiHost != null && !_uiHost.IsDisposed && _uiHost.IsHandleCreated)
                                        _uiHost.BeginInvoke(onDone);
                                }
                                catch { }
                            }
                        });
                    }
                }
                catch { }
                finally
                {
                    if (onDone != null)
                    {
                        try
                        {
                            if (_uiHost != null && !_uiHost.IsDisposed && _uiHost.IsHandleCreated)
                                _uiHost.BeginInvoke(onDone);
                        }
                        catch { }
                    }
                }
            });
        }

        public bool IsSyncingQuota
        {
            get { return _syncingQuota != 0; }
        }

        private bool ShouldPiggybackOfficialQuota()
        {
            if (_syncingQuota != 0) return false;
            var off = _statsStore.GetOfficialQuota();
            if (off == null || !off.HasAnyData) return true;
            DateTime nowUtc = DateTime.UtcNow;
            if ((nowUtc - off.FetchedAtUtc).TotalSeconds >= 300) return true;
            if (off.Gemini.Win5h.HasResetTime && off.Gemini.Win5h.ResetsAtUtc <= nowUtc) return true;
            if (off.Gemini.Weekly.HasResetTime && off.Gemini.Weekly.ResetsAtUtc <= nowUtc) return true;
            if (off.ClaudeGpt.Win5h.HasResetTime && off.ClaudeGpt.Win5h.ResetsAtUtc <= nowUtc) return true;
            if (off.ClaudeGpt.Weekly.HasResetTime && off.ClaudeGpt.Weekly.ResetsAtUtc <= nowUtc) return true;
            return false;
        }

        private void ApplyPiggybackedOfficialQuota(OfficialQuotaSnapshot res, AppConfig cfg)
        {
            if (res == null || !res.HasAnyData) return;
            try
            {
                _statsStore.SetOfficialQuota(res, BrainDir, _cachedSidebar);
                RefreshAllUsage(cfg, true);
                Logger.Log(string.Format(
                    "Official quota synced (on compact): plan='{0}' | Gemini 5h={1:F0}%rem 7d={2:F0}%rem | Claude/GPT 5h={3:F0}%rem 7d={4:F0}%rem",
                    res.PlanName ?? "",
                    res.Gemini.Win5h.HasData ? res.Gemini.Win5h.RemainingPct : -1,
                    res.Gemini.Weekly.HasData ? res.Gemini.Weekly.RemainingPct : -1,
                    res.ClaudeGpt.Win5h.HasData ? res.ClaudeGpt.Win5h.RemainingPct : -1,
                    res.ClaudeGpt.Weekly.HasData ? res.ClaudeGpt.Weekly.RemainingPct : -1));
            }
            catch { }
        }

        public void SyncOfficialQuotaAsync(Action<OfficialQuotaSnapshot> onComplete)
        {
            if (Interlocked.CompareExchange(ref _syncingQuota, 1, 0) != 0) return;
            ThreadPool.QueueUserWorkItem(_ =>
            {
                OfficialQuotaSnapshot res = null;
                try
                {
                    res = UiaEngine.ReadOfficialQuotaOnSta();
                    if (res != null && res.HasAnyData)
                    {
                        _statsStore.SetOfficialQuota(res, BrainDir, _cachedSidebar);
                        RefreshAllUsage(AppConfig.Load(), true);
                        Logger.Log(string.Format(
                            "Official quota synced: plan='{0}' | Gemini 5h={1:F0}%rem 7d={2:F0}%rem | Claude/GPT 5h={3:F0}%rem 7d={4:F0}%rem",
                            res.PlanName ?? "",
                            res.Gemini.Win5h.HasData ? res.Gemini.Win5h.RemainingPct : -1,
                            res.Gemini.Weekly.HasData ? res.Gemini.Weekly.RemainingPct : -1,
                            res.ClaudeGpt.Win5h.HasData ? res.ClaudeGpt.Win5h.RemainingPct : -1,
                            res.ClaudeGpt.Weekly.HasData ? res.ClaudeGpt.Weekly.RemainingPct : -1));
                    }
                    else
                    {
                        Logger.Log("Official quota sync failed: " + (res != null ? res.ErrorMessage : "null"));
                    }
                }
                catch (Exception ex)
                {
                    res = new OfficialQuotaSnapshot { ErrorMessage = ex.Message };
                    Logger.Log("Official quota sync error: " + ex.Message);
                }
                finally
                {
                    Interlocked.Exchange(ref _syncingQuota, 0);
                    if (onComplete != null)
                    {
                        try
                        {
                            if (_uiHost != null && !_uiHost.IsDisposed && _uiHost.IsHandleCreated)
                                _uiHost.BeginInvoke((Action)(() => onComplete(res)));
                        }
                        catch { }
                    }
                }
            });
        }

        public bool IsPaused
        {
            get { return _paused; }
            set
            {
                _paused = value;
                NotifyStatus();
            }
        }

        public int MaxCtxK { get; private set; }
        public int CompactedCount { get; private set; }
        public string LastScan { get; private set; }

        public WatcherService(Control uiHost, Action onStatusChanged)
        {
            _uiHost = uiHost;
            _onStatusChanged = onStatusChanged;
            LastScan = "";
        }

        public void Start()
        {
            _stopRequested = false;
            _thread = new Thread(RunLoop) { IsBackground = true };
            _thread.Start();
        }

        public void Stop()
        {
            _stopRequested = true;
        }

        private void NotifyStatus()
        {
            try
            {
                if (_uiHost != null && !_uiHost.IsDisposed && _uiHost.IsHandleCreated)
                    _uiHost.BeginInvoke(_onStatusChanged);
            }
            catch { }
        }

        public static TranscriptInfo InspectTranscript(string fp, int minIdleSec)
        {
            try
            {
                var fi = new FileInfo(fp);
                if (!fi.Exists) return null;
                double mtimeAge = (DateTime.UtcNow - fi.LastWriteTimeUtc).TotalSeconds;
                if (mtimeAge > 12 * 3600) return null;

                string raw;
                using (var fs = new FileStream(fp, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                {
                    if (fs.Length > 131072)
                    {
                        fs.Seek(-131072, SeekOrigin.End);
                        // Skip partial first line
                        int b;
                        while ((b = fs.ReadByte()) != -1 && b != '\n') { }
                    }
                    using (var sr = new StreamReader(fs, Encoding.UTF8, true))
                        raw = sr.ReadToEnd();
                }

                string[] rawLines = raw.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
                if (rawLines.Length == 0) return null;

                var ser = new JavaScriptSerializer { MaxJsonLength = 8 * 1024 * 1024 };
                Dictionary<string, object> lastObj = null;
                int lastCtx = 0;
                bool isCompacted = false;

                for (int i = rawLines.Length - 1; i >= 0; i--)
                {
                    string ln = rawLines[i].Trim();
                    if (ln.Length == 0) continue;
                    Dictionary<string, object> obj = null;
                    try { obj = ser.Deserialize<Dictionary<string, object>>(ln); }
                    catch { continue; }
                    if (obj == null) continue;

                    if (lastObj == null) lastObj = obj;

                    object typeVal;
                    string typeStr = obj.TryGetValue("type", out typeVal) ? (typeVal as string) : null;
                    if (lastCtx == 0)
                    {
                        if ("PLANNER_RESPONSE".Equals(typeStr))
                        {
                            int inp = GetJsonInt(obj, "input_tokens");
                            int ca = GetJsonInt(obj, "cache_read_tokens");
                            if (inp + ca > 0) lastCtx = inp + ca;
                        }
                        else if ("CHECKPOINT".Equals(typeStr))
                        {
                            // Compaction checkpoint is newer than any prior PLANNER_RESPONSE:
                            // use the compacted summary token size instead of stale pre-compaction context.
                            int cpOut = GetJsonInt(obj, "output_tokens");
                            if (cpOut <= 0)
                            {
                                object contentObj;
                                if (obj.TryGetValue("content", out contentObj) && contentObj != null)
                                    cpOut = contentObj.ToString().Length / 4;
                            }
                            lastCtx = Math.Max(1000, cpOut);
                            isCompacted = true;
                        }
                    }

                    if (lastObj != null && lastCtx > 0) break;
                }

                if (lastObj == null || lastCtx == 0) return null;

                object lastType, lastStatus, toolCalls;
                bool hasTools = false;
                if (lastObj.TryGetValue("tool_calls", out toolCalls) && toolCalls != null)
                {
                    var arr = toolCalls as object[];
                    if (arr != null && arr.Length > 0) hasTools = true;
                    var list = toolCalls as System.Collections.ICollection;
                    if (list != null && list.Count > 0) hasTools = true;
                }

                bool isIdle =
                    lastObj.TryGetValue("type", out lastType) && "PLANNER_RESPONSE".Equals(lastType as string) &&
                    lastObj.TryGetValue("status", out lastStatus) && "DONE".Equals(lastStatus as string) &&
                    !hasTools &&
                    mtimeAge >= minIdleSec;

                return new TranscriptInfo
                {
                    CtxTokens = lastCtx,
                    IsIdle = isIdle,
                    IsCompacted = isCompacted,
                    MtimeAgeSec = mtimeAge
                };
            }
            catch
            {
                return null;
            }
        }

        private static int GetJsonInt(Dictionary<string, object> obj, string key)
        {
            object v;
            if (!obj.TryGetValue(key, out v) || v == null) return 0;
            int n;
            return int.TryParse(v.ToString(), out n) ? n : 0;
        }

        private void PushSyncSnapshotAsync(AppConfig cfg, List<ThreadSnapshot> snapshots, bool forceSync = false)
        {
            if (string.IsNullOrEmpty(cfg.SyncUrl)) return;
            string url = cfg.SyncUrl;
            string token = cfg.SyncToken ?? "";
            bool paused = _paused;
            int maxCtxK = MaxCtxK;
            int compacted = CompactedCount;
            int defThresh = cfg.ThresholdTokens;

            // Only push sidebar conversations (fallback to all if sidebar not yet cached)
            var toSend = new List<ThreadSnapshot>();
            foreach (var s in snapshots)
                if (s.InSidebar) toSend.Add(s);
            if (toSend.Count == 0) toSend = snapshots;

            var threadList = new List<Dictionary<string, object>>();
            int limit = Math.Min(20, toSend.Count);
            for (int i = 0; i < limit; i++)
            {
                var s = toSend[i];
                int ov;
                bool hasOv = cfg.TryGetOverride(s.Cid, s.Title, out ov);
                bool disabled = hasOv && ov <= 0;
                int eff = disabled ? defThresh : (hasOv ? ov : defThresh);
                threadList.Add(new Dictionary<string, object>
                {
                    { "cid", s.CidShort },
                    { "title", s.Title },
                    { "project", s.Project ?? "" },
                    { "ctx_k", s.CtxTokens / 1000 },
                    { "threshold_k", eff / 1000 },
                    { "disabled", disabled },
                    { "idle", s.IsIdle }
                });
            }

            var usageSnap = GetUsageSummary();
            var usageDict = new Dictionary<string, object>
            {
                { "plan", usageSnap.PlanName ?? "" },
                { "devices", usageSnap.ConnectedDevices },
                { "gemini_5h_in", usageSnap.Gemini.Win5h.InputTokens },
                { "gemini_5h_out", usageSnap.Gemini.Win5h.OutputTokens },
                { "gemini_5h_rem_pct", usageSnap.Gemini.Win5h.HasOfficialQuota ? (object)Math.Round(usageSnap.Gemini.Win5h.OfficialRemainingPct, 1) : null },
                { "gemini_7d_in", usageSnap.Gemini.Win7d.InputTokens },
                { "gemini_7d_out", usageSnap.Gemini.Win7d.OutputTokens },
                { "gemini_7d_rem_pct", usageSnap.Gemini.Win7d.HasOfficialQuota ? (object)Math.Round(usageSnap.Gemini.Win7d.OfficialRemainingPct, 1) : null },
                { "claude_5h_rem_pct", usageSnap.ClaudeGpt.Win5h.HasOfficialQuota ? (object)Math.Round(usageSnap.ClaudeGpt.Win5h.OfficialRemainingPct, 1) : null },
                { "claude_7d_rem_pct", usageSnap.ClaudeGpt.Win7d.HasOfficialQuota ? (object)Math.Round(usageSnap.ClaudeGpt.Win7d.OfficialRemainingPct, 1) : null },
                { "codex_5h_rem_pct", usageSnap.Codex.Win5h.HasOfficialQuota ? (object)Math.Round(usageSnap.Codex.Win5h.OfficialRemainingPct, 1) : null },
                { "codex_7d_rem_pct", usageSnap.Codex.Win7d.HasOfficialQuota ? (object)Math.Round(usageSnap.Codex.Win7d.OfficialRemainingPct, 1) : null }
            };

            var payload = new Dictionary<string, object>
            {
                { "version", AppConfig.AppVersion },
                { "device_name", cfg.GetEffectiveDeviceName() },
                { "updated_at", DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ") },
                { "paused", paused },
                { "max_ctx_k", maxCtxK },
                { "compacted_count", compacted },
                { "default_threshold_k", defThresh / 1000 },
                { "usage", usageDict },
                { "threads", threadList }
            };
            if (forceSync) payload["force"] = true;

            string json;
            try { json = new JavaScriptSerializer().Serialize(payload); }
            catch { return; }

            ThreadPool.QueueUserWorkItem(_ =>
            {
                try
                {
                    ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072 | SecurityProtocolType.Tls;
                    var req = (HttpWebRequest)WebRequest.Create(url);
                    req.Method = "POST";
                    req.ContentType = "application/json; charset=utf-8";
                    req.UserAgent = "AntigravityAutoCompact/" + AppConfig.AppVersion;
                    req.Timeout = 6000;
                    req.ReadWriteTimeout = 6000;
                    if (!string.IsNullOrEmpty(token))
                        req.Headers["Authorization"] = "Bearer " + token;
                    byte[] bytes = Encoding.UTF8.GetBytes(json);
                    req.ContentLength = bytes.Length;
                    using (var st = req.GetRequestStream())
                        st.Write(bytes, 0, bytes.Length);
                    using (var resp = (HttpWebResponse)req.GetResponse())
                    {
                        // Drain cleanly
                    }
                }
                catch { }
            });
        }

        private void SleepInterruptible(int seconds)
        {
            for (int i = 0; i < seconds * 5 && !_stopRequested; i++)
            {
                try
                {
                    if (BridgeEngine.HasPendingInbox())
                        BridgeEngine.ProcessPendingInbox(AppConfig.Load());
                }
                catch { }
                Thread.Sleep(200);
            }
        }

        private void RunLoop()
        {
            AppConfig initCfg = AppConfig.Load();
            string initLang = I18n.DetectLang(initCfg.Language);
            Logger.Log(string.Format(
                "Watcher started (v{5} native C#) | lang={0} | threshold={1}K | interval={2}s | countdown={3}s | cmd='{4}'",
                initLang, initCfg.ThresholdTokens / 1000, initCfg.PollIntervalSec, initCfg.CountdownSec, initCfg.CommandText, AppConfig.AppVersion));

            bool firstSync = true;
            while (!_stopRequested)
            {
                AppConfig cfg = AppConfig.Load();
                string lang = I18n.DetectLang(cfg.Language);
                var tr = I18n.Get(lang);

                try
                {
                    if (_paused)
                    {
                        RefreshSnapshotsAsync();
                        SleepInterruptible(5);
                        continue;
                    }

                    DateTime now = DateTime.UtcNow;
                    var candidates = new List<CandidateItem>();
                    var snapshots = new List<ThreadSnapshot>();
                    int maxCtxAll = 0;
                    int maxCtxSidebar = 0;
                    bool hasSidebar = false;

                    if ((now - _lastTitleFetchUtc).TotalSeconds >= 90)
                    {
                        var freshSidebar = UiaEngine.GetSidebarInfoMap();
                        if (freshSidebar.Count > 0)
                        {
                            _cachedSidebar = freshSidebar;
                            _lastTitleFetchUtc = now;
                        }
                    }

                    if (Directory.Exists(BrainDir))
                    {
                        foreach (string dir in Directory.GetDirectories(BrainDir))
                        {
                            string fp = Path.Combine(dir, ".system_generated", "logs", "transcript.jsonl");
                            if (!File.Exists(fp)) continue;

                            string cid = Path.GetFileName(dir).ToLowerInvariant();
                            var info = InspectTranscript(fp, cfg.MinIdleSec);
                            if (info == null) continue;

                            SidebarInfo sbInfo = null;
                            bool inSidebar = _cachedSidebar.TryGetValue(cid, out sbInfo) && sbInfo != null && !string.IsNullOrEmpty(sbInfo.Title);
                            string cachedTitle = inSidebar ? sbInfo.Title : null;
                            string cachedProject = (inSidebar && !string.IsNullOrEmpty(sbInfo.Project)) ? sbInfo.Project : "";
                            string cidShort = cid.Substring(0, Math.Min(8, cid.Length));
                            snapshots.Add(new ThreadSnapshot
                            {
                                Cid = cid,
                                CidShort = cidShort,
                                Title = inSidebar ? cachedTitle : cidShort,
                                Project = cachedProject,
                                InSidebar = inSidebar,
                                IsIdle = info.IsIdle,
                                CtxTokens = info.CtxTokens,
                                MtimeAgeSec = info.MtimeAgeSec
                            });
                            if (inSidebar) hasSidebar = true;

                            int effThresh = cfg.GetEffectiveThreshold(cid, cachedTitle);
                            if (effThresh <= 0) continue; // disabled for this conversation

                            if (info.CtxTokens > maxCtxAll) maxCtxAll = info.CtxTokens;
                            if (inSidebar && info.CtxTokens > maxCtxSidebar) maxCtxSidebar = info.CtxTokens;

                            DateTime until;
                            if (_cooldownUntil.TryGetValue(cid, out until) && until > now) continue;

                            if (info.CtxTokens >= effThresh && info.IsIdle)
                            {
                                candidates.Add(new CandidateItem
                                {
                                    CtxTokens = info.CtxTokens,
                                    Cid = cid,
                                    MtimeAgeSec = info.MtimeAgeSec,
                                    EffectiveThreshold = effThresh
                                });
                            }
                        }
                    }

                    snapshots.Sort((a, b) => b.CtxTokens.CompareTo(a.CtxTokens));
                    lock (_snapLock)
                        _recentThreads = snapshots;

                    MaxCtxK = (hasSidebar ? maxCtxSidebar : maxCtxAll) / 1000;
                    LastScan = DateTime.Now.ToString("HH:mm:ss");
                    RefreshAllUsage(cfg, firstSync);
                    NotifyStatus();
                    PushSyncSnapshotAsync(cfg, snapshots, firstSync);
                    firstSync = false;

                    if (candidates.Count > 0)
                    {
                        var sidebar = UiaEngine.GetSidebarInfoMap();
                        if (sidebar.Count > 0)
                        {
                            _cachedSidebar = sidebar;
                            _lastTitleFetchUtc = DateTime.UtcNow;
                        }
                        candidates.Sort((a, b) => b.CtxTokens.CompareTo(a.CtxTokens));
                        var compactedCids = new List<string>();

                        foreach (var cand in candidates)
                        {
                            if (_stopRequested || _paused) break;
                            SidebarInfo sbInfo;
                            if (!sidebar.TryGetValue(cand.Cid, out sbInfo) || sbInfo == null) continue;
                            string title = sbInfo.Title;

                            int effThresh = cfg.GetEffectiveThreshold(cand.Cid, title);
                            if (effThresh <= 0 || cand.CtxTokens < effThresh) continue;

                            string cidShort = cand.Cid.Substring(0, Math.Min(8, cand.Cid.Length));
                            if (UiaEngine.HasDraftInActiveConversation(cand.Cid))
                            {
                                Logger.Log(string.Format("Skipped (unsent draft in active input): {0} ({1}), deferring 120s", title, cidShort));
                                _cooldownUntil[cand.Cid] = DateTime.UtcNow.AddSeconds(120);
                                continue;
                            }

                            Logger.Log(string.Format("Candidate: {0} ({1}) ctx={2}K thresh={3}K idle={4:F0}s",
                                title, cidShort, cand.CtxTokens / 1000, effThresh / 1000, cand.MtimeAgeSec));

                            string targetCid = cand.Cid;
                            string targetTitle = title;
                            int targetThresh = effThresh;

                            Func<CompactExecResult> execFn = () =>
                            {
                                string fp = Path.Combine(BrainDir, targetCid, ".system_generated", "logs", "transcript.jsonl");
                                var recheck = InspectTranscript(fp, cfg.MinIdleSec);
                                if (recheck == null || !recheck.IsIdle || recheck.CtxTokens < targetThresh)
                                {
                                    Logger.Log(string.Format("Skipped after recheck (state changed): {0} ({1})", targetTitle, cidShort));
                                    return new CompactExecResult { Ok = false, Detail = tr["detail_changed"], Tag = "SKIP:CHANGED" };
                                }

                                bool wantQuota = ShouldPiggybackOfficialQuota();
                                OfficialQuotaSnapshot piggyQuota;
                                string outTag = UiaEngine.RunCompactOnSta(
                                    targetCid,
                                    cfg.CommandText,
                                    cfg.ForceSendQueued,
                                    cfg.RestorePreviousView,
                                    fp,
                                    wantQuota,
                                    out piggyQuota);

                                Logger.Log(string.Format("Compact result for {0} ({1}): out='{2}'", targetTitle, cidShort, outTag));
                                if (piggyQuota != null && piggyQuota.HasAnyData)
                                    ApplyPiggybackedOfficialQuota(piggyQuota, cfg);
                                if (outTag.StartsWith("OK:FORCE_SENT"))
                                    return new CompactExecResult { Ok = true, Detail = tr["detail_force"], Tag = outTag };
                                if (outTag.StartsWith("OK:SENT"))
                                    return new CompactExecResult { Ok = true, Detail = tr["detail_sent"], Tag = outTag };
                                if (outTag.StartsWith("SKIP:DRAFT_PRESENT"))
                                    return new CompactExecResult { Ok = false, Detail = tr["detail_draft"], Tag = "SKIP:DRAFT_PRESENT" };
                                if (outTag.StartsWith("WARN:UNVERIFIED") || outTag.StartsWith("WARN:NO_TRANSCRIPT_GROWTH"))
                                    return new CompactExecResult { Ok = false, Detail = tr["detail_unverified"], Tag = outTag };
                                return new CompactExecResult { Ok = false, Detail = outTag, Tag = outTag };
                            };

                            bool cancelled = false;
                            CompactExecResult execRes = null;

                            // Show popup modally on UI thread
                            _uiHost.Invoke((Action)(() =>
                            {
                                using (var popup = new PopupForm(
                                    targetTitle,
                                    cand.CtxTokens,
                                    cfg.CountdownSec,
                                    cfg.CommandText,
                                    cfg.RestorePreviousView,
                                    tr,
                                    execFn))
                                {
                                    popup.ShowDialog();
                                    cancelled = popup.Cancelled;
                                    execRes = popup.ExecResult;
                                }
                            }));

                            if (cancelled)
                            {
                                Logger.Log(string.Format("Cancelled by user: {0} ({1}), entering paused state", targetTitle, cidShort));
                                _paused = true;
                                NotifyStatus();
                                break;
                            }

                            string tag = (execRes != null && execRes.Tag != null) ? execRes.Tag : "";
                            if (tag.StartsWith("OK:SENT") || tag.StartsWith("OK:FORCE_SENT"))
                            {
                                CompactedCount++;
                                compactedCids.Add(cand.Cid);
                                _cooldownUntil[cand.Cid] = DateTime.UtcNow.AddSeconds(cfg.CooldownSec);
                                NotifyStatus();
                            }
                            else if (tag == "SKIP:DRAFT_PRESENT")
                            {
                                _cooldownUntil[cand.Cid] = DateTime.UtcNow.AddSeconds(120);
                            }
                            else if (tag.StartsWith("WARN:UNVERIFIED") || tag.StartsWith("WARN:NO_TRANSCRIPT_GROWTH"))
                            {
                                _cooldownUntil[cand.Cid] = DateTime.UtcNow.AddSeconds(60);
                            }
                            else if (tag.StartsWith("SKIP:NOT_FOREGROUND") || tag.StartsWith("SKIP:LOST_FOCUS"))
                            {
                                _cooldownUntil[cand.Cid] = DateTime.UtcNow.AddSeconds(60);
                            }
                            else if (tag != "SKIP:CHANGED")
                            {
                                _cooldownUntil[cand.Cid] = DateTime.UtcNow.AddSeconds(180);
                            }

                            SleepInterruptible(2);
                        }

                        if (compactedCids.Count > 0 && !_stopRequested)
                        {
                            // Wait briefly for Antigravity to write CHECKPOINT entries, then refresh UI & push immediately
                            for (int attempt = 0; attempt < 12 && !_stopRequested; attempt++)
                            {
                                bool allCheckpointed = true;
                                foreach (string c in compactedCids)
                                {
                                    string cfp = Path.Combine(BrainDir, c, ".system_generated", "logs", "transcript.jsonl");
                                    var ci = InspectTranscript(cfp, cfg.MinIdleSec);
                                    if (ci == null || !ci.IsCompacted)
                                    {
                                        allCheckpointed = false;
                                        break;
                                    }
                                }
                                if (allCheckpointed) break;
                                for (int s = 0; s < 3 && !_stopRequested; s++)
                                    Thread.Sleep(500);
                            }

                            var postSnaps = new List<ThreadSnapshot>();
                            int postMaxAll = 0;
                            int postMaxSb = 0;
                            bool postHasSb = false;
                            if (Directory.Exists(BrainDir))
                            {
                                foreach (string dir in Directory.GetDirectories(BrainDir))
                                {
                                    string fp = Path.Combine(dir, ".system_generated", "logs", "transcript.jsonl");
                                    if (!File.Exists(fp)) continue;
                                    string cid = Path.GetFileName(dir).ToLowerInvariant();
                                    var info = InspectTranscript(fp, cfg.MinIdleSec);
                                    if (info == null) continue;
                                    SidebarInfo sbInfo = null;
                                    bool inSb = _cachedSidebar.TryGetValue(cid, out sbInfo) && sbInfo != null && !string.IsNullOrEmpty(sbInfo.Title);
                                    string cTitle = inSb ? sbInfo.Title : null;
                                    string cProj = (inSb && !string.IsNullOrEmpty(sbInfo.Project)) ? sbInfo.Project : "";
                                    string cShort = cid.Substring(0, Math.Min(8, cid.Length));
                                    postSnaps.Add(new ThreadSnapshot
                                    {
                                        Cid = cid,
                                        CidShort = cShort,
                                        Title = inSb ? cTitle : cShort,
                                        Project = cProj,
                                        InSidebar = inSb,
                                        IsIdle = info.IsIdle,
                                        CtxTokens = info.CtxTokens,
                                        MtimeAgeSec = info.MtimeAgeSec
                                    });
                                    if (inSb) postHasSb = true;
                                    int effT = cfg.GetEffectiveThreshold(cid, cTitle);
                                    if (effT > 0)
                                    {
                                        if (info.CtxTokens > postMaxAll) postMaxAll = info.CtxTokens;
                                        if (inSb && info.CtxTokens > postMaxSb) postMaxSb = info.CtxTokens;
                                    }
                                }
                            }
                            postSnaps.Sort((a, b) => b.CtxTokens.CompareTo(a.CtxTokens));
                            lock (_snapLock)
                                _recentThreads = postSnaps;
                            MaxCtxK = (postHasSb ? postMaxSb : postMaxAll) / 1000;
                            LastScan = DateTime.Now.ToString("HH:mm:ss");
                            RefreshAllUsage(cfg, true);
                            NotifyStatus();
                            PushSyncSnapshotAsync(cfg, postSnaps, true);
                        }
                    }
                }
                catch (Exception ex)
                {
                    Logger.Log("Loop error: " + ex.Message);
                }

                SleepInterruptible(cfg.PollIntervalSec);
            }
        }
    }
}
