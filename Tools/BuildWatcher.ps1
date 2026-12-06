<#
.SYNOPSIS
    Lets Claude (whose console runs in a Linux VM that cannot start Windows programs) trigger
    QuestFPV builds. Watches _agent\ for request files and runs ONLY these fixed actions -
    no other command can be triggered through this script:

    _agent\build.request     -> build_apk.ps1           (content: "push" or "nopush")
    _agent\fetchlog.request  -> Tools\FetchLogFromQuest.ps1 (log of a USB-connected Quest
                                into Game-Logs\, read-only on the headset)

    Result:   _agent\build.status       (RUNNING / DONE exit=<code> log=<path>)
              _agent\build-output.txt   (console output of the build)

    Stop with Ctrl+C or by closing the window.
#>
$ErrorActionPreference = 'Continue'
$root  = Split-Path -Parent $PSScriptRoot
$agent = Join-Path $root '_agent'
New-Item -ItemType Directory -Force -Path $agent | Out-Null
$req    = Join-Path $agent 'build.request'
$status = Join-Path $agent 'build.status'
$out    = Join-Path $agent 'build-output.txt'

Write-Host "[watcher] QuestFPV Build-Waechter laeuft. Wartet auf $req  (Ctrl+C beendet)"
Set-Content -LiteralPath $status -Value ("IDLE since " + (Get-Date -Format s)) -Encoding UTF8

$fetchReq = Join-Path $agent 'fetchlog.request'
$fetchOut = Join-Path $agent 'fetchlog-output.txt'

while ($true) {
    if (Test-Path -LiteralPath $fetchReq) {
        Remove-Item -LiteralPath $fetchReq -Force -ErrorAction SilentlyContinue
        Write-Host "[watcher] $(Get-Date -Format s) Log von der Quest holen ..."
        & powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $root 'Tools\FetchLogFromQuest.ps1') *>&1 |
            Tee-Object -FilePath $fetchOut | Out-Host
        Add-Content -LiteralPath $fetchOut -Value ("EXIT=" + $LASTEXITCODE + " at " + (Get-Date -Format s))
    }
    if (Test-Path -LiteralPath $req) {
        $mode = (Get-Content -LiteralPath $req -Raw -ErrorAction SilentlyContinue)
        Remove-Item -LiteralPath $req -Force -ErrorAction SilentlyContinue
        $env:QUESTFPV_NO_PUSH = if ($mode -match 'nopush') { '1' } else { '0' }
        $started = Get-Date -Format s
        Set-Content -LiteralPath $status -Value "RUNNING since $started mode=$mode" -Encoding UTF8
        Write-Host "[watcher] $started Build gestartet (mode=$($mode.Trim()))"
        & powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $root 'build_apk.ps1') *>&1 |
            Tee-Object -FilePath $out | Out-Host
        $code = $LASTEXITCODE
        $log = Get-ChildItem (Join-Path $root '_buildlogs') -Filter 'build-*.log' -ErrorAction SilentlyContinue |
               Sort-Object LastWriteTime -Descending | Select-Object -First 1
        Set-Content -LiteralPath $status -Value ("DONE exit=$code started=$started finished=" + (Get-Date -Format s) +
            " log=" + $(if ($log) { $log.Name } else { '-' })) -Encoding UTF8
        Write-Host "[watcher] fertig, exit=$code"
    }
    Start-Sleep -Seconds 3
}
