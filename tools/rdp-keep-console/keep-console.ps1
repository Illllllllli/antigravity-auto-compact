param(
    # Windows account whose disconnected RDP session should be moved to the console.
    [Parameter(Mandatory = $true)][string]$User
)

$ErrorActionPreference = 'SilentlyContinue'
$logPath = Join-Path $PSScriptRoot 'keep-console.log'

# Accept "DOMAIN\user" or "user@domain"; WTS returns the bare user name.
$targetUser = ($User -split '\\')[-1]
$targetUser = ($targetUser -split '@')[0]

function Write-Log($msg) {
    $ts = (Get-Date).ToString('yyyy-MM-dd HH:mm:ss')
    Add-Content -Path $logPath -Value "[$ts] $msg" -Encoding UTF8
}

# Use the WTS API instead of parsing `qwinsta` output: qwinsta prints localized
# state names (e.g. "Disc" vs "已中斷連線") depending on the SYSTEM UI language.
Add-Type @"
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

public static class WtsHelper {
    [StructLayout(LayoutKind.Sequential)]
    private struct WTS_SESSION_INFO {
        public int SessionId;
        public IntPtr pWinStationName;
        public int State;
    }

    [DllImport("wtsapi32.dll", SetLastError = true)]
    private static extern bool WTSEnumerateSessions(IntPtr hServer, int Reserved, int Version, out IntPtr ppSessionInfo, out int pCount);

    [DllImport("wtsapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool WTSQuerySessionInformation(IntPtr hServer, int sessionId, int wtsInfoClass, out IntPtr ppBuffer, out int pBytesReturned);

    [DllImport("wtsapi32.dll")]
    private static extern void WTSFreeMemory(IntPtr pMemory);

    public sealed class SessionEntry {
        public int SessionId;
        public int State;
        public string User;
        public string Station;
    }

    public static List<SessionEntry> ListSessions() {
        var list = new List<SessionEntry>();
        IntPtr pInfo;
        int count;
        if (!WTSEnumerateSessions(IntPtr.Zero, 0, 1, out pInfo, out count)) return list;
        try {
            int sz = Marshal.SizeOf(typeof(WTS_SESSION_INFO));
            for (int i = 0; i < count; i++) {
                var si = (WTS_SESSION_INFO)Marshal.PtrToStructure(new IntPtr(pInfo.ToInt64() + i * sz), typeof(WTS_SESSION_INFO));
                string station = si.pWinStationName != IntPtr.Zero ? Marshal.PtrToStringAnsi(si.pWinStationName) : "";
                string user = "";
                IntPtr uBuf; int uLen;
                // 5 = WTSUserName
                if (WTSQuerySessionInformation(IntPtr.Zero, si.SessionId, 5, out uBuf, out uLen)) {
                    try {
                        if (uBuf != IntPtr.Zero) user = Marshal.PtrToStringUni(uBuf) ?? "";
                    } finally {
                        if (uBuf != IntPtr.Zero) WTSFreeMemory(uBuf);
                    }
                }
                list.Add(new SessionEntry { SessionId = si.SessionId, State = si.State, User = user, Station = station });
            }
        } finally {
            WTSFreeMemory(pInfo);
        }
        return list;
    }
}
"@

# WTS_CONNECTSTATE_CLASS: 0=Active, 1=Connected, 4=Disconnected
$sessions = [WtsHelper]::ListSessions()
$summary = ($sessions | ForEach-Object { "id=$($_.SessionId):user=$($_.User):state=$($_.State):st=$($_.Station)" }) -join ', '
$target = $sessions | Where-Object { $_.User -ieq $targetUser -and $_.State -eq 4 } | Select-Object -First 1

if (-not $target) {
    Write-Log "Skip: no disconnected session for '$targetUser'. Sessions=[$summary]"
    exit 0
}

$tscon = "$env:SystemRoot\System32\tscon.exe"
$out = & $tscon $target.SessionId /dest:console 2>&1
if ($LASTEXITCODE -eq 0) {
    Write-Log "OK: transferred session $($target.SessionId) ($targetUser) to console. Before=[$summary]"
} else {
    Write-Log "ERR (code=$LASTEXITCODE): tscon $($target.SessionId) /dest:console -> $out | Sessions=[$summary]"
}
