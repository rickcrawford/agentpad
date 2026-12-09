#!/usr/bin/env bash
# Feeds hooks/agent-status realistic payloads from each tool and checks the slot files it writes.
# Runs against a throwaway HOME; touches nothing real.  Usage: bash tests/hooks-test.sh
set -u
HERE="$(cd "$(dirname "$0")/.." && pwd)"
HOOK="$HERE/hooks/agent-status"
export HOME="$(mktemp -d)"
SLOTS="$HOME/.agentboard/slots"
pass=0; fail=0

check() { # check <description> <file-key> <jq expression that must be true>
  local f="$SLOTS/$2.json"
  if [ -f "$f" ] && [ "$(jq -r "$3" "$f" 2>/dev/null)" = "true" ]; then pass=$((pass+1)); echo "  ok   $1"
  else fail=$((fail+1)); echo "  FAIL $1"; [ -f "$f" ] && jq -c . "$f" || echo "       (no file $2.json)"; fi
}
gone() {
  if [ ! -f "$SLOTS/$2.json" ]; then pass=$((pass+1)); echo "  ok   $1"; else fail=$((fail+1)); echo "  FAIL $1 (file still there)"; fi
}
claude() { printf '%s' "$1" | "$HOOK" claude; }

echo "Claude Code"
claude '{"hook_event_name":"SessionStart","session_id":"c1","cwd":"/Users/me/code/myapp"}'
check "session start → idle" c1 '.state=="idle" and .project=="myapp" and .kind=="session"'
claude '{"hook_event_name":"UserPromptSubmit","session_id":"c1","cwd":"/Users/me/code/myapp"}'
check "prompt → running" c1 '.state=="running"'
claude '{"hook_event_name":"PreToolUse","session_id":"c1","cwd":"/Users/me/code/myapp","tool_name":"Bash","tool_input":{"command":"npm test"}}'
claude '{"hook_event_name":"PreToolUse","session_id":"c1","cwd":"/Users/me/code/myapp","tool_name":"Edit"}'
check "tool calls → beats and detail" c1 '(.beats|length)==2 and .detail=="Edit" and .state=="running"'
SINCE="$(jq .since "$SLOTS/c1.json")"
sleep 1
claude '{"hook_event_name":"PreToolUse","session_id":"c1","cwd":"/Users/me/code/myapp","tool_name":"Read"}'
check "same state keeps 'since'" c1 ".since==$SINCE"
claude '{"hook_event_name":"SubagentStart","session_id":"c1","agent_id":"ag7","agent_type":"code-reviewer","cwd":"/Users/me/code/myapp"}'
check "sub-agent gets its own slot" c1--ag7 '.kind=="subagent" and .agent_type=="code-reviewer" and .state=="running"'
claude '{"hook_event_name":"PreToolUse","session_id":"c1","agent_id":"ag7","agent_type":"code-reviewer","cwd":"/Users/me/code/myapp","tool_name":"Grep"}'
check "sub-agent tool call lands on the sub-agent" c1--ag7 '(.beats|length)==1 and .detail=="Grep"'
check "…not on the parent" c1 '(.beats|length)==3'
claude '{"hook_event_name":"PermissionRequest","session_id":"c1","cwd":"/Users/me/code/myapp","tool_name":"Bash"}'
check "permission request → needs you" c1 '.state=="needs_you" and .detail=="Bash" and .event=="PermissionRequest"'
claude '{"hook_event_name":"Notification","session_id":"c1","cwd":"/Users/me/code/myapp","notification_type":"auth_success","message":"ok"}'
check "irrelevant notification ignored" c1 '.state=="needs_you"'
claude '{"hook_event_name":"SubagentStop","session_id":"c1","agent_id":"ag7","agent_type":"code-reviewer","cwd":"/Users/me/code/myapp","last_assistant_message":"LGTM, two nits"}'
check "sub-agent stop → done with summary" c1--ag7 '.state=="done" and .detail=="LGTM, two nits"'
claude '{"hook_event_name":"Stop","session_id":"c1","cwd":"/Users/me/code/myapp","last_assistant_message":"All tests pass.\nPushed."}'
check "stop → done, message on one line" c1 '.state=="done" and .detail=="All tests pass. Pushed."'
claude '{"hook_event_name":"StopFailure","session_id":"c1","cwd":"/Users/me/code/myapp","error_type":"rate_limit"}'
check "API failure → error" c1 '.state=="error" and .detail=="rate_limit"'
claude '{"hook_event_name":"Notification","session_id":"c1","cwd":"/Users/me/code/myapp","notification_type":"idle_prompt","message":"Claude is waiting for your input"}'
check "idle prompt → done" c1 '.state=="done"'
claude '{"hook_event_name":"SessionEnd","session_id":"c1","cwd":"/Users/me/code/myapp","reason":"prompt_input_exit"}'
gone "session end removes the session" c1
gone "…and its sub-agents" c1--ag7
claude '{"hook_event_name":"Notification","session_id":"c1","cwd":"/Users/me/code/myapp","notification_type":"idle_prompt","message":"Claude is waiting for your input"}'
gone "trailing idle_prompt does not resurrect finished session" c1

echo "Codex"
"$HOOK" codex "" '{"type":"agent-turn-complete","thread-id":"th-9","cwd":"/Users/me/code/api","last-assistant-message":"Migration added"}'
check "notify turn complete → done" th-9 '.tool=="codex" and .state=="done" and .detail=="Migration added"'
printf '%s' '{"hook_event_name":"PreToolUse","session_id":"th-9","cwd":"/Users/me/code/api","tool_name":"shell"}' | "$HOOK" codex
check "codex hook tool call → running" th-9 '.state=="running" and .detail=="shell"'

echo "Antigravity CLI"
printf '%s' '{"hookEventName":"PreInvocation","conversationId":"conv-1","cwd":"/Users/me/code/web","workspacePaths":["/Users/me/code/web"]}' | "$HOOK" agy
check "agy invocation → running" conv-1 '.tool=="agy" and .state=="running" and .project=="web"'
printf '%s' '{"hookEventName":"PreToolUse","conversationId":"conv-1","cwd":"/Users/me/code/web","toolCall":{"id":"t1","name":"edit_file","args":{}}}' | "$HOOK" agy
check "agy tool call → beat + tool name" conv-1 '.detail=="edit_file" and (.beats|length)==1'
printf '%s' '{"hookEventName":"Stop","conversationId":"conv-1","cwd":"/Users/me/code/web","terminationReason":"error","error":"model overloaded"}' | "$HOOK" agy
check "agy stop with error → error" conv-1 '.state=="error" and .detail=="model overloaded"'
printf '%s' '{"hookEventName":"Stop","conversationId":"conv-1","cwd":"/Users/me/code/web","terminationReason":"completed","fullyIdle":true}' | "$HOOK" agy
check "agy clean stop → done" conv-1 '.state=="done"'

echo "Gemini CLI"
printf '%s' '{"hook_event_name":"Notification","session_id":"g1","cwd":"/Users/me/code/cli","notification_type":"ToolPermission","message":"Allow run_shell_command?"}' | "$HOOK" gemini
check "gemini permission notification → needs you" g1 '.state=="needs_you" and .detail=="Allow run_shell_command?"'

echo "GitHub Copilot"
copilot() { printf '%s' "$1" | "$HOOK" copilot; }
copilot '{"hook_event_name":"UserPromptSubmit","session_id":"gh1","timestamp":1796755209279,"cwd":"/Users/me/code/site","prompt":"ping"}'
check "copilot prompt → running" gh1 '.tool=="copilot" and .state=="running" and .project=="site"'
copilot '{"hook_event_name":"SessionStart","session_id":"gh1","timestamp":1796755206069,"cwd":"/Users/me/code/site","source":"new","initial_prompt":"ping"}'
check "late SessionStart keeps the session running" gh1 '.state=="running"'
copilot '{"hook_event_name":"PreToolUse","session_id":"gh1","cwd":"/Users/me/code/site","tool_name":"Bash","tool_input":{"command":"echo pong"}}'
check "copilot tool call → beat + tool name" gh1 '.detail=="Bash" and (.beats|length)==1'
copilot '{"hook_event_name":"Notification","session_id":"gh1","cwd":"/Users/me/code/site","notification_type":"permission_prompt","message":"Allow Bash?"}'
check "copilot permission prompt → needs you" gh1 '.state=="needs_you" and .detail=="Allow Bash?"'
copilot '{"hook_event_name":"Stop","session_id":"gh1","cwd":"/Users/me/code/site","transcript_path":"/tmp/t.jsonl","stop_reason":"end_turn","stop_hook_active":false}'
check "copilot stop → done" gh1 '.state=="done"'
copilot '{"hook_event_name":"SessionStart","session_id":"gh2","cwd":"/Users/me/code/site","source":"new"}'
check "copilot first SessionStart → idle" gh2 '.state=="idle"'
copilot '{"hook_event_name":"SessionEnd","session_id":"gh1","cwd":"/Users/me/code/site","reason":"complete"}'
gone "copilot session end removes the slot" gh1


echo "agentpad CLI"
AP="$HERE/hooks/agentpad"
mkdir -p "$HOME/work/myrepo" && cd "$HOME/work/myrepo"
"$AP" working "refactoring auth" --tool cursor
check "working → running, default id tool-folder" cursor-myrepo '.state=="running" and .tool=="cursor" and .project=="myrepo" and .detail=="refactoring auth" and (.beats|length)==1 and .pid==0'
"$AP" wait "OK to drop users_old?" --tool cursor
check "wait → needs you with the question" cursor-myrepo '.state=="needs_you" and .detail=="OK to drop users_old?"'
"$AP" working "scanning" --tool cursor --parent cursor-myrepo --id scan1 --role explorer
check "sub-agent via --parent/--role" cursor-myrepo--scan1 '.kind=="subagent" and .agent_type=="explorer" and .state=="running"'
"$AP" done "found 3 call sites" --tool cursor --parent cursor-myrepo --id scan1 --role explorer
check "sub-agent done" cursor-myrepo--scan1 '.state=="done" and .detail=="found 3 call sites"'
"$AP" done "auth refactored" --tool cursor
check "done → done with summary" cursor-myrepo '.state=="done" and .detail=="auth refactored"'
"$AP" error "tests failed" --tool cursor
check "error → error" cursor-myrepo '.state=="error" and .detail=="tests failed"'
AGENTPAD_ID=job7 AGENTPAD_TOOL=ci AGENTPAD_NAME="nightly build" "$AP" working
check "env vars work, custom title" job7 '.tool=="ci" and .project=="nightly build"'
OUT="$("$AP" run --id runok --name "unit tests" --tool ci -- sh -c 'echo one; echo two')"; CODE=$?
[ "$OUT" = $'one\ntwo' ] && [ $CODE -eq 0 ] && { pass=$((pass+1)); echo "  ok   run passes output through"; } || { fail=$((fail+1)); echo "  FAIL run output: $OUT ($CODE)"; }
check "run success → done" runok '.state=="done" and .project=="unit tests" and (.beats|length)>=1'
"$AP" run --id runbad --tool ci -- sh -c 'echo boom; exit 3' >/dev/null; CODE=$?
[ $CODE -eq 3 ] && { pass=$((pass+1)); echo "  ok   run passes the exit code through"; } || { fail=$((fail+1)); echo "  FAIL exit code $CODE"; }
check "run failure → error" runbad '.state=="error" and .detail=="exit 3"'
LIST="$("$AP" list)"
echo "$LIST" | grep -q "explorer" && echo "$LIST" | grep -q "nightly build" && { pass=$((pass+1)); echo "  ok   list shows agents and sub-agents"; } || { fail=$((fail+1)); echo "  FAIL list:"; echo "$LIST"; }
"$AP" end --tool cursor
gone "end removes the agent and its sub-agents" cursor-myrepo--scan1

"$AP" working "indexing 320 files" --tool claude --progress 65
check "progress bar saved on slot" claude-myrepo '.progress==65 and .state=="running"'

MODE_JSON="$("$AP" mode careful --effort deep)"
echo "$MODE_JSON" | jq -e '.mode=="careful" and .effort=="deep"' >/dev/null && { pass=$((pass+1)); echo "  ok   mode sets autonomy & effort"; } || { fail=$((fail+1)); echo "  FAIL mode: $MODE_JSON"; }

(
  for _ in $(seq 1 40); do
    qf="$(ls "$HOME/.agentboard/questions"/q-*.json 2>/dev/null | head -n 1 || true)"
    if [ -n "$qf" ]; then
      qid="$(jq -r .id "$qf")"
      mkdir -p "$HOME/.agentboard/answers"
      printf '{"id":"%s","selected_index":0,"selected_option":"Postgres","recommended":true,"cancelled":false,"via":"keypad"}' "$qid" > "$HOME/.agentboard/answers/$qid.json"
      exit 0
    fi
    sleep 0.05
  done
) &
ANS="$("$AP" ask "Database?" "Postgres" "SQLite" "MySQL" --recommended 0 --timeout 5)"
[ "$ANS" = "Postgres" ] && { pass=$((pass+1)); echo "  ok   agentpad ask round-trips keypad answer"; } || { fail=$((fail+1)); echo "  FAIL ask: $ANS"; }

echo "MCP Server"
MCP_OUT="$(printf '%s\n%s\n%s\n' \
  '{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2024-11-05"}}' \
  '{"jsonrpc":"2.0","id":2,"method":"tools/list","params":{}}' \
  '{"jsonrpc":"2.0","id":3,"method":"tools/call","params":{"name":"agentpad_get_steering","arguments":{}}}' \
  | "$AP" mcp)"
echo "$MCP_OUT" | grep -q '"agentpad_ask"' && echo "$MCP_OUT" | grep -q 'careful' \
  && { pass=$((pass+1)); echo "  ok   MCP stdio initialize, tools/list, and agentpad_get_steering"; } \
  || { fail=$((fail+1)); echo "  FAIL MCP output: $MCP_OUT"; }

cd "$HERE"

echo "Robustness"
OUT="$(printf 'not json at all' | "$HOOK" claude; echo "exit=$?")"
[ "$OUT" = "exit=0" ] && { pass=$((pass+1)); echo "  ok   garbage input: silent, exit 0"; } || { fail=$((fail+1)); echo "  FAIL garbage input printed: $OUT"; }
OUT="$(printf '%s' '{"hook_event_name":"PreToolUse","session_id":"q1","cwd":"/x/y"}' | "$HOOK" claude)"
[ -z "$OUT" ] && { pass=$((pass+1)); echo "  ok   no stdout on success"; } || { fail=$((fail+1)); echo "  FAIL printed: $OUT"; }
printf '%s' '{"hook_event_name":"PreToolUse","session_id":"../../etc/evil","cwd":"/x/y"}' | "$HOOK" claude
[ -f "$SLOTS/.._.._etc_evil.json" ] && [ ! -e "$HOME/etc" ] && { pass=$((pass+1)); echo "  ok   path traversal in session id neutralised"; } || { fail=$((fail+1)); echo "  FAIL traversal"; ls -la "$SLOTS"; }
printf '%s' '{"hook_event_name":"PreToolUse","session_id":"q2","cwd":"/x/$(touch /tmp/agentpad-pwned)","tool_name":"`id`"}' | "$HOOK" claude
[ ! -e /tmp/agentpad-pwned ] && { pass=$((pass+1)); echo "  ok   shell metacharacters in payload are inert"; } || { fail=$((fail+1)); echo "  FAIL command injection"; rm -f /tmp/agentpad-pwned; }
[ "$(stat -c %a "$SLOTS/q1.json" 2>/dev/null || stat -f %Lp "$SLOTS/q1.json")" = "600" ] && { pass=$((pass+1)); echo "  ok   slot files are owner-only"; } || { fail=$((fail+1)); echo "  FAIL permissions"; }

echo "Installer"
mkdir -p "$HOME/Downloads" "$HOME/.claude" "$HOME/.copilot"
printf '{"theme":"dark"}\n' > "$HOME/.claude/settings.json"
AGENTPAD_SKIP_OPEN=1 bash "$HERE/scripts/install.sh" --with-mcp >/dev/null
[ -f "$HOME/Downloads/AgentPad/AgentPad-Keypad.lp5" ] && [ -f "$HOME/Downloads/AgentPad/AgentPad-Dialpad.lp5" ] \
  && jq -e '.theme=="dark" and (.hooks.SessionStart|length)>=1' "$HOME/.claude/settings.json" >/dev/null \
  && jq -e '.mcpServers.agentpad.args==["mcp"]' "$HOME/.claude.json" >/dev/null \
  && { pass=$((pass+1)); echo "  ok   install.sh exports Downloads/AgentPad/*.lp5 and merges hooks (Claude, Copilot) + MCP"; } \
  || { fail=$((fail+1)); echo "  FAIL install.sh"; }

AGENTPAD_SKIP_OPEN=1 bash "$HERE/uninstall.sh" >/dev/null
[ ! -d "$HOME/Downloads/AgentPad" ] && [ ! -d "$HOME/.agentboard/bin" ] \
  && jq -e '.theme=="dark" and (.hooks // null)==null' "$HOME/.claude/settings.json" >/dev/null \
  && jq -e '(.mcpServers.agentpad // null)==null' "$HOME/.claude.json" >/dev/null \
  && { pass=$((pass+1)); echo "  ok   uninstall.sh removes Downloads/AgentPad, bin, hooks (Claude, Copilot), and MCP"; } \
  || { fail=$((fail+1)); echo "  FAIL uninstall.sh"; }

echo
echo "$pass passed, $fail failed"
rm -rf "$HOME"
[ "$fail" -eq 0 ]
