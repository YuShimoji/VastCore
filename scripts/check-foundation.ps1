[CmdletBinding()]
param(
  # Run only these checks (names below). Default: all.
  [string[]]$Only = @(),
  # Leave these checks out.
  [string[]]$Skip = @(),
  # Also run each check's own self-test (assemblies, structure, textures, prop-usage).
  [switch]$SelfTest,
  # Passed to the state check; empty accepts any branch named in runtime-state.
  [string]$ExpectedBranch = '',
  # Print every check's output, not only the ones that did not pass.
  [switch]$ShowOutput
)

# One entry for every check that needs no Unity Editor and no license.
# CI (.github/workflows/foundation.yml) runs the same script, so local and CI results match.
#
#   state        docs/runtime-state.md and the canonical documents   (check-project-state.ps1)
#   assemblies   asmdef layout against ASSEMBLY_ARCHITECTURE.md      (check-assemblies.py)
#   structure    manifest/lock, JSON, GUIDs, .meta pairs, path case  (codex/check.mjs)
#   region-core  RegionMap/Core compiles without UnityEngine, C# 9   (tools/RegionMapPreview)
#   textures     static texture rules                                (check-textures.ps1)
#   prop-usage   prop lifecycle and legacy reference counts          (check-prop-usage.py)
#   model-trials model comparison loop self-test (numpy, Pillow)     (model_trial_loop.py)
#   quality      quality ledgers (criteria / complaints) are well formed (quality/judge.py)
#   unfinished   work closed without being finished, failing criteria nobody owns (quality/unfinished.py)
#
# Exit code: 0 = all passed, 1 = at least one check found problems,
# 2 = nothing failed but at least one check could not run (tool missing).
# Compilation of the Unity assemblies, EditMode / PlayMode and anything visual are NOT covered:
# use check-compile.ps1 and run-tests.ps1 for those.

$ErrorActionPreference = 'Stop'
$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$shell = (Get-Process -Id $PID).Path

function Find-Tool {
  param([string[]]$Names)
  foreach ($name in $Names) {
    $command = Get-Command $name -ErrorAction SilentlyContinue | Select-Object -First 1
    if ($command) { return $command.Source }
  }
  return $null
}

# "python3" on Windows is often the Store stub that only prints an install hint.
$pythonNames = if ($env:OS -eq 'Windows_NT') { @('python', 'py') } else { @('python3', 'python') }
$python = Find-Tool $pythonNames
$node = Find-Tool @('node')
$dotnet = Find-Tool @('dotnet')

# Each check is a tool plus one or more argument lists, run in order until one does not pass.
# The lists are added one at a time: building a nested array through a pipeline would flatten it.
function New-Check {
  param([string]$Tool, [string]$Missing = '')
  return @{ Tool = $Tool; Missing = $Missing; Runs = New-Object System.Collections.Generic.List[object] }
}

$assembliesScript = Join-Path $PSScriptRoot 'check-assemblies.py'
$structureScript = Join-Path $PSScriptRoot 'codex/check.mjs'
$texturesScript = Join-Path $PSScriptRoot 'check-textures.ps1'

$checks = [ordered]@{}

$checks['state'] = New-Check -Tool $shell
$stateArguments = @('-NoProfile', '-File', (Join-Path $PSScriptRoot 'check-project-state.ps1'))
if ($ExpectedBranch) { $stateArguments += @('-ExpectedBranch', $ExpectedBranch) }
$checks['state'].Runs.Add($stateArguments)

$checks['assemblies'] = New-Check -Tool $python -Missing 'python not found'
if ($SelfTest) { $checks['assemblies'].Runs.Add(@($assembliesScript, '--self-test')) }
$checks['assemblies'].Runs.Add(@($assembliesScript))

$checks['structure'] = New-Check -Tool $node -Missing 'node not found (Node.js 22 or newer)'
if ($SelfTest) { $checks['structure'].Runs.Add(@('--test', (Join-Path $PSScriptRoot 'codex/check.test.mjs'))) }
$checks['structure'].Runs.Add(@($structureScript))

$checks['region-core'] = New-Check -Tool $dotnet -Missing 'dotnet not found (.NET SDK 9 or newer)'
$checks['region-core'].Runs.Add(@('build', (Join-Path $repoRoot 'tools/RegionMapPreview/RegionMapPreview.csproj'), '-c', 'Release', '-v', 'q', '-nologo'))

$checks['textures'] = New-Check -Tool $shell
if ($SelfTest) { $checks['textures'].Runs.Add(@('-NoProfile', '-File', $texturesScript, '-SelfTest')) }
$checks['textures'].Runs.Add(@('-NoProfile', '-File', $texturesScript))

$propUsageScript = Join-Path $PSScriptRoot 'check-prop-usage.py'
$checks['prop-usage'] = New-Check -Tool $python -Missing 'python not found'
if ($SelfTest) { $checks['prop-usage'].Runs.Add(@($propUsageScript, '--self-test')) }
$checks['prop-usage'].Runs.Add(@($propUsageScript))

$checks['model-trials'] = New-Check -Tool $python -Missing 'python not found'
$checks['model-trials'].Runs.Add(@((Join-Path $PSScriptRoot 'model_trial_loop.py'), 'selftest'))

# 品質の自動検査の台帳の形（docs/quality/README.md）。測定そのものは scripts/quality/run.py
$checks['quality'] = New-Check -Tool $python -Missing 'python not found'
$checks['quality'].Runs.Add(@((Join-Path $PSScriptRoot 'quality/judge.py'), 'check', '--criteria', (Join-Path $repoRoot 'docs/quality/criteria.json'), '--complaints', (Join-Path $repoRoot 'docs/quality/complaints.json')))

# 閉じたが終わっていない作業と、担当のいない不合格（docs/quality/README.md）
$unfinishedScript = Join-Path $PSScriptRoot 'quality/unfinished.py'
$checks['unfinished'] = New-Check -Tool $python -Missing 'python not found'
if ($SelfTest) { $checks['unfinished'].Runs.Add(@($unfinishedScript, '--self-test')) }
$checks['unfinished'].Runs.Add(@($unfinishedScript))

# `-File script.ps1 -Only a,b` hands the list over as one string, so split it here.
$Only = @($Only | ForEach-Object { $_ -split ',' } | ForEach-Object { $_.Trim() } | Where-Object { $_ })
$Skip = @($Skip | ForEach-Object { $_ -split ',' } | ForEach-Object { $_.Trim() } | Where-Object { $_ })

$unknown = @($Only + $Skip | Where-Object { $_ -and -not $checks.Contains($_) })
if ($unknown.Count -gt 0) {
  Write-Host "Unknown check name(s): $($unknown -join ', '). Known: $($checks.Keys -join ', ')."
  exit 2
}

Write-Host '== Foundation checks (no Unity) =='
$results = @()
# The tools print UTF-8. Read their output as UTF-8 so Japanese messages are not garbled on a
# console with another code page; the previous setting is restored at the end.
$previousEncoding = [Console]::OutputEncoding
try { [Console]::OutputEncoding = New-Object System.Text.UTF8Encoding($false) } catch { }
Push-Location $repoRoot
try {
  foreach ($name in $checks.Keys) {
    if (($Only.Count -gt 0 -and $Only -notcontains $name) -or $Skip -contains $name) { continue }
    $check = $checks[$name]
    if (-not $check.Tool) {
      $results += [pscustomobject]@{ Name = $name; Status = 'CANNOT RUN'; Seconds = 0; Note = $check.Missing }
      continue
    }
    $watch = [Diagnostics.Stopwatch]::StartNew()
    $status = 'PASS'; $note = ''; $output = @()
    foreach ($arguments in $check.Runs) {
      $previous = $ErrorActionPreference
      $ErrorActionPreference = 'Continue'   # a tool writing to stderr is not a script error
      $output += & $check.Tool @arguments 2>&1 | ForEach-Object { "$_" }
      $code = $LASTEXITCODE
      $ErrorActionPreference = $previous
      if ($code -eq 2) { $status = 'CANNOT RUN'; $note = 'exit 2'; break }
      if ($code -ne 0) { $status = 'FAIL'; $note = "exit $code"; break }
    }
    $watch.Stop()
    $results += [pscustomobject]@{ Name = $name; Status = $status; Seconds = [math]::Round($watch.Elapsed.TotalSeconds, 1); Note = $note }
    if ($status -ne 'PASS' -or $ShowOutput) {
      Write-Host "--- $name ($status) ---"
      $output | ForEach-Object { Write-Host $_ }
    }
  }
}
finally {
  Pop-Location
  try { [Console]::OutputEncoding = $previousEncoding } catch { }
}

Write-Host ''
foreach ($result in $results) {
  $line = '{0,-10} {1,-12} {2,6}s  {3}' -f $result.Status, $result.Name, $result.Seconds, $result.Note
  Write-Host $line.TrimEnd()
}
Write-Host 'Not covered: Unity compilation, EditMode / PlayMode, visual checks.'

if (@($results | Where-Object Status -eq 'FAIL').Count -gt 0) { exit 1 }
if (@($results | Where-Object Status -eq 'CANNOT RUN').Count -gt 0) { exit 2 }
exit 0
