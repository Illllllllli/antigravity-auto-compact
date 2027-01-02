using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

namespace AntigravityAutoCompact
{
    internal sealed class MultiDeviceUsageSync
    {
        private sealed class RemotePoolLedger
        {
            public DateTime OfficialFetchedAtUtc;
            public string PlanName = "";
            public PoolQuotaLimit Off5h = new PoolQuotaLimit();
            public PoolQuotaLimit Off7d = new PoolQuotaLimit();

            public long In5h, Cache5h, Out5h;
            public int Turns5h;
            public double Qu5h;

            public long In7d, Cache7d, Out7d;
            public int Turns7d;
            public double Qu7d;

            public List<ThreadUsageItem> Threads = new List<ThreadUsageItem>();
        }

        private sealed class RemoteDeviceLedger
        {
            public string DeviceId = "";
            public string DeviceName = "";
            public DateTime UpdatedAtUtc;
            public Dictionary<string, RemotePoolLedger> Pools = new Dictionary<string, RemotePoolLedger>(StringComparer.OrdinalIgnoreCase);
        }

        private static readonly string CachePath = Path.Combine(AppConfig.BaseDir, "remote_usage_cache.json");
        private static readonly DateTime UnixEpoch = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc);

        private readonly object _lock = new object();
        private readonly Dictionary<string, RemoteDeviceLedger> _remoteDevices = new Dictionary<string, RemoteDeviceLedger>(StringComparer.OrdinalIgnoreCase);
        private bool _cacheLoaded;
        private int _syncBusy;
        private string _lastFingerprint = "";
        private DateTime _lastPushUtc = DateTime.MinValue;
        private DateTime _lastFetchUtc = DateTime.MinValue;
        private DateTime _lastCloudSyncUtc = DateTime.MinValue;

        public void EnsureLoaded()
        {
            lock (_lock)
            {
                if (_cacheLoaded) return;
                _cacheLoaded = true;
                LoadCacheLocked();
            }
        }

        public void SyncIfNeededAsync(AppConfig cfg, UsageSummarySnapshot localSnap, bool force, Action onRemoteUpdated)
        {
            if (cfg == null || localSnap == null) return;
            string usageUrl = cfg.GetUsageSyncUrl();
            if (string.IsNullOrEmpty(usageUrl)) return;

            EnsureLoaded();

            string fp = ComputeFingerprint(localSnap);
            DateTime nowUtc = DateTime.UtcNow;
            bool shouldPush = force ||
                              (_lastPushUtc == DateTime.MinValue) ||
                              (!string.Equals(fp, _lastFingerprint, StringComparison.Ordinal) && (nowUtc - _lastPushUtc).TotalSeconds >= 300) ||
                              ((nowUtc - _lastPushUtc).TotalSeconds >= 1800);

            if (!shouldPush) return;
            if (Interlocked.CompareExchange(ref _syncBusy, 1, 0) != 0) return;

            string devId = cfg.GetEffectiveDeviceId();
            string devName = cfg.GetEffectiveDeviceName();
            string token = cfg.GetUsageSyncToken();
            string payloadJson = SerializeLocalLedger(devId, devName, localSnap, force);

            ThreadPool.QueueUserWorkItem(_ =>
            {
                try
                {
                    ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072 | SecurityProtocolType.Tls;
                    var req = (HttpWebRequest)WebRequest.Create(usageUrl);
                    req.Method = "POST";
                    req.ContentType = "application/json; charset=utf-8";
                    req.UserAgent = "AntigravityAutoCompact/" + AppConfig.AppVersion;
                    req.Timeout = 8000;
                    req.ReadWriteTimeout = 8000;
                    if (!string.IsNullOrEmpty(token))
                        req.Headers["Authorization"] = "Bearer " + token;

                    byte[] bytes = Encoding.UTF8.GetBytes(payloadJson);
                    req.ContentLength = bytes.Length;
                    using (var st = req.GetRequestStream())
                        st.Write(bytes, 0, bytes.Length);

                    string respJson;
                    using (var resp = (HttpWebResponse)req.GetResponse())
                    using (var sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                        respJson = sr.ReadToEnd();

                    bool updated = ApplyDevicesResponse(respJson);
                    lock (_lock)
                    {
                        _lastFingerprint = fp;
                        _lastPushUtc = DateTime.UtcNow;
                        _lastFetchUtc = _lastPushUtc;
                        _lastCloudSyncUtc = _lastPushUtc;
                    }
                    if (updated && onRemoteUpdated != null)
                        onRemoteUpdated();
                }
                catch { }
                finally
                {
                    Interlocked.Exchange(ref _syncBusy, 0);
                }
            });
        }

        public void FetchRemoteAsync(AppConfig cfg, bool force, Action onRemoteUpdated)
        {
            if (cfg == null) return;
            string usageUrl = cfg.GetUsageSyncUrl();
            if (string.IsNullOrEmpty(usageUrl)) return;

            EnsureLoaded();

            lock (_lock)
            {
                if (!force && (DateTime.UtcNow - _lastFetchUtc).TotalSeconds < 45)
                    return;
            }
            if (Interlocked.CompareExchange(ref _syncBusy, 1, 0) != 0) return;

            string token = cfg.GetUsageSyncToken();
            ThreadPool.QueueUserWorkItem(_ =>
            {
                try
                {
                    ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072 | SecurityProtocolType.Tls;
                    var req = (HttpWebRequest)WebRequest.Create(usageUrl);
                    req.Method = "GET";
                    req.UserAgent = "AntigravityAutoCompact/" + AppConfig.AppVersion;
                    req.Timeout = 8000;
                    req.ReadWriteTimeout = 8000;
                    if (!string.IsNullOrEmpty(token))
                        req.Headers["Authorization"] = "Bearer " + token;

                    string respJson;
                    using (var resp = (HttpWebResponse)req.GetResponse())
                    using (var sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                        respJson = sr.ReadToEnd();

                    bool updated = ApplyDevicesResponse(respJson);
                    lock (_lock)
                    {
                        _lastFetchUtc = DateTime.UtcNow;
                        _lastCloudSyncUtc = _lastFetchUtc;
                    }
                    if (updated && onRemoteUpdated != null)
                        onRemoteUpdated();
                }
                catch { }
                finally
                {
                    Interlocked.Exchange(ref _syncBusy, 0);
                }
            });
        }

        public UsageSummarySnapshot MergeSnapshot(AppConfig cfg, UsageSummarySnapshot localSnap)
        {
            EnsureLoaded();
            if (localSnap == null) localSnap = new UsageSummarySnapshot { ComputedAtLocal = DateTime.Now };

            string localDevId = cfg != null ? cfg.GetEffectiveDeviceId() : "local";
            string localDevName = cfg != null ? cfg.GetEffectiveDeviceName() : "This PC";
            bool cloudEnabled = cfg != null && !string.IsNullOrEmpty(cfg.GetUsageSyncUrl());

            List<RemoteDeviceLedger> remotes;
            DateTime lastCloudSync;
            lock (_lock)
            {
                remotes = new List<RemoteDeviceLedger>(_remoteDevices.Count);
                foreach (var kv in _remoteDevices)
                {
                    if (string.Equals(kv.Key, localDevId, StringComparison.OrdinalIgnoreCase)) continue;
                    remotes.Add(kv.Value);
                }
                lastCloudSync = _lastCloudSyncUtc;
            }

            var merged = new UsageSummarySnapshot
            {
                ComputedAtLocal = localSnap.ComputedAtLocal,
                CodexAuthMode = localSnap.CodexAuthMode ?? "",
                CodexHome = localSnap.CodexHome ?? "",
                LocalDeviceId = localDevId,
                LocalDeviceName = localDevName,
                ConnectedDevices = 1 + remotes.Count,
                CloudSyncEnabled = cloudEnabled,
                LastCloudSyncUtc = lastCloudSync
            };

            merged.Gemini = MergePool("ag_gemini", localSnap.Gemini, localDevId, localDevName, remotes);
            merged.ClaudeGpt = MergePool("ag_claude", localSnap.ClaudeGpt, localDevId, localDevName, remotes);
            merged.Codex = MergePool("cg_codex", localSnap.Codex, localDevId, localDevName, remotes);

            // Top-level official timestamps & plan names
            if (merged.Gemini.OfficialFetchedAtUtc >= merged.ClaudeGpt.OfficialFetchedAtUtc)
            {
                merged.OfficialFetchedAtUtc = merged.Gemini.OfficialFetchedAtUtc;
                merged.PlanName = !string.IsNullOrEmpty(merged.Gemini.OfficialPlanName) ? merged.Gemini.OfficialPlanName : localSnap.PlanName;
            }
            else
            {
                merged.OfficialFetchedAtUtc = merged.ClaudeGpt.OfficialFetchedAtUtc;
                merged.PlanName = !string.IsNullOrEmpty(merged.ClaudeGpt.OfficialPlanName) ? merged.ClaudeGpt.OfficialPlanName : localSnap.PlanName;
            }
            merged.CodexOfficialFetchedAtUtc = merged.Codex.OfficialFetchedAtUtc;
            merged.CodexPlanName = !string.IsNullOrEmpty(merged.Codex.OfficialPlanName) ? merged.Codex.OfficialPlanName : localSnap.CodexPlanName;

            return merged;
        }

        private static PoolUsageSummary MergePool(
            string poolKey,
            PoolUsageSummary localPool,
            string localDevId,
            string localDevName,
            List<RemoteDeviceLedger> remotes)
        {
            if (localPool == null) localPool = new PoolUsageSummary();
            DateTime nowUtc = DateTime.UtcNow;

            // 1. Pick freshest official quota snapshot across local + remote devices
            DateTime bestOffAt = localPool.OfficialFetchedAtUtc;
            string bestPlan = localPool.OfficialPlanName ?? "";
            PoolQuotaLimit best5h = ToQuotaLimit(localPool.Win5h);
            PoolQuotaLimit best7d = ToQuotaLimit(localPool.Win7d);

            foreach (var r in remotes)
            {
                RemotePoolLedger rp;
                if (!r.Pools.TryGetValue(poolKey, out rp) || rp == null) continue;
                bool rpHas = rp.Off5h.HasData || rp.Off7d.HasData;
                if (!rpHas) continue;
                if (rp.OfficialFetchedAtUtc > bestOffAt || (!best5h.HasData && !best7d.HasData))
                {
                    bestOffAt = rp.OfficialFetchedAtUtc;
                    if (!string.IsNullOrEmpty(rp.PlanName)) bestPlan = rp.PlanName;
                    best5h = rp.Off5h;
                    best7d = rp.Off7d;
                }
            }

            var outPool = new PoolUsageSummary
            {
                OfficialFetchedAtUtc = bestOffAt,
                OfficialPlanName = bestPlan
            };

            DateTime cycleStart5hUtc = ApplyOfficialToWindow(outPool.Win5h, best5h, nowUtc, TimeSpan.FromHours(5));
            DateTime cycleStart7dUtc = ApplyOfficialToWindow(outPool.Win7d, best7d, nowUtc, TimeSpan.FromDays(7));
            ApplyOfficialToWindow(outPool.LocalWin5h, best5h, nowUtc, TimeSpan.FromHours(5));
            ApplyOfficialToWindow(outPool.LocalWin7d, best7d, nowUtc, TimeSpan.FromDays(7));

            // 2. Seed local totals & local device slice
            outPool.LocalWin5h.InputTokens = localPool.Win5h.InputTokens;
            outPool.LocalWin5h.CacheReadTokens = localPool.Win5h.CacheReadTokens;
            outPool.LocalWin5h.OutputTokens = localPool.Win5h.OutputTokens;
            outPool.LocalWin5h.Turns = localPool.Win5h.Turns;
            outPool.LocalWin5h.CheckpointTurns = localPool.Win5h.CheckpointTurns;
            outPool.LocalWin5h.WeightedQu = localPool.Win5h.WeightedQu;

            outPool.LocalWin7d.InputTokens = localPool.Win7d.InputTokens;
            outPool.LocalWin7d.CacheReadTokens = localPool.Win7d.CacheReadTokens;
            outPool.LocalWin7d.OutputTokens = localPool.Win7d.OutputTokens;
            outPool.LocalWin7d.Turns = localPool.Win7d.Turns;
            outPool.LocalWin7d.CheckpointTurns = localPool.Win7d.CheckpointTurns;
            outPool.LocalWin7d.WeightedQu = localPool.Win7d.WeightedQu;

            outPool.Win5h.InputTokens = localPool.Win5h.InputTokens;
            outPool.Win5h.CacheReadTokens = localPool.Win5h.CacheReadTokens;
            outPool.Win5h.OutputTokens = localPool.Win5h.OutputTokens;
            outPool.Win5h.Turns = localPool.Win5h.Turns;
            outPool.Win5h.CheckpointTurns = localPool.Win5h.CheckpointTurns;
            outPool.Win5h.WeightedQu = localPool.Win5h.WeightedQu;

            outPool.Win7d.InputTokens = localPool.Win7d.InputTokens;
            outPool.Win7d.CacheReadTokens = localPool.Win7d.CacheReadTokens;
            outPool.Win7d.OutputTokens = localPool.Win7d.OutputTokens;
            outPool.Win7d.Turns = localPool.Win7d.Turns;
            outPool.Win7d.CheckpointTurns = localPool.Win7d.CheckpointTurns;
            outPool.Win7d.WeightedQu = localPool.Win7d.WeightedQu;

            var deviceSlices = new List<DeviceUsageSlice>();
            if (localPool.Win5h.WeightedQu > 0 || localPool.Win7d.WeightedQu > 0 || remotes.Count > 0)
            {
                deviceSlices.Add(new DeviceUsageSlice
                {
                    DeviceId = localDevId,
                    DeviceName = localDevName,
                    IsLocal = true,
                    UpdatedAtUtc = nowUtc,
                    In5h = localPool.Win5h.InputTokens,
                    Cache5h = localPool.Win5h.CacheReadTokens,
                    Out5h = localPool.Win5h.OutputTokens,
                    Turns5h = localPool.Win5h.Turns,
                    Qu5h = localPool.Win5h.WeightedQu,
                    In7d = localPool.Win7d.InputTokens,
                    Cache7d = localPool.Win7d.CacheReadTokens,
                    Out7d = localPool.Win7d.OutputTokens,
                    Turns7d = localPool.Win7d.Turns,
                    Qu7d = localPool.Win7d.WeightedQu
                });
            }

            var allThreads = new List<ThreadUsageItem>();
            if (localPool.Threads != null)
            {
                foreach (var lt in localPool.Threads)
                {
                    var clone = CloneThread(lt);
                    clone.DeviceId = localDevId;
                    clone.DeviceName = localDevName;
                    clone.IsRemote = false;
                    allThreads.Add(clone);
                }
            }

            // 3. Merge active remote devices (guarding stale 5h/7d windows)
            foreach (var r in remotes)
            {
                RemotePoolLedger rp;
                if (!r.Pools.TryGetValue(poolKey, out rp) || rp == null) continue;

                bool keep5h = r.UpdatedAtUtc >= cycleStart5hUtc;
                bool keep7d = r.UpdatedAtUtc >= cycleStart7dUtc;
                if (!keep5h && !keep7d) continue;

                long rIn5 = keep5h ? rp.In5h : 0;
                long rCa5 = keep5h ? rp.Cache5h : 0;
                long rOut5 = keep5h ? rp.Out5h : 0;
                int rT5 = keep5h ? rp.Turns5h : 0;
                double rQu5 = keep5h ? rp.Qu5h : 0;

                long rIn7 = keep7d ? rp.In7d : 0;
                long rCa7 = keep7d ? rp.Cache7d : 0;
                long rOut7 = keep7d ? rp.Out7d : 0;
                int rT7 = keep7d ? rp.Turns7d : 0;
                double rQu7 = keep7d ? rp.Qu7d : 0;

                if (rT5 <= 0 && rT7 <= 0 && rQu5 <= 0 && rQu7 <= 0) continue;

                outPool.Win5h.InputTokens += rIn5;
                outPool.Win5h.CacheReadTokens += rCa5;
                outPool.Win5h.OutputTokens += rOut5;
                outPool.Win5h.Turns += rT5;
                outPool.Win5h.WeightedQu += rQu5;

                outPool.Win7d.InputTokens += rIn7;
                outPool.Win7d.CacheReadTokens += rCa7;
                outPool.Win7d.OutputTokens += rOut7;
                outPool.Win7d.Turns += rT7;
                outPool.Win7d.WeightedQu += rQu7;

                deviceSlices.Add(new DeviceUsageSlice
                {
                    DeviceId = r.DeviceId,
                    DeviceName = r.DeviceName,
                    IsLocal = false,
                    UpdatedAtUtc = r.UpdatedAtUtc,
                    In5h = rIn5,
                    Cache5h = rCa5,
                    Out5h = rOut5,
                    Turns5h = rT5,
                    Qu5h = rQu5,
                    In7d = rIn7,
                    Cache7d = rCa7,
                    Out7d = rOut7,
                    Turns7d = rT7,
                    Qu7d = rQu7
                });

                foreach (var rt in rp.Threads)
                {
                    var clone = CloneThread(rt);
                    clone.DeviceId = r.DeviceId;
                    clone.DeviceName = r.DeviceName;
                    clone.IsRemote = true;
                    if (!keep5h)
                    {
                        clone.In5h = 0; clone.Cache5h = 0; clone.Out5h = 0; clone.Turns5h = 0; clone.Qu5h = 0;
                    }
                    if (!keep7d)
                    {
                        clone.In7d = 0; clone.Cache7d = 0; clone.Out7d = 0; clone.Turns7d = 0; clone.Qu7d = 0;
                    }
                    if (clone.Turns5h > 0 || clone.Turns7d > 0)
                        allThreads.Add(clone);
                }
            }

            // 4. Recompute exact quota attributions against ALL-DEVICES denominator
            bool valid5hOff = outPool.Win5h.HasOfficialQuota && !outPool.Win5h.OfficialExpired;
            bool valid7dOff = outPool.Win7d.HasOfficialQuota && !outPool.Win7d.OfficialExpired;

            foreach (var ds in deviceSlices)
            {
                ds.Share5hPct = outPool.Win5h.WeightedQu > 0 ? (ds.Qu5h * 100.0 / outPool.Win5h.WeightedQu) : 0.0;
                ds.Share7dPct = outPool.Win7d.WeightedQu > 0 ? (ds.Qu7d * 100.0 / outPool.Win7d.WeightedQu) : 0.0;
                if (valid5hOff)
                    ds.EstQuota5hPct = (outPool.Win5h.WeightedQu > 0 && outPool.Win5h.OfficialUsedPct > 0)
                        ? (outPool.Win5h.OfficialUsedPct * (ds.Qu5h / outPool.Win5h.WeightedQu))
                        : 0.0;
                if (valid7dOff)
                    ds.EstQuota7dPct = (outPool.Win7d.WeightedQu > 0 && outPool.Win7d.OfficialUsedPct > 0)
                        ? (outPool.Win7d.OfficialUsedPct * (ds.Qu7d / outPool.Win7d.WeightedQu))
                        : 0.0;
            }

            foreach (var it in allThreads)
            {
                it.Share5hPct = outPool.Win5h.WeightedQu > 0 ? (it.Qu5h * 100.0 / outPool.Win5h.WeightedQu) : 0.0;
                it.Share7dPct = outPool.Win7d.WeightedQu > 0 ? (it.Qu7d * 100.0 / outPool.Win7d.WeightedQu) : 0.0;
                it.EstQuota5hPct = valid5hOff
                    ? ((outPool.Win5h.WeightedQu > 0 && outPool.Win5h.OfficialUsedPct > 0)
                        ? (outPool.Win5h.OfficialUsedPct * (it.Qu5h / outPool.Win5h.WeightedQu))
                        : 0.0)
                    : -1;
                it.EstQuota7dPct = valid7dOff
                    ? ((outPool.Win7d.WeightedQu > 0 && outPool.Win7d.OfficialUsedPct > 0)
                        ? (outPool.Win7d.OfficialUsedPct * (it.Qu7d / outPool.Win7d.WeightedQu))
                        : 0.0)
                    : -1;
            }

            deviceSlices.Sort((a, b) =>
            {
                int c = b.Qu7d.CompareTo(a.Qu7d);
                if (c != 0) return c;
                return b.Qu5h.CompareTo(a.Qu5h);
            });
            allThreads.Sort((a, b) =>
            {
                int c = b.Qu5h.CompareTo(a.Qu5h);
                if (c != 0) return c;
                return b.Qu7d.CompareTo(a.Qu7d);
            });

            outPool.Devices = deviceSlices;
            outPool.Threads = allThreads;
            return outPool;
        }

        private static PoolQuotaLimit ToQuotaLimit(UsageWindowTotals win)
        {
            return new PoolQuotaLimit
            {
                HasData = win != null && win.HasOfficialQuota,
                RemainingPct = win != null ? win.OfficialRemainingPct : 0,
                ResetsAtUtc = win != null ? win.ResetsAtUtc : DateTime.MinValue
            };
        }

        private static DateTime ApplyOfficialToWindow(UsageWindowTotals win, PoolQuotaLimit lim, DateTime nowUtc, TimeSpan span)
        {
            DateTime cycleStart = nowUtc - span;
            if (lim != null && lim.HasData)
            {
                win.HasOfficialQuota = true;
                win.OfficialRemainingPct = lim.RemainingPct;
                win.OfficialUsedPct = lim.UsedPct;
                win.ResetsAtUtc = lim.ResetsAtUtc;
                if (lim.HasResetTime)
                {
                    if (lim.ResetsAtUtc <= nowUtc)
                        win.OfficialExpired = true;
                    else
                        cycleStart = lim.ResetsAtUtc - span;
                }
            }
            win.CycleStartUtc = cycleStart;
            return cycleStart;
        }

        private static ThreadUsageItem CloneThread(ThreadUsageItem src)
        {
            return new ThreadUsageItem
            {
                Cid = src.Cid,
                CidShort = src.CidShort,
                Title = src.Title,
                Project = src.Project,
                InSidebar = src.InSidebar,
                IsSubagent = src.IsSubagent,
                ParentCid = src.ParentCid,
                ParentTitle = src.ParentTitle,
                ParentProject = src.ParentProject,
                SubagentRole = src.SubagentRole,
                PrimaryModel = src.PrimaryModel,
                DeviceId = src.DeviceId,
                DeviceName = src.DeviceName,
                IsRemote = src.IsRemote,
                In5h = src.In5h,
                Cache5h = src.Cache5h,
                Out5h = src.Out5h,
                Turns5h = src.Turns5h,
                Qu5h = src.Qu5h,
                Share5hPct = src.Share5hPct,
                EstQuota5hPct = src.EstQuota5hPct,
                In7d = src.In7d,
                Cache7d = src.Cache7d,
                Out7d = src.Out7d,
                Turns7d = src.Turns7d,
                Qu7d = src.Qu7d,
                Share7dPct = src.Share7dPct,
                EstQuota7dPct = src.EstQuota7dPct
            };
        }

        private static string ComputeFingerprint(UsageSummarySnapshot snap)
        {
            return string.Format(CultureInfo.InvariantCulture,
                "{0}|{1}|{2:F0}|{3:F0}|{4:F0}|{5:F0}|{6:F0}|{7:F0}|{8:F0}|{9:F0}",
                snap.OfficialFetchedAtUtc.Ticks / TimeSpan.TicksPerSecond,
                snap.CodexOfficialFetchedAtUtc.Ticks / TimeSpan.TicksPerSecond,
                snap.Gemini.Win5h.WeightedQu,
                snap.Gemini.Win7d.WeightedQu,
                snap.ClaudeGpt.Win5h.WeightedQu,
                snap.ClaudeGpt.Win7d.WeightedQu,
                snap.Codex.Win5h.WeightedQu,
                snap.Codex.Win7d.WeightedQu,
                snap.Gemini.Win5h.OfficialRemainingPct,
                snap.Codex.Win7d.OfficialRemainingPct);
        }

        private static string SerializeLocalLedger(string devId, string devName, UsageSummarySnapshot snap, bool force)
        {
            var pools = new Dictionary<string, object>
            {
                { "ag_gemini", SerializePoolLedger(snap.Gemini) },
                { "ag_claude", SerializePoolLedger(snap.ClaudeGpt) },
                { "cg_codex", SerializePoolLedger(snap.Codex) }
            };
            var root = new Dictionary<string, object>
            {
                { "v", 1 },
                { "device_id", devId },
                { "device_name", devName },
                { "version", AppConfig.AppVersion },
                { "updated_at", DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture) },
                { "pools", pools }
            };
            if (force) root["force"] = true;
            return new JavaScriptSerializer { MaxJsonLength = 4 * 1024 * 1024 }.Serialize(root);
        }

        private static Dictionary<string, object> SerializePoolLedger(PoolUsageSummary pool)
        {
            if (pool == null) pool = new PoolUsageSummary();
            var threads = new List<object>();
            if (pool.Threads != null)
            {
                int limit = Math.Min(20, pool.Threads.Count);
                for (int i = 0; i < limit; i++)
                {
                    var t = pool.Threads[i];
                    threads.Add(new Dictionary<string, object>
                    {
                        { "cid", t.Cid ?? "" },
                        { "s", t.CidShort ?? "" },
                        { "t", Truncate(t.Title ?? "", 64) },
                        { "p", Truncate(t.Project ?? "", 40) },
                        { "sb", t.InSidebar ? 1 : 0 },
                        { "sub", t.IsSubagent ? 1 : 0 },
                        { "pt", Truncate(t.ParentTitle ?? "", 40) },
                        { "pp", Truncate(t.ParentProject ?? "", 32) },
                        { "sr", Truncate(t.SubagentRole ?? "", 40) },
                        { "m", Truncate(t.PrimaryModel ?? "", 32) },
                        { "i5", t.In5h }, { "c5", t.Cache5h }, { "o5", t.Out5h }, { "t5", t.Turns5h }, { "q5", Math.Round(t.Qu5h, 1) },
                        { "i7", t.In7d }, { "c7", t.Cache7d }, { "o7", t.Out7d }, { "t7", t.Turns7d }, { "q7", Math.Round(t.Qu7d, 1) }
                    });
                }
            }

            return new Dictionary<string, object>
            {
                { "off", new Dictionary<string, object>
                    {
                        { "at", ToUnixSec(pool.OfficialFetchedAtUtc) },
                        { "plan", pool.OfficialPlanName ?? "" },
                        { "w5", SerializeWinLimit(pool.Win5h) },
                        { "w7", SerializeWinLimit(pool.Win7d) }
                    }
                },
                { "w5", new Dictionary<string, object>
                    {
                        { "in", pool.Win5h.InputTokens },
                        { "ca", pool.Win5h.CacheReadTokens },
                        { "out", pool.Win5h.OutputTokens },
                        { "t", pool.Win5h.Turns },
                        { "qu", Math.Round(pool.Win5h.WeightedQu, 1) }
                    }
                },
                { "w7", new Dictionary<string, object>
                    {
                        { "in", pool.Win7d.InputTokens },
                        { "ca", pool.Win7d.CacheReadTokens },
                        { "out", pool.Win7d.OutputTokens },
                        { "t", pool.Win7d.Turns },
                        { "qu", Math.Round(pool.Win7d.WeightedQu, 1) }
                    }
                },
                { "th", threads }
            };
        }

        private static Dictionary<string, object> SerializeWinLimit(UsageWindowTotals w)
        {
            return new Dictionary<string, object>
            {
                { "ok", w.HasOfficialQuota ? 1 : 0 },
                { "rem", Math.Round(w.OfficialRemainingPct, 1) },
                { "rst", ToUnixSec(w.ResetsAtUtc) }
            };
        }

        private bool ApplyDevicesResponse(string json)
        {
            if (string.IsNullOrEmpty(json)) return false;
            try
            {
                var ser = new JavaScriptSerializer { MaxJsonLength = 8 * 1024 * 1024 };
                var root = ser.Deserialize<Dictionary<string, object>>(json);
                if (root == null) return false;
                var devsObj = GetDict(root, "devices");
                if (devsObj == null) return false;

                var parsed = ParseDevicesDict(devsObj);
                lock (_lock)
                {
                    _remoteDevices.Clear();
                    foreach (var kv in parsed)
                        _remoteDevices[kv.Key] = kv.Value;
                    SaveCacheLocked(json);
                }
                return true;
            }
            catch { return false; }
        }

        private static Dictionary<string, RemoteDeviceLedger> ParseDevicesDict(Dictionary<string, object> devsObj)
        {
            var result = new Dictionary<string, RemoteDeviceLedger>(StringComparer.OrdinalIgnoreCase);
            foreach (var kv in devsObj)
            {
                var d = kv.Value as Dictionary<string, object>;
                if (d == null) continue;
                string devId = GetStr(d, "device_id");
                if (string.IsNullOrEmpty(devId)) devId = kv.Key;
                string devName = GetStr(d, "device_name");
                if (string.IsNullOrEmpty(devName)) devName = devId;

                DateTime updatedUtc = DateTime.MinValue;
                long swa = GetLong(d, "server_written_at");
                if (swa > 1000000000000L)
                    updatedUtc = UnixEpoch.AddMilliseconds(swa);
                else
                {
                    string ua = GetStr(d, "updated_at");
                    DateTime parsedTs;
                    if (!string.IsNullOrEmpty(ua) && DateTime.TryParse(
                        ua, CultureInfo.InvariantCulture,
                        DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal,
                        out parsedTs))
                        updatedUtc = parsedTs;
                }

                var ledger = new RemoteDeviceLedger
                {
                    DeviceId = devId,
                    DeviceName = devName,
                    UpdatedAtUtc = updatedUtc
                };

                var poolsObj = GetDict(d, "pools");
                if (poolsObj != null)
                {
                    foreach (var pkv in poolsObj)
                    {
                        var pd = pkv.Value as Dictionary<string, object>;
                        if (pd == null) continue;
                        ledger.Pools[pkv.Key] = ParsePoolLedger(pd);
                    }
                }
                result[devId] = ledger;
            }
            return result;
        }

        private static RemotePoolLedger ParsePoolLedger(Dictionary<string, object> pd)
        {
            var rp = new RemotePoolLedger();
            var off = GetDict(pd, "off");
            if (off != null)
            {
                long atSec = GetLong(off, "at");
                if (atSec > 1000000000L) rp.OfficialFetchedAtUtc = UnixEpoch.AddSeconds(atSec);
                rp.PlanName = GetStr(off, "plan");
                rp.Off5h = ParseWinLimit(GetDict(off, "w5"));
                rp.Off7d = ParseWinLimit(GetDict(off, "w7"));
            }

            var w5 = GetDict(pd, "w5");
            if (w5 != null)
            {
                rp.In5h = GetLong(w5, "in");
                rp.Cache5h = GetLong(w5, "ca");
                rp.Out5h = GetLong(w5, "out");
                rp.Turns5h = (int)GetLong(w5, "t");
                rp.Qu5h = GetDouble(w5, "qu");
            }

            var w7 = GetDict(pd, "w7");
            if (w7 != null)
            {
                rp.In7d = GetLong(w7, "in");
                rp.Cache7d = GetLong(w7, "ca");
                rp.Out7d = GetLong(w7, "out");
                rp.Turns7d = (int)GetLong(w7, "t");
                rp.Qu7d = GetDouble(w7, "qu");
            }

            object thObj;
            if (pd.TryGetValue("th", out thObj) && thObj != null)
            {
                var arr = thObj as System.Collections.IEnumerable;
                if (arr != null && !(thObj is string))
                {
                    foreach (object itemObj in arr)
                    {
                        var td = itemObj as Dictionary<string, object>;
                        if (td == null) continue;
                        rp.Threads.Add(new ThreadUsageItem
                        {
                            Cid = GetStr(td, "cid"),
                            CidShort = GetStr(td, "s"),
                            Title = GetStr(td, "t"),
                            Project = GetStr(td, "p"),
                            InSidebar = GetLong(td, "sb") != 0,
                            IsSubagent = GetLong(td, "sub") != 0,
                            ParentTitle = GetStr(td, "pt"),
                            ParentProject = GetStr(td, "pp"),
                            SubagentRole = GetStr(td, "sr"),
                            PrimaryModel = GetStr(td, "m"),
                            In5h = GetLong(td, "i5"),
                            Cache5h = GetLong(td, "c5"),
                            Out5h = GetLong(td, "o5"),
                            Turns5h = (int)GetLong(td, "t5"),
                            Qu5h = GetDouble(td, "q5"),
                            In7d = GetLong(td, "i7"),
                            Cache7d = GetLong(td, "c7"),
                            Out7d = GetLong(td, "o7"),
                            Turns7d = (int)GetLong(td, "t7"),
                            Qu7d = GetDouble(td, "q7"),
                            EstQuota5hPct = -1,
                            EstQuota7dPct = -1
                        });
                    }
                }
            }
            return rp;
        }

        private static PoolQuotaLimit ParseWinLimit(Dictionary<string, object> d)
        {
            var lim = new PoolQuotaLimit();
            if (d == null) return lim;
            lim.HasData = GetLong(d, "ok") != 0;
            lim.RemainingPct = GetDouble(d, "rem");
            long rstSec = GetLong(d, "rst");
            if (rstSec > 1000000000L) lim.ResetsAtUtc = UnixEpoch.AddSeconds(rstSec);
            return lim;
        }

        private void LoadCacheLocked()
        {
            try
            {
                if (!File.Exists(CachePath)) return;
                string raw = File.ReadAllText(CachePath, Encoding.UTF8);
                var ser = new JavaScriptSerializer { MaxJsonLength = 8 * 1024 * 1024 };
                var root = ser.Deserialize<Dictionary<string, object>>(raw);
                if (root == null) return;
                var devsObj = GetDict(root, "devices");
                if (devsObj == null) return;
                var parsed = ParseDevicesDict(devsObj);
                foreach (var kv in parsed)
                    _remoteDevices[kv.Key] = kv.Value;
                _lastCloudSyncUtc = File.GetLastWriteTimeUtc(CachePath);
            }
            catch { }
        }

        private static void SaveCacheLocked(string json)
        {
            try
            {
                string tmp = CachePath + ".tmp";
                File.WriteAllText(tmp, json, new UTF8Encoding(false));
                if (File.Exists(CachePath)) File.Delete(CachePath);
                File.Move(tmp, CachePath);
            }
            catch { }
        }

        private static long ToUnixSec(DateTime utc)
        {
            if (utc <= UnixEpoch.AddDays(1)) return 0;
            return (long)(utc - UnixEpoch).TotalSeconds;
        }

        private static string Truncate(string s, int maxLen)
        {
            if (string.IsNullOrEmpty(s) || s.Length <= maxLen) return s ?? "";
            return s.Substring(0, maxLen);
        }

        private static Dictionary<string, object> GetDict(Dictionary<string, object> d, string k)
        {
            object v;
            return (d != null && d.TryGetValue(k, out v)) ? (v as Dictionary<string, object>) : null;
        }

        private static long GetLong(Dictionary<string, object> d, string k)
        {
            object v;
            if (d == null || !d.TryGetValue(k, out v) || v == null) return 0;
            long n;
            return long.TryParse(v.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out n) ? n : 0;
        }

        private static double GetDouble(Dictionary<string, object> d, string k)
        {
            object v;
            if (d == null || !d.TryGetValue(k, out v) || v == null) return 0;
            double n;
            return double.TryParse(v.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out n) ? n : 0;
        }

        private static string GetStr(Dictionary<string, object> d, string k)
        {
            object v;
            return (d != null && d.TryGetValue(k, out v) && v != null) ? v.ToString() : "";
        }
    }
}
