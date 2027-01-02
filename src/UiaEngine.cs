using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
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
        public static extern bool BringWindowToTop(IntPtr hWnd);

        [DllImport("user32.dll")]
        public static extern void SwitchToThisWindow(IntPtr hWnd, bool fAltTab);

        [DllImport("user32.dll")]
        public static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);

        [DllImport("user32.dll")]
        public static extern bool AllowSetForegroundWindow(int dwProcessId);

        [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        public static extern bool PostMessage(IntPtr hWnd, uint Msg, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool SystemParametersInfo(uint uiAction, uint uiParam, ref bool pvParam, uint fWinIni);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern IntPtr OpenInputDesktop(uint dwFlags, bool fInherit, uint dwDesiredAccess);

        [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        public static extern IntPtr OpenDesktop(string lpszDesktop, uint dwFlags, bool fInherit, uint dwDesiredAccess);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool CloseDesktop(IntPtr hDesktop);

        public delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool EnumDesktopWindows(IntPtr hDesktop, EnumWindowsProc lpfn, IntPtr lParam);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool IsWindowVisible(IntPtr hWnd);

        [DllImport("user32.dll")]
        public static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

        [DllImport("user32.dll")]
        public static extern bool AttachThreadInput(uint idAttach, uint idAttachTo, bool fAttach);

        [DllImport("kernel32.dll")]
        public static extern uint GetCurrentThreadId();

        [DllImport("user32.dll")]
        public static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

        [DllImport("user32.dll")]
        public static extern bool IsIconic(IntPtr hWnd);

        [StructLayout(LayoutKind.Sequential)]
        public struct RECT { public int Left, Top, Right, Bottom; }

        [DllImport("user32.dll")]
        public static extern bool EnumChildWindows(IntPtr hWndParent, EnumWindowsProc lpEnumFunc, IntPtr lParam);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        public static extern int GetClassName(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);

        [DllImport("user32.dll")]
        public static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

        [DllImport("user32.dll")]
        public static extern bool ScreenToClient(IntPtr hWnd, ref POINT lpPoint);

        private const uint WM_KEYDOWN = 0x0100;
        private const uint WM_KEYUP = 0x0101;
        private const uint WM_CHAR = 0x0102;
        private const uint WM_LBUTTONDOWN = 0x0201;
        private const uint WM_LBUTTONUP = 0x0202;

        [DllImport("user32.dll")]
        public static extern bool GetCursorPos(out POINT lpPoint);

        [DllImport("user32.dll")]
        public static extern bool SetCursorPos(int X, int Y);

        [DllImport("user32.dll")]
        public static extern IntPtr WindowFromPoint(POINT Point);

        [DllImport("user32.dll")]
        public static extern IntPtr GetAncestor(IntPtr hwnd, uint gaFlags);

        [DllImport("user32.dll")]
        public static extern void mouse_event(uint dwFlags, uint dx, uint dy, uint dwData, UIntPtr dwExtraInfo);

        [DllImport("user32.dll")]
        public static extern bool SetProcessDpiAwarenessContext(IntPtr dpiContext);

        [DllImport("user32.dll")]
        public static extern bool SetProcessDPIAware();

        private const uint MOUSEEVENTF_MOVE = 0x0001;
        private const uint MOUSEEVENTF_LEFTDOWN = 0x0002;
        private const uint MOUSEEVENTF_LEFTUP = 0x0004;
        private const uint SPI_GETSCREENSAVERRUNNING = 0x0072;
        private const uint WM_CLOSE = 0x0010;
        private const uint WM_SYSCOMMAND = 0x0112;
        private const int SC_SCREENSAVE = 0xF140;
        private const uint SWP_NOSIZE = 0x0001;
        private const uint SWP_NOMOVE = 0x0002;
        private const uint SWP_SHOWWINDOW = 0x0040;
        private const uint DESKTOP_READOBJECTS = 0x0001;
        private const uint DESKTOP_ENUMERATE = 0x0040;
        private static readonly IntPtr HWND_TOPMOST = new IntPtr(-1);
        private static readonly IntPtr HWND_NOTOPMOST = new IntPtr(-2);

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

        public static bool IsScreenSaverRunning()
        {
            try
            {
                bool running = false;
                if (SystemParametersInfo(SPI_GETSCREENSAVERRUNNING, 0, ref running, 0))
                    return running;
            }
            catch { }
            return false;
        }

        public static bool IsScreenSaverSecure()
        {
            try
            {
                using (var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Control Panel\Desktop", false))
                {
                    if (key != null)
                    {
                        object v = key.GetValue("ScreenSaverIsSecure");
                        if (v != null && string.Equals(v.ToString().Trim(), "1", StringComparison.Ordinal))
                            return true;
                    }
                }
            }
            catch { }
            return false;
        }

        public static bool IsInputDesktopAccessible()
        {
            IntPtr hDesk = IntPtr.Zero;
            try
            {
                hDesk = OpenInputDesktop(0, false, DESKTOP_READOBJECTS);
                return hDesk != IntPtr.Zero;
            }
            catch { return false; }
            finally
            {
                if (hDesk != IntPtr.Zero) CloseDesktop(hDesk);
            }
        }

        public static string GetProcessNameForWindow(IntPtr hWnd)
        {
            if (hWnd == IntPtr.Zero) return "none";
            try
            {
                uint pid;
                GetWindowThreadProcessId(hWnd, out pid);
                if (pid == 0) return "none";
                using (var p = Process.GetProcessById((int)pid))
                    return string.IsNullOrEmpty(p.ProcessName) ? ("pid:" + pid) : p.ProcessName;
            }
            catch { return "unknown"; }
        }

        public static string DescribeForegroundState()
        {
            IntPtr fg = GetForegroundWindow();
            string proc = GetProcessNameForWindow(fg);
            bool ss = IsScreenSaverRunning();
            bool deskOk = IsInputDesktopAccessible();
            string s = "fg=" + proc + "|ss=" + (ss ? "1" : "0");
            if (!deskOk) s += "|desk=locked";
            return s;
        }

        // Cleanly dismisses an UNLOCKED screensaver (e.g. Bubbles.scr with ScreenSaverIsSecure=0).
        // Never touches secure/locked screensavers.
        public static bool DismissUnlockedScreenSaver()
        {
            if (!IsScreenSaverRunning()) return false;
            if (IsScreenSaverSecure()) return false;

            try
            {
                IntPtr hDesk = OpenDesktop("Screen-saver", 0, false, DESKTOP_READOBJECTS | DESKTOP_ENUMERATE);
                if (hDesk != IntPtr.Zero)
                {
                    try
                    {
                        EnumDesktopWindows(hDesk, (w, l) =>
                        {
                            if (IsWindowVisible(w))
                                PostMessage(w, WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
                            return true;
                        }, IntPtr.Zero);
                    }
                    finally { CloseDesktop(hDesk); }
                }
            }
            catch { }

            try
            {
                IntPtr fg = GetForegroundWindow();
                if (fg != IntPtr.Zero)
                {
                    uint pid;
                    GetWindowThreadProcessId(fg, out pid);
                    if (pid != 0)
                    {
                        try
                        {
                            using (var p = Process.GetProcessById((int)pid))
                            {
                                string path = "";
                                try { path = p.MainModule != null ? (p.MainModule.FileName ?? "") : ""; } catch { }
                                if (path.EndsWith(".scr", StringComparison.OrdinalIgnoreCase))
                                    PostMessage(fg, WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
                            }
                        }
                        catch { }
                    }
                }
            }
            catch { }

            // Gentle 2px relative mouse nudge & back wakes non-secure screensavers (like Bubbles.scr)
            try
            {
                int cbSize = Marshal.SizeOf(typeof(INPUT));
                var move = new INPUT[2];
                move[0].type = 0; // INPUT_MOUSE
                move[0].U.mi.dx = 2;
                move[0].U.mi.dy = 0;
                move[0].U.mi.dwFlags = MOUSEEVENTF_MOVE;
                move[1].type = 0;
                move[1].U.mi.dx = -2;
                move[1].U.mi.dy = 0;
                move[1].U.mi.dwFlags = MOUSEEVENTF_MOVE;
                SendInput(2, move, cbSize);
            }
            catch { }

            var sw = Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < 700)
            {
                if (!IsScreenSaverRunning()) return true;
                Thread.Sleep(50);
            }
            return !IsScreenSaverRunning();
        }

        public static void RestoreScreenSaver(IntPtr anyWindow)
        {
            if (anyWindow == IntPtr.Zero) return;
            try
            {
                Thread.Sleep(150);
                PostMessage(anyWindow, WM_SYSCOMMAND, new IntPtr(SC_SCREENSAVE), IntPtr.Zero);
            }
            catch { }
        }

        public static bool ForceForeground(IntPtr target)
        {
            if (target == IntPtr.Zero) return false;
            if (GetForegroundWindow() == target) return true;

            uint curTid = GetCurrentThreadId();
            uint fgPid, targetPid;
            IntPtr fg = GetForegroundWindow();
            uint fgTid = fg != IntPtr.Zero ? GetWindowThreadProcessId(fg, out fgPid) : 0;
            uint targetTid = GetWindowThreadProcessId(target, out targetPid);

            bool attachedFg = false;
            bool attachedTarget = false;
            if (fgTid != 0 && fgTid != curTid)
                attachedFg = AttachThreadInput(curTid, fgTid, true);
            if (targetTid != 0 && targetTid != curTid && targetTid != fgTid)
                attachedTarget = AttachThreadInput(curTid, targetTid, true);

            try
            {
                try { AllowSetForegroundWindow(-1); } catch { }
                if (IsIconic(target)) ShowWindow(target, 9);
                BringWindowToTop(target);
                SetForegroundWindow(target);

                if (GetForegroundWindow() != target)
                {
                    SwitchToThisWindow(target, true);
                    SetForegroundWindow(target);
                }

                if (GetForegroundWindow() != target)
                {
                    // Brief TOPMOST -> NOTOPMOST z-order nudge for stubborn non-elevated foreground locks
                    SetWindowPos(target, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_SHOWWINDOW);
                    SetWindowPos(target, HWND_NOTOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_SHOWWINDOW);
                    BringWindowToTop(target);
                    SetForegroundWindow(target);
                }
            }
            finally
            {
                if (attachedTarget) AttachThreadInput(curTid, targetTid, false);
                if (attachedFg) AttachThreadInput(curTid, fgTid, false);
            }
            return GetForegroundWindow() == target;
        }

        public static bool EnsureForeground(IntPtr targetHwnd, int retries)
        {
            for (int i = 0; i < retries; i++)
            {
                if (GetForegroundWindow() == targetHwnd) return true;
                ForceForeground(targetHwnd);
                Thread.Sleep(70);
                if (GetForegroundWindow() == targetHwnd) return true;
            }
            return GetForegroundWindow() == targetHwnd;
        }

        public static bool IsPointOnTargetWindow(IntPtr targetHwnd, int x, int y)
        {
            if (targetHwnd == IntPtr.Zero || GetForegroundWindow() != targetHwnd) return false;
            POINT pt;
            pt.X = x;
            pt.Y = y;
            IntPtr hit = WindowFromPoint(pt);
            if (hit == IntPtr.Zero) return false;
            if (hit == targetHwnd) return true;
            IntPtr hitRoot = GetAncestor(hit, 2); // GA_ROOT
            if (hitRoot == targetHwnd) return true;
            uint targetPid, hitPid;
            GetWindowThreadProcessId(targetHwnd, out targetPid);
            GetWindowThreadProcessId(hitRoot != IntPtr.Zero ? hitRoot : hit, out hitPid);
            return targetPid != 0 && targetPid == hitPid;
        }

        // The ONLY mouse-click primitive in this codebase: refuses to click if target window is unfocused or occluded.
        public static bool SafeClickAt(IntPtr targetHwnd, int x, int y)
        {
            if (!IsPointOnTargetWindow(targetHwnd, x, y)) return false;
            SetCursorPos(x, y);
            Thread.Sleep(25);
            if (!IsPointOnTargetWindow(targetHwnd, x, y)) return false;
            mouse_event(MOUSEEVENTF_LEFTDOWN, 0, 0, 0, UIntPtr.Zero);
            Thread.Sleep(20);
            mouse_event(MOUSEEVENTF_LEFTUP, 0, 0, 0, UIntPtr.Zero);
            return true;
        }

        public static bool SafeSendKeys(IntPtr targetHwnd, string keys)
        {
            if (GetForegroundWindow() != targetHwnd) return false;
            SendKeys.SendWait(keys);
            return true;
        }

        public static bool SafeTypeUnicode(IntPtr targetHwnd, string text)
        {
            if (string.IsNullOrEmpty(text)) return true;
            if (GetForegroundWindow() != targetHwnd) return false;
            int cbSize = Marshal.SizeOf(typeof(INPUT));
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
            return true;
        }

        // Background delivery primitives targeting Antigravity's Chrome_RenderWidgetHostHWND directly.
        // Used only when Windows has no foreground window (GetForegroundWindow() == IntPtr.Zero), e.g. minimized/idle RDP.
        public static List<IntPtr> FindRenderWidgetHosts(IntPtr parent, int screenX, int screenY)
        {
            var matched = new List<IntPtr>();
            var fallback = new List<IntPtr>();
            try
            {
                EnumChildWindows(parent, (h, l) =>
                {
                    if (!IsWindowVisible(h)) return true;
                    var sb = new StringBuilder(128);
                    GetClassName(h, sb, sb.Capacity);
                    if (sb.ToString().IndexOf("RenderWidgetHost", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        RECT r;
                        if (GetWindowRect(h, out r) && screenX >= r.Left && screenX <= r.Right && screenY >= r.Top && screenY <= r.Bottom)
                            matched.Add(h);
                        else
                            fallback.Add(h);
                    }
                    return true;
                }, IntPtr.Zero);
            }
            catch { }
            matched.Reverse();
            fallback.Reverse();
            var result = new List<IntPtr>(matched);
            result.AddRange(fallback);
            if (parent != IntPtr.Zero && !result.Contains(parent))
                result.Add(parent);
            return result;
        }

        public static bool CanUseBackgroundDelivery(IntPtr targetHwnd)
        {
            IntPtr fg = GetForegroundWindow();
            return fg == IntPtr.Zero || fg == targetHwnd;
        }

        public static bool PostClickAt(IntPtr targetHwnd, IntPtr renderHwnd, int screenX, int screenY)
        {
            if (renderHwnd == IntPtr.Zero || !CanUseBackgroundDelivery(targetHwnd)) return false;
            POINT pt = new POINT { X = screenX, Y = screenY };
            ScreenToClient(renderHwnd, ref pt);
            IntPtr lParam = (IntPtr)(((pt.Y & 0xFFFF) << 16) | (pt.X & 0xFFFF));
            PostMessage(renderHwnd, WM_LBUTTONDOWN, (IntPtr)1, lParam);
            Thread.Sleep(20);
            PostMessage(renderHwnd, WM_LBUTTONUP, IntPtr.Zero, lParam);
            return true;
        }

        public static bool PostTypeUnicode(IntPtr targetHwnd, IntPtr renderHwnd, string text, int delayMs)
        {
            if (string.IsNullOrEmpty(text)) return true;
            if (renderHwnd == IntPtr.Zero || !CanUseBackgroundDelivery(targetHwnd)) return false;
            int step = delayMs > 0 ? delayMs : 6;
            foreach (char c in text)
            {
                if (!CanUseBackgroundDelivery(targetHwnd)) return false;
                PostMessage(renderHwnd, WM_CHAR, (IntPtr)c, (IntPtr)1);
                Thread.Sleep(step);
            }
            return true;
        }

        public static bool PostKey(IntPtr targetHwnd, IntPtr renderHwnd, ushort vk, ushort scan)
        {
            if (renderHwnd == IntPtr.Zero || !CanUseBackgroundDelivery(targetHwnd)) return false;
            uint downLp = ((uint)scan << 16) | 1u;
            uint upLp = ((uint)scan << 16) | 1u | 0xC0000000u;
            PostMessage(renderHwnd, WM_KEYDOWN, (IntPtr)vk, (IntPtr)unchecked((int)downLp));
            Thread.Sleep(20);
            PostMessage(renderHwnd, WM_KEYUP, (IntPtr)vk, (IntPtr)unchecked((int)upLp));
            return true;
        }
    }

    internal sealed class SidebarEntry
    {
        public string Title;
        public string Project;
        public AutomationElement Element;
    }

    internal sealed class SidebarInfo
    {
        public string Title;
        public string Project;
    }

    internal static class UiaEngine
    {
        private static readonly Regex CidUrlRegex = new Regex(@"/c/([0-9a-fA-F\-]{36})(?:[?#]|$)", RegexOptions.Compiled);
        private static readonly Regex ProjectSuffixRegex = new Regex(@",\s*(这台电脑|這台電腦|This computer|Local).*$", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        private static readonly Regex ProjectOptsRegex = new Regex(@"^(项目选项|專案選項|Project options)$", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        private static readonly Regex StandaloneSecRegex = new Regex(@"^(对话|對話|Conversations|Other conversations|其他对话|其他對話)$", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        private static readonly Regex InputNameRegex = new Regex(@"消息输入框|訊息輸入框|Message|Ask anything|Chat input", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        private static readonly Regex InputSendBtnRegex = new Regex(@"发送|傳送|Send|提交|Submit|队列|佇列|Queue|排队|排隊", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        private static readonly Regex InputSendExcludeRegex = new Regex(@"立即|马上|馬上|强制|強制|立刻|now|immediately|模型|model|取消|cancel|停止|stop|语音|語音|voice|上下文|context|权限|權限|permission", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        private static readonly Regex ForceBtnRegex = new Regex(@"立即发送|立即傳送|马上发送|馬上傳送|强制发送|強制傳送|立刻发送|立刻傳送|立即提交|Send now|Send immediately|^发送$|^傳送$|^Send$", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        private static readonly Regex ExplicitForceBtnRegex = new Regex(@"立即发送|立即傳送|马上发送|馬上傳送|强制发送|強制傳送|立刻发送|立刻傳送|立即提交|Send now|Send immediately", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        private static readonly Regex QueuedBannerRegex = new Regex(@"排队消息|排隊訊息|Queued", RegexOptions.Compiled | RegexOptions.IgnoreCase);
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

        public static Dictionary<string, SidebarInfo> GetSidebarInfoMap()
        {
            var map = new Dictionary<string, SidebarInfo>(StringComparer.OrdinalIgnoreCase);
            Process proc = FindAntigravityProcess();
            if (proc == null) return map;
            try
            {
                AutomationElement root = AutomationElement.FromHandle(proc.MainWindowHandle);
                foreach (var kv in GetSidebarLinks(root))
                    map[kv.Key] = new SidebarInfo { Title = kv.Value.Title, Project = kv.Value.Project };
            }
            catch { }
            return map;
        }

        private static Dictionary<string, SidebarEntry> GetSidebarLinks(AutomationElement root)
        {
            var result = new Dictionary<string, SidebarEntry>(StringComparer.OrdinalIgnoreCase);
            var orCond = new OrCondition(
                new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button),
                new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Hyperlink));
            var cr = new CacheRequest();
            cr.Add(AutomationElement.ControlTypeProperty);
            cr.Add(AutomationElement.NameProperty);
            cr.Add(ValuePattern.Pattern);
            cr.Add(ValuePattern.ValueProperty);
            cr.TreeScope = TreeScope.Element;

            var items = new List<AutomationElement>();
            using (cr.Activate())
            {
                foreach (AutomationElement el in root.FindAll(TreeScope.Descendants, orCond))
                    items.Add(el);
            }

            string curProject = "";
            for (int i = 0; i < items.Count; i++)
            {
                AutomationElement el = items[i];
                try
                {
                    ControlType ct = el.Cached.ControlType;
                    string name = (el.Cached.Name ?? "").Trim();
                    if (ct == ControlType.Button)
                    {
                        if (StandaloneSecRegex.IsMatch(name))
                        {
                            curProject = "";
                            continue;
                        }
                        if (i + 1 < items.Count && items[i + 1].Cached.ControlType == ControlType.Button)
                        {
                            string nextName = (items[i + 1].Cached.Name ?? "").Trim();
                            if (ProjectOptsRegex.IsMatch(nextName) && name.Length > 0)
                            {
                                curProject = ProjectSuffixRegex.Replace(name, "").Trim();
                                continue;
                            }
                        }
                        continue;
                    }

                    object pat;
                    if (!el.TryGetCachedPattern(ValuePattern.Pattern, out pat)) continue;
                    string val = ((ValuePattern)pat).Cached.Value;
                    if (string.IsNullOrEmpty(val)) continue;
                    Match m = CidUrlRegex.Match(val);
                    if (!m.Success) continue;
                    result[m.Groups[1].Value.ToLowerInvariant()] = new SidebarEntry
                    {
                        Title = name,
                        Project = curProject,
                        Element = el
                    };
                }
                catch { }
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
                    foreach (AutomationElement d in root.FindAll(TreeScope.Descendants, cond))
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

        private static bool ActivateLink(IntPtr hwnd, AutomationElement el, bool forceClick, Rect winRect)
        {
            try
            {
                object sp;
                if (el.TryGetCurrentPattern(ScrollItemPattern.Pattern, out sp))
                {
                    ((ScrollItemPattern)sp).ScrollIntoView();
                    Thread.Sleep(80);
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
                if (!rect.IsEmpty && rect.Width > 0 && rect.Height > 0 &&
                    rect.Y >= winRect.Top && rect.Bottom <= winRect.Bottom)
                {
                    return Native.SafeClickAt(hwnd, (int)(rect.X + rect.Width / 2.0), (int)(rect.Y + rect.Height / 2.0));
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

        private static bool SwitchToConversation(IntPtr hwnd, AutomationElement root, string targetCid, AutomationElement cachedEl, int maxWaitMs)
        {
            Rect winRect = Rect.Empty;
            try { winRect = root.Current.BoundingRectangle; } catch { }

            AutomationElement el = cachedEl;
            if (el == null)
            {
                SidebarEntry entry;
                if (GetSidebarLinks(root).TryGetValue(targetCid, out entry)) el = entry.Element;
            }
            if (el != null && ActivateLink(hwnd, el, false, winRect) && WaitForActiveCid(root, targetCid, maxWaitMs))
                return true;

            SidebarEntry entry2;
            if (GetSidebarLinks(root).TryGetValue(targetCid, out entry2))
            {
                if (Native.GetForegroundWindow() == hwnd)
                {
                    try
                    {
                        entry2.Element.SetFocus();
                        Thread.Sleep(70);
                        if (Native.SafeSendKeys(hwnd, "{ENTER}") && WaitForActiveCid(root, targetCid, maxWaitMs + 150))
                            return true;
                    }
                    catch { }
                }
                if (ActivateLink(hwnd, entry2.Element, true, winRect) && WaitForActiveCid(root, targetCid, maxWaitMs + 150))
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
                        foreach (AutomationElement cb in root.FindAll(TreeScope.Descendants, cbCond))
                        {
                            if (!InputNameRegex.IsMatch(cb.Cached.Name ?? "")) continue;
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

        // Finds the tight input-card container (input box + bottom toolbar, e.g. ANCESTOR 1).
        private static AutomationElement FindInputCardContainer(AutomationElement inputEl, AutomationElement root, Rect inputRect)
        {
            if (inputEl == null) return null;
            try
            {
                var walker = TreeWalker.ControlViewWalker;
                AutomationElement cur = inputEl;
                AutomationElement best = null;
                for (int i = 0; i < 6 && cur != null; i++)
                {
                    cur = walker.GetParent(cur);
                    if (cur == null || (root != null && Automation.Compare(cur, root))) break;
                    Rect r = cur.Current.BoundingRectangle;
                    if (r.IsEmpty) continue;
                    if (r.Y < inputRect.Y - 60) break;
                    if (r.X < inputRect.X - 120 || r.Right > inputRect.Right + 120) break;
                    if (r.Bottom >= inputRect.Bottom + 20)
                        best = cur;
                }
                return best;
            }
            catch { return null; }
        }

        // Finds the chat-column container spanning above the input box (includes queued-message bar, excludes sidebars).
        private static AutomationElement FindChatColumnContainer(AutomationElement inputEl, AutomationElement root, Rect inputRect)
        {
            if (inputEl == null) return null;
            try
            {
                var walker = TreeWalker.ControlViewWalker;
                AutomationElement cur = inputEl;
                AutomationElement best = null;
                for (int i = 0; i < 8 && cur != null; i++)
                {
                    cur = walker.GetParent(cur);
                    if (cur == null || (root != null && Automation.Compare(cur, root))) break;
                    Rect r = cur.Current.BoundingRectangle;
                    if (r.IsEmpty) continue;
                    if (r.X < inputRect.X - 120 || r.Right > inputRect.Right + 120) break;
                    if (r.Y <= inputRect.Y - 120)
                        best = cur;
                }
                return best;
            }
            catch { return null; }
        }

        private static string GetInputTextSafe(AutomationElement inputEl)
        {
            if (inputEl == null) return "";
            try
            {
                object tp;
                if (inputEl.TryGetCurrentPattern(TextPattern.Pattern, out tp))
                {
                    string t = ((TextPattern)tp).DocumentRange.GetText(200);
                    if (t != null)
                    {
                        string trimmed = t.Trim();
                        string name = "";
                        try { name = (inputEl.Current.Name ?? "").Trim(); } catch { }
                        if (!string.IsNullOrEmpty(trimmed) &&
                            !string.Equals(trimmed, name, StringComparison.OrdinalIgnoreCase) &&
                            !InputNameRegex.IsMatch(trimmed))
                            return t;
                    }
                }
            }
            catch { }
            try
            {
                object vp;
                if (inputEl.TryGetCurrentPattern(ValuePattern.Pattern, out vp))
                {
                    string v = ((ValuePattern)vp).Current.Value;
                    if (!string.IsNullOrEmpty(v) && v.Trim().Length > 0) return v;
                }
            }
            catch { }
            return "";
        }

        private static bool IsInputNonEmpty(AutomationElement inputEl)
        {
            return GetInputTextSafe(inputEl).Trim().Length > 0;
        }

        // Electron/Chromium UIA accessibility tree can lag >200ms behind DOM typing on large conversations.
        // Poll briefly and re-fetch the input element before concluding that a typing batch was dropped.
        private static bool WaitForInputNonEmpty(AutomationElement root, ref AutomationElement inputEl, int timeoutMs)
        {
            var sw = Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < timeoutMs)
            {
                if (IsInputNonEmpty(inputEl)) return true;
                Thread.Sleep(50);
            }
            if (IsInputNonEmpty(inputEl)) return true;
            AutomationElement fresh = WaitForChatInput(root, 150);
            if (fresh != null)
            {
                inputEl = fresh;
                if (IsInputNonEmpty(inputEl)) return true;
            }
            return false;
        }

        private static bool TryClickInputSendButton(
            IntPtr hwnd, AutomationElement root, AutomationElement inputEl, Rect inputRect,
            bool bgMode, IntPtr bgHwnd, out string clickedName)
        {
            clickedName = "";
            if (!bgMode && Native.GetForegroundWindow() != hwnd) return false;
            if (bgMode && !Native.CanUseBackgroundDelivery(hwnd)) return false;
            AutomationElement searchRoot = FindInputCardContainer(inputEl, root, inputRect) ?? root;
            AutomationElement best = null;
            Rect bestRect = Rect.Empty;
            string bestName = "";

            var btnCond = new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button);
            var cr = new CacheRequest();
            cr.Add(AutomationElement.NameProperty);
            cr.Add(AutomationElement.BoundingRectangleProperty);
            cr.Add(AutomationElement.IsEnabledProperty);
            cr.TreeScope = TreeScope.Element;
            try
            {
                using (cr.Activate())
                {
                    foreach (AutomationElement b in searchRoot.FindAll(TreeScope.Descendants, btnCond))
                    {
                        if (!b.Cached.IsEnabled) continue;
                        string bn = (b.Cached.Name ?? "").Trim();
                        if (bn.Length == 0 || !InputSendBtnRegex.IsMatch(bn) || InputSendExcludeRegex.IsMatch(bn)) continue;
                        Rect r = b.Cached.BoundingRectangle;
                        if (r.IsEmpty || r.Width <= 0 || r.Height <= 0) continue;
                        if (r.Y < inputRect.Y - 6 || r.Y > inputRect.Bottom + 95) continue;
                        if (r.X < inputRect.X - 20 || r.Right > inputRect.Right + 80) continue;
                        if (best == null || r.Right > bestRect.Right)
                        {
                            best = b;
                            bestRect = r;
                            bestName = bn;
                        }
                    }
                }
            }
            catch { }

            if (best == null) return false;
            clickedName = bestName.Replace("|", "/");
            int cx = (int)(bestRect.X + bestRect.Width / 2.0);
            int cy = (int)(bestRect.Y + bestRect.Height / 2.0);
            if (bgMode)
            {
                try
                {
                    object ip;
                    if (best.TryGetCurrentPattern(InvokePattern.Pattern, out ip))
                        ((InvokePattern)ip).Invoke();
                }
                catch { }
                Thread.Sleep(180);
                if (Native.CanUseBackgroundDelivery(hwnd) && IsInputNonEmpty(inputEl))
                {
                    Native.PostClickAt(hwnd, bgHwnd, cx, cy);
                    Thread.Sleep(150);
                }
                return true;
            }

            if (!Native.SafeClickAt(hwnd, cx, cy))
                return false;
            Thread.Sleep(150);
            if (Native.GetForegroundWindow() == hwnd && IsInputNonEmpty(inputEl))
            {
                try
                {
                    object ip;
                    if (best.TryGetCurrentPattern(InvokePattern.Pattern, out ip))
                        ((InvokePattern)ip).Invoke();
                }
                catch { }
            }
            return true;
        }

        private static AutomationElement FindForceSendButton(
            AutomationElement root, AutomationElement inputEl, Rect inputRect,
            string preferContains, bool requireMatch,
            out Rect btnRect, out string btnLabel)
        {
            btnRect = Rect.Empty;
            btnLabel = "";
            // Scope search to the chat column (includes queued bar above input, excludes sidebars); fall back to root.
            AutomationElement searchRoot = FindChatColumnContainer(inputEl, root, inputRect) ?? root;

            AutomationElement best = null;
            Rect bestRect = Rect.Empty;
            string bestName = "";
            int bestRank = -1;

            var btnCond = new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button);
            var cr = new CacheRequest();
            cr.Add(AutomationElement.NameProperty);
            cr.Add(AutomationElement.BoundingRectangleProperty);
            cr.TreeScope = TreeScope.Element;
            try
            {
                using (cr.Activate())
                {
                    foreach (AutomationElement b in searchRoot.FindAll(TreeScope.Descendants, btnCond))
                    {
                        string bn = (b.Cached.Name ?? "").Trim();
                        if (!ForceBtnRegex.IsMatch(bn)) continue;
                        bool matchesPrefer = !string.IsNullOrEmpty(preferContains) &&
                            bn.IndexOf(preferContains, StringComparison.OrdinalIgnoreCase) >= 0;
                        if (requireMatch && !matchesPrefer) continue;
                        Rect r = b.Cached.BoundingRectangle;
                        if (r.IsEmpty || r.Width <= 0 || r.Height <= 0) continue;
                        // Strictly above the chat input box and inside the chat column
                        if (r.Y < inputRect.Y - 620 || r.Bottom > inputRect.Y + 6) continue;
                        if (r.X < inputRect.X - 40 || r.Right > inputRect.Right + 60) continue;
                        bool isExplicit = ExplicitForceBtnRegex.IsMatch(bn);
                        int rank = (matchesPrefer ? 2 : 0) + (isExplicit ? 1 : 0);
                        if (best == null || rank > bestRank || (rank == bestRank && r.Y > bestRect.Y))
                        {
                            best = b;
                            bestRect = r;
                            bestName = bn;
                            bestRank = rank;
                        }
                    }
                }
            }
            catch { }

            btnRect = bestRect;
            if (best != null)
                btnLabel = bestName.Replace("|", "/") + "@dy=" + (int)(inputRect.Y - bestRect.Y);
            return best;
        }

        private static bool HasQueuedBanner(AutomationElement root, AutomationElement inputEl, Rect inputRect)
        {
            AutomationElement searchRoot = FindChatColumnContainer(inputEl, root, inputRect) ?? root;
            var txtCond = new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Text);
            var cr = new CacheRequest();
            cr.Add(AutomationElement.NameProperty);
            cr.Add(AutomationElement.BoundingRectangleProperty);
            cr.TreeScope = TreeScope.Element;
            try
            {
                using (cr.Activate())
                {
                    foreach (AutomationElement t in searchRoot.FindAll(TreeScope.Descendants, txtCond))
                    {
                        if (!QueuedBannerRegex.IsMatch(t.Cached.Name ?? "")) continue;
                        Rect r = t.Cached.BoundingRectangle;
                        if (r.IsEmpty || r.Width <= 0 || r.Height <= 0) continue;
                        if (r.Y < inputRect.Y - 620 || r.Bottom > inputRect.Y + 6) continue;
                        if (r.X < inputRect.X - 40 || r.Right > inputRect.Right + 60) continue;
                        return true;
                    }
                }
            }
            catch { }
            return false;
        }

        private static bool TryClickForceSendOnce(
            IntPtr hwnd, AutomationElement root, AutomationElement inputEl, Rect inputRect,
            string slashCmd, bool requireMatch, string transcriptPath, long beforeLen,
            bool bgMode, IntPtr bgHwnd, out string clickedLabel)
        {
            clickedLabel = "";
            if (!bgMode && Native.GetForegroundWindow() != hwnd) return false;
            if (bgMode && !Native.CanUseBackgroundDelivery(hwnd)) return false;
            Rect r1;
            string l1;
            AutomationElement b1 = FindForceSendButton(root, inputEl, inputRect, slashCmd, requireMatch, out r1, out l1);
            if (b1 == null) return false;
            clickedLabel = l1;

            if (bgMode)
            {
                try
                {
                    object ip1;
                    if (b1.TryGetCurrentPattern(InvokePattern.Pattern, out ip1))
                        ((InvokePattern)ip1).Invoke();
                }
                catch { }
                Thread.Sleep(240);

                if (!Native.CanUseBackgroundDelivery(hwnd)) return true;
                if (HasTranscriptAcceptedCompact(transcriptPath, beforeLen, slashCmd)) return true;

                Rect r2b;
                string l2b;
                AutomationElement b2b = FindForceSendButton(root, inputEl, inputRect, slashCmd, requireMatch, out r2b, out l2b);
                if (b2b == null) return true;

                Native.PostClickAt(hwnd, bgHwnd, (int)(r2b.X + r2b.Width / 2.0), (int)(r2b.Y + r2b.Height / 2.0));
                Thread.Sleep(200);
                if (HasTranscriptAcceptedCompact(transcriptPath, beforeLen, slashCmd)) return true;

                Rect r3b;
                string l3b;
                AutomationElement b3b = FindForceSendButton(root, inputEl, inputRect, slashCmd, requireMatch, out r3b, out l3b);
                if (b3b != null)
                {
                    try
                    {
                        object ip3;
                        if (b3b.TryGetCurrentPattern(InvokePattern.Pattern, out ip3))
                            ((InvokePattern)ip3).Invoke();
                    }
                    catch { }
                    Thread.Sleep(150);
                }
                return true;
            }

            if (!Native.SafeClickAt(hwnd, (int)(r1.X + r1.Width / 2.0), (int)(r1.Y + r1.Height / 2.0)))
                return false;
            Thread.Sleep(240);

            if (Native.GetForegroundWindow() != hwnd) return true;
            if (HasTranscriptAcceptedCompact(transcriptPath, beforeLen, slashCmd)) return true;

            Rect r2;
            string l2;
            AutomationElement b2 = FindForceSendButton(root, inputEl, inputRect, slashCmd, requireMatch, out r2, out l2);
            if (b2 == null) return true;

            // Button remained and transcript did not accept yet: try InvokePattern once, then one guarded re-click
            try
            {
                object ip;
                if (b2.TryGetCurrentPattern(InvokePattern.Pattern, out ip))
                    ((InvokePattern)ip).Invoke();
            }
            catch { }
            Thread.Sleep(200);

            if (HasTranscriptAcceptedCompact(transcriptPath, beforeLen, slashCmd)) return true;

            Rect r3;
            string l3;
            AutomationElement b3 = FindForceSendButton(root, inputEl, inputRect, slashCmd, requireMatch, out r3, out l3);
            if (b3 != null)
            {
                Native.SafeClickAt(hwnd, (int)(r3.X + r3.Width / 2.0), (int)(r3.Y + r3.Height / 2.0));
                Thread.Sleep(150);
            }
            return true;
        }

        private static string DumpButtonsInRange(AutomationElement searchRoot, Rect inputRect, double minY, double maxY)
        {
            var list = new List<string>();
            var btnCond = new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button);
            var cr = new CacheRequest();
            cr.Add(AutomationElement.NameProperty);
            cr.Add(AutomationElement.BoundingRectangleProperty);
            cr.Add(AutomationElement.IsEnabledProperty);
            cr.TreeScope = TreeScope.Element;
            try
            {
                using (cr.Activate())
                {
                    foreach (AutomationElement b in searchRoot.FindAll(TreeScope.Descendants, btnCond))
                    {
                        Rect r = b.Cached.BoundingRectangle;
                        if (r.IsEmpty || r.Width <= 0 || r.Height <= 0) continue;
                        if (r.Y < minY || r.Y > maxY) continue;
                        if (r.X < inputRect.X - 40 || r.Right > inputRect.Right + 80) continue;
                        string bn = (b.Cached.Name ?? "").Replace("|", "/").Trim();
                        if (bn.Length == 0) bn = "(unnamed)";
                        if (bn.Length > 24) bn = bn.Substring(0, 24);
                        list.Add(bn + (b.Cached.IsEnabled ? "" : "[dis]") + "@dy=" + (int)(inputRect.Y - r.Y));
                        if (list.Count >= 8) break;
                    }
                }
            }
            catch { }
            return string.Join(",", list.ToArray());
        }

        public static bool HasDraftInActiveConversation(string targetCidLower)
        {
            if (string.IsNullOrEmpty(targetCidLower)) return false;
            Process proc = FindAntigravityProcess();
            if (proc == null) return false;
            try
            {
                IntPtr hwnd = proc.MainWindowHandle;
                if (Native.IsIconic(hwnd)) return false;
                AutomationElement root = AutomationElement.FromHandle(hwnd);
                if (!string.Equals(GetActiveConversationId(root), targetCidLower, StringComparison.OrdinalIgnoreCase))
                    return false;
                AutomationElement inputEl = WaitForChatInput(root, 150);
                return inputEl != null && IsInputNonEmpty(inputEl);
            }
            catch { return false; }
        }

        private static long GetFileLengthSafe(string path)
        {
            try
            {
                if (string.IsNullOrEmpty(path) || !System.IO.File.Exists(path)) return -1;
                return new System.IO.FileInfo(path).Length;
            }
            catch { return -1; }
        }

        private static bool ContainsExactCommandToken(string line, string slashCmd)
        {
            if (string.IsNullOrEmpty(slashCmd)) return true;
            int start = 0;
            while (start < line.Length)
            {
                int idx = line.IndexOf(slashCmd, start, StringComparison.OrdinalIgnoreCase);
                if (idx < 0) return false;
                int end = idx + slashCmd.Length;

                bool leftOk = idx == 0 ||
                    line[idx - 1] == ' ' || line[idx - 1] == '\t' || line[idx - 1] == '"' || line[idx - 1] == '>' ||
                    (idx >= 2 && line[idx - 2] == '\\' && (line[idx - 1] == 'n' || line[idx - 1] == 'r'));

                bool rightOk = end == line.Length ||
                    line[end] == ' ' || line[end] == '\t' || line[end] == '"' || line[end] == '<' ||
                    (end + 1 < line.Length && line[end] == '\\' && (line[end + 1] == 'n' || line[end + 1] == 'r'));

                if (leftOk && rightOk) return true;
                start = idx + 1;
            }
            return false;
        }

        private static bool HasTranscriptAcceptedCompact(string path, long beforeLen, string slashCmd)
        {
            if (beforeLen < 0 || string.IsNullOrEmpty(path)) return false;
            try
            {
                using (var fs = new System.IO.FileStream(path, System.IO.FileMode.Open, System.IO.FileAccess.Read, System.IO.FileShare.ReadWrite))
                {
                    if (fs.Length <= beforeLen) return false;
                    long delta = fs.Length - beforeLen;
                    if (delta > 262144) delta = 262144;
                    fs.Seek(fs.Length - delta, System.IO.SeekOrigin.Begin);
                    byte[] buf = new byte[delta];
                    int read = fs.Read(buf, 0, buf.Length);
                    if (read <= 0) return false;
                    string added = System.Text.Encoding.UTF8.GetString(buf, 0, read);
                    string[] lines = added.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
                    foreach (string line in lines)
                    {
                        if (line.IndexOf("\"type\":\"CHECKPOINT\"", StringComparison.OrdinalIgnoreCase) >= 0)
                            return true;
                        if (line.IndexOf("\"type\":\"USER_INPUT\"", StringComparison.OrdinalIgnoreCase) >= 0 &&
                            ContainsExactCommandToken(line, slashCmd))
                            return true;
                    }
                }
            }
            catch { }
            return false;
        }

        private static bool WaitForTranscriptAcceptance(string path, long beforeLen, string slashCmd, int timeoutMs)
        {
            if (beforeLen < 0 || string.IsNullOrEmpty(path)) return false;
            var sw = Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < timeoutMs)
            {
                if (HasTranscriptAcceptedCompact(path, beforeLen, slashCmd)) return true;
                Thread.Sleep(90);
            }
            return HasTranscriptAcceptedCompact(path, beforeLen, slashCmd);
        }

        public static string RunCompactOnSta(string cidLower, string text, bool forceSend, bool restoreView, string transcriptPath)
        {
            OfficialQuotaSnapshot ignored;
            return RunCompactOnSta(cidLower, text, forceSend, restoreView, transcriptPath, false, out ignored);
        }

        public static string RunCompactOnSta(
            string cidLower, string text, bool forceSend, bool restoreView, string transcriptPath,
            bool piggybackQuota, out OfficialQuotaSnapshot quotaSnap)
        {
            string result = "ERR:UNKNOWN";
            OfficialQuotaSnapshot capturedQuota = null;
            Exception caught = null;
            var t = new Thread(() =>
            {
                try { result = RunCompact(cidLower, text, forceSend, restoreView, transcriptPath, piggybackQuota, out capturedQuota); }
                catch (Exception ex) { caught = ex; }
            });
            t.SetApartmentState(ApartmentState.STA);
            t.IsBackground = true;
            t.Start();
            t.Join(25000);
            quotaSnap = capturedQuota;
            return caught != null ? ("ERR:" + caught.Message) : result;
        }

        private static string RunCompact(
            string cidLower, string text, bool forceSend, bool restoreView, string transcriptPath,
            bool piggybackQuota, out OfficialQuotaSnapshot quotaSnap)
        {
            quotaSnap = null;
            Process proc = FindAntigravityProcess();
            if (proc == null) return "ERR:WINDOW_NOT_FOUND";

            var totalSw = Stopwatch.StartNew();
            IntPtr hwnd = proc.MainWindowHandle;

            // If an unlocked screensaver (e.g. Bubbles.scr with ScreenSaverIsSecure=0) is running,
            // wake it cleanly before grabbing foreground, and re-trigger it once compaction finishes.
            bool wokeScreenSaver = false;
            if (Native.IsScreenSaverRunning() && !Native.IsScreenSaverSecure())
            {
                if (Native.DismissUnlockedScreenSaver())
                {
                    wokeScreenSaver = true;
                    Thread.Sleep(120);
                }
            }

            IntPtr prevHwnd = wokeScreenSaver ? IntPtr.Zero : Native.GetForegroundWindow();
            Native.POINT prevPt;
            Native.GetCursorPos(out prevPt);
            bool wasMinimized = Native.IsIconic(hwnd);

            if (wasMinimized)
            {
                Native.ShowWindow(hwnd, 9);
                Thread.Sleep(180);
            }

            // Hard Gate 1: Try foreground focus first. If denied because another app holds focus, abort safely.
            // Only when NO foreground window exists at all (GetForegroundWindow() == IntPtr.Zero, e.g. minimized/idle RDP),
            // switch to zero-focus background delivery targeting Antigravity's Chrome_RenderWidgetHostHWND directly.
            bool bgMode = false;
            if (!Native.EnsureForeground(hwnd, 3))
            {
                if (Native.GetForegroundWindow() == IntPtr.Zero)
                {
                    bgMode = true;
                }
                else
                {
                    if (wasMinimized) Native.ShowWindow(hwnd, 6);
                    string fgDiag = Native.DescribeForegroundState();
                    if (wokeScreenSaver) Native.RestoreScreenSaver(hwnd);
                    return "SKIP:NOT_FOREGROUND|" + fgDiag + (wokeScreenSaver ? "|ss_wake=1" : "") + "|ms=" + totalSw.ElapsedMilliseconds;
                }
            }
            Thread.Sleep(60);

            AutomationElement root = AutomationElement.FromHandle(hwnd);
            var links = GetSidebarLinks(root);
            SidebarEntry targetEntry;
            if (!links.TryGetValue(cidLower, out targetEntry))
            {
                if (wokeScreenSaver) Native.RestoreScreenSaver(hwnd);
                return "SKIP:NOT_IN_SIDEBAR";
            }

            string origCid = GetActiveConversationId(root);
            bool switched = !string.Equals(origCid, cidLower, StringComparison.OrdinalIgnoreCase);

            if (switched)
            {
                if ((!bgMode && Native.GetForegroundWindow() != hwnd) ||
                    (bgMode && !Native.CanUseBackgroundDelivery(hwnd)))
                {
                    string fgDiag = Native.DescribeForegroundState();
                    if (wokeScreenSaver) Native.RestoreScreenSaver(hwnd);
                    return "SKIP:LOST_FOCUS|" + fgDiag + (bgMode ? "|bg=1" : "") + "|ms=" + totalSw.ElapsedMilliseconds;
                }
                if (!SwitchToConversation(hwnd, root, cidLower, targetEntry.Element, 500))
                {
                    if (wokeScreenSaver) Native.RestoreScreenSaver(hwnd);
                    return "SKIP:SWITCH_FAILED";
                }
                Thread.Sleep(160);
            }

            if ((!bgMode && Native.GetForegroundWindow() != hwnd) ||
                (bgMode && !Native.CanUseBackgroundDelivery(hwnd)))
            {
                string fgDiag = Native.DescribeForegroundState();
                if (wokeScreenSaver) Native.RestoreScreenSaver(hwnd);
                return "SKIP:LOST_FOCUS|" + fgDiag + (bgMode ? "|bg=1" : "") + "|ms=" + totalSw.ElapsedMilliseconds;
            }

            AutomationElement inputEl = WaitForChatInput(root, 800);
            if (inputEl == null)
            {
                if (wokeScreenSaver) Native.RestoreScreenSaver(hwnd);
                return "ERR:INPUT_NOT_FOUND";
            }

            if (IsInputNonEmpty(inputEl))
            {
                RestoreWindowState(hwnd, root, prevHwnd, prevPt, wasMinimized, switched, origCid, restoreView, bgMode);
                if (wokeScreenSaver) Native.RestoreScreenSaver(hwnd);
                return "SKIP:DRAFT_PRESENT" + (bgMode ? "|bg=1" : "") + (wokeScreenSaver ? "|ss_wake=1" : "") + "|ms=" + totalSw.ElapsedMilliseconds;
            }

            Rect ir = inputEl.Current.BoundingRectangle;
            Rect emptyInputRect = ir;
            int clickX = (int)(ir.X + Math.Min(ir.Width / 2.0, 120.0));
            int clickY = (int)(ir.Y + ir.Height / 2.0);
            IntPtr bgHwnd = IntPtr.Zero;
            List<IntPtr> bgCandidates = null;
            if (bgMode)
            {
                bgCandidates = Native.FindRenderWidgetHosts(hwnd, clickX, clickY);
                if (bgCandidates.Count > 0) bgHwnd = bgCandidates[0];
            }

            long beforeLen = GetFileLengthSafe(transcriptPath);
            string slashCmd = (text ?? "/compact").Trim();
            string suffixText = "";
            Match sm = SlashSplitRegex.Match(slashCmd);
            if (sm.Success)
            {
                slashCmd = sm.Groups[1].Value;
                suffixText = sm.Groups[2].Value;
            }

            string submitMode = "none";
            bool forceClicked = false;
            string forceLabel = "";

            // Pre-check: if a queued /compact already exists in the queue bar, force-send it instead of stacking duplicates
            if (forceSend && (bgMode ? Native.CanUseBackgroundDelivery(hwnd) : Native.GetForegroundWindow() == hwnd))
            {
                string existingLbl;
                if (TryClickForceSendOnce(hwnd, root, inputEl, ir, slashCmd, true, transcriptPath, beforeLen, bgMode, bgHwnd, out existingLbl))
                {
                    forceClicked = true;
                    forceLabel = existingLbl;
                    submitMode = "existing_queue";
                    Thread.Sleep(200);
                }
            }

            if (!forceClicked)
            {
                if (bgMode)
                {
                    bool sawTyped = false;
                    for (int ci = 0; ci < bgCandidates.Count; ci++)
                    {
                        IntPtr candHwnd = bgCandidates[ci];
                        if (!Native.CanUseBackgroundDelivery(hwnd))
                        {
                            string fgDiag = Native.DescribeForegroundState();
                            RestoreWindowState(hwnd, root, prevHwnd, prevPt, wasMinimized, switched, origCid, restoreView, true);
                            if (wokeScreenSaver) Native.RestoreScreenSaver(hwnd);
                            return "SKIP:LOST_FOCUS|" + fgDiag + "|bg=1|ms=" + totalSw.ElapsedMilliseconds;
                        }
                        if (ci > 0 && IsInputNonEmpty(inputEl))
                        {
                            bgHwnd = bgCandidates[ci - 1];
                            sawTyped = true;
                            break;
                        }
                        try { inputEl.SetFocus(); } catch { }
                        Thread.Sleep(50);
                        if (!Native.PostClickAt(hwnd, candHwnd, clickX, clickY)) continue;
                        Thread.Sleep(70);
                        if (ci > 0)
                        {
                            Native.PostKey(hwnd, candHwnd, 0x23, 0x4F); // VK_END
                            for (int bi = 0; bi < slashCmd.Length + 4; bi++)
                                Native.PostKey(hwnd, candHwnd, 0x08, 0x0E); // VK_BACK
                            Thread.Sleep(40);
                        }
                        if (!Native.PostTypeUnicode(hwnd, candHwnd, slashCmd, 8)) continue;
                        Thread.Sleep(160);
                        if (WaitForInputNonEmpty(root, ref inputEl, 450))
                        {
                            bgHwnd = candHwnd;
                            sawTyped = true;
                            break;
                        }
                    }

                    if (!sawTyped)
                    {
                        string fgDiag = Native.DescribeForegroundState();
                        RestoreWindowState(hwnd, root, prevHwnd, prevPt, wasMinimized, switched, origCid, restoreView, true);
                        if (wokeScreenSaver) Native.RestoreScreenSaver(hwnd);
                        return "SKIP:NOT_FOREGROUND|" + fgDiag + "|bg=fail|ms=" + totalSw.ElapsedMilliseconds;
                    }

                    string bgCurText = GetInputTextSafe(inputEl).Trim();
                    if (slashCmd.Length > 0 && bgCurText.IndexOf(slashCmd + slashCmd, StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        Native.PostKey(hwnd, bgHwnd, 0x23, 0x4F); // VK_END
                        for (int bi = 0; bi < bgCurText.Length + 4; bi++)
                            Native.PostKey(hwnd, bgHwnd, 0x08, 0x0E); // VK_BACK
                        Thread.Sleep(50);
                        if (!Native.PostTypeUnicode(hwnd, bgHwnd, slashCmd, 8) || !SleepOk(180))
                        {
                            string fgDiag = Native.DescribeForegroundState();
                            RestoreWindowState(hwnd, root, prevHwnd, prevPt, wasMinimized, switched, origCid, restoreView, true);
                            if (wokeScreenSaver) Native.RestoreScreenSaver(hwnd);
                            return "SKIP:LOST_FOCUS|" + fgDiag + "|bg=1|ms=" + totalSw.ElapsedMilliseconds;
                        }
                    }

                    bool bgOk = Native.PostKey(hwnd, bgHwnd, 0x0D, 0x1C) && SleepOk(160);
                    if (bgOk && suffixText.Length > 0)
                        bgOk = Native.PostTypeUnicode(hwnd, bgHwnd, suffixText, 4) && SleepOk(140);

                    if (!bgOk)
                    {
                        string fgDiag = Native.DescribeForegroundState();
                        RestoreWindowState(hwnd, root, prevHwnd, prevPt, wasMinimized, switched, origCid, restoreView, true);
                        if (wokeScreenSaver) Native.RestoreScreenSaver(hwnd);
                        return "SKIP:LOST_FOCUS|" + fgDiag + "|bg=1|ms=" + totalSw.ElapsedMilliseconds;
                    }
                }
                else
                {
                    // Hard Gate 2: Target input point (left-of-center to avoid right-side icons on compact screens) must be unoccluded and owned by Antigravity
                    try { inputEl.SetFocus(); } catch { }
                    if (!Native.SafeClickAt(hwnd, clickX, clickY))
                    {
                        string fgDiag = Native.DescribeForegroundState();
                        if (wokeScreenSaver) Native.RestoreScreenSaver(hwnd);
                        return "SKIP:NOT_FOREGROUND|" + fgDiag + "|ms=" + totalSw.ElapsedMilliseconds;
                    }
                    Thread.Sleep(50);

                    string oldClip = null;
                    try { if (Clipboard.ContainsText()) oldClip = Clipboard.GetText(); } catch { }

                    // Hard Gate 3: Every single keystroke checks foreground == Antigravity
                    bool inputOk =
                        Native.SafeSendKeys(hwnd, "^a") && SleepOk(25) &&
                        Native.SafeSendKeys(hwnd, "{BACKSPACE}") && SleepOk(30) &&
                        Native.SafeTypeUnicode(hwnd, slashCmd) && SleepOk(160);

                    // Guarded one-time retry if the first slash typing batch was genuinely dropped while still foreground.
                    // Poll UIA first (Electron can lag >200ms on large conversations) and always clear (^a + Backspace) before retyping
                    // so we can never concatenate "/compact/compact".
                    if (inputOk && Native.GetForegroundWindow() == hwnd && !WaitForInputNonEmpty(root, ref inputEl, 450))
                    {
                        try { inputEl.SetFocus(); } catch { }
                        if (Native.SafeClickAt(hwnd, clickX, clickY))
                        {
                            Thread.Sleep(50);
                            inputOk =
                                Native.SafeSendKeys(hwnd, "^a") && SleepOk(25) &&
                                Native.SafeSendKeys(hwnd, "{BACKSPACE}") && SleepOk(30) &&
                                Native.SafeTypeUnicode(hwnd, slashCmd) && SleepOk(200);
                        }
                        else
                        {
                            inputOk = false;
                        }
                    }

                    // Defense-in-depth: if duplicate command text somehow landed in the input box, clear and retype once cleanly
                    if (inputOk && Native.GetForegroundWindow() == hwnd && slashCmd.Length > 0)
                    {
                        string fgCurText = GetInputTextSafe(inputEl).Trim();
                        if (fgCurText.IndexOf(slashCmd + slashCmd, StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            inputOk =
                                Native.SafeSendKeys(hwnd, "^a") && SleepOk(25) &&
                                Native.SafeSendKeys(hwnd, "{BACKSPACE}") && SleepOk(30) &&
                                Native.SafeTypeUnicode(hwnd, slashCmd) && SleepOk(200);
                        }
                    }

                    if (inputOk)
                        inputOk = Native.SafeSendKeys(hwnd, "{ENTER}") && SleepOk(150);

                    if (inputOk && suffixText.Length > 0)
                    {
                        try { Clipboard.SetText(suffixText); } catch { }
                        Thread.Sleep(40);
                        inputOk = Native.SafeSendKeys(hwnd, "^v") && SleepOk(120);
                    }

                    if (!inputOk)
                    {
                        try { if (oldClip != null) Clipboard.SetText(oldClip); } catch { }
                        string fgDiag = Native.DescribeForegroundState();
                        if (wokeScreenSaver) Native.RestoreScreenSaver(hwnd);
                        return "SKIP:LOST_FOCUS|" + fgDiag + "|ms=" + totalSw.ElapsedMilliseconds;
                    }

                    try { if (oldClip != null) Clipboard.SetText(oldClip); } catch { }
                }

                // Submit: prefer the chat input's own Send/Queue button; fall back to guarded Enter
                try
                {
                    Rect freshIr = inputEl.Current.BoundingRectangle;
                    if (!freshIr.IsEmpty && freshIr.Width > 50) ir = freshIr;
                }
                catch { }

                string sendBtnName;
                if (TryClickInputSendButton(hwnd, root, inputEl, ir, bgMode, bgHwnd, out sendBtnName))
                {
                    submitMode = "btn(" + sendBtnName + ")";
                    Thread.Sleep(160);
                }
                else if (suffixText.Length > 0 || slashCmd.StartsWith("/"))
                {
                    bool sentEnter = bgMode
                        ? Native.PostKey(hwnd, bgHwnd, 0x0D, 0x1C)
                        : Native.SafeSendKeys(hwnd, "{ENTER}");
                    if (!sentEnter)
                    {
                        string fgDiag = Native.DescribeForegroundState();
                        if (wokeScreenSaver) Native.RestoreScreenSaver(hwnd);
                        return "SKIP:LOST_FOCUS|" + fgDiag + (bgMode ? "|bg=1" : "") + "|ms=" + totalSw.ElapsedMilliseconds;
                    }
                    submitMode = bgMode ? "bg_enter" : "enter";
                    Thread.Sleep(160);
                }

                // One single clean retry if input still has text (no newline spam)
                if ((bgMode ? Native.CanUseBackgroundDelivery(hwnd) : Native.GetForegroundWindow() == hwnd) && IsInputNonEmpty(inputEl))
                {
                    string retryBtn;
                    if (TryClickInputSendButton(hwnd, root, inputEl, ir, bgMode, bgHwnd, out retryBtn))
                    {
                        submitMode += "+btn(" + retryBtn + ")";
                        Thread.Sleep(180);
                    }
                    else
                    {
                        string rem = GetInputTextSafe(inputEl);
                        bool retryEnter = rem.IndexOf('\n') < 0 && rem.IndexOf('\r') < 0 && (bgMode
                            ? Native.PostKey(hwnd, bgHwnd, 0x0D, 0x1C)
                            : Native.SafeSendKeys(hwnd, "{ENTER}"));
                        if (retryEnter)
                        {
                            submitMode += bgMode ? "+bg_enter" : "+enter";
                            Thread.Sleep(180);
                        }
                    }
                }

            // Handle queued force-send if the message entered the queue bar
            if (forceSend && (bgMode ? Native.CanUseBackgroundDelivery(hwnd) : Native.GetForegroundWindow() == hwnd))
            {
                var pollSw = Stopwatch.StartNew();
                while (pollSw.ElapsedMilliseconds < 1800)
                {
                    if (!bgMode && Native.GetForegroundWindow() != hwnd) break;
                    if (bgMode && !Native.CanUseBackgroundDelivery(hwnd)) break;
                    // Refresh input bounding box after submit (it shrinks back down once cleared)
                    try
                    {
                        Rect postIr = inputEl.Current.BoundingRectangle;
                        if (!postIr.IsEmpty && postIr.Width > 50) ir = postIr;
                    }
                    catch { }
                    // Fast path: only exit early if transcript specifically accepted our /compact USER_INPUT
                    if (HasTranscriptAcceptedCompact(transcriptPath, beforeLen, slashCmd)) break;
                    string lbl;
                    if (TryClickForceSendOnce(hwnd, root, inputEl, ir, slashCmd, false, transcriptPath, beforeLen, bgMode, bgHwnd, out lbl))
                    {
                        forceClicked = true;
                        forceLabel = lbl;
                        Thread.Sleep(200);
                        break;
                    }
                    Thread.Sleep(70);
                }
            }
            }

            // Real verification: check transcript acceptance of /compact USER_INPUT + UI state
            bool transcriptAccepted = WaitForTranscriptAcceptance(transcriptPath, beforeLen, slashCmd, bgMode ? 2400 : 1200);
            string remainInputText = GetInputTextSafe(inputEl);
            bool inputStillHasText = remainInputText.Trim().Length > 0;
            Rect dummyRect;
            string dummyLbl;
            bool queueStillThere = forceSend && (
                FindForceSendButton(root, inputEl, ir, slashCmd, false, out dummyRect, out dummyLbl) != null ||
                HasQueuedBanner(root, inputEl, ir));

            string resultTag;
            if (transcriptAccepted && !inputStillHasText)
            {
                resultTag = forceClicked
                    ? ("OK:FORCE_SENT" + (!string.IsNullOrEmpty(forceLabel) ? "(" + forceLabel + ")" : ""))
                    : "OK:SENT";
                if (bgMode) resultTag += "|bg=1";
            }
            else if (inputStillHasText || queueStillThere)
            {
                resultTag = forceClicked ? "WARN:UNVERIFIED_FORCE" : (queueStillThere ? "WARN:UNVERIFIED_QUEUE" : "WARN:UNVERIFIED");
                if (!string.IsNullOrEmpty(forceLabel))
                    resultTag += "(" + forceLabel + ")";
                if (bgMode) resultTag += "|bg=1";
                if (inputStillHasText)
                {
                    string safeIn = remainInputText.Replace("\r", "\\r").Replace("\n", "\\n").Replace("|", "/").Trim();
                    if (safeIn.Length > 40) safeIn = safeIn.Substring(0, 40) + "...";
                    AutomationElement card = FindInputCardContainer(inputEl, root, ir) ?? root;
                    resultTag += "|sub=" + submitMode + "|in=" + safeIn + "|fbtns=" + DumpButtonsInRange(card, ir, ir.Y - 6, ir.Bottom + 95);
                }
                if (queueStillThere)
                {
                    AutomationElement col = FindChatColumnContainer(inputEl, root, ir) ?? root;
                    resultTag += "|qbtns=" + DumpButtonsInRange(col, ir, ir.Y - 620, ir.Y + 6);
                }
            }
            else if (beforeLen >= 0)
            {
                AutomationElement col = FindChatColumnContainer(inputEl, root, ir) ?? root;
                resultTag = "WARN:NO_TRANSCRIPT_GROWTH" + (bgMode ? "|bg=1" : "") + "|sub=" + submitMode + "|qbtns=" + DumpButtonsInRange(col, ir, ir.Y - 620, ir.Y + 6);
                if (!string.IsNullOrEmpty(forceLabel))
                    resultTag += "|force=" + forceLabel;
            }
            else
            {
                resultTag = (forceClicked ? "OK:FORCE_SENT" : "OK:SENT") + (bgMode ? "|bg=1" : "");
            }

            bool shouldReadQuota = piggybackQuota && resultTag.StartsWith("OK:", StringComparison.Ordinal);
            OfficialQuotaSnapshot localQuota = null;
            Action piggybackAction = shouldReadQuota ? (Action)(() =>
            {
                try { localQuota = ReadOfficialQuotaFromRoot(root); }
                catch { }
            }) : null;

            if (restoreView)
            {
                string restoreTag = RestoreWindowState(hwnd, root, prevHwnd, prevPt, wasMinimized, switched, origCid, true, bgMode, piggybackAction);
                if (!string.IsNullOrEmpty(restoreTag))
                    resultTag += "|" + restoreTag;
            }
            else if (piggybackAction != null)
            {
                piggybackAction();
            }

            if (localQuota != null && localQuota.HasAnyData)
            {
                quotaSnap = localQuota;
                resultTag += "|quota=ok";
            }

            if (wokeScreenSaver)
            {
                Native.RestoreScreenSaver(hwnd);
                resultTag += "|ss_wake=1";
            }

            resultTag += "|ms=" + totalSw.ElapsedMilliseconds;
            return resultTag;
        }

        public static string RunBridgeMessageOnSta(string cidLower, string messageText, string matchToken, bool forceSend, bool restoreView, string transcriptPath)
        {
            string result = "ERR:UNKNOWN";
            Exception caught = null;
            var t = new Thread(() =>
            {
                try { result = RunBridgeMessage(cidLower, messageText, matchToken, forceSend, restoreView, transcriptPath); }
                catch (Exception ex) { caught = ex; }
            });
            t.SetApartmentState(ApartmentState.STA);
            t.IsBackground = true;
            t.Start();
            t.Join(25000);
            return caught != null ? ("ERR:" + caught.Message) : result;
        }

        private static string RunBridgeMessage(string cidLower, string messageText, string matchToken, bool forceSend, bool restoreView, string transcriptPath)
        {
            Process proc = FindAntigravityProcess();
            if (proc == null) return "ERR:WINDOW_NOT_FOUND";

            var totalSw = Stopwatch.StartNew();
            IntPtr hwnd = proc.MainWindowHandle;

            bool wokeScreenSaver = false;
            if (Native.IsScreenSaverRunning() && !Native.IsScreenSaverSecure())
            {
                if (Native.DismissUnlockedScreenSaver())
                {
                    wokeScreenSaver = true;
                    Thread.Sleep(120);
                }
            }

            IntPtr prevHwnd = wokeScreenSaver ? IntPtr.Zero : Native.GetForegroundWindow();
            Native.POINT prevPt;
            Native.GetCursorPos(out prevPt);
            bool wasMinimized = Native.IsIconic(hwnd);

            if (wasMinimized)
            {
                Native.ShowWindow(hwnd, 9);
                Thread.Sleep(180);
            }

            bool bgMode = false;
            if (!Native.EnsureForeground(hwnd, 3))
            {
                if (Native.GetForegroundWindow() == IntPtr.Zero)
                {
                    bgMode = true;
                }
                else
                {
                    if (wasMinimized) Native.ShowWindow(hwnd, 6);
                    string fgDiag = Native.DescribeForegroundState();
                    if (wokeScreenSaver) Native.RestoreScreenSaver(hwnd);
                    return "SKIP:NOT_FOREGROUND|" + fgDiag + (wokeScreenSaver ? "|ss_wake=1" : "") + "|ms=" + totalSw.ElapsedMilliseconds;
                }
            }
            Thread.Sleep(60);

            AutomationElement root = AutomationElement.FromHandle(hwnd);
            var links = GetSidebarLinks(root);
            SidebarEntry targetEntry;
            if (!links.TryGetValue(cidLower, out targetEntry))
            {
                if (wokeScreenSaver) Native.RestoreScreenSaver(hwnd);
                return "SKIP:NOT_IN_SIDEBAR";
            }

            string origCid = GetActiveConversationId(root);
            bool switched = !string.Equals(origCid, cidLower, StringComparison.OrdinalIgnoreCase);

            if (switched)
            {
                if ((!bgMode && Native.GetForegroundWindow() != hwnd) ||
                    (bgMode && !Native.CanUseBackgroundDelivery(hwnd)))
                {
                    string fgDiag = Native.DescribeForegroundState();
                    if (wokeScreenSaver) Native.RestoreScreenSaver(hwnd);
                    return "SKIP:LOST_FOCUS|" + fgDiag + (bgMode ? "|bg=1" : "") + "|ms=" + totalSw.ElapsedMilliseconds;
                }
                if (!SwitchToConversation(hwnd, root, cidLower, targetEntry.Element, 600))
                {
                    if (wokeScreenSaver) Native.RestoreScreenSaver(hwnd);
                    return "SKIP:SWITCH_FAILED";
                }
                Thread.Sleep(160);
            }

            if ((!bgMode && Native.GetForegroundWindow() != hwnd) ||
                (bgMode && !Native.CanUseBackgroundDelivery(hwnd)))
            {
                string fgDiag = Native.DescribeForegroundState();
                if (wokeScreenSaver) Native.RestoreScreenSaver(hwnd);
                return "SKIP:LOST_FOCUS|" + fgDiag + (bgMode ? "|bg=1" : "") + "|ms=" + totalSw.ElapsedMilliseconds;
            }

            AutomationElement inputEl = WaitForChatInput(root, 900);
            if (inputEl == null)
            {
                if (wokeScreenSaver) Native.RestoreScreenSaver(hwnd);
                return "ERR:INPUT_NOT_FOUND";
            }

            if (IsInputNonEmpty(inputEl))
            {
                RestoreWindowState(hwnd, root, prevHwnd, prevPt, wasMinimized, switched, origCid, restoreView, bgMode);
                if (wokeScreenSaver) Native.RestoreScreenSaver(hwnd);
                return "SKIP:DRAFT_PRESENT" + (bgMode ? "|bg=1" : "") + "|ms=" + totalSw.ElapsedMilliseconds;
            }

            Rect ir = inputEl.Current.BoundingRectangle;
            Rect emptyInputRect = ir;
            int clickX = (int)(ir.X + Math.Min(ir.Width / 2.0, 120.0));
            int clickY = (int)(ir.Y + ir.Height / 2.0);
            IntPtr bgHwnd = IntPtr.Zero;
            List<IntPtr> bgCandidates = null;
            if (bgMode)
            {
                bgCandidates = Native.FindRenderWidgetHosts(hwnd, clickX, clickY);
                if (bgCandidates.Count > 0) bgHwnd = bgCandidates[0];
            }

            long beforeLen = GetFileLengthSafe(transcriptPath);
            string payload = (messageText ?? "").Replace("\r\n", "\n").Replace("\r", "\n");
            string submitMode = "none";
            bool forceClicked = false;
            string forceLabel = "";

            if (bgMode)
            {
                // In zero-foreground RDP mode, replace newlines with " | " so WM_CHAR does not prematurely trigger Enter
                string flat = payload.Replace("\n", " | ");
                bool sawTyped = false;
                for (int ci = 0; ci < bgCandidates.Count; ci++)
                {
                    IntPtr candHwnd = bgCandidates[ci];
                    if (!Native.CanUseBackgroundDelivery(hwnd))
                    {
                        RestoreWindowState(hwnd, root, prevHwnd, prevPt, wasMinimized, switched, origCid, restoreView, true);
                        if (wokeScreenSaver) Native.RestoreScreenSaver(hwnd);
                        return "SKIP:LOST_FOCUS|bg=1|ms=" + totalSw.ElapsedMilliseconds;
                    }
                    try { inputEl.SetFocus(); } catch { }
                    Thread.Sleep(50);
                    if (!Native.PostClickAt(hwnd, candHwnd, clickX, clickY)) continue;
                    Thread.Sleep(70);
                    if (!Native.PostTypeUnicode(hwnd, candHwnd, flat, 2)) continue;
                    Thread.Sleep(180);
                    if (WaitForInputNonEmpty(root, ref inputEl, 500))
                    {
                        bgHwnd = candHwnd;
                        sawTyped = true;
                        break;
                    }
                }
                if (!sawTyped)
                {
                    RestoreWindowState(hwnd, root, prevHwnd, prevPt, wasMinimized, switched, origCid, restoreView, true);
                    if (wokeScreenSaver) Native.RestoreScreenSaver(hwnd);
                    return "SKIP:NOT_FOREGROUND|bg=fail|ms=" + totalSw.ElapsedMilliseconds;
                }
            }
            else
            {
                try { inputEl.SetFocus(); } catch { }
                if (!Native.SafeClickAt(hwnd, clickX, clickY))
                {
                    string fgDiag = Native.DescribeForegroundState();
                    if (wokeScreenSaver) Native.RestoreScreenSaver(hwnd);
                    return "SKIP:NOT_FOREGROUND|" + fgDiag + "|ms=" + totalSw.ElapsedMilliseconds;
                }
                Thread.Sleep(50);

                string oldClip = null;
                try { if (Clipboard.ContainsText()) oldClip = Clipboard.GetText(); } catch { }

                bool pasteOk = false;
                try
                {
                    Clipboard.SetText(payload.Replace("\n", "\r\n"));
                    Thread.Sleep(45);
                    pasteOk =
                        Native.SafeSendKeys(hwnd, "^a") && SleepOk(25) &&
                        Native.SafeSendKeys(hwnd, "{BACKSPACE}") && SleepOk(25) &&
                        Native.SafeSendKeys(hwnd, "^v") && SleepOk(140);

                    if (pasteOk && Native.GetForegroundWindow() == hwnd && !WaitForInputNonEmpty(root, ref inputEl, 450))
                    {
                        try { inputEl.SetFocus(); } catch { }
                        if (Native.SafeClickAt(hwnd, clickX, clickY))
                        {
                            Thread.Sleep(50);
                            pasteOk =
                                Native.SafeSendKeys(hwnd, "^a") && SleepOk(25) &&
                                Native.SafeSendKeys(hwnd, "{BACKSPACE}") && SleepOk(25) &&
                                Native.SafeSendKeys(hwnd, "^v") && SleepOk(180);
                        }
                        else
                        {
                            pasteOk = false;
                        }
                    }
                }
                finally
                {
                    try { if (oldClip != null) Clipboard.SetText(oldClip); } catch { }
                }

                if (!pasteOk)
                {
                    string fgDiag = Native.DescribeForegroundState();
                    if (wokeScreenSaver) Native.RestoreScreenSaver(hwnd);
                    return "SKIP:LOST_FOCUS|" + fgDiag + "|ms=" + totalSw.ElapsedMilliseconds;
                }
            }

            try
            {
                Rect freshIr = inputEl.Current.BoundingRectangle;
                if (!freshIr.IsEmpty && freshIr.Width > 50) ir = freshIr;
            }
            catch { }

            string sendBtnName;
            if (TryClickInputSendButton(hwnd, root, inputEl, ir, bgMode, bgHwnd, out sendBtnName))
            {
                submitMode = "btn(" + sendBtnName + ")";
                Thread.Sleep(160);
            }
            else
            {
                bool sentEnter = bgMode
                    ? Native.PostKey(hwnd, bgHwnd, 0x0D, 0x1C)
                    : Native.SafeSendKeys(hwnd, "{ENTER}");
                if (!sentEnter)
                {
                    string fgDiag = Native.DescribeForegroundState();
                    if (wokeScreenSaver) Native.RestoreScreenSaver(hwnd);
                    return "SKIP:LOST_FOCUS|" + fgDiag + (bgMode ? "|bg=1" : "") + "|ms=" + totalSw.ElapsedMilliseconds;
                }
                submitMode = bgMode ? "bg_enter" : "enter";
                Thread.Sleep(160);
            }

            if ((bgMode ? Native.CanUseBackgroundDelivery(hwnd) : Native.GetForegroundWindow() == hwnd) && IsInputNonEmpty(inputEl))
            {
                string retryBtn;
                if (TryClickInputSendButton(hwnd, root, inputEl, ir, bgMode, bgHwnd, out retryBtn))
                {
                    submitMode += "+btn(" + retryBtn + ")";
                    Thread.Sleep(180);
                }
            }

            // Real-time force-send if the message entered the queue bar while target conversation is busy.
            // CRITICAL: Refresh `ir` AFTER submit because multi-line paste expanded the input box upward,
            // and clearing it shrinks it back down so the queue bar sits below the stale expanded `ir.Y`.
            if (forceSend && (bgMode ? Native.CanUseBackgroundDelivery(hwnd) : Native.GetForegroundWindow() == hwnd))
            {
                var pollSw = Stopwatch.StartNew();
                while (pollSw.ElapsedMilliseconds < 2400)
                {
                    if (!bgMode && Native.GetForegroundWindow() != hwnd) break;
                    if (bgMode && !Native.CanUseBackgroundDelivery(hwnd)) break;
                    try
                    {
                        Rect postIr = inputEl.Current.BoundingRectangle;
                        if (!postIr.IsEmpty && postIr.Width > 50)
                            ir = postIr;
                        else if (!emptyInputRect.IsEmpty)
                            ir = emptyInputRect;
                    }
                    catch
                    {
                        if (!emptyInputRect.IsEmpty) ir = emptyInputRect;
                    }
                    // If input is already cleared, never let ir.Y stay artificially high above the shrunk empty box
                    if (!emptyInputRect.IsEmpty && ir.Y < emptyInputRect.Y - 12 && !IsInputNonEmpty(inputEl))
                        ir = emptyInputRect;

                    if (HasTranscriptAcceptedCompact(transcriptPath, beforeLen, matchToken)) break;
                    string lbl;
                    if (TryClickForceSendOnce(hwnd, root, inputEl, ir, matchToken, false, transcriptPath, beforeLen, bgMode, bgHwnd, out lbl))
                    {
                        forceClicked = true;
                        forceLabel = lbl;
                        Thread.Sleep(200);
                        break;
                    }
                    Thread.Sleep(70);
                }
            }

            try
            {
                Rect finalIr = inputEl.Current.BoundingRectangle;
                if (!finalIr.IsEmpty && finalIr.Width > 50) ir = finalIr;
            }
            catch { }
            if (!emptyInputRect.IsEmpty && ir.Y < emptyInputRect.Y - 12 && !IsInputNonEmpty(inputEl))
                ir = emptyInputRect;

            bool transcriptAccepted = WaitForTranscriptAcceptance(transcriptPath, beforeLen, matchToken, bgMode ? 2400 : 1200);
            string remainInputText = GetInputTextSafe(inputEl);
            bool inputStillHasText = remainInputText.Trim().Length > 0;
            Rect dummyRect;
            string dummyLbl;
            bool queueStillThere = forceSend && (
                FindForceSendButton(root, inputEl, ir, matchToken, false, out dummyRect, out dummyLbl) != null ||
                HasQueuedBanner(root, inputEl, ir));

            string resultTag;
            if (transcriptAccepted && !inputStillHasText)
            {
                resultTag = forceClicked
                    ? ("OK:FORCE_SENT" + (!string.IsNullOrEmpty(forceLabel) ? "(" + forceLabel + ")" : ""))
                    : "OK:SENT";
                if (bgMode) resultTag += "|bg=1";
            }
            else if (inputStillHasText || queueStillThere)
            {
                AutomationElement col = FindChatColumnContainer(inputEl, root, ir) ?? root;
                resultTag = forceClicked
                    ? "WARN:UNVERIFIED_FORCE"
                    : (queueStillThere ? "WARN:UNVERIFIED_QUEUE" : "WARN:UNVERIFIED");
                if (!string.IsNullOrEmpty(forceLabel))
                    resultTag += "(" + forceLabel + ")";
                resultTag += "|sub=" + submitMode + "|qbtns=" + DumpButtonsInRange(col, ir, ir.Y - 620, ir.Y + 6);
            }
            else if (!inputStillHasText && beforeLen < 0)
            {
                resultTag = (forceClicked ? "OK:FORCE_SENT" : "OK:SENT") + (bgMode ? "|bg=1" : "");
            }
            else
            {
                resultTag = (forceClicked ? "OK:FORCE_SENT_UNCONFIRMED" : "OK:SENT_UNCONFIRMED") + "|sub=" + submitMode;
            }

            if (restoreView)
            {
                string restoreTag = RestoreWindowState(hwnd, root, prevHwnd, prevPt, wasMinimized, switched, origCid, true, bgMode);
                if (!string.IsNullOrEmpty(restoreTag))
                    resultTag += "|" + restoreTag;
            }

            if (wokeScreenSaver)
            {
                Native.RestoreScreenSaver(hwnd);
                resultTag += "|ss_wake=1";
            }

            resultTag += "|ms=" + totalSw.ElapsedMilliseconds;
            return resultTag;
        }

        private static bool SleepOk(int ms)
        {
            Thread.Sleep(ms);
            return true;
        }

        private static string RestoreWindowState(
            IntPtr hwnd, AutomationElement root, IntPtr prevHwnd, Native.POINT prevPt,
            bool wasMinimized, bool switched, string origCid, bool restoreView, bool bgMode,
            Action beforeLeaveWindow = null)
        {
            if (!restoreView) return "";
            string tag = "";
            if (switched)
            {
                bool restored = false;
                if (!string.IsNullOrEmpty(origCid) && (bgMode ? Native.CanUseBackgroundDelivery(hwnd) : Native.EnsureForeground(hwnd, 2)))
                {
                    Thread.Sleep(50);
                    restored = SwitchToConversation(hwnd, root, origCid, null, 750);
                }
                if (!restored && !bgMode && Native.GetForegroundWindow() == hwnd)
                {
                    Native.SafeSendKeys(hwnd, "%{LEFT}");
                    Thread.Sleep(180);
                    if (!string.IsNullOrEmpty(origCid) &&
                        string.Equals(GetActiveConversationId(root), origCid, StringComparison.OrdinalIgnoreCase))
                        restored = true;
                }
                if (restored)
                {
                    tag = "restored=yes";
                }
                else
                {
                    string cur = GetActiveConversationId(root) ?? "none";
                    string oShort = string.IsNullOrEmpty(origCid) ? "none" : origCid.Substring(0, Math.Min(8, origCid.Length));
                    string cShort = cur.Substring(0, Math.Min(8, cur.Length));
                    tag = "restored=no(orig=" + oShort + ",cur=" + cShort + ")";
                }
            }
            if (beforeLeaveWindow != null)
            {
                try { beforeLeaveWindow(); } catch { }
            }
            if (wasMinimized) Native.ShowWindow(hwnd, 6);
            if (!bgMode)
            {
                Native.SetCursorPos(prevPt.X, prevPt.Y);
                if (prevHwnd != IntPtr.Zero && prevHwnd != hwnd)
                    Native.ForceForeground(prevHwnd);
            }
            return tag;
        }

        private static readonly Regex SettingsBtnRegex = new Regex(@"^(设置|設定|Settings)$", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        private static readonly Regex UsageTabBtnRegex = new Regex(@"^(用量|Usage)$", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        private static readonly Regex CloseDlgBtnRegex = new Regex(@"^(关闭|關閉|Close)$", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        private static readonly Regex PlanNameRegex = new Regex(@"(?:您的方案|您的方案|Your plan)\s*[:：]\s*(.+)$", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        private static readonly Regex PoolGeminiRegex = new Regex(@"^Gemini\b", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        private static readonly Regex PoolClaudeRegex = new Regex(@"^(?:Claude|GPT)\b", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        private static readonly Regex LimitWeeklyRegex = new Regex(@"(?:每周|每週|Weekly)", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        private static readonly Regex Limit5hRegex = new Regex(@"(?:5\s*小时|5\s*小時|5\s*h\b|5-hour)", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        private static readonly Regex ResetSentenceRegex = new Regex(@"(?:刷新|重置|Reset|in\s+\d)", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        private static readonly Regex ResetSpanSliceRegex = new Regex(@"(?:将在|將在|\bin\s+)(.+)$", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        private static readonly Regex QuotaPctRegex = new Regex(@"^(?:剩余|剩餘|Remaining)?\s*(\d+(?:\.\d+)?)\s*%", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        private static readonly Regex ResetDaysRegex = new Regex(@"(\d+)\s*(?:天|d\b|day)", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        private static readonly Regex ResetHoursRegex = new Regex(@"(\d+)\s*(?:小时|小時|h\b|hour|hr)", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        private static readonly Regex ResetMinsRegex = new Regex(@"(\d+)\s*(?:分钟|分鐘|m\b|min)", RegexOptions.Compiled | RegexOptions.IgnoreCase);

        public static OfficialQuotaSnapshot ReadOfficialQuotaOnSta()
        {
            OfficialQuotaSnapshot snap = new OfficialQuotaSnapshot { ErrorMessage = "ERR:UNKNOWN" };
            var t = new Thread(() =>
            {
                try { snap = ReadOfficialQuota(); }
                catch (Exception ex) { snap = new OfficialQuotaSnapshot { ErrorMessage = ex.Message }; }
            });
            t.SetApartmentState(ApartmentState.STA);
            t.IsBackground = true;
            t.Start();
            t.Join(12000);
            return snap;
        }

        private static bool TryInvokeButton(AutomationElement btn)
        {
            if (btn == null) return false;
            try
            {
                object ip;
                if (btn.TryGetCurrentPattern(InvokePattern.Pattern, out ip))
                {
                    ((InvokePattern)ip).Invoke();
                    return true;
                }
            }
            catch { }
            return false;
        }

        private static AutomationElement FindSettingsDialog(AutomationElement root)
        {
            var winCond = new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Window);
            try
            {
                foreach (AutomationElement w in root.FindAll(TreeScope.Descendants, winCond))
                {
                    string n = (w.Current.Name ?? "").Trim();
                    if (SettingsBtnRegex.IsMatch(n)) return w;
                }
            }
            catch { }
            return null;
        }

        // Reads Antigravity's Settings -> Usage panel purely via UIA InvokePattern (zero focus theft, zero clicks/keys).
        private static OfficialQuotaSnapshot ReadOfficialQuota()
        {
            var snap = new OfficialQuotaSnapshot { FetchedAtUtc = DateTime.UtcNow };
            Process proc = FindAntigravityProcess();
            if (proc == null)
            {
                snap.ErrorMessage = "Antigravity not found";
                return snap;
            }
            IntPtr hwnd = proc.MainWindowHandle;
            if (Native.IsIconic(hwnd))
            {
                snap.ErrorMessage = "Antigravity is minimized";
                return snap;
            }

            return ReadOfficialQuotaFromRoot(AutomationElement.FromHandle(hwnd));
        }

        private static OfficialQuotaSnapshot ReadOfficialQuotaFromRoot(AutomationElement root)
        {
            var snap = new OfficialQuotaSnapshot { FetchedAtUtc = DateTime.UtcNow };
            if (root == null)
            {
                snap.ErrorMessage = "Antigravity root unavailable";
                return snap;
            }
            var btnCond = new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button);

            bool openedByUs = false;
            AutomationElement dlg = FindSettingsDialog(root);
            if (dlg == null)
            {
                AutomationElement settingsBtn = null;
                try
                {
                    foreach (AutomationElement b in root.FindAll(TreeScope.Descendants, btnCond))
                    {
                        string bn = (b.Current.Name ?? "").Trim();
                        if (SettingsBtnRegex.IsMatch(bn))
                        {
                            settingsBtn = b;
                            break;
                        }
                    }
                }
                catch { }

                if (settingsBtn == null || !TryInvokeButton(settingsBtn))
                {
                    snap.ErrorMessage = "Settings button not found";
                    return snap;
                }
                openedByUs = true;

                var sw = Stopwatch.StartNew();
                while (sw.ElapsedMilliseconds < 1500 && dlg == null)
                {
                    Thread.Sleep(70);
                    dlg = FindSettingsDialog(root);
                }
                if (dlg == null)
                {
                    snap.ErrorMessage = "Settings dialog did not open";
                    return snap;
                }
            }

            try
            {
                // Invoke Usage nav tab inside Settings dialog
                AutomationElement usageBtn = null;
                foreach (AutomationElement b in dlg.FindAll(TreeScope.Descendants, btnCond))
                {
                    string bn = (b.Current.Name ?? "").Trim();
                    if (UsageTabBtnRegex.IsMatch(bn))
                    {
                        usageBtn = b;
                        break;
                    }
                }
                if (usageBtn == null || !TryInvokeButton(usageBtn))
                {
                    snap.ErrorMessage = "Usage tab not found";
                    return snap;
                }

                // Wait briefly for Usage text nodes (including %) to render
                Rect dlgRect = Rect.Empty;
                try { dlgRect = dlg.Current.BoundingRectangle; } catch { }
                double rightMinX = (!dlgRect.IsEmpty && dlgRect.Width > 200) ? (dlgRect.X + dlgRect.Width * 0.25) : 0;

                var txtCond = new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Text);
                var cr = new CacheRequest();
                cr.Add(AutomationElement.NameProperty);
                cr.Add(AutomationElement.BoundingRectangleProperty);
                cr.TreeScope = TreeScope.Element;

                var items = new List<KeyValuePair<Rect, string>>();
                var waitSw = Stopwatch.StartNew();
                while (waitSw.ElapsedMilliseconds < 2200)
                {
                    Thread.Sleep(140);
                    items.Clear();
                    bool sawPct = false;
                    try
                    {
                        using (cr.Activate())
                        {
                            foreach (AutomationElement el in dlg.FindAll(TreeScope.Descendants, txtCond))
                            {
                                string txt = (el.Cached.Name ?? "").Trim();
                                if (txt.Length == 0) continue;
                                Rect r = el.Cached.BoundingRectangle;
                                if (r.IsEmpty || r.X < rightMinX) continue;
                                items.Add(new KeyValuePair<Rect, string>(r, txt));
                                if (QuotaPctRegex.IsMatch(txt)) sawPct = true;
                            }
                        }
                    }
                    catch { }
                    if (sawPct) break;
                }

                items.Sort((a, b) =>
                {
                    int cy = a.Key.Y.CompareTo(b.Key.Y);
                    return cy != 0 ? cy : a.Key.X.CompareTo(b.Key.X);
                });

                DateTime nowUtc = DateTime.UtcNow;
                snap.FetchedAtUtc = nowUtc;
                OfficialPoolQuota curPool = null;
                PoolQuotaLimit curLimit = null;

                foreach (var kv in items)
                {
                    string txt = kv.Value;

                    Match pm = PlanNameRegex.Match(txt);
                    if (pm.Success && string.IsNullOrEmpty(snap.PlanName))
                    {
                        snap.PlanName = pm.Groups[1].Value.Trim();
                        continue;
                    }

                    if (PoolGeminiRegex.IsMatch(txt) && txt.Length < 40)
                    {
                        curPool = snap.Gemini;
                        curLimit = null;
                        continue;
                    }
                    if (PoolClaudeRegex.IsMatch(txt) && txt.Length < 48)
                    {
                        curPool = snap.ClaudeGpt;
                        curLimit = null;
                        continue;
                    }

                    if (curPool == null) continue;

                    bool isResetLine = ResetSentenceRegex.IsMatch(txt);
                    if (!isResetLine && LimitWeeklyRegex.IsMatch(txt) && txt.Length < 40)
                    {
                        curLimit = curPool.Weekly;
                        continue;
                    }
                    if (!isResetLine && Limit5hRegex.IsMatch(txt) && txt.Length < 40)
                    {
                        curLimit = curPool.Win5h;
                        continue;
                    }

                    if (curLimit == null) continue;

                    Match pctM = QuotaPctRegex.Match(txt);
                    if (pctM.Success)
                    {
                        double pctVal;
                        if (double.TryParse(pctM.Groups[1].Value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out pctVal))
                        {
                            curLimit.HasData = true;
                            curLimit.RemainingPct = Math.Max(0.0, Math.Min(100.0, pctVal));
                        }
                        continue;
                    }

                    if (isResetLine)
                    {
                        Match sliceM = ResetSpanSliceRegex.Match(txt);
                        string durTxt = sliceM.Success ? sliceM.Groups[1].Value : txt;
                        int days = 0, hrs = 0, mins = 0;
                        Match dm = ResetDaysRegex.Match(durTxt);
                        Match hm = ResetHoursRegex.Match(durTxt);
                        Match mm = ResetMinsRegex.Match(durTxt);
                        if (dm.Success) int.TryParse(dm.Groups[1].Value, out days);
                        if (hm.Success) int.TryParse(hm.Groups[1].Value, out hrs);
                        if (mm.Success) int.TryParse(mm.Groups[1].Value, out mins);
                        int totalMins = days * 1440 + hrs * 60 + mins;
                        if (totalMins > 0)
                            curLimit.ResetsAtUtc = nowUtc.AddMinutes(totalMins);
                    }
                }

                if (!snap.HasAnyData)
                    snap.ErrorMessage = "No quota percentages parsed";
            }
            finally
            {
                if (openedByUs && dlg != null)
                {
                    bool closed = false;
                    try
                    {
                        foreach (AutomationElement b in dlg.FindAll(TreeScope.Descendants, btnCond))
                        {
                            string bn = (b.Current.Name ?? "").Trim();
                            if (CloseDlgBtnRegex.IsMatch(bn) && TryInvokeButton(b))
                            {
                                closed = true;
                                break;
                            }
                        }
                    }
                    catch { }
                    if (!closed)
                    {
                        try
                        {
                            object wp;
                            if (dlg.TryGetCurrentPattern(WindowPattern.Pattern, out wp))
                                ((WindowPattern)wp).Close();
                        }
                        catch { }
                    }
                }
            }

            return snap;
        }
    }
}
