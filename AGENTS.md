# AGENTS.md

This file serves two audiences:
1. **Agents running on a machine with AgentPad installed** (how to ask questions on the keypad, read Dialpad steering, and report status via MCP or CLI).
2. **Agents contributing to the AgentPad repository** (architecture, invariants, build, and test commands).

---

## 1. Using AgentPad from an AI Agent (MCP & CLI)

### Via MCP (`agentpad mcp`)
If the `agentpad` MCP server is connected, prefer its structured hardware tools:
- `agentpad_get_steering`: Call before starting non-trivial tasks to respect the user's physical MX Creative Dialpad settings (`mode`: `plan` | `careful` | `standard` | `autopilot`; `effort`: `fast` | `balanced` | `deep` | `max`).
- `agentpad_ask`: When presenting 2 to 7 discrete choices, send `question`, `options`, and optional `recommended` (0-based index) so the user can answer with a single tap on their keypad. If the response has `cancelled: true` (`reason: "terminal"`), ask in chat and wait for typed input.
- `agentpad_confirm`: Use for 1-tap `Approve` / `Reject` gates.
- `agentpad_status`: Report `working` (with optional `progress: 0..100`), `wait`, `done`, `error`, or `end` (pass `parent_id` and `role` for sub-agents).

### Via CLI (`agentpad`)
If `agentpad` is on `PATH` (or `~/.agentboard/bin/agentpad`):

```bash
agentpad mode                                                              # read {"mode":...,"effort":...}
agentpad working "migrating schema" --progress 45 --tool cursor
CHOICE=$(agentpad ask "Cache backend?" "Redis" "In-Memory" --recommended 0)
agentpad confirm "Run production migration?"
agentpad done "migration complete, tests green" --tool cursor
```

---

## 2. Contributing to AgentPad

### Architecture Map

- `src/AgentPad.Core/`: Pure .NET 10 library with zero external or native dependencies.
  - `Canvas.cs`: Signed-distance-field (SDF) anti-aliased rasterizer + minimal CRC32/ZLib PNG encoder.
  - `KeyFace.cs` & `Whimsy.cs`: Stateless key renderer (`KeyFace.Render`), progress bars, interactive Question Deck cards (`QuestionHeader`, `QuestionOption` with `REC`, `QuestionTerminal`), Dialpad selection halo, campfire, George the Scottish Straight, Willow the Scottish Fold, and 9-key shows.
  - `Interactive.cs`: `QuestionPrompt`, `PromptStore` (`~/.agentboard/questions` to `~/.agentboard/answers`), and `SteeringStore` (`~/.agentboard/mode.json`).
  - `Launchpad.cs`: Idle-state 9-key Launchpad catalog, custom vector icons, and macOS/Windows app & terminal launching.
  - `Board.cs`, `SlotStore.cs` & `AgentHub.cs`: Sticky 9-key assignment, prompt deck override, Dialpad scrub/confirm, dirty-signature diffing (zero idle USB redraws), and animation clock.
  - `TerminalFocus.cs` & `SystemIdle.cs`: Focuses `iTerm2`/`Terminal.app` tabs on macOS and terminal/IDE windows by PID ancestry on Windows; queries native OS idle time (`CoreGraphics` / `User32`) for ambient idle shows.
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
dotnet run --project tests/AgentPad.Tests     # 33 C# unit & adversarial tests
bash tests/hooks-test.sh                      # 47 hook, CLI, ask, MCP, install & uninstall tests
dotnet build -c Release -p:StubPluginApi=true src/AgentPadPlugin/AgentPadPlugin.csproj
```
