# AgentPad

I built AgentPad because running four or five coding agents at once turns into a game of whack-a-mole across terminal tabs. One session finishes while you're reading code, another sits stuck on a bash permission prompt for ten minutes, and you only find out when you go looking for it.

AgentPad puts your sessions and their sub-agents onto the nine LCD keys of a [Logitech MX Creative Keypad](https://link.amazon/B014U7a9g) *(Amazon affiliate link; supports the project at no extra cost)*. Each key shows what one agent is doing, and pressing it brings that terminal forward. When nothing's running, the same nine keys act as a launchpad for your agents, editors, and shells.

![AgentPad modes on the MX Creative Keypad](docs/screenshot.png)

## What the keys show

Hooks wire up Claude Code, Codex CLI, Antigravity CLI (`agy`), Gemini CLI, and GitHub Copilot automatically. Copilot hooks live in `~/.copilot/hooks/`, which the Copilot CLI, Copilot chat in VS Code, and the GitHub Copilot app all read. Cursor, Aider, CI jobs, and scripts can report in through the `agentpad` CLI or the built-in MCP server.

| Live board | Question deck | Controls (page 2) | Full-pad show |
| :---: | :---: | :---: | :---: |
| ![Live board](docs/board.gif) | ![Question deck](docs/question.png) | ![Page 2 controls](docs/controls.png) | ![George across all 9 keys](docs/giant.gif) |

| Key | Meaning |
|---|---|
| Blue light circling the edge, campfire | Working. Shows `name` (or `detail`), optional `harness · model` and `task · step`, elapsed time (`18m`), campfire heat, and an optional 0 to 100% progress bar (`18m · 64%`). If `--open` is set (`↗`), pressing opens that URL, PR, or log file instead of a terminal. |
| Amber glow, George napping with z's | Waiting on you (permission prompt or question) with exact wait time (`wait 4m`). George is my Scottish Straight; after 2 minutes the key turns red and he wakes up and waves. |
| `2▸` / `3▸` pill with colored dots | Parent session with active sub-agents nested underneath (e.g. `└ 3 sub · 1 wait`). Tap a parent with multiple sub-agents to open a sub-agent view where Key 1 (top-left, `← back`) is the parent and Keys 2 to 9 show each child sub-agent and its live status. |
| Question card + `A` through `G` keys | Multiple-choice prompt from MCP or `agentpad ask` (blocking or `--async` with optional `--default` on timeout). A green `REC` badge marks the recommended answer; key 9 lets you type in the terminal. Timed-out defaults leave a brief `EXPIRED` card showing the fallback picked. |
| Bronze outline, clock icon | Stale (`stale 10m ago`). No heartbeat in `beats` for 10 minutes (or a custom `--ttl <seconds>` dead-man timer), catching hung jobs before you go looking for them. |
| Pulsing red/amber `ALERT`, `tap to ack` | Sticky incident alert (`agentpad_alert` or `agentpad alert ... --sticky`). Stays on the pad past normal error expiry until you physically press the key, setting `acknowledged: true` for the agent to read. |
| Green outline, checkmark, sparkles | Done, with the agent's last line underneath. Stays green for 45 seconds (`doneSeconds` in `config.json`), then clears so the key frees up. |
| Red outline, smoke | Stopped with an error (rate limit, API error, or a failed `agentpad run`). |
| `+3` on key 9 | More than 9 top-level agents (or >8 child sub-agents in sub-agent view) are active. Colored dots show the hidden ones' states; press key 9 to page through them. |
| App icon + color pill | Idle launchpad when no agents are active (or after pressing *Clear finished*): Claude, Antigravity, Codex, GitHub Copilot, Gemini, Cursor, VS Code, iTerm2 or Windows Terminal, and Terminal or PowerShell. |

Agents keep their key once assigned, so the board doesn't reshuffle under your finger. If you pass 9 agents and a hidden one needs your input, it swaps in for the least urgent visible key.

George likes it when the laptop gets warm running agents: while jobs are running and nothing needs your input, he and his Scottish Fold friend Willow randomly visit across all nine keys—batting a bouncing ball of yarn, chasing a zipping red laser dot across the 3×3 grid, or playing peekaboo out of a cardboard box and upside-down from the top bezel—and whenever a running job finishes they bound across all three buttons in that job's row (for example, across the middle row if the middle button finishes). When your Mac or PC sits idle for two minutes (`idleShows` on page 2 or in `config.json`), they also curl up together in a 9-key cuddle nap or play across the pad on their own and snap right back to your keys the instant you touch the mouse or keyboard. Shows never start or stay up when an agent needs your input.

### Page 2: Controls and steering

Press **`>`** below the keypad to reach the second page of controls (included automatically in both **AgentPad Workspace** and `AgentPad-Keypad.lp5`). Agents can read your `Autonomy` and `Effort` choices before starting work via the `agentpad_get_steering` MCP tool or `agentpad mode`.

| Control key | What it shows & does |
|---|---|
| `WAITING` | Shows how many prompts need you (or active running/done counts when `0`). Tap to focus the longest-waiting agent's terminal tab. |
| `QUICK REPLY` (`Accept REC`) | Accepts the recommended (`REC`) answer on an active MCP/CLI multiple-choice prompt in one press, or jumps to the next waiting agent if no prompt is up. |
| `CLEANUP` (`Clear Done`) | Shows how many finished, idle, or errored slots are on the board. Tap to clear them back to a clean slate (or the idle launchpad). |
| `AUTONOMY` (`1/4` to `4/4`) | Cycles your preferred autonomy posture in `~/.agentboard/mode.json`: **Plan** (`read-only plan`), **Careful** (`ask before edits`), **Standard** (`normal approvals`), or **Autopilot** (`hands-off run`). |
| `EFFORT` (`1/4` to `4/4`) | Cycles how hard agents should think in `~/.agentboard/mode.json`: **Fast** (`quick pass`), **Balanced** (`default depth`), **Deep** (`thorough check`), or **Max** (`deepest thinking`). |
| `IDLE CATS` (`ON` / `OFF`) | Toggles `idleShows` in `~/.agentboard/config.json` so George and Willow visit automatically after your computer has been idle for 2 minutes (`idleSeconds`), without needing a button press. |
| `MOTION` (`FPS` / `Calm`) | Steps keypad animation rate (`10`, `20`, `30`, `Calm` static `0 fps`, `6 fps`) and saves it to `config.json`. |
| `SETUP` (`Hooks+MCP`) | One-tap setup or repair: backs up configs and wires hooks + MCP across Claude Code, Codex, Antigravity, Cursor, Gemini, and GitHub Copilot. |
| `PREVIEW` / `WORKSPACE` | Plays a test show in the full profile, or exits back to your main layout when using the 1-button Workspace folder (holding any key for 0.5s also exits). |

### Page 3: Model pools, quota gauges, pause, and graceful stop

Press **`>`** once more to reach Page 3 (included in both **AgentPad Workspace** and `AgentPad-Keypad.lp5`). Everything on Page 3 saves to `~/.agentboard/mode.json` or `~/.agentboard/meters/` so orchestrating agents can check which model pools are open, whether dispatch is paused, and current quota/spend before starting work.

| Control key | What it shows & does |
|---|---|
| `POOL` (`Claude`, `Codex`, `Antigravity`, `DeepSeek`) | Keys 1 to 4 cycle each model pool through **`ON`** (green), **`LOW`** (amber, conserve quota), and **`OFF`** (do not dispatch) in `mode.json`. Any matching meter (`claude-quota`, `codex-quota`, etc.) draws its live gauge bar straight inside that pool's key. |
| `GAUGE 1` & `GAUGE 2` | Live quota or spend bars reported via `agentpad_meter` or `agentpad meter` (for example `aws-today $46/$200`), turning amber at `--warn` and red near `--max`. |
| `DISPATCH` (`Active` / `Paused`) | Toggles `paused: true/false` in `mode.json` (and returned on every `agentpad_status` call) so agents hold before dispatching their next step or task. |
| `GRACEFUL` (`Stop Agent`) | Stops the Dialpad-highlighted agent immediately, or arms a 10-second *"Tap Agent"* mode so tapping any running key sets `stop_requested: true` (`STOPPING`) without colliding with Workspace's 0.5s hold-to-exit gesture. |
| `INCIDENTS` (`Ack Alerts`) | Shows how many unacknowledged sticky alerts are on the board and acknowledges all of them in one tap. |

**Terminal switching caveats.** On macOS, pressing a key selects the exact tab in Terminal.app or iTerm2, since both expose tab TTYs to AppleScript. Ghostty, Warp, and VS Code's integrated terminal don't expose tab TTYs, so on macOS those show live status without switching tabs. On Windows, pressing a key brings the owning Windows Terminal, PowerShell, or editor window to the front, though Windows Terminal doesn't expose an API to switch its internal tabs from outside.

## Setup

Requires Logi Options+ 6.4 or newer and an [MX Creative Keypad](https://link.amazon/B014U7a9g) *(affiliate link)*, MX Creative Console, or Loupedeck Live/CT.

### Step 1: Install AgentPad

**Auto-install (one command):**

macOS:

```bash
curl -fsSL https://raw.githubusercontent.com/rickcrawford/agentpad/main/install.sh | bash
```

Windows (PowerShell):

```powershell
irm https://raw.githubusercontent.com/rickcrawford/agentpad/main/install.ps1 | iex
```

That checks the SHA-256 signature against the latest GitHub release, backs up your existing agent configs (`*.agentpad.bak`), wires up hooks and the MCP server, copies `AgentPad.lplug4` and the `.lp5` profiles into `~/Downloads/AgentPad/` on macOS or `%USERPROFILE%\Downloads\AgentPad\` on Windows, launches Logi Options+, and opens `AgentPad.lplug4`. Click **Install** (or **Continue**) on the AgentPad prompt in Logi Options+ before importing a profile. On macOS the script also installs `jq` via Homebrew if you don't already have it.

**Download and inspect first (two commands):**

macOS:

```bash
curl -fsSL https://github.com/rickcrawford/agentpad/releases/latest/download/agentpad-macos.tar.gz | tar -xz
bash agentpad-*/scripts/install.sh --with-mcp     # add --dry-run first to preview config diffs
```

Windows (PowerShell):

```powershell
curl.exe -fsSLO https://github.com/rickcrawford/agentpad/releases/latest/download/agentpad-windows.zip
Expand-Archive agentpad-windows.zip -DestinationPath .
powershell -ExecutionPolicy Bypass -File .\agentpad-*\scripts\install.ps1 -WithMcp
```

**Or paste this prompt into Claude Code, Codex, Antigravity, Cursor, or Gemini CLI:**

```text
Install AgentPad (https://github.com/rickcrawford/agentpad) on this machine:
1. Check my OS, inspect https://raw.githubusercontent.com/rickcrawford/agentpad/main/install.sh (macOS) or https://raw.githubusercontent.com/rickcrawford/agentpad/main/install.ps1 (Windows), and run it so it verifies SHA256SUMS from the latest release, backs up configs, wires hooks + MCP, exports files to Downloads/AgentPad, and opens AgentPad.lplug4 in Logi Options+.
2. Add ~/.agentboard/bin to my PATH if missing and verify `agentpad mode` works.
3. Remind me to click Install on the AgentPad plugin prompt in Logi Options+ first, then give me the Downloads/AgentPad/AgentPad-Keypad.lp5 path and explain both the 1-button "AgentPad Workspace (all 9 keys)" option and "+ > Import Profile".
```

### Step 2: Add it to Logi Options+

First, make sure you clicked **Install** on the `AgentPad` plugin prompt in Logi Options+ (if you missed it, double-click `AgentPad.lplug4` inside `Downloads/AgentPad`). Importing a profile before the plugin is installed makes Logi Options+ show *Action not available* on the keys.

Once the plugin is installed, you don't have to drag nine actions onto nine keys one by one. Pick whichever fits how you use your pad:

1. **One button on your current profile.** In [Logi Options+](https://www.logitech.com/software/logi-options-plus.html), drag **AgentPad Workspace (all 9 keys)** from **AgentPad > Agent keys** onto any single key. Closed, that button shows a live summary badge (running count, campfire, George napping, or `ASK`). Tap it to open all nine AgentPad keys on page 1 and controls on page 2 (`>`); hold any key for half a second to exit back to your main layout.
2. **Import a full profile.** In the top profile bar of Logi Options+, click **`+` > Import Profile** and open **`Downloads/AgentPad/AgentPad-Keypad.lp5`** in Finder (`~/Downloads/AgentPad/AgentPad-Keypad.lp5` on macOS) or File Explorer (`%USERPROFILE%\Downloads\AgentPad\AgentPad-Keypad.lp5` on Windows), plus `AgentPad-Dialpad.lp5` if you have the Dialpad. That populates all nine agent keys on page 1 and utility/show controls on page 2 in one import. **Agent 1** through **Agent 9** are also under **AgentPad > Agent keys** if you prefer placing individual keys yourself.

**Installing from the Logi Marketplace.** If you install AgentPad directly from the Logi Marketplace instead of running the terminal script, press **Setup agent hooks & MCP** (under **AgentPad > Agent tools** or on page 2 of the workspace/profile) to wire Claude, Codex, Antigravity, Gemini, and Copilot hooks + MCP in one tap.

Restart any agent sessions that were already running so they pick up the hooks, or run `bash ~/.agentboard/release/current/scripts/demo.sh` (or `bash scripts/demo.sh` from a clone) to put a pretend team on the pad for 90 seconds. The first time you press a key on macOS, allow *Logi Plugin Service* to control Terminal or iTerm2 so tab switching works.

### Updating or uninstalling

Re-running the install command above automatically unloads any older `AgentPad` plugin version before opening the latest `AgentPad.lplug4` (click **Install** in Logi Options+ to finish loading the new build).

To uninstall the Logi Options+ plugin, `Downloads/AgentPad` files, CLI, hooks, and MCP entries in one command:

macOS:

```bash
curl -fsSL https://raw.githubusercontent.com/rickcrawford/agentpad/main/uninstall.sh | bash
```

Windows (PowerShell):

```powershell
irm https://raw.githubusercontent.com/rickcrawford/agentpad/main/uninstall.ps1 | iex
```

If anything doesn't work the way you expect during setup or daily use, please [open a GitHub issue](https://github.com/rickcrawford/agentpad/issues) with your OS and terminal app so I can fix it.

## Dialpad controls (optional)

If you also have the MX Creative Dialpad, AgentPad adds actions under **Agent dialpad** that pair the rotary controls with the four corner buttons (since the MX Dialpad's main dial doesn't click down):

- **Scrub agents & choices** (large dial): turns a cyan highlight ring across active agents and switches your terminal as you spin, or steps through choices `A` to `G` when a question is on the keypad.
- **Agent effort / Autonomy mode / Keypad calm** (horizontal roller): writes your preferred effort (`fast`, `balanced`, `deep`, `max`) or autonomy mode (`plan`, `careful`, `standard`, `autopilot`) to `~/.agentboard/mode.json` so agents can check it before starting work. Or bind the roller to keypad calm to dial motion down to 0 fps when you want a still desk.
- **Accept recommended / Confirm choice** (corner buttons): one blind press accepts the `REC` answer on a prompt, or jumps to the longest-waiting agent when no question is up.

## Answering agent questions and tracking work (MCP and CLI)

Running `bash scripts/install.sh --with-mcp` (or `claude mcp add agentpad -- ~/.agentboard/bin/agentpad mcp`, or `agentpad mcp-config`) registers a local stdio MCP server written in standard-library Python. Its MCP `initialize` response automatically sends keypad usage `instructions` (plus the `agentpad-harness` prompt and `agentpad://instructions` resource) so MCP-aware harnesses pick up the workflow automatically, and gives agents eight tools:

- `agentpad_ask`: puts a 2 to 7 option question on the keypad, highlights `recommended` if given, and blocks until you press a key—or returns an `id` immediately when `async: true` so the agent can keep working. Supports an optional `default` choice on timeout. Every answer carries `answered_by` (`"key"`, `"quick_reply"`, `"dialpad"`, `"terminal"`, or `"timeout"`) and `human` (`true` only on a physical keypad/dialpad press; no MCP tool can write human answers).
- `agentpad_answer`: polls or waits on an async question `id`, returning `pending: true` or the resolved choice with `answered_by` and `human`.
- `agentpad_confirm`: puts `Approve` (`REC`) and `Reject` on keys 2 and 3 for quick sign-off (`approved: true` requires `human: true`).
- `agentpad_status`: updates an agent or sub-agent key with optional `name` (falls back to `detail`), `harness`, `model`, `task`, `step`, `parent_id`, `role`, `progress` (0 to 100), `ttl` (dead-man timer, default 10m), `open` (`http(s)://` URL or local log file opened on press), and `sticky`. Returns `{paused, stop_requested}` so agents can pause or stop gracefully between steps.
- `agentpad_alert`: posts a sticky `red` or `amber` incident card that stays on the pad until you press the key, setting `acknowledged: true`.
- `agentpad_meter`: updates or clears a quota or spend gauge (`name`, `value`, `max`, `warn`, `unit`) shown on Page 3.
- `agentpad_get_steering`: reads `mode`, `effort`, `paused`, model `pools` (`claude`, `codex`, `agy`, `deepseek`: `on` | `low` | `off`), and active `meters`.
- `agentpad_list_agents`: returns active sessions (with nested `subagents`, 10-minute/TTL `stale` state, `stop_requested`, and `acknowledged`), pending questions, meters, and steering.

You can do the same from shell scripts, Makefiles, or custom hooks with `~/.agentboard/bin` on your `PATH`:

```bash
agentpad working "scoring layout" --name "design-eval 5615" --harness codex --model gpt-6.2-sol \
  --task 5615 --step design_eval --progress 60 --ttl 10m --open http://127.0.0.1:8765/tasks/5615
QID=$(agentpad ask "Rollout mode?" "Canary" "Full" --recommended 0 --default 0 --timeout 15m --async)
agentpad answer "$QID" --json                # includes answered_by ("key" vs "timeout") and human
agentpad alert "main is broken (#5615)" --level red --sticky --open https://github.com/org/repo/actions
agentpad meter claude-quota 82 --max 100 --warn 80
agentpad meter aws-today 46 --max 200 --unit '$'
agentpad mode --pool codex=low --pool deepseek=off
agentpad check                                # JSON {paused, stop_requested} between steps
agentpad list --json                          # JSON {agents, count, questions, meters, steering}
agentpad instructions --harness codex         # print ready-to-paste AGENTS.md / system-prompt block
agentpad run --name nightly --tool ci -- make test
```

Prompt snippets for `CLAUDE.md` or `.cursor/rules` and the JSON file format live in [docs/AGENT_INSTRUCTIONS.md](docs/AGENT_INSTRUCTIONS.md). Machine-readable summaries are in [AGENTS.md](AGENTS.md) and [llms.txt](llms.txt).

## Settings

Optional `~/.agentboard/config.json`:

```json
{
  "fps": 6,
  "animations": true,
  "shows": true,
  "idleShows": true,
  "idleSeconds": 120,
  "doneSeconds": 45,
  "launchpad": true,
  "launchpadCwd": "~/projects",
  "launchers": ["claude", "agy", "codex", "copilot", "gemini", "cursor", "vscode", "iterm", "terminal"]
}
```

Built-in launcher IDs: `claude`, `agy`, `codex`, `copilot`, `gemini`, `aider`, `cursor`, `vscode`, `zed`, `windsurf`, `iterm`, `wt`, `ghostty`, `warp`, `terminal`, `pwsh`, or any command in your `PATH`.

## Building from source

Building the plugin yourself requires the [.NET 10 SDK](https://dotnet.microsoft.com/download):

```bash
dotnet run --project tests/AgentPad.Tests     # 46 unit & adversarial tests (core, renderer, subagent view, prompts, pools, alerts, cat shows, perf)
bash tests/hooks-test.sh                      # 68 hook, CLI, async ask, MCP, harness instructions, meter, alert, install, and uninstall tests
dotnet build -c Release src/AgentPadPlugin    # builds and hot-reloads into Logi Plugin Service
bash scripts/pack.sh                          # writes dist/AgentPad.lplug4 + .lp5 profiles + OS archives
```

## Problems or feedback

Run into "Action not available", a terminal that won't focus, or a hook snag? Please open an issue at [github.com/rickcrawford/agentpad/issues](https://github.com/rickcrawford/agentpad/issues).

## License

Plugin packaging follows Logitech's [Actions SDK](https://github.com/Logitech/actions-sdk). See [RELEASE_NOTES.md](RELEASE_NOTES.md) for version history. MIT License; see [LICENSE](LICENSE).
