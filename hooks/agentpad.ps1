# agentpad.ps1: Windows CLI to put any agent, script, or CI job onto AgentPad.
$ErrorActionPreference = 'Stop'

function Show-Usage {
    @"
agentpad: control, query, and answer coding agents from a Logitech MX Creative Keypad & Dialpad.

  agentpad working ["task"] [--progress N] [--ttl SEC]  running (optional progress bar & dead-man TTL)
  agentpad wait    ["question"]                         needs you (amber key, sleeping cat)
  agentpad done    ["summary"]                          finished (green key, sparkles)
  agentpad error   ["reason"] [--sticky]                stopped with an error (red key; --sticky stays until pressed)
  agentpad alert   "<msg>" [--level red|amber] [--sticky]  sticky incident alert (sets acknowledged=true on press)
  agentpad meter   <name> <val> [--max N] [--warn N] [--unit STR] [--clear]  quota or spend gauge
  agentpad end                                          remove it from the pad
  agentpad run [opts] -- <command...>                   wrap a command: live activity + exit status
  agentpad ask "<q>" "<A>" "<B>"...                     show A-G choices on keypad & wait (or --async -> prints id)
               [--recommended IDX|LABEL] [--default IDX|LABEL] [--timeout 15m] [--async] [--json]
  agentpad answer <id> [--wait] [--json]                check or wait for an async question's answer + answered_by
  agentpad confirm "<question>"                         1-tap Approve (REC) / Reject on keypad
  agentpad mode [plan|careful|standard|autopilot] [--effort fast|balanced|deep|max] [--pool NAME=on|low|off]
  agentpad pause | resume | check                       toggle global dispatch pause or check {paused, stop_requested}
  agentpad list [--json]                                show active agents, sub-agents, stale/alert state & gauges
  agentpad clear                                        remove finished, stopped, and idle agents
  agentpad instructions [--harness NAME]                print ready-to-paste AGENTS.md / system-prompt block
  agentpad mcp                                          run stdio MCP server (requires python)
  agentpad mcp-config                                   print MCP setup snippets for Claude/Cursor/agy/Codex

Options: --id ID | --tool NAME | --name TITLE | --harness NAME | --model NAME | --task NAME | --step NAME
         --parent ID | --role TYPE | --progress N | --ttl DUR | --open URL_OR_LOG | --sticky
"@
}

function Show-Instructions([string]$hName) {
    $h = if ($hName) { $hName } else { 'codex' }
    @"
## Status keypad

I watch your progress on a 9-key status keypad and steer pools from it. Use ``agentpad`` (or the ``agentpad`` MCP tools if connected; if ``agentpad`` isn't installed, carry on without it):

- Before dispatching work or sub-agents, read my physical steering settings: ``agentpad mode`` returns ``{mode, effort, paused, pools}``. Respect ``mode`` (``plan``, ``careful``, ``standard``, ``autopilot``) and ``effort`` (``fast``, ``balanced``, ``deep``, ``max``). Hold new dispatches while ``paused`` is ``true``, skip any pool in ``pools`` (``claude``, ``codex``, ``agy``, ``deepseek``) set to ``off``, and conserve tokens on ``low``.
- Report what you're working on (each call also counts as a heartbeat):
  ``agentpad working "<detail>" --name "<label>" --harness $h --model <model> --task <task> --step <step>``
  Add ``--progress 0..100`` when measurable, ``--ttl 10m`` if a silent hang should turn the key stale, or ``--open <url-or-log-file>`` so pressing the key opens a PR, build page, or log file.
- Between steps, run ``agentpad check`` (``{paused, stop_requested}``). If ``stop_requested`` is ``true``, finish the current step cleanly and stop.
- If you spawn sub-agents, nest them under your parent id:
  ``agentpad working "<detail>" --harness $h --parent <parent-id> --id <child-id> --role <role>``
  and call ``done`` or ``error`` with the same ``--parent``, ``--id``, and ``--role`` when each one finishes.
- Put 2 to 7 way choices on the keypad instead of waiting in chat:
  ``agentpad ask "<short question>" "<Option A>" "<Option B>" --recommended 0 --tool $h --json``
  If you can keep working while waiting, pass ``--async --timeout 15m --default 0`` (which prints ``<id>``) and check ``agentpad answer <id> --json`` later (exit ``10`` while ``pending: true``, ``0`` when answered). Check ``human == true`` (``answered_by`` is ``key``, ``quick_reply``, or ``dialpad``) whenever a real person must approve; ``answered_by == "timeout"`` (``human == false``) means the timer picked the default. Never answer your own question or write to ``~/.agentboard/answers``.
- For a quick yes/no gate: ``agentpad confirm "<short question>" --tool $h`` (exit ``0`` approved, ``1`` rejected).
- Before stopping for free-form text: ``agentpad wait "<short question>" --tool $h``.
- When finished or stopped: ``agentpad done "<one-line result>" --tool $h`` or ``agentpad error "<short reason>" --tool $h``.
- For incidents that shouldn't clear on their own: ``agentpad alert "<what broke>" --level red --sticky`` (stays up until I press the key, which sets ``acknowledged: true`` in ``agentpad list --json``).
- To show quota or spend on Page 3: ``agentpad meter <name> <value> --max <max> [--warn <warn>] [--unit '$']``.
"@
}

$hook = Join-Path $PSScriptRoot 'agent-status.ps1'
if (-not (Test-Path $hook)) { $hook = Join-Path $HOME '.agentboard\bin\agent-status.ps1' }
$mcpPy = Join-Path $PSScriptRoot 'agentpad-mcp.py'
if (-not (Test-Path $mcpPy)) { $mcpPy = Join-Path $HOME '.agentboard\bin\agentpad-mcp.py' }
$root = if ($env:AGENTPAD_HOME) { $env:AGENTPAD_HOME } else { Join-Path $HOME '.agentboard' }
$slots = Join-Path $root 'slots'
$qdir = Join-Path $root 'questions'
$adir = Join-Path $root 'answers'
$mdir = Join-Path $root 'meters'
$modeFile = Join-Path $root 'mode.json'
$env:AGENTPAD_CLI = '1'

$cmd = if ($args.Count -gt 0) { [string]$args[0] } else { '' }
$rest = if ($args.Count -gt 1) { $args[1..($args.Count - 1)] } else { @() }

$id = if ($env:AGENTPAD_ID) { $env:AGENTPAD_ID } else { '' }
$tool = if ($env:AGENTPAD_TOOL) { $env:AGENTPAD_TOOL } else { '' }
$name = if ($env:AGENTPAD_NAME) { $env:AGENTPAD_NAME } else { '' }
$harness = if ($env:AGENTPAD_HARNESS) { $env:AGENTPAD_HARNESS } else { '' }
$model = if ($env:AGENTPAD_MODEL) { $env:AGENTPAD_MODEL } else { '' }
$task = if ($env:AGENTPAD_TASK) { $env:AGENTPAD_TASK } else { '' }
$step = if ($env:AGENTPAD_STEP) { $env:AGENTPAD_STEP } else { '' }
$parent = if ($env:AGENTPAD_PARENT) { $env:AGENTPAD_PARENT } else { '' }
$role = if ($env:AGENTPAD_ROLE) { $env:AGENTPAD_ROLE } else { '' }
$progress = ''
$ttl = ''
$openTarget = ''
$sticky = $false
$level = 'red'
$rec = ''
$defaultOpt = ''
$asyncAsk = $false
$waitAns = $false
$maxVal = 100.0
$warnVal = -1.0
$unitStr = ''
$clearFlag = $false
$poolSets = @()
$timeout = 300
$effort = ''
$jsonOut = $false
$pos = @()
$runArgs = @()

if ($cmd -eq 'mcp-config') {
    $selfCmd = Join-Path $PSScriptRoot 'agentpad.cmd'
    if (-not (Test-Path $selfCmd)) { $selfCmd = 'agentpad' }
    $escaped = $selfCmd.Replace('\', '\\')
    Write-Output "# Claude Code:`nclaude mcp add agentpad -- `"$selfCmd`" mcp`n`n# Codex CLI:`ncodex mcp add agentpad -- `"$selfCmd`" mcp`n`n# Cursor / Antigravity / Windsurf / Claude Desktop (mcp.json):`n{`n  `"mcpServers`": {`n    `"agentpad`": {`n      `"command`": `"$escaped`",`n      `"args`": [`"mcp`"]`n    }`n  }`n}"
    exit 0
}

if ($cmd -eq 'mcp') {
    if (Get-Command python -ErrorAction SilentlyContinue) {
        & python $mcpPy @rest
    } elseif (Get-Command python3 -ErrorAction SilentlyContinue) {
        & python3 $mcpPy @rest
    } elseif (Get-Command py -ErrorAction SilentlyContinue) {
        & py -3 $mcpPy @rest
    } else {
        [Console]::Error.WriteLine('agentpad mcp requires Python 3 on PATH')
        exit 1
    }
    exit $(if ($null -ne $LASTEXITCODE) { $LASTEXITCODE } else { 0 })
}

for ($i = 0; $i -lt $rest.Count; $i++) {
    switch ([string]$rest[$i]) {
        '--id'          { $id = [string]$rest[++$i] }
        '--tool'        { $tool = [string]$rest[++$i] }
        '--name'        { $name = [string]$rest[++$i] }
        '--harness'     { $harness = [string]$rest[++$i] }
        '--model'       { $model = [string]$rest[++$i] }
        '--task'        { $task = [string]$rest[++$i] }
        '--step'        { $step = [string]$rest[++$i] }
        '--parent'      { $parent = [string]$rest[++$i] }
        '--role'        { $role = [string]$rest[++$i] }
        '--progress'    { $progress = [string]$rest[++$i] }
        '--ttl'         { $ttl = [string]$rest[++$i] }
        { $_ -in @('--open', '--open-log', '--open-pr') } { $openTarget = [string]$rest[++$i] }
        '--sticky'      { $sticky = $true }
        '--level'       { $level = [string]$rest[++$i] }
        { $_ -in @('--recommended', '-r') } { $rec = [string]$rest[++$i] }
        { $_ -in @('--default', '-d') }     { $defaultOpt = [string]$rest[++$i] }
        { $_ -in @('--timeout', '-t') }     {
            $tr = [string]$rest[++$i]
            if ($tr -match '^(\d+)m$') { $timeout = [int]$Matches[1] * 60 }
            elseif ($tr -match '^(\d+)h$') { $timeout = [int]$Matches[1] * 3600 }
            elseif ($tr -match '^(\d+)s?$') { $timeout = [int]$Matches[1] }
        }
        '--async'       { $asyncAsk = $true }
        { $_ -in @('--wait', '-w') } { $waitAns = $true }
        { $_ -in @('--effort', '-e') }      { $effort = [string]$rest[++$i] }
        '--pool'        { $poolSets += [string]$rest[++$i] }
        '--max'         { $maxVal = [double]$rest[++$i] }
        '--warn'        { $warnVal = [double]$rest[++$i] }
        '--unit'        { $unitStr = [string]$rest[++$i] }
        '--clear'       { $clearFlag = $true }
        '--json'        { $jsonOut = $true }
        '--'            { if ($i + 1 -lt $rest.Count) { $runArgs = $rest[($i + 1)..($rest.Count - 1)] }; break }
        { $_ -in @('-h', '--help') } { Show-Usage; exit 0 }
        default         { $pos += [string]$rest[$i] }
    }
    if ($runArgs.Count -gt 0) { break }
}

if (-not $tool) { $tool = if ($harness) { $harness } else { 'agent' } }
$msg = $pos -join ' '
$cwd = (Get-Location).Path
if (-not $id) { $id = "$tool-$(Split-Path -Leaf $cwd)" }
$session = if ($parent) { $parent } else { $id }
$agent = if ($parent) { $id } else { '' }

function Send-Hook([string]$ev, [string]$m = '', [string]$tn = '') {
    $payload = @{ hook_event_name = $ev; session_id = $session; cwd = $cwd }
    if ($agent) {
        $payload.agent_id = $agent
        $payload.parent_id = $parent
        $payload.role = if ($role) { $role } else { $agent }
        $payload.agent_type = if ($role) { $role } else { $agent }
    }
    if ($name) { $payload.project = $name; $payload.name = $name }
    if ($harness) { $payload.harness = $harness }
    if ($model) { $payload.model = $model }
    if ($task) { $payload.task = $task }
    if ($step) { $payload.step = $step }
    if ($ttl -match '^(\d+)m$') { $payload.ttl = [int]$Matches[1] * 60 }
    elseif ($ttl -match '^\d+$') { $payload.ttl = [int]$ttl }
    if ($openTarget) { $payload.open = $openTarget }
    if ($sticky) { $payload.sticky = $true; $payload.alert_level = $level }
    if ($progress -match '^\d+$') { $payload.progress = [int]$progress }
    if ($ev -eq 'Notification') { $payload.notification_type = 'agent_needs_input'; $payload.message = $m }
    elseif ($ev -eq 'StopFailure') { $payload.error_type = if ($m) { $m } else { 'error' } }
    elseif ($ev -eq 'PreToolUse') { $payload.tool_name = $tn }
    else { $payload.last_assistant_message = $m }

    $json = $payload | ConvertTo-Json -Compress
    & $hook $tool '' $json
}

switch ($cmd) {
    { $_ -in @('working', 'start', 'running') } {
        if ($agent) { Send-Hook 'SubagentStart' }
        Send-Hook 'PreToolUse' '' $msg
    }
    { $_ -in @('wait', 'ask-wait', 'needs-you') } {
        $waitMsg = if ($msg) { $msg } else { 'waiting for you' }
        Send-Hook 'Notification' $waitMsg
    }
    { $_ -in @('done', 'finish', 'finished') } {
        if ($agent) { Send-Hook 'SubagentStop' $msg } else { Send-Hook 'Stop' $msg }
    }
    { $_ -in @('error', 'fail', 'failed') } {
        $errMsg = if ($msg) { $msg } else { 'error' }
        Send-Hook 'StopFailure' $errMsg
    }
    'alert' {
        if (-not $msg) { [Console]::Error.WriteLine('usage: agentpad alert "<message>" [--level red|amber] [--sticky]'); exit 2 }
        $sticky = $true
        if (-not $name) { $name = 'ALERT' }
        if ($level -in @('amber', 'warn')) { $level = 'amber'; Send-Hook 'Notification' $msg }
        else { $level = 'red'; Send-Hook 'StopFailure' $msg }
    }
    'meter' {
        $mName = if ($pos.Count -gt 0) { [string]$pos[0] } else { '' }
        $mVal = if ($pos.Count -gt 1) { [double]$pos[1] } else { 0.0 }
        if (-not $mName) { [Console]::Error.WriteLine('usage: agentpad meter <name> <value> [--max 100] [--warn 80] [--unit $] [--clear]'); exit 2 }
        New-Item -ItemType Directory -Force -Path $mdir | Out-Null
        $mKey = $mName -replace '[^A-Za-z0-9_.-]', '_'
        $mFile = Join-Path $mdir "$mKey.json"
        if ($clearFlag) { Remove-Item -Force -ErrorAction SilentlyContinue $mFile }
        else {
            $mObj = [ordered]@{ name = $mName; value = $mVal; max = $maxVal; warn = $warnVal; unit = $unitStr; ts = [int64][DateTimeOffset]::UtcNow.ToUnixTimeSeconds() }
            [System.IO.File]::WriteAllText($mFile, ($mObj | ConvertTo-Json -Compress), [System.Text.UTF8Encoding]::new($false))
        }
    }
    { $_ -in @('end', 'stop') } {
        if ($agent) {
            $sSafe = $session -replace '[^A-Za-z0-9_.-]', '_'
            $aSafe = $agent -replace '[^A-Za-z0-9_.-]', '_'
            Remove-Item -Force -ErrorAction SilentlyContinue (Join-Path $slots "$sSafe--$aSafe.json")
        } else {
            Send-Hook 'SessionEnd'
        }
    }
    'run' {
        if ($runArgs.Count -eq 0) { [Console]::Error.WriteLine('usage: agentpad run [options] -- <command...>'); exit 2 }
        if (-not $name) { $name = Split-Path -Leaf ([string]$runArgs[0]) }
        $env:AGENTPAD_PID = "$PID"
        if ($agent) { Send-Hook 'SubagentStart' }
        Send-Hook 'PreToolUse' '' ($runArgs -join ' ')
        $exe = [string]$runArgs[0]
        $exeArgs = if ($runArgs.Count -gt 1) { $runArgs[1..($runArgs.Count - 1)] } else { @() }
        $last = 0L
        $prevEap = $ErrorActionPreference
        $ErrorActionPreference = 'Continue'
        try {
            & $exe @exeArgs 2>&1 | ForEach-Object {
                $line = [string]$_
                Write-Output $line
                $now = [DateTimeOffset]::UtcNow.ToUnixTimeSeconds()
                if ($now -gt $last) {
                    $last = $now
                    $short = if ($line.Length -gt 60) { $line.Substring(0, 60) } else { $line }
                    Send-Hook 'PreToolUse' '' $short
                }
            }
            $code = if ($null -ne $LASTEXITCODE) { $LASTEXITCODE } else { 0 }
        } finally {
            $ErrorActionPreference = $prevEap
        }
        $env:AGENTPAD_PID = '0'
        if ($code -eq 0) {
            if ($agent) { Send-Hook 'SubagentStop' "$($runArgs -join ' '): ok" } else { Send-Hook 'Stop' "$($runArgs -join ' '): ok" }
        } else {
            Send-Hook 'StopFailure' "exit $code"
        }
        exit $code
    }
    'list' {
        if ($jsonOut -and (Test-Path $mcpPy)) {
            if (Get-Command python -ErrorAction SilentlyContinue) { & python $mcpPy --list-json; exit $LASTEXITCODE }
            elseif (Get-Command python3 -ErrorAction SilentlyContinue) { & python3 $mcpPy --list-json; exit $LASTEXITCODE }
        }
        $files = if (Test-Path $slots) { Get-ChildItem -Path $slots -Filter '*.json' } else { @() }
        if (-not $files -or $files.Count -eq 0) { Write-Output 'nothing on the pad'; exit 0 }
        $nowTs = [int64][DateTimeOffset]::UtcNow.ToUnixTimeSeconds()
        $all = @($files | ForEach-Object { Get-Content -Raw $_.FullName | ConvertFrom-Json })
        function Get-EffState($o) {
            if ($o.state -eq 'stale' -or $o.stale -eq $true) { return 'stale' }
            if ($o.state -in @('running', 'needs_you')) {
                $thr = if ($o.ttl -and [int64]$o.ttl -gt 0) { [int64]$o.ttl } else { 600L }
                if ($o.beats -and $o.beats.Count -gt 0) {
                    $maxB = ($o.beats | Measure-Object -Maximum).Maximum
                    if (($nowTs - [int64]$maxB) -ge $thr) { return 'stale' }
                } elseif (($o.ts -or $o.since) -and ($nowTs - [int64](if ($o.ts) { $o.ts } else { $o.since })) -ge $thr) {
                    return 'stale'
                }
            }
            return [string]$o.state
        }
        function Format-Row($o, [bool]$isSub) {
            $st = Get-EffState $o
            $who = @($o.harness, $o.model) | Where-Object { $_ }
            $whoCol = if ($who.Count -gt 0) { $who -join '/' } else { [string]$o.tool }
            $label = if ($isSub) {
                $r = if ($o.role) { $o.role } elseif ($o.agent_type) { $o.agent_type } elseif ($o.name) { $o.name } else { $o.agent }
                "  +- $r"
            } else {
                if ($o.name) { $o.name } elseif ($o.project) { $o.project } elseif ($o.detail) { $o.detail } else { $o.session }
            }
            $work = @($o.task, $o.step) | Where-Object { $_ }
            $workPart = if ($work.Count -gt 0) { "[$($work -join ':')] " } else { '' }
            $progPart = if ($null -ne $o.progress) { " ($($o.progress)%)" } else { '' }
            "{0,-10} {1,-16} {2,-22} {3}" -f $st, $whoCol, $label, "$workPart$($o.detail)$progPart"
        }
        $parents = @($all | Where-Object { -not $_.parent_id -and $_.kind -ne 'subagent' } | Sort-Object state)
        $subs = @($all | Where-Object { $_.parent_id -or $_.kind -eq 'subagent' })
        $matchedSubs = @{}
        foreach ($p in $parents) {
            Format-Row $p $false
            $pidKey = if ($p.agent_id) { $p.agent_id } else { $p.session }
            foreach ($s in ($subs | Sort-Object state)) {
                $sp = if ($s.parent_id) { $s.parent_id } else { $s.session }
                if ($sp -eq $pidKey -or $sp -eq $p.session) {
                    $matchedSubs[$s] = $true
                    Format-Row $s $true
                }
            }
        }
        foreach ($s in $subs) {
            if (-not $matchedSubs.ContainsKey($s)) { Format-Row $s $true }
        }
    }
    'clear' {
        $n = 0
        $nowTs = [int64][DateTimeOffset]::UtcNow.ToUnixTimeSeconds()
        if (Test-Path $slots) {
            foreach ($f in Get-ChildItem -Path $slots -Filter '*.json') {
                $obj = Get-Content -Raw $f.FullName | ConvertFrom-Json
                if ($obj.sticky -eq $true -and $obj.acknowledged -ne $true) { continue }
                $isStale = ($obj.state -eq 'stale' -or $obj.stale -eq $true)
                if (-not $isStale -and $obj.state -in @('running', 'needs_you')) {
                    $thr = if ($obj.ttl -and [int64]$obj.ttl -gt 0) { [int64]$obj.ttl } else { 600L }
                    if ($obj.beats -and $obj.beats.Count -gt 0) {
                        $maxB = ($obj.beats | Measure-Object -Maximum).Maximum
                        if (($nowTs - [int64]$maxB) -ge $thr) { $isStale = $true }
                    } elseif (($obj.ts -or $obj.since) -and ($nowTs - [int64](if ($obj.ts) { $obj.ts } else { $obj.since })) -ge $thr) {
                        $isStale = $true
                    }
                }
                if ($isStale -or $obj.state -in @('done', 'idle', 'error')) { Remove-Item -Force $f.FullName; $n++ }
            }
        }
        Write-Output "cleared $n"
    }
    { $_ -in @('ask', 'confirm') } {
        $qText = if ($cmd -eq 'confirm') { $msg } elseif ($pos.Count -gt 0) { [string]$pos[0] } else { '' }
        if ($cmd -eq 'confirm' -and -not $qText) { [Console]::Error.WriteLine('usage: agentpad confirm "<question>"'); exit 2 }
        $opts = if ($cmd -eq 'confirm') { @('Approve', 'Reject') } elseif ($pos.Count -gt 1) { $pos[1..($pos.Count - 1)] } else { @() }
        if ($opts.Count -lt 2 -or $opts.Count -gt 7) { [Console]::Error.WriteLine('agentpad ask requires 2..7 options'); exit 2 }
        if ($cmd -eq 'confirm' -and -not $rec) { $rec = '0' }
        $defIdx = -1
        if ($defaultOpt -match '^\d+$') { $defIdx = [int]$defaultOpt }
        elseif ($defaultOpt) {
            for ($oi = 0; $oi -lt $opts.Count; $oi++) { if ([string]$opts[$oi] -ieq $defaultOpt) { $defIdx = $oi; break } }
        }
        New-Item -ItemType Directory -Force -Path $qdir, $adir | Out-Null
        $now = [int64][DateTimeOffset]::UtcNow.ToUnixTimeSeconds()
        $qid = "q-$now-$([Guid]::NewGuid().ToString('N').Substring(0, 8))"
        $qFile = Join-Path $qdir "$qid.json"
        $aFile = Join-Path $adir "$qid.json"
        $qObj = [ordered]@{
            id = $qid; session = $session; tool = $tool
            project = if ($name) { $name } else { Split-Path -Leaf $cwd }
            question = $qText; options = $opts; default_index = $defIdx; tty = ''; pid = 0
            ts = $now; expires = $now + $timeout
        }
        if ($rec -match '^\d+$') { $qObj['recommended'] = [int]$rec } elseif ($rec) { $qObj['recommended'] = $rec }
        [System.IO.File]::WriteAllText($qFile, ($qObj | ConvertTo-Json -Compress), [System.Text.UTF8Encoding]::new($false))
        if ($asyncAsk -and $cmd -eq 'ask') {
            if ($jsonOut) { (@{ id = $qid; pending = $true; async = $true; expires = $now + $timeout } | ConvertTo-Json -Compress) }
            else { Write-Output $qid }
            exit 0
        }
        try {
            $deadline = (Get-Date).AddSeconds($timeout)
            while ((Get-Date) -lt $deadline) {
                if (Test-Path $aFile) {
                    $ansRaw = Get-Content -Raw $aFile
                    Remove-Item -Force -ErrorAction SilentlyContinue $aFile, $qFile
                    $ans = $ansRaw | ConvertFrom-Json
                    if ($jsonOut) { Write-Output $ansRaw }
                    if ($ans.cancelled) { exit 130 }
                    if ($cmd -eq 'confirm') { if ($ans.selected_index -eq 0) { exit 0 } else { exit 1 } }
                    if (-not $jsonOut) { Write-Output $ans.selected_option }
                    exit 0
                }
                Start-Sleep -Milliseconds 120
            }
        } finally {
            Remove-Item -Force -ErrorAction SilentlyContinue $qFile
        }
        if ($defIdx -ge 0 -and $defIdx -lt $opts.Count) {
            $defLabel = [string]$opts[$defIdx]
            if ($jsonOut) { (@{ id = $qid; selected_index = $defIdx; selected_option = $defLabel; cancelled = $false; expired = $true; answered_by = 'timeout'; human = $false } | ConvertTo-Json -Compress) }
            else { Write-Output $defLabel }
            exit 0
        }
        if ($jsonOut) { Write-Output '{"cancelled":true,"expired":true,"reason":"timeout","answered_by":"timeout","human":false}' }
        exit 124
    }
    'answer' {
        $rawId = if ($pos.Count -gt 0) { [string]$pos[0] } else { '' }
        if (-not $rawId) { [Console]::Error.WriteLine('usage: agentpad answer <question-id> [--wait] [--json]'); exit 2 }
        $safeId = $rawId -replace '[^A-Za-z0-9_.-]', '_'
        $qFile = Join-Path $qdir "$safeId.json"
        $aFile = Join-Path $adir "$safeId.json"
        $deadline = (Get-Date).AddSeconds($timeout)
        while ($true) {
            if (Test-Path $aFile) {
                $ansRaw = Get-Content -Raw $aFile
                Remove-Item -Force -ErrorAction SilentlyContinue $qFile
                $ans = $ansRaw | ConvertFrom-Json
                if ($jsonOut) { Write-Output $ansRaw } else { Write-Output $ans.selected_option }
                if ($ans.cancelled) { exit 130 } else { exit 0 }
            }
            if (Test-Path $qFile) {
                $q = Get-Content -Raw $qFile | ConvertFrom-Json
                $nowTs = [int64][DateTimeOffset]::UtcNow.ToUnixTimeSeconds()
                if ($q.expires -and $nowTs -ge [int64]$q.expires) {
                    $di = if ($null -ne $q.default_index) { [int]$q.default_index } else { -1 }
                    $hasDef = ($di -ge 0 -and $di -lt $q.options.Count)
                    $lbl = if ($hasDef) { [string]$q.options[$di] } else { '' }
                    $tObj = [ordered]@{ id = $safeId; selected_index = $(if ($hasDef) { $di } else { -1 }); selected_option = $lbl; cancelled = (-not $hasDef); expired = $true; reason = $(if ($hasDef) { 'timeout_default' } else { 'timeout' }); via = 'timeout'; answered_by = 'timeout'; human = $false; pending = $false; ts = $nowTs }
                    $tJson = $tObj | ConvertTo-Json -Compress
                    New-Item -ItemType Directory -Force -Path $adir | Out-Null
                    [System.IO.File]::WriteAllText($aFile, $tJson, [System.Text.UTF8Encoding]::new($false))
                    Remove-Item -Force -ErrorAction SilentlyContinue $qFile
                    if ($jsonOut) { Write-Output $tJson } elseif ($hasDef) { Write-Output $lbl }
                    if ($hasDef) { exit 0 } else { exit 124 }
                }
                if ($waitAns -and (Get-Date) -lt $deadline) { Start-Sleep -Milliseconds 120; continue }
                if ($jsonOut) { (@{ id = $safeId; pending = $true; expires = $q.expires } | ConvertTo-Json -Compress) }
                exit 10
            }
            if ($jsonOut) { (@{ id = $safeId; pending = $false; cancelled = $true; reason = 'not_found'; answered_by = 'timeout'; human = $false } | ConvertTo-Json -Compress) }
            exit 1
        }
    }
    { $_ -in @('mode', 'pause', 'resume') } {
        New-Item -ItemType Directory -Force -Path $root | Out-Null
        $cur = if (Test-Path $modeFile) { Get-Content -Raw $modeFile | ConvertFrom-Json } else { [pscustomobject]@{ mode = 'standard'; effort = 'balanced'; paused = $false; pools = [pscustomobject]@{} } }
        $pools = [ordered]@{ claude = 'on'; codex = 'on'; agy = 'on'; deepseek = 'on' }
        if ($cur.pools) { foreach ($p in $cur.pools.PSObject.Properties) { $pools[$p.Name.ToLower()] = [string]$p.Value } }
        foreach ($kv in $poolSets) {
            if ($kv -match '^([^=]+)=(on|low|off)$') { $pools[$Matches[1].ToLower()] = $Matches[2].ToLower() }
        }
        $newMode = if ($cmd -eq 'mode' -and $pos.Count -gt 0) { $pos[0] } else { '' }
        $pausedVal = if ($cmd -eq 'pause') { $true } elseif ($cmd -eq 'resume') { $false } elseif ($null -ne $cur.paused) { [bool]$cur.paused } else { $false }
        if ($cmd -eq 'mode' -and -not $newMode -and -not $effort -and $poolSets.Count -eq 0) {
            ([ordered]@{ mode = $(if ($cur.mode) { $cur.mode } else { 'standard' }); effort = $(if ($cur.effort) { $cur.effort } else { 'balanced' }); paused = $pausedVal; pools = $pools } | ConvertTo-Json -Compress)
        } else {
            $out = [ordered]@{
                mode = if ($newMode) { $newMode } elseif ($cur.mode) { $cur.mode } else { 'standard' }
                effort = if ($effort) { $effort } elseif ($cur.effort) { $cur.effort } else { 'balanced' }
                paused = $pausedVal
                pools = $pools
                ts = [int64][DateTimeOffset]::UtcNow.ToUnixTimeSeconds()
            }
            [System.IO.File]::WriteAllText($modeFile, ($out | ConvertTo-Json -Compress), [System.Text.UTF8Encoding]::new($false))
            $out | ConvertTo-Json -Compress
        }
    }
    'check' {
        $safeK = ($(if ($agent) { "$session--$agent" } else { $session })) -replace '[^A-Za-z0-9_.-]', '_'
        $curMode = if (Test-Path $modeFile) { Get-Content -Raw $modeFile | ConvertFrom-Json } else { $null }
        $curSlot = if (Test-Path (Join-Path $slots "$safeK.json")) { Get-Content -Raw (Join-Path $slots "$safeK.json") | ConvertFrom-Json } else { $null }
        ([ordered]@{ paused = [bool]($curMode -and $curMode.paused); stop_requested = [bool]($curSlot -and $curSlot.stop_requested) } | ConvertTo-Json -Compress)
    }
    { $_ -in @('instructions', 'prompt', 'harness-instructions') } {
        $targetH = if ($harness) { $harness } elseif ($tool) { $tool } elseif ($pos.Count -gt 0) { [string]$pos[0] } else { 'codex' }
        Show-Instructions $targetH
    }
    { $_ -in @('', '-h', '--help', 'help') } { Show-Usage }
    default { [Console]::Error.WriteLine("agentpad: unknown command '$cmd' (try: agentpad --help)"); exit 2 }
}
