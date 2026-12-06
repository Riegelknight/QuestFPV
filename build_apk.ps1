# QuestFPV: headless Unity build (no editor UI) -> Builds\QuestFPV-fpvN.apk
# Run: powershell -ExecutionPolicy Bypass -File "Y:\Unity\QuestFPV\build_apk.ps1"
# Same flow as QuestSaber's build_apk.ps1. After a successful build the APK is also copied
# into the Download folder of a USB-connected Quest (MTP, no ADB / developer mode).
# Set $env:QUESTFPV_NO_PUSH = '1' to only build.

$ErrorActionPreference = 'Stop'
$Unity   = 'Y:\Unity\6000.6.5f1\Editor\Unity.exe'
$Project = $PSScriptRoot
$LogDir  = Join-Path $Project '_buildlogs'
New-Item -ItemType Directory -Force -Path $LogDir | Out-Null
# only the newest 10 build logs are kept (each is ~1 MB)
Get-ChildItem -Path $LogDir -Filter 'build-*.log' -File -ErrorAction SilentlyContinue |
  Sort-Object LastWriteTime -Descending | Select-Object -Skip 10 | Remove-Item -Force -ErrorAction SilentlyContinue
$stamp   = Get-Date -Format 'yyyyMMdd-HHmmss'
$log     = Join-Path $LogDir "build-$stamp.log"

if (-not (Test-Path -LiteralPath $Unity)) {
  Write-Host "Unity nicht gefunden: $Unity  (Pfad oben in build_apk.ps1 anpassen)"
  exit 3
}

# 1) An open editor on THIS project holds the project lock: ask it to close gracefully.
$lock = Join-Path $Project 'Temp\UnityLockfile'
$running = Get-Process -Name Unity -ErrorAction SilentlyContinue
if ($running -and (Test-Path -LiteralPath $lock)) {
  Write-Host "Unity hat das Projekt offen. Bitte Editor schliessen bzw. Speichern bestaetigen ..."
  $running | ForEach-Object { [void]$_.CloseMainWindow() }
  $waited = 0
  while ((Test-Path -LiteralPath $lock) -and (Get-Process -Name Unity -ErrorAction SilentlyContinue) -and $waited -lt 120) {
    Start-Sleep -Seconds 5; $waited += 5
  }
  if ((Get-Process -Name Unity -ErrorAction SilentlyContinue) -and (Test-Path -LiteralPath $lock)) {
    Write-Host "ABBRUCH: Unity ist noch offen. Bitte schliessen und Skript erneut starten."
    exit 2
  }
}

# 2) Headless build through the project's build entry point
$uargs = @('-batchmode','-quit','-buildTarget','Android',
           '-projectPath', $Project,
           '-executeMethod','FPVSim.EditorTools.ProjectSetup.BuildFromCommandLine',
           '-logFile', $log)
Write-Host "Starte Build, Log: $log"
$p = Start-Process -FilePath $Unity -ArgumentList $uargs -PassThru -Wait
Write-Host "Unity-Exitcode: $($p.ExitCode)"

# 3) Result: the single APK in Builds\
$apk = Get-ChildItem -Path (Join-Path $Project 'Builds') -Filter 'QuestFPV-*.apk' -File -ErrorAction SilentlyContinue |
       Sort-Object LastWriteTime -Descending | Select-Object -First 1
if ($p.ExitCode -eq 0 -and $apk) {
  Write-Host "OK: $($apk.FullName)"
  Select-String -LiteralPath $log -Pattern '\[push\]' | ForEach-Object { Write-Host $_.Line }
} else {
  Write-Host "FEHLER: siehe Log $log"
  Select-String -LiteralPath $log -Pattern 'error CS|\[FPV\]' | Select-Object -Last 20 | ForEach-Object { Write-Host $_.Line }
}
exit $p.ExitCode
