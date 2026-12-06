<#
.SYNOPSIS
    Pulls the current debug log of a connected Quest into <project>\Game-Logs\.

.DESCRIPTION
    Works over MTP through the Windows shell namespace, so it needs neither ADB nor
    developer mode - exactly the way a file is copied out with Windows Explorer.

    Game-Logs\ always holds the NEWEST headset log: the local copy is replaced on every
    run. Only the local copy is written - the file on the headset is READ, never
    modified, moved or deleted.

    Sources (first hit wins, tried in order) - all written WITHOUT any permission:
      1. Download/QuestFPV/questfpv_log.txt            - MediaStore copy, refreshed every 12 s,
                                                         on focus loss and on quit.
      2. Android/media/<pkg>/logs/questfpv_log.txt     - the live original.
      3. Android/data/<pkg>/files/logs/questfpv_log.txt - fallback (often hidden over MTP).

    Exit codes: 0 = fetched + verified, 1 = no headset or no log found (not an error for
    an automated run), 2 = copy could not be verified.

.EXAMPLE
    powershell -ExecutionPolicy Bypass -File Tools\FetchLogFromQuest.ps1
#>
[CmdletBinding()]
param(
    # Name fragment of the device in "This PC" (the Quest shows up as "Quest 3").
    [string]$DeviceNameMatch = 'Quest',
    # Android package of the game (used for the app-private fallback path).
    [string]$PackageName = 'com.fpvsim.quest',
    # Remote file name of the log.
    [string]$RemoteName = 'questfpv_log.txt',
    # Where the newest copy lands. Default: <project>\Game-Logs\
    [string]$TargetDir,
    # How long to wait for the copy to arrive (the log is a few MB at most).
    [int]$TimeoutSeconds = 60,
    # internal: set when this script calls itself for each log file
    [switch]$Single
)

# Two logs: the game log and the Android boot logcat (written even if Unity hangs).
if (-not $Single -and -not $PSBoundParameters.ContainsKey('RemoteName')) {
    $codes = @()
    foreach ($n in @('questfpv_log.txt', 'questfpv_logcat.txt')) {
        & powershell -NoProfile -ExecutionPolicy Bypass -File $PSCommandPath -RemoteName $n -Single
        $codes += $LASTEXITCODE
    }
    if ($codes -contains 0) { exit 0 } else { exit 1 }
}

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot

function Say  { param($m) Write-Host "[fetch] $m" }
function Warn { param($m) Write-Host "[fetch] WARN: $m" -ForegroundColor Yellow }

if (-not $TargetDir) { $TargetDir = Join-Path $root 'Game-Logs' }
New-Item -ItemType Directory -Path $TargetDir -Force | Out-Null

# ---------------------------------------------------------------- locate the device
$shell = New-Object -ComObject Shell.Application
$pc = $shell.NameSpace(0x11)   # This PC / Der PC
if (-not $pc) { Warn "Shell:This PC not available."; exit 1 }

$device = $null
foreach ($d in $pc.Items()) {
    if ($d.Name -like "*$DeviceNameMatch*") { $device = $d; break }
}
if (-not $device) {
    Warn "no device matching '$DeviceNameMatch' is connected."
    exit 1
}
Say ("device : {0}" -f $device.Name)

# Internal shared storage (English/German/...) -> the storage root.
$storage = $null
foreach ($c in $device.GetFolder.Items()) {
    if ($c.Name -match 'shared|gemeinsamer|internal') { $storage = $c; break }
}
if (-not $storage) { $storage = $device }

function Get-ChildFolder {
    param($parent, [string]$name)
    try {
        foreach ($i in $parent.GetFolder.Items()) {
            if ($i.IsFolder -and $i.Name -ieq $name) { return $i }
        }
    } catch { }
    return $null
}

function Get-FileItem {
    param($folder, [string]$name)
    try {
        foreach ($i in $folder.GetFolder.Items()) {
            if (-not $i.IsFolder -and $i.Name -eq $name) { return $i }
        }
    } catch { }
    return $null
}

function Get-ItemSize {
    param($item)
    try {
        $s = $item.ExtendedProperty('System.Size')
        if ($null -ne $s) { return [int64]$s }
    } catch { }
    try { return [int64]$item.Size } catch { }
    return -1
}

# ---------------------------------------------------------------- find the log
# 1) Download/...  2) Android/media/<pkg>/...  3) Android/data/<pkg>/files/... (may be hidden over MTP)
$remoteItem = $null
$remoteWhere = ''

if ($true) {
    $android  = Get-ChildFolder $storage 'Android'
    $media    = if ($android) { Get-ChildFolder $android 'media' } else { $null }
    $mediaPkg = if ($media)   { Get-ChildFolder $media $PackageName } else { $null }
    $logs     = if ($mediaPkg) { Get-ChildFolder $mediaPkg 'logs' } else { $null }
    if ($logs) {
        $remoteItem = Get-FileItem $logs $RemoteName
        if ($remoteItem) { $remoteWhere = "Android/media/$PackageName/logs/$RemoteName" }
    }
}

if (-not $remoteItem) {
    $download = Get-ChildFolder $storage 'Download'
    $dlSub    = if ($download) { Get-ChildFolder $download 'QuestFPV' } else { $null }
    if ($dlSub) {
        $remoteItem = Get-FileItem $dlSub $RemoteName
        if ($remoteItem) { $remoteWhere = "Download/QuestFPV/$RemoteName" }
    }
}
# list the Download copies too (an older install can leave "questfpv_log (1).txt" behind)
try { $dlSub = Get-ChildFolder (Get-ChildFolder $storage 'Download') 'QuestFPV'; if ($dlSub) { Say ("Download/QuestFPV: " + (($dlSub.GetFolder.Items() | ForEach-Object { $_.Name }) -join ', ')) } } catch { }

if (-not $remoteItem) {
    $android = Get-ChildFolder $storage 'Android'
    $data    = if ($android) { Get-ChildFolder $android 'data' }  else { $null }
    $pkg     = if ($data)    { Get-ChildFolder $data $PackageName } else { $null }
    $files   = if ($pkg)     { Get-ChildFolder $pkg 'files' }       else { $null }
    $logs2   = if ($files)   { Get-ChildFolder $files 'logs' }      else { $null }
    if ($logs2) {
        $remoteItem = Get-FileItem $logs2 $RemoteName
        if ($remoteItem) { $remoteWhere = "Android/data/$PackageName/files/logs/$RemoteName" }
    }
}

if (-not $remoteItem) {
    # diagnostics: what the headset shows over MTP
    try {
        $dl = Get-ChildFolder $storage 'Download'
        if ($dl) { Say ("Download   : " + (($dl.GetFolder.Items() | ForEach-Object { $_.Name }) -join ', ')) }
        $sub = if ($dl) { Get-ChildFolder $dl 'QuestFPV' } else { $null }
        if ($sub) { Say ("Download/QuestFPV: " + (($sub.GetFolder.Items() | ForEach-Object { $_.Name }) -join ', ')) }
        $an = Get-ChildFolder $storage 'Android'
        $me = if ($an) { Get-ChildFolder $an 'media' } else { $null }
        if ($me) { Say ("Android/media: " + (($me.GetFolder.Items() | ForEach-Object { $_.Name }) -join ', ')) }
        $mp = if ($me) { Get-ChildFolder $me $PackageName } else { $null }
        if ($mp) { Say ("Android/media/" + $PackageName + ": " + (($mp.GetFolder.Items() | ForEach-Object { $_.Name }) -join ', ')) }
        $da = if ($an) { Get-ChildFolder $an 'data' } else { $null }
        if ($da) { Say ("Android/data (Auszug): " + (($da.GetFolder.Items() | Where-Object { $_.Name -like '*fpv*' -or $_.Name -like '*questsaber*' } | ForEach-Object { $_.Name }) -join ', ')) }
        $dp = if ($da) { Get-ChildFolder $da $PackageName } else { $null }
        function Walk($f, $prefix, $depth) {
            if (-not $f -or $depth -gt 4) { return }
            foreach ($i in $f.GetFolder.Items()) {
                Say ("  " + $prefix + "/" + $i.Name + $(if ($i.IsFolder) { "/" } else { " (" + (Get-ItemSize $i) + " B)" }))
                if ($i.IsFolder) { Walk $i ($prefix + "/" + $i.Name) ($depth + 1) }
            }
        }
        if ($dp) { Say "Android/data/$PackageName :"; Walk $dp "" 0 }
    } catch { Warn ("listing failed: " + $_.Exception.Message) }
    Warn "no $RemoteName on the headset yet. Start QuestFPV once (the log is written on the first"
    Warn "frame and copied to Download/QuestFPV after a few seconds), then retry."
    exit 1
}

$remoteSize = Get-ItemSize $remoteItem
if ($remoteSize -lt 0) {
    Warn "could not read the size of the remote log."
    exit 2
}
Say ("source : {0} ({1:N0} bytes)" -f $remoteWhere, $remoteSize)

# ---------------------------------------------------------------- copy (local only)
$localPath = Join-Path $TargetDir $RemoteName

# Replacing the LOCAL file is what makes Game-Logs always show the newest session.
# Nothing on the headset is touched.
if (Test-Path -LiteralPath $localPath) {
    Remove-Item -LiteralPath $localPath -Force -ErrorAction Stop
}

$localNs = $shell.NameSpace($TargetDir)
if (-not $localNs) { Warn "cannot open target folder: $TargetDir"; exit 2 }

$sw = [Diagnostics.Stopwatch]::StartNew()
# 4 no progress UI + 16 yes-to-all + 512 + 1024 no failure UI (same flags as the push script)
try {
    $localNs.CopyHere($remoteItem, 1556)
} catch {
    Warn ("CopyHere failed: {0}" -f $_.Exception.Message)
    exit 2
}

$deadline = (Get-Date).AddSeconds($TimeoutSeconds)
$localSize = -1
while ((Get-Date) -lt $deadline) {
    Start-Sleep -Milliseconds 500
    $item = Get-Item -LiteralPath $localPath -ErrorAction SilentlyContinue
    if ($item) { $localSize = $item.Length; if ($localSize -eq $remoteSize) { break } }
}
$sw.Stop()

if ($localSize -ne $remoteSize) {
    Warn ("copy could not be verified: local {0} vs remote {1} bytes after {2:N0}s" -f `
          $localSize, $remoteSize, $sw.Elapsed.TotalSeconds)
    exit 2
}

Say ("done   : {0} ({1:N0} bytes, {2:N1}s)" -f $localPath, $localSize, $sw.Elapsed.TotalSeconds)

# ---------------------------------------------------------------- quick peek
# The header identifies the build that produced the log - that is the first thing to
# check when a log and an APK do not match. Best effort only.
try {
    # the file holds several sessions: the LAST header belongs to the newest one
    $app  = Select-String -LiteralPath $localPath -Pattern '^\s*App\s+:' | Select-Object -Last 1
    if ($app) { Say ("build  : {0}" -f $app.Line.Trim()) }
    $dirty = Select-String -LiteralPath $localPath -Pattern 'Letzte Sitzung' | Select-Object -Last 1
    if ($dirty) { Say ("vorher : {0}" -f $dirty.Line.Trim()) }
    $errs = (Select-String -LiteralPath $localPath -Pattern ' (ERROR|EXCEPTION|FATAL):').Count
    Say ("fehler : {0} ERROR/EXCEPTION-Zeilen im Log" -f $errs)
} catch { }
exit 0
