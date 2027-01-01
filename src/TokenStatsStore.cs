using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace AntigravityAutoCompact
{
    internal sealed class UsageWindowTotals
    {
        public long InputTokens;
        public long CacheReadTokens;
        public long OutputTokens;
        public int Turns;
        public int CheckpointTurns;
        public double WeightedQu;
        public double QuotaCapQu; // 0 = uncalibrated
        public double EstQuotaPct; // -1 = uncalibrated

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
        public string PrimaryModel;

        public long In5h;
        public long Cache5h;
        public long Out5h;
        public int Turns5h;
        public double Qu5h;
        public double Share5hPct;
        public double EstQuota5hPct; // -1 = uncalibrated

        public long In7d;
        public long Cache7d;
        public long Out7d;
        public int Turns7d;
        public double Qu7d;
        public double Share7dPct;
        public double EstQuota7dPct; // -1 = uncalibrated

        public long InToday;
        public long CacheToday;
        public long OutToday;
        public int TurnsToday;
        public double QuToday;
        public double ShareTodayPct;
    }

    internal sealed class UsageSummarySnapshot
    {
        public DateTime ComputedAtLocal;
        public UsageWindowTotals Win5h = new UsageWindowTotals();
        public UsageWindowTotals WinToday = new UsageWindowTotals();
        public UsageWindowTotals Win7d = new UsageWindowTotals();
        public List<ThreadUsageItem> Threads = new List<ThreadUsageItem>();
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
            public Dictionary<long, BucketAcc> Q15 = new Dictionary<long, BucketAcc>();
            public Dictionary<long, BucketAcc> H1 = new Dictionary<long, BucketAcc>();
        }

        private static readonly string CachePath = Path.Combine(AppConfig.BaseDir, "token_stats_cache.json");
        private static readonly DateTime UnixEpoch = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc);

        private static readonly Regex RxCreatedAt = new Regex("\"created_at\"\\s*:\\s*\"([^\"]+)\"", RegexOptions.Compiled);
        private static readonly Regex RxModel = new Regex("\"model\"\\s*:\\s*\"([^\"]+)\"", RegexOptions.Compiled);
        private static readonly Regex RxIn = new Regex("\"input_tokens\"\\s*:\\s*(\\d+)", RegexOptions.Compiled);
        private static readonly Regex RxCache = new Regex("\"cache_read_tokens\"\\s*:\\s*(\\d+)", RegexOptions.Compiled);
        private static readonly Regex RxOut = new Regex("\"output_tokens\"\\s*:\\s*(\\d+)", RegexOptions.Compiled);

        private readonly object _lock = new object();
        private readonly Dictionary<string, FileCacheEntry> _files = new Dictionary<string, FileCacheEntry>(StringComparer.OrdinalIgnoreCase);
        private UsageSummarySnapshot _latest = new UsageSummarySnapshot { ComputedAtLocal = DateTime.Now };
        private DateTime _lastSaveUtc = DateTime.MinValue;
        private bool _loaded;

        public UsageSummarySnapshot GetLatest()
        {
            lock (_lock)
                return _latest;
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
            if (tokens >= 100000000) return string.Format(CultureInfo.InvariantCulture, "{0:F0}M", tokens / 1000000.0);
            if (tokens >= 10000000) return string.Format(CultureInfo.InvariantCulture, "{0:F1}M", tokens / 1000000.0);
            if (tokens >= 1000000) return string.Format(CultureInfo.InvariantCulture, "{0:F2}M", tokens / 1000000.0);
            if (tokens >= 100000) return string.Format(CultureInfo.InvariantCulture, "{0:F0}K", tokens / 1000.0);
            if (tokens >= 1000) return string.Format(CultureInfo.InvariantCulture, "{0:F1}K", tokens / 1000.0);
            return tokens.ToString(CultureInfo.InvariantCulture);
        }

        public UsageSummarySnapshot Refresh(string brainDir, Dictionary<string, SidebarInfo> sidebarMap, AppConfig cfg)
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
                        // Skip conversations untouched for >8 days (cannot contribute to 5h/Today/7d windows)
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

                        long curLen = fi.Length;
                        long curTicks = fi.LastWriteTimeUtc.Ticks;

                        // Fast path: unchanged file -> 0 bytes read
                        if (entry.Offset == curLen && entry.LastWriteTicks == curTicks)
                            continue;

                        if (curLen < entry.Offset)
                        {
                            // File was truncated/replaced: reset incremental state
                            entry.Offset = 0;
                            entry.Q15.Clear();
                            entry.H1.Clear();
                        }

                        if (ScanIncremental(fp, entry, minKeepQ15, minKeepH1))
                        {
                            entry.LastWriteTicks = curTicks;
                            dirty = true;
                        }
                    }
                }

                // Prune expired buckets and deleted conversations
                var toRemove = new List<string>();
                foreach (var kv in _files)
                {
                    if (!activeCids.Contains(kv.Key))
                    {
                        toRemove.Add(kv.Key);
                        dirty = true;
                        continue;
                    }
                    if (PruneBuckets(kv.Value.Q15, minKeepQ15) | PruneBuckets(kv.Value.H1, minKeepH1))
                        dirty = true;
                }
                foreach (string k in toRemove) _files.Remove(k);

                if (dirty && (nowUtc - _lastSaveUtc).TotalSeconds >= 25)
                {
                    SaveCacheLocked();
                    _lastSaveUtc = nowUtc;
                }

                _latest = BuildSnapshotLocked(nowUtc, sidebarMap, cfg);
                return _latest;
            }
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

                            string model = "";
                            if (isPlanner)
                            {
                                Match mm = RxModel.Match(line);
                                if (mm.Success)
                                {
                                    model = mm.Groups[1].Value;
                                    entry.LastModel = model;
                                }
                            }

                            double qu = ComputeWeightedQu(inp, cache, outp, model, isCp);
                            AddToBucket(entry.H1, h1, inp, cache, outp, isCp, qu);
                            if (q15 >= minKeepQ15)
                                AddToBucket(entry.Q15, q15, inp, cache, outp, isCp, qu);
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

        private UsageSummarySnapshot BuildSnapshotLocked(DateTime nowUtc, Dictionary<string, SidebarInfo> sidebarMap, AppConfig cfg)
        {
            var snap = new UsageSummarySnapshot { ComputedAtLocal = DateTime.Now };

            long nowQ15 = (long)((nowUtc - UnixEpoch).TotalMinutes / 15.0);
            long min5hQ15 = nowQ15 - 19; // 20 x 15-min buckets = exact 5h rolling window

            long nowH1 = (long)((nowUtc - UnixEpoch).TotalHours);
            long min7dH1 = nowH1 - 167; // 168 x 1-hour buckets = exact 7d rolling window

            DateTime localMidnightUtc = DateTime.Today.ToUniversalTime();
            long todayStartH1 = (long)Math.Floor((localMidnightUtc - UnixEpoch).TotalHours);

            snap.Win5h.QuotaCapQu = cfg != null ? cfg.QuotaCap5hQu : 0;
            snap.Win7d.QuotaCapQu = cfg != null ? cfg.QuotaCap7dQu : 0;
            snap.Win5h.EstQuotaPct = -1;
            snap.Win7d.EstQuotaPct = -1;
            snap.WinToday.EstQuotaPct = -1;

            var items = new List<ThreadUsageItem>();
            foreach (var kv in _files)
            {
                string cid = kv.Key;
                FileCacheEntry entry = kv.Value;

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
                else
                {
                    item.InSidebar = false;
                    item.Title = item.CidShort;
                    item.Project = "";
                }

                foreach (var b in entry.Q15.Values)
                {
                    if (b.Key < min5hQ15) continue;
                    item.In5h += b.In;
                    item.Cache5h += b.Cache;
                    item.Out5h += b.Out;
                    item.Turns5h += b.Turns;
                    item.Qu5h += b.Qu;
                    snap.Win5h.CheckpointTurns += b.CpTurns;
                }

                foreach (var b in entry.H1.Values)
                {
                    if (b.Key >= min7dH1)
                    {
                        item.In7d += b.In;
                        item.Cache7d += b.Cache;
                        item.Out7d += b.Out;
                        item.Turns7d += b.Turns;
                        item.Qu7d += b.Qu;
                        snap.Win7d.CheckpointTurns += b.CpTurns;
                    }
                    if (b.Key >= todayStartH1)
                    {
                        item.InToday += b.In;
                        item.CacheToday += b.Cache;
                        item.OutToday += b.Out;
                        item.TurnsToday += b.Turns;
                        item.QuToday += b.Qu;
                        snap.WinToday.CheckpointTurns += b.CpTurns;
                    }
                }

                if (item.Turns7d <= 0 && item.Turns5h <= 0) continue;

                snap.Win5h.InputTokens += item.In5h;
                snap.Win5h.CacheReadTokens += item.Cache5h;
                snap.Win5h.OutputTokens += item.Out5h;
                snap.Win5h.Turns += item.Turns5h;
                snap.Win5h.WeightedQu += item.Qu5h;

                snap.WinToday.InputTokens += item.InToday;
                snap.WinToday.CacheReadTokens += item.CacheToday;
                snap.WinToday.OutputTokens += item.OutToday;
                snap.WinToday.Turns += item.TurnsToday;
                snap.WinToday.WeightedQu += item.QuToday;

                snap.Win7d.InputTokens += item.In7d;
                snap.Win7d.CacheReadTokens += item.Cache7d;
                snap.Win7d.OutputTokens += item.Out7d;
                snap.Win7d.Turns += item.Turns7d;
                snap.Win7d.WeightedQu += item.Qu7d;

                items.Add(item);
            }

            if (snap.Win5h.QuotaCapQu > 0)
                snap.Win5h.EstQuotaPct = snap.Win5h.WeightedQu * 100.0 / snap.Win5h.QuotaCapQu;
            if (snap.Win7d.QuotaCapQu > 0)
                snap.Win7d.EstQuotaPct = snap.Win7d.WeightedQu * 100.0 / snap.Win7d.QuotaCapQu;

            foreach (var it in items)
            {
                if (snap.Win5h.WeightedQu > 0)
                    it.Share5hPct = it.Qu5h * 100.0 / snap.Win5h.WeightedQu;
                if (snap.Win7d.WeightedQu > 0)
                    it.Share7dPct = it.Qu7d * 100.0 / snap.Win7d.WeightedQu;
                if (snap.WinToday.WeightedQu > 0)
                    it.ShareTodayPct = it.QuToday * 100.0 / snap.WinToday.WeightedQu;

                if (snap.Win5h.QuotaCapQu > 0)
                    it.EstQuota5hPct = it.Qu5h * 100.0 / snap.Win5h.QuotaCapQu;
                if (snap.Win7d.QuotaCapQu > 0)
                    it.EstQuota7dPct = it.Qu7d * 100.0 / snap.Win7d.QuotaCapQu;
            }

            items.Sort((a, b) =>
            {
                int c = b.Qu5h.CompareTo(a.Qu5h);
                if (c != 0) return c;
                return b.Qu7d.CompareTo(a.Qu7d);
            });
            snap.Threads = items;
            return snap;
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
                        LastModel = GetStr(d, "m")
                    };
                    LoadBucketArray(d, "q15", e.Q15);
                    LoadBucketArray(d, "h1", e.H1);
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
                        { "q15", SerializeBuckets(e.Q15) },
                        { "h1", SerializeBuckets(e.H1) }
                    };
                }
                var payload = new Dictionary<string, object>
                {
                    { "v", 1 },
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
            var arr = arrObj as object[];
            if (arr == null) return;
            foreach (object rowObj in arr)
            {
                var row = rowObj as object[];
                if (row == null || row.Length < 7) continue;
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
