param(
  [string]$UnityPath = '',
  [string]$ProjectPath = '',
  [string]$LogsDir = 'artifacts/logs',
  # Stop Unity if it has not finished after this many minutes. 0 waits without a limit.
  [int]$TimeoutMinutes = 0
)

# Compiles the project in a Unity batch run.
# Exit code: 0 = compiled, 1 = compile errors (or Unity failed), 2 = could not run
# (Unity not installed, no license, project open in another Unity, packages unresolved).
# With an Editor already open on the project, use `unity recompile` instead
# (docs/03_guides/COMPILATION_GUARD_PROTOCOL.md 2.1.2).

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'lib/unity-batch.ps1')

$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
if (-not $ProjectPath) { $ProjectPath = $repoRoot }
$ProjectPath = (Resolve-Path -LiteralPath $ProjectPath).Path
if (-not [IO.Path]::IsPathRooted($LogsDir)) { $LogsDir = Join-Path $repoRoot $LogsDir }
New-Item -ItemType Directory -Force -Path $LogsDir | Out-Null
$logFile = Join-Path $LogsDir 'compile-check.log'

Write-Host '--- Unity Compile Check ---'
Write-Host "Project Path: $ProjectPath"

try { $unityExe = Resolve-VastcoreUnityEditor -ProjectPath $ProjectPath -Override $UnityPath }
catch {
  Write-Host "CANNOT RUN: $($_.Exception.Message)"
  exit 2
}
Write-Host "Unity Path:   $unityExe"
Write-Host "Log File:     $logFile"

$holders = Get-VastcoreProjectUse -ProjectPath $ProjectPath
if ($holders.Count -gt 0) {
  Write-Host 'CANNOT RUN: the project is in use.'
  $holders | ForEach-Object { Write-Host "  $_" }
  Write-Host '  With an Editor open, use: unity recompile --project-path <project> --format json'
  Write-Host '  Otherwise close that Unity, or check a copy with -ProjectPath.'
  exit 2
}

# A stale log must not be read as this run's result.
if (Test-Path -LiteralPath $logFile) { Remove-Item -LiteralPath $logFile -Force }

$unityArgs = @(
  '-batchmode',
  '-nographics',
  '-quit',
  '-projectPath', "`"$ProjectPath`"",
  '-logFile', "`"$logFile`""
)
$exitCode = Invoke-VastcoreUnityBatch -UnityExe $unityExe -Arguments $unityArgs -TimeoutMinutes $TimeoutMinutes
$diagnosis = Get-VastcoreUnityLogDiagnosis -LogPath $logFile

if ($null -eq $exitCode) {
  Write-Host "CANNOT RUN: Unity timed out. Log: $logFile"
  exit 2
}
if ($diagnosis.Blockers.Count -gt 0) {
  Write-Host "CANNOT RUN (Unity exit code $exitCode):"
  $diagnosis.Blockers | ForEach-Object { Write-Host "  $_" }
  Write-Host "Log: $logFile"
  exit 2
}
if ($diagnosis.CompileErrors.Count -gt 0) {
  Write-Host "✗ Compilation check failed: $($diagnosis.CompileErrors.Count) compile error(s), Unity exit code $exitCode."
  $diagnosis.CompileErrors | Select-Object -First 20 | ForEach-Object { Write-Host "  $_" }
  if ($diagnosis.CompileErrors.Count -gt 20) { Write-Host "  ... $($diagnosis.CompileErrors.Count - 20) more in $logFile" }
  exit 1
}
if ($exitCode -ne 0) {
  Write-Host "✗ Compilation check failed with exit code $exitCode and no compile error in the log."
  Write-Host "Check logs for details: $logFile"
  exit 1
}

Write-Host '✓ Compilation check passed.'
exit 0
