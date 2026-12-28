using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Forms;

namespace AntigravityAutoCompact
{
    internal static class Native
    {
        [StructLayout(LayoutKind.Sequential)]
        public struct POINT { public int X; public int Y; }

        [StructLayout(LayoutKind.Sequential)]
        public struct INPUT
        {
            public uint type;
            public INPUTUNION U;
        }

        [StructLayout(LayoutKind.Explicit)]
        public struct INPUTUNION
        {
            [FieldOffset(0)] public KEYBDINPUT ki;
            [FieldOffset(0)] public MOUSEINPUT mi;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct KEYBDINPUT
        {
            public ushort wVk;
            public ushort wScan;
            public uint dwFlags;
            public uint time;
            public IntPtr dwExtraInfo;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct MOUSEINPUT
        {
            public int dx;
            public int dy;
            public uint mouseData;
            public uint dwFlags;
            public uint time;
            public IntPtr dwExtraInfo;
        }

        [DllImport("user32.dll", SetLastError = true)]
        public static extern uint SendInput(uint nInputs, INPUT[] pInputs, int cbSize);

        [DllImport("user32.dll")]
        public static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        public static extern bool SetForegroundWindow(IntPtr hWnd);

        [DllImport("user32.dll")]
        public static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

        [DllImport("user32.dll")]
        public static extern bool IsIconic(IntPtr hWnd);

        [DllImport("user32.dll")]
        public static extern bool GetCursorPos(out POINT lpPoint);

        [DllImport("user32.dll")]
        public static extern bool SetCursorPos(int X, int Y);

        [DllImport("user32.dll")]
        public static extern void mouse_event(uint dwFlags, uint dx, uint dy, uint dwData, UIntPtr dwExtraInfo);

        [DllImport("user32.dll")]
        public static extern bool SetProcessDpiAwarenessContext(IntPtr dpiContext);

        [DllImport("user32.dll")]
        public static extern bool SetProcessDPIAware();

        private const uint MOUSEEVENTF_LEFTDOWN = 0x0002;
        private const uint MOUSEEVENTF_LEFTUP = 0x0004;

        public static void EnableDpiAwareness()
        {
            try
            {
                if (!SetProcessDpiAwarenessContext(new IntPtr(-4)))
                    SetProcessDPIAware();
            }
            catch
            {
                try { SetProcessDPIAware(); } catch { }
            }
        }

        public static void ClickAt(int x, int y)
        {
            SetCursorPos(x, y);
            Thread.Sleep(25);
            mouse_event(MOUSEEVENTF_LEFTDOWN, 0, 0, 0, UIntPtr.Zero);
            Thread.Sleep(20);
            mouse_event(MOUSEEVENTF_LEFTUP, 0, 0, 0, UIntPtr.Zero);
        }

        public static void TypeUnicode(string text, int delayMs)
        {
            if (string.IsNullOrEmpty(text)) return;
            int cbSize = Marshal.SizeOf(typeof(INPUT));
            if (delayMs <= 0)
            {
                var batch = new INPUT[text.Length * 2];
                for (int i = 0; i < text.Length; i++)
                {
                    ushort scan = (ushort)text[i];
                    batch[i * 2].type = 1;
                    batch[i * 2].U.ki.wScan = scan;
                    batch[i * 2].U.ki.dwFlags = 0x0004;
                    batch[i * 2 + 1].type = 1;
                    batch[i * 2 + 1].U.ki.wScan = scan;
                    batch[i * 2 + 1].U.ki.dwFlags = 0x0004 | 0x0002;
                }
                SendInput((uint)batch.Length, batch, cbSize);
                return;
            }
            foreach (char c in text)
            {
                var inp = new INPUT[2];
                inp[0].type = 1;
                inp[0].U.ki.wScan = (ushort)c;
                inp[0].U.ki.dwFlags = 0x0004;
                inp[1].type = 1;
                inp[1].U.ki.wScan = (ushort)c;
                inp[1].U.ki.dwFlags = 0x0004 | 0x0002;
                SendInput(2, inp, cbSize);
                Thread.Sleep(delayMs);
            }
        }
    }

    internal sealed class SidebarEntry
    {
        public string Title;
        public AutomationElement Element;
    }

    internal static class UiaEngine
    {
        private static readonly Regex CidUrlRegex = new Regex(@"/c/([0-9a-fA-F\-]{36})(?:[?#]|$)", RegexOptions.Compiled);
        private static readonly Regex InputNameRegex = new Regex(@"消息输入框|訊息輸入框|Message|Ask anything|Chat input", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        private static readonly Regex QueueTextRegex = new Regex(@"排队消息|排隊訊息|Queued", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        private static readonly Regex ForceBtnRegex = new Regex(@"立即发送|立即傳送|马上发送|馬上傳送|强制发送|強制傳送|立刻发送|立刻傳送|立即提交|Send now|Send immediately|^发送$|^傳送$|^Send$", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        private static readonly Regex SlashSplitRegex = new Regex(@"^(/\S+)\s+(.+)$", RegexOptions.Compiled);

        private static Process FindAntigravityProcess()
        {
            foreach (var p in Process.GetProcessesByName("Antigravity"))
            {
                try
                {
                    if (p.MainWindowHandle != IntPtr.Zero) return p;
                }
                catch { }
            }
            return null;
        }

        public static Dictionary<string, string> GetSidebarMap()
        {
            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            Process proc = FindAntigravityProcess();
            if (proc == null) return map;
            try
            {
                AutomationElement root = AutomationElement.FromHandle(proc.MainWindowHandle);
                var links = GetSidebarLinks(root);
                foreach (var kv in links)
                    map[kv.Key] = kv.Value.Title;
            }
            catch { }
            return map;
        }

        private static Dictionary<string, SidebarEntry> GetSidebarLinks(AutomationElement root)
        {
            var result = new Dictionary<string, SidebarEntry>(StringComparer.OrdinalIgnoreCase);
            var cond = new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Hyperlink);
            var cr = new CacheRequest();
            cr.Add(AutomationElement.NameProperty);
            cr.Add(ValuePattern.Pattern);
            cr.Add(ValuePattern.ValueProperty);
            cr.TreeScope = TreeScope.Element;
            using (cr.Activate())
            {
                AutomationElementCollection links = root.FindAll(TreeScope.Descendants, cond);
                foreach (AutomationElement el in links)
                {
                    try
                    {
                        object pat;
                        if (!el.TryGetCachedPattern(ValuePattern.Pattern, out pat)) continue;
                        string val = ((ValuePattern)pat).Cached.Value;
                        if (string.IsNullOrEmpty(val)) continue;
                        Match m = CidUrlRegex.Match(val);
                        if (!m.Success) continue;
                        string id = m.Groups[1].Value.ToLowerInvariant();
                        result[id] = new SidebarEntry
                        {
                            Title = el.Cached.Name ?? "",
                            Element = el
                        };
                    }
                    catch { }
                }
            }
            return result;
        }

        private static string GetActiveConversationId(AutomationElement root)
        {
            try
            {
                var cond = new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Document);
                var cr = new CacheRequest();
                cr.Add(ValuePattern.Pattern);
                cr.Add(ValuePattern.ValueProperty);
                cr.TreeScope = TreeScope.Element;
                using (cr.Activate())
                {
                    AutomationElementCollection docs = root.FindAll(TreeScope.Descendants, cond);
                    foreach (AutomationElement d in docs)
                    {
                        try
                        {
                            object pat;
                            if (!d.TryGetCachedPattern(ValuePattern.Pattern, out pat)) continue;
                            string val = ((ValuePattern)pat).Cached.Value;
                            if (string.IsNullOrEmpty(val)) continue;
                            Match m = CidUrlRegex.Match(val);
                            if (m.Success) return m.Groups[1].Value.ToLowerInvariant();
                        }
                        catch { }
                    }
                }
            }
            catch { }
            return null;
        }

        private static bool ActivateLink(AutomationElement el, bool forceClick)
        {
            try
            {
                object sp;
                if (el.TryGetCurrentPattern(ScrollItemPattern.Pattern, out sp))
                {
                    ((ScrollItemPattern)sp).ScrollIntoView();
                    Thread.Sleep(50);
                }
            }
            catch { }

            if (!forceClick)
            {
                try
                {
                    object ip;
                    if (el.TryGetCurrentPattern(InvokePattern.Pattern, out ip))
                    {
                        ((InvokePattern)ip).Invoke();
                        return true;
                    }
                }
                catch { }
            }

            try
            {
                Rect rect = el.Current.BoundingRectangle;
                if (!rect.IsEmpty && rect.Width > 0 && rect.Height > 0 && rect.Y >= 0)
                {
                    Native.ClickAt((int)(rect.X + rect.Width / 2.0), (int)(rect.Y + rect.Height / 2.0));
                    return true;
                }
            }
            catch { }
            return false;
        }

        private static bool WaitForActiveCid(AutomationElement root, string targetCid, int timeoutMs)
        {
            var sw = Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < timeoutMs)
            {
                if (string.Equals(GetActiveConversationId(root), targetCid, StringComparison.OrdinalIgnoreCase))
                    return true;
                Thread.Sleep(40);
            }
            return string.Equals(GetActiveConversationId(root), targetCid, StringComparison.OrdinalIgnoreCase);
        }

        private static bool SwitchToConversation(AutomationElement root, string targetCid, AutomationElement cachedEl, int maxWaitMs)
        {
            AutomationElement el = cachedEl;
            if (el == null)
            {
                var fresh = GetSidebarLinks(root);
                SidebarEntry entry;
                if (fresh.TryGetValue(targetCid, out entry)) el = entry.Element;
            }
            if (el != null)
            {
                if (ActivateLink(el, false) && WaitForActiveCid(root, targetCid, maxWaitMs))
                    return true;
            }

            var fresh2 = GetSidebarLinks(root);
            SidebarEntry entry2;
            if (fresh2.TryGetValue(targetCid, out entry2))
            {
                if (ActivateLink(entry2.Element, true) && WaitForActiveCid(root, targetCid, maxWaitMs + 150))
                    return true;
            }
            return false;
        }

        private static AutomationElement WaitForChatInput(AutomationElement root, int timeoutMs)
        {
            var cbCond = new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.ComboBox);
            var cr = new CacheRequest();
            cr.Add(AutomationElement.NameProperty);
            cr.Add(AutomationElement.BoundingRectangleProperty);
            cr.TreeScope = TreeScope.Element;
            var sw = Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < timeoutMs)
            {
                try
                {
                    using (cr.Activate())
                    {
                        AutomationElementCollection combos = root.FindAll(TreeScope.Descendants, cbCond);
                        foreach (AutomationElement cb in combos)
                        {
                            string cn = cb.Cached.Name ?? "";
                            if (!InputNameRegex.IsMatch(cn)) continue;
                            Rect r = cb.Cached.BoundingRectangle;
                            if (!r.IsEmpty && r.Width > 50 && r.Height > 10)
                                return cb;
                        }
                    }
                }
                catch { }
                Thread.Sleep(35);
            }
            return null;
        }

        private static bool TryForceSendButton(AutomationElement root, int timeoutMs)
        {
            var txtCond = new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Text);
            var btnCond = new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button);
            var cr = new CacheRequest();
            cr.Add(AutomationElement.NameProperty);
            cr.Add(AutomationElement.BoundingRectangleProperty);
            cr.TreeScope = TreeScope.Element;
            var sw = Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < timeoutMs)
            {
                try
                {
                    double queueY = -1;
                    using (cr.Activate())
                    {
                        AutomationElementCollection texts = root.FindAll(TreeScope.Descendants, txtCond);
                        foreach (AutomationElement tx in texts)
                        {
                            string tn = tx.Cached.Name ?? "";
                            if (!QueueTextRegex.IsMatch(tn)) continue;
                            Rect qr = tx.Cached.BoundingRectangle;
                            if (!qr.IsEmpty && qr.Width > 0 && qr.Height > 0 && qr.Y > 0)
                            {
                                queueY = qr.Y;
                                break;
                            }
                        }
                    }

                    if (queueY > 0)
                    {
                        using (cr.Activate())
                        {
                            AutomationElementCollection btns = root.FindAll(TreeScope.Descendants, btnCond);
                            foreach (AutomationElement b in btns)
                            {
                                string bn = b.Cached.Name ?? "";
                                if (!ForceBtnRegex.IsMatch(bn)) continue;
                                Rect r = b.Cached.BoundingRectangle;
                                if (r.IsEmpty || r.Width <= 0 || r.Height <= 0) continue;
                                if (r.Y < queueY - 25 || r.Y > queueY + 150) continue;

                                bool invoked = false;
                                try
                                {
                                    object ip;
                                    if (b.TryGetCurrentPattern(InvokePattern.Pattern, out ip))
                                    {
                                        ((InvokePattern)ip).Invoke();
                                        invoked = true;
                                    }
                                }
                                catch { }
                                if (!invoked)
                                    Native.ClickAt((int)(r.X + r.Width / 2.0), (int)(r.Y + r.Height / 2.0));
                                Thread.Sleep(140);
                                return true;
                            }
                        }
                    }
                }
                catch { }
                Thread.Sleep(60);
            }
            return false;
        }

        public static string RunCompactOnSta(string cidLower, string text, bool isFast, bool forceSend, bool restoreView)
        {
            string result = "ERR:UNKNOWN";
            Exception caught = null;
            var t = new Thread(() =>
            {
                try
                {
                    result = RunCompact(cidLower, text, isFast, forceSend, restoreView);
                }
                catch (Exception ex)
                {
                    caught = ex;
                }
            });
            t.SetApartmentState(ApartmentState.STA);
            t.IsBackground = true;
            t.Start();
            t.Join(25000);
            if (caught != null) return "ERR:" + caught.Message;
            return result;
        }

        private static string RunCompact(string cidLower, string text, bool isFast, bool forceSend, bool restoreView)
        {
            Process proc = FindAntigravityProcess();
            if (proc == null) return "ERR:WINDOW_NOT_FOUND";

            var totalSw = Stopwatch.StartNew();
            IntPtr hwnd = proc.MainWindowHandle;
            IntPtr prevHwnd = Native.GetForegroundWindow();
            Native.POINT prevPt;
            Native.GetCursorPos(out prevPt);
            bool wasMinimized = Native.IsIconic(hwnd);

            if (wasMinimized)
            {
                Native.ShowWindow(hwnd, 9);
                Thread.Sleep(180);
            }
            Native.SetForegroundWindow(hwnd);
            Thread.Sleep(isFast ? 80 : 180);

            AutomationElement root = AutomationElement.FromHandle(hwnd);
            var links = GetSidebarLinks(root);
            SidebarEntry targetEntry;
            if (!links.TryGetValue(cidLower, out targetEntry))
                return "SKIP:NOT_IN_SIDEBAR";

            string origCid = GetActiveConversationId(root);
            AutomationElement origEl = null;
            SidebarEntry origEntry;
            if (!string.IsNullOrEmpty(origCid) && links.TryGetValue(origCid, out origEntry))
                origEl = origEntry.Element;
            bool switched = !string.Equals(origCid, cidLower, StringComparison.OrdinalIgnoreCase);

            int switchTimeout = isFast ? 500 : 900;
            int charDelayMs   = isFast ? 0   : 28;
            int slashWaitMs   = isFast ? 200 : 450;
            int enterWaitMs   = isFast ? 110 : 280;
            int forcePollMs   = isFast ? 550 : 800;
            int postHoldMs    = isFast ? 0   : 1800;

            if (switched)
            {
                if (!SwitchToConversation(root, cidLower, targetEntry.Element, switchTimeout))
                    return "SKIP:SWITCH_FAILED";
                if (!isFast) Thread.Sleep(350);
            }

            AutomationElement inputEl = WaitForChatInput(root, 800);
            if (inputEl == null) return "ERR:INPUT_NOT_FOUND";

            Rect ir = inputEl.Current.BoundingRectangle;
            Native.ClickAt((int)(ir.X + ir.Width / 2.0), (int)(ir.Y + ir.Height / 2.0));
            Thread.Sleep(isFast ? 60 : 120);

            string oldClip = null;
            try
            {
                if (Clipboard.ContainsText()) oldClip = Clipboard.GetText();
            }
            catch { }

            string slashCmd = (text ?? "/compact").Trim();
            string suffixText = "";
            Match sm = SlashSplitRegex.Match(slashCmd);
            if (sm.Success)
            {
                slashCmd = sm.Groups[1].Value;
                suffixText = sm.Groups[2].Value;
            }

            SendKeys.SendWait("^a");
            Thread.Sleep(25);
            SendKeys.SendWait("{BACKSPACE}");
            Thread.Sleep(30);
            Native.TypeUnicode(slashCmd, charDelayMs);
            Thread.Sleep(slashWaitMs);
            SendKeys.SendWait("{ENTER}");
            Thread.Sleep(enterWaitMs);

            if (suffixText.Length > 0)
            {
                try { Clipboard.SetText(suffixText); } catch { }
                Thread.Sleep(35);
                SendKeys.SendWait("^v");
                Thread.Sleep(isFast ? 80 : 220);
                SendKeys.SendWait("{ENTER}");
                Thread.Sleep(enterWaitMs);
            }
            else
            {
                try
                {
                    object vp;
                    if (inputEl.TryGetCurrentPattern(ValuePattern.Pattern, out vp))
                    {
                        string remain = ((ValuePattern)vp).Current.Value;
                        if (!string.IsNullOrEmpty(remain) && remain.Trim().Length > 0)
                        {
                            SendKeys.SendWait("{ENTER}");
                            Thread.Sleep(enterWaitMs);
                        }
                    }
                }
                catch { }
            }

            try
            {
                if (oldClip != null) Clipboard.SetText(oldClip);
            }
            catch { }

            string resultTag = "OK:SENT";
            if (forceSend)
            {
                if (TryForceSendButton(root, forcePollMs))
                    resultTag = "OK:FORCE_SENT";
            }

            if (restoreView)
            {
                if (postHoldMs > 0) Thread.Sleep(postHoldMs);
                if (switched)
                {
                    bool restored = false;
                    if (!string.IsNullOrEmpty(origCid))
                        restored = SwitchToConversation(root, origCid, origEl, 650);
                    if (!restored)
                    {
                        SendKeys.SendWait("%{LEFT}");
                        Thread.Sleep(180);
                        if (!string.IsNullOrEmpty(origCid) &&
                            string.Equals(GetActiveConversationId(root), origCid, StringComparison.OrdinalIgnoreCase))
                        {
                            restored = true;
                        }
                    }
                    if (restored)
                    {
                        resultTag += "|restored=yes";
                    }
                    else
                    {
                        string cur = GetActiveConversationId(root) ?? "none";
                        string oShort = string.IsNullOrEmpty(origCid) ? "none" : origCid.Substring(0, Math.Min(8, origCid.Length));
                        string cShort = cur.Substring(0, Math.Min(8, cur.Length));
                        resultTag += "|restored=no(orig=" + oShort + ",cur=" + cShort + ")";
                    }
                }
                if (wasMinimized)
                    Native.ShowWindow(hwnd, 6); // SW_MINIMIZE
                Native.SetCursorPos(prevPt.X, prevPt.Y);
                if (prevHwnd != IntPtr.Zero && prevHwnd != hwnd)
                    Native.SetForegroundWindow(prevHwnd);
            }

            resultTag += "|ms=" + totalSw.ElapsedMilliseconds;
            return resultTag;
        }
    }
}
