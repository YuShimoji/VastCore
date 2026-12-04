param(
  [ValidateSet('editmode','playmode','all')] [string]$TestMode = 'all',
  [string]$UnityPath = '',
  [string]$ProjectPath = '',
  [string]$ResultsDir = 'artifacts/test-results',
  [string]$LogsDir = 'artifacts/logs',
  # Passed to Unity as -testFilter (test names, or a regex of full names). Run the narrow tests first.
  [string]$TestFilter = '',
  # Print the summary of an existing results XML (from this script or `unity test`) and exit.
  [string]$Summarize = '',
  # Stop Unity if a mode has not finished after this many minutes. 0 waits without a limit.
  [int]$TimeoutMinutes = 0,
  # Kept for callers that still pass it: a run with zero tests is always a failure now.
  [switch]$RequireNonZeroTests
)

# Runs the EditMode / PlayMode suites in a Unity batch run and prints which tests failed.
# Exit code: 0 = all passed, 1 = failures, compile errors or zero tests, 2 = could not run
# (Unity not installed, no license, project open in another Unity, packages unresolved).

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'lib/unity-batch.ps1')

function Write-TestSummary {
  param([string]$Label, [string]$ResultsPath)
  $summary = Get-VastcoreTestSummary -ResultsPath $ResultsPath
  Write-Host "${Label}: total $($summary.Total), passed $($summary.Passed), failed $($summary.Failed), inconclusive $($summary.Inconclusive), skipped $($summary.Skipped)"
  $shown = 0
  foreach ($case in $summary.FailedCases) {
    if ($shown -ge 50) { Write-Host "  ... $($summary.FailedCases.Count - $shown) more in $ResultsPath"; break }
    Write-Host "  FAILED $($case.Name)"
    if ($case.Message) { Write-Host "         $($case.Message)" }
    $shown++
  }
  if ($summary.Total -le 0) {
    Write-Host "FAIL: $Label ran zero tests. A filter that matches nothing, or an assembly that did not load, is not a pass."
    return 1
  }
  if ($summary.Failed -gt 0) { return 1 }
  Write-Host "PASS: $Label"
  return 0
}

if ($Summarize) {
  if (-not (Test-Path -LiteralPath $Summarize)) { Write-Host "CANNOT RUN: results file not found: $Summarize"; exit 2 }
  exit (Write-TestSummary -Label ([IO.Path]::GetFileName($Summarize)) -ResultsPath (Resolve-Path -LiteralPath $Summarize).Path)
}

$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
if (-not $ProjectPath) { $ProjectPath = $repoRoot }
$ProjectPath = (Resolve-Path -LiteralPath $ProjectPath).Path
if (-not [IO.Path]::IsPathRooted($ResultsDir)) { $ResultsDir = Join-Path $repoRoot $ResultsDir }
if (-not [IO.Path]::IsPathRooted($LogsDir)) { $LogsDir = Join-Path $repoRoot $LogsDir }
New-Item -ItemType Directory -Force -Path $ResultsDir | Out-Null
New-Item -ItemType Directory -Force -Path $LogsDir | Out-Null

try { $unityExe = Resolve-VastcoreUnityEditor -ProjectPath $ProjectPath -Override $UnityPath }
catch {
  Write-Host "CANNOT RUN: $($_.Exception.Message)"
  exit 2
}
Write-Host "Using Unity Editor: $unityExe"
Write-Host "Project Path:       $ProjectPath"

$holders = Get-VastcoreProjectUse -ProjectPath $ProjectPath
if ($holders.Count -gt 0) {
  Write-Host 'CANNOT RUN: the project is in use.'
  $holders | ForEach-Object { Write-Host "  $_" }
  Write-Host '  With an Editor open, use: unity command test run --project-path <project> -- --mode editor'
  Write-Host '  Otherwise close that Unity, or test a copy with -ProjectPath.'
  exit 2
}

function Invoke-TestMode {
  param([string]$Mode)

  $platform = if ($Mode -eq 'editmode') { 'EditMode' } else { 'PlayMode' }
  $results = Join-Path $ResultsDir "$Mode-results.xml"
  $log = Join-Path $LogsDir "$Mode.log"
  # Stale files must not be read as this run's result.
  foreach ($stale in @($results, $log)) {
    if (Test-Path -LiteralPath $stale) { Remove-Item -LiteralPath $stale -Force }
  }

  $unityArgs = @(
    '-batchmode', '-nographics',
    '-projectPath', "`"$ProjectPath`"",
    '-runTests', '-testPlatform', $platform,
    '-testResults', "`"$results`"",
    '-logFile', "`"$log`""
  )
  if ($TestFilter) { $unityArgs += @('-testFilter', "`"$TestFilter`"") }

  Write-Host "Running $Mode tests..."
  $exitCode = Invoke-VastcoreUnityBatch -UnityExe $unityExe -Arguments $unityArgs -TimeoutMinutes $TimeoutMinutes
  if ($null -eq $exitCode) {
    Write-Host "CANNOT RUN: Unity timed out during $Mode. Log: $log"
    return 2
  }

  if (-not (Test-Path -LiteralPath $results)) {
    $diagnosis = Get-VastcoreUnityLogDiagnosis -LogPath $log
    if ($diagnosis.Blockers.Count -gt 0) {
      Write-Host "CANNOT RUN $Mode (Unity exit code $exitCode):"
      $diagnosis.Blockers | ForEach-Object { Write-Host "  $_" }
      Write-Host "Log: $log"
      return 2
    }
    if ($diagnosis.CompileErrors.Count -gt 0) {
      Write-Host "FAIL: $Mode did not run because of $($diagnosis.CompileErrors.Count) compile error(s)."
      $diagnosis.CompileErrors | Select-Object -First 20 | ForEach-Object { Write-Host "  $_" }
      return 1
    }
    Write-Host "FAIL: $Mode produced no results file (Unity exit code $exitCode). Log: $log"
    return 1
  }

  $code = Write-TestSummary -Label $Mode -ResultsPath $results
  if ($code -eq 0 -and $exitCode -ne 0) {
    Write-Host "FAIL: $Mode results show no failure but Unity returned exit code $exitCode. Log: $log"
    $code = 1
  }
  Write-Host "Results: $results"
  return $code
}

$modes = if ($TestMode -eq 'all') { @('editmode', 'playmode') } else { @($TestMode) }
$worst = 0
foreach ($mode in $modes) {
  $code = Invoke-TestMode -Mode $mode
  if ($code -gt $worst) { $worst = $code }
  if ($code -eq 2) { break }   # the next mode would be blocked for the same reason
}
exit $worst
