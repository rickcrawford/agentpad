# Release Notes

## Unreleased

- `agentpad_status` and the `agentpad` CLI now accept optional `name` (falling back to `detail`), `harness`, `model`, `task`, `step`, `ttl` (dead-man timer, default 10 minutes), `open` (`--open` / `--open-log` / `--open-pr` for validated `http(s)://` URLs and local log files), and `sticky` metadata alongside `parent_id`, `role`, `progress`, and `detail`. Every key now shows elapsed duration (`18m`, `18m · 64%`, `wait 4m`), and every `agentpad_status` response returns `{paused, stop_requested}`.
- Sub-agents reported with `parent_id` now nest under their parent in `agentpad_list_agents`, `agentpad list`, and on the parent's keypad tile (`3 sub · 1 wait`). Tapping a parent key with multiple sub-agents opens a sub-agent view with the parent on Key 1 (`← back`) and each active child sub-agent and its live status across Keys 2 through 9.
- Agents with no heartbeat in `beats` for 10 minutes (or their custom `ttl`) show a `stale` state with a clock glyph on the keypad display and are marked `stale` in `agentpad_list_agents` and `agentpad list`.
- Non-blocking questions and human-only answer provenance: `agentpad_ask` supports `async: true` (paired with `agentpad_answer` / `agentpad answer <id>`) and a `default` option on timeout (`--timeout 15m --default <n>`, displaying an `EXPIRED` card on the pad). Every answer carries `answered_by` (`key` | `quick_reply` | `dialpad` | `terminal` | `timeout`) and `human` (`true`/`false`), written exclusively by physical hardware presses or timeout expiry.
- Sticky incident alerts (`agentpad_alert` / `agentpad alert "<msg>" --level red|amber --sticky`) stay on the keypad past the normal 3-minute error TTL until physically pressed, recording `acknowledged: true` and `acknowledged_by: "key"`.
- Added **Page 3 ("Pools & Gauges")** to both **AgentPad Workspace** and `AgentPad-Keypad.lp5`: physical `ON` / `LOW` / `OFF` toggles for `Claude`, `Codex`, `Antigravity`, and `DeepSeek` model pools (persisted in `~/.agentboard/mode.json` and returned by `agentpad_get_steering`), live quota and spend gauges (`agentpad_meter` / `agentpad meter`), global dispatch `Pause`, graceful per-agent `Stop Agent` (`stop_requested`), and 1-tap `Ack Alerts`.
- Agent harness discovery & instructions: `agentpad mcp` now returns automatic `InitializeResult.instructions`, the `agentpad-harness` MCP prompt, and an `agentpad://instructions` resource so MCP-connected harnesses pick up keypad steering, pools, sub-agent grouping, async questions, and human provenance automatically. Added `agentpad instructions [--harness <name>]` and `agentpad list --json` across POSIX and Windows PowerShell CLIs, and expanded `docs/AGENT_INSTRUCTIONS.md` with the full hardware-to-CLI mapping and `~/.agentboard/` JSON schemas.
- Added three new 9-key George (Scottish Straight) and Willow (Scottish Fold) cat animations—**Laser Chase** (`LaserChase`), **Cuddle Nap** (`CatNapPile`), and **Box & Bezel Peekaboo** (`Peekaboo`)—woven into automatic long-running and computer-idle (`IDLE CATS`) visits and playable on demand under **Agent fun**.
- CPU and memory optimization pass: added analytic interior scanline spans, active-edge Y-culling, fast shift-based straight-alpha blending, and a lock-free `PerimeterPath` fast slot in `Canvas`; moved `Whimsy`, `ShowRenderer`, and `KeyFace` vector primitives to `stackalloc` spans (`0 B` per-frame heap allocation inside `Whimsy`); cached empty-tile base frames; and added settled-mtime file caches across `SlotStore`, `SteeringStore`, `MeterStore`, and `PromptStore` (cutting the 900-key render benchmark by ~46% in CPU time and ~52% in heap allocations with `Gen0=0`).
- GitHub Copilot sessions now show up on the keypad. The installers and **Setup agent hooks & MCP** write `~/.copilot/hooks/agentpad.json` (or `$COPILOT_HOME/hooks/`), which the Copilot CLI, Copilot chat in VS Code, and the GitHub Copilot app all read. Uninstalling deletes that file.
- Copilot starts hooks in parallel, so `SessionStart` can arrive after the first prompt. `agent-status` now ignores a Copilot `SessionStart` for a session that already has a slot, so a working session no longer flips back to idle.
- CI moved to the Node 24 releases of its GitHub Actions (`actions/checkout@v7`, `actions/setup-dotnet@v6`, `actions/upload-artifact@v7`, `actions/download-artifact@v8`, `actions/attest-build-provenance@v4`, `softprops/action-gh-release@v3`), which clears the Node.js 20 deprecation warnings on every run.

## v0.1.8 (2026-12-06)

- Eliminated Large Object Heap (LOH) allocations in `Canvas`: replaced per-frame `215 KB` `Single[]` pixel buffers with pooled `Byte[]` buffers (`ArrayPool<Byte>.Shared`) and reusable thread-local PNG streams, cutting benchmark frame allocations by ~43x (`379 MB -> 8.7 MB` across 900 renders) and dropping Gen2/LOH garbage collections from `89` to `0`.
- Specialized SDF shape rasterization in `Canvas` (hollow-interior skipping on `StrokeRoundRect` and `Comet`, solid-span fills on `FillRoundRect`, squared-distance and edge-box culling on circles, ellipses, lines, polylines, and polygons, and integer straight-alpha blending), roughly halving per-frame rasterizer CPU time.
- Replaced `Process.GetProcessById(pid)` on macOS and Linux with a zero-allocation POSIX `kill(pid, 0)` liveness check plus per-refresh PID deduplication, avoiding repeated `KERN_PROC_ALL` kernel process-table snapshots during heavy hook activity.
- Added dual-size frame and `BitmapImage` caching across `AgentHub` and `FaceDrawer` (covering both `116x116` keypad tiles and `80x80` Logi Options+ preview tiles), lowered the default animation rate to `6 FPS`, and auto-paused the animation timer (`Timeout.Infinite`) whenever no tile is animating.

## v0.1.7 (2026-12-06)

- `install.sh` and `install.ps1` now extract `AgentPad.lplug4` directly into `LogiPluginService/Plugins/AgentPad` and hot-reload in place (`loupedeck:plugin/AgentPad/reload`) instead of calling `uninstall` first. Existing keypad layouts stay live across upgrades with no orange warning icons and no modal install click required.
- On Windows, upgrades rename any loaded DLLs (`*.old.*`) before extracting so `LogiPluginHost` never blocks an in-place update.

## v0.1.6 (2026-12-06)

- Finished sessions and sub-agents stay green (`✓ Done`) for 45 seconds (`doneSeconds` in `~/.agentboard/config.json`) and then clear automatically so keys free back up instead of stacking finished runs on the overflow counter.
- Trailing `idle_prompt` notifications arriving after a finished slot has already cleared are ignored so old green boxes never reappear.
- Slowed George and Willow's finish run by ~2.4x (`4.6s` per row, roughly one button width per second) and eased their stride, tail wag, and yarn bounce to match.

## v0.1.5 (2026-12-06)

- When a running job finishes, George and Willow now race specifically across the three buttons of that job's row (for example, across the middle row when a middle-row button finishes) while leaving the other rows untouched. Additional rows finishing mid-run queue right behind.

## v0.1.4 (2026-12-06)

- Added `Whimsy.GeorgeBadge` and wired `Plugin.Info.Icon16x16..Icon256x256` inside `AgentPadPlugin.Load()` so AgentPad displays George's portrait icon in the Logi Options+ Actions and Plugins panel at every icon size.

## v0.1.3 (2026-12-06)

- Giant George now pops up automatically while jobs are running, George and Willow run when jobs finish, and a new `IDLE CATS` control (`idleShows` / `idleSeconds` in `config.json`) plays ambient shows after two minutes of computer idle time and snaps right back on mouse or keyboard input.
- Redesigned all nine Page 2 control keys with category badges, plain-English explanations, and 4-step segmented meters for `Autonomy` (`plan`, `careful`, `standard`, `autopilot`), `Effort` (`fast`, `balanced`, `deep`, `max`), `Idle Cats`, and `Motion`.
- Added one-line uninstallers (`uninstall.sh` and `uninstall.ps1`).

## v0.1.2 (2026-12-06)

- Modeled the keypad cats on George (Scottish Straight) and his friend Willow (Scottish Fold), with updated coat palettes, big olive-gold eyes, plump peanut whisker pads, and folded-ear sprites in the yarn parade.

## v0.1.1 (2026-12-06)

- Embedded the hook scripts, `agentpad` CLI, stdlib Python MCP server (`agentpad mcp`), and `.lp5` profiles inside `AgentPadPlugin.dll` so standalone `.lplug4` installs extract `~/.agentboard/bin` on startup.
- Added the one-tap `Setup agent hooks & MCP` (`Hooks+MCP`) action with `.agentpad.bak` config backups and visible exports in `Downloads/AgentPad`.

## v0.1.0 (2026-12-06)

- Initial release for Logitech MX Creative Console (Keypad + Dialpad) on macOS and Windows (`Logi Options+ 6.4+`).
- Live 9-key agent board for Claude Code, Codex, Antigravity (`agy`), Gemini CLI, and custom CLI/MCP tools, with tool-velocity campfires, `0-100%` progress bars, sleeping-cat permission alerts, terminal tab focus, `A-G` MCP Question Deck (`REC` badges), idle app Launchpad, 1-button `AgentPad Workspace` folder, and pre-built `.lp5` device profiles.
