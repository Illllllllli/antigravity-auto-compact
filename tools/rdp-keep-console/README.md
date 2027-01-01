# RDP Keep-Console Helper

[English](#english) | [繁體中文](#繁體中文) | [简体中文](#简体中文)

## English

### Problem

If you run Antigravity + Auto-Compact on a machine you normally reach via **Remote Desktop (RDP)**, closing the RDP window leaves the session in the *Disconnected* state. In that state Windows keeps the UI Automation tree readable (token counts still update), but **silently drops all input injection** (`SetForegroundWindow`, `SendInput`, mouse clicks, `SendKeys`). Conversations keep growing past the threshold and `/compact` is never actually typed. Running as Administrator does not help.

### Fix

A Scheduled Task (running as `SYSTEM`) listens for `Microsoft-Windows-TerminalServices-LocalSessionManager/Operational` **Event ID 24** (session disconnected). Two seconds later it runs `tscon <id> /dest:console`, moving your session to the local console so it stays interactive. You can reconnect with RDP at any time as usual.

- Session state is read via the WTS API (`WTSEnumerateSessions`), not by parsing `qwinsta` output, because `qwinsta` prints localized state names under the `SYSTEM` UI language.
- Works on machines without a physical monitor as long as the GPU exposes a console display (the console may fall back to a low resolution such as 1024×768).

### Install / Uninstall

1. Keep this folder somewhere permanent (the task points to `keep-console.ps1` in this folder).
2. Double-click `install-rdp-keep-console.bat` and approve the UAC prompt. The task is created for the currently signed-in user.
3. Disconnect RDP normally (close the window). Check `keep-console.log` — you should see `OK: transferred session N (...) to console.`

To remove: run `uninstall-rdp-keep-console.bat`.

> [!WARNING]
> After the transfer, the session is **unlocked on the physical console**. Anyone with physical access to the machine's monitor/keyboard can use it. Only use this on machines in a trusted location. Also disable sleep on AC power (`powercfg /change standby-timeout-ac 0`) if you want compaction to continue overnight.

Requirements: a Windows edition that hosts RDP (Pro / Enterprise / Server).

---

## 繁體中文

**問題**：若你平常透過 **遠端桌面 (RDP)** 操作執行 Antigravity 的電腦，關閉 RDP 視窗後工作階段會變成「已中斷連線」。此時 Windows 仍可讀取 UI Automation（Token 數會更新），但 **所有模擬輸入（前景切換、滑鼠點擊、鍵盤輸入）都會被靜默丟棄**，導致對話超過門檻也不會真正送出 `/compact`；以系統管理員執行也無效。

**解法**：以 `SYSTEM` 身分建立排程工作，監聽 LocalSessionManager **事件 ID 24**（工作階段中斷），2 秒後執行 `tscon <id> /dest:console`，把你的工作階段轉回本機主控台，讓自動壓縮持續運作。之後照常用 RDP 重新連線即可。

**安裝**：把此資料夾放在固定位置 → 雙擊 `install-rdp-keep-console.bat` 並同意 UAC → 正常關閉 RDP 後查看 `keep-console.log` 是否出現 `OK: transferred session ...`。移除請執行 `uninstall-rdp-keep-console.bat`。

> [!WARNING]
> 轉移後工作階段會在 **實體主控台上處於解鎖狀態**，能接觸實體螢幕/鍵盤的人都可操作，請只在可信任環境使用。若要整晚持續壓縮，請關閉插電時的睡眠（`powercfg /change standby-timeout-ac 0`）。

---

## 简体中文

**问题**：通过 **远程桌面 (RDP)** 使用运行 Antigravity 的电脑时，关闭 RDP 窗口后会话变为「已断开」。此时 UI Automation 仍可读取，但 **所有模拟输入都会被系统静默丢弃**，导致超过阈值也不会真正发送 `/compact`；以管理员身份运行也无效。

**解决**：以 `SYSTEM` 身份创建计划任务，监听 LocalSessionManager **事件 ID 24**（会话断开），2 秒后执行 `tscon <id> /dest:console` 把会话转回本地控制台。之后照常用 RDP 重连即可。

**安装**：将此文件夹放在固定位置 → 双击 `install-rdp-keep-console.bat` 并同意 UAC → 正常关闭 RDP 后查看 `keep-console.log` 是否出现 `OK: transferred session ...`。卸载请运行 `uninstall-rdp-keep-console.bat`。

> [!WARNING]
> 转移后会话在 **物理控制台上处于解锁状态**，请仅在可信环境使用。如需通宵压缩，请关闭接通电源时的睡眠（`powercfg /change standby-timeout-ac 0`）。
