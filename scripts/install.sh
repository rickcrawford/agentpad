#!/usr/bin/env bash
# AgentPad installer: installs the hook script and wires it into every agent CLI it finds.
#
#   bash scripts/install.sh              install / update hooks (and open AgentPad.lplug4 if bundled)
#   bash scripts/install.sh --with-mcp   also register the AgentPad MCP server in Claude/Cursor/Antigravity
#   bash scripts/install.sh --hooks-only install / update hooks only
#   bash scripts/install.sh --dry-run    show what would change, change nothing
#   bash scripts/install.sh --uninstall  remove AgentPad's hooks & MCP entry (leaves your others alone)
#
# Each config file is backed up to <file>.agentpad.bak before it's changed.
set -euo pipefail

MODE=install
HOOKS_ONLY=false
WITH_MCP=false
for a in "$@"; do
  case "$a" in
    --dry-run) MODE=dry ;;
    --uninstall) MODE=uninstall ;;
    --hooks-only) HOOKS_ONLY=true ;;
    --with-mcp) WITH_MCP=true ;;
    -h|--help) sed -n 2,11p "$0"; exit 0 ;;
    *) echo "unknown option: $a" >&2; exit 2 ;;
  esac
done

HERE="$(cd "$(dirname "$0")/.." && pwd)"
BIN="$HOME/.agentboard/bin/agent-status"
MARK="agentboard/bin/agent-status"

command -v jq >/dev/null || { echo "AgentPad needs jq:  brew install jq" >&2; exit 1; }

say() { printf '%s\n' "$*"; }

# write <file> <new-content>: backs up, writes atomically (or prints the diff in dry-run mode).
write() {
  local file="$1" new="$2"
  local old=""; [ -f "$file" ] && old="$(cat "$file")"
  if [ "$old" = "$new" ]; then say "  unchanged  $file"; return; fi
  if [ "$MODE" = dry ]; then
    say "  would update $file"
    diff <(printf '%s\n' "$old") <(printf '%s\n' "$new") | sed 's/^/      /' || true
    return
  fi
  mkdir -p "$(dirname "$file")"
  [ -f "$file" ] && cp -p "$file" "$file.agentpad.bak"
  printf '%s\n' "$new" > "$file.agentpad.tmp" && mv "$file.agentpad.tmp" "$file"
  say "  updated    $file"
}

read_json() { [ -s "$1" ] && cat "$1" || echo '{}'; }

# Claude / Codex / Gemini share the {"hooks": {Event: [{matcher?, hooks: [{type, command}]}]}} shape.
# merge_hooks <json> <tool> <timeout> <name-field?> <event[:matcher]>...
merge_hooks() {
  local json="$1" tool="$2" timeout="$3" named="$4"; shift 4
  local cmd="\"$BIN\" $tool"
  local events; events="$(printf '%s\n' "$@" | jq -R . | jq -s .)"
  printf '%s' "$json" | jq --arg cmd "$cmd" --arg mark "$MARK" --argjson events "$events" \
    --argjson timeout "$timeout" --argjson named "$named" '
    def ours: any(.hooks[]?; (.command // "") | contains($mark));
    reduce $events[] as $e (.;
      ($e | split(":")) as [$event, $matcher] |
      .hooks[$event] = (
        ((.hooks[$event] // []) | map(select(ours | not))) +
        [ ({ hooks: [ ({ type: "command", command: $cmd, timeout: $timeout }
                      + (if $named then { name: "agentpad" } else {} end)) ] }
           + (if $matcher then { matcher: $matcher } else {} end)) ]
      ))'
}

remove_hooks() {
  printf '%s' "$1" | jq --arg mark "$MARK" '
    def ours: any(.hooks[]?; (.command // "") | contains($mark));
    if .hooks then
      .hooks |= (with_entries(.value |= map(select(ours | not))) | with_entries(select(.value | length > 0)))
      | if .hooks == {} then del(.hooks) else . end
    else . end'
}

# ── 1. hook script, CLI & MCP server ──────────────────────────────────────────
say "Hook script & CLI"
if [ "$MODE" = install ]; then
  mkdir -p "$(dirname "$BIN")" "$HOME/.agentboard/slots" "$HOME/.agentboard/questions" "$HOME/.agentboard/answers"
  chmod 700 "$HOME/.agentboard"
  install -m 755 "$HERE/hooks/agent-status" "$BIN"
  install -m 755 "$HERE/hooks/agentpad" "$(dirname "$BIN")/agentpad"
  install -m 755 "$HERE/hooks/agentpad-mcp.py" "$(dirname "$BIN")/agentpad-mcp.py"
  say "  installed  $BIN"
  say "  installed  $(dirname "$BIN")/agentpad   (CLI + MCP server: 'agentpad mcp')"
elif [ "$MODE" = dry ]; then
  say "  would install $BIN, $(dirname "$BIN")/agentpad, and $(dirname "$BIN")/agentpad-mcp.py"
fi

# ── 2. Claude Code ────────────────────────────────────────────────────────────
if [ -d "$HOME/.claude" ] || command -v claude >/dev/null; then
  say "Claude Code"
  f="$HOME/.claude/settings.json"; j="$(read_json "$f")"
  if [ "$MODE" = uninstall ]; then write "$f" "$(remove_hooks "$j")"
  else write "$f" "$(merge_hooks "$j" claude 5 false \
      SessionStart UserPromptSubmit PreToolUse:* PostToolUseFailure:* PermissionRequest:* PermissionDenied:* \
      Notification SubagentStart SubagentStop Stop StopFailure SessionEnd)"; fi
fi

# ── 3. Codex CLI ──────────────────────────────────────────────────────────────
if [ -d "$HOME/.codex" ] || command -v codex >/dev/null; then
  say "Codex CLI"
  f="$HOME/.codex/hooks.json"; j="$(read_json "$f")"
  if [ "$MODE" = uninstall ]; then write "$f" "$(remove_hooks "$j")"
  else write "$f" "$(merge_hooks "$j" codex 5 false SessionStart UserPromptSubmit PreToolUse:* Stop)"; fi

  # `notify` gives the final message of each turn. Top-level TOML keys must come before any [table].
  t="$HOME/.codex/config.toml"; old=""; [ -f "$t" ] && old="$(cat "$t")"
  line="notify = [\"$BIN\", \"codex\", \"\"]"
  if [ "$MODE" = uninstall ]; then
    write "$t" "$(printf '%s\n' "$old" | grep -v "$MARK" || true)"
  elif printf '%s\n' "$old" | grep -q "$MARK"; then
    say "  unchanged  $t"
  elif printf '%s\n' "$old" | grep -Eq '^[[:space:]]*notify[[:space:]]*='; then
    say "  note: $t already sets notify; leaving it. Turn-complete still arrives via the Stop hook."
  else
    write "$t" "$(printf '%s\n%s' "$line" "$old")"
  fi
fi

# ── 4. Antigravity CLI (agy) ──────────────────────────────────────────────────
if [ -d "$HOME/.gemini/antigravity-cli" ] || command -v agy >/dev/null; then
  say "Antigravity CLI"
  f="$HOME/.gemini/config/hooks.json"; j="$(read_json "$f")"
  if [ "$MODE" = uninstall ]; then
    write "$f" "$(printf '%s' "$j" | jq 'del(.agentpad)')"
  else
    write "$f" "$(printf '%s' "$j" | jq --arg cmd "\"$BIN\" agy" '
      def h($ev): { type: "command", command: ($cmd + " " + $ev), timeout: 5 };
      .agentpad = {
        enabled: true,
        SessionStart: [h("SessionStart")], PreInvocation: [h("PreInvocation")], Stop: [h("Stop")],
        PreToolUse: [{ matcher: ".*", hooks: [h("PreToolUse")] }],
        PostToolUse: [{ matcher: ".*", hooks: [h("PostToolUse")] }]
      }')"
  fi
fi

# ── 5. Gemini CLI ─────────────────────────────────────────────────────────────
if [ -f "$HOME/.gemini/settings.json" ] || command -v gemini >/dev/null; then
  say "Gemini CLI"
  f="$HOME/.gemini/settings.json"; j="$(read_json "$f")"
  if [ "$MODE" = uninstall ]; then write "$f" "$(remove_hooks "$j")"
  else write "$f" "$(merge_hooks "$j" gemini 5000 true \
      SessionStart:* BeforeAgent:* BeforeTool:* AfterAgent:* Notification:* SessionEnd:*)"; fi
fi

# ── 6. GitHub Copilot ─────────────────────────────────────────────────────────
# Copilot CLI, the GitHub Copilot app, and VS Code agent mode read every file in hooks/, so AgentPad owns one.
COPILOT_DIR="${COPILOT_HOME:-$HOME/.copilot}"
if [ -d "$COPILOT_DIR" ] || command -v copilot >/dev/null; then
  say "GitHub Copilot"
  f="$COPILOT_DIR/hooks/agentpad.json"
  if [ "$MODE" = uninstall ]; then
    if [ -f "$f" ]; then rm -f "$f"; say "  removed    $f"; fi
  else
    write "$f" "$(jq -n --arg cmd "\"$BIN\" copilot" '
      { version: 1,
        hooks: ([ "SessionStart", "UserPromptSubmit", "PreToolUse", "PostToolUseFailure", "Notification",
                  "SubagentStart", "SubagentStop", "Stop", "SessionEnd" ]
                | map({ key: ., value: [{ type: "command", bash: $cmd, timeoutSec: 5 }] }) | from_entries) }')"
  fi
fi

# ── 7. Opt-in MCP registration (--with-mcp, or cleaned up on --uninstall) ─────
if [ "$WITH_MCP" = true ] || [ "$MODE" = uninstall ]; then
  AP_CMD="$(dirname "$BIN")/agentpad"
  for mcp_file in "$HOME/.claude.json" "$HOME/.cursor/mcp.json" "$HOME/.gemini/antigravity/mcp_config.json"; do
    if [ "$MODE" = uninstall ]; then
      [ -f "$mcp_file" ] || continue
      j="$(read_json "$mcp_file")"
      if printf '%s' "$j" | jq -e '.mcpServers.agentpad' >/dev/null 2>&1; then
        say "MCP ($mcp_file)"
        write "$mcp_file" "$(printf '%s' "$j" | jq 'del(.mcpServers.agentpad)')"
      fi
    elif [ -d "$(dirname "$mcp_file")" ] || [ -f "$mcp_file" ]; then
      say "MCP ($mcp_file)"
      j="$(read_json "$mcp_file")"
      write "$mcp_file" "$(printf '%s' "$j" | jq --arg cmd "$AP_CMD" '.mcpServers = ((.mcpServers // {}) + { agentpad: { command: $cmd, args: ["mcp"] } })')"
    fi
  done
fi

say ""
LPLUG=""
if [ -f "$HERE/AgentPad.lplug4" ]; then LPLUG="$HERE/AgentPad.lplug4"
elif [ -f "$HERE/dist/AgentPad.lplug4" ]; then LPLUG="$HERE/dist/AgentPad.lplug4"; fi

VISIBLE_BASE="$HOME"
[ -d "$HOME/Downloads" ] && VISIBLE_BASE="$HOME/Downloads"
VISIBLE_DIR="$VISIBLE_BASE/AgentPad"
VISIBLE_LPLUG="$LPLUG"
VISIBLE_KEYPAD="$HERE/profiles/AgentPad-Keypad.lp5"
LOGI_PLUGINS_DIR="$HOME/Library/Application Support/Logi/LogiPluginService/Plugins"

if [ "$MODE" = uninstall ]; then
  if [ "$(uname -s)" = Darwin ] && [ "${AGENTPAD_SKIP_OPEN:-0}" != "1" ] && command -v open >/dev/null 2>&1; then
    open "loupedeck:plugin/AgentPad/uninstall" >/dev/null 2>&1 || true
    sleep 1
  fi
  if [ -d "$LOGI_PLUGINS_DIR/AgentPad" ] || [ -f "$LOGI_PLUGINS_DIR/AgentPad.link" ] || [ -f "$LOGI_PLUGINS_DIR/AgentPadPlugin.link" ]; then
    say "Logi Options+ plugin"
    rm -rf "$LOGI_PLUGINS_DIR/AgentPad" "$LOGI_PLUGINS_DIR/AgentPad.link" "$LOGI_PLUGINS_DIR/AgentPadPlugin.link"
    say "  removed    $LOGI_PLUGINS_DIR/AgentPad"
  fi
  rm -rf "$VISIBLE_DIR" "$HOME/.agentboard/bin" "$HOME/.agentboard/release"
fi

if [ "$HOOKS_ONLY" = false ] && { [ -n "$LPLUG" ] || [ -f "$HERE/profiles/AgentPad-Keypad.lp5" ]; }; then
  if [ "$MODE" = install ]; then
    say "Logi Options+ files (visible in Finder)"
    mkdir -p "$VISIBLE_DIR"
    if [ -n "$LPLUG" ]; then
      cp -f "$LPLUG" "$VISIBLE_DIR/AgentPad.lplug4"
      VISIBLE_LPLUG="$VISIBLE_DIR/AgentPad.lplug4"
      say "  saved      $VISIBLE_LPLUG"
    fi
    for p in AgentPad-Keypad.lp5 AgentPad-Dialpad.lp5; do
      if [ -f "$HERE/profiles/$p" ]; then
        cp -f "$HERE/profiles/$p" "$VISIBLE_DIR/$p"
        say "  saved      $VISIBLE_DIR/$p"
      fi
    done
    [ -f "$VISIBLE_DIR/AgentPad-Keypad.lp5" ] && VISIBLE_KEYPAD="$VISIBLE_DIR/AgentPad-Keypad.lp5"
    say ""
  elif [ "$MODE" = dry ]; then
    say "Logi Options+ files"
    say "  would save AgentPad.lplug4 and .lp5 profiles to $VISIBLE_DIR/"
    say ""
  fi
fi

if [ -n "$VISIBLE_LPLUG" ] && [ "$HOOKS_ONLY" = false ] && [ "${AGENTPAD_SKIP_OPEN:-0}" != "1" ]; then
  if [ "$MODE" = install ] && [ "$(uname -s)" = Darwin ] && command -v open >/dev/null 2>&1; then
    say "Logi Options+ plugin"
    BUNDLE_VER="$(unzip -p "$VISIBLE_LPLUG" metadata/LoupedeckPackage.yaml 2>/dev/null | awk '/^version:/ { print $2; exit }' || true)"
    INSTALLED_VER=""
    if [ -f "$LOGI_PLUGINS_DIR/AgentPad/metadata/LoupedeckPackage.yaml" ]; then
      INSTALLED_VER="$(awk '/^version:/ { print $2; exit }' "$LOGI_PLUGINS_DIR/AgentPad/metadata/LoupedeckPackage.yaml" || true)"
    fi

    # Extract directly into LogiPluginService/Plugins/AgentPad and hot-reload in place.
    # Never call 'loupedeck:plugin/AgentPad/uninstall' during an upgrade: uninstalling turns active
    # keypad buttons into orange warning triangles and drops .lplug4 prompts on cold UI startups.
    if command -v unzip >/dev/null 2>&1 && mkdir -p "$LOGI_PLUGINS_DIR" 2>/dev/null; then
      STAGE_DIR="$LOGI_PLUGINS_DIR/.AgentPad.stage.$$"
      rm -rf "$STAGE_DIR"
      mkdir -p "$STAGE_DIR"
      if unzip -qo "$VISIBLE_LPLUG" -d "$STAGE_DIR" 2>/dev/null; then
        rm -rf "$LOGI_PLUGINS_DIR/AgentPad" "$LOGI_PLUGINS_DIR/agentpad"
        mv "$STAGE_DIR" "$LOGI_PLUGINS_DIR/AgentPad"
        if [ -d "/Applications/Utilities/LogiPluginService.app" ] && ! pgrep -x LogiPluginService >/dev/null 2>&1; then
          open -g "/Applications/Utilities/LogiPluginService.app" >/dev/null 2>&1 || true
          sleep 2
        fi
        open "loupedeck:plugin/AgentPad/reload" >/dev/null 2>&1 || true
        if [ -n "$INSTALLED_VER" ] && [ -n "$BUNDLE_VER" ] && [ "$INSTALLED_VER" != "$BUNDLE_VER" ]; then
          say "  upgraded   AgentPad ($INSTALLED_VER -> $BUNDLE_VER) and hot-reloaded in LogiPluginService"
        else
          say "  installed  $LOGI_PLUGINS_DIR/AgentPad (${BUNDLE_VER:-latest}) and hot-reloaded"
        fi
      else
        rm -rf "$STAGE_DIR"
        open "$VISIBLE_LPLUG" || say "  note: double-click $VISIBLE_LPLUG in Finder to install in Logi Options+"
        say "  opened     $VISIBLE_LPLUG"
      fi
    else
      open "$VISIBLE_LPLUG" || say "  note: double-click $VISIBLE_LPLUG in Finder to install in Logi Options+"
      say "  opened     $VISIBLE_LPLUG"
    fi
    say ""
  elif [ "$MODE" = dry ]; then
    say "Logi Options+ plugin"
    say "  would install $VISIBLE_DIR/AgentPad.lplug4 into $LOGI_PLUGINS_DIR/AgentPad and hot-reload"
    say ""
  fi
fi

case "$MODE" in
  install)
    if [ -f "$VISIBLE_KEYPAD" ] && [ "$HOOKS_ONLY" = false ]; then
      say "Logi Options+ layout"
      say "  1-key setup:  drag 'AgentPad Workspace (all 9 keys)' onto any single key"
      say "  Full profile: click '+' -> Import Profile and pick:"
      say "                $VISIBLE_KEYPAD"
      say ""
    fi
    say "Done. Restart running agent sessions so they pick up the hooks."
    case ":$PATH:" in
      *":$HOME/.agentboard/bin:"*) ;;
      *) say "To use the agentpad CLI from anywhere, add this to ~/.zshrc:"
         say "  export PATH=\"\$HOME/.agentboard/bin:\$PATH\"" ;;
    esac ;;
  dry)       say "Dry run: nothing changed." ;;
  uninstall) say "AgentPad plugin, Downloads/AgentPad, and hooks removed. (~/.agentboard/config.json kept if present.)" ;;
esac
