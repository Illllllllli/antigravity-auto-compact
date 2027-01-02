using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;

namespace AntigravityAutoCompact
{
    internal sealed class BridgeThreadEntry
    {
        public string App = "";
        public string Id = "";
        public string ShortId = "";
        public string Title = "";
        public string Project = "";
        public string Cwd = "";
        public string Status = "idle";
        public int CtxK;
        public int AgeSec;
        public bool InSidebar;
    }

    internal sealed class BridgeJob
    {
        public string JobId = "";
        public string TargetApp = "";
        public string TargetId = "";
        public string FromApp = "";
        public string FromId = "";
        public string FromTitle = "";
        public string Kind = "sync";
        public string MatchToken = "";
        public string Text = "";
        public bool ForceSend = true;
        public long CreatedUnixMs;
        public int Attempts;
        public long NextTryUnixMs;
    }

    internal static class BridgeEngine
    {
        private const int ATTACH_PARENT_PROCESS = -1;

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool AttachConsole(int dwProcessId);

        public static readonly string InboxDir = Path.Combine(AppConfig.BaseDir, "bridge_inbox");
        public static readonly string OutboxDir = Path.Combine(AppConfig.BaseDir, "bridge_outbox");
        public static readonly string StatePath = Path.Combine(AppConfig.BaseDir, "bridge_state.json");
        public static readonly string BridgeLogPath = Path.Combine(AppConfig.BaseDir, "bridge.log");

        private static readonly string BrainDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            ".gemini", "antigravity", "brain");

        private static readonly DateTime UnixEpoch = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        private static readonly Regex UuidRe = new Regex(@"[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}", RegexOptions.Compiled);
        private static readonly Regex CwdRe = new Regex("\"cwd\"\\s*:\\s*\"((?:[^\"\\\\]|\\\\.)*)\"", RegexOptions.Compiled);
        private static readonly Regex QueuedMsgIdRe = new Regex(@"Queued message\s+([0-9a-fA-F-]+)", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        private static readonly object LogLock = new object();

        private static long NowUnixMs()
        {
            return (long)(DateTime.UtcNow - UnixEpoch).TotalMilliseconds;
        }

        private static void LogBridge(string msg)
        {
            lock (LogLock)
            {
                try
                {
                    string line = string.Format("[{0:yyyy-MM-dd HH:mm:ss}] {1}{2}", DateTime.Now, msg, Environment.NewLine);
                    File.AppendAllText(BridgeLogPath, line, new UTF8Encoding(false));
                }
                catch { }
            }
        }

        private static void PrepareConsole()
        {
            try
            {
                if (!Console.IsOutputRedirected)
                    AttachConsole(ATTACH_PARENT_PROCESS);
            }
            catch { }
            try
            {
                var utf8 = new UTF8Encoding(false);
                if (Console.IsOutputRedirected)
                    Console.SetOut(new StreamWriter(Console.OpenStandardOutput(), utf8) { AutoFlush = true });
                else
                    Console.OutputEncoding = utf8;
            }
            catch { }
            try
            {
                var utf8 = new UTF8Encoding(false);
                if (Console.IsInputRedirected)
                    Console.SetIn(new StreamReader(Console.OpenStandardInput(), utf8));
                else
                    Console.InputEncoding = utf8;
            }
            catch { }
        }

        private static void WriteOutput(string text, string outFile)
        {
            if (!string.IsNullOrEmpty(outFile))
            {
                try
                {
                    string dir = Path.GetDirectoryName(Path.GetFullPath(outFile));
                    if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                        Directory.CreateDirectory(dir);
                    File.WriteAllText(outFile, text, new UTF8Encoding(false));
                }
                catch { }
            }
            try { Console.WriteLine(text); } catch { }
        }

        public static int RunCli(string[] args)
        {
            PrepareConsole();
            AppConfig.EnsureExists();
            AppConfig cfg = AppConfig.Load();

            // args[0] is "--bridge"
            string sub = (args.Length >= 2) ? (args[1] ?? "").Trim().ToLowerInvariant() : "help";
            string outFile = GetFlagValue(args, "--out", "");

            try
            {
                if (sub == "list" || sub == "ls")
                    return HandleList(args, cfg, outFile);
                if (sub == "read" || sub == "tail" || sub == "cat")
                    return HandleRead(args, cfg, outFile);
                if (sub == "send")
                    return HandleSend(args, cfg, outFile);
                if (sub == "reset")
                    return HandleReset(outFile);
                if (sub == "status")
                    return HandleStatus(cfg, outFile);

                WriteOutput(GetHelpText(), outFile);
                return sub == "help" || sub == "-h" || sub == "--help" ? 0 : 2;
            }
            catch (Exception ex)
            {
                LogBridge("ERR:EXCEPTION sub=" + sub + " msg=" + ex.Message);
                WriteOutput("ERR:EXCEPTION " + ex.Message, outFile);
                return 1;
            }
        }

        private static string GetHelpText()
        {
            return
                "Antigravity Auto-Compact Cross-App Bridge (v" + AppConfig.AppVersion + ")\r\n" +
                "Usage:\r\n" +
                "  AntigravityAutoCompact.exe --bridge list [--project <keyword>] [--app all|antigravity|codex] [--json] [--out <file>]\r\n" +
                "  AntigravityAutoCompact.exe --bridge read [--app <codex|antigravity>] --id <uuid_or_prefix>\r\n" +
                "      [--last <n>] [--max-chars <n>] [--include-tools] [--full] [--json] [--out <file>]\r\n" +
                "  AntigravityAutoCompact.exe --bridge send --to <codex|antigravity> --id <uuid_or_prefix> (--message <text> | --file <path>)\r\n" +
                "      [--from-app <antigravity|codex>] [--from-id <uuid>] [--from-title <title>]\r\n" +
                "      [--kind <sync|review|question|handoff|reply|note>] [--max-rounds <n>] [--wait-sec <n>] [--no-envelope] [--out <file>]\r\n" +
                "  AntigravityAutoCompact.exe --bridge status [--out <file>]\r\n" +
                "  AntigravityAutoCompact.exe --bridge reset [--out <file>]";
        }

        private static int HandleReset(string outFile)
        {
            try { if (File.Exists(StatePath)) File.Delete(StatePath); } catch { }
            LogBridge("Bridge round-counter state reset");
            WriteOutput("OK:RESET", outFile);
            return 0;
        }

        private static int HandleStatus(AppConfig cfg, string outFile)
        {
            int pending = 0;
            try
            {
                if (Directory.Exists(InboxDir))
                    pending = Directory.GetFiles(InboxDir, "*.json").Length;
            }
            catch { }
            bool daemonRunning = IsDaemonRunning();
            string codexBin = FindCodexExecutable();
            var sb = new StringBuilder();
            sb.AppendFormat("bridge_enabled={0}\r\n", cfg.BridgeEnabled ? "true" : "false");
            sb.AppendFormat("bridge_max_rounds={0}\r\n", cfg.BridgeMaxRounds);
            sb.AppendFormat("daemon_running={0}\r\n", daemonRunning ? "true" : "false");
            sb.AppendFormat("pending_inbox={0}\r\n", pending);
            sb.AppendFormat("codex_home={0}\r\n", cfg.GetEffectiveCodexHome());
            sb.AppendFormat("codex_exe={0}\r\n", string.IsNullOrEmpty(codexBin) ? "(not found)" : codexBin);
            WriteOutput(sb.ToString().TrimEnd(), outFile);
            return 0;
        }

        private static int HandleList(string[] args, AppConfig cfg, string outFile)
        {
            string projectFilter = GetFlagValue(args, "--project", "").Trim();
            string appFilter = NormalizeApp(GetFlagValue(args, "--app", "all"));
            bool asJson = HasFlag(args, "--json");

            var list = new List<BridgeThreadEntry>();
            if (appFilter == "all" || appFilter == "antigravity")
                list.AddRange(ListAntigravityThreads(cfg));
            if (appFilter == "all" || appFilter == "codex")
                list.AddRange(ListCodexThreads(cfg));

            if (!string.IsNullOrEmpty(projectFilter))
            {
                var filtered = new List<BridgeThreadEntry>();
                foreach (var item in list)
                {
                    if (ContainsIgnoreCase(item.Project, projectFilter) ||
                        ContainsIgnoreCase(item.Cwd, projectFilter) ||
                        ContainsIgnoreCase(item.Title, projectFilter))
                    {
                        filtered.Add(item);
                    }
                }
                list = filtered;
            }

            list.Sort((a, b) =>
            {
                int c = a.AgeSec.CompareTo(b.AgeSec);
                if (c != 0) return c;
                return string.Compare(a.App, b.App, StringComparison.OrdinalIgnoreCase);
            });

            if (asJson)
            {
                var arr = new List<Dictionary<string, object>>();
                foreach (var item in list)
                {
                    arr.Add(new Dictionary<string, object>
                    {
                        { "app", item.App },
                        { "id", item.Id },
                        { "short_id", item.ShortId },
                        { "title", item.Title },
                        { "project", item.Project },
                        { "cwd", item.Cwd },
                        { "status", item.Status },
                        { "ctx_k", item.CtxK },
                        { "age_sec", item.AgeSec },
                        { "in_sidebar", item.InSidebar }
                    });
                }
                var ser = new JavaScriptSerializer { MaxJsonLength = 8 * 1024 * 1024 };
                WriteOutput(ser.Serialize(arr), outFile);
                return 0;
            }

            if (list.Count == 0)
            {
                WriteOutput("(no matching threads)", outFile);
                return 0;
            }

            var sb = new StringBuilder();
            sb.AppendLine("APP          | SHORT_ID | STATUS | AGE     | PROJECT              | TITLE | FULL_UUID");
            sb.AppendLine("-------------|----------|--------|---------|----------------------|-------|-------------------------------------");
            foreach (var item in list)
            {
                string ageStr = FormatAge(item.AgeSec);
                string proj = string.IsNullOrEmpty(item.Project) ? "-" : Truncate(item.Project, 20);
                string title = string.IsNullOrEmpty(item.Title) ? item.ShortId : Truncate(item.Title.Replace("\r", " ").Replace("\n", " "), 34);
                sb.AppendFormat("{0,-12} | {1,-8} | {2,-6} | {3,-7} | {4,-20} | {5} | {6}\r\n",
                    item.App, item.ShortId, item.Status, ageStr, proj, title, item.Id);
            }
            WriteOutput(sb.ToString().TrimEnd(), outFile);
            return 0;
        }

        private sealed class BridgeReadMessage
        {
            public string Role = "";
            public string TimeLocal = "";
            public string Phase = "";
            public string Text = "";
            public bool IsToolSummary;
        }

        private static int HandleRead(string[] args, AppConfig cfg, string outFile)
        {
            if (!cfg.BridgeEnabled)
            {
                WriteOutput("ERR:BRIDGE_DISABLED (enable bridge_enabled in config.json)", outFile);
                return 3;
            }

            string idInput = GetFlagValue(args, "--id", "").Trim();
            if (string.IsNullOrEmpty(idInput))
            {
                WriteOutput("ERR:MISSING_ID (pass --id <uuid_or_prefix>)", outFile);
                return 2;
            }

            string rawApp = GetFlagValue(args, "--app", "");
            if (string.IsNullOrEmpty(rawApp)) rawApp = GetFlagValue(args, "--from", "");
            if (string.IsNullOrEmpty(rawApp)) rawApp = GetFlagValue(args, "--target", "");
            string app = NormalizeApp(rawApp);

            int lastN = 8;
            int parsedLast;
            if (int.TryParse(GetFlagValue(args, "--last", "8"), out parsedLast))
                lastN = Math.Max(1, Math.Min(100, parsedLast));

            int maxChars = 2000;
            int parsedMax;
            if (int.TryParse(GetFlagValue(args, "--max-chars", "2000"), out parsedMax))
                maxChars = parsedMax <= 0 ? 0 : Math.Max(100, Math.Min(50000, parsedMax));

            bool includeTools = HasFlag(args, "--include-tools");
            bool useFull = HasFlag(args, "--full");
            bool asJson = HasFlag(args, "--json");

            string resolvedApp = "";
            string fullId = "";
            string title = "";
            string project = "";
            string status = "idle";
            string logPath = "";
            string resolveErr = "";

            if (app == "antigravity" || app == "codex")
            {
                resolvedApp = app;
                if (!ResolveTargetForRead(app, idInput, cfg, useFull, out fullId, out title, out project, out status, out logPath, out resolveErr))
                {
                    WriteOutput("ERR:READ_RESOLVE " + resolveErr, outFile);
                    return 2;
                }
            }
            else
            {
                // Auto-detect app if --app omitted
                string agId, agTitle, agProj, agStatus, agPath, agErr;
                string cxId, cxTitle, cxProj, cxStatus, cxPath, cxErr;
                bool okAg = ResolveTargetForRead("antigravity", idInput, cfg, useFull, out agId, out agTitle, out agProj, out agStatus, out agPath, out agErr);
                bool okCx = ResolveTargetForRead("codex", idInput, cfg, useFull, out cxId, out cxTitle, out cxProj, out cxStatus, out cxPath, out cxErr);
                if (okAg && okCx)
                {
                    WriteOutput("ERR:AMBIGUOUS_APP id='" + idInput + "' exists in both antigravity and codex; pass --app antigravity|codex", outFile);
                    return 2;
                }
                if (okAg)
                {
                    resolvedApp = "antigravity"; fullId = agId; title = agTitle; project = agProj; status = agStatus; logPath = agPath;
                }
                else if (okCx)
                {
                    resolvedApp = "codex"; fullId = cxId; title = cxTitle; project = cxProj; status = cxStatus; logPath = cxPath;
                }
                else
                {
                    WriteOutput("ERR:READ_RESOLVE not found in antigravity (" + agErr + ") or codex (" + cxErr + ")", outFile);
                    return 2;
                }
            }

            List<BridgeReadMessage> allMsgs = resolvedApp == "antigravity"
                ? ReadAntigravityMessages(logPath, includeTools)
                : ReadCodexMessages(logPath, includeTools);

            int totalChatMsgs = 0;
            for (int i = 0; i < allMsgs.Count; i++)
                if (!allMsgs[i].IsToolSummary) totalChatMsgs++;

            // Select tail window containing the last N non-tool (user/assistant) messages,
            // plus any tool summaries interleaved inside that window.
            int startIdx = allMsgs.Count;
            int chatCount = 0;
            for (int i = allMsgs.Count - 1; i >= 0; i--)
            {
                if (!allMsgs[i].IsToolSummary)
                {
                    chatCount++;
                    startIdx = i;
                    if (chatCount >= lastN) break;
                }
            }
            if (chatCount == 0 && allMsgs.Count > 0)
                startIdx = Math.Max(0, allMsgs.Count - lastN);

            var slice = new List<BridgeReadMessage>();
            for (int i = startIdx; i < allMsgs.Count; i++)
            {
                var m = allMsgs[i];
                string txt = m.Text ?? "";
                if (maxChars > 0 && txt.Length > maxChars)
                    txt = txt.Substring(0, maxChars) + string.Format("\n...(已截断，原文共 {0} 字符，可加 --max-chars 0 查看完整内容)", m.Text.Length);
                slice.Add(new BridgeReadMessage
                {
                    Role = m.Role,
                    TimeLocal = m.TimeLocal,
                    Phase = m.Phase,
                    Text = txt,
                    IsToolSummary = m.IsToolSummary
                });
            }

            if (asJson)
            {
                var msgList = new List<Dictionary<string, object>>();
                foreach (var m in slice)
                {
                    msgList.Add(new Dictionary<string, object>
                    {
                        { "role", m.Role },
                        { "time", m.TimeLocal },
                        { "phase", m.Phase },
                        { "text", m.Text }
                    });
                }
                var payload = new Dictionary<string, object>
                {
                    { "app", resolvedApp },
                    { "id", fullId },
                    { "short_id", ShortIdOf(fullId) },
                    { "title", title },
                    { "project", project },
                    { "status", status },
                    { "log_path", logPath },
                    { "total_messages", totalChatMsgs },
                    { "returned_messages", chatCount },
                    { "messages", msgList }
                };
                var ser = new JavaScriptSerializer { MaxJsonLength = 16 * 1024 * 1024 };
                WriteOutput(ser.Serialize(payload), outFile);
                return 0;
            }

            var sb = new StringBuilder();
            sb.AppendFormat("=== BRIDGE READ | {0} | {1} | {2} | project={3} | status={4} | showing {5}/{6} msgs ===\r\n",
                resolvedApp,
                ShortIdOf(fullId),
                string.IsNullOrEmpty(title) ? ShortIdOf(fullId) : title,
                string.IsNullOrEmpty(project) ? "-" : project,
                status,
                chatCount,
                totalChatMsgs);
            sb.AppendFormat("UUID: {0}\r\n", fullId);

            if (slice.Count == 0)
            {
                sb.AppendLine("(no readable messages found)");
                WriteOutput(sb.ToString().TrimEnd(), outFile);
                return 0;
            }

            int idx = 0;
            foreach (var m in slice)
            {
                idx++;
                sb.AppendLine();
                string roleTag = (m.Role ?? "").ToUpperInvariant();
                if (!string.IsNullOrEmpty(m.Phase))
                    roleTag += " (" + m.Phase + ")";
                if (!string.IsNullOrEmpty(m.TimeLocal))
                    sb.AppendFormat("[{0}] {1} | {2}\r\n", idx, m.TimeLocal, roleTag);
                else
                    sb.AppendFormat("[{0}] {1}\r\n", idx, roleTag);
                sb.AppendLine(m.Text);
            }

            WriteOutput(sb.ToString().TrimEnd(), outFile);
            return 0;
        }

        private static bool ResolveTargetForRead(
            string app, string idInput, AppConfig cfg, bool useFull,
            out string fullId, out string title, out string project, out string status, out string logPath, out string err)
        {
            fullId = "";
            title = "";
            project = "";
            status = "idle";
            logPath = "";
            err = "";

            string clean = idInput.Trim().ToLowerInvariant();
            if (clean.Length < 6)
            {
                err = "id too short (provide full UUID or at least 6-char prefix)";
                return false;
            }

            if (app == "antigravity")
            {
                if (!Directory.Exists(BrainDir))
                {
                    err = "brain directory not found";
                    return false;
                }
                var matches = new List<string>();
                foreach (string dir in Directory.GetDirectories(BrainDir))
                {
                    string name = Path.GetFileName(dir).ToLowerInvariant();
                    if (name.Equals(clean, StringComparison.OrdinalIgnoreCase))
                    {
                        matches.Clear();
                        matches.Add(dir);
                        break;
                    }
                    if (name.StartsWith(clean, StringComparison.OrdinalIgnoreCase))
                        matches.Add(dir);
                }
                if (matches.Count == 0)
                {
                    err = "antigravity thread not found for id='" + clean + "'";
                    return false;
                }
                if (matches.Count > 1)
                {
                    err = "ambiguous prefix '" + clean + "' matches " + matches.Count + " antigravity threads";
                    return false;
                }

                string dirPath = matches[0];
                fullId = Path.GetFileName(dirPath).ToLowerInvariant();
                string compactPath = Path.Combine(dirPath, ".system_generated", "logs", "transcript.jsonl");
                string fullPath = Path.Combine(dirPath, ".system_generated", "logs", "transcript_full.jsonl");
                logPath = (useFull && File.Exists(fullPath)) ? fullPath : (File.Exists(compactPath) ? compactPath : fullPath);
                if (!File.Exists(logPath))
                {
                    err = "transcript.jsonl not found for " + fullId;
                    return false;
                }

                var sidebar = UiaEngine.GetSidebarInfoMap();
                SidebarInfo sbInfo;
                if (sidebar.TryGetValue(fullId, out sbInfo) && sbInfo != null)
                {
                    title = sbInfo.Title ?? "";
                    project = sbInfo.Project ?? "";
                }
                if (string.IsNullOrEmpty(title)) title = ShortIdOf(fullId);
                var info = WatcherService.InspectTranscript(compactPath, cfg.MinIdleSec);
                status = (info == null || info.IsIdle) ? "idle" : "busy";
                return true;
            }
            else
            {
                string codexHome = cfg.GetEffectiveCodexHome();
                string sessionsDir = string.IsNullOrEmpty(codexHome) ? "" : Path.Combine(codexHome, "sessions");
                if (string.IsNullOrEmpty(sessionsDir) || !Directory.Exists(sessionsDir))
                {
                    err = "codex sessions directory not found";
                    return false;
                }

                var byId = new Dictionary<string, FileInfo>(StringComparer.OrdinalIgnoreCase);
                var stack = new Stack<string>();
                stack.Push(sessionsDir);
                while (stack.Count > 0)
                {
                    string cur = stack.Pop();
                    try
                    {
                        foreach (string sub in Directory.GetDirectories(cur))
                            stack.Push(sub);
                        foreach (string f in Directory.GetFiles(cur, "rollout-*.jsonl"))
                        {
                            string fn = Path.GetFileName(f);
                            Match m = UuidRe.Match(fn);
                            if (!m.Success) continue;
                            string id = m.Value.ToLowerInvariant();
                            if (!id.StartsWith(clean, StringComparison.OrdinalIgnoreCase)) continue;
                            var fi = new FileInfo(f);
                            FileInfo prev;
                            if (!byId.TryGetValue(id, out prev) || fi.LastWriteTimeUtc > prev.LastWriteTimeUtc)
                                byId[id] = fi;
                        }
                    }
                    catch { }
                }

                if (byId.Count == 0)
                {
                    err = "codex rollout not found for id='" + clean + "'";
                    return false;
                }
                if (byId.Count > 1 && !byId.ContainsKey(clean))
                {
                    err = "ambiguous prefix '" + clean + "' matches " + byId.Count + " codex threads";
                    return false;
                }

                FileInfo targetFi = null;
                if (byId.ContainsKey(clean))
                {
                    fullId = clean;
                    targetFi = byId[clean];
                }
                else
                {
                    foreach (var kv in byId) { fullId = kv.Key; targetFi = kv.Value; break; }
                }

                logPath = targetFi.FullName;
                string cwd = ProbeCodexCwd(logPath);
                if (!string.IsNullOrEmpty(cwd))
                {
                    try { project = Path.GetFileName(cwd.TrimEnd('\\', '/')); } catch { }
                }
                var titles = ReadCodexSessionIndex(Path.Combine(codexHome, "session_index.jsonl"));
                if (!titles.TryGetValue(fullId, out title) || string.IsNullOrEmpty(title))
                    title = ShortIdOf(fullId);
                int ageSec = Math.Max(0, (int)(DateTime.UtcNow - targetFi.LastWriteTimeUtc).TotalSeconds);
                status = ProbeCodexIsBusy(logPath, ageSec) ? "busy" : "idle";
                return true;
            }
        }

        private static List<BridgeReadMessage> ReadAntigravityMessages(string filePath, bool includeTools)
        {
            var msgs = new List<BridgeReadMessage>();
            var pendingTools = new List<string>();
            string pendingToolTime = "";
            var ser = new JavaScriptSerializer { MaxJsonLength = 16 * 1024 * 1024 };

            Action flushTools = () =>
            {
                if (pendingTools.Count == 0) return;
                msgs.Add(new BridgeReadMessage
                {
                    Role = "tool",
                    TimeLocal = pendingToolTime,
                    Phase = "",
                    Text = FormatToolSummary(pendingTools),
                    IsToolSummary = true
                });
                pendingTools.Clear();
                pendingToolTime = "";
            };

            try
            {
                using (var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                using (var sr = new StreamReader(fs, Encoding.UTF8))
                {
                    string line;
                    while ((line = sr.ReadLine()) != null)
                    {
                        if (line.Length < 20) continue;
                        bool isUser = line.IndexOf("\"USER_INPUT\"", StringComparison.Ordinal) >= 0;
                        bool isPlanner = !isUser && line.IndexOf("\"PLANNER_RESPONSE\"", StringComparison.Ordinal) >= 0;
                        if (!isUser && !isPlanner) continue;

                        Dictionary<string, object> d;
                        try { d = ser.Deserialize<Dictionary<string, object>>(line); }
                        catch { continue; }
                        if (d == null) continue;

                        string type = GetStr(d, "type", "");
                        string ts = FormatIsoLocal(GetStr(d, "created_at", ""));

                        if (type == "USER_INPUT")
                        {
                            flushTools();
                            string raw = GetStr(d, "content", "");
                            string cleaned = CleanAntigravityUserText(raw);
                            if (string.IsNullOrEmpty(cleaned)) continue;
                            msgs.Add(new BridgeReadMessage
                            {
                                Role = "user",
                                TimeLocal = ts,
                                Phase = "",
                                Text = cleaned,
                                IsToolSummary = false
                            });
                        }
                        else if (type == "PLANNER_RESPONSE")
                        {
                            if (includeTools)
                            {
                                object tcObj;
                                if (d.TryGetValue("tool_calls", out tcObj) && tcObj is IEnumerable && !(tcObj is string))
                                {
                                    foreach (object item in (IEnumerable)tcObj)
                                    {
                                        var tc = item as Dictionary<string, object>;
                                        if (tc == null) continue;
                                        string name = GetStr(tc, "name", "").Trim();
                                        if (!string.IsNullOrEmpty(name))
                                        {
                                            if (string.IsNullOrEmpty(pendingToolTime)) pendingToolTime = ts;
                                            pendingTools.Add(name);
                                        }
                                    }
                                }
                            }

                            string content = GetStr(d, "content", "").Trim();
                            if (!string.IsNullOrEmpty(content))
                            {
                                flushTools();
                                msgs.Add(new BridgeReadMessage
                                {
                                    Role = "assistant",
                                    TimeLocal = ts,
                                    Phase = "",
                                    Text = content,
                                    IsToolSummary = false
                                });
                            }
                        }
                    }
                }
            }
            catch { }

            flushTools();
            return msgs;
        }

        private static List<BridgeReadMessage> ReadCodexMessages(string filePath, bool includeTools)
        {
            var msgs = new List<BridgeReadMessage>();
            var fallbackMsgs = new List<BridgeReadMessage>();
            var pendingTools = new List<string>();
            string pendingToolTime = "";
            var ser = new JavaScriptSerializer { MaxJsonLength = 16 * 1024 * 1024 };

            Action flushTools = () =>
            {
                if (pendingTools.Count == 0) return;
                msgs.Add(new BridgeReadMessage
                {
                    Role = "tool",
                    TimeLocal = pendingToolTime,
                    Phase = "",
                    Text = FormatToolSummary(pendingTools),
                    IsToolSummary = true
                });
                pendingTools.Clear();
                pendingToolTime = "";
            };

            try
            {
                using (var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                using (var sr = new StreamReader(fs, Encoding.UTF8))
                {
                    string line;
                    while ((line = sr.ReadLine()) != null)
                    {
                        if (line.Length < 25) continue;

                        bool isRespItem = line.IndexOf("\"response_item\"", StringComparison.Ordinal) >= 0;
                        bool maybeMsg = isRespItem && line.IndexOf("\"message\"", StringComparison.Ordinal) >= 0;
                        bool maybeTool = includeTools && isRespItem
                            && (line.IndexOf("\"custom_tool_call\"", StringComparison.Ordinal) >= 0
                                || line.IndexOf("\"function_call\"", StringComparison.Ordinal) >= 0)
                            && line.IndexOf("_output\"", StringComparison.Ordinal) < 0;
                        bool maybeLegacyEvent = !isRespItem
                            && line.IndexOf("\"event_msg\"", StringComparison.Ordinal) >= 0
                            && (line.IndexOf("\"user_message\"", StringComparison.Ordinal) >= 0
                                || line.IndexOf("\"agent_message\"", StringComparison.Ordinal) >= 0);

                        if (!maybeMsg && !maybeTool && !maybeLegacyEvent) continue;

                        Dictionary<string, object> d;
                        try { d = ser.Deserialize<Dictionary<string, object>>(line); }
                        catch { continue; }
                        if (d == null) continue;

                        string outerType = GetStr(d, "type", "");
                        string ts = FormatIsoLocal(GetStr(d, "timestamp", ""));
                        Dictionary<string, object> payload = GetSubDict(d, "payload");
                        string pType = GetStr(payload, "type", "");

                        if (outerType == "response_item")
                        {
                            if (pType == "message")
                            {
                                string role = GetStr(payload, "role", "").Trim().ToLowerInvariant();
                                if (role != "user" && role != "assistant") continue;

                                string text = ExtractCodexMessageContent(payload);
                                if (role == "user")
                                {
                                    text = CleanCodexUserText(text);
                                    if (string.IsNullOrEmpty(text)) continue;
                                    flushTools();
                                    msgs.Add(new BridgeReadMessage
                                    {
                                        Role = "user",
                                        TimeLocal = ts,
                                        Phase = "",
                                        Text = text,
                                        IsToolSummary = false
                                    });
                                }
                                else
                                {
                                    text = StripXmlTagBlock(text, "oai-mem-citation").Trim();
                                    if (string.IsNullOrEmpty(text)) continue;
                                    flushTools();
                                    msgs.Add(new BridgeReadMessage
                                    {
                                        Role = "assistant",
                                        TimeLocal = ts,
                                        Phase = GetStr(payload, "phase", "").Trim(),
                                        Text = text,
                                        IsToolSummary = false
                                    });
                                }
                            }
                            else if (includeTools && (pType == "custom_tool_call" || pType == "function_call"))
                            {
                                string tName = GetStr(payload, "name", "").Trim();
                                if (!string.IsNullOrEmpty(tName))
                                {
                                    if (string.IsNullOrEmpty(pendingToolTime)) pendingToolTime = ts;
                                    pendingTools.Add(tName);
                                }
                            }
                        }
                        else if (outerType == "event_msg" && (pType == "user_message" || pType == "agent_message"))
                        {
                            string txt = GetStr(payload, "message", "").Trim();
                            if (string.IsNullOrEmpty(txt)) continue;
                            fallbackMsgs.Add(new BridgeReadMessage
                            {
                                Role = pType == "user_message" ? "user" : "assistant",
                                TimeLocal = ts,
                                Phase = "",
                                Text = txt,
                                IsToolSummary = false
                            });
                        }
                    }
                }
            }
            catch { }

            flushTools();
            return msgs.Count > 0 ? msgs : fallbackMsgs;
        }

        private static string ExtractCodexMessageContent(Dictionary<string, object> payload)
        {
            object cObj;
            if (payload == null || !payload.TryGetValue("content", out cObj) || cObj == null)
                return "";
            if (cObj is string)
                return ((string)cObj).Trim();

            var sb = new StringBuilder();
            var list = cObj as IEnumerable;
            if (list != null)
            {
                foreach (object item in list)
                {
                    var part = item as Dictionary<string, object>;
                    if (part == null) continue;
                    string pt = GetStr(part, "type", "");
                    if (pt == "input_text" || pt == "output_text" || pt == "text")
                    {
                        string t = GetStr(part, "text", "");
                        if (!string.IsNullOrEmpty(t))
                        {
                            if (sb.Length > 0) sb.AppendLine();
                            sb.Append(t.Trim());
                        }
                    }
                }
            }
            return sb.ToString().Trim();
        }

        private static string CleanAntigravityUserText(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return "";
            string s = raw;
            bool hadSummary = s.IndexOf("<CONTEXT_SUMMARY>", StringComparison.OrdinalIgnoreCase) >= 0;

            int reqStart = s.IndexOf("<USER_REQUEST>", StringComparison.OrdinalIgnoreCase);
            if (reqStart >= 0)
            {
                int bodyStart = reqStart + "<USER_REQUEST>".Length;
                int reqEnd = s.IndexOf("</USER_REQUEST>", bodyStart, StringComparison.OrdinalIgnoreCase);
                s = reqEnd >= 0 ? s.Substring(bodyStart, reqEnd - bodyStart) : s.Substring(bodyStart);
            }
            else
            {
                s = StripXmlTagBlock(s, "CONTEXT_SUMMARY");
                s = StripXmlTagBlock(s, "ADDITIONAL_METADATA");
                s = StripXmlTagBlock(s, "SYSTEM_MESSAGE");
            }

            s = s.Trim();
            if (string.IsNullOrEmpty(s))
                return hadSummary ? "(上下文已压缩 / Context compacted)" : "";
            return s;
        }

        private static string CleanCodexUserText(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return "";
            string s = raw.Trim();
            if (s.StartsWith("# AGENTS.md instructions", StringComparison.OrdinalIgnoreCase) ||
                s.StartsWith("<permissions instructions>", StringComparison.OrdinalIgnoreCase) ||
                s.StartsWith("<collaboration_mode>", StringComparison.OrdinalIgnoreCase) ||
                s.StartsWith("<INSTRUCTIONS>", StringComparison.OrdinalIgnoreCase))
            {
                return "";
            }
            s = StripXmlTagBlock(s, "environment_context");
            s = StripXmlTagBlock(s, "permissions instructions");
            s = StripXmlTagBlock(s, "collaboration_mode");
            s = s.Trim();
            return s;
        }

        private static string StripXmlTagBlock(string text, string tagName)
        {
            if (string.IsNullOrEmpty(text)) return "";
            string open = "<" + tagName + ">";
            string close = "</" + tagName + ">";
            int guard = 0;
            while (guard++ < 8)
            {
                int i = text.IndexOf(open, StringComparison.OrdinalIgnoreCase);
                if (i < 0) break;
                int j = text.IndexOf(close, i + open.Length, StringComparison.OrdinalIgnoreCase);
                if (j >= 0)
                    text = text.Substring(0, i) + text.Substring(j + close.Length);
                else
                    text = text.Substring(0, i);
            }
            return text;
        }

        private static string FormatToolSummary(List<string> tools)
        {
            var counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            var order = new List<string>();
            foreach (string t in tools)
            {
                if (!counts.ContainsKey(t))
                {
                    counts[t] = 1;
                    order.Add(t);
                }
                else
                {
                    counts[t] = counts[t] + 1;
                }
            }
            var parts = new List<string>();
            foreach (string name in order)
            {
                int c = counts[name];
                parts.Add(c > 1 ? (name + " x" + c) : name);
            }
            return "[tools] " + string.Join(", ", parts.ToArray());
        }

        private static string FormatIsoLocal(string iso)
        {
            if (string.IsNullOrEmpty(iso)) return "";
            DateTime dt;
            if (DateTime.TryParse(iso, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out dt))
                return dt.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
            return iso;
        }

        private static int HandleSend(string[] args, AppConfig cfg, string outFile)
        {
            if (!cfg.BridgeEnabled)
            {
                WriteOutput("ERR:BRIDGE_DISABLED (enable bridge_enabled in config.json)", outFile);
                return 3;
            }

            string toApp = NormalizeApp(GetFlagValue(args, "--to", ""));
            if (toApp != "antigravity" && toApp != "codex")
            {
                WriteOutput("ERR:INVALID_TO (must be --to antigravity|codex)", outFile);
                return 2;
            }

            string targetIdInput = GetFlagValue(args, "--id", "").Trim();
            if (string.IsNullOrEmpty(targetIdInput))
            {
                WriteOutput("ERR:MISSING_ID (pass --id <uuid_or_prefix>)", outFile);
                return 2;
            }

            string body = ReadMessageBody(args);
            if (string.IsNullOrEmpty(body))
            {
                LogBridge("ERR:EMPTY_MESSAGE to=" + toApp + " id=" + targetIdInput);
                WriteOutput("ERR:EMPTY_MESSAGE (pass --message <text> or --file <path>)", outFile);
                return 2;
            }

            // Cap inline body at 10,000 chars so CLI / clipboard delivery stays crisp
            if (body.Length > 10000)
                body = body.Substring(0, 10000) + "\n...(内容过长已截断，完整正文请写入磁盘 Markdown 文件并在消息中附路径)";

            string resolvedTargetId, resolvedTargetTitle, resolveErr;
            if (!ResolveTargetId(toApp, targetIdInput, cfg, out resolvedTargetId, out resolvedTargetTitle, out resolveErr))
            {
                LogBridge("ERR:TARGET_RESOLVE to=" + toApp + " id=" + targetIdInput + " err=" + resolveErr);
                WriteOutput("ERR:TARGET_RESOLVE " + resolveErr, outFile);
                return 2;
            }

            string fromApp = NormalizeApp(GetFlagValue(args, "--from-app", ""));
            string fromId = GetFlagValue(args, "--from-id", "").Trim();
            string fromTitle = GetFlagValue(args, "--from-title", "").Trim();
            string kind = GetFlagValue(args, "--kind", "sync").Trim();
            if (string.IsNullOrEmpty(kind)) kind = "sync";

            string envAgCid = Environment.GetEnvironmentVariable("ANTIGRAVITY_CONVERSATION_ID");
            if (string.IsNullOrEmpty(fromId) && !string.IsNullOrEmpty(envAgCid))
            {
                fromId = envAgCid.Trim().ToLowerInvariant();
                if (string.IsNullOrEmpty(fromApp) || fromApp == "all")
                    fromApp = "antigravity";
            }
            if (fromApp != "antigravity" && fromApp != "codex")
                fromApp = (toApp == "codex") ? "antigravity" : "codex";

            if (!string.IsNullOrEmpty(fromId) && string.IsNullOrEmpty(fromTitle))
                fromTitle = LookupThreadTitle(fromApp, fromId, cfg);

            int maxRounds = cfg.BridgeMaxRounds;
            int argMax;
            if (int.TryParse(GetFlagValue(args, "--max-rounds", ""), out argMax) && argMax > 0)
                maxRounds = Math.Min(30, argMax);

            bool noEnvelope = HasFlag(args, "--no-envelope");
            int waitSec = 30;
            int argWait;
            if (int.TryParse(GetFlagValue(args, "--wait-sec", ""), out argWait) && argWait >= 0)
                waitSec = Math.Min(120, argWait);

            // Guardrail check (rate limit + max rounds per pair)
            int curRound;
            string guardErr;
            if (!CheckAndBumpPairGuard(fromApp, fromId, toApp, resolvedTargetId, maxRounds, out curRound, out guardErr))
            {
                LogBridge(string.Format("BLOCKED {0}({1}) -> {2}({3}): {4}", fromApp, ShortIdOf(fromId), toApp, ShortIdOf(resolvedTargetId), guardErr));
                WriteOutput("ERR:" + guardErr, outFile);
                return 4;
            }

            string jobId = DateTime.UtcNow.ToString("yyyyMMddHHmmssfff", CultureInfo.InvariantCulture) + "_" + Guid.NewGuid().ToString("N").Substring(0, 8);
            string matchToken = "b#" + jobId.Substring(jobId.Length - 6);
            string finalText = noEnvelope
                ? body
                : BuildEnvelope(fromApp, fromId, fromTitle, toApp, resolvedTargetId, kind, curRound, maxRounds, matchToken, body);

            if (toApp == "codex")
            {
                string queuedMsgId, codexErr;
                bool ok = DeliverToCodex(cfg, resolvedTargetId, finalText, out queuedMsgId, out codexErr);
                if (ok)
                {
                    LogBridge(string.Format("OK:CODEX_QUEUED {0}({1}) -> codex({2} '{3}') kind={4} round={5}/{6} msg={7}",
                        fromApp, ShortIdOf(fromId), ShortIdOf(resolvedTargetId), resolvedTargetTitle, kind, curRound, maxRounds, queuedMsgId));
                    WriteOutput(string.Format("OK:CODEX_QUEUED id={0} title={1} msg_id={2} round={3}/{4}",
                        resolvedTargetId, resolvedTargetTitle, queuedMsgId, curRound, maxRounds), outFile);
                    return 0;
                }
                else
                {
                    LogBridge(string.Format("ERR:CODEX_QUEUE {0}({1}) -> codex({2}): {3}",
                        fromApp, ShortIdOf(fromId), ShortIdOf(resolvedTargetId), codexErr));
                    WriteOutput("ERR:CODEX_QUEUE " + codexErr, outFile);
                    return 5;
                }
            }

            // Target is Antigravity: real-time force-send via daemon inbox (or direct fallback if daemon not running)
            var job = new BridgeJob
            {
                JobId = jobId,
                TargetApp = "antigravity",
                TargetId = resolvedTargetId,
                FromApp = fromApp,
                FromId = fromId,
                FromTitle = fromTitle,
                Kind = kind,
                MatchToken = noEnvelope ? "" : matchToken,
                Text = finalText,
                ForceSend = true,
                CreatedUnixMs = NowUnixMs(),
                Attempts = 0,
                NextTryUnixMs = 0
            };

            if (!IsDaemonRunning())
            {
                string res = ExecuteAntigravityJobDirect(cfg, job);
                LogBridge(string.Format("DIRECT_AG {0}({1}) -> ag({2} '{3}') kind={4} round={5}/{6} => {7}",
                    fromApp, ShortIdOf(fromId), ShortIdOf(resolvedTargetId), resolvedTargetTitle, kind, curRound, maxRounds, res));
                WriteOutput(res + " id=" + resolvedTargetId + " round=" + curRound + "/" + maxRounds, outFile);
                return res.StartsWith("OK:") ? 0 : 5;
            }

            EnqueueJob(job);
            LogBridge(string.Format("ENQUEUED_AG job={0} {1}({2}) -> ag({3} '{4}') kind={5} round={6}/{7}",
                jobId, fromApp, ShortIdOf(fromId), ShortIdOf(resolvedTargetId), resolvedTargetTitle, kind, curRound, maxRounds));

            if (waitSec <= 0)
            {
                WriteOutput(string.Format("OK:QUEUED job={0} id={1} round={2}/{3}", jobId, resolvedTargetId, curRound, maxRounds), outFile);
                return 0;
            }

            string outRes;
            if (WaitForOutboxResult(jobId, waitSec * 1000, out outRes))
            {
                WriteOutput(outRes + " id=" + resolvedTargetId + " round=" + curRound + "/" + maxRounds, outFile);
                return outRes.StartsWith("OK:") ? 0 : 5;
            }

            WriteOutput(string.Format("OK:QUEUED_PENDING job={0} id={1} round={2}/{3}", jobId, resolvedTargetId, curRound, maxRounds), outFile);
            return 0;
        }

        private static string BuildEnvelope(
            string fromApp, string fromId, string fromTitle,
            string toApp, string targetId,
            string kind, int curRound, int maxRounds, string matchToken, string body)
        {
            string appLabel = fromApp == "antigravity" ? "Antigravity" : "Codex";
            string senderDesc = appLabel;
            if (!string.IsNullOrEmpty(fromTitle))
                senderDesc += "「" + fromTitle + "」";
            if (!string.IsNullOrEmpty(fromId))
                senderDesc += "(" + ShortIdOf(fromId) + ")";

            string exePath = Process.GetCurrentProcess().MainModule.FileName;
            var sb = new StringBuilder();
            sb.AppendFormat("[跨应用消息 {0} | 来自 {1} | 类型: {2} | 第 {3}/{4} 轮]\n",
                matchToken, senderDesc, kind, curRound, maxRounds);
            sb.AppendLine(body.Trim());

            if (!string.IsNullOrEmpty(fromId))
            {
                sb.AppendLine();
                sb.AppendFormat("[如需回复对方，请将回复写成 UTF-8 文件后在 PowerShell 执行（务必保留末尾 | Out-String 并确认输出以 OK: 开头）: & \"{0}\" --bridge send --to {1} --id {2} --from-app {3} --from-id {4} --kind reply --file <回复.md> | Out-String]\n",
                    exePath, fromApp, fromId, toApp, targetId);
                sb.Append("[防循环约定: 仅在确实需要对方继续修改或回答时再发回信；若只是确认收到或评估已通过，请直接汇报给用户，不要回发。]");
            }
            return sb.ToString();
        }

        // =========================================================================
        // Daemon-side real-time inbox consumer (serialized on Watcher thread)
        // =========================================================================

        public static bool HasPendingInbox()
        {
            try
            {
                return Directory.Exists(InboxDir) && Directory.GetFiles(InboxDir, "*.json").Length > 0;
            }
            catch { return false; }
        }

        public static bool ProcessPendingInbox(AppConfig cfg)
        {
            if (cfg == null || !cfg.BridgeEnabled) return false;
            if (!Directory.Exists(InboxDir)) return false;

            string[] files;
            try { files = Directory.GetFiles(InboxDir, "*.json"); }
            catch { return false; }
            if (files == null || files.Length == 0) return false;

            Array.Sort(files, StringComparer.OrdinalIgnoreCase);
            bool processedAny = false;
            long nowMs = NowUnixMs();

            foreach (string path in files)
            {
                BridgeJob job = LoadJobFile(path);
                if (job == null || string.IsNullOrEmpty(job.TargetId) || string.IsNullOrEmpty(job.Text))
                {
                    SafeDelete(path);
                    continue;
                }

                if (job.NextTryUnixMs > nowMs) continue;

                processedAny = true;
                string res = ExecuteAntigravityJobDirect(cfg, job);
                job.Attempts++;

                bool transient = res.StartsWith("SKIP:DRAFT_PRESENT") ||
                                 res.StartsWith("SKIP:NOT_FOREGROUND") ||
                                 res.StartsWith("SKIP:LOST_FOCUS");

                if (transient && job.Attempts < 3 && (nowMs - job.CreatedUnixMs) < 20000)
                {
                    job.NextTryUnixMs = NowUnixMs() + 4000;
                    SaveJobFile(path, job);
                    LogBridge(string.Format("RETRY_AG job={0} attempt={1} res={2}", job.JobId, job.Attempts, res));
                    continue;
                }

                WriteOutboxResult(job.JobId, res);
                SafeDelete(path);
                LogBridge(string.Format("DELIVERED_AG job={0} target={1} attempts={2} res={3}",
                    job.JobId, ShortIdOf(job.TargetId), job.Attempts, res));
            }

            CleanupOldOutbox();
            return processedAny;
        }

        private static string ExecuteAntigravityJobDirect(AppConfig cfg, BridgeJob job)
        {
            string cid = job.TargetId.Trim().ToLowerInvariant();
            string fp = Path.Combine(BrainDir, cid, ".system_generated", "logs", "transcript.jsonl");
            return UiaEngine.RunBridgeMessageOnSta(
                cid,
                job.Text,
                job.MatchToken ?? "",
                job.ForceSend,
                cfg.RestorePreviousView,
                fp);
        }

        // =========================================================================
        // Codex delivery via bundled codex.exe queue
        // =========================================================================

        private static string FindCodexExecutable()
        {
            // 1. Prefer running codex.exe process path
            try
            {
                foreach (Process p in Process.GetProcessesByName("codex"))
                {
                    try
                    {
                        string path = p.MainModule != null ? p.MainModule.FileName : null;
                        if (!string.IsNullOrEmpty(path) && File.Exists(path))
                            return path;
                    }
                    catch { }
                }
            }
            catch { }

            // 2. Scan WindowsApps for OpenAI.Codex_*
            try
            {
                string winApps = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "WindowsApps");
                if (Directory.Exists(winApps))
                {
                    string[] dirs = Directory.GetDirectories(winApps, "OpenAI.Codex_*");
                    Array.Sort(dirs, StringComparer.OrdinalIgnoreCase);
                    for (int i = dirs.Length - 1; i >= 0; i--)
                    {
                        string cand = Path.Combine(dirs[i], "app", "resources", "codex.exe");
                        if (File.Exists(cand)) return cand;
                    }
                }
            }
            catch { }

            // 3. Check PATH
            try
            {
                string pathEnv = Environment.GetEnvironmentVariable("PATH") ?? "";
                foreach (string dir in pathEnv.Split(';'))
                {
                    if (string.IsNullOrEmpty(dir)) continue;
                    string cand = Path.Combine(dir.Trim(), "codex.exe");
                    if (File.Exists(cand)) return cand;
                }
            }
            catch { }

            return "";
        }

        private static bool DeliverToCodex(AppConfig cfg, string threadId, string messageText, out string queuedMsgId, out string errMsg)
        {
            queuedMsgId = "";
            errMsg = "";
            string codexExe = FindCodexExecutable();
            if (string.IsNullOrEmpty(codexExe))
            {
                errMsg = "codex.exe not found (is Codex Desktop installed/running?)";
                return false;
            }

            string normalized = (messageText ?? "").Replace("\r\n", "\n").Replace("\r", "\n");
            string args = "queue --thread " + QuoteWinArg(threadId) + " --message " + QuoteWinArg(normalized);

            var psi = new ProcessStartInfo
            {
                FileName = codexExe,
                Arguments = args,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = new UTF8Encoding(false),
                StandardErrorEncoding = new UTF8Encoding(false)
            };
            string codexHome = cfg.GetEffectiveCodexHome();
            if (!string.IsNullOrEmpty(codexHome))
                psi.EnvironmentVariables["CODEX_HOME"] = codexHome;

            using (var proc = Process.Start(psi))
            {
                if (proc == null)
                {
                    errMsg = "failed to launch codex.exe";
                    return false;
                }
                string stdout = proc.StandardOutput.ReadToEnd();
                string stderr = proc.StandardError.ReadToEnd();
                if (!proc.WaitForExit(15000))
                {
                    try { proc.Kill(); } catch { }
                    errMsg = "codex queue timed out";
                    return false;
                }

                string combined = ((stdout ?? "") + "\n" + (stderr ?? "")).Trim();
                Match m = QueuedMsgIdRe.Match(combined);
                if (m.Success) queuedMsgId = m.Groups[1].Value;

                if (proc.ExitCode == 0 && !string.IsNullOrEmpty(queuedMsgId))
                    return true;

                if (proc.ExitCode == 0)
                    return true;

                errMsg = string.IsNullOrEmpty(combined) ? ("exit=" + proc.ExitCode) : combined.Replace("\r", " ").Replace("\n", " ");
                return false;
            }
        }

        private static string QuoteWinArg(string arg)
        {
            if (arg == null) return "\"\"";
            var sb = new StringBuilder();
            sb.Append('"');
            int backslashes = 0;
            for (int i = 0; i < arg.Length; i++)
            {
                char c = arg[i];
                if (c == '\\')
                {
                    backslashes++;
                }
                else if (c == '"')
                {
                    sb.Append('\\', backslashes * 2 + 1);
                    sb.Append('"');
                    backslashes = 0;
                }
                else
                {
                    if (backslashes > 0)
                    {
                        sb.Append('\\', backslashes);
                        backslashes = 0;
                    }
                    sb.Append(c);
                }
            }
            if (backslashes > 0)
                sb.Append('\\', backslashes * 2);
            sb.Append('"');
            return sb.ToString();
        }

        // =========================================================================
        // Thread discovery (Antigravity + Codex)
        // =========================================================================

        private static List<BridgeThreadEntry> ListAntigravityThreads(AppConfig cfg)
        {
            var result = new List<BridgeThreadEntry>();
            var sidebar = UiaEngine.GetSidebarInfoMap();
            DateTime nowUtc = DateTime.UtcNow;

            if (!Directory.Exists(BrainDir)) return result;
            foreach (string dir in Directory.GetDirectories(BrainDir))
            {
                string cid = Path.GetFileName(dir).ToLowerInvariant();
                string fp = Path.Combine(dir, ".system_generated", "logs", "transcript.jsonl");
                if (!File.Exists(fp)) continue;

                SidebarInfo sbInfo = null;
                bool inSidebar = sidebar.TryGetValue(cid, out sbInfo) && sbInfo != null && !string.IsNullOrEmpty(sbInfo.Title);

                FileInfo fi;
                try { fi = new FileInfo(fp); }
                catch { continue; }
                int ageSec = Math.Max(0, (int)(nowUtc - fi.LastWriteTimeUtc).TotalSeconds);
                if (!inSidebar && ageSec > 48 * 3600) continue;

                var info = WatcherService.InspectTranscript(fp, cfg.MinIdleSec);
                result.Add(new BridgeThreadEntry
                {
                    App = "antigravity",
                    Id = cid,
                    ShortId = ShortIdOf(cid),
                    Title = inSidebar ? sbInfo.Title : ShortIdOf(cid),
                    Project = (inSidebar && !string.IsNullOrEmpty(sbInfo.Project)) ? sbInfo.Project : "",
                    Cwd = "",
                    Status = (info == null || info.IsIdle) ? "idle" : "busy",
                    CtxK = info != null ? info.CtxTokens / 1000 : 0,
                    AgeSec = ageSec,
                    InSidebar = inSidebar
                });
            }
            return result;
        }

        private static List<BridgeThreadEntry> ListCodexThreads(AppConfig cfg)
        {
            var result = new List<BridgeThreadEntry>();
            string codexHome = cfg.GetEffectiveCodexHome();
            if (string.IsNullOrEmpty(codexHome) || !Directory.Exists(codexHome)) return result;

            var titles = ReadCodexSessionIndex(Path.Combine(codexHome, "session_index.jsonl"));
            string sessionsDir = Path.Combine(codexHome, "sessions");
            if (!Directory.Exists(sessionsDir)) return result;

            DateTime nowUtc = DateTime.UtcNow;
            DateTime cutoffUtc = nowUtc.AddDays(-7);
            var seen = new Dictionary<string, BridgeThreadEntry>(StringComparer.OrdinalIgnoreCase);

            foreach (string file in EnumerateRecentRollouts(sessionsDir, cutoffUtc))
            {
                try
                {
                    var fi = new FileInfo(file);
                    Match m = UuidRe.Match(fi.Name);
                    if (!m.Success) continue;
                    string id = m.Value.ToLowerInvariant();
                    int ageSec = Math.Max(0, (int)(nowUtc - fi.LastWriteTimeUtc).TotalSeconds);

                    BridgeThreadEntry existing;
                    if (seen.TryGetValue(id, out existing) && existing.AgeSec <= ageSec)
                        continue;

                    string cwd = ProbeCodexCwd(file);
                    string project = "";
                    if (!string.IsNullOrEmpty(cwd))
                    {
                        try { project = Path.GetFileName(cwd.TrimEnd('\\', '/')); } catch { }
                    }
                    string title;
                    if (!titles.TryGetValue(id, out title) || string.IsNullOrEmpty(title))
                        title = ShortIdOf(id);

                    bool busy = ProbeCodexIsBusy(file, ageSec);

                    seen[id] = new BridgeThreadEntry
                    {
                        App = "codex",
                        Id = id,
                        ShortId = ShortIdOf(id),
                        Title = title,
                        Project = project,
                        Cwd = cwd,
                        Status = busy ? "busy" : "idle",
                        CtxK = 0,
                        AgeSec = ageSec,
                        InSidebar = true
                    };
                }
                catch { }
            }

            foreach (var kv in seen) result.Add(kv.Value);
            return result;
        }

        private static Dictionary<string, string> ReadCodexSessionIndex(string path)
        {
            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (!File.Exists(path)) return map;
            try
            {
                var ser = new JavaScriptSerializer();
                using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                using (var sr = new StreamReader(fs, Encoding.UTF8))
                {
                    string line;
                    while ((line = sr.ReadLine()) != null)
                    {
                        if (line.Length < 10) continue;
                        try
                        {
                            var d = ser.Deserialize<Dictionary<string, object>>(line);
                            if (d == null) continue;
                            object idObj, nameObj;
                            if (d.TryGetValue("id", out idObj) && idObj != null &&
                                d.TryGetValue("thread_name", out nameObj) && nameObj != null)
                            {
                                string id = idObj.ToString().Trim().ToLowerInvariant();
                                string nm = nameObj.ToString().Trim();
                                if (id.Length > 0 && nm.Length > 0)
                                    map[id] = nm;
                            }
                        }
                        catch { }
                    }
                }
            }
            catch { }
            return map;
        }

        private static List<string> EnumerateRecentRollouts(string sessionsDir, DateTime cutoffUtc)
        {
            var files = new List<string>();
            var stack = new Stack<string>();
            stack.Push(sessionsDir);
            while (stack.Count > 0)
            {
                string cur = stack.Pop();
                try
                {
                    foreach (string sub in Directory.GetDirectories(cur))
                        stack.Push(sub);
                    foreach (string f in Directory.GetFiles(cur, "rollout-*.jsonl"))
                    {
                        try
                        {
                            if (File.GetLastWriteTimeUtc(f) >= cutoffUtc)
                                files.Add(f);
                        }
                        catch { }
                    }
                }
                catch { }
            }
            return files;
        }

        private static string ProbeCodexCwd(string filePath)
        {
            try
            {
                using (var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                {
                    int toRead = (int)Math.Min(fs.Length, 32768);
                    if (toRead <= 0) return "";
                    byte[] buf = new byte[toRead];
                    int read = fs.Read(buf, 0, toRead);
                    string head = Encoding.UTF8.GetString(buf, 0, read);
                    Match m = CwdRe.Match(head);
                    if (m.Success)
                        return Regex.Unescape(m.Groups[1].Value);
                }
            }
            catch { }
            return "";
        }

        private static bool ProbeCodexIsBusy(string filePath, int ageSec)
        {
            if (ageSec > 90) return false;
            try
            {
                using (var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                {
                    long len = fs.Length;
                    int toRead = (int)Math.Min(len, 65536);
                    if (toRead <= 0) return false;
                    fs.Seek(len - toRead, SeekOrigin.Begin);
                    byte[] buf = new byte[toRead];
                    int read = fs.Read(buf, 0, toRead);
                    string tail = Encoding.UTF8.GetString(buf, 0, read);
                    int idxStart = tail.LastIndexOf("\"task_started\"", StringComparison.Ordinal);
                    int idxDone = tail.LastIndexOf("\"task_complete\"", StringComparison.Ordinal);
                    int idxAbort = tail.LastIndexOf("\"turn_aborted\"", StringComparison.Ordinal);
                    int lastEnd = Math.Max(idxDone, idxAbort);
                    return idxStart > lastEnd;
                }
            }
            catch { return false; }
        }

        private static bool ResolveTargetId(string app, string inputId, AppConfig cfg, out string fullId, out string title, out string err)
        {
            fullId = "";
            title = "";
            err = "";
            string clean = inputId.Trim().ToLowerInvariant();
            if (clean.Length < 6)
            {
                err = "id too short (provide full UUID or at least 8-char prefix)";
                return false;
            }

            List<BridgeThreadEntry> threads = app == "antigravity"
                ? ListAntigravityThreads(cfg)
                : ListCodexThreads(cfg);

            var matches = new List<BridgeThreadEntry>();
            foreach (var t in threads)
            {
                if (t.Id.Equals(clean, StringComparison.OrdinalIgnoreCase))
                {
                    fullId = t.Id;
                    title = t.Title;
                    return true;
                }
                if (t.Id.StartsWith(clean, StringComparison.OrdinalIgnoreCase))
                    matches.Add(t);
            }

            if (matches.Count == 1)
            {
                fullId = matches[0].Id;
                title = matches[0].Title;
                return true;
            }
            if (matches.Count > 1)
            {
                err = "ambiguous id prefix '" + clean + "' matches " + matches.Count + " threads; pass full UUID";
                return false;
            }

            // If caller provided a full 36-char UUID, allow even if not in recent 7d/sidebar cache
            if (UuidRe.IsMatch(clean) && clean.Length == 36)
            {
                fullId = clean;
                title = ShortIdOf(clean);
                return true;
            }

            err = "thread not found for " + app + " id='" + clean + "' (run --bridge list to inspect exact UUIDs)";
            return false;
        }

        private static string LookupThreadTitle(string app, string id, AppConfig cfg)
        {
            if (string.IsNullOrEmpty(id)) return "";
            try
            {
                if (app == "antigravity")
                {
                    var map = UiaEngine.GetSidebarInfoMap();
                    SidebarInfo sb;
                    if (map.TryGetValue(id.ToLowerInvariant(), out sb) && sb != null && !string.IsNullOrEmpty(sb.Title))
                        return sb.Title;
                }
                else if (app == "codex")
                {
                    var map = ReadCodexSessionIndex(Path.Combine(cfg.GetEffectiveCodexHome(), "session_index.jsonl"));
                    string t;
                    if (map.TryGetValue(id.ToLowerInvariant(), out t) && !string.IsNullOrEmpty(t))
                        return t;
                }
            }
            catch { }
            return "";
        }

        // =========================================================================
        // Anti-loop & pair state tracking
        // =========================================================================

        private static bool CheckAndBumpPairGuard(
            string fromApp, string fromId, string toApp, string toId, int maxRounds,
            out int curRound, out string err)
        {
            curRound = 1;
            err = "";

            string a = fromApp + ":" + (string.IsNullOrEmpty(fromId) ? "unknown" : fromId.ToLowerInvariant());
            string b = toApp + ":" + toId.ToLowerInvariant();
            string pairKey = string.CompareOrdinal(a, b) <= 0 ? (a + "<->" + b) : (b + "<->" + a);
            string dirKey = a + "->" + b;
            long nowMs = NowUnixMs();

            var ser = new JavaScriptSerializer();
            Dictionary<string, object> root = null;
            try
            {
                if (File.Exists(StatePath))
                    root = ser.Deserialize<Dictionary<string, object>>(File.ReadAllText(StatePath, Encoding.UTF8));
            }
            catch { }
            if (root == null) root = new Dictionary<string, object>();

            Dictionary<string, object> pairs = GetSubDict(root, "pairs");
            Dictionary<string, object> dirs = GetSubDict(root, "dirs");

            // Check per-direction anti-double-send cooldown (5 seconds)
            long lastDirMs = GetLong(dirs, dirKey, 0);
            if (lastDirMs > 0 && nowMs - lastDirMs < 5000)
            {
                err = "RATE_LIMITED (duplicate send within 5s)";
                return false;
            }

            // Check unordered pair consecutive round counter (resets after 30 minutes quiet)
            Dictionary<string, object> pEntry = GetSubDict(pairs, pairKey);
            long lastPairMs = GetLong(pEntry, "last_ms", 0);
            int count = (int)GetLong(pEntry, "count", 0);
            if (lastPairMs == 0 || (nowMs - lastPairMs) > 30 * 60 * 1000L)
                count = 0;

            if (maxRounds > 0 && count >= maxRounds)
            {
                err = string.Format("MAX_ROUNDS_REACHED ({0}/{1} within 30m) — report to user or run --bridge reset", count, maxRounds);
                return false;
            }

            curRound = count + 1;
            pEntry["count"] = curRound;
            pEntry["last_ms"] = nowMs;
            pairs[pairKey] = pEntry;
            dirs[dirKey] = nowMs;
            root["pairs"] = pairs;
            root["dirs"] = dirs;

            try
            {
                string tmp = StatePath + ".tmp";
                File.WriteAllText(tmp, ser.Serialize(root), new UTF8Encoding(false));
                if (File.Exists(StatePath)) File.Delete(StatePath);
                File.Move(tmp, StatePath);
            }
            catch { }
            return true;
        }

        // =========================================================================
        // Inbox / Outbox file helpers
        // =========================================================================

        private static bool IsDaemonRunning()
        {
            try
            {
                Mutex m;
                if (Mutex.TryOpenExisting("Global\\AntigravityAutoCompactWatcherTray", out m))
                {
                    m.Close();
                    return true;
                }
            }
            catch { }
            return false;
        }

        private static void EnqueueJob(BridgeJob job)
        {
            if (!Directory.Exists(InboxDir)) Directory.CreateDirectory(InboxDir);
            string finalPath = Path.Combine(InboxDir, job.JobId + ".json");
            SaveJobFile(finalPath, job);
        }

        private static void SaveJobFile(string finalPath, BridgeJob job)
        {
            var ser = new JavaScriptSerializer { MaxJsonLength = 8 * 1024 * 1024 };
            var dict = new Dictionary<string, object>
            {
                { "job_id", job.JobId },
                { "target_app", job.TargetApp },
                { "target_id", job.TargetId },
                { "from_app", job.FromApp },
                { "from_id", job.FromId },
                { "from_title", job.FromTitle },
                { "kind", job.Kind },
                { "match_token", job.MatchToken },
                { "text", job.Text },
                { "force_send", job.ForceSend },
                { "created_ms", job.CreatedUnixMs },
                { "attempts", job.Attempts },
                { "next_try_ms", job.NextTryUnixMs }
            };
            string tmp = finalPath + ".tmp";
            File.WriteAllText(tmp, ser.Serialize(dict), new UTF8Encoding(false));
            if (File.Exists(finalPath)) File.Delete(finalPath);
            File.Move(tmp, finalPath);
        }

        private static BridgeJob LoadJobFile(string path)
        {
            try
            {
                string raw = File.ReadAllText(path, Encoding.UTF8);
                var ser = new JavaScriptSerializer { MaxJsonLength = 8 * 1024 * 1024 };
                var d = ser.Deserialize<Dictionary<string, object>>(raw);
                if (d == null) return null;
                return new BridgeJob
                {
                    JobId = GetStr(d, "job_id", ""),
                    TargetApp = GetStr(d, "target_app", ""),
                    TargetId = GetStr(d, "target_id", ""),
                    FromApp = GetStr(d, "from_app", ""),
                    FromId = GetStr(d, "from_id", ""),
                    FromTitle = GetStr(d, "from_title", ""),
                    Kind = GetStr(d, "kind", "sync"),
                    MatchToken = GetStr(d, "match_token", ""),
                    Text = GetStr(d, "text", ""),
                    ForceSend = GetBool(d, "force_send", true),
                    CreatedUnixMs = GetLong(d, "created_ms", NowUnixMs()),
                    Attempts = (int)GetLong(d, "attempts", 0),
                    NextTryUnixMs = GetLong(d, "next_try_ms", 0)
                };
            }
            catch { return null; }
        }

        private static void WriteOutboxResult(string jobId, string resultText)
        {
            try
            {
                if (!Directory.Exists(OutboxDir)) Directory.CreateDirectory(OutboxDir);
                string finalPath = Path.Combine(OutboxDir, jobId + ".txt");
                string tmp = finalPath + ".tmp";
                File.WriteAllText(tmp, resultText ?? "ERR:UNKNOWN", new UTF8Encoding(false));
                if (File.Exists(finalPath)) File.Delete(finalPath);
                File.Move(tmp, finalPath);
            }
            catch { }
        }

        private static bool WaitForOutboxResult(string jobId, int timeoutMs, out string resultText)
        {
            resultText = "";
            string path = Path.Combine(OutboxDir, jobId + ".txt");
            var sw = Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < timeoutMs)
            {
                if (File.Exists(path))
                {
                    try
                    {
                        resultText = File.ReadAllText(path, Encoding.UTF8).Trim();
                        SafeDelete(path);
                        return true;
                    }
                    catch { }
                }
                Thread.Sleep(150);
            }
            return false;
        }

        private static void CleanupOldOutbox()
        {
            try
            {
                if (!Directory.Exists(OutboxDir)) return;
                DateTime cutoff = DateTime.UtcNow.AddHours(-1);
                foreach (string f in Directory.GetFiles(OutboxDir, "*.txt"))
                {
                    try
                    {
                        if (File.GetLastWriteTimeUtc(f) < cutoff)
                            File.Delete(f);
                    }
                    catch { }
                }
            }
            catch { }
        }

        private static void SafeDelete(string path)
        {
            try { if (File.Exists(path)) File.Delete(path); } catch { }
        }

        // =========================================================================
        // Arg & string helpers
        // =========================================================================

        private static string ReadMessageBody(string[] args)
        {
            string filePath = GetFlagValue(args, "--file", "").Trim();
            if (!string.IsNullOrEmpty(filePath))
            {
                if (filePath == "-")
                    return Console.In.ReadToEnd().Trim();
                if (!File.Exists(filePath))
                    throw new FileNotFoundException("Message file not found: " + filePath);
                return File.ReadAllText(filePath, Encoding.UTF8).Trim();
            }
            return GetFlagValue(args, "--message", "").Trim();
        }

        private static string GetFlagValue(string[] args, string flag, string def)
        {
            for (int i = 0; i < args.Length; i++)
            {
                if (args[i].Equals(flag, StringComparison.OrdinalIgnoreCase))
                    return (i + 1 < args.Length) ? (args[i + 1] ?? def) : def;
                if (args[i].StartsWith(flag + "=", StringComparison.OrdinalIgnoreCase))
                    return args[i].Substring(flag.Length + 1);
            }
            return def;
        }

        private static bool HasFlag(string[] args, string flag)
        {
            for (int i = 0; i < args.Length; i++)
            {
                if (args[i].Equals(flag, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }

        private static string NormalizeApp(string raw)
        {
            string s = (raw ?? "").Trim().ToLowerInvariant();
            if (s == "ag" || s == "antigravity" || s == "gemini") return "antigravity";
            if (s == "codex" || s == "chatgpt" || s == "gpt") return "codex";
            return "all";
        }

        private static string ShortIdOf(string id)
        {
            if (string.IsNullOrEmpty(id)) return "-";
            return id.Length >= 8 ? id.Substring(0, 8) : id;
        }

        private static bool ContainsIgnoreCase(string hay, string needle)
        {
            if (string.IsNullOrEmpty(hay) || string.IsNullOrEmpty(needle)) return false;
            return hay.IndexOf(needle, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static string Truncate(string s, int maxLen)
        {
            if (string.IsNullOrEmpty(s) || s.Length <= maxLen) return s ?? "";
            return s.Substring(0, Math.Max(1, maxLen - 1)) + "…";
        }

        private static string FormatAge(int sec)
        {
            if (sec < 60) return sec + "s";
            if (sec < 3600) return (sec / 60) + "m";
            if (sec < 86400) return (sec / 3600) + "h";
            return (sec / 86400) + "d";
        }

        private static Dictionary<string, object> GetSubDict(Dictionary<string, object> d, string key)
        {
            object v;
            if (d != null && d.TryGetValue(key, out v))
            {
                var sub = v as Dictionary<string, object>;
                if (sub != null) return sub;
            }
            return new Dictionary<string, object>();
        }

        private static string GetStr(Dictionary<string, object> d, string k, string def)
        {
            object v;
            return (d != null && d.TryGetValue(k, out v) && v != null) ? v.ToString() : def;
        }

        private static long GetLong(Dictionary<string, object> d, string k, long def)
        {
            object v;
            if (d == null || !d.TryGetValue(k, out v) || v == null) return def;
            long n;
            return long.TryParse(v.ToString(), out n) ? n : def;
        }

        private static bool GetBool(Dictionary<string, object> d, string k, bool def)
        {
            object v;
            if (d == null || !d.TryGetValue(k, out v) || v == null) return def;
            if (v is bool) return (bool)v;
            bool b;
            return bool.TryParse(v.ToString(), out b) ? b : def;
        }
    }
}
