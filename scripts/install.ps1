# AgentPad Windows installer: installs PowerShell hook scripts + CLI (no jq needed), wires up
# Claude Code, Codex CLI, Antigravity CLI, Gemini CLI, and GitHub Copilot, and opens AgentPad.lplug4 if bundled.
#
#   powershell -ExecutionPolicy Bypass -File scripts\install.ps1
#   powershell -ExecutionPolicy Bypass -File scripts\install.ps1 -WithMcp
#   powershell -ExecutionPolicy Bypass -File scripts\install.ps1 -HooksOnly
#   powershell -ExecutionPolicy Bypass -File scripts\install.ps1 -DryRun
#   powershell -ExecutionPolicy Bypass -File scripts\install.ps1 -Uninstall
param(
    [switch]$DryRun,
    [switch]$Uninstall,
    [switch]$HooksOnly,
    [switch]$WithMcp
)
$ErrorActionPreference = 'Stop'

$Here = Split-Path -Parent $PSScriptRoot
$HomeDir = if ($env:AGENTPAD_HOME_ROOT) { $env:AGENTPAD_HOME_ROOT } else { $HOME }
$BinDir = Join-Path $HomeDir '.agentboard\bin'
$SlotsDir = Join-Path $HomeDir '.agentboard\slots'
$HookScript = Join-Path $BinDir 'agent-status.ps1'

function ConvertTo-Hashtable($InputObject) {
    if ($null -eq $InputObject -or $InputObject -is [string] -or $InputObject -is [ValueType]) {
        return $InputObject
    }
    if ($InputObject -is [System.Collections.IDictionary]) {
        $ht = @{}
        foreach ($k in $InputObject.Keys) { $ht[$k] = ConvertTo-Hashtable $InputObject[$k] }
        return $ht
    }
    if ($InputObject -is [System.Collections.IEnumerable]) {
        $arr = @()
        foreach ($item in $InputObject) { $arr += ,(ConvertTo-Hashtable $item) }
        return ,$arr
    }
    if ($InputObject -is [System.Management.Automation.PSCustomObject]) {
        $ht = @{}
        foreach ($p in $InputObject.PSObject.Properties) { $ht[$p.Name] = ConvertTo-Hashtable $p.Value }
        return $ht
    }
    return $InputObject
}

function Read-JsonHashtable([string]$File) {
    if ((Test-Path $File) -and (Get-Item $File).Length -gt 0) {
        $raw = [System.IO.File]::ReadAllText($File, [System.Text.Encoding]::UTF8)
        $parsed = $raw | ConvertFrom-Json
        $ht = ConvertTo-Hashtable $parsed
        if ($ht -is [hashtable]) { return $ht }
    }
    return @{}
}

function Write-Config([string]$File, [string]$NewContent) {
    $Old = if (Test-Path $File) { [System.IO.File]::ReadAllText($File, [System.Text.Encoding]::UTF8) } else { '' }
    if ($Old -eq $NewContent) { Write-Host "  unchanged  $File"; return }
    if ($DryRun) { Write-Host "  would update $File"; return }
    $Parent = Split-Path -Parent $File
    if (-not (Test-Path $Parent)) { New-Item -ItemType Directory -Force -Path $Parent | Out-Null }
    if (Test-Path $File) { Copy-Item -Force $File "$File.agentpad.bak" }
    [System.IO.File]::WriteAllText($File, $NewContent, [System.Text.UTF8Encoding]::new($false))
    Write-Host "  updated    $File"
}

function Merge-HooksJson([string]$File, [string]$Tool, [int]$Timeout, [bool]$Named, [string[]]$Events) {
    $Obj = Read-JsonHashtable $File
    if (-not $Obj.ContainsKey('hooks') -or -not ($Obj['hooks'] -is [hashtable])) { $Obj['hooks'] = @{} }

    if ($Uninstall) {
        foreach ($k in @($Obj['hooks'].Keys)) {
            $filtered = @($Obj['hooks'][$k] | Where-Object {
                $keep = $true
                if ($_.hooks) {
                    foreach ($h in $_.hooks) { if ($h.command -and ([string]$h.command).Contains('agent-status')) { $keep = $false } }
                }
                $keep
            })
            if ($filtered.Count -eq 0) { $Obj['hooks'].Remove($k) } else { $Obj['hooks'][$k] = $filtered }
        }
        if ($Obj['hooks'].Count -eq 0) { $Obj.Remove('hooks') }
    } else {
        $Cmd = "powershell.exe -NoLogo -NoProfile -ExecutionPolicy Bypass -File `"$HookScript`" $Tool"
        foreach ($spec in $Events) {
            $parts = $spec -split ':', 2
            $ev = $parts[0]
            $matcher = if ($parts.Count -gt 1) { $parts[1] } else { $null }
            $existing = if ($Obj['hooks'].ContainsKey($ev)) {
                @($Obj['hooks'][$ev] | Where-Object {
                    $keep = $true
                    if ($_.hooks) {
                        foreach ($h in $_.hooks) { if ($h.command -and ([string]$h.command).Contains('agent-status')) { $keep = $false } }
                    }
                    $keep
                })
            } else { @() }
            $hookDef = @{ type = 'command'; command = $Cmd; timeout = $Timeout }
            if ($Named) { $hookDef['name'] = 'agentpad' }
            $entry = @{ hooks = @($hookDef) }
            if ($matcher) { $entry['matcher'] = $matcher }
            $Obj['hooks'][$ev] = $existing + @($entry)
        }
    }
    Write-Config $File ($Obj | ConvertTo-Json -Depth 10)
}

Write-Host 'Hook scripts'
if (-not $Uninstall -and -not $DryRun) {
    New-Item -ItemType Directory -Force -Path $BinDir, $SlotsDir, (Join-Path $HomeDir '.agentboard\questions'), (Join-Path $HomeDir '.agentboard\answers') | Out-Null
    Copy-Item -Force (Join-Path $Here 'hooks\agent-status.ps1') (Join-Path $BinDir 'agent-status.ps1')
    Copy-Item -Force (Join-Path $Here 'hooks\agentpad.ps1') (Join-Path $BinDir 'agentpad.ps1')
    Copy-Item -Force (Join-Path $Here 'hooks\agentpad.cmd') (Join-Path $BinDir 'agentpad.cmd')
    Copy-Item -Force (Join-Path $Here 'hooks\agentpad-mcp.py') (Join-Path $BinDir 'agentpad-mcp.py')
    Write-Host "  installed  $HookScript"
    Write-Host "  installed  $(Join-Path $BinDir 'agentpad.cmd')"
} elseif ($DryRun) {
    Write-Host "  would install scripts into $BinDir"
}

if ((Test-Path (Join-Path $HomeDir '.claude')) -or (Get-Command claude -ErrorAction SilentlyContinue)) {
    Write-Host 'Claude Code'
    Merge-HooksJson (Join-Path $HomeDir '.claude\settings.json') 'claude' 5 $false @(
        'SessionStart', 'UserPromptSubmit', 'PreToolUse:*', 'PostToolUseFailure:*',
        'PermissionRequest:*', 'PermissionDenied:*', 'Notification',
        'SubagentStart', 'SubagentStop', 'Stop', 'StopFailure', 'SessionEnd')
}

if ((Test-Path (Join-Path $HomeDir '.codex')) -or (Get-Command codex -ErrorAction SilentlyContinue)) {
    Write-Host 'Codex CLI'
    Merge-HooksJson (Join-Path $HomeDir '.codex\hooks.json') 'codex' 5 $false @(
        'SessionStart', 'UserPromptSubmit', 'PreToolUse:*', 'Stop')
}

if ((Test-Path (Join-Path $HomeDir '.gemini\antigravity-cli')) -or (Get-Command agy -ErrorAction SilentlyContinue)) {
    Write-Host 'Antigravity CLI'
    $f = Join-Path $HomeDir '.gemini\config\hooks.json'
    $Obj = Read-JsonHashtable $f
    if ($Uninstall) { $Obj.Remove('agentpad') }
    else {
        $Cmd = "powershell.exe -NoLogo -NoProfile -ExecutionPolicy Bypass -File `"$HookScript`" agy"
        $Obj['agentpad'] = @{
            enabled = $true
            SessionStart = @(@{ type = 'command'; command = "$Cmd SessionStart"; timeout = 5 })
            PreInvocation = @(@{ type = 'command'; command = "$Cmd PreInvocation"; timeout = 5 })
            Stop = @(@{ type = 'command'; command = "$Cmd Stop"; timeout = 5 })
            PreToolUse = @(@{ matcher = '.*'; hooks = @(@{ type = 'command'; command = "$Cmd PreToolUse"; timeout = 5 }) })
            PostToolUse = @(@{ matcher = '.*'; hooks = @(@{ type = 'command'; command = "$Cmd PostToolUse"; timeout = 5 }) })
        }
    }
    Write-Config $f ($Obj | ConvertTo-Json -Depth 10)
}

if ((Test-Path (Join-Path $HomeDir '.gemini\settings.json')) -or (Get-Command gemini -ErrorAction SilentlyContinue)) {
    Write-Host 'Gemini CLI'
    Merge-HooksJson (Join-Path $HomeDir '.gemini\settings.json') 'gemini' 5000 $true @(
        'SessionStart:*', 'BeforeAgent:*', 'BeforeTool:*', 'AfterAgent:*', 'Notification:*', 'SessionEnd:*')
}

$CopilotDir = if ($env:COPILOT_HOME) { $env:COPILOT_HOME } else { Join-Path $HomeDir '.copilot' }
if ((Test-Path $CopilotDir) -or (Get-Command copilot -ErrorAction SilentlyContinue)) {
    # Copilot CLI, the GitHub Copilot app, and VS Code agent mode read every file in hooks\, so AgentPad owns one.
    Write-Host 'GitHub Copilot'
    $f = Join-Path $CopilotDir 'hooks\agentpad.json'
    if ($Uninstall) {
        if (Test-Path $f) {
            if ($DryRun) { Write-Host "  would remove $f" } else { Remove-Item -Force $f; Write-Host "  removed    $f" }
        }
    } else {
        $Cmd = "powershell.exe -NoLogo -NoProfile -ExecutionPolicy Bypass -File `"$HookScript`" copilot"
        $hooks = [ordered]@{}
        foreach ($ev in @('SessionStart', 'UserPromptSubmit', 'PreToolUse', 'PostToolUseFailure', 'Notification',
                'SubagentStart', 'SubagentStop', 'Stop', 'SessionEnd')) {
            $hooks[$ev] = @([ordered]@{ type = 'command'; powershell = $Cmd; timeoutSec = 5 })
        }
        Write-Config $f ([ordered]@{ version = 1; hooks = $hooks } | ConvertTo-Json -Depth 10)
    }
}

if ($WithMcp -or $Uninstall) {
    $ApPs1 = Join-Path $BinDir 'agentpad.ps1'
    foreach ($mcpFile in @(
        (Join-Path $HomeDir '.claude.json'),
        (Join-Path $HomeDir '.cursor\mcp.json'),
        (Join-Path $HomeDir '.gemini\antigravity\mcp_config.json')
    )) {
        if ($Uninstall) {
            if (-not (Test-Path $mcpFile)) { continue }
            $Obj = Read-JsonHashtable $mcpFile
            if ($Obj.ContainsKey('mcpServers') -and ($Obj['mcpServers'] -is [hashtable]) -and $Obj['mcpServers'].ContainsKey('agentpad')) {
                Write-Host "MCP ($mcpFile)"
                $Obj['mcpServers'].Remove('agentpad')
                Write-Config $mcpFile ($Obj | ConvertTo-Json -Depth 10)
            }
        } elseif ((Test-Path (Split-Path -Parent $mcpFile)) -or (Test-Path $mcpFile)) {
            Write-Host "MCP ($mcpFile)"
            $Obj = Read-JsonHashtable $mcpFile
            if (-not $Obj.ContainsKey('mcpServers') -or -not ($Obj['mcpServers'] -is [hashtable])) { $Obj['mcpServers'] = @{} }
            $Obj['mcpServers']['agentpad'] = @{
                command = 'powershell.exe'
                args = @('-NoLogo', '-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', $ApPs1, 'mcp')
            }
            Write-Config $mcpFile ($Obj | ConvertTo-Json -Depth 10)
        }
    }
}

$Lplug = Join-Path $Here 'AgentPad.lplug4'
if (-not (Test-Path $Lplug)) { $Lplug = Join-Path $Here 'dist\AgentPad.lplug4' }
$DownloadsDir = Join-Path $HomeDir 'Downloads'
$VisibleBase = if (Test-Path $DownloadsDir) { $DownloadsDir } else { $HomeDir }
$VisibleDir = Join-Path $VisibleBase 'AgentPad'
$VisibleLplug = $Lplug
$KeypadProfile = Join-Path $Here 'profiles\AgentPad-Keypad.lp5'
$LogiPluginsDir = if ($env:LOCALAPPDATA) { Join-Path $env:LOCALAPPDATA 'Logi\LogiPluginService\Plugins' } else { '' }

if ($Uninstall) {
    if ($env:AGENTPAD_SKIP_OPEN -ne '1') {
        try { Start-Process 'loupedeck:plugin/AgentPad/uninstall' -ErrorAction SilentlyContinue; Start-Sleep -Seconds 1 } catch {}
    }
    if ($LogiPluginsDir) {
        foreach ($target in @((Join-Path $LogiPluginsDir 'AgentPad'), (Join-Path $LogiPluginsDir 'AgentPad.link'), (Join-Path $LogiPluginsDir 'AgentPadPlugin.link'))) {
            if (Test-Path $target) {
                Remove-Item -Recurse -Force -ErrorAction SilentlyContinue $target
                Write-Host "  removed    $target"
            }
        }
    }
    foreach ($clean in @($VisibleDir, $BinDir, (Join-Path $HomeDir '.agentboard\release'))) {
        if (Test-Path $clean) { Remove-Item -Recurse -Force -ErrorAction SilentlyContinue $clean }
    }
}

if (-not $HooksOnly -and -not $Uninstall -and ((Test-Path $Lplug) -or (Test-Path $KeypadProfile))) {
    Write-Host ''
    if ($DryRun) {
        Write-Host 'Logi Options+ files'
        Write-Host "  would save AgentPad.lplug4 and .lp5 profiles to $VisibleDir"
    } else {
        Write-Host 'Logi Options+ files (visible in Explorer)'
        New-Item -ItemType Directory -Force -Path $VisibleDir | Out-Null
        if (Test-Path $Lplug) {
            $VisibleLplug = Join-Path $VisibleDir 'AgentPad.lplug4'
            Copy-Item -Force $Lplug $VisibleLplug
            Write-Host "  saved      $VisibleLplug"
        }
        foreach ($p in @('AgentPad-Keypad.lp5', 'AgentPad-Dialpad.lp5')) {
            $src = Join-Path (Join-Path $Here 'profiles') $p
            if (Test-Path $src) {
                $dst = Join-Path $VisibleDir $p
                Copy-Item -Force $src $dst
                Write-Host "  saved      $dst"
            }
        }
        if (Test-Path (Join-Path $VisibleDir 'AgentPad-Keypad.lp5')) {
            $KeypadProfile = Join-Path $VisibleDir 'AgentPad-Keypad.lp5'
        }
    }
}

if ((Test-Path $VisibleLplug) -and -not $HooksOnly -and -not $Uninstall -and ($env:AGENTPAD_SKIP_OPEN -ne '1')) {
    Write-Host ''
    Write-Host 'Logi Options+ plugin'
    if ($DryRun) {
        Write-Host "  would install $VisibleLplug into $LogiPluginsDir\AgentPad and hot-reload"
    } else {
        $installedDirectly = $false
        if ($LogiPluginsDir) {
            try {
                Add-Type -AssemblyName System.IO.Compression.FileSystem
                $destPluginDir = Join-Path $LogiPluginsDir 'AgentPad'
                New-Item -ItemType Directory -Force -Path $destPluginDir | Out-Null
                # Clean previous .old DLLs, then rename any currently loaded DLLs so NTFS allows overwriting in place.
                Get-ChildItem -Path $destPluginDir -Recurse -Filter '*.old.*' -ErrorAction SilentlyContinue |
                    Remove-Item -Force -ErrorAction SilentlyContinue
                $stamp = [Guid]::NewGuid().ToString('N').Substring(0, 8)
                Get-ChildItem -Path $destPluginDir -Recurse -Filter '*.dll' -ErrorAction SilentlyContinue | ForEach-Object {
                    Move-Item -Force -LiteralPath $_.FullName -Destination ($_.FullName + ".old.$stamp") -ErrorAction SilentlyContinue
                }
                $stageDir = Join-Path $LogiPluginsDir ".AgentPad.stage.$stamp"
                [System.IO.Compression.ZipFile]::ExtractToDirectory($VisibleLplug, $stageDir)
                Copy-Item -Recurse -Force -Path (Join-Path $stageDir '*') -Destination $destPluginDir
                Remove-Item -Recurse -Force -LiteralPath $stageDir -ErrorAction SilentlyContinue
                Start-Process 'loupedeck:plugin/AgentPad/reload' -ErrorAction SilentlyContinue
                Write-Host "  installed  $destPluginDir and hot-reloaded in LogiPluginService"
                $installedDirectly = $true
            } catch {
                $installedDirectly = $false
            }
        }
        if (-not $installedDirectly) {
            Start-Process $VisibleLplug
            Write-Host "  opened     $VisibleLplug"
            Write-Host "  IMPORTANT: Click 'Install' / 'Continue' on the AgentPad prompt in Logi Options+ first."
        }
    }
}

if ((Test-Path $KeypadProfile) -and -not $HooksOnly -and -not $Uninstall -and -not $DryRun) {
    Write-Host ''
    Write-Host 'Logi Options+ layout'
    Write-Host "  1-key setup:  drag 'AgentPad Workspace (all 9 keys)' onto any single key"
    Write-Host '  Full profile: click ''+'' -> Import Profile and pick:'
    Write-Host "                $KeypadProfile"
}

Write-Host ''
if ($Uninstall) { Write-Host 'AgentPad plugin, Downloads\AgentPad, and hooks removed.' }
elseif ($DryRun) { Write-Host 'Dry run: nothing changed.' }
else { Write-Host "Done. Add $BinDir to your PATH to run 'agentpad' from any terminal." }
