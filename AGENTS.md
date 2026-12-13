# AGENTS.md

This file is for two readers:
1. Agents running on a machine with AgentPad installed (how to ask questions on the keypad, read Dialpad and Page 3 steering, and report status via MCP or CLI).
2. Agents working on the AgentPad repository itself (code map, hard rules, and test commands).

## 1. Using AgentPad from an AI agent (MCP and CLI)

### Via MCP (`agentpad mcp`)
When the `agentpad` MCP server connects, its `initialize` handshake returns keypad usage `instructions` (also available via the `agentpad-harness` prompt and `agentpad://instructions`, `agentpad://steering`, and `agentpad://board`). Prefer its tools over raw file edits:
- `agentpad_get_steering`: Call before starting non-trivial tasks to read physical Dialpad and Page 3 settings (`mode`: `plan` | `careful` | `standard` | `autopilot`; `effort`: `fast` | `balanced` | `deep` | `max`; `paused`: `true` | `false`; `pools`: `{claude, codex, agy, deepseek}` each `on` | `low` | `off`; `meters`: quota and spend bars).
- `agentpad_ask`: Show 2 to 7 choices on the keypad (`question`, `options`, optional `recommended`, optional `default` on timeout, optional `async: true` to return `{"id": ..., "pending": true}` without blocking). Every answer carries `answered_by` (`key` | `quick_reply` | `dialpad` | `terminal` | `timeout`) and `human` (`true` only on a physical press; no MCP tool or CLI flag writes to `answers/`).
- `agentpad_answer`: Check or wait (`wait: true`) on an async question `id`.
- `agentpad_confirm`: 1-tap `Approve` / `Reject` gate (`approved: true` requires `human: true`).
- `agentpad_status`: Report `working` (optional `progress: 0..100`), `wait`, `done`, `error`, or `end` with optional `name` (falls back to `detail`), `harness`, `model`, `task`, `step`, `ttl` (dead-man timer, default `600s`), `open` (`http(s)://` URL or local log file), `sticky`, and `parent_id` + `role` for sub-agents. Returns `{paused, stop_requested}` so agents can pause or stop cleanly between steps.
- `agentpad_alert`: Post a sticky `red` or `amber` alert card that stays on the keypad until pressed (`acknowledged: true`).
- `agentpad_meter`: Report quota or spend bars (`name`, `value`, `max`, `warn`, `unit`) shown on Page 3 pool and gauge keys.
- `agentpad_list_agents`: Read active sessions (with nested `subagents`, 10-minute or TTL `stale` state, `stop_requested`, and `acknowledged`), pending keypad questions, `meters`, and `steering`.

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
agentpad list --json                                                       # JSON board, alerts, meters & steering
agentpad instructions --harness codex                                      # print drop-in AGENTS.md prompt block
```

## 2. Contributing to AgentPad

### Code map

- `src/AgentPad.Core/`: Pure .NET 10 library with no external or native dependencies.
  - `Canvas.cs`: Signed-distance-field (SDF) anti-aliased rasterizer (analytic scanline interior spans, active-edge polygon and polyline Y-culling, shift-based straight-alpha blending) and minimal CRC32/ZLib PNG encoder.
  - `KeyFace.cs` & `Whimsy.cs`: Stateless key renderer (`KeyFace.Render`, cached empty-tile frames), task/harness/model/step lines, elapsed clocks on all keys, stale and sticky alert badges, Page 2 and Page 3 `ControlDeck` cards, Question Deck + `EXPIRED` default cards, and `stackalloc` vector sprites for the campfire, George, Willow, and 9-key shows (`GiantCat`, `CatParade`, `LaserChase`, `CatNapPile`, `Peekaboo`, `ShootingStar`, `Confetti`).
  - `Interactive.cs`: `QuestionPrompt` (with timeout `DefaultIndex`), `PromptStore` (`answered_by` tracking and timeout expiry), `SteeringStore` (`mode`, `effort`, `paused`, model `pools`), and `MeterStore` (`~/.agentboard/meters`), each backed by settled-mtime file caches so 1 Hz polling skips unchanged JSON files.
  - `Launchpad.cs`: Idle 9-key Launchpad catalog, vector icons, and macOS/Windows app and terminal launching.
  - `Board.cs`, `SlotStore.cs` & `AgentHub.cs`: Sticky 9-key assignment, settled-mtime slot caching, nested sub-agents + tap-to-open sub-agent view (parent on Key 1, children on Keys 2 to 9), sticky alerts, `stop_requested` arming, dirty-signature diffing (zero idle USB redraws), and animation clock.
  - `TerminalFocus.cs` & `SystemIdle.cs`: Focuses `iTerm2` and `Terminal.app` tabs on macOS and terminal/IDE windows by PID ancestry on Windows; opens validated `http(s)://` URLs and local log files (`--open`) without shell interpolation; queries OS idle time (`CoreGraphics` / `User32`).
  - `HookBootstrap.cs`: Extracts `~/.agentboard/bin` scripts on plugin startup and wires Claude/Codex/Antigravity/Gemini/Copilot hooks + MCP + `Downloads/AgentPad/*.lp5` on explicit user action.
- `src/AgentPadPlugin/`: Logi Actions SDK (`Loupedeck`) plugin: 1-button `AgentPadWorkspaceFolder` (`PluginDynamicFolder` opening 9 agent keys on Page 1, steering on Page 2, and pools/gauges on Page 3), 9 direct slot keys (`AgentSlotCommand`), `IdleShowsCommand`, `MotionCommand`, `SetupHooksCommand`, Dialpad rotary actions (`AgentScrubDial`, `AgentSteeringDial`), Dialpad buttons (`DialpadButtonCommand`), show commands (`PlayShowCommand`), and launchers.
- `profiles/` & `scripts/build-profiles.py`: Pre-built Logi Options+ `.lp5` profiles (`AgentPad-Keypad.lp5` and `AgentPad-Dialpad.lp5`) for `+ > Import Profile`.
- `hooks/`: `agentpad-mcp.py` (stdlib Python 3 stdio MCP server), `agent-status` + `agentpad` (POSIX), and `agent-status.ps1` + `agentpad.ps1` + `agentpad.cmd` (Windows PowerShell).

### Hard rules

1. **Hooks must never break an agent:** `agent-status` and `agent-status.ps1` must print **nothing** to stdout, never block, write per-key files atomically, and **always exit `0`**.
2. **No command or script injection:** Never interpolate untrusted strings into AppleScript, shell, or PowerShell code; pass arguments via `ArgumentList` / `argv` or strict literal quoting.
3. **Zero idle USB chatter:** `AgentHub.Refresh()` only emits `KeyChanged` when a tile's display signature changes.
4. **Keep `AgentPad.Core` and `agentpad-mcp.py` dependency-free:** No third-party NuGet or PyPI runtime packages.
5. **PR-only workflow with `RELEASE_NOTES.md`:** Never push commits directly to `main`. Work on a feature branch, update `RELEASE_NOTES.md` (and bump `version:` in `src/AgentPadPlugin/package/metadata/LoupedeckPackage.yaml` when cutting a release), pass all tests, and open a pull request (`gh pr create`).

### Build and test commands

```bash
dotnet run --project tests/AgentPad.Tests     # 48 C# unit & adversarial tests
bash tests/hooks-test.sh                      # 71 hook, CLI, async ask, MCP, harness instructions, meter, alert, install & uninstall tests
dotnet build -c Release -p:StubPluginApi=true src/AgentPadPlugin/AgentPadPlugin.csproj
```
