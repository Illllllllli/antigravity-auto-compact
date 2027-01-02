using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace AntigravityAutoCompact
{
    internal sealed class CodexStatsStore
    {
        private sealed class BucketAcc
        {
            public long Key;
            public long In;
            public long Cache;
            public long Out;
            public int Turns;
            public double Qu;
        }

        private sealed class FileCacheEntry
        {
            public long Offset;
            public long LastWriteTicks;
            public bool MetaProbed;
            public string SessionId = "";
            public string ProjectName = "";
            public string Model = "";
            public long LastTotalTokens;
            public Dictionary<long, BucketAcc> Q15 = new Dictionary<long, BucketAcc>();
            public Dictionary<long, BucketAcc> H1 = new Dictionary<long, BucketAcc>();
        }

        private const int CacheVersion = 2;
        private const int ReadChunkBytes = 262144; // 256 KB
        private const int MaxInterestingLineBytes = 16384; // token_count lines are ~600 bytes

        private static readonly string CachePath = Path.Combine(AppConfig.BaseDir, "codex_stats_cache.json");
        private static readonly DateTime UnixEpoch = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        private static readonly byte[] NeedleTokenCount = Encoding.ASCII.GetBytes("\"token_count\"");

        private static readonly Regex RxSessionId = new Regex("\"(?:session_id|id)\"\\s*:\\s*\"([0-9a-fA-F\\-]{8,})\"", RegexOptions.Compiled);
        private static readonly Regex RxCwd = new Regex("\"cwd\"\\s*:\\s*\"([^\"]+)\"", RegexOptions.Compiled);
        private static readonly Regex RxModel = new Regex("\"model\"\\s*:\\s*\"([^\"]+)\"", RegexOptions.Compiled);
        private static readonly Regex RxAuthMode = new Regex("\"auth_mode\"\\s*:\\s*\"([^\"]+)\"", RegexOptions.Compiled);
        private static readonly Regex RxRolloutId = new Regex("([0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12})", RegexOptions.Compiled);

        private readonly object _lock = new object();
        private readonly Dictionary<string, FileCacheEntry> _files = new Dictionary<string, FileCacheEntry>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, string> _sessionTitles = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        private long _indexLastLen = -1;
        private long _indexLastTicks = -1;

        private OfficialPoolQuota _official = new OfficialPoolQuota();
        private DateTime _officialFetchedAtUtc = DateTime.MinValue;
        private string _planName = "";
        private string _authMode = "";
        private string _codexHome = "";

        private PoolUsageSummary _latest = new PoolUsageSummary();
        private DateTime _lastSaveUtc = DateTime.MinValue;
        private bool _loaded;

        public PoolUsageSummary GetLatest(out DateTime officialFetchedAtUtc, out string planName, out string authMode, out string codexHome)
        {
            lock (_lock)
            {
                officialFetchedAtUtc = _officialFetchedAtUtc;
                planName = _planName ?? "";
                authMode = _authMode ?? "";
                codexHome = _codexHome ?? "";
                return _latest;
            }
        }

        public PoolUsageSummary Refresh(string codexHome)
        {
            lock (_lock)
            {
                if (!_loaded)
                {
                    LoadCacheLocked();
                    _loaded = true;
                }

                _codexHome = codexHome ?? "";
                DateTime nowUtc = DateTime.UtcNow;
                long nowQ15 = (long)((nowUtc - UnixEpoch).TotalMinutes / 15.0);
                long nowH1 = (long)((nowUtc - UnixEpoch).TotalHours);
                long minKeepQ15 = nowQ15 - 96;
                long minKeepH1 = nowH1 - 192;

                if (string.IsNullOrEmpty(codexHome) || !Directory.Exists(codexHome))
                {
                    _authMode = "";
                    _latest = BuildPoolSummaryLocked(nowUtc);
                    return _latest;
                }

                _authMode = ReadAuthMode(Path.Combine(codexHome, "auth.json"));
                RefreshSessionIndexLocked(Path.Combine(codexHome, "session_index.jsonl"));

                bool dirty = false;
                var activeKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                string sessionsDir = Path.Combine(codexHome, "sessions");

                if (Directory.Exists(sessionsDir))
                {
                    var rolloutFiles = CollectRecentRollouts(sessionsDir, nowUtc.AddDays(-8.5));
                    foreach (FileInfo fi in rolloutFiles)
                    {
                        string relKey = MakeRelativeKey(sessionsDir, fi.FullName);
                        activeKeys.Add(relKey);

                        FileCacheEntry entry;
                        if (!_files.TryGetValue(relKey, out entry))
                        {
                            entry = new FileCacheEntry();
                            _files[relKey] = entry;
                        }

                        if (!entry.MetaProbed)
                        {
                            ProbeSessionHeader(fi.FullName, fi.Name, entry);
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
                            entry.LastTotalTokens = 0;
                            entry.Q15.Clear();
                            entry.H1.Clear();
                        }

                        if (ScanIncrementalFastLocked(fi.FullName, entry, minKeepQ15, minKeepH1))
                        {
                            entry.LastWriteTicks = curTicks;
                            dirty = true;
                        }
                    }
                }

                var toRemove = new List<string>();
                foreach (var kv in _files)
                {
                    if (!activeKeys.Contains(kv.Key))
                    {
                        toRemove.Add(kv.Key);
                        dirty = true;
                        continue;
                    }
                    bool p = PruneBuckets(kv.Value.Q15, minKeepQ15) |
                             PruneBuckets(kv.Value.H1, minKeepH1);
                    if (p) dirty = true;
                }
                foreach (string k in toRemove) _files.Remove(k);

                if (dirty && (nowUtc - _lastSaveUtc).TotalSeconds >= 25)
                {
                    SaveCacheLocked();
                    _lastSaveUtc = nowUtc;
                }

                _latest = BuildPoolSummaryLocked(nowUtc);
                return _latest;
            }
        }

        private static string MakeRelativeKey(string rootDir, string fullPath)
        {
            if (fullPath.StartsWith(rootDir, StringComparison.OrdinalIgnoreCase))
            {
                string rel = fullPath.Substring(rootDir.Length).TrimStart('\\', '/');
                if (rel.Length > 0) return rel.ToLowerInvariant();
            }
            return fullPath.ToLowerInvariant();
        }

        private static List<FileInfo> CollectRecentRollouts(string sessionsDir, DateTime cutoffUtc)
        {
            var result = new List<FileInfo>();
            var stack = new Stack<string>();
            stack.Push(sessionsDir);
            while (stack.Count > 0)
            {
                string dir = stack.Pop();
                try
                {
                    foreach (string sub in Directory.GetDirectories(dir))
                        stack.Push(sub);
                    foreach (string fp in Directory.GetFiles(dir, "rollout-*.jsonl"))
                    {
                        try
                        {
                            var fi = new FileInfo(fp);
                            if (fi.Exists && fi.Length > 0 && fi.LastWriteTimeUtc >= cutoffUtc)
                                result.Add(fi);
                        }
                        catch { }
                    }
                }
                catch { }
            }
            return result;
        }

        private static string ReadAuthMode(string authPath)
        {
            try
            {
                if (!File.Exists(authPath)) return "";
                using (var fs = new FileStream(authPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                {
                    int cap = (int)Math.Min(4096L, fs.Length);
                    if (cap <= 0) return "";
                    byte[] buf = new byte[cap];
                    int n = fs.Read(buf, 0, cap);
                    string text = Encoding.UTF8.GetString(buf, 0, n);
                    Match m = RxAuthMode.Match(text);
                    return m.Success ? m.Groups[1].Value.Trim().ToLowerInvariant() : "";
                }
            }
            catch { return ""; }
        }

        private void RefreshSessionIndexLocked(string indexPath)
        {
            try
            {
                if (!File.Exists(indexPath)) return;
                var fi = new FileInfo(indexPath);
                if (fi.Length == _indexLastLen && fi.LastWriteTimeUtc.Ticks == _indexLastTicks)
                    return;

                var ser = new JavaScriptSerializer { MaxJsonLength = 4 * 1024 * 1024 };
                using (var fs = new FileStream(indexPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                using (var sr = new StreamReader(fs, Encoding.UTF8, false, 16384))
                {
                    string line;
                    while ((line = sr.ReadLine()) != null)
                    {
                        if (line.Length < 10) continue;
                        try
                        {
                            var d = ser.Deserialize<Dictionary<string, object>>(line);
                            if (d == null) continue;
                            string id = GetStr(d, "id").Trim().ToLowerInvariant();
                            string name = GetStr(d, "thread_name").Trim();
                            if (!string.IsNullOrEmpty(id) && !string.IsNullOrEmpty(name))
                                _sessionTitles[id] = name;
                        }
                        catch { }
                    }
                }
                _indexLastLen = fi.Length;
                _indexLastTicks = fi.LastWriteTimeUtc.Ticks;
            }
            catch { }
        }

        private static void ProbeSessionHeader(string fp, string fileName, FileCacheEntry entry)
        {
            try
            {
                using (var fs = new FileStream(fp, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                {
                    int cap = (int)Math.Min(16384L, fs.Length);
                    if (cap > 0)
                    {
                        byte[] buf = new byte[cap];
                        int n = fs.Read(buf, 0, cap);
                        string head = Encoding.UTF8.GetString(buf, 0, n);

                        Match mId = RxSessionId.Match(head);
                        if (mId.Success)
                            entry.SessionId = mId.Groups[1].Value.ToLowerInvariant();

                        Match mCwd = RxCwd.Match(head);
                        if (mCwd.Success)
                        {
                            string cwd = mCwd.Groups[1].Value.Replace("\\\\", "\\").TrimEnd('\\', '/');
                            if (cwd.Length > 0)
                            {
                                try { entry.ProjectName = Path.GetFileName(cwd); }
                                catch { entry.ProjectName = ""; }
                            }
                        }

                        Match mMod = RxModel.Match(head);
                        if (mMod.Success)
                            entry.Model = mMod.Groups[1].Value;
                    }
                }
            }
            catch { }

            if (string.IsNullOrEmpty(entry.SessionId))
            {
                Match fm = RxRolloutId.Match(fileName ?? "");
                entry.SessionId = fm.Success ? fm.Groups[1].Value.ToLowerInvariant() : (fileName ?? "").ToLowerInvariant();
            }
        }

        private bool ScanIncrementalFastLocked(string fp, FileCacheEntry entry, long minKeepQ15, long minKeepH1)
        {
            try
            {
                using (var fs = new FileStream(fp, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                {
                    long len = fs.Length;
                    if (entry.Offset >= len) return false;
                    fs.Seek(entry.Offset, SeekOrigin.Begin);

                    byte[] chunk = new byte[ReadChunkBytes];
                    byte[] lineBuf = new byte[MaxInterestingLineBytes];
                    int lineLen = 0;
                    bool skippingLong = false;
                    long filePos = entry.Offset;
                    long lastCompleteOffset = entry.Offset;
                    JavaScriptSerializer ser = null;

                    int read;
                    while ((read = fs.Read(chunk, 0, chunk.Length)) > 0)
                    {
                        int segStart = 0;
                        for (int i = 0; i < read; i++)
                        {
                            if (chunk[i] != (byte)'\n') continue;

                            int segLen = i - segStart;
                            if (!skippingLong && segLen > 0)
                            {
                                if (lineLen + segLen <= MaxInterestingLineBytes)
                                {
                                    Buffer.BlockCopy(chunk, segStart, lineBuf, lineLen, segLen);
                                    lineLen += segLen;
                                }
                                else
                                {
                                    skippingLong = true;
                                }
                            }

                            if (!skippingLong && lineLen >= 80 && ContainsAscii(lineBuf, lineLen, NeedleTokenCount))
                            {
                                string line = Encoding.UTF8.GetString(lineBuf, 0, lineLen);
                                if (ser == null) ser = new JavaScriptSerializer { MaxJsonLength = 1024 * 1024 };
                                ProcessTokenCountLineLocked(line, ser, entry, minKeepQ15, minKeepH1);
                            }

                            lineLen = 0;
                            skippingLong = false;
                            segStart = i + 1;
                            lastCompleteOffset = filePos + i + 1;
                        }

                        int tailLen = read - segStart;
                        if (tailLen > 0 && !skippingLong)
                        {
                            if (lineLen + tailLen <= MaxInterestingLineBytes)
                            {
                                Buffer.BlockCopy(chunk, segStart, lineBuf, lineLen, tailLen);
                                lineLen += tailLen;
                            }
                            else
                            {
                                skippingLong = true;
                            }
                        }

                        filePos += read;
                    }

                    // If file ends without trailing newline and a complete small line was read, leave offset at lastCompleteOffset
                    if (lastCompleteOffset > entry.Offset)
                    {
                        entry.Offset = lastCompleteOffset;
                        return true;
                    }
                    return false;
                }
            }
            catch
            {
                return false;
            }
        }

        private static bool ContainsAscii(byte[] haystack, int haystackLen, byte[] needle)
        {
            int nLen = needle.Length;
            if (nLen == 0 || haystackLen < nLen) return false;
            byte first = needle[0];
            int max = haystackLen - nLen;
            for (int i = 0; i <= max; i++)
            {
                if (haystack[i] != first) continue;
                int j = 1;
                while (j < nLen && haystack[i + j] == needle[j]) j++;
                if (j == nLen) return true;
            }
            return false;
        }

        private void ProcessTokenCountLineLocked(
            string line,
            JavaScriptSerializer ser,
            FileCacheEntry entry,
            long minKeepQ15,
            long minKeepH1)
        {
            // Subscription ChatGPT OAuth turns always carry non-null rate_limits with used_percent.
            // API-key turns have primary:null, secondary:null and are intentionally excluded.
            if (line.IndexOf("\"used_percent\"", StringComparison.Ordinal) < 0) return;

            Dictionary<string, object> root;
            try { root = ser.Deserialize<Dictionary<string, object>>(line); }
            catch { return; }
            if (root == null) return;

            string tsStr = GetStr(root, "timestamp");
            DateTime tsUtc;
            if (string.IsNullOrEmpty(tsStr) || !DateTime.TryParse(
                tsStr,
                CultureInfo.InvariantCulture,
                DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal,
                out tsUtc))
                return;

            var payload = GetDict(root, "payload");
            if (payload == null) return;
            if (!string.Equals(GetStr(payload, "type"), "token_count", StringComparison.Ordinal)) return;

            var rl = GetDict(payload, "rate_limits");
            if (rl == null) return;

            var primary = GetDict(rl, "primary");
            var secondary = GetDict(rl, "secondary");
            if (primary == null && secondary == null) return;

            // Update latest official Codex quota from newest timestamped event
            if (tsUtc >= _officialFetchedAtUtc)
            {
                var snap = new OfficialPoolQuota();
                ApplyCodexRateLimitBucket(primary, true, snap);
                ApplyCodexRateLimitBucket(secondary, false, snap);
                if (snap.Win5h.HasData || snap.Weekly.HasData)
                {
                    _official = snap;
                    _officialFetchedAtUtc = tsUtc;
                    string pt = GetStr(rl, "plan_type").Trim();
                    if (!string.IsNullOrEmpty(pt))
                        _planName = FormatPlanType(pt);
                    else if (string.IsNullOrEmpty(_planName))
                        _planName = "ChatGPT";
                }
            }

            long h1 = (long)((tsUtc - UnixEpoch).TotalHours);
            if (h1 < minKeepH1) return;
            long q15 = (long)((tsUtc - UnixEpoch).TotalMinutes / 15.0);

            var info = GetDict(payload, "info");
            if (info == null) return;

            var totalUsage = GetDict(info, "total_token_usage");
            if (totalUsage != null)
            {
                long tot = GetLong(totalUsage, "total_tokens");
                if (tot > 0)
                {
                    if (tot == entry.LastTotalTokens) return; // deduplicate identical token_count refreshes
                    entry.LastTotalTokens = tot;
                }
            }

            var lastUsage = GetDict(info, "last_token_usage");
            if (lastUsage == null) return;

            long rawIn = GetLong(lastUsage, "input_tokens");
            long cached = GetLong(lastUsage, "cached_input_tokens");
            long outp = GetLong(lastUsage, "output_tokens");
            if (rawIn <= 0 && cached <= 0 && outp <= 0) return;

            long uncachedIn = Math.Max(0L, rawIn - cached);
            double qu = uncachedIn * 1.0 + cached * 0.1 + outp * 5.0;

            AddToBucket(entry.H1, h1, uncachedIn, cached, outp, qu);
            if (q15 >= minKeepQ15)
                AddToBucket(entry.Q15, q15, uncachedIn, cached, outp, qu);
        }

        private static void ApplyCodexRateLimitBucket(Dictionary<string, object> limObj, bool isPrimary, OfficialPoolQuota dest)
        {
            if (limObj == null) return;
            double usedPct;
            if (!TryGetDouble(limObj, "used_percent", out usedPct)) return;

            long winMin = GetLong(limObj, "window_minutes");
            long resetsEpoch = GetLong(limObj, "resets_at");

            var lim = new PoolQuotaLimit
            {
                HasData = true,
                RemainingPct = Math.Max(0.0, Math.Min(100.0, 100.0 - usedPct)),
                ResetsAtUtc = resetsEpoch > 1000000000L ? UnixEpoch.AddSeconds(resetsEpoch) : DateTime.MinValue
            };

            if (winMin > 0 && winMin <= 600)
                dest.Win5h = lim;
            else if (winMin >= 4320)
                dest.Weekly = lim;
            else if (isPrimary)
                dest.Win5h = lim;
            else
                dest.Weekly = lim;
        }

        private static string FormatPlanType(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return "ChatGPT";
            string s = raw.Trim();
            if (s.Equals("plus", StringComparison.OrdinalIgnoreCase)) return "ChatGPT Plus";
            if (s.Equals("pro", StringComparison.OrdinalIgnoreCase)) return "ChatGPT Pro";
            if (s.Equals("team", StringComparison.OrdinalIgnoreCase)) return "ChatGPT Team";
            if (s.Equals("enterprise", StringComparison.OrdinalIgnoreCase)) return "ChatGPT Enterprise";
            if (s.Equals("free", StringComparison.OrdinalIgnoreCase)) return "ChatGPT Free";
            return "ChatGPT " + s;
        }

        private static void AddToBucket(Dictionary<long, BucketAcc> map, long key, long inp, long cache, long outp, double qu)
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

        private PoolUsageSummary BuildPoolSummaryLocked(DateTime nowUtc)
        {
            var pool = new PoolUsageSummary
            {
                OfficialFetchedAtUtc = _officialFetchedAtUtc,
                OfficialPlanName = _planName ?? ""
            };

            DateTime cycleStart5hUtc = nowUtc.AddHours(-5);
            if (_official != null && _official.Win5h.HasData)
            {
                pool.Win5h.HasOfficialQuota = true;
                pool.Win5h.OfficialRemainingPct = _official.Win5h.RemainingPct;
                pool.Win5h.OfficialUsedPct = _official.Win5h.UsedPct;
                pool.Win5h.ResetsAtUtc = _official.Win5h.ResetsAtUtc;
                if (_official.Win5h.HasResetTime)
                {
                    if (_official.Win5h.ResetsAtUtc <= nowUtc)
                        pool.Win5h.OfficialExpired = true;
                    else
                        cycleStart5hUtc = _official.Win5h.ResetsAtUtc.AddHours(-5);
                }
            }
            pool.Win5h.CycleStartUtc = cycleStart5hUtc;

            DateTime cycleStart7dUtc = nowUtc.AddDays(-7);
            if (_official != null && _official.Weekly.HasData)
            {
                pool.Win7d.HasOfficialQuota = true;
                pool.Win7d.OfficialRemainingPct = _official.Weekly.RemainingPct;
                pool.Win7d.OfficialUsedPct = _official.Weekly.UsedPct;
                pool.Win7d.ResetsAtUtc = _official.Weekly.ResetsAtUtc;
                if (_official.Weekly.HasResetTime)
                {
                    if (_official.Weekly.ResetsAtUtc <= nowUtc)
                        pool.Win7d.OfficialExpired = true;
                    else
                        cycleStart7dUtc = _official.Weekly.ResetsAtUtc.AddDays(-7);
                }
            }
            pool.Win7d.CycleStartUtc = cycleStart7dUtc;

            long min5hQ15 = (long)Math.Floor((cycleStart5hUtc - UnixEpoch).TotalMinutes / 15.0);
            long min7dH1 = (long)Math.Floor((cycleStart7dUtc - UnixEpoch).TotalHours);

            // Group by SessionId (in case multiple rollout files belong to one thread)
            var bySession = new Dictionary<string, ThreadUsageItem>(StringComparer.OrdinalIgnoreCase);

            foreach (var kv in _files)
            {
                FileCacheEntry entry = kv.Value;
                if (entry.Q15.Count == 0 && entry.H1.Count == 0) continue;

                long in5 = 0, ca5 = 0, out5 = 0;
                int t5 = 0;
                double qu5 = 0;
                foreach (var b in entry.Q15.Values)
                {
                    if (b.Key < min5hQ15) continue;
                    in5 += b.In;
                    ca5 += b.Cache;
                    out5 += b.Out;
                    t5 += b.Turns;
                    qu5 += b.Qu;
                }

                long in7 = 0, ca7 = 0, out7 = 0;
                int t7 = 0;
                double qu7 = 0;
                foreach (var b in entry.H1.Values)
                {
                    if (b.Key < min7dH1) continue;
                    in7 += b.In;
                    ca7 += b.Cache;
                    out7 += b.Out;
                    t7 += b.Turns;
                    qu7 += b.Qu;
                }

                if (t5 <= 0 && t7 <= 0) continue;

                string sid = string.IsNullOrEmpty(entry.SessionId) ? kv.Key : entry.SessionId;
                string shortId = sid.Length >= 8 ? sid.Substring(0, 8) : sid;

                ThreadUsageItem item;
                if (!bySession.TryGetValue(sid, out item))
                {
                    string title;
                    bool hasTitle = _sessionTitles.TryGetValue(sid, out title) && !string.IsNullOrEmpty(title);
                    item = new ThreadUsageItem
                    {
                        Cid = sid,
                        CidShort = shortId,
                        Title = hasTitle ? title : shortId,
                        Project = entry.ProjectName ?? "",
                        InSidebar = hasTitle,
                        PrimaryModel = entry.Model ?? "Codex",
                        EstQuota5hPct = -1,
                        EstQuota7dPct = -1
                    };
                    bySession[sid] = item;
                }
                else if (string.IsNullOrEmpty(item.Project) && !string.IsNullOrEmpty(entry.ProjectName))
                {
                    item.Project = entry.ProjectName;
                }

                item.In5h += in5;
                item.Cache5h += ca5;
                item.Out5h += out5;
                item.Turns5h += t5;
                item.Qu5h += qu5;

                item.In7d += in7;
                item.Cache7d += ca7;
                item.Out7d += out7;
                item.Turns7d += t7;
                item.Qu7d += qu7;
            }

            var items = new List<ThreadUsageItem>(bySession.Values);
            foreach (var it in items)
            {
                pool.Win5h.InputTokens += it.In5h;
                pool.Win5h.CacheReadTokens += it.Cache5h;
                pool.Win5h.OutputTokens += it.Out5h;
                pool.Win5h.Turns += it.Turns5h;
                pool.Win5h.WeightedQu += it.Qu5h;

                pool.Win7d.InputTokens += it.In7d;
                pool.Win7d.CacheReadTokens += it.Cache7d;
                pool.Win7d.OutputTokens += it.Out7d;
                pool.Win7d.Turns += it.Turns7d;
                pool.Win7d.WeightedQu += it.Qu7d;
            }

            bool valid5hOff = pool.Win5h.HasOfficialQuota && !pool.Win5h.OfficialExpired;
            bool valid7dOff = pool.Win7d.HasOfficialQuota && !pool.Win7d.OfficialExpired;

            foreach (var it in items)
            {
                if (pool.Win5h.WeightedQu > 0)
                    it.Share5hPct = it.Qu5h * 100.0 / pool.Win5h.WeightedQu;
                if (pool.Win7d.WeightedQu > 0)
                    it.Share7dPct = it.Qu7d * 100.0 / pool.Win7d.WeightedQu;
                if (valid5hOff)
                    it.EstQuota5hPct = (pool.Win5h.WeightedQu > 0 && pool.Win5h.OfficialUsedPct > 0)
                        ? (pool.Win5h.OfficialUsedPct * (it.Qu5h / pool.Win5h.WeightedQu))
                        : 0.0;
                if (valid7dOff)
                    it.EstQuota7dPct = (pool.Win7d.WeightedQu > 0 && pool.Win7d.OfficialUsedPct > 0)
                        ? (pool.Win7d.OfficialUsedPct * (it.Qu7d / pool.Win7d.WeightedQu))
                        : 0.0;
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

                var offObj = GetDict(root, "official");
                if (offObj != null)
                {
                    long at = GetLong(offObj, "at");
                    if (at > 0) _officialFetchedAtUtc = new DateTime(at, DateTimeKind.Utc);
                    _planName = GetStr(offObj, "plan");
                    _official.Win5h = DeserializeLimit(offObj, "w5");
                    _official.Weekly = DeserializeLimit(offObj, "w7");
                }

                if (GetLong(root, "v") != CacheVersion) return;

                var filesDict = GetDict(root, "files");
                if (filesDict == null) return;

                foreach (var kv in filesDict)
                {
                    var d = kv.Value as Dictionary<string, object>;
                    if (d == null) continue;
                    var e = new FileCacheEntry
                    {
                        Offset = GetLong(d, "off"),
                        LastWriteTicks = GetLong(d, "mt"),
                        MetaProbed = GetLong(d, "mp") != 0,
                        SessionId = GetStr(d, "sid"),
                        ProjectName = GetStr(d, "prj"),
                        Model = GetStr(d, "m"),
                        LastTotalTokens = GetLong(d, "lt")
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
                        { "mp", e.MetaProbed ? 1 : 0 },
                        { "sid", e.SessionId ?? "" },
                        { "prj", e.ProjectName ?? "" },
                        { "m", e.Model ?? "" },
                        { "lt", e.LastTotalTokens },
                        { "q15", SerializeBuckets(e.Q15) },
                        { "h1", SerializeBuckets(e.H1) }
                    };
                }
                var payload = new Dictionary<string, object>
                {
                    { "v", CacheVersion },
                    { "official", new Dictionary<string, object>
                        {
                            { "at", _officialFetchedAtUtc > DateTime.MinValue ? _officialFetchedAtUtc.Ticks : 0L },
                            { "plan", _planName ?? "" },
                            { "w5", SerializeLimit(_official.Win5h) },
                            { "w7", SerializeLimit(_official.Weekly) }
                        }
                    },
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

        private static Dictionary<string, object> SerializeLimit(PoolQuotaLimit lim)
        {
            return new Dictionary<string, object>
            {
                { "ok", lim.HasData ? 1 : 0 },
                { "rem", Math.Round(lim.RemainingPct, 1) },
                { "rst", lim.HasResetTime ? lim.ResetsAtUtc.Ticks : 0L }
            };
        }

        private static PoolQuotaLimit DeserializeLimit(Dictionary<string, object> parent, string key)
        {
            var lim = new PoolQuotaLimit();
            var d = GetDict(parent, key);
            if (d == null) return lim;
            lim.HasData = GetLong(d, "ok") != 0;
            double rem;
            if (TryGetDouble(d, "rem", out rem)) lim.RemainingPct = rem;
            long rst = GetLong(d, "rst");
            if (rst > 0) lim.ResetsAtUtc = new DateTime(rst, DateTimeKind.Utc);
            return lim;
        }

        private static List<object> SerializeBuckets(Dictionary<long, BucketAcc> map)
        {
            var list = new List<object>(map.Count);
            foreach (var b in map.Values)
            {
                list.Add(new object[] { b.Key, b.In, b.Cache, b.Out, b.Turns, Math.Round(b.Qu, 1) });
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
                if (row == null || row.Count < 6) continue;
                long bk = Convert.ToInt64(row[0], CultureInfo.InvariantCulture);
                dest[bk] = new BucketAcc
                {
                    Key = bk,
                    In = Convert.ToInt64(row[1], CultureInfo.InvariantCulture),
                    Cache = Convert.ToInt64(row[2], CultureInfo.InvariantCulture),
                    Out = Convert.ToInt64(row[3], CultureInfo.InvariantCulture),
                    Turns = Convert.ToInt32(row[4], CultureInfo.InvariantCulture),
                    Qu = Convert.ToDouble(row[5], CultureInfo.InvariantCulture)
                };
            }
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

        private static bool TryGetDouble(Dictionary<string, object> d, string k, out double val)
        {
            val = 0;
            object v;
            if (d == null || !d.TryGetValue(k, out v) || v == null) return false;
            return double.TryParse(v.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out val);
        }

        private static string GetStr(Dictionary<string, object> d, string k)
        {
            object v;
            return (d != null && d.TryGetValue(k, out v) && v != null) ? v.ToString() : "";
        }
    }
}
