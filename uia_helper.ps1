param(
    [Parameter(Mandatory=$true)]
    [ValidateSet("list", "compact")]
    [string]$Action,

    [string]$Cid = "",
    [string]$Text = "/compact",
    [ValidateSet("fast", "visual")]
    [string]$SpeedMode = "fast",
    [int]$ForceSend = 1,
    [int]$RestoreView = 1
)

$ErrorActionPreference = "Stop"
[Console]::OutputEncoding = [System.Text.Encoding]::UTF8
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Windows.Forms

Add-Type @"
using System;
using System.Runtime.InteropServices;
public class Win32Helper {
    [StructLayout(LayoutKind.Sequential)]
    public struct POINT { public int X; public int Y; }

    [StructLayout(LayoutKind.Sequential)]
    public struct INPUT {
        public uint type;
        public INPUTUNION U;
    }
    [StructLayout(LayoutKind.Explicit)]
    public struct INPUTUNION {
        [FieldOffset(0)] public KEYBDINPUT ki;
        [FieldOffset(0)] public MOUSEINPUT mi;
    }
    [StructLayout(LayoutKind.Sequential)]
    public struct KEYBDINPUT {
        public ushort wVk;
        public ushort wScan;
        public uint dwFlags;
        public uint time;
        public IntPtr dwExtraInfo;
    }
    [StructLayout(LayoutKind.Sequential)]
    public struct MOUSEINPUT {
        public int dx;
        public int dy;
        public uint mouseData;
        public uint dwFlags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

    [DllImport("user32.dll", SetLastError = true)]
    public static extern uint SendInput(uint nInputs, INPUT[] pInputs, int cbSize);

    public static void TypeUnicode(string s, int delayMs) {
        foreach (char c in s) {
            INPUT[] inp = new INPUT[2];
            inp[0].type = 1; // INPUT_KEYBOARD
            inp[0].U.ki.wScan = (ushort)c;
            inp[0].U.ki.dwFlags = 0x0004; // KEYEVENTF_UNICODE
            inp[1].type = 1;
            inp[1].U.ki.wScan = (ushort)c;
            inp[1].U.ki.dwFlags = 0x0004 | 0x0002; // KEYEVENTF_UNICODE | KEYEVENTF_KEYUP
            SendInput(2, inp, Marshal.SizeOf(typeof(INPUT)));
            if (delayMs > 0) System.Threading.Thread.Sleep(delayMs);
        }
    }

    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr hWnd);
    [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);
    [DllImport("user32.dll")] public static extern bool IsIconic(IntPtr hWnd);
    [DllImport("user32.dll")] public static extern bool GetCursorPos(out POINT lpPoint);
    [DllImport("user32.dll")] public static extern bool SetCursorPos(int X, int Y);
    [DllImport("user32.dll")] public static extern void mouse_event(uint dwFlags, uint dx, uint dy, uint dwData, UIntPtr dwExtraInfo);
    public const uint MOUSEEVENTF_LEFTDOWN = 0x0002;
    public const uint MOUSEEVENTF_LEFTUP = 0x0004;
    public static void ClickAt(int x, int y) {
        SetCursorPos(x, y);
        System.Threading.Thread.Sleep(40);
        mouse_event(MOUSEEVENTF_LEFTDOWN, 0, 0, 0, UIntPtr.Zero);
        System.Threading.Thread.Sleep(30);
        mouse_event(MOUSEEVENTF_LEFTUP, 0, 0, 0, UIntPtr.Zero);
    }
}
"@

function Get-AntigravityRoot {
    $proc = Get-Process -Name "Antigravity" -ErrorAction SilentlyContinue |
        Where-Object { $_.MainWindowHandle -ne 0 } |
        Select-Object -First 1
    if (-not $proc) { return $null }
    return @{
        Process = $proc
        Root = [System.Windows.Automation.AutomationElement]::FromHandle($proc.MainWindowHandle)
    }
}

function Get-SidebarLinks($root) {
    $cond = New-Object System.Windows.Automation.PropertyCondition(
        [System.Windows.Automation.AutomationElement]::ControlTypeProperty,
        [System.Windows.Automation.ControlType]::Hyperlink
    )
    $links = $root.FindAll([System.Windows.Automation.TreeScope]::Descendants, $cond)
    $result = @{}
    foreach ($l in $links) {
        try {
            $vp = $l.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern)
            $val = $vp.Current.Value
            if ($val -match '/c/([0-9a-fA-F\-]{36})(?:[?#]|$)') {
                $id = $Matches[1].ToLower()
                $result[$id] = @{
                    Title = $l.Current.Name
                    Element = $l
                }
            }
        } catch {}
    }
    return $result
}

function Get-ActiveConversationId($root) {
    try {
        $docCond = New-Object System.Windows.Automation.PropertyCondition(
            [System.Windows.Automation.AutomationElement]::ControlTypeProperty,
            [System.Windows.Automation.ControlType]::Document
        )
        $docs = $root.FindAll([System.Windows.Automation.TreeScope]::Descendants, $docCond)
        foreach ($d in $docs) {
            try {
                $vp = $d.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern)
                $val = $vp.Current.Value
                if ($val -match '/c/([0-9a-fA-F\-]{36})(?:[?#]|$)') {
                    return $Matches[1].ToLower()
                }
            } catch {}
        }
    } catch {}
    return $null
}

function Invoke-SidebarLink($el, [switch]$ForceClick) {
    try {
        $sp = $el.GetCurrentPattern([System.Windows.Automation.ScrollItemPattern]::Pattern)
        $sp.ScrollIntoView()
        Start-Sleep -Milliseconds 100
    } catch {}
    if (-not $ForceClick) {
        try {
            $ip = $el.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern)
            $ip.Invoke()
            return $true
        } catch {}
    }
    $rect = $el.Current.BoundingRectangle
    if ($rect.Width -gt 0 -and $rect.Height -gt 0 -and $rect.Y -ge 0) {
        [Win32Helper]::ClickAt([int]($rect.X + $rect.Width / 2), [int]($rect.Y + $rect.Height / 2))
        return $true
    }
    return $false
}

function Switch-ToConversation($root, [string]$targetCid, [int]$waitMs = 260) {
    # Attempt 1: InvokePattern on fresh sidebar link
    $fresh = Get-SidebarLinks $root
    if ($fresh.ContainsKey($targetCid)) {
        Invoke-SidebarLink $fresh[$targetCid].Element | Out-Null
        Start-Sleep -Milliseconds $waitMs
        if ((Get-ActiveConversationId $root) -eq $targetCid) {
            return $true
        }
    }
    # Attempt 2: Direct mouse click on fresh sidebar link (handles cases where InvokePattern is ignored)
    $fresh2 = Get-SidebarLinks $root
    if ($fresh2.ContainsKey($targetCid)) {
        Invoke-SidebarLink $fresh2[$targetCid].Element -ForceClick | Out-Null
        Start-Sleep -Milliseconds ($waitMs + 80)
        if ((Get-ActiveConversationId $root) -eq $targetCid) {
            return $true
        }
    }
    return $false
}

$ag = Get-AntigravityRoot
if (-not $ag) {
    if ($Action -eq "list") {
        Write-Output "{}"
        exit 0
    }
    Write-Error "Antigravity window not found"
    exit 1
}

if ($Action -eq "list") {
    $links = Get-SidebarLinks $ag.Root
    $out = @{}
    foreach ($k in $links.Keys) {
        $out[$k] = $links[$k].Title
    }
    $out | ConvertTo-Json -Compress
    exit 0
}

if ($Action -eq "compact") {
    if (-not $Cid) {
        Write-Error "Cid is required"
        exit 1
    }
    $cidLower = $Cid.ToLower()
    $hwnd = $ag.Process.MainWindowHandle

    $prevHwnd = [Win32Helper]::GetForegroundWindow()
    $prevPt = New-Object Win32Helper+POINT
    [Win32Helper]::GetCursorPos([ref]$prevPt) | Out-Null
    $wasMinimized = [Win32Helper]::IsIconic($hwnd)
    $origWindowTitle = $ag.Process.MainWindowTitle

    if ($wasMinimized) {
        [Win32Helper]::ShowWindow($hwnd, 9) | Out-Null
        Start-Sleep -Milliseconds 250
    }
    [Win32Helper]::SetForegroundWindow($hwnd) | Out-Null
    Start-Sleep -Milliseconds 220

    $links = Get-SidebarLinks $ag.Root
    if (-not $links.ContainsKey($cidLower)) {
        Write-Output "SKIP:NOT_IN_SIDEBAR"
        exit 0
    }

    # Determine active conversation UUID directly from Antigravity Document URL (exact, immune to duplicate titles)
    $origCid = Get-ActiveConversationId $ag.Root
    if (-not $origCid -and $origWindowTitle) {
        $cleanOrig = ($origWindowTitle -replace '\s*-\s*Antigravit.*$', '') -replace '\.\.\.$', ''
        $origConvTitle = ($cleanOrig -split '\s+-\s+')[0].Trim()
        if ($origConvTitle) {
            foreach ($k in $links.Keys) {
                if ($links[$k].Title -eq $origConvTitle) {
                    $origCid = $k
                    break
                }
            }
            if (-not $origCid) {
                foreach ($k in $links.Keys) {
                    if ($links[$k].Title.StartsWith($origConvTitle)) {
                        $origCid = $k
                        break
                    }
                }
            }
        }
    }

    # Timing profile: "fast" (minimal unobtrusive flash) vs "visual" (hold 1.8s so user sees it compact)
    $loadWaitMs   = if ($SpeedMode -eq "fast") { 500 } else { 850 }
    $charDelayMs  = if ($SpeedMode -eq "fast") { 15 }  else { 30 }
    $slashWaitMs  = if ($SpeedMode -eq "fast") { 320 } else { 480 }
    $enterWaitMs  = if ($SpeedMode -eq "fast") { 200 } else { 320 }
    $postHoldMs   = if ($SpeedMode -eq "fast") { 150 } else { 1800 }

    $switched = ($origCid -ne $cidLower)
    if ($switched) {
        if (-not (Switch-ToConversation $ag.Root $cidLower $loadWaitMs)) {
            Write-Output "SKIP:SWITCH_FAILED"
            exit 0
        }
    }

    # Find chat input box (EN / zh-CN / zh-TW)
    $cbCond = New-Object System.Windows.Automation.PropertyCondition(
        [System.Windows.Automation.AutomationElement]::ControlTypeProperty,
        [System.Windows.Automation.ControlType]::ComboBox
    )
    $combos = $ag.Root.FindAll([System.Windows.Automation.TreeScope]::Descendants, $cbCond)
    $inputEl = $null
    foreach ($cb in $combos) {
        $cn = $cb.Current.Name
        if ($cn -match '消息输入框|訊息輸入框|Message|Ask anything|Chat input') {
            $cr = $cb.Current.BoundingRectangle
            if ($cr.Width -gt 50 -and $cr.Height -gt 10) {
                $inputEl = $cb
                break
            }
        }
    }

    if (-not $inputEl) {
        Write-Output "ERR:INPUT_NOT_FOUND"
        exit 2
    }

    $ir = $inputEl.Current.BoundingRectangle
    [Win32Helper]::ClickAt([int]($ir.X + $ir.Width / 2), [int]($ir.Y + $ir.Height / 2))
    Start-Sleep -Milliseconds 140

    $oldClip = $null
    try {
        if ([System.Windows.Forms.Clipboard]::ContainsText()) {
            $oldClip = [System.Windows.Forms.Clipboard]::GetText()
        }
    } catch {}

    # Split "/compact <suffix>" so "/compact" is confirmed via Enter first
    $slashCmd = $Text.Trim()
    $suffixText = ""
    if ($slashCmd -match '^(/\S+)\s+(.+)$') {
        $slashCmd = $Matches[1]
        $suffixText = $Matches[2]
    }

    # Step 1: Type "/compact" using IME-proof Unicode SendInput -> Enter to confirm slash command
    [System.Windows.Forms.SendKeys]::SendWait("^a")
    Start-Sleep -Milliseconds 40
    [System.Windows.Forms.SendKeys]::SendWait("{BACKSPACE}")
    Start-Sleep -Milliseconds 50
    [Win32Helper]::TypeUnicode($slashCmd, $charDelayMs)
    Start-Sleep -Milliseconds $slashWaitMs
    [System.Windows.Forms.SendKeys]::SendWait("{ENTER}")
    Start-Sleep -Milliseconds $enterWaitMs

    # Step 2: Paste suffix if present, then Enter to submit
    if ($suffixText.Length -gt 0) {
        [System.Windows.Forms.Clipboard]::SetText($suffixText)
        Start-Sleep -Milliseconds 60
        [System.Windows.Forms.SendKeys]::SendWait("^v")
        Start-Sleep -Milliseconds $enterWaitMs
        [System.Windows.Forms.SendKeys]::SendWait("{ENTER}")
        Start-Sleep -Milliseconds $enterWaitMs
    } else {
        try {
            $remain = ""
            try {
                $vp2 = $inputEl.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern)
                $remain = $vp2.Current.Value
            } catch {}
            if ($remain -and $remain.Trim().Length -gt 0) {
                [System.Windows.Forms.SendKeys]::SendWait("{ENTER}")
                Start-Sleep -Milliseconds $enterWaitMs
            }
        } catch {}
    }

    try {
        if ($null -ne $oldClip) {
            [System.Windows.Forms.Clipboard]::SetText($oldClip)
        }
    } catch {}

    # Force-send if queued (EN / zh-CN / zh-TW)
    $resultTag = "OK:SENT"
    if ($ForceSend -eq 1) {
        Start-Sleep -Milliseconds 400
        try {
            $allNow = $ag.Root.FindAll([System.Windows.Automation.TreeScope]::Descendants, [System.Windows.Automation.Condition]::TrueCondition)
            $queueY = -1
            foreach ($el in $allNow) {
                if ($el.Current.Name -match '排队消息|排隊訊息|Queued') {
                    $qr = $el.Current.BoundingRectangle
                    if ($qr.Width -gt 0 -and $qr.Height -gt 0 -and $qr.Y -gt 0) {
                        $queueY = $qr.Y
                        break
                    }
                }
            }
            if ($queueY -gt 0) {
                $forceBtn = $null
                $nearBtns = @()
                foreach ($el in $allNow) {
                    if ($el.Current.ControlType.ProgrammaticName -ne 'ControlType.Button') { continue }
                    $br = $el.Current.BoundingRectangle
                    if ($br.Width -le 0 -or $br.Height -le 0) { continue }
                    if ($br.Y -ge ($queueY - 15) -and $br.Y -le ($queueY + 120)) {
                        $bn = $el.Current.Name
                        $nearBtns += $bn
                        if ($bn -match '立即发送|立即傳送|马上发送|馬上傳送|强制发送|強制傳送|立刻发送|立刻傳送|立即提交|Send now|Send immediately|^发送$|^傳送$|^Send$') {
                            $forceBtn = $el
                            break
                        }
                    }
                }
                if ($forceBtn) {
                    $invokedForce = $false
                    try {
                        $ipf = $forceBtn.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern)
                        $ipf.Invoke()
                        $invokedForce = $true
                    } catch {}
                    if (-not $invokedForce) {
                        $fr = $forceBtn.Current.BoundingRectangle
                        [Win32Helper]::ClickAt([int]($fr.X + $fr.Width / 2), [int]($fr.Y + $fr.Height / 2))
                    }
                    Start-Sleep -Milliseconds 300
                    $resultTag = "OK:FORCE_SENT"
                } else {
                    $resultTag = "OK:QUEUED_NO_BTN(" + ($nearBtns -join ",") + ")"
                }
            }
        } catch {}
    }

    if ($RestoreView -eq 1) {
        Start-Sleep -Milliseconds $postHoldMs
        if ($switched) {
            $restored = $false
            if ($origCid) {
                $restored = Switch-ToConversation $ag.Root $origCid 260
            }
            if (-not $restored) {
                [System.Windows.Forms.SendKeys]::SendWait("%{LEFT}")
                Start-Sleep -Milliseconds 200
                if ($origCid -and (Get-ActiveConversationId $ag.Root) -eq $origCid) {
                    $restored = $true
                }
            }
            $curAfter = Get-ActiveConversationId $ag.Root
            if ($restored) {
                $resultTag = "$resultTag|restored=yes"
            } else {
                $origShort = if ($origCid) { $origCid.Substring(0, 8) } else { "none" }
                $curShort = if ($curAfter) { $curAfter.Substring(0, 8) } else { "none" }
                $resultTag = "$resultTag|restored=no(orig=$origShort,cur=$curShort)"
            }
        }
        if ($wasMinimized) {
            [Win32Helper]::ShowWindow($hwnd, 6) | Out-Null
        }
        [Win32Helper]::SetCursorPos($prevPt.X, $prevPt.Y) | Out-Null
        if ($prevHwnd -ne [IntPtr]::Zero -and $prevHwnd -ne $hwnd) {
            [Win32Helper]::SetForegroundWindow($prevHwnd) | Out-Null
        }
    }

    Write-Output $resultTag
    exit 0
}
