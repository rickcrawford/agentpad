#!/usr/bin/env python3
"""AgentPad MCP server (Model Context Protocol over stdio, standard-library Python).

Exposes Logitech MX Creative Keypad and Dialpad tools to coding agents:
  - agentpad_ask: multiple-choice question (A to G) with REC highlight, async mode, and timeout default
  - agentpad_answer: check or wait on an async question's answer (with answered_by and human fields)
  - agentpad_confirm: 1-tap Approve / Reject confirmation on the keypad
  - agentpad_status: agent and sub-agent key status, progress, ttl, open, sticky, and pause/stop flags
  - agentpad_alert: sticky red or amber incident card that stays up until pressed
  - agentpad_meter: quota and spend bars shown on Page 3 pool and gauge keys
  - agentpad_get_steering: read Dialpad and Page 3 mode, effort, pause flag, model pools, and meters
  - agentpad_list_agents: read active sessions, nested sub-agents, stale/ack/stop state, questions, and meters
"""
import json
import os
import re
import sys
import time
import uuid
from pathlib import Path

ROOT = Path(os.environ.get("AGENTPAD_HOME") or (Path.home() / ".agentboard"))
SLOTS_DIR = ROOT / "slots"
QUESTIONS_DIR = ROOT / "questions"
ANSWERS_DIR = ROOT / "answers"
METERS_DIR = ROOT / "meters"
MODE_FILE = ROOT / "mode.json"

STALE_BEAT_SECONDS = 600
STALE_GRACE_SECONDS = 180
KNOWN_POOLS = ("claude", "codex", "agy", "deepseek")
POOL_LEVELS = ("on", "low", "off")


def build_harness_instructions(harness_name: str = "") -> str:
    h = (harness_name or "your-harness").strip()
    return (
        "I watch your progress on a 9-key Logitech MX Creative Keypad and steer pools from it.\n"
        "1. Steering and pools: Before starting or dispatching tasks, call `agentpad_get_steering` "
        "(or CLI `agentpad mode`) to read `mode` (plan|careful|standard|autopilot), `effort` (fast|balanced|deep|max), "
        "`paused`, `pools` (claude, codex, agy, deepseek: on|low|off), and `meters`. Hold new dispatches while `paused` "
        "is true, skip any pool set to `off`, and conserve tokens on `low`.\n"
        "2. Status, tasks, and sub-agents: Report task and step changes with `agentpad_status` "
        f"(state='working', name='<label>', harness='{h}', model='<model>', task='<task>', step='<step>', "
        "detail='<current action>', progress=0..100, ttl='10m', open='<http(s)-url-or-local-log>'). "
        "For sub-agents, pass `parent_id` (the parent's session or agent_id), a unique `agent_id`, and `role` so "
        "children nest under the parent key and open in the 9-key sub-agent drill-down view. Every `agentpad_status` "
        "call (and CLI `agentpad check`) returns `{paused, stop_requested}`. If `stop_requested` is true, finish the "
        "current step cleanly and stop.\n"
        "3. Questions and approvals: Put 2 to 7 way choices on the keypad with `agentpad_ask` (highlight `recommended`) "
        "or `agentpad_confirm` instead of burying options in chat. Pass `async=true` (with optional `default` and "
        "`timeout_seconds`) when you can keep working and check `agentpad_answer(id)` later. Every answer includes "
        "`answered_by` ('key'|'quick_reply'|'dialpad'|'terminal'|'timeout') and `human` (true/false). Require "
        "`human == true` when a real person's sign-off is needed (`answered_by == 'timeout'` means the timer picked "
        "the default), and never write files into answers/.\n"
        "4. Sticky alerts and quota bars: Call `agentpad_alert(message, level='red'|'amber', sticky=true)` for "
        "incidents that shouldn't clear until I tap the key (`acknowledged == true` in `agentpad_list_agents`), and "
        "`agentpad_meter(name, value, max, warn, unit)` to show quota or spend bars on Page 3."
    )


HARNESS_INSTRUCTIONS = build_harness_instructions()


def sanitize_key(s: str) -> str:
    return re.sub(r"[^A-Za-z0-9_.-]", "_", s or "agent")


def parse_duration(val, default_sec: int = 300) -> int:
    if val is None or val == "":
        return default_sec
    if isinstance(val, (int, float)):
        return max(1, int(val))
    s = str(val).strip().lower()
    m = re.fullmatch(r"(\d+)\s*([smhd]?)", s)
    if not m:
        return default_sec
    num = int(m.group(1))
    unit = m.group(2)
    mult = {"": 1, "s": 1, "m": 60, "h": 3600, "d": 86400}[unit]
    return max(1, num * mult)


def is_stale_record(rec: dict, now: int | None = None) -> bool:
    cur = int(time.time()) if now is None else int(now)
    if rec.get("sticky"):
        return False
    st = rec.get("state", "idle")
    if st == "stale":
        return True
    if st not in ("running", "needs_you"):
        return False
    ttl = int(rec.get("ttl") or 0)
    threshold = ttl if ttl > 0 else STALE_BEAT_SECONDS
    beats = [int(b) for b in rec.get("beats", []) if isinstance(b, (int, float))]
    if beats:
        return (cur - max(beats)) >= threshold
    anchor = int(rec.get("ts") or rec.get("since") or 0)
    return anchor > 0 and (cur - anchor) >= threshold


def atomic_write(path: Path, data: dict) -> None:
    path.parent.mkdir(parents=True, exist_ok=True)
    tmp = path.parent / f".tmp.{uuid.uuid4().hex}"
    tmp.write_text(json.dumps(data, separators=(",", ":")), encoding="utf-8")
    try:
        os.chmod(tmp, 0o600)
    except OSError:
        pass
    tmp.replace(path)


def detect_tty_and_pid() -> tuple[str, int]:
    tty = ""
    ppid = os.getppid()
    if sys.platform != "win32" and ppid > 1:
        try:
            import subprocess
            out = subprocess.check_output(["ps", "-o", "tty=", "-p", str(ppid)], stderr=subprocess.DEVNULL, text=True).strip()
            if out and out not in ("?", "??"):
                tty = out if out.startswith("/dev/") else f"/dev/{out}"
        except Exception:
            pass
    return tty, ppid if ppid > 1 else 0


def read_steering() -> dict:
    pools = {p: "on" for p in KNOWN_POOLS}
    mode = "standard"
    effort = "balanced"
    paused = False
    ts = 0
    if MODE_FILE.exists():
        try:
            d = json.loads(MODE_FILE.read_text(encoding="utf-8"))
            mode = d.get("mode", "standard")
            effort = d.get("effort", "balanced")
            paused = bool(d.get("paused", False))
            ts = int(d.get("ts", 0) or 0)
            raw_pools = d.get("pools")
            if isinstance(raw_pools, dict):
                for k, v in raw_pools.items():
                    ks = str(k).strip().lower()
                    vs = str(v).strip().lower()
                    if ks and vs in POOL_LEVELS:
                        pools[ks] = vs
        except Exception:
            pass
    return {
        "mode": mode,
        "effort": effort,
        "paused": paused,
        "pools": pools,
        "meters": list_meters(),
        "ts": ts,
    }


def update_slot(
    state: str,
    detail: str | None = None,
    progress: int | None = None,
    agent_id: str = "",
    parent_id: str = "",
    role: str = "",
    project: str = "",
    tool: str = "",
    name: str | None = None,
    harness: str | None = None,
    model: str | None = None,
    task: str | None = None,
    step: str | None = None,
    ttl: int | str | None = None,
    open_target: str | None = None,
    sticky: bool | None = None,
    level: str | None = None,
) -> dict:
    cwd = os.getcwd()
    cwd_path = Path(cwd)
    safe_folder = "workspace" if cwd_path == Path.home() else (cwd_path.name or "workspace")
    parent = parent_id or os.environ.get("AGENTPAD_PARENT") or ""
    harness_val = harness if harness is not None else os.environ.get("AGENTPAD_HARNESS")
    tool_name = tool or (harness_val.lower() if harness_val else "") or os.environ.get("AGENTPAD_TOOL") or ""
    proj = project or os.environ.get("AGENTPAD_NAME") or ""
    default_sub_id = role or (name or "") or f"{tool_name or 'mcp'}-{safe_folder}"
    aid = agent_id or os.environ.get("AGENTPAD_ID") or (default_sub_id if parent else f"{tool_name or 'mcp'}-{safe_folder}")
    session = parent if parent else aid
    sub_id = aid if parent else ""
    raw_key = f"{session}--{sub_id}" if sub_id else session
    key = sanitize_key(raw_key)
    slot_file = SLOTS_DIR / f"{key}.json"

    if state == "end":
        slot_file.unlink(missing_ok=True)
        if not sub_id:
            for sub in SLOTS_DIR.glob(f"{sanitize_key(session)}--*.json"):
                sub.unlink(missing_ok=True)
        return {"ok": True, "key": key, "removed": True}

    state_map = {
        "working": "running",
        "running": "running",
        "wait": "needs_you",
        "needs_you": "needs_you",
        "done": "done",
        "error": "error",
        "alert": "error",
        "idle": "idle",
    }
    mapped = state_map.get(state, "running")
    if state == "alert" and str(level or "").lower() == "amber":
        mapped = "needs_you"

    now = int(time.time())
    prev = {}
    if slot_file.exists():
        try:
            prev = json.loads(slot_file.read_text(encoding="utf-8"))
        except Exception:
            prev = {}

    beats = [int(b) for b in prev.get("beats", []) if isinstance(b, (int, float)) and int(b) > now - 86400]
    if mapped == "running":
        beats.append(now)
    beats = beats[-24:]

    resolved_tool = tool_name or prev.get("tool") or "mcp"
    explicit_role = role or prev.get("role", "")
    resolved_agent_type = explicit_role or prev.get("agent_type", "") or (sub_id if sub_id else "")
    resolved_name = name[:160] if name is not None else prev.get("name", "")
    resolved_harness = harness[:80] if harness is not None else (harness_val[:80] if harness_val else prev.get("harness", ""))
    resolved_model = model[:80] if model is not None else (os.environ.get("AGENTPAD_MODEL", "")[:80] or prev.get("model", ""))
    resolved_task = task[:160] if task is not None else (os.environ.get("AGENTPAD_TASK", "")[:160] or prev.get("task", ""))
    resolved_step = step[:80] if step is not None else (os.environ.get("AGENTPAD_STEP", "")[:80] or prev.get("step", ""))
    resolved_detail = detail[:160] if detail is not None else (prev.get("detail", "") if prev.get("state") == mapped else "")
    resolved_ttl = parse_duration(ttl, 0) if ttl is not None else int(prev.get("ttl") or 0)
    resolved_open = open_target[:2048] if open_target is not None else prev.get("open", "")
    resolved_sticky = bool(sticky) if sticky is not None else bool(prev.get("sticky", False))
    resolved_level = (str(level).lower() if level is not None else prev.get("alert_level", ""))
    keep_stop = mapped in ("running", "needs_you") and bool(prev.get("stop_requested", False))

    tty, pid = detect_tty_and_pid()
    rec = {
        "tool": resolved_tool,
        "kind": "subagent" if sub_id else "session",
        "session": session,
        "agent_id": aid,
        "parent_id": parent,
        "agent": sub_id,
        "role": explicit_role,
        "agent_type": resolved_agent_type,
        "name": resolved_name,
        "harness": resolved_harness,
        "model": resolved_model,
        "task": resolved_task,
        "step": resolved_step,
        "project": proj or prev.get("project", ""),
        "cwd": cwd,
        "state": mapped,
        "event": "MCP",
        "detail": resolved_detail,
        "tty": tty or prev.get("tty", ""),
        "pid": pid or prev.get("pid", 0),
        "ts": now,
        "since": prev.get("since", now) if prev.get("state") == mapped else now,
        "beats": beats,
        "stop_requested": keep_stop,
        "stop_requested_at": int(prev.get("stop_requested_at") or 0) if keep_stop else 0,
    }
    if resolved_ttl > 0:
        rec["ttl"] = resolved_ttl
    if resolved_open:
        rec["open"] = resolved_open
    if resolved_sticky:
        rec["sticky"] = True
        rec["alert_level"] = resolved_level or ("amber" if mapped == "needs_you" else "red")
        if sticky is True:
            rec["acknowledged"] = False
            rec["acknowledged_at"] = 0
            rec["acknowledged_by"] = ""
        else:
            rec["acknowledged"] = bool(prev.get("acknowledged", False))
            rec["acknowledged_at"] = int(prev.get("acknowledged_at") or 0)
            rec["acknowledged_by"] = prev.get("acknowledged_by", "")

    if progress is not None:
        rec["progress"] = max(0, min(100, int(progress)))
    elif mapped == "running" and "progress" in prev:
        rec["progress"] = prev["progress"]

    atomic_write(slot_file, rec)
    steering = read_steering()
    return {
        "ok": True,
        "key": key,
        "state": mapped,
        "progress": rec.get("progress"),
        "paused": steering["paused"],
        "stop_requested": keep_stop,
    }


def post_alert(
    message: str,
    level: str = "red",
    sticky: bool = True,
    name: str | None = None,
    agent_id: str = "",
    open_target: str | None = None,
    tool: str = "",
) -> dict:
    norm_level = "amber" if str(level or "").strip().lower() in ("amber", "warn", "warning", "yellow") else "red"
    aid = agent_id or (f"alert-{sanitize_key(name)}" if name else f"alert-{sanitize_key(message[:28])}")
    res = update_slot(
        state="alert",
        detail=message,
        agent_id=aid,
        name=name or "ALERT",
        tool=tool or "alert",
        open_target=open_target,
        sticky=sticky,
        level=norm_level,
    )
    res["agent_id"] = aid
    res["sticky"] = bool(sticky)
    res["level"] = norm_level
    res["acknowledged"] = False
    return res


def update_meter(
    name: str,
    value: float = 0,
    max_val: float = 100,
    warn: float | None = None,
    unit: str = "",
    clear: bool = False,
) -> dict:
    clean_name = (name or "").strip()[:80]
    if not clean_name:
        raise ValueError("meter name is required")
    key = sanitize_key(clean_name)
    m_file = METERS_DIR / f"{key}.json"
    if clear:
        m_file.unlink(missing_ok=True)
        return {"ok": True, "name": clean_name, "cleared": True}

    val_f = float(value)
    max_f = float(max_val) if float(max_val) > 0 else 100.0
    warn_f = float(warn) if warn is not None else -1.0
    now = int(time.time())
    rec = {
        "name": clean_name,
        "value": val_f,
        "max": max_f,
        "warn": warn_f,
        "unit": (unit or "").strip()[:16],
        "ts": now,
    }
    atomic_write(m_file, rec)
    is_warn = (warn_f > 0 and val_f >= warn_f) or (warn_f <= 0 and max_f > 0 and val_f >= max_f * 0.85)
    return {
        "ok": True,
        "key": key,
        "name": clean_name,
        "value": val_f,
        "max": max_f,
        "warn": warn_f if warn_f > 0 else None,
        "unit": rec["unit"],
        "warning": is_warn,
    }


def list_meters() -> list[dict]:
    out = []
    if METERS_DIR.exists():
        now = int(time.time())
        for f in sorted(METERS_DIR.glob("*.json")):
            try:
                d = json.loads(f.read_text(encoding="utf-8"))
                ts = int(d.get("ts") or 0)
                if ts > 0 and (now - ts) > 86400:
                    f.unlink(missing_ok=True)
                    continue
                val_f = float(d.get("value", 0))
                max_f = float(d.get("max", 100) or 100)
                warn_f = float(d.get("warn", -1))
                d["warning"] = (warn_f > 0 and val_f >= warn_f) or (warn_f <= 0 and max_f > 0 and val_f >= max_f * 0.85)
                out.append(d)
            except Exception:
                pass
    return out


def normalize_answer(ans: dict) -> dict:
    out = dict(ans)
    via = str(out.get("via") or "")
    answered_by = str(out.get("answered_by") or "")
    if not answered_by:
        if out.get("cancelled") and out.get("reason") == "timeout":
            answered_by = "timeout"
        elif via == "timeout":
            answered_by = "timeout"
        elif via == "recommended_key":
            answered_by = "quick_reply"
        elif via == "dialpad":
            answered_by = "dialpad"
        elif out.get("cancelled"):
            answered_by = "terminal"
        else:
            answered_by = "key"
    out["answered_by"] = answered_by
    out["human"] = bool(out["human"]) if isinstance(out.get("human"), bool) else (answered_by != "timeout")
    out["pending"] = False
    return out


def resolve_option_index(choice, norm_opts: list[dict]) -> int:
    if isinstance(choice, int):
        return choice if 0 <= choice < len(norm_opts) else -1
    if isinstance(choice, str):
        s = choice.strip()
        if not s:
            return -1
        if s.isdigit():
            idx = int(s)
            return idx if 0 <= idx < len(norm_opts) else -1
        sl = s.lower()
        for idx, opt in enumerate(norm_opts):
            if opt["label"].lower() == sl:
                return idx
    return -1


def materialize_timeout_answer(q: dict, now: int) -> dict:
    opts = q.get("options") or []
    def_idx = q.get("default_index", -1)
    if not isinstance(def_idx, int) or def_idx < 0 or def_idx >= len(opts):
        def_idx = -1
    has_default = def_idx >= 0
    chosen = opts[def_idx] if has_default else None
    label = chosen.get("label", "") if isinstance(chosen, dict) else (str(chosen) if chosen else "")
    is_rec = bool(chosen.get("recommended", False)) if isinstance(chosen, dict) else False
    return {
        "id": q.get("id", ""),
        "session": q.get("session", ""),
        "selected_index": def_idx if has_default else -1,
        "selected_option": label if has_default else "",
        "recommended": is_rec,
        "cancelled": not has_default,
        "expired": True,
        "reason": "timeout_default" if has_default else "timeout",
        "via": "timeout",
        "answered_by": "timeout",
        "human": False,
        "pending": False,
        "ts": now,
    }


def sweep_old_answers(now: int) -> None:
    if not ANSWERS_DIR.exists():
        return
    for f in ANSWERS_DIR.glob("*.json"):
        try:
            if (now - int(f.stat().st_mtime)) > 7200:
                f.unlink(missing_ok=True)
        except Exception:
            pass


def check_answer(question_id: str, wait: bool = False, timeout_seconds: int | str = 30) -> dict:
    safe_id = sanitize_key((question_id or "").strip())
    if not safe_id:
        raise ValueError("question id is required")

    now = int(time.time())
    sweep_old_answers(now)
    a_file = ANSWERS_DIR / f"{safe_id}.json"
    q_file = QUESTIONS_DIR / f"{safe_id}.json"

    def try_once() -> dict | None:
        if a_file.exists():
            try:
                ans = json.loads(a_file.read_text(encoding="utf-8"))
                q_file.unlink(missing_ok=True)
                return normalize_answer(ans)
            except Exception:
                pass
        if q_file.exists():
            try:
                q = json.loads(q_file.read_text(encoding="utf-8"))
                cur = int(time.time())
                exp = int(q.get("expires") or 0)
                if exp > 0 and cur >= exp:
                    ans = materialize_timeout_answer(q, cur)
                    atomic_write(a_file, ans)
                    q_file.unlink(missing_ok=True)
                    return ans
                return None
            except Exception:
                return None
        return {"id": safe_id, "pending": False, "cancelled": True, "reason": "not_found", "answered_by": "timeout", "human": False}

    res = try_once()
    if res is not None:
        return res

    if not wait:
        exp = 0
        try:
            exp = int(json.loads(q_file.read_text(encoding="utf-8")).get("expires") or 0)
        except Exception:
            pass
        return {"id": safe_id, "pending": True, "expires": exp}

    wait_sec = max(1, min(3600, parse_duration(timeout_seconds, 30)))
    deadline = time.monotonic() + wait_sec
    while time.monotonic() < deadline:
        res = try_once()
        if res is not None:
            return res
        time.sleep(0.12)

    exp = 0
    try:
        if q_file.exists():
            exp = int(json.loads(q_file.read_text(encoding="utf-8")).get("expires") or 0)
    except Exception:
        pass
    return {"id": safe_id, "pending": True, "expires": exp}


def ask_keypad(
    question: str,
    options: list,
    recommended=None,
    default=None,
    project: str = "",
    tool: str = "",
    timeout_seconds: int | str = 300,
    is_async: bool = False,
) -> dict:
    if not options or len(options) < 2:
        raise ValueError("options must contain between 2 and 7 choices")

    norm_opts = []
    rec_idx = recommended if isinstance(recommended, int) else -1
    rec_str = recommended.strip().lower() if isinstance(recommended, str) else ""

    for idx, item in enumerate(options[:7]):
        if isinstance(item, str):
            label = item.strip()
            detail = ""
            is_rec = (idx == rec_idx) or (bool(rec_str) and label.lower() == rec_str)
        elif isinstance(item, dict):
            label = str(item.get("label") or item.get("title") or "").strip()
            detail = str(item.get("detail") or "").strip()
            is_rec = bool(item.get("recommended")) or (idx == rec_idx)
        else:
            continue

        if label.lower().startswith("(recommended)"):
            is_rec = True
            label = label[len("(recommended)"):].strip()
        if label:
            norm_opts.append({"label": label, "detail": detail, "recommended": is_rec})

    if len(norm_opts) < 2:
        raise ValueError("At least 2 non-empty options are required")

    default_idx = resolve_option_index(default, norm_opts)
    cwd = os.getcwd()
    cwd_path = Path(cwd)
    safe_folder = "question" if cwd_path == Path.home() else (cwd_path.name or "question")
    tool_name = tool or os.environ.get("AGENTPAD_TOOL") or "mcp"
    proj = project or os.environ.get("AGENTPAD_NAME") or safe_folder
    tty, pid = detect_tty_and_pid()
    now = int(time.time())
    timeout = max(1, min(86400, parse_duration(timeout_seconds, 300)))
    qid = f"q-{now}-{uuid.uuid4().hex[:8]}"

    q_file = QUESTIONS_DIR / f"{qid}.json"
    a_file = ANSWERS_DIR / f"{qid}.json"
    a_file.unlink(missing_ok=True)

    q_payload = {
        "id": qid,
        "session": f"{tool_name}-{proj}",
        "tool": tool_name,
        "project": proj,
        "question": question.strip(),
        "options": norm_opts,
        "default_index": default_idx,
        "tty": tty,
        "pid": 0 if is_async else pid,
        "ts": now,
        "expires": now + timeout,
    }
    atomic_write(q_file, q_payload)

    if is_async:
        return {
            "id": qid,
            "pending": True,
            "async": True,
            "expires": now + timeout,
            "default_index": default_idx if default_idx >= 0 else None,
        }

    deadline = time.monotonic() + timeout
    try:
        while time.monotonic() < deadline:
            if a_file.exists():
                try:
                    ans = json.loads(a_file.read_text(encoding="utf-8"))
                    a_file.unlink(missing_ok=True)
                    q_file.unlink(missing_ok=True)
                    return normalize_answer(ans)
                except Exception:
                    pass
            time.sleep(0.12)
    finally:
        q_file.unlink(missing_ok=True)

    return materialize_timeout_answer(q_payload, int(time.time()))


def format_agent_entry(rec: dict, now: int) -> dict:
    is_sub = bool(rec.get("parent_id")) or rec.get("kind") == "subagent"
    parent_id = rec.get("parent_id") or (rec.get("session", "") if is_sub else "")
    agent_id = rec.get("agent_id") or (rec.get("agent", "") if is_sub else rec.get("session", ""))
    explicit_role = rec.get("role") or ""
    role = explicit_role or (rec.get("agent_type", "") if is_sub else "")
    explicit_name = rec.get("name") or ""
    display_name = (
        explicit_name
        or (explicit_role if is_sub else "")
        or rec.get("detail")
        or (role if is_sub else "")
        or rec.get("project")
        or agent_id
    )
    stale = is_stale_record(rec, now)
    out = dict(rec)
    out["agent_id"] = agent_id
    out["parent_id"] = parent_id
    out["role"] = role
    out["name"] = display_name
    out["harness"] = rec.get("harness") or ""
    out["model"] = rec.get("model") or ""
    out["task"] = rec.get("task") or ""
    out["step"] = rec.get("step") or ""
    out["open"] = rec.get("open") or ""
    out["stop_requested"] = bool(rec.get("stop_requested", False))
    out["sticky"] = bool(rec.get("sticky", False))
    out["acknowledged"] = bool(rec.get("acknowledged", False))
    out["stale"] = stale
    if stale:
        out["state"] = "stale"
    return out


def stale_overdue_seconds(rec: dict, now: int) -> int:
    if rec.get("sticky"):
        return 0
    st = rec.get("state", "idle")
    if st == "stale" or rec.get("stale") is True:
        anchor = int(rec.get("ts") or rec.get("since") or 0)
        return max(0, now - anchor) if anchor > 0 else 0
    if st not in ("running", "needs_you"):
        return 0
    ttl = int(rec.get("ttl") or 0)
    threshold = ttl if ttl > 0 else STALE_BEAT_SECONDS
    beats = [int(b) for b in rec.get("beats", []) if isinstance(b, (int, float))]
    age = (now - max(beats)) if beats else (now - int(rec.get("ts") or rec.get("since") or now))
    return max(0, age - threshold) if age >= threshold else 0


def list_agents(now: int | None = None) -> dict:
    cur = int(time.time()) if now is None else int(now)
    raw_records = []
    if SLOTS_DIR.exists():
        for f in sorted(SLOTS_DIR.glob("*.json")):
            try:
                rec = json.loads(f.read_text(encoding="utf-8"))
                if not rec.get("sticky"):
                    if rec.get("cwd_exists") is True and rec.get("cwd") and not Path(str(rec["cwd"])).is_dir():
                        f.unlink(missing_ok=True)
                        continue
                    if is_stale_record(rec, cur) and stale_overdue_seconds(rec, cur) > STALE_GRACE_SECONDS:
                        f.unlink(missing_ok=True)
                        continue
                raw_records.append(rec)
            except Exception:
                pass

    parents = []
    parent_index: dict[str, dict] = {}
    subagents = []

    for r in raw_records:
        entry = format_agent_entry(r, cur)
        if entry["parent_id"]:
            subagents.append(entry)
        else:
            entry["subagents"] = []
            parents.append(entry)
            for k in (entry.get("agent_id"), entry.get("session"), sanitize_key(entry.get("session") or "")):
                if k:
                    parent_index[k] = entry

    for sub in subagents:
        pid = sub["parent_id"]
        target = parent_index.get(pid) or parent_index.get(sanitize_key(pid))
        if target is None:
            target = {
                "agent_id": pid,
                "session": pid,
                "parent_id": "",
                "kind": "session",
                "role": "",
                "name": pid,
                "harness": "",
                "model": "",
                "task": "",
                "step": "",
                "open": "",
                "stop_requested": False,
                "sticky": False,
                "acknowledged": False,
                "state": "running",
                "stale": False,
                "detail": "",
                "beats": [],
                "subagents": [],
            }
            parents.append(target)
            parent_index[pid] = target
            parent_index[sanitize_key(pid)] = target
        target["subagents"].append(sub)

    questions = []
    if QUESTIONS_DIR.exists():
        for f in sorted(QUESTIONS_DIR.glob("*.json")):
            try:
                questions.append(json.loads(f.read_text(encoding="utf-8")))
            except Exception:
                pass
    steering = read_steering()
    return {
        "agents": parents,
        "pending_questions": questions,
        "meters": steering["meters"],
        "steering": steering,
    }


TOOLS = [
    {
        "name": "agentpad_ask",
        "description": "Show a multiple-choice question (options A to G) on the Logitech MX Creative Keypad. Blocks until pressed by default, or returns an id right away when async=true (check with agentpad_answer). Every answer includes answered_by ('key' | 'quick_reply' | 'dialpad' | 'terminal' | 'timeout') and human (true/false).",
        "inputSchema": {
            "type": "object",
            "properties": {
                "question": {"type": "string", "description": "Concise question shown on Key 1 (e.g. 'Auth token storage?')"},
                "options": {
                    "type": "array",
                    "minItems": 2,
                    "maxItems": 7,
                    "items": {"type": "string"},
                    "description": "2 to 7 short option labels mapped to Keys 2..8 (A..G)",
                },
                "recommended": {
                    "type": ["integer", "string"],
                    "description": "Optional 0-based index (or exact label) of the recommended choice to highlight with ★ REC",
                },
                "default": {
                    "type": ["integer", "string"],
                    "description": "Optional 0-based index (or exact label) selected automatically on timeout (marked answered_by='timeout', human=false)",
                },
                "async": {
                    "type": "boolean",
                    "default": False,
                    "description": "When true, returns {'id': ..., 'pending': true} immediately so work can continue; check later with agentpad_answer",
                },
                "project": {"type": "string", "description": "Optional project title shown on the question card"},
                "tool": {"type": "string", "description": "Optional tool name for the badge (e.g. claude, agy, codex, cursor)"},
                "timeout_seconds": {
                    "type": ["integer", "string"],
                    "default": 300,
                    "description": "Seconds or duration (e.g. 300, '15m') before timing out",
                },
            },
            "required": ["question", "options"],
        },
    },
    {
        "name": "agentpad_answer",
        "description": "Check or wait for the answer to an async agentpad_ask question by id. Returns pending=true while waiting, or the chosen option with answered_by ('key' | 'quick_reply' | 'dialpad' | 'terminal' | 'timeout') and human (true/false).",
        "inputSchema": {
            "type": "object",
            "properties": {
                "id": {"type": "string", "description": "Question ID returned by agentpad_ask(async=true)"},
                "wait": {"type": "boolean", "default": False, "description": "When true, block up to wait_seconds for an answer"},
                "wait_seconds": {"type": ["integer", "string"], "default": 30, "description": "Max seconds to wait when wait=true"},
            },
            "required": ["id"],
        },
    },
    {
        "name": "agentpad_confirm",
        "description": "Ask a quick 1-tap Approve / Reject question on the MX Creative Keypad (Approve highlighted as ★ REC by default). Response includes approved, answered_by, and human.",
        "inputSchema": {
            "type": "object",
            "properties": {
                "question": {"type": "string", "description": "Short confirmation prompt (e.g. 'Drop legacy users_old table?')"},
                "approve_label": {"type": "string", "default": "Approve"},
                "reject_label": {"type": "string", "default": "Reject"},
                "recommend_approve": {"type": "boolean", "default": True},
                "timeout_seconds": {"type": ["integer", "string"], "default": 300},
            },
            "required": ["question"],
        },
    },
    {
        "name": "agentpad_status",
        "description": "Update this agent's (or a helper sub-agent's) live key on the MX Creative Keypad. Returns paused and stop_requested flags so the agent can pause or gracefully stop between steps.",
        "inputSchema": {
            "type": "object",
            "properties": {
                "state": {"type": "string", "enum": ["working", "wait", "done", "error", "end"]},
                "name": {"type": "string", "description": "Optional display label for this agent (e.g. 'design-eval 5615'); falls back to detail if omitted"},
                "harness": {"type": "string", "description": "Optional agent harness name (e.g. 'codex', 'claude', 'agy')"},
                "model": {"type": "string", "description": "Optional model identifier (e.g. 'gpt-6.2-sol')"},
                "task": {"type": "string", "description": "Optional task identifier or title being worked on"},
                "step": {"type": "string", "description": "Optional short step name within the task (e.g. 'design_eval', 'review')"},
                "detail": {"type": "string", "description": "Short current action, question, or completion summary"},
                "progress": {"type": "integer", "minimum": 0, "maximum": 100, "description": "Optional percentage progress bar (0 to 100)"},
                "ttl": {"type": ["integer", "string"], "description": "Optional dead-man heartbeat timeout (e.g. 600 or '10m'); key marks stale if unrefreshed"},
                "open": {"type": "string", "description": "Optional http(s) URL or local log file path opened when the user presses this key"},
                "sticky": {"type": "boolean", "description": "When true on error/wait, keeps the key on the pad until acknowledged by a physical press"},
                "agent_id": {"type": "string", "description": "Optional stable agent identifier"},
                "parent_id": {"type": "string", "description": "Optional parent session ID when reporting a sub-agent"},
                "role": {"type": "string", "description": "Optional sub-agent role title (e.g. 'reviewer')"},
                "project": {"type": "string"},
                "tool": {"type": "string"},
            },
            "required": ["state"],
        },
    },
    {
        "name": "agentpad_alert",
        "description": "Post a sticky red or amber incident alert on the keypad that stays visible until the user physically taps the key (setting acknowledged=true in agentpad_list_agents).",
        "inputSchema": {
            "type": "object",
            "properties": {
                "message": {"type": "string", "description": "Short incident message (e.g. 'main is broken (#5615)')"},
                "level": {"type": "string", "enum": ["red", "amber"], "default": "red"},
                "sticky": {"type": "boolean", "default": True},
                "name": {"type": "string", "description": "Optional alert card header (default 'ALERT')"},
                "agent_id": {"type": "string", "description": "Optional stable alert ID to check acknowledged state later"},
                "open": {"type": "string", "description": "Optional http(s) URL or log file opened when the user presses the alert key"},
            },
            "required": ["message"],
        },
    },
    {
        "name": "agentpad_meter",
        "description": "Report a quota or spend gauge (e.g. name='claude-quota', value=82, max=100, warn=80 or name='aws-today', value=46, max=200, unit='$') displayed on Page 3 model pool & gauge tiles.",
        "inputSchema": {
            "type": "object",
            "properties": {
                "name": {"type": "string", "description": "Meter identifier (pool prefixes claude*, codex*, agy*, deepseek* attach to that pool's key)"},
                "value": {"type": "number", "description": "Current gauge reading"},
                "max": {"type": "number", "default": 100, "description": "Maximum gauge scale"},
                "warn": {"type": "number", "description": "Optional warning threshold"},
                "unit": {"type": "string", "description": "Optional unit symbol such as '$' or '%'"},
                "clear": {"type": "boolean", "default": False, "description": "Set true to remove this meter"},
            },
            "required": ["name"],
        },
    },
    {
        "name": "agentpad_get_steering",
        "description": "Read physical Keypad/Dialpad steering settings: autonomy 'mode', reasoning 'effort', global 'paused' flag, model 'pools' (claude/codex/agy/deepseek: on | low | off), and active quota/spend 'meters'.",
        "inputSchema": {"type": "object", "properties": {}},
    },
    {
        "name": "agentpad_list_agents",
        "description": "List all active coding agent sessions (with nested sub-agents, stale detection, stop_requested, and sticky alert acknowledged flags), pending keypad questions, meters, and steering settings.",
        "inputSchema": {"type": "object", "properties": {}},
    },
]

RESOURCES = [
    {
        "uri": "agentpad://steering",
        "name": "AgentPad Dialpad & Pool Steering",
        "description": "Current physical autonomy mode, effort depth, pause state, model pools, and quota meters",
        "mimeType": "application/json",
    },
    {
        "uri": "agentpad://board",
        "name": "AgentPad Live Board State",
        "description": "Active agent slots, nested sub-agents, alerts, meters, and pending keypad questions",
        "mimeType": "application/json",
    },
    {
        "uri": "agentpad://instructions",
        "name": "AgentPad Harness & CLI/Keypad Instructions",
        "description": "Instructions for agent harnesses on steering, model pools, status/sub-agents, async questions, alerts, and meters",
        "mimeType": "text/markdown",
    },
]

PROMPTS = [
    {
        "name": "agentpad-harness",
        "description": "System instructions for using the AgentPad physical keypad, dialpad steering, model pools, and CLI/MCP tools",
        "arguments": [
            {
                "name": "harness",
                "description": "Optional agent harness name (e.g. codex, claude, agy, cursor)",
                "required": False,
            }
        ],
    }
]


def handle_call(name: str, args: dict) -> dict:
    if name == "agentpad_ask":
        res = ask_keypad(
            question=args["question"],
            options=args["options"],
            recommended=args.get("recommended"),
            default=args.get("default"),
            project=args.get("project", ""),
            tool=args.get("tool", ""),
            timeout_seconds=args.get("timeout_seconds", 300),
            is_async=bool(args.get("async", False)),
        )
        return {"content": [{"type": "text", "text": json.dumps(res)}]}

    if name == "agentpad_answer":
        res = check_answer(
            question_id=args["id"],
            wait=bool(args.get("wait", False)),
            timeout_seconds=args.get("wait_seconds", 30),
        )
        return {"content": [{"type": "text", "text": json.dumps(res)}]}

    if name == "agentpad_confirm":
        approve = args.get("approve_label") or "Approve"
        reject = args.get("reject_label") or "Reject"
        rec = 0 if args.get("recommend_approve", True) else 1
        res = ask_keypad(
            question=args["question"],
            options=[approve, reject],
            recommended=rec,
            timeout_seconds=args.get("timeout_seconds", 300),
        )
        res["approved"] = (not res.get("cancelled")) and res.get("selected_index") == 0 and bool(res.get("human"))
        return {"content": [{"type": "text", "text": json.dumps(res)}]}

    if name == "agentpad_status":
        res = update_slot(
            state=args["state"],
            detail=args.get("detail"),
            progress=args.get("progress"),
            agent_id=args.get("agent_id", ""),
            parent_id=args.get("parent_id", ""),
            role=args.get("role", ""),
            project=args.get("project", ""),
            tool=args.get("tool", ""),
            name=args.get("name"),
            harness=args.get("harness"),
            model=args.get("model"),
            task=args.get("task"),
            step=args.get("step"),
            ttl=args.get("ttl"),
            open_target=args.get("open"),
            sticky=args.get("sticky"),
        )
        return {"content": [{"type": "text", "text": json.dumps(res)}]}

    if name == "agentpad_alert":
        res = post_alert(
            message=args["message"],
            level=args.get("level", "red"),
            sticky=bool(args.get("sticky", True)),
            name=args.get("name"),
            agent_id=args.get("agent_id", ""),
            open_target=args.get("open"),
        )
        return {"content": [{"type": "text", "text": json.dumps(res)}]}

    if name == "agentpad_meter":
        res = update_meter(
            name=args["name"],
            value=args.get("value", 0),
            max_val=args.get("max", 100),
            warn=args.get("warn"),
            unit=args.get("unit", ""),
            clear=bool(args.get("clear", False)),
        )
        return {"content": [{"type": "text", "text": json.dumps(res)}]}

    if name == "agentpad_get_steering":
        return {"content": [{"type": "text", "text": json.dumps(read_steering())}]}

    if name == "agentpad_list_agents":
        return {"content": [{"type": "text", "text": json.dumps(list_agents())}]}

    raise ValueError(f"Unknown tool: {name}")


def handle_request(msg: dict) -> dict | None:
    method = msg.get("method", "")
    req_id = msg.get("id")
    params = msg.get("params") or {}

    if req_id is None:
        return None  # JSON-RPC notification

    try:
        if method == "initialize":
            proto = params.get("protocolVersion") or "2024-11-05"
            result = {
                "protocolVersion": proto,
                "capabilities": {"tools": {}, "resources": {}, "prompts": {}},
                "serverInfo": {"name": "agentpad", "version": "0.2.1"},
                "instructions": HARNESS_INSTRUCTIONS,
            }
        elif method == "ping":
            result = {}
        elif method == "tools/list":
            result = {"tools": TOOLS}
        elif method == "tools/call":
            result = handle_call(params.get("name", ""), params.get("arguments") or {})
        elif method == "resources/list":
            result = {"resources": RESOURCES}
        elif method == "resources/read":
            uri = params.get("uri", "")
            if uri == "agentpad://instructions":
                result = {"contents": [{"uri": uri, "mimeType": "text/markdown", "text": HARNESS_INSTRUCTIONS}]}
            else:
                data = read_steering() if uri == "agentpad://steering" else list_agents()
                result = {"contents": [{"uri": uri, "mimeType": "application/json", "text": json.dumps(data)}]}
        elif method == "prompts/list":
            result = {"prompts": PROMPTS}
        elif method == "prompts/get":
            p_args = params.get("arguments") or {}
            text = build_harness_instructions(str(p_args.get("harness") or ""))
            result = {
                "description": "AgentPad keypad, steering, and CLI/MCP harness instructions",
                "messages": [{"role": "user", "content": {"type": "text", "text": text}}],
            }
        else:
            return {"jsonrpc": "2.0", "id": req_id, "error": {"code": -32601, "message": f"Method not found: {method}"}}

        return {"jsonrpc": "2.0", "id": req_id, "result": result}
    except Exception as exc:
        return {
            "jsonrpc": "2.0",
            "id": req_id,
            "result": {"content": [{"type": "text", "text": f"Error: {exc}"}], "isError": True},
        }


def main() -> None:
    # Supports both newline-delimited JSON-RPC (modern MCP stdio) and Content-Length headers.
    stdin = sys.stdin.buffer
    stdout = sys.stdout.buffer
    while True:
        line = stdin.readline()
        if not line:
            break
        stripped = line.strip()
        if not stripped:
            continue

        use_headers = False
        if stripped.lower().startswith(b"content-length:"):
            use_headers = True
            length = int(stripped.split(b":", 1)[1].strip())
            while True:
                hdr = stdin.readline()
                if not hdr or hdr in (b"\r\n", b"\n"):
                    break
            body = stdin.read(length)
        else:
            body = stripped

        try:
            msg = json.loads(body.decode("utf-8"))
        except Exception:
            continue

        resp = handle_request(msg)
        if resp is not None:
            out = json.dumps(resp, separators=(",", ":")).encode("utf-8")
            if use_headers:
                stdout.write(f"Content-Length: {len(out)}\r\n\r\n".encode("ascii") + out)
            else:
                stdout.write(out + b"\n")
            stdout.flush()


if __name__ == "__main__":
    if len(sys.argv) > 1 and sys.argv[1] == "--list-json":
        sys.stdout.write(json.dumps(list_agents()) + "\n")
    elif len(sys.argv) > 1 and sys.argv[1] == "--print-instructions":
        h_arg = sys.argv[2] if len(sys.argv) > 2 else ""
        sys.stdout.write(build_harness_instructions(h_arg) + "\n")
    else:
        main()
