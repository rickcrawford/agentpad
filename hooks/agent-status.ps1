# agent-status.ps1: Windows PowerShell hook handler (no jq needed).
# Turns hook events from Claude Code, Codex, Antigravity CLI (agy), Gemini CLI and GitHub Copilot
# into atomic JSON slot files in ~/.agentboard/slots/. Always silent, always exits 0.
$ErrorActionPreference = 'SilentlyContinue'
try {
    $tool = if ($args.Count -ge 1 -and $args[0]) { [string]$args[0] } else { 'unknown' }
    $eventArg = if ($args.Count -ge 2 -and $args[1]) { [string]$args[1] } else { '' }
    $root = if ($env:AGENTPAD_HOME) { $env:AGENTPAD_HOME } else { Join-Path $HOME '.agentboard' }
    $dir = Join-Path $root 'slots'
    New-Item -ItemType Directory -Force -Path $dir | Out-Null

    $raw = if ($args.Count -ge 3 -and $args[2]) {
        [string]$args[2]
    } elseif ([Console]::IsInputRedirected) {
        [Console]::In.ReadToEnd()
    } else {
        '{}'
    }
    if ([string]::IsNullOrWhiteSpace($raw)) { $raw = '{}' }
    $in = $raw | ConvertFrom-Json
    if (-not $in) { exit 0 }

    function Clean([object]$v) {
        if ($null -eq $v) { return '' }
        $s = ([string]$v) -replace '[\r\n\t]+', ' '
        if ($s.Length -gt 160) { return $s.Substring(0, 160) }
        return $s
    }
    function FirstVal([object[]]$vals) {
        foreach ($v in $vals) { if ($null -ne $v -and ([string]$v) -ne '') { return [string]$v } }
        return ''
    }

    $ev = if ($eventArg) { $eventArg } else { FirstVal @($in.hook_event_name, $in.hookEventName, $in.type) }
    $sid = FirstVal @($in.session_id, $in.conversationId, $in.conversation_id, $in.'thread-id')
    $aid = FirstVal @($in.agent_id)
    $atype = FirstVal @($in.agent_type, $in.subagent_type)
    $ws0 = if ($in.workspacePaths -and $in.workspacePaths.Count -gt 0) { $in.workspacePaths[0] } else { $null }
    $cwd = FirstVal @($in.cwd, $ws0, (Get-Location).Path)
    $project = Clean $in.project
    if (-not $project) { $project = Split-Path -Leaf $cwd }
    $nameField = Clean $in.name
    $harnessField = Clean $in.harness
    $rawModelName = if ($in.modelName -and ([string]$in.modelName) -ne 'auto') { $in.modelName } else { $null }
    $modelField = Clean (FirstVal @($in.model, $rawModelName))
    $taskField = Clean $in.task
    $stepField = Clean $in.step
    $parentIdField = FirstVal @($in.parent_id)
    $roleField = Clean $in.role
    $openField = if ($null -ne $in.open) { ([string]$in.open).Trim() } else { '' }
    $ttlField = if ($null -ne $in.ttl -and ([string]$in.ttl) -match '^\d+$') { [int]$in.ttl } else { 0 }
    $stickyField = ($in.sticky -eq $true)
    $alertLevelField = Clean $in.alert_level
    $ntype = FirstVal @($in.notification_type)
    $tcName = if ($in.toolCall) { $in.toolCall.name } else { $null }
    $toolName = FirstVal @($in.tool_name, $tcName)
    $msg = Clean (FirstVal @($in.message, $in.last_assistant_message, $in.'last-assistant-message'))
    $termErr = if ($in.terminationReason -and ([string]$in.terminationReason) -ieq 'error') { 'error' } else { $null }
    $err = Clean (FirstVal @($in.error_type, $in.error, $in.reason, $termErr))
    $cwdExists = [bool]($cwd -and (Test-Path -LiteralPath $cwd -PathType Container))

    # Walk up from this PowerShell process to find the agent process PID (for crash cleanup & Win32 window focus).
    $agentPid = 0
    if ($env:AGENTPAD_CLI -eq '1') {
        $agentPid = if ($env:AGENTPAD_PID) { [int]$env:AGENTPAD_PID } else { 0 }
    } else {
        $cur = $PID
        for ($i = 0; $i -lt 5 -and $cur -gt 4; $i++) {
            $proc = Get-CimInstance Win32_Process -Filter "ProcessId = $cur"
            if (-not $proc) { break }
            $parentId = [int]$proc.ParentProcessId
            if ($parentId -le 4) { break }
            $parent = Get-Process -Id $parentId
            if ($parent -and $parent.ProcessName -notin @('pwsh', 'powershell', 'cmd', 'conhost')) {
                $agentPid = $parentId
                break
            }
            $cur = $parentId
        }
    }
    if (-not $sid) { $sid = "pid$agentPid" }

    $beat = 0
    $isIdlePrompt = $false
    $detail = $toolName
    $state = ''
    switch ($ev) {
        'SessionStart' { $state = 'idle'; $detail = '' }
        { $_ -in @('UserPromptSubmit', 'BeforeAgent', 'PreInvocation') } { $state = 'running'; $detail = '' }
        { $_ -in @('PreToolUse', 'BeforeTool', 'PostToolUse', 'AfterTool') } { $state = 'running'; $beat = 1 }
        { $_ -in @('PostToolUseFailure', 'PermissionDenied', 'SubagentStart') } { $state = 'running' }
        { $_ -in @('PermissionRequest', 'approval-requested') } { $state = 'needs_you' }
        'Notification' {
            if ($ntype -in @('permission_prompt', 'elicitation_dialog', 'elicitation_url_dialog', 'agent_needs_input', 'ToolPermission', '')) {
                $state = 'needs_you'; $detail = $msg
            } elseif ($ntype -eq 'idle_prompt') {
                $state = 'done'; $detail = ''; $isIdlePrompt = $true
            } else { exit 0 }
        }
        { $_ -in @('Stop', 'AfterAgent', 'SubagentStop', 'agent-turn-complete') } {
            if ($err) { $state = 'error'; $detail = $err } else { $state = 'done'; $detail = $msg }
        }
        'StopFailure' { $state = 'error'; $detail = if ($err) { $err } else { 'API error' } }
        'SessionEnd' {
            $safe = $sid -replace '[^A-Za-z0-9_.-]', '_'
            Remove-Item -Force (Join-Path $dir "$safe.json")
            Get-ChildItem -Path $dir -Filter "$safe--*.json" | Remove-Item -Force
            exit 0
        }
        default { exit 0 }
    }

    $kind = if ($aid) { 'subagent' } else { 'session' }
    $rawKey = if ($aid) { "$sid--$aid" } else { $sid }
    $key = $rawKey -replace '[^A-Za-z0-9_.-]', '_'
    $file = Join-Path $dir "$key.json"
    if ($isIdlePrompt -and -not (Test-Path $file)) { exit 0 }
    # Copilot starts hooks in parallel, so SessionStart can land after the first prompt. Don't reset a running session.
    if ($tool -eq 'copilot' -and $ev -eq 'SessionStart' -and (Test-Path $file)) { exit 0 }
    $now = [int64][DateTimeOffset]::UtcNow.ToUnixTimeSeconds()

    $mutex = New-Object System.Threading.Mutex($false, "Local\AgentPad_$key")
    $locked = $false
    try {
        $locked = $mutex.WaitOne(250)
    } catch [System.Threading.AbandonedMutexException] {
        $locked = $true
    }

    try {
        $prev = $null
        if (Test-Path $file) { $prev = Get-Content -Raw $file | ConvertFrom-Json }
        $prevState = if ($prev -and $prev.state) { [string]$prev.state } else { '' }
        $beats = @()
        if ($prev -and $prev.beats) {
            foreach ($b in $prev.beats) {
                if ([int64]$b -gt ($now - 86400)) { $beats += [int64]$b }
            }
        }
        if ($beat -eq 1) { $beats += $now }
        if ($beats.Count -gt 24) { $beats = $beats[($beats.Count - 24)..($beats.Count - 1)] }

        $resolvedRole = if ($atype) { $atype } elseif ($roleField) { $roleField } elseif ($prev -and $prev.agent_type) { [string]$prev.agent_type } else { '' }
        $outObj = [ordered]@{
            tool       = $tool
            kind       = $kind
            session    = $sid
            agent      = $aid
            agent_type = $resolvedRole
            project    = $project
            cwd        = $cwd
            state      = $state
            event      = $ev
            detail     = if ($detail) { $detail } elseif ($state -eq $prevState -and $prev.detail) { [string]$prev.detail } else { '' }
            tty        = ''
            pid        = if ($env:AGENTPAD_CLI -eq '1') { $agentPid } elseif ($agentPid -gt 0) { $agentPid } elseif ($prev -and $prev.pid) { [int]$prev.pid } else { 0 }
            ts         = $now
            since      = if ($state -eq $prevState -and $prev.since) { [int64]$prev.since } else { $now }
            beats      = [int64[]]@($beats)
        }
        if ($cwdExists -or ($prev -and $prev.cwd_exists -eq $true -and $prev.cwd -eq $cwd)) {
            $outObj['cwd_exists'] = $true
        }
        $effName = if ($nameField) { $nameField } elseif ($prev -and $prev.name) { [string]$prev.name } else { '' }
        $effHarness = if ($harnessField) { $harnessField } elseif ($prev -and $prev.harness) { [string]$prev.harness } else { '' }
        $effModel = if ($modelField) { $modelField } elseif ($prev -and $prev.model) { [string]$prev.model } else { '' }
        $effTask = if ($taskField) { $taskField } elseif ($prev -and $prev.task) { [string]$prev.task } else { '' }
        $effStep = if ($stepField) { $stepField } elseif ($prev -and $prev.step) { [string]$prev.step } else { '' }
        $effParent = if ($parentIdField) { $parentIdField } elseif ($kind -eq 'subagent') { $sid } else { '' }
        $effRoleProp = if ($roleField) { $roleField } elseif ($prev -and $prev.role) { [string]$prev.role } else { '' }
        if ($effName) { $outObj['name'] = $effName }
        if ($effHarness) { $outObj['harness'] = $effHarness }
        if ($effModel) { $outObj['model'] = $effModel }
        if ($effTask) { $outObj['task'] = $effTask }
        if ($effStep) { $outObj['step'] = $effStep }
        if ($effParent) { $outObj['parent_id'] = $effParent }
        if ($effRoleProp) { $outObj['role'] = $effRoleProp }
        $effOpen = if ($openField) { $openField } elseif ($prev -and $prev.open) { [string]$prev.open } else { '' }
        $effTtl = if ($ttlField -gt 0) { $ttlField } elseif ($prev -and $prev.ttl) { [int]$prev.ttl } else { 0 }
        if ($effOpen) { $outObj['open'] = $effOpen }
        if ($effTtl -gt 0) { $outObj['ttl'] = $effTtl }
        if (($state -in @('running', 'needs_you')) -and $prev -and $prev.stop_requested -eq $true) {
            $outObj['stop_requested'] = $true
            $outObj['stop_requested_at'] = if ($prev.stop_requested_at) { [int64]$prev.stop_requested_at } else { 0L }
        }
        if ($stickyField) {
            $outObj['sticky'] = $true
            $outObj['alert_level'] = if ($alertLevelField) { $alertLevelField } else { 'red' }
            $outObj['acknowledged'] = $false
            $outObj['acknowledged_at'] = 0L
            $outObj['acknowledged_by'] = ''
        } elseif ($prev -and $prev.sticky -eq $true) {
            $outObj['sticky'] = $true
            $outObj['alert_level'] = if ($prev.alert_level) { [string]$prev.alert_level } else { 'red' }
            $outObj['acknowledged'] = [bool]$prev.acknowledged
            $outObj['acknowledged_at'] = if ($prev.acknowledged_at) { [int64]$prev.acknowledged_at } else { 0L }
            $outObj['acknowledged_by'] = if ($prev.acknowledged_by) { [string]$prev.acknowledged_by } else { '' }
        }
        if ($null -ne $in.progress -and ([string]$in.progress) -match '^\d+$') {
            $outObj['progress'] = [Math]::Min(100, [Math]::Max(0, [int]$in.progress))
        } elseif ($state -eq 'running' -and $prev -and $null -ne $prev.progress) {
            $outObj['progress'] = [int]$prev.progress
        }

        $tmp = Join-Path $dir (".tmp." + [Guid]::NewGuid().ToString('N'))
        $json = $outObj | ConvertTo-Json -Compress -Depth 4
        [System.IO.File]::WriteAllText($tmp, $json, [System.Text.UTF8Encoding]::new($false))
        Move-Item -Force $tmp $file
    } finally {
        if ($locked) { $mutex.ReleaseMutex() }
        $mutex.Dispose()
    }
} catch {}
exit 0
