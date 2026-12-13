# Release Notes

## v0.2.1 (2026-12-12)

- Fixed headless and child agent sessions sticking to keypad slots as `stale` after finishing. `agent-status` now records the immediate non-shell caller PID even when the process has no controlling TTY (instead of `0` or an outer parent terminal PID), tracks ephemeral worktree directories (`cwd_exists`) so removed worktrees clear right away, and passes explicit event names (`SessionStart`, `PreInvocation`, `PreToolUse`, `PostToolUse`, `Stop`) in Antigravity (`agy`) hook configs.
- Non-sticky `stale` slots now clear automatically 3 minutes after crossing their heartbeat `ttl` instead of staying on the board for 12 hours, while active sub-agent beats keep waiting parent sessions fresh. **Clear Done**, `agentpad clear`, and tapping an orphaned `stale` key also remove stale slots right away, and stale slots no longer count as active running jobs on the closed workspace tile.
- Moved George's waving arm and Willow's reaching arm behind their bodies and heads in the **Box & Bezel Peekaboo** (`Peekaboo`) 9-key show so their faces and eyes stay unobstructed, outlined the open cardboard flaps, and moved the peekaboo star and heart out of the top bezel gap into Key 2.

## v0.2.0 (2026-12-12)

- `agentpad_status` and the `agentpad` CLI now take optional `name` (falling back to `detail`), `harness`, `model`, `task`, `step`, `ttl` (dead-man timer, default 10 minutes), `open` (`--open`, `--open-log`, `--open-pr` for `http(s)://` URLs and local log files), and `sticky` alongside `parent_id`, `role`, `progress`, and `detail`. Keys now show elapsed time (`18m`, `18m · 64%`, `wait 4m`), and every `agentpad_status` call returns `{paused, stop_requested}`.
- Sub-agents reported with `parent_id` nest under their parent in `agentpad_list_agents`, `agentpad list`, and on the parent's keypad tile (`3 sub · 1 wait`). Tapping a parent key with two or more active sub-agents opens a drill-down view with the parent on Key 1 (`← back`) and its active children across Keys 2 through 9.
- Any running or waiting agent with no beat in `beats` for 10 minutes (or its custom `ttl`) turns bronze (`stale`) with a clock icon on the keypad and shows up as `stale` in `agentpad_list_agents` and `agentpad list`.
- `agentpad_ask` and `agentpad ask` can now run without blocking (`async: true` / `--async`), returning a question id you check later with `agentpad_answer` or `agentpad answer <id>`. Adding `default` / `--default <n>` lets a timed-out question fall back to a safe option and leaves an `EXPIRED` notice on the pad. Every answer carries `answered_by` (`key`, `quick_reply`, `dialpad`, `terminal`, or `timeout`) and `human` (`true` only on a physical press; no MCP tool or CLI flag writes answer files).
- Sticky alerts (`agentpad_alert` or `agentpad alert "<msg>" --level red|amber --sticky`) stay on the keypad past the 3-minute error TTL and survive `agentpad clear` until you press the key, which writes `acknowledged: true` and `acknowledged_by: "key"`.
- Added Page 3 ("Pools & Gauges") to **AgentPad Workspace** and `AgentPad-Keypad.lp5`: `ON` / `LOW` / `OFF` toggles for `Claude`, `Codex`, `Antigravity`, and `DeepSeek` model pools in `~/.agentboard/mode.json`, quota and spend bars (`agentpad_meter` / `agentpad meter`), a global `Pause` switch, `Stop Agent` (`stop_requested`), and 1-tap `Ack Alerts`.
- `agentpad mcp` now returns usage `instructions` on `initialize` (and exposes `agentpad://instructions` plus the `agentpad-harness` prompt) so MCP clients pick up the keypad workflow on connect. Added `agentpad instructions [--harness <name>]` and `agentpad list --json` to both the bash and PowerShell CLIs, and rewrote `docs/AGENT_INSTRUCTIONS.md`.
- Added three 9-key George and Willow cat shows under **Agent fun** and in the automatic running/idle rotation: **Laser Chase** (`LaserChase`), **Cuddle Nap** (`CatNapPile`), and **Box & Bezel Peekaboo** (`Peekaboo`).
- Cut 900-key render time from `300.9 ms` to `161.0 ms` (-46.5%) and heap allocations from `8.71 MB` (`Gen0=1`) to `4.16 MB` (`Gen0=0`, with `0 B` allocated per frame inside `Whimsy`): added analytic interior scanline spans, active-edge Y-culling, shift-based straight-alpha blending, and a lock-free `PerimeterPath` fast slot in `Canvas`, moved `Whimsy`, `ShowRenderer`, and `KeyFace` geometry onto `stackalloc` spans, cached empty-tile base frames, and cached settled JSON files by `(mtime, length)` across `SlotStore`, `SteeringStore`, `MeterStore`, and `PromptStore`.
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
