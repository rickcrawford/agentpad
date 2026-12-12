# Agent Harness, CLI & Keypad Integration Guide

AgentPad connects any AI coding agent or multi-agent harness to a physical 9-key **Logitech MX Creative Keypad** and optional **MX Creative Dialpad**.

Claude Code, Codex CLI, Antigravity CLI (`agy`), Gemini CLI, and GitHub Copilot are wired up automatically by `install.sh` / `install.ps1` (or the keypad's **Setup Hooks+MCP** key). Any custom agent harness, orchestrator, Cursor/Cline/Aider session, or CI job can integrate in three ways:

1. **MCP Server (`agentpad mcp`) — zero-config harness discovery:** When connected over stdio MCP, `initialize` automatically returns `instructions` in `InitializeResult` (plus the `agentpad-harness` MCP prompt and `agentpad://instructions`, `agentpad://steering`, and `agentpad://board` resources), so MCP-aware harnesses learn the keypad protocol automatically.
2. **Instruction Block (`agentpad instructions`) — drop into `AGENTS.md` / `CLAUDE.md` / `.cursor/rules`:** Run `agentpad instructions --harness <name>` to generate a ready-to-paste markdown prompt block for any CLI-capable agent.
3. **Direct CLI / Hook / JSON files (`~/.agentboard/`):** Call `agentpad` from shell scripts or read/write `~/.agentboard/` JSON files atomically from Rust, Go, TypeScript, or Python harnesses.

---

## 1. Automatic MCP Setup (Recommended for MCP Harnesses)

Print setup snippets for Claude Code, Codex CLI, Antigravity, Cursor, Windsurf, or custom MCP clients:

```bash
agentpad mcp-config
```

Once connected, the harness gets eight tools (`agentpad_get_steering`, `agentpad_status`, `agentpad_ask`, `agentpad_answer`, `agentpad_confirm`, `agentpad_alert`, `agentpad_meter`, `agentpad_list_agents`), three resources (`agentpad://steering`, `agentpad://board`, `agentpad://instructions`), and automatic `InitializeResult.instructions`.

---

## 2. Drop-in Prompt Block for Any Agent Harness

Generate a tailored block at any time with:

```bash
agentpad instructions --harness codex   # or claude, agy, cursor, aider, etc.
```

Or paste this block into `AGENTS.md`, `CLAUDE.md`, `GEMINI.md`, `.cursor/rules`, `.clinerules`, `CONVENTIONS.md`, or your harness system prompt:

```markdown
## AgentPad keypad & CLI

A physical 9-key Logitech MX Creative Keypad (plus optional Dialpad) tracks your progress, model pools, and questions. Use `agentpad` (or the `agentpad` MCP tools if connected; if neither is installed, continue normally):

1. **Before dispatching tasks or sub-agents**, check physical steering, pause state, and open model pools:
   `agentpad mode`  -> JSON `{mode, effort, paused, pools: {claude, codex, agy, deepseek}}`
   - Respect `mode` (`plan` | `careful` | `standard` | `autopilot`) and `effort` (`fast` | `balanced` | `deep` | `max`).
   - Hold new dispatches while `paused` is `true`; skip pools set to `off`; conserve quota on `low`.

2. **Report live task, step, and sub-agent progress** (each `working` call sends a heartbeat):
   `agentpad working "<detail>" --name "<label>" --harness codex --model <model> --task <task> --step <step> [--progress 0..100] [--ttl 10m] [--open <http-url-or-log-file>]`
   - For sub-agents, group them under the parent key (tapping the parent opens a 9-key sub-agent drill-down view):
     `agentpad working "<detail>" --harness codex --parent <parent-id> --id <child-id> --role <role>`
     and report `done` or `error` with the same `--parent`, `--id`, and `--role` when the sub-agent finishes.
   - Between steps, check `agentpad check` -> `{paused, stop_requested}`. If `stop_requested` is `true`, finish the current atomic step cleanly and stop.

3. **Ask questions on the physical A-G keys** (never answer your own question or write to `~/.agentboard/answers`):
   - Blocking: `agentpad ask "<short question>" "<Option A>" "<Option B>" --recommended 0 --tool codex --json`
   - Non-blocking with safe timeout fallback:
     `QID=$(agentpad ask "<question>" "<Opt A>" "<Opt B>" --recommended 0 --default 0 --timeout 15m --async --tool codex)`
     `agentpad answer "$QID" --json`  (exit `10` while `pending: true`; exit `0` when resolved)
   - Every JSON answer includes `answered_by` (`key` | `quick_reply` | `dialpad` | `terminal` | `timeout`) and `human` (`true`/`false`). Require `human == true` whenever a real person's approval is needed.
   - Quick sign-off: `agentpad confirm "<short question>" --tool codex` (exit `0` approved, `1` rejected).

4. **Finish, sticky alerts, and quota/spend gauges**:
   - Free-form input wait: `agentpad wait "<short prompt>" --tool codex`
   - Done / error: `agentpad done "<one-line summary>" --tool codex` or `agentpad error "<short reason>" --tool codex`
   - Sticky incident (stays on pad until user taps key -> `acknowledged: true`):
     `agentpad alert "<incident>" --level red --sticky [--open <url-or-log>]`
   - Quota or spend gauge on Page 3:
     `agentpad meter <name> <value> --max <max> [--warn <warn>] [--unit '$']`
   - Inspect board state as JSON: `agentpad list --json`
```

---

## 3. How Keypad & Dialpad Actions Map to Harness State

Understanding what the physical hardware reads and writes lets an orchestrator treat the keypad as a real-time human control surface:

| Hardware Page / Control | What the human sees & presses | How the harness reads or triggers it |
|---|---|---|
| **Page 1: Live 9-Key Board** | Each top-level agent occupies 1 sticky LCD key showing `name` (fallback `detail`), `harness · model`, `task · step`, elapsed time (`18m`, `wait 4m`), campfire heat (`beats`), `0..100%` bar, and sub-agent badge (`3 sub · 1 wait`). Pressing focuses the terminal tab or opens `--open`. | `agentpad working / wait / done / error / end` or `agentpad_status`. |
| **Page 1: Sub-agent Drill-down** | Tapping a parent key with multiple active sub-agents opens a dedicated 9-key view: **Key 1** (`← back`) is the parent; **Keys 2–9** show each child sub-agent's role, step, elapsed time, and live state. | Pass `--parent <parent-id> --id <child-id> --role <role>` (or `parent_id` + `agent_id` + `role` in MCP). |
| **Page 1: Question Deck (`A–G`)** | **Key 1** shows the question; **Keys 2–8** map options `A..G` (`REC` badge on recommended); **Key 9** selects *Type in terminal*. Timed-out defaults briefly show an `EXPIRED` card with the fallback chosen. | `agentpad ask` / `agentpad answer` / `agentpad confirm` (or `agentpad_ask` / `agentpad_answer` / `agentpad_confirm`). |
| **Page 1: Stale & Sticky Alerts** | Missing heartbeats past 10m (or `--ttl`) turn the key bronze (`stale`). Sticky alerts pulse red/amber (`ALERT`, `tap to ack`) until physically tapped. | `agentpad working --ttl 10m`; `agentpad alert "<msg>" --sticky`; read `stale` & `acknowledged` via `agentpad list --json` or `agentpad_list_agents`. |
| **Page 2: Steering & Quick Reply** | `Waiting`, `Accept REC` (`answered_by: "quick_reply"`), `Clear Done`, `Autonomy` (`plan` \| `careful` \| `standard` \| `autopilot`), `Effort` (`fast` \| `balanced` \| `deep` \| `max`), `Idle Cats`, `Motion`, `Hooks+MCP`. | Read `mode` & `effort` via `agentpad mode` or `agentpad_get_steering`. |
| **Page 3: Pools, Gauges & Stop** | `Claude`, `Codex`, `Antigravity`, and `DeepSeek` model pool keys (`ON` \| `LOW` \| `OFF` with embedded quota bars), `Gauge 1` & `Gauge 2`, `Dispatch` (`Active` / `Paused`), `Stop Agent` (arms graceful `stop_requested: true` -> `STOPPING`), and `Ack Alerts`. | Read `pools` & `paused` via `agentpad mode` / `agentpad_get_steering`; check `{paused, stop_requested}` via `agentpad check` or `agentpad_status`; post bars via `agentpad meter` / `agentpad_meter`. |
| **MX Creative Dialpad** | Main dial scrubs agents or choices `A..G`; roller adjusts `effort`, `mode`, or `fps`; corner buttons confirm (`answered_by: "dialpad"`) or accept `REC`. | Reflected automatically in `mode.json` and `answers/<id>.json`. |

---

## 4. Complete CLI Reference (`~/.agentboard/bin/agentpad`)

### Commands

```bash
# Lifecycle & heartbeats (silent, fast, safe in scripts/hooks)
agentpad working "scoring rubric" --name "design-eval 5615" --harness codex --model gpt-6.2-sol \
  --task 5615 --step design_eval --progress 60 --ttl 10m --open http://127.0.0.1:8765/tasks/5615
agentpad wait "approve schema change?"
agentpad done "all 46 tests pass"
agentpad error "rate limited"
agentpad end                                   # remove session (and its sub-agents) from pad

# Sub-agents (grouped under parent key; tap parent on pad to drill down)
agentpad working "auditing SQL" --harness codex --parent eval-5615 --id sec-1 --role security-reviewer
agentpad done "0 issues" --harness codex --parent eval-5615 --id sec-1 --role security-reviewer

# Wrap any long command (streams output untouched, sends 1 Hz activity beats, preserves exit code)
agentpad run --name "nightly" --tool ci -- make test

# Questions & confirmations (blocking or non-blocking --async)
agentpad ask "Cache backend?" "Redis" "In-Memory" --recommended 0 --json
QID=$(agentpad ask "Rollout?" "Canary" "Full" --recommended 0 --default 0 --timeout 15m --async)
agentpad answer "$QID" --json                  # exit 10 while pending, 0 when answered/defaulted
agentpad answer "$QID" --wait --timeout 30s --json
agentpad confirm "Run production migration?"   # exit 0 if human tapped Approve, 1 if Reject

# Sticky incident alerts & quota/spend gauges
agentpad alert "main is broken (#5615)" --level red --sticky --open https://github.com/org/repo/actions
agentpad meter claude-quota 82 --max 100 --warn 80
agentpad meter aws-today 46 --max 200 --unit '$'
agentpad meter aws-today 0 --clear

# Steering, pause, graceful stop checks & board inspection
agentpad mode                                  # prints {mode, effort, paused, pools}
agentpad mode careful --effort deep --pool codex=low --pool deepseek=off
agentpad pause                                 # sets paused=true in mode.json
agentpad resume                                # sets paused=false in mode.json
agentpad check                                 # prints {paused, stop_requested} for --id
agentpad list                                  # human-readable table of agents, sub-agents & meters
agentpad list --json                           # full JSON {agents, count, questions, meters, steering}
agentpad clear                                 # clears done/idle/non-sticky-error slots

# Harness bootstrapping & MCP server
agentpad instructions --harness codex          # print markdown instructions for AGENTS.md / prompts
agentpad mcp                                   # run stdio MCP server
agentpad mcp-config                            # print MCP config snippets
```

### Flags & Environment Variables

Setting environment variables once in the shell that spawns a worker keeps every subsequent CLI call terse:

| Flag | Environment Variable | Purpose |
|---|---|---|
| `--id <id>` | `AGENTPAD_ID` | Stable slot ID (default `<tool>-<folder>`). Reuse across calls for the same agent. |
| `--tool <name>` | `AGENTPAD_TOOL` | Badge color & letter (`claude`, `codex`, `agy`, `gemini`, `cursor`, `ci`). |
| `--name <label>` | `AGENTPAD_NAME` | Primary key title (falls back to `detail` / project folder). |
| `--harness <name>` | `AGENTPAD_HARNESS` | Harness identifier shown beside name (`codex`, `claude`, `agy`, `cursor`). |
| `--model <name>` | `AGENTPAD_MODEL` | Model identifier shown beside harness (`gpt-6.2-sol`, `claude-opus-4-6`). |
| `--task <task>` | `AGENTPAD_TASK` | Task ID or short name (`5615`). |
| `--step <step>` | `AGENTPAD_STEP` | Current step within the task (`design_eval`, `review`, `test`). |
| `--parent <id>` | `AGENTPAD_PARENT` | Parent session/agent ID; nests this worker as a sub-agent under that parent. |
| `--role <role>` | `AGENTPAD_ROLE` | Sub-agent role label (`reviewer`, `migrator`, `test-runner`). |
| `--progress <0..100>` | — | Draws a percentage progress bar alongside elapsed time (`18m · 64%`). |
| `--ttl <dur>` | — | Dead-man heartbeat timer (`600`, `10m`, `1h`); turns key `stale` if unrefreshed. |
| `--open <target>` | — | Validated `http(s)://` URL or absolute local text/log file opened on key press (`--open-log`, `--open-pr` aliases). |
| `--sticky` | — | Keeps an `error` or `alert` key on the pad until physically pressed (`acknowledged: true`). |
| `--recommended <idx\|label>` | — | Highlights option index (`0..6`) or label with a green `REC` badge in `ask`. |
| `--default <idx\|label>` | — | Safe fallback chosen automatically if `ask` expires (`answered_by: "timeout"`, `human: false`). |
| `--timeout <dur>` | — | Question expiry (`300`, `15m`, `1h`) or max wait time for `answer --wait`. |
| `--async` | — | Prints question `<id>` (or `{id, pending: true}` with `--json`) immediately without blocking. |
| `--json` | — | Emits machine-readable JSON on `ask`, `answer`, and `list`. |

### Exit Codes for `ask`, `answer`, and `confirm`

- `0`: Answered (or expired onto an explicit `--default`; always inspect `human` and `answered_by` in `--json` mode when human sign-off is required).
- `1`: `confirm` rejected, or `answer <id>` question ID not found.
- `10`: `answer <id>` is still waiting for the user (`{"pending": true}`).
- `124`: Timed out with no `--default` option.
- `130`: User pressed Key 9 (*Type in terminal*) to reply in the terminal instead of picking `A..G`.

---

## 5. Lifecycle Hook Scripts & Direct `~/.agentboard/` File Schemas

### Hook Adapter (`agent-status` / `agent-status.ps1`)

If your harness emits lifecycle JSON on stdin (matching Claude Code, Codex CLI, Antigravity, Gemini CLI, or GitHub Copilot events), pipe straight to the silent hook adapter (prints nothing to stdout, never blocks, always exits `0`):

```bash
# macOS / Linux:
~/.agentboard/bin/agent-status <toolname>

# Windows PowerShell:
powershell.exe -NoLogo -NoProfile -ExecutionPolicy Bypass -File "$HOME\.agentboard\bin\agent-status.ps1" <toolname>
```

### Direct JSON Schemas (`~/.agentboard/`)

All files under `~/.agentboard/` are written atomically (write `.tmp.<uuid>` in the same directory, then rename):

1. **Agent / Sub-agent Slot (`~/.agentboard/slots/<id>.json`)**:
   ```json
   {
     "tool": "codex",
     "kind": "session",
     "session": "eval-5615",
     "agent_id": "eval-5615",
     "parent_id": "",
     "role": "",
     "name": "design-eval 5615",
     "harness": "codex",
     "model": "gpt-6.2-sol",
     "task": "5615",
     "step": "design_eval",
     "state": "running",
     "detail": "scoring rubric",
     "progress": 60,
     "ttl": 600,
     "open": "http://127.0.0.1:8765/tasks/5615",
     "sticky": false,
     "acknowledged": false,
     "stop_requested": false,
     "ts": 1765040000,
     "since": 1765039900,
     "beats": [1765039990, 1765040000],
     "tty": "/dev/ttys004",
     "pid": 4242
   }
   ```
   - For sub-agents, set `"kind": "subagent"`, `"parent_id": "<parent-id>"`, `"session": "<parent-id>"`, `"agent_id": "<child-id>"`, and `"role": "<role>"`, and save as `<parent>--<child>.json`.
2. **Steering & Model Pools (`~/.agentboard/mode.json`)**:
   ```json
   {
     "mode": "standard",
     "effort": "balanced",
     "paused": false,
     "pools": { "claude": "on", "codex": "low", "agy": "on", "deepseek": "off" },
     "ts": 1765040000
   }
   ```
3. **Quota & Spend Meters (`~/.agentboard/meters/<name>.json`)**:
   ```json
   { "name": "claude-quota", "value": 82, "max": 100, "warn": 80, "unit": "%", "ts": 1765040000 }
   ```
   *(Names matching `claude*`, `codex*`, `agy*` / `antigravity*`, or `deepseek*` attach directly to that pool's key on Page 3; other meters populate `Gauge 1` and `Gauge 2`.)*
4. **Questions (`~/.agentboard/questions/<id>.json`) & Human Answers (`~/.agentboard/answers/<id>.json`)**:
   - Harnesses may write `questions/<id>.json` (or call `agentpad ask` / `agentpad_ask`), but **must never write to `answers/`**. Only a physical keypad/dialpad press (`human: true`, `answered_by: "key" | "quick_reply" | "dialpad" | "terminal"`) or expiry (`human: false`, `answered_by: "timeout"`) writes `answers/<id>.json`.
