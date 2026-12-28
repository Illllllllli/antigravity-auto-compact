import argparse
import ctypes
import glob
import json
import locale
import os
import subprocess
import threading
import time
import tkinter as tk
from datetime import datetime

# Enable Per-Monitor DPI Awareness V2 for crisp HiDPI Tkinter rendering
try:
    ctypes.windll.user32.SetProcessDpiAwarenessContext(ctypes.c_void_p(-4))
except Exception:
    try:
        ctypes.windll.shcore.SetProcessDpiAwareness(2)
    except Exception:
        pass

SCRIPT_DIR = os.path.dirname(os.path.abspath(__file__))
UIA_HELPER = os.path.join(SCRIPT_DIR, "uia_helper.ps1")
CONFIG_FILE = os.path.join(SCRIPT_DIR, "config.json")
LOG_FILE = os.path.join(SCRIPT_DIR, "auto_compact.log")
PAUSE_FLAG = os.path.join(SCRIPT_DIR, "paused.flag")
STATUS_FILE = os.path.join(SCRIPT_DIR, "status.json")
BRAIN_DIR = os.path.join(os.path.expanduser("~"), ".gemini", "antigravity", "brain")

I18N = {
    "en": {
        "popup_win_title": "Auto-Compact Warning",
        "popup_title": "Auto-compacting: {title} ({ctx_k}K)",
        "popup_sub_restore": "Sending {cmd} in {sec}s, then restoring your previous view...",
        "popup_sub_plain": "Sending {cmd} in {sec}s...",
        "btn_cancel": "Cancel & Pause",
        "btn_now": "Run Now",
        "status_running": "Compacting {title}...",
        "status_running_sub": "Sending {cmd} via UI Automation, please wait...",
        "status_ok": "✓ Compact sent: {title}",
        "status_ok_sub": "Done ({detail}). Closing in {sec}s...",
        "status_skip": "Skipped: {title}",
        "status_skip_sub": "{detail}. Closing in {sec}s...",
        "detail_sent": "submitted",
        "detail_force": "force-sent",
        "detail_changed": "thread state changed",
        "test_title": "Test Thread (No UI Click)",
        "font": "Segoe UI",
    },
    "zh-CN": {
        "popup_win_title": "Auto-Compact 提醒",
        "popup_title": "即将自动压缩：{title}（{ctx_k}K）",
        "popup_sub_restore": "{sec} 秒后切过去发送 {cmd}，完成后自动切回原对话...",
        "popup_sub_plain": "{sec} 秒后切到 Antigravity 发送 {cmd}...",
        "btn_cancel": "取消并暂停",
        "btn_now": "立即执行",
        "status_running": "正在执行压缩：{title}...",
        "status_running_sub": "正在发送 {cmd} 并切回原对话，请稍候...",
        "status_ok": "✓ 已触发压缩：{title}",
        "status_ok_sub": "已完成（{detail}），{sec} 秒后自动关闭",
        "status_skip": "已跳过：{title}",
        "status_skip_sub": "{detail}，{sec} 秒后自动关闭",
        "detail_sent": "已直接提交",
        "detail_force": "已强制发送",
        "detail_changed": "对话状态已变化",
        "test_title": "测试线程（不会操作界面）",
        "font": "Microsoft YaHei UI",
    },
    "zh-TW": {
        "popup_win_title": "Auto-Compact 提醒",
        "popup_title": "即將自動壓縮：{title}（{ctx_k}K）",
        "popup_sub_restore": "{sec} 秒後切換過去傳送 {cmd}，完成後自動切回原對話...",
        "popup_sub_plain": "{sec} 秒後切到 Antigravity 傳送 {cmd}...",
        "btn_cancel": "取消並暫停",
        "btn_now": "立即執行",
        "status_running": "正在執行壓縮：{title}...",
        "status_running_sub": "正在傳送 {cmd} 並切回原對話，請稍候...",
        "status_ok": "✓ 已觸發壓縮：{title}",
        "status_ok_sub": "已完成（{detail}），{sec} 秒後自動關閉",
        "status_skip": "已略過：{title}",
        "status_skip_sub": "{detail}，{sec} 秒後自動關閉",
        "detail_sent": "已直接提交",
        "detail_force": "已強制傳送",
        "detail_changed": "對話狀態已變更",
        "test_title": "測試執行緒（不會操作介面）",
        "font": "Microsoft JhengHei UI",
    },
}


def detect_lang(pref: str = "auto") -> str:
    if pref in ("en", "zh-CN", "zh-TW"):
        return pref
    try:
        lcid = ctypes.windll.kernel32.GetUserDefaultUILanguage()
        # Traditional Chinese LCIDs: zh-TW (0x0404), zh-HK (0x0C04), zh-MO (0x1404)
        if lcid in (0x0404, 0x0C04, 0x1404):
            return "zh-TW"
        # Simplified Chinese LCIDs: zh-CN (0x0804), zh-SG (0x1004)
        if lcid in (0x0804, 0x1004) or (lcid & 0xFF) == 0x04:
            return "zh-CN"
    except Exception:
        pass
    loc = (locale.getdefaultlocale()[0] or "").lower()
    if "tw" in loc or "hk" in loc or "hant" in loc:
        return "zh-TW"
    if "zh" in loc:
        return "zh-CN"
    return "en"


def load_config() -> dict:
    defaults = {
        "language": "auto",
        "threshold_tokens": 200000,
        "poll_interval_sec": 30,
        "min_idle_sec": 25,
        "countdown_sec": 5,
        "cooldown_sec": 900,
        "command_text": "/compact",
        "speed_mode": "fast",
        "force_send_queued": True,
        "restore_previous_view": True,
    }
    if os.path.exists(CONFIG_FILE):
        try:
            with open(CONFIG_FILE, "r", encoding="utf-8-sig") as f:
                user_cfg = json.load(f)
            if isinstance(user_cfg, dict):
                defaults.update(user_cfg)
        except Exception:
            pass
    return defaults


def log(msg: str):
    ts = datetime.now().strftime("%Y-%m-%d %H:%M:%S")
    line = f"[{ts}] {msg}"
    print(line, flush=True)
    try:
        with open(LOG_FILE, "a", encoding="utf-8") as f:
            f.write(line + "\n")
    except Exception:
        pass


def write_status(state: str, threshold: int, max_ctx: int = 0, compacted_count: int = 0):
    payload = {
        "state": state,
        "threshold_k": threshold // 1000,
        "max_ctx_k": max_ctx // 1000,
        "compacted_count": compacted_count,
        "last_scan": datetime.now().strftime("%H:%M:%S"),
    }
    try:
        tmp = STATUS_FILE + ".tmp"
        with open(tmp, "w", encoding="utf-8") as f:
            json.dump(payload, f, ensure_ascii=False)
        os.replace(tmp, STATUS_FILE)
    except Exception:
        pass


def run_ps(args):
    exe_path = os.path.join(SCRIPT_DIR, "UiaHelper.exe")
    if os.path.exists(exe_path):
        cmd = [exe_path] + args
    else:
        cmd = [
            "powershell.exe",
            "-STA",
            "-NoProfile",
            "-ExecutionPolicy",
            "Bypass",
            "-File",
            UIA_HELPER,
        ] + args
    creationflags = getattr(subprocess, "CREATE_NO_WINDOW", 0)
    res = subprocess.run(
        cmd,
        capture_output=True,
        text=True,
        encoding="utf-8",
        errors="ignore",
        timeout=25,
        creationflags=creationflags,
    )
    return res.returncode, res.stdout.strip(), res.stderr.strip()


def get_sidebar_map():
    rc, out, _ = run_ps(["-Action", "list"])
    if rc != 0 or not out:
        return {}
    try:
        data = json.loads(out)
        return data if isinstance(data, dict) else {}
    except Exception:
        return {}


def inspect_transcript(fp: str, min_idle_sec: int):
    """Returns (ctx_tokens, is_idle, mtime_age_sec) or None."""
    try:
        mtime_age = time.time() - os.path.getmtime(fp)
        if mtime_age > 12 * 3600:
            return None
        size = os.path.getsize(fp)
        with open(fp, "rb") as f:
            if size > 65536:
                f.seek(size - 65536)
                f.readline()
            raw = f.read().decode("utf-8", errors="ignore")
        lines = [ln for ln in raw.splitlines() if ln.strip()]
        if not lines:
            return None

        last_obj = None
        last_ctx = 0
        for ln in reversed(lines[-20:]):
            try:
                obj = json.loads(ln)
            except Exception:
                continue
            if last_obj is None:
                last_obj = obj
            if obj.get("type") == "PLANNER_RESPONSE" and last_ctx == 0:
                inp = obj.get("input_tokens") or 0
                ca = obj.get("cache_read_tokens") or 0
                if inp + ca > 0:
                    last_ctx = inp + ca
            if last_obj is not None and last_ctx > 0:
                break

        if last_obj is None or last_ctx == 0:
            return None

        is_idle = (
            last_obj.get("type") == "PLANNER_RESPONSE"
            and last_obj.get("status") == "DONE"
            and not (last_obj.get("tool_calls") or [])
            and mtime_age >= min_idle_sec
        )
        return last_ctx, is_idle, mtime_age
    except Exception:
        return None


def show_compact_flow_popup(
    title: str,
    ctx_tokens: int,
    seconds: int,
    cmd_text: str,
    cooldown_sec: int,
    restore_view: bool,
    lang: str,
    exec_fn=None,
):
    """
    Unified HiDPI dark popup lifecycle:
      1) Countdown warning (Cancel / Run Now)
      2) Stays open during execution ("Compacting...")
      3) Shows completion status for 2.5s before auto-closing
    Returns: ("cancel", None) or ("done", exec_result)
    """
    t = I18N.get(lang, I18N["en"])
    font_name = t["font"]
    mins = max(1, cooldown_sec // 60)
    state = {"phase": "countdown", "result": ("cancel", None)}

    root = tk.Tk()
    root.title(t["popup_win_title"])
    root.overrideredirect(True)
    root.attributes("-topmost", True)
    root.configure(bg="#181825")

    scale = max(1.0, root.winfo_fpixels("1i") / 96.0)
    w = int(430 * scale)
    h = int(158 * scale)
    sw = root.winfo_screenwidth()
    sh = root.winfo_screenheight()
    x = sw - w - int(24 * scale)
    y = sh - h - int(68 * scale)
    root.geometry(f"{w}x{h}+{x}+{y}")

    frame = tk.Frame(root, bg="#1e1e2e", highlightbackground="#89b4fa", highlightthickness=max(1, int(scale)))
    frame.pack(fill="both", expand=True)

    pad_x = int(16 * scale)
    lbl_title = tk.Label(
        frame,
        text=t["popup_title"].format(title=title, ctx_k=ctx_tokens // 1000),
        fg="#cdd6f4",
        bg="#1e1e2e",
        font=(font_name, 10, "bold"),
        anchor="w",
    )
    lbl_title.pack(fill="x", padx=pad_x, pady=(int(14 * scale), int(4 * scale)))

    sub_key = "popup_sub_restore" if restore_view else "popup_sub_plain"
    lbl_count = tk.Label(
        frame,
        text=t[sub_key].format(sec=seconds, cmd=cmd_text),
        fg="#bac2de",
        bg="#1e1e2e",
        font=(font_name, 9),
        anchor="w",
    )
    lbl_count.pack(fill="x", padx=pad_x, pady=(0, int(10 * scale)))

    bar_h = int(4 * scale)
    bar_bg = tk.Canvas(frame, height=bar_h, bg="#313244", highlightthickness=0)
    bar_bg.pack(fill="x", padx=pad_x, pady=(0, int(12 * scale)))
    bar_fill = bar_bg.create_rectangle(0, 0, w - 2 * pad_x, bar_h, fill="#89b4fa", width=0)

    btn_row = tk.Frame(frame, bg="#1e1e2e")
    btn_row.pack(fill="x", padx=pad_x, pady=(0, int(12 * scale)))

    def finish_and_close(ok: bool, detail: str, payload):
        state["phase"] = "done"
        state["result"] = ("done", payload)
        accent = "#a6e3a1" if ok else "#f9e2af"
        frame.config(highlightbackground=accent)
        bar_bg.itemconfig(bar_fill, fill=accent)
        bar_w = max(1, bar_bg.winfo_width())
        bar_bg.coords(bar_fill, 0, 0, bar_w, bar_h)
        lbl_title.config(
            text=(t["status_ok"] if ok else t["status_skip"]).format(title=title),
            fg=accent,
        )
        close_ms = 2500 if ok else 3000
        end_ts = time.time() + close_ms / 1000.0

        def close_tick():
            left_ms = max(0, int((end_ts - time.time()) * 1000))
            if left_ms <= 0:
                try:
                    root.destroy()
                except Exception:
                    pass
                return
            sec_left = max(1, (left_ms + 999) // 1000)
            lbl_count.config(
                text=(t["status_ok_sub"] if ok else t["status_skip_sub"]).format(
                    detail=detail, sec=sec_left
                )
            )
            bar_bg.coords(bar_fill, 0, 0, int(bar_w * (left_ms / close_ms)), bar_h)
            root.after(50, close_tick)

        close_tick()

    def start_execution():
        if state["phase"] != "countdown":
            return
        state["phase"] = "running"
        btn_row.pack_forget()
        frame.config(highlightbackground="#cba6f7")
        bar_bg.itemconfig(bar_fill, fill="#cba6f7")
        lbl_title.config(text=t["status_running"].format(title=title), fg="#cba6f7")
        lbl_count.config(text=t["status_running_sub"].format(cmd=cmd_text))

        # Subtle indeterminate sweep while executing
        pulse = {"pos": 0}

        def pulse_tick():
            if state["phase"] != "running":
                return
            bar_w = max(1, bar_bg.winfo_width())
            seg = max(40, int(bar_w * 0.35))
            x0 = pulse["pos"] % (bar_w + seg) - seg
            bar_bg.coords(bar_fill, max(0, x0), 0, min(bar_w, x0 + seg), bar_h)
            pulse["pos"] += max(8, int(14 * scale))
            root.after(40, pulse_tick)

        pulse_tick()

        def worker():
            if exec_fn is None:
                time.sleep(0.8)
                res = (True, t["detail_sent"], "TEST")
            else:
                res = exec_fn()
            ok, detail, payload = res
            root.after(0, lambda: finish_and_close(ok, detail, payload))

        threading.Thread(target=worker, daemon=True).start()

    def on_cancel(_evt=None):
        if state["phase"] == "countdown":
            state["phase"] = "cancelled"
            state["result"] = ("cancel", None)
            root.destroy()
        elif state["phase"] == "done":
            root.destroy()

    tk.Button(
        btn_row,
        text=t["btn_cancel"].format(mins=mins),
        command=on_cancel,
        bg="#45475a",
        fg="#cdd6f4",
        activebackground="#585b70",
        activeforeground="#ffffff",
        font=(font_name, 9),
        relief="flat",
        padx=int(12 * scale),
        pady=int(5 * scale),
        cursor="hand2",
    ).pack(side="left")

    tk.Button(
        btn_row,
        text=t["btn_now"],
        command=start_execution,
        bg="#89b4fa",
        fg="#11111b",
        activebackground="#b4befe",
        activeforeground="#11111b",
        font=(font_name, 9, "bold"),
        relief="flat",
        padx=int(14 * scale),
        pady=int(5 * scale),
        cursor="hand2",
    ).pack(side="right")

    root.bind("<Escape>", on_cancel)
    frame.bind("<Button-1>", lambda _e: root.destroy() if state["phase"] == "done" else None)

    total_ms = seconds * 1000
    start_ts = time.time()

    def tick():
        if state["phase"] != "countdown":
            return
        elapsed_ms = int((time.time() - start_ts) * 1000)
        left_ms = max(0, total_ms - elapsed_ms)
        if left_ms <= 0:
            start_execution()
            return
        left_sec = (left_ms + 999) // 1000
        lbl_count.config(text=t[sub_key].format(sec=left_sec, cmd=cmd_text))
        bar_w = max(1, bar_bg.winfo_width())
        bar_bg.coords(bar_fill, 0, 0, int(bar_w * (left_ms / total_ms)), bar_h)
        root.after(50, tick)

    root.after(50, tick)
    root.mainloop()
    return state["result"]


def main():
    parser = argparse.ArgumentParser(description="Antigravity Auto-Compact Watcher")
    parser.add_argument("--dry-run", action="store_true", help="Log candidates without clicking UI")
    parser.add_argument("--test-popup", action="store_true", help="Show a test countdown popup and exit")
    args = parser.parse_args()

    cfg = load_config()
    lang = detect_lang(cfg["language"])

    if args.test_popup:
        t = I18N.get(lang, I18N["en"])
        res = show_compact_flow_popup(
            t["test_title"],
            215000,
            int(cfg["countdown_sec"]),
            str(cfg["command_text"]),
            int(cfg["cooldown_sec"]),
            bool(cfg["restore_previous_view"]),
            lang,
            exec_fn=None,
        )
        print(f"Popup result: {res}")
        return

    log(
        f"Watcher started | lang={lang} | threshold={int(cfg['threshold_tokens'])//1000}K "
        f"| interval={cfg['poll_interval_sec']}s | countdown={cfg['countdown_sec']}s "
        f"| cmd='{cfg['command_text']}'"
    )
    cooldown_until = {}
    compacted_count = 0

    while True:
        cfg = load_config()
        lang = detect_lang(cfg["language"])
        threshold = int(cfg["threshold_tokens"])
        interval = max(5, int(cfg["poll_interval_sec"]))
        idle_sec = max(5, int(cfg["min_idle_sec"]))
        countdown = max(1, int(cfg["countdown_sec"]))
        cooldown = max(60, int(cfg["cooldown_sec"]))
        cmd_text = str(cfg["command_text"]).strip() or "/compact"
        speed_mode = str(cfg.get("speed_mode", "fast")).strip().lower()
        if speed_mode not in ("fast", "visual"):
            speed_mode = "fast"
        force_send = bool(cfg["force_send_queued"])
        restore_view = bool(cfg["restore_previous_view"])

        try:
            if os.path.exists(PAUSE_FLAG):
                write_status("paused", threshold, 0, compacted_count)
                time.sleep(5)
                continue

            now = time.time()
            files = glob.glob(os.path.join(BRAIN_DIR, "*", ".system_generated", "logs", "transcript.jsonl"))
            candidates = []
            max_ctx = 0

            for fp in files:
                cid = os.path.basename(os.path.dirname(os.path.dirname(os.path.dirname(fp)))).lower()
                info = inspect_transcript(fp, idle_sec)
                if not info:
                    continue
                ctx, is_idle, mtime_age = info
                if ctx > max_ctx:
                    max_ctx = ctx
                if cooldown_until.get(cid, 0) > now:
                    continue
                if ctx >= threshold and is_idle:
                    candidates.append((ctx, cid, mtime_age))

            write_status("running", threshold, max_ctx, compacted_count)

            if candidates:
                sidebar = get_sidebar_map()
                candidates.sort(reverse=True)
                for ctx, cid, mtime_age in candidates:
                    if os.path.exists(PAUSE_FLAG):
                        break
                    if cid not in sidebar:
                        continue
                    title = sidebar[cid]
                    log(f"Candidate: {title} ({cid[:8]}) ctx={ctx//1000}K idle={mtime_age:.0f}s")
                    if args.dry_run:
                        cooldown_until[cid] = now + cooldown
                        continue

                    t = I18N.get(lang, I18N["en"])

                    def do_compact():
                        fp = os.path.join(BRAIN_DIR, cid, ".system_generated", "logs", "transcript.jsonl")
                        recheck = inspect_transcript(fp, idle_sec)
                        if not recheck or not recheck[1] or recheck[0] < threshold:
                            log(f"Skipped after recheck (state changed): {title} ({cid[:8]})")
                            return (False, t["detail_changed"], "SKIP:CHANGED")
                        ps_args = [
                            "-Action", "compact",
                            "-Cid", cid,
                            "-Text", cmd_text,
                            "-SpeedMode", speed_mode,
                            "-ForceSend", "1" if force_send else "0",
                            "-RestoreView", "1" if restore_view else "0",
                        ]
                        rc, out, err = run_ps(ps_args)
                        log(f"Compact result for {title} ({cid[:8]}): rc={rc} out='{out}' err='{err}'")
                        if out.startswith("OK:FORCE_SENT"):
                            return (True, t["detail_force"], out)
                        if out.startswith("OK:SENT"):
                            return (True, t["detail_sent"], out)
                        return (False, out or err or f"rc={rc}", out)

                    outcome, out_tag = show_compact_flow_popup(
                        title, ctx, countdown, cmd_text, cooldown, restore_view, lang, exec_fn=do_compact
                    )
                    if outcome == "cancel":
                        log(f"Cancelled by user: {title} ({cid[:8]}), entering paused state")
                        try:
                            with open(PAUSE_FLAG, "w", encoding="utf-8") as pf:
                                pf.write("paused")
                        except Exception:
                            pass
                        write_status("paused", threshold, max_ctx, compacted_count)
                        break

                    if isinstance(out_tag, str) and (out_tag.startswith("OK:SENT") or out_tag.startswith("OK:FORCE_SENT")):
                        compacted_count += 1
                        write_status("running", threshold, max_ctx, compacted_count)
                        cooldown_until[cid] = time.time() + cooldown
                    elif out_tag == "SKIP:CHANGED":
                        pass
                    else:
                        cooldown_until[cid] = time.time() + 180
                    time.sleep(2)

        except KeyboardInterrupt:
            log("Watcher stopped by user.")
            break
        except Exception as e:
            log(f"Loop error: {e}")

        time.sleep(interval)


if __name__ == "__main__":
    main()
