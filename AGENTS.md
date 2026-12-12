# AGENTS.md

This file serves two audiences:
1. **Agents running on a machine with AgentPad installed** (how to ask questions on the keypad, read Dialpad steering, and report status via MCP or CLI).
2. **Agents contributing to the AgentPad repository** (architecture, invariants, build, and test commands).

---

## 1. Using AgentPad from an AI Agent (MCP & CLI)

### Via MCP (`agentpad mcp`)
If the `agentpad` MCP server is connected, its `initialize` handshake automatically provides `instructions` to the harness (alongside the `agentpad-harness` prompt and `agentpad://instructions`, `agentpad://steering`, and `agentpad://board` resources). Prefer its structured hardware tools:
- `agentpad_get_steering`: Call before starting non-trivial tasks to respect physical MX Creative Dialpad & Page 3 settings (`mode`: `plan` | `careful` | `standard` | `autopilot`; `effort`: `fast` | `balanced` | `deep` | `max`; `paused`: `true` | `false`; `pools`: `{claude, codex, agy, deepseek}` each `on` | `low` | `off`; `meters`: quota/spend gauges).
- `agentpad_ask`: Present 2 to 7 discrete choices (`question`, `options`, optional `recommended`, optional `default` on timeout, optional `async: true` to return `{"id": ..., "pending": true}` without blocking). Every answer carries `answered_by` (`key` | `quick_reply` | `dialpad` | `terminal` | `timeout`) and `human` (`true` only on a physical hardware press; agents cannot answer their own questions).
- `agentpad_answer`: Poll or `wait: true` for an async question `id`.
- `agentpad_confirm`: 1-tap `Approve` / `Reject` gate (`approved: true` requires `human: true`).
- `agentpad_status`: Report `working` (optional `progress: 0..100`), `wait`, `done`, `error`, or `end` with optional `name` (falls back to `detail`), `harness`, `model`, `task`, `step`, `ttl` (dead-man timeout, default `600s`), `open` (`http(s)://` URL or local log file), `sticky`, and `parent_id` + `role` for sub-agents. Returns `{paused, stop_requested}` so agents can pause or stop gracefully between steps.
- `agentpad_alert`: Post a sticky `red` or `amber` incident alert that stays on the keypad until tapped (`acknowledged: true`).
- `agentpad_meter`: Report quota or spend gauges (`name`, `value`, `max`, `warn`, `unit`) shown on Page 3 pool/gauge keys.
- `agentpad_list_agents`: Inspect active sessions (with nested `subagents`, 10-minute/TTL `stale` detection, `stop_requested`, and `acknowledged`), pending keypad questions, `meters`, and `steering`.

### Via CLI (`agentpad`)
If `agentpad` is on `PATH` (or `~/.agentboard/bin/agentpad`):

```bash
agentpad mode                                                              # read {mode, effort, paused, pools}
agentpad working "scoring layout" --name "design-eval 5615" --harness codex --model gpt-6.2-sol \
  --task 5615 --step design_eval --progress 45 --ttl 10m --open http://127.0.0.1:8765/tasks/5615
QID=$(agentpad ask "Cache backend?" "Redis" "In-Memory" --recommended 0 --default 1 --timeout 15m --async)
agentpad answer "$QID" --json                                              # check pending / answered_by / human
agentpad alert "main is broken (#5615)" --level red --sticky
agentpad meter claude-quota 82 --max 100 --warn 80
agentpad confirm "Run production migration?"
agentpad done "migration complete, tests green" --harness codex
agentpad list --json                                                       # full JSON board, alerts, meters & steering
agentpad instructions --harness codex                                      # print drop-in AGENTS.md prompt block
```

---

## 2. Contributing to AgentPad

### Architecture Map

- `src/AgentPad.Core/`: Pure .NET 10 library with zero external or native dependencies.
  - `Canvas.cs`: Signed-distance-field (SDF) anti-aliased rasterizer (analytic scanline interior spans, active-edge polygon/polyline Y-culling, shift-based straight-alpha blending) + minimal CRC32/ZLib PNG encoder.
  - `KeyFace.cs` & `Whimsy.cs`: Stateless key renderer (`KeyFace.Render`, cached empty-tile frames), task/harness/model/step lines, elapsed clocks on all keys, stale & sticky alert badges, Page 2/3 `ControlDeck` cards (including model pool & gauge bars), interactive Question Deck + `EXPIRED` default cards, and zero-allocation `stackalloc` vector sprites for campfire, George, Willow, and 9-key shows (`GiantCat`, `CatParade`, `LaserChase`, `CatNapPile`, `Peekaboo`, `ShootingStar`, `Confetti`).
  - `Interactive.cs`: `QuestionPrompt` (with timeout `DefaultIndex`), `PromptStore` (human-only `answered_by` provenance + timeout materialization), `SteeringStore` (`mode`, `effort`, `paused`, model `pools`), and `MeterStore` (`~/.agentboard/meters`), all backed by settled-mtime file caches to avoid redundant 1 Hz disk reads and JSON parses.
  - `Launchpad.cs`: Idle-state 9-key Launchpad catalog, custom vector icons, and macOS/Windows app & terminal launching.
  - `Board.cs`, `SlotStore.cs` & `AgentHub.cs`: Sticky 9-key assignment, settled-mtime slot caching, nested sub-agents + tap-to-open sub-agent view (parent on Key 1, children on Keys 2–9), sticky alerts with human acknowledgement, graceful `stop_requested` arming, dirty-signature diffing (zero idle USB redraws), and animation clock.
  - `TerminalFocus.cs` & `SystemIdle.cs`: Focuses `iTerm2`/`Terminal.app` tabs on macOS and terminal/IDE windows by PID ancestry on Windows; safely opens validated `http(s)://` URLs and local log files (`--open`) without shell interpolation; queries native OS idle time (`CoreGraphics` / `User32`).
  - `HookBootstrap.cs`: Extracts `~/.agentboard/bin` scripts on plugin startup and wires Claude/Codex/Antigravity/Gemini hooks + MCP + `Downloads/AgentPad/*.lp5` on explicit user action.
- `src/AgentPadPlugin/`: Logi Actions SDK (`Loupedeck`) plugin: 1-button `AgentPadWorkspaceFolder` (`PluginDynamicFolder` opening all 9 keys on Page 1 and rich steering/settings controls on Page 2), 9 direct slot keys (`AgentSlotCommand`), `IdleShowsCommand`, `MotionCommand`, `SetupHooksCommand`, Dialpad rotary adjustments (`AgentScrubDial`, `AgentSteeringDial`), Dialpad tactile buttons (`DialpadButtonCommand`), utility keys, and standalone launchers.
- `profiles/` & `scripts/build-profiles.py`: Pre-built cross-platform Logi Options+ `.lp5` device profiles (`AgentPad-Keypad.lp5` and `AgentPad-Dialpad.lp5`) for 1-click import via `+ > Import Profile`.
- `hooks/`: `agentpad-mcp.py` (stdlib Python 3 stdio MCP server), `agent-status` + `agentpad` (POSIX), and `agent-status.ps1` + `agentpad.ps1` + `agentpad.cmd` (Windows PowerShell).

### Non-Negotiable Engineering Invariants

1. **Hooks must never break an agent:** `agent-status` / `agent-status.ps1` must print **nothing** to stdout, never block, lock per-key writes atomically, and **always exit `0`**.
2. **Zero command/script injection:** Never interpolate untrusted strings into AppleScript, shell, or PowerShell code; pass via `ArgumentList` / `argv` or strict literal quoting.
3. **Zero idle USB chatter:** `AgentHub.Refresh()` only emits `KeyChanged` when a tile's display signature changes.
4. **Keep `AgentPad.Core` & `agentpad-mcp.py` dependency-free:** No third-party NuGet or PyPI runtime dependencies.
5. **PR-only workflow with `RELEASE_NOTES.md`:** Never push commits directly to `main`. Every change must be made on a feature branch, update `RELEASE_NOTES.md` (and bump `version:` in `src/AgentPadPlugin/package/metadata/LoupedeckPackage.yaml` when preparing a release), pass all tests, and be opened as a pull request (`gh pr create`) for review.

### Build & Verification Commands

```bash
dotnet run --project tests/AgentPad.Tests     # 46 C# unit & adversarial tests
bash tests/hooks-test.sh                      # 68 hook, CLI, async ask, MCP, harness instructions, meter, alert, install & uninstall tests
dotnet build -c Release -p:StubPluginApi=true src/AgentPadPlugin/AgentPadPlugin.csproj
```
