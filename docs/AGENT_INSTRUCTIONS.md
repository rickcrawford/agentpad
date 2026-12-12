# Putting any agent on AgentPad

Claude Code, Codex, Antigravity CLI (`agy`), Gemini CLI, and GitHub Copilot are wired up automatically by `scripts/install.sh` (or `scripts/install.ps1` on Windows), using their own hooks. Anything else can report itself through the `agentpad` MCP server or the `agentpad` CLI: Cursor, Aider, Cline, Goose, your own agent harness, a CI job, or a long script.

There are three ways to hook a harness up.

## 1. Connect the MCP server (for harnesses that speak MCP)

If your harness supports stdio MCP, run `agentpad mcp-config` to print the snippet for your client:

```bash
agentpad mcp-config
```

When a harness connects to `agentpad mcp`, the `initialize` handshake returns usage instructions automatically (and exposes them at `agentpad://instructions` and via the `agentpad-harness` MCP prompt), so the model learns when to check `agentpad_get_steering`, how to report sub-agents, and how to ask questions on the keypad without extra prompt setup.

## 2. Paste instructions into the agent's prompt file

For CLI-driven agents, you can print a ready-to-paste block at any time:

```bash
agentpad instructions --harness codex   # or claude, agy, cursor, aider
```

Paste it into `AGENTS.md`, `CLAUDE.md`, `GEMINI.md`, `.cursor/rules`, `.clinerules`, `CONVENTIONS.md`, or your harness's system prompt:

```markdown
## Status keypad

I watch your progress on a 9-key status keypad and steer pools from it. Use `agentpad` (or the `agentpad` MCP tools if connected; if `agentpad` isn't installed, carry on without it):

- Before dispatching work or sub-agents, read my physical steering settings: `agentpad mode` returns `{mode, effort, paused, pools}`. Respect `mode` (`plan`, `careful`, `standard`, `autopilot`) and `effort` (`fast`, `balanced`, `deep`, `max`). Hold new dispatches while `paused` is `true`, skip any pool in `pools` (`claude`, `codex`, `agy`, `deepseek`) set to `off`, and conserve tokens on `low`.
- Report what you're working on (each call also counts as a heartbeat):
  `agentpad working "<detail>" --name "<label>" --harness codex --model <model> --task <task> --step <step>`
  Add `--progress 0..100` when measurable, `--ttl 10m` if a silent hang should turn the key stale, or `--open <url-or-log-file>` so pressing the key opens a PR, build page, or log file.
- Between steps, run `agentpad check` (`{paused, stop_requested}`). If `stop_requested` is `true`, finish the current step cleanly and stop.
- If you spawn sub-agents, nest them under your parent id:
  `agentpad working "<detail>" --harness codex --parent <parent-id> --id <child-id> --role <role>`
  and call `done` or `error` with the same `--parent`, `--id`, and `--role` when each one finishes.
- Put 2 to 7 way choices on the keypad instead of waiting in chat:
  `agentpad ask "<short question>" "<Option A>" "<Option B>" --recommended 0 --tool codex --json`
  If you can keep working while waiting, pass `--async --timeout 15m --default 0` (which prints `<id>`) and check `agentpad answer <id> --json` later (exit `10` while `pending: true`, `0` when answered). Check `human == true` (`answered_by` is `key`, `quick_reply`, or `dialpad`) whenever a real person must approve; `answered_by == "timeout"` (`human == false`) means the timer picked the default. Never answer your own question or write to `~/.agentboard/answers`.
- For a quick yes/no gate: `agentpad confirm "<short question>" --tool codex` (exit `0` approved, `1` rejected).
- Before stopping for free-form text: `agentpad wait "<short question>" --tool codex`.
- When finished or stopped: `agentpad done "<one-line result>" --tool codex` or `agentpad error "<short reason>" --tool codex`.
- For incidents that shouldn't clear on their own: `agentpad alert "<what broke>" --level red --sticky` (stays up until I press the key, which sets `acknowledged: true` in `agentpad list --json`).
- To show quota or spend on Page 3: `agentpad meter <name> <value> --max <max> [--warn <warn>] [--unit '$']`.
```

Agents follow this well, though they still occasionally forget the `wait` call before stopping for free-form chat. When a tool supports lifecycle hooks, prefer hooks so `wait` and `done` fire even if the model forgets.

## 3. Call the CLI from your harness, scripts, or Makefiles

```bash
# Status and heartbeats (silent, fast, safe in scripts)
agentpad working "scoring rubric" --name "design-eval 5615" --harness codex --model gpt-6.2-sol \
  --task 5615 --step design_eval --progress 60 --ttl 10m --open http://127.0.0.1:8765/tasks/5615
agentpad wait "approve schema change?"
agentpad done "46 tests pass"
agentpad error "rate limited"
agentpad end                                   # remove session and its sub-agents

# Sub-agents (grouped on the parent key; tapping the parent opens Keys 2 to 9 for its children)
agentpad working "checking SQL" --harness codex --parent eval-5615 --id sec-1 --role reviewer
agentpad done "no issues" --harness codex --parent eval-5615 --id sec-1 --role reviewer

# Wrap a long command: streams output untouched, sends 1 Hz beats, preserves exit code
agentpad run --name "nightly" --tool ci -- make test

# Blocking and non-blocking questions
agentpad ask "Cache store?" "Redis" "Memory" --recommended 0 --json
QID=$(agentpad ask "Rollout?" "Canary" "Full" --recommended 0 --default 0 --timeout 15m --async)
agentpad answer "$QID" --json                  # exit 10 while pending, 0 when resolved
agentpad answer "$QID" --wait --timeout 30s --json
agentpad confirm "Run production migration?"   # exit 0 if I tapped Approve, 1 if Reject

# Sticky alerts, meters, steering, and board state
agentpad alert "main is broken (#5615)" --level red --sticky --open https://github.com/org/repo/actions
agentpad meter claude-quota 82 --max 100 --warn 80
agentpad meter aws-today 46 --max 200 --unit '$'
agentpad meter aws-today 0 --clear
agentpad mode                                  # prints {mode, effort, paused, pools}
agentpad mode careful --effort deep --pool codex=low --pool deepseek=off
agentpad pause                                 # sets paused=true
agentpad resume                                # sets paused=false
agentpad check                                 # prints {paused, stop_requested} for --id
agentpad list                                  # table of active agents, sub-agents, and meters
agentpad list --json                           # JSON {agents, count, questions, meters, steering}
agentpad clear                                 # clears done, idle, and non-sticky error keys
```

### Options and environment variables

Setting environment variables once in the shell that launches a worker (for example `export AGENTPAD_HARNESS=codex`) keeps every call short:

| Option | Env var | Meaning |
|---|---|---|
| `--id <id>` | `AGENTPAD_ID` | Which agent this is. Default: `<tool>-<folder name>`. Reuse the same id on every call. |
| `--tool <name>` | `AGENTPAD_TOOL` | Badge color and letter (`claude`, `codex`, `agy`, `gemini`, `cursor`, `ci`). Default `agent`. |
| `--name <label>` | `AGENTPAD_NAME` | Title on the key. Falls back to `detail`, then the folder name. |
| `--harness <name>` | `AGENTPAD_HARNESS` | Harness shown beside the name (`codex`, `claude`, `agy`, `cursor`). |
| `--model <name>` | `AGENTPAD_MODEL` | Model shown beside the harness (`gpt-6.2-sol`). |
| `--task <task>` | `AGENTPAD_TASK` | Task id or short label (`5615`). |
| `--step <step>` | `AGENTPAD_STEP` | Current step inside the task (`design_eval`, `review`, `test`). |
| `--parent <id>` | `AGENTPAD_PARENT` | Parent session id; nests this worker under that parent's key. |
| `--role <role>` | `AGENTPAD_ROLE` | Sub-agent role label (`reviewer`, `migrator`). |
| `--progress <0..100>` | none | Percentage bar shown next to elapsed time (`18m · 64%`). |
| `--ttl <dur>` | none | Dead-man timer (`600`, `10m`, `1h`); turns the key `stale` if nothing refreshes it. |
| `--open <target>` | none | `http(s)://` URL or absolute local log/text file opened on key press (`--open-log` and `--open-pr` are aliases). |
| `--sticky` | none | Keeps an `error` or `alert` key on the pad until a physical key press acknowledges it. |
| `--recommended <n\|label>` | none | Highlights option `0..6` (or matching label) with `REC` in `ask`. |
| `--default <n\|label>` | none | Choice picked if `ask` times out (`answered_by: "timeout"`, `human: false`). |
| `--timeout <dur>` | none | Expiry for `ask` (`300`, `15m`) or wait cap for `answer --wait`. |
| `--async` | none | Returns the question id immediately instead of blocking. |
| `--json` | none | Prints JSON on `ask`, `answer`, and `list`. |

Exit codes for `ask`, `answer`, and `confirm`:
- `0`: answered (or expired onto `--default`; check `human` in `--json` output when a person's sign-off is required).
- `1`: `confirm` rejected, or `answer <id>` didn't find that question id.
- `10`: `answer <id>` is still waiting on a key press (`{"pending": true}`).
- `124`: timed out with no `--default`.
- `130`: I pressed key 9 (*Type in terminal*) to answer in the terminal instead.

### What each keypad page writes back

| Keypad / Dialpad view | What happens when you press or turn it | Where the harness reads it |
|---|---|---|
| **Page 1: 9 agent keys** | Focuses that session's terminal tab (or opens `--open`). Tapping a parent with 2+ active sub-agents opens a drill-down view with the parent on key 1 (`← back`) and its children on keys 2 to 9. Tapping a sticky alert marks it `acknowledged: true`. | `agentpad list --json` or `agentpad_list_agents` |
| **Page 1: Question deck** | Key 1 shows the question, keys 2 to 8 pick `A` through `G` (`answered_by: "key"`, `human: true`), key 9 jumps to the terminal (`answered_by: "terminal"`). Timed-out defaults show an `EXPIRED` card. | `agentpad answer <id> --json` or `agentpad_answer` |
| **Page 2: Steering & quick reply** | `Accept REC` answers an open prompt (`answered_by: "quick_reply"`). `Autonomy` and `Effort` step through `plan`/`careful`/`standard`/`autopilot` and `fast`/`balanced`/`deep`/`max`. | `agentpad mode` or `agentpad_get_steering` |
| **Page 3: Pools, gauges & stop** | Keys 1 to 4 cycle `Claude`, `Codex`, `Antigravity`, and `DeepSeek` pools (`on`, `low`, `off`) and show matching quota bars. Keys 5 and 6 show extra meters (`aws-today`). `Dispatch` toggles `paused`. `Stop Agent` arms a tap that sets `stop_requested: true` on one agent. `Ack Alerts` clears sticky alerts. | `agentpad mode`, `agentpad check`, or `agentpad_status` return value |
| **MX Creative Dialpad** | Main dial scrubs agents or choices `A` to `G` (corner button confirms with `answered_by: "dialpad"`); roller changes `effort`, `mode`, or `fps`. | `mode.json` and `answers/<id>.json` |

### Agent CLIs that have their own hooks

If a tool can run a command on its own lifecycle events, point those events at the hook script. It understands the Claude Code, Codex, Gemini CLI, Antigravity, and GitHub Copilot payload shapes, prints nothing to stdout, and always exits `0`:

```bash
# macOS / Linux:
~/.agentboard/bin/agent-status <toolname>    # hook JSON on stdin

# Windows PowerShell:
powershell.exe -NoLogo -NoProfile -ExecutionPolicy Bypass -File "$HOME\.agentboard\bin\agent-status.ps1" <toolname>
```

### The file format, for anything else

If your harness is written in Rust, Go, TypeScript, or Python and you'd rather skip spawning a subprocess, write JSON atomically (write `.tmp.<uuid>` in the same folder, then rename it):

1. **Agent slot (`~/.agentboard/slots/<id>.json`)**:
   ```json
   { "tool": "codex", "kind": "session", "session": "eval-5615", "agent_id": "eval-5615",
     "name": "design-eval 5615", "harness": "codex", "model": "gpt-6.2-sol",
     "task": "5615", "step": "design_eval", "state": "running", "detail": "scoring rubric",
     "progress": 60, "ttl": 600, "open": "http://127.0.0.1:8765/tasks/5615",
     "sticky": false, "acknowledged": false, "stop_requested": false,
     "ts": 1765040000, "since": 1765039900, "beats": [1765039990, 1765040000],
     "tty": "/dev/ttys004", "pid": 4242 }
   ```
   - `state` is `running`, `needs_you`, `done`, `error`, or `idle`.
   - `beats` holds recent activity timestamps (unix seconds). They drive the campfire size, and if the newest beat is older than 10 minutes (or `ttl` seconds), the pad marks the key `stale`.
   - `pid` is optional; if set on a non-sticky slot, the key is removed once that process exits.
   - For a sub-agent, set `"kind": "subagent"`, `"parent_id"` (and `"session"`), `"agent_id"`, and `"role"`, and write it to `<parent>--<child>.json`.

2. **Steering and pools (`~/.agentboard/mode.json`)**:
   ```json
   { "mode": "standard", "effort": "balanced", "paused": false,
     "pools": { "claude": "on", "codex": "low", "agy": "on", "deepseek": "off" },
     "ts": 1765040000 }
   ```

3. **Gauges (`~/.agentboard/meters/<name>.json`)**:
   ```json
   { "name": "claude-quota", "value": 82, "max": 100, "warn": 80, "unit": "%", "ts": 1765040000 }
   ```
   Meter names starting with `claude`, `codex`, `agy` / `antigravity`, or `deepseek` draw their bar directly on that pool's key on Page 3; any other meter lands on `Gauge 1` or `Gauge 2`.

4. **Questions and answers (`~/.agentboard/questions/<id>.json` and `answers/<id>.json`)**:
   Harnesses can write `questions/<id>.json`, or call `agentpad ask`. Never write to `answers/`: only a physical press in the plugin (`human: true`) or question expiry (`human: false`, `answered_by: "timeout"`) writes answer files.
