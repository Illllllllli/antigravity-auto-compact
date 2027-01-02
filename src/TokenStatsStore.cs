using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace AntigravityAutoCompact
{
    internal sealed class PoolQuotaLimit
    {
        public bool HasData;
        public double RemainingPct; // 0..100
        public DateTime ResetsAtUtc; // DateTime.MinValue if unknown (e.g., 100% full)

        public double UsedPct
        {
            get { return Math.Max(0.0, Math.Min(100.0, 100.0 - RemainingPct)); }
        }

        public bool HasResetTime
        {
            get { return ResetsAtUtc > DateTime.MinValue.AddDays(1); }
        }
    }

    internal sealed class OfficialPoolQuota
    {
        public PoolQuotaLimit Win5h = new PoolQuotaLimit();
        public PoolQuotaLimit Weekly = new PoolQuotaLimit();
    }

    internal sealed class OfficialQuotaSnapshot
    {
        public DateTime FetchedAtUtc;
        public string PlanName = "";
        public OfficialPoolQuota Gemini = new OfficialPoolQuota();
        public OfficialPoolQuota ClaudeGpt = new OfficialPoolQuota();
        public string ErrorMessage = "";

        public bool HasAnyData
        {
            get
            {
                return Gemini.Win5h.HasData || Gemini.Weekly.HasData ||
                       ClaudeGpt.Win5h.HasData || ClaudeGpt.Weekly.HasData;
            }
        }
    }

    internal sealed class UsageWindowTotals
    {
        public long InputTokens;
        public long CacheReadTokens;
        public long OutputTokens;
        public int Turns;
        public int CheckpointTurns;
        public double WeightedQu;

        // Official quota info for this pool + window
        public bool HasOfficialQuota;
        public bool OfficialExpired;
        public double OfficialRemainingPct; // 0..100
        public double OfficialUsedPct;      // 0..100
        public DateTime ResetsAtUtc;
        public DateTime CycleStartUtc;

        public double CacheHitRate
        {
            get
            {
                long denom = InputTokens + CacheReadTokens;
                return denom > 0 ? (double)CacheReadTokens * 100.0 / denom : 0.0;
            }
        }
    }

    internal sealed class ThreadUsageItem
    {
        public string Cid;
        public string CidShort;
        public string Title;
        public string Project;
        public bool InSidebar;
        public bool IsSubagent;
        public string ParentCid;
        public string ParentTitle;
        public string ParentProject;
        public string SubagentRole;
        public string PrimaryModel;
        public string DeviceId = "";
        public string DeviceName = "";
        public bool IsRemote;

        public long In5h;
        public long Cache5h;
        public long Out5h;
        public int Turns5h;
        public double Qu5h;
        public double Share5hPct;
        public double EstQuota5hPct; // -1 = no official quota synced

        public long In7d;
        public long Cache7d;
        public long Out7d;
        public int Turns7d;
        public double Qu7d;
        public double Share7dPct;
        public double EstQuota7dPct; // -1 = no official quota synced
    }

    internal sealed class DeviceUsageSlice
    {
        public string DeviceId = "";
        public string DeviceName = "";
        public bool IsLocal;
        public DateTime UpdatedAtUtc;
        public long In5h;
        public long Cache5h;
        public long Out5h;
        public int Turns5h;
        public double Qu5h;
        public double Share5hPct;
        public double EstQuota5hPct = -1;
        public long In7d;
        public long Cache7d;
        public long Out7d;
        public int Turns7d;
        public double Qu7d;
        public double Share7dPct;
        public double EstQuota7dPct = -1;
    }

    internal sealed class PoolUsageSummary
    {
        public UsageWindowTotals Win5h = new UsageWindowTotals();
        public UsageWindowTotals Win7d = new UsageWindowTotals();
        public UsageWindowTotals LocalWin5h = new UsageWindowTotals();
        public UsageWindowTotals LocalWin7d = new UsageWindowTotals();
        public DateTime OfficialFetchedAtUtc;
        public string OfficialPlanName = "";
        public List<DeviceUsageSlice> Devices = new List<DeviceUsageSlice>();
        public List<ThreadUsageItem> Threads = new List<ThreadUsageItem>();
    }

    internal sealed class UsageSummarySnapshot
    {
        public DateTime ComputedAtLocal;
        public DateTime OfficialFetchedAtUtc;
        public string PlanName = "";
        public PoolUsageSummary Gemini = new PoolUsageSummary();
        public PoolUsageSummary ClaudeGpt = new PoolUsageSummary();
        public PoolUsageSummary Codex = new PoolUsageSummary();
        public DateTime CodexOfficialFetchedAtUtc;
        public string CodexPlanName = "";
        public string CodexAuthMode = "";
        public string CodexHome = "";
        public string LocalDeviceId = "";
        public string LocalDeviceName = "";
        public int ConnectedDevices = 1;
        public bool CloudSyncEnabled;
        public DateTime LastCloudSyncUtc;
    }

    internal sealed class TokenStatsStore
    {
        private sealed class BucketAcc
        {
            public long Key; // 15-min index for Q15, or hour index for H1
            public long In;
            public long Cache;
            public long Out;
            public int Turns;
            public int CpTurns;
            public double Qu;
        }

        private sealed class FileCacheEntry
        {
            public long Offset;
            public long LastWriteTicks;
            public string LastModel = "";
            public bool MetaProbed;
            public bool IsSubagent;
            public string ParentCid = "";
            public string SubagentRole = "";
            public string LastTitle = "";
            public string LastProject = "";
            public Dictionary<long, BucketAcc> GemQ15 = new Dictionary<long, BucketAcc>();
            public Dictionary<long, BucketAcc> GemH1 = new Dictionary<long, BucketAcc>();
            public Dictionary<long, BucketAcc> ClQ15 = new Dictionary<long, BucketAcc>();
            public Dictionary<long, BucketAcc> ClH1 = new Dictionary<long, BucketAcc>();
        }

        private sealed class SubagentLinkInfo
        {
            public string ParentCid;
            public string Role;
        }

        private const int CacheVersion = 3;
        private static readonly string CachePath = Path.Combine(AppConfig.BaseDir, "token_stats_cache.json");
        private static readonly DateTime UnixEpoch = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc);

        private static readonly Regex RxCreatedAt = new Regex("\"created_at\"\\s*:\\s*\"([^\"]+)\"", RegexOptions.Compiled);
        private static readonly Regex RxModel = new Regex("\"model\"\\s*:\\s*\"([^\"]+)\"", RegexOptions.Compiled);
        private static readonly Regex RxIn = new Regex("\"input_tokens\"\\s*:\\s*(\\d+)", RegexOptions.Compiled);
        private static readonly Regex RxCache = new Regex("\"cache_read_tokens\"\\s*:\\s*(\\d+)", RegexOptions.Compiled);
        private static readonly Regex RxOut = new Regex("\"output_tokens\"\\s*:\\s*(\\d+)", RegexOptions.Compiled);
        private static readonly Regex RxSenderCid = new Regex(@"sender=([0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12})", RegexOptions.Compiled);
        private static readonly Regex RxGuid = new Regex(@"^[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}$", RegexOptions.Compiled);

        private readonly object _lock = new object();
        private readonly Dictionary<string, FileCacheEntry> _files = new Dictionary<string, FileCacheEntry>(StringComparer.OrdinalIgnoreCase);
        private OfficialQuotaSnapshot _official = new OfficialQuotaSnapshot();
        private UsageSummarySnapshot _latest = new UsageSummarySnapshot { ComputedAtLocal = DateTime.Now };
        private DateTime _lastSaveUtc = DateTime.MinValue;
        private bool _loaded;

        public UsageSummarySnapshot GetLatest()
        {
            lock (_lock)
                return _latest;
        }

        public OfficialQuotaSnapshot GetOfficialQuota()
        {
            lock (_lock)
                return _official;
        }

        public void SetOfficialQuota(OfficialQuotaSnapshot snap, string brainDir, Dictionary<string, SidebarInfo> sidebarMap)
        {
            if (snap == null || !snap.HasAnyData) return;
            lock (_lock)
            {
                if (!_loaded)
                {
                    LoadCacheLocked();
                    _loaded = true;
                }
                _official = snap;
                SaveCacheLocked();
                _lastSaveUtc = DateTime.UtcNow;
                _latest = BuildSnapshotLocked(DateTime.UtcNow, sidebarMap);
            }
        }

        public static bool IsClaudeOrGptModel(string model)
        {
            if (string.IsNullOrEmpty(model)) return false;
            string m = model.ToLowerInvariant();
            return m.Contains("claude") || m.Contains("sonnet") || m.Contains("opus") || m.Contains("haiku") ||
                   m.Contains("gpt") || m.Contains("openai") || m.Contains("codex") ||
                   m.StartsWith("o1") || m.StartsWith("o3") || m.StartsWith("o4");
        }

        public static double GetModelWeight(string model, bool isCheckpoint)
        {
            if (isCheckpoint) return 0.5;
            if (string.IsNullOrEmpty(model)) return 1.0;
            string m = model.ToLowerInvariant();
            if (m.Contains("flash-lite") || m.Contains("flash_lite") || m.Contains("haiku")) return 0.15;
            if (m.Contains("flash")) return 0.25;
            if (m.Contains("xhigh") || m.Contains("opus")) return 1.35;
            if (m.Contains("low")) return 0.50;
            if (m.Contains("medium")) return 0.75;
            return 1.0;
        }

        public static double ComputeWeightedQu(long inp, long cache, long outp, string model, bool isCheckpoint)
        {
            double raw = inp * 1.0 + cache * 0.1 + outp * 5.0;
            return raw * GetModelWeight(model, isCheckpoint);
        }

        public static string FormatTokensShort(long tokens)
        {
            if (tokens >= 1000000000) return string.Format(CultureInfo.InvariantCulture, "{0:F2}B", tokens / 1000000000.0);
            if (tokens >= 100000000) return string.Format(CultureInfo.InvariantCulture, "{0:F0}M", tokens / 1000000.0);
            if (tokens >= 10000000) return string.Format(CultureInfo.InvariantCulture, "{0:F1}M", tokens / 1000000.0);
            if (tokens >= 1000000) return string.Format(CultureInfo.InvariantCulture, "{0:F2}M", tokens / 1000000.0);
            if (tokens >= 100000) return string.Format(CultureInfo.InvariantCulture, "{0:F0}K", tokens / 1000.0);
            if (tokens >= 1000) return string.Format(CultureInfo.InvariantCulture, "{0:F1}K", tokens / 1000.0);
            return tokens.ToString(CultureInfo.InvariantCulture);
        }

        public static string FormatResetRemaining(DateTime resetsAtUtc, string lang)
        {
            if (resetsAtUtc <= DateTime.MinValue.AddDays(1)) return "";
            TimeSpan rem = resetsAtUtc - DateTime.UtcNow;
            if (rem.TotalMinutes <= 0)
                return lang == "en" ? "resetting" : (lang == "zh-TW" ? "已重置" : "已重置");
            int d = (int)rem.TotalDays;
            int h = rem.Hours;
            int m = rem.Minutes;
            if (d > 0)
                return lang == "en"
                    ? string.Format("{0}d {1}h", d, h)
                    : (lang == "zh-TW" ? string.Format("{0}天{1}小時", d, h) : string.Format("{0}天{1}小时", d, h));
            if (h > 0)
                return lang == "en"
                    ? string.Format("{0}h {1}m", h, m)
                    : (lang == "zh-TW" ? string.Format("{0}小時{1}分", h, m) : string.Format("{0}小时{1}分", h, m));
            return lang == "en"
                ? string.Format("{0}m", Math.Max(1, m))
                : string.Format("{0}分", Math.Max(1, m));
        }

        public UsageSummarySnapshot Refresh(string brainDir, Dictionary<string, SidebarInfo> sidebarMap)
        {
            lock (_lock)
            {
                if (!_loaded)
                {
                    LoadCacheLocked();
                    _loaded = true;
                }

                DateTime nowUtc = DateTime.UtcNow;
                long nowQ15 = (long)((nowUtc - UnixEpoch).TotalMinutes / 15.0);
                long nowH1 = (long)((nowUtc - UnixEpoch).TotalHours);
                long minKeepQ15 = nowQ15 - 96;   // 24 hours of 15-min buckets
                long minKeepH1 = nowH1 - 192;    // 8 days of 1-hour buckets

                bool dirty = false;
                var activeCids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var subLinks = new Dictionary<string, SubagentLinkInfo>(StringComparer.OrdinalIgnoreCase);

                if (Directory.Exists(brainDir))
                {
                    foreach (string dir in Directory.GetDirectories(brainDir))
                    {
                        string fp = Path.Combine(dir, ".system_generated", "logs", "transcript.jsonl");
                        FileInfo fi;
                        try
                        {
                            fi = new FileInfo(fp);
                            if (!fi.Exists || fi.Length <= 0) continue;
                        }
                        catch { continue; }

                        string cid = Path.GetFileName(dir).ToLowerInvariant();
                        if ((nowUtc - fi.LastWriteTimeUtc).TotalDays > 8.5)
                        {
                            if (_files.Remove(cid)) dirty = true;
                            continue;
                        }

                        activeCids.Add(cid);
                        FileCacheEntry entry;
                        if (!_files.TryGetValue(cid, out entry))
                        {
                            entry = new FileCacheEntry();
                            _files[cid] = entry;
                        }

                        // Remember latest known sidebar title/project so collapsed/scrolled folders keep real names
                        SidebarInfo sbNow;
                        if (sidebarMap != null && sidebarMap.TryGetValue(cid, out sbNow) && sbNow != null && !string.IsNullOrEmpty(sbNow.Title))
                        {
                            if (!string.Equals(entry.LastTitle, sbNow.Title, StringComparison.Ordinal) ||
                                !string.Equals(entry.LastProject, sbNow.Project ?? "", StringComparison.Ordinal))
                            {
                                entry.LastTitle = sbNow.Title;
                                entry.LastProject = sbNow.Project ?? "";
                                dirty = true;
                            }
                        }

                        // Collect parent -> subagent descriptor links from .system_generated\subagents\*.json
                        ScanSubagentDescriptors(dir, cid, subLinks);

                        if (!entry.MetaProbed)
                        {
                            ProbeTranscriptHeader(fp, entry);
                            entry.MetaProbed = true;
                            dirty = true;
                        }

                        long curLen = fi.Length;
                        long curTicks = fi.LastWriteTimeUtc.Ticks;

                        if (entry.Offset == curLen && entry.LastWriteTicks == curTicks)
                            continue;

                        if (curLen < entry.Offset)
                        {
                            entry.Offset = 0;
                            entry.GemQ15.Clear();
                            entry.GemH1.Clear();
                            entry.ClQ15.Clear();
                            entry.ClH1.Clear();
                        }

                        if (ScanIncremental(fp, entry, minKeepQ15, minKeepH1))
                        {
                            entry.LastWriteTicks = curTicks;
                            dirty = true;
                        }
                    }

                    // Apply parent/role metadata from parent subagent descriptors
                    foreach (var kv in subLinks)
                    {
                        FileCacheEntry child;
                        if (!_files.TryGetValue(kv.Key, out child)) continue;
                        if (!child.IsSubagent)
                        {
                            child.IsSubagent = true;
                            dirty = true;
                        }
                        if (!string.IsNullOrEmpty(kv.Value.ParentCid) &&
                            !string.Equals(child.ParentCid, kv.Value.ParentCid, StringComparison.OrdinalIgnoreCase))
                        {
                            child.ParentCid = kv.Value.ParentCid;
                            dirty = true;
                        }
                        if (!string.IsNullOrEmpty(kv.Value.Role) &&
                            !string.Equals(child.SubagentRole, kv.Value.Role, StringComparison.Ordinal))
                        {
                            child.SubagentRole = kv.Value.Role;
                            dirty = true;
                        }
                    }
                }

                var toRemove = new List<string>();
                foreach (var kv in _files)
                {
                    if (!activeCids.Contains(kv.Key))
                    {
                        toRemove.Add(kv.Key);
                        dirty = true;
                        continue;
                    }
                    bool p = PruneBuckets(kv.Value.GemQ15, minKeepQ15) |
                             PruneBuckets(kv.Value.GemH1, minKeepH1) |
                             PruneBuckets(kv.Value.ClQ15, minKeepQ15) |
                             PruneBuckets(kv.Value.ClH1, minKeepH1);
                    if (p) dirty = true;
                }
                foreach (string k in toRemove) _files.Remove(k);

                if (dirty && (nowUtc - _lastSaveUtc).TotalSeconds >= 25)
                {
                    SaveCacheLocked();
                    _lastSaveUtc = nowUtc;
                }

                _latest = BuildSnapshotLocked(nowUtc, sidebarMap);
                return _latest;
            }
        }

        private static void ScanSubagentDescriptors(string parentDir, string parentCid, Dictionary<string, SubagentLinkInfo> dest)
        {
            string subDir = Path.Combine(parentDir, ".system_generated", "subagents");
            if (!Directory.Exists(subDir)) return;
            try
            {
                var ser = new JavaScriptSerializer();
                foreach (string file in Directory.GetFiles(subDir, "*.json"))
                {
                    string childCid = Path.GetFileNameWithoutExtension(file).ToLowerInvariant();
                    if (!RxGuid.IsMatch(childCid)) continue;
                    string role = "";
                    try
                    {
                        string json = File.ReadAllText(file, Encoding.UTF8);
                        var obj = ser.Deserialize<Dictionary<string, object>>(json);
                        if (obj != null)
                        {
                            object descObj;
                            if (obj.TryGetValue("subagentDescriptor", out descObj))
                            {
                                var desc = descObj as Dictionary<string, object>;
                                if (desc != null)
                                    role = GetStr(desc, "role").Trim();
                            }
                        }
                    }
                    catch { }

                    SubagentLinkInfo existing;
                    if (!dest.TryGetValue(childCid, out existing) ||
                        (string.IsNullOrEmpty(existing.Role) && !string.IsNullOrEmpty(role)))
                    {
                        dest[childCid] = new SubagentLinkInfo
                        {
                            ParentCid = parentCid,
                            Role = role
                        };
                    }
                }
            }
            catch { }
        }

        private static void ProbeTranscriptHeader(string fp, FileCacheEntry entry)
        {
            try
            {
                using (var fs = new FileStream(fp, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                using (var sr = new StreamReader(fs, Encoding.UTF8, false, 4096))
                {
                    string firstLine = sr.ReadLine();
                    if (string.IsNullOrEmpty(firstLine)) return;
                    if (firstLine.IndexOf("\"type\":\"SYSTEM_MESSAGE\"", StringComparison.Ordinal) >= 0)
                    {
                        Match m = RxSenderCid.Match(firstLine);
                        if (m.Success)
                        {
                            entry.IsSubagent = true;
                            if (string.IsNullOrEmpty(entry.ParentCid))
                                entry.ParentCid = m.Groups[1].Value.ToLowerInvariant();
                        }
                    }
                }
            }
            catch { }
        }

        private void ResolveParentInfoLocked(
            string startParentCid,
            Dictionary<string, SidebarInfo> sidebarMap,
            out string parentTitle,
            out string parentProject)
        {
            parentTitle = "";
            parentProject = "";
            if (string.IsNullOrEmpty(startParentCid)) return;

            string cur = startParentCid.ToLowerInvariant();
            string fallbackShort = cur.Substring(0, Math.Min(8, cur.Length));
            var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            for (int depth = 0; depth < 4 && !string.IsNullOrEmpty(cur); depth++)
            {
                if (!visited.Add(cur)) break;

                SidebarInfo sb;
                if (sidebarMap != null && sidebarMap.TryGetValue(cur, out sb) && sb != null && !string.IsNullOrEmpty(sb.Title))
                {
                    parentTitle = sb.Title;
                    parentProject = sb.Project ?? "";
                    return;
                }

                FileCacheEntry pe;
                if (_files.TryGetValue(cur, out pe) && pe != null)
                {
                    if (!string.IsNullOrEmpty(pe.LastTitle))
                    {
                        parentTitle = pe.LastTitle;
                        parentProject = pe.LastProject ?? "";
                        return;
                    }
                    if (pe.IsSubagent && !string.IsNullOrEmpty(pe.ParentCid))
                    {
                        cur = pe.ParentCid;
                        continue;
                    }
                }
                break;
            }

            parentTitle = fallbackShort;
        }

        private static bool ScanIncremental(string fp, FileCacheEntry entry, long minKeepQ15, long minKeepH1)
        {
            try
            {
                using (var fs = new FileStream(fp, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                {
                    long len = fs.Length;
                    if (entry.Offset >= len) return false;
                    fs.Seek(entry.Offset, SeekOrigin.Begin);

                    using (var sr = new StreamReader(fs, Encoding.UTF8, false, 32768))
                    {
                        string line;
                        while ((line = sr.ReadLine()) != null)
                        {
                            if (line.Length < 40) continue;
                            bool isPlanner = line.IndexOf("\"PLANNER_RESPONSE\"", StringComparison.Ordinal) >= 0;
                            bool isCp = !isPlanner && line.IndexOf("\"CHECKPOINT\"", StringComparison.Ordinal) >= 0;
                            if (!isPlanner && !isCp) continue;

                            long inp = MatchLong(RxIn, line);
                            long cache = MatchLong(RxCache, line);
                            long outp = MatchLong(RxOut, line);
                            if (inp <= 0 && cache <= 0 && outp <= 0) continue;

                            DateTime tsUtc;
                            if (!TryMatchUtcTime(line, out tsUtc)) continue;

                            long q15 = (long)((tsUtc - UnixEpoch).TotalMinutes / 15.0);
                            long h1 = (long)((tsUtc - UnixEpoch).TotalHours);
                            if (h1 < minKeepH1) continue;

                            string model = entry.LastModel;
                            if (isPlanner)
                            {
                                Match mm = RxModel.Match(line);
                                if (mm.Success)
                                {
                                    model = mm.Groups[1].Value;
                                    entry.LastModel = model;
                                }
                            }

                            bool isClaudePool = IsClaudeOrGptModel(model);
                            double qu = ComputeWeightedQu(inp, cache, outp, model, isCp);

                            if (isClaudePool)
                            {
                                AddToBucket(entry.ClH1, h1, inp, cache, outp, isCp, qu);
                                if (q15 >= minKeepQ15)
                                    AddToBucket(entry.ClQ15, q15, inp, cache, outp, isCp, qu);
                            }
                            else
                            {
                                AddToBucket(entry.GemH1, h1, inp, cache, outp, isCp, qu);
                                if (q15 >= minKeepQ15)
                                    AddToBucket(entry.GemQ15, q15, inp, cache, outp, isCp, qu);
                            }
                        }
                    }

                    entry.Offset = len;
                    return true;
                }
            }
            catch
            {
                return false;
            }
        }

        private static long MatchLong(Regex rx, string line)
        {
            Match m = rx.Match(line);
            if (!m.Success) return 0;
            long v;
            return long.TryParse(m.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out v) ? v : 0;
        }

        private static bool TryMatchUtcTime(string line, out DateTime utc)
        {
            utc = DateTime.MinValue;
            Match m = RxCreatedAt.Match(line);
            if (!m.Success) return false;
            return DateTime.TryParse(
                m.Groups[1].Value,
                CultureInfo.InvariantCulture,
                DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal,
                out utc);
        }

        private static void AddToBucket(Dictionary<long, BucketAcc> map, long key, long inp, long cache, long outp, bool isCp, double qu)
        {
            BucketAcc acc;
            if (!map.TryGetValue(key, out acc))
            {
                acc = new BucketAcc { Key = key };
                map[key] = acc;
            }
            acc.In += inp;
            acc.Cache += cache;
            acc.Out += outp;
            acc.Turns += 1;
            if (isCp) acc.CpTurns += 1;
            acc.Qu += qu;
        }

        private static bool PruneBuckets(Dictionary<long, BucketAcc> map, long minKey)
        {
            List<long> stale = null;
            foreach (long k in map.Keys)
            {
                if (k < minKey)
                {
                    if (stale == null) stale = new List<long>();
                    stale.Add(k);
                }
            }
            if (stale == null) return false;
            foreach (long k in stale) map.Remove(k);
            return true;
        }

        private UsageSummarySnapshot BuildSnapshotLocked(DateTime nowUtc, Dictionary<string, SidebarInfo> sidebarMap)
        {
            var snap = new UsageSummarySnapshot
            {
                ComputedAtLocal = DateTime.Now,
                OfficialFetchedAtUtc = _official != null ? _official.FetchedAtUtc : DateTime.MinValue,
                PlanName = _official != null ? (_official.PlanName ?? "") : ""
            };

            snap.Gemini = BuildPoolSummaryLocked(nowUtc, sidebarMap, false, _official != null ? _official.Gemini : null);
            snap.Gemini.OfficialFetchedAtUtc = snap.OfficialFetchedAtUtc;
            snap.Gemini.OfficialPlanName = snap.PlanName;
            snap.ClaudeGpt = BuildPoolSummaryLocked(nowUtc, sidebarMap, true, _official != null ? _official.ClaudeGpt : null);
            snap.ClaudeGpt.OfficialFetchedAtUtc = snap.OfficialFetchedAtUtc;
            snap.ClaudeGpt.OfficialPlanName = snap.PlanName;
            return snap;
        }

        private PoolUsageSummary BuildPoolSummaryLocked(
            DateTime nowUtc,
            Dictionary<string, SidebarInfo> sidebarMap,
            bool isClaudePool,
            OfficialPoolQuota offPool)
        {
            var pool = new PoolUsageSummary();

            // Determine exact cycle starts from synced official reset timestamps (fallback to rolling 5h / 7d)
            DateTime cycleStart5hUtc = nowUtc.AddHours(-5);
            if (offPool != null && offPool.Win5h.HasData)
            {
                pool.Win5h.HasOfficialQuota = true;
                pool.Win5h.OfficialRemainingPct = offPool.Win5h.RemainingPct;
                pool.Win5h.OfficialUsedPct = offPool.Win5h.UsedPct;
                pool.Win5h.ResetsAtUtc = offPool.Win5h.ResetsAtUtc;
                if (offPool.Win5h.HasResetTime)
                {
                    if (offPool.Win5h.ResetsAtUtc <= nowUtc)
                        pool.Win5h.OfficialExpired = true;
                    else
                        cycleStart5hUtc = offPool.Win5h.ResetsAtUtc.AddHours(-5);
                }
            }
            pool.Win5h.CycleStartUtc = cycleStart5hUtc;

            DateTime cycleStart7dUtc = nowUtc.AddDays(-7);
            if (offPool != null && offPool.Weekly.HasData)
            {
                pool.Win7d.HasOfficialQuota = true;
                pool.Win7d.OfficialRemainingPct = offPool.Weekly.RemainingPct;
                pool.Win7d.OfficialUsedPct = offPool.Weekly.UsedPct;
                pool.Win7d.ResetsAtUtc = offPool.Weekly.ResetsAtUtc;
                if (offPool.Weekly.HasResetTime)
                {
                    if (offPool.Weekly.ResetsAtUtc <= nowUtc)
                        pool.Win7d.OfficialExpired = true;
                    else
                        cycleStart7dUtc = offPool.Weekly.ResetsAtUtc.AddDays(-7);
                }
            }
            pool.Win7d.CycleStartUtc = cycleStart7dUtc;

            long min5hQ15 = (long)Math.Floor((cycleStart5hUtc - UnixEpoch).TotalMinutes / 15.0);
            long min7dH1 = (long)Math.Floor((cycleStart7dUtc - UnixEpoch).TotalHours);

            var items = new List<ThreadUsageItem>();
            foreach (var kv in _files)
            {
                string cid = kv.Key;
                FileCacheEntry entry = kv.Value;
                var q15Map = isClaudePool ? entry.ClQ15 : entry.GemQ15;
                var h1Map = isClaudePool ? entry.ClH1 : entry.GemH1;
                if (q15Map.Count == 0 && h1Map.Count == 0) continue;

                var item = new ThreadUsageItem
                {
                    Cid = cid,
                    CidShort = cid.Substring(0, Math.Min(8, cid.Length)),
                    PrimaryModel = entry.LastModel ?? "",
                    EstQuota5hPct = -1,
                    EstQuota7dPct = -1
                };

                SidebarInfo sb = null;
                if (sidebarMap != null && sidebarMap.TryGetValue(cid, out sb) && sb != null && !string.IsNullOrEmpty(sb.Title))
                {
                    item.InSidebar = true;
                    item.Title = sb.Title;
                    item.Project = sb.Project ?? "";
                }
                else if (!string.IsNullOrEmpty(entry.LastTitle))
                {
                    item.InSidebar = false;
                    item.Title = entry.LastTitle;
                    item.Project = entry.LastProject ?? "";
                }
                else
                {
                    item.InSidebar = false;
                    item.Title = item.CidShort;
                    item.Project = "";
                }

                item.IsSubagent = entry.IsSubagent;
                item.ParentCid = entry.ParentCid ?? "";
                item.SubagentRole = entry.SubagentRole ?? "";
                if (item.IsSubagent && !string.IsNullOrEmpty(item.ParentCid))
                {
                    string pTitle, pProj;
                    ResolveParentInfoLocked(item.ParentCid, sidebarMap, out pTitle, out pProj);
                    item.ParentTitle = pTitle;
                    item.ParentProject = pProj;
                }

                foreach (var b in q15Map.Values)
                {
                    if (b.Key < min5hQ15) continue;
                    item.In5h += b.In;
                    item.Cache5h += b.Cache;
                    item.Out5h += b.Out;
                    item.Turns5h += b.Turns;
                    item.Qu5h += b.Qu;
                    pool.Win5h.CheckpointTurns += b.CpTurns;
                }

                foreach (var b in h1Map.Values)
                {
                    if (b.Key < min7dH1) continue;
                    item.In7d += b.In;
                    item.Cache7d += b.Cache;
                    item.Out7d += b.Out;
                    item.Turns7d += b.Turns;
                    item.Qu7d += b.Qu;
                    pool.Win7d.CheckpointTurns += b.CpTurns;
                }

                if (item.Turns7d <= 0 && item.Turns5h <= 0) continue;

                pool.Win5h.InputTokens += item.In5h;
                pool.Win5h.CacheReadTokens += item.Cache5h;
                pool.Win5h.OutputTokens += item.Out5h;
                pool.Win5h.Turns += item.Turns5h;
                pool.Win5h.WeightedQu += item.Qu5h;

                pool.Win7d.InputTokens += item.In7d;
                pool.Win7d.CacheReadTokens += item.Cache7d;
                pool.Win7d.OutputTokens += item.Out7d;
                pool.Win7d.Turns += item.Turns7d;
                pool.Win7d.WeightedQu += item.Qu7d;

                items.Add(item);
            }

            bool valid5hOff = pool.Win5h.HasOfficialQuota && !pool.Win5h.OfficialExpired;
            bool valid7dOff = pool.Win7d.HasOfficialQuota && !pool.Win7d.OfficialExpired;

            foreach (var it in items)
            {
                if (pool.Win5h.WeightedQu > 0)
                    it.Share5hPct = it.Qu5h * 100.0 / pool.Win5h.WeightedQu;
                if (pool.Win7d.WeightedQu > 0)
                    it.Share7dPct = it.Qu7d * 100.0 / pool.Win7d.WeightedQu;

                // Exact proportional attribution against official cycle used %
                if (valid5hOff)
                {
                    it.EstQuota5hPct = (pool.Win5h.WeightedQu > 0 && pool.Win5h.OfficialUsedPct > 0)
                        ? (pool.Win5h.OfficialUsedPct * (it.Qu5h / pool.Win5h.WeightedQu))
                        : 0.0;
                }
                if (valid7dOff)
                {
                    it.EstQuota7dPct = (pool.Win7d.WeightedQu > 0 && pool.Win7d.OfficialUsedPct > 0)
                        ? (pool.Win7d.OfficialUsedPct * (it.Qu7d / pool.Win7d.WeightedQu))
                        : 0.0;
                }
            }

            items.Sort((a, b) =>
            {
                int c = b.Qu5h.CompareTo(a.Qu5h);
                if (c != 0) return c;
                return b.Qu7d.CompareTo(a.Qu7d);
            });
            pool.Threads = items;
            return pool;
        }

        private void LoadCacheLocked()
        {
            try
            {
                if (!File.Exists(CachePath)) return;
                string raw = File.ReadAllText(CachePath, Encoding.UTF8);
                var ser = new JavaScriptSerializer { MaxJsonLength = 16 * 1024 * 1024 };
                var root = ser.Deserialize<Dictionary<string, object>>(raw);
                if (root == null) return;

                // Load official quota even if bucket cache version changed
                object offObj;
                if (root.TryGetValue("official", out offObj) && offObj != null)
                    _official = DeserializeOfficial(offObj as Dictionary<string, object>);

                if (GetLong(root, "v") != CacheVersion) return;

                object filesObj;
                if (!root.TryGetValue("files", out filesObj)) return;
                var filesDict = filesObj as Dictionary<string, object>;
                if (filesDict == null) return;

                foreach (var kv in filesDict)
                {
                    var d = kv.Value as Dictionary<string, object>;
                    if (d == null) continue;
                    var e = new FileCacheEntry
                    {
                        Offset = GetLong(d, "off"),
                        LastWriteTicks = GetLong(d, "mt"),
                        LastModel = GetStr(d, "m"),
                        MetaProbed = GetLong(d, "mp") != 0,
                        IsSubagent = GetLong(d, "sub") != 0,
                        ParentCid = GetStr(d, "pc"),
                        SubagentRole = GetStr(d, "sr"),
                        LastTitle = GetStr(d, "lt"),
                        LastProject = GetStr(d, "lp")
                    };
                    LoadBucketArray(d, "gq15", e.GemQ15);
                    LoadBucketArray(d, "gh1", e.GemH1);
                    LoadBucketArray(d, "cq15", e.ClQ15);
                    LoadBucketArray(d, "ch1", e.ClH1);
                    _files[kv.Key.ToLowerInvariant()] = e;
                }
            }
            catch { }
        }

        private void SaveCacheLocked()
        {
            try
            {
                var filesDict = new Dictionary<string, object>();
                foreach (var kv in _files)
                {
                    var e = kv.Value;
                    filesDict[kv.Key] = new Dictionary<string, object>
                    {
                        { "off", e.Offset },
                        { "mt", e.LastWriteTicks },
                        { "m", e.LastModel ?? "" },
                        { "mp", e.MetaProbed ? 1 : 0 },
                        { "sub", e.IsSubagent ? 1 : 0 },
                        { "pc", e.ParentCid ?? "" },
                        { "sr", e.SubagentRole ?? "" },
                        { "lt", e.LastTitle ?? "" },
                        { "lp", e.LastProject ?? "" },
                        { "gq15", SerializeBuckets(e.GemQ15) },
                        { "gh1", SerializeBuckets(e.GemH1) },
                        { "cq15", SerializeBuckets(e.ClQ15) },
                        { "ch1", SerializeBuckets(e.ClH1) }
                    };
                }
                var payload = new Dictionary<string, object>
                {
                    { "v", CacheVersion },
                    { "official", SerializeOfficial(_official) },
                    { "files", filesDict }
                };
                var ser = new JavaScriptSerializer { MaxJsonLength = 16 * 1024 * 1024 };
                string json = ser.Serialize(payload);
                string tmp = CachePath + ".tmp";
                File.WriteAllText(tmp, json, new UTF8Encoding(false));
                if (File.Exists(CachePath)) File.Delete(CachePath);
                File.Move(tmp, CachePath);
            }
            catch { }
        }

        private static Dictionary<string, object> SerializeOfficial(OfficialQuotaSnapshot off)
        {
            if (off == null) return new Dictionary<string, object>();
            return new Dictionary<string, object>
            {
                { "at", off.FetchedAtUtc > DateTime.MinValue ? off.FetchedAtUtc.Ticks : 0L },
                { "plan", off.PlanName ?? "" },
                { "g5", SerializeLimit(off.Gemini.Win5h) },
                { "gw", SerializeLimit(off.Gemini.Weekly) },
                { "c5", SerializeLimit(off.ClaudeGpt.Win5h) },
                { "cw", SerializeLimit(off.ClaudeGpt.Weekly) }
            };
        }

        private static Dictionary<string, object> SerializeLimit(PoolQuotaLimit lim)
        {
            return new Dictionary<string, object>
            {
                { "ok", lim.HasData ? 1 : 0 },
                { "rem", Math.Round(lim.RemainingPct, 1) },
                { "rst", lim.HasResetTime ? lim.ResetsAtUtc.Ticks : 0L }
            };
        }

        private static OfficialQuotaSnapshot DeserializeOfficial(Dictionary<string, object> d)
        {
            var off = new OfficialQuotaSnapshot();
            if (d == null) return off;
            long at = GetLong(d, "at");
            if (at > 0) off.FetchedAtUtc = new DateTime(at, DateTimeKind.Utc);
            off.PlanName = GetStr(d, "plan");
            off.Gemini.Win5h = DeserializeLimit(d, "g5");
            off.Gemini.Weekly = DeserializeLimit(d, "gw");
            off.ClaudeGpt.Win5h = DeserializeLimit(d, "c5");
            off.ClaudeGpt.Weekly = DeserializeLimit(d, "cw");
            return off;
        }

        private static PoolQuotaLimit DeserializeLimit(Dictionary<string, object> parent, string key)
        {
            var lim = new PoolQuotaLimit();
            object o;
            if (!parent.TryGetValue(key, out o)) return lim;
            var d = o as Dictionary<string, object>;
            if (d == null) return lim;
            lim.HasData = GetLong(d, "ok") != 0;
            object remObj;
            if (d.TryGetValue("rem", out remObj) && remObj != null)
            {
                double r;
                if (double.TryParse(remObj.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out r))
                    lim.RemainingPct = r;
            }
            long rst = GetLong(d, "rst");
            if (rst > 0) lim.ResetsAtUtc = new DateTime(rst, DateTimeKind.Utc);
            return lim;
        }

        private static List<object> SerializeBuckets(Dictionary<long, BucketAcc> map)
        {
            var list = new List<object>(map.Count);
            foreach (var b in map.Values)
            {
                list.Add(new object[]
                {
                    b.Key, b.In, b.Cache, b.Out, b.Turns, b.CpTurns, Math.Round(b.Qu, 1)
                });
            }
            return list;
        }

        private static void LoadBucketArray(Dictionary<string, object> d, string key, Dictionary<long, BucketAcc> dest)
        {
            object arrObj;
            if (!d.TryGetValue(key, out arrObj) || arrObj == null) return;
            var arr = arrObj as System.Collections.IEnumerable;
            if (arr == null || arrObj is string) return;
            foreach (object rowObj in arr)
            {
                var row = rowObj as System.Collections.IList;
                if (row == null || row.Count < 7) continue;
                long bk = Convert.ToInt64(row[0], CultureInfo.InvariantCulture);
                dest[bk] = new BucketAcc
                {
                    Key = bk,
                    In = Convert.ToInt64(row[1], CultureInfo.InvariantCulture),
                    Cache = Convert.ToInt64(row[2], CultureInfo.InvariantCulture),
                    Out = Convert.ToInt64(row[3], CultureInfo.InvariantCulture),
                    Turns = Convert.ToInt32(row[4], CultureInfo.InvariantCulture),
                    CpTurns = Convert.ToInt32(row[5], CultureInfo.InvariantCulture),
                    Qu = Convert.ToDouble(row[6], CultureInfo.InvariantCulture)
                };
            }
        }

        private static long GetLong(Dictionary<string, object> d, string k)
        {
            object v;
            if (!d.TryGetValue(k, out v) || v == null) return 0;
            long n;
            return long.TryParse(v.ToString(), out n) ? n : 0;
        }

        private static string GetStr(Dictionary<string, object> d, string k)
        {
            object v;
            return (d.TryGetValue(k, out v) && v != null) ? v.ToString() : "";
        }
    }
}
