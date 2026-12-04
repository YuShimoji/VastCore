# Shared helpers for the Unity batch entry points (check-compile.ps1, run-tests.ps1).
# Dot-source this file. Kept ASCII-only so Windows PowerShell 5.1 reads it without a BOM.
#
# Exit code convention used by the callers (same as check-textures.ps1):
#   0 = passed, 1 = the check ran and found problems, 2 = the check could not run.

function Get-VastcoreProjectVersion {
  param([Parameter(Mandatory)][string]$ProjectPath)
  $verFile = Join-Path $ProjectPath 'ProjectSettings/ProjectVersion.txt'
  if (-not (Test-Path -LiteralPath $verFile)) { throw "ProjectVersion.txt not found: $verFile" }
  $line = Get-Content -LiteralPath $verFile | Select-Object -First 1
  if ($line -notmatch 'm_EditorVersion:\s*(?<v>\S+)') { throw "Could not parse the Unity version from $verFile" }
  return $Matches['v']
}

# Returns the Unity editor for the project's exact version.
# There is deliberately no "newest installed editor" fallback: opening the project with another
# version upgrades ProjectSettings/, Packages/ and the Library, which is not a check.
function Resolve-VastcoreUnityEditor {
  param([Parameter(Mandatory)][string]$ProjectPath, [string]$Override = '')

  if ($Override) {
    if (Test-Path -LiteralPath $Override) { return $Override }
    throw "-UnityPath does not exist: $Override"
  }
  if ($env:UNITY_PATH) {
    if (Test-Path -LiteralPath $env:UNITY_PATH) { return $env:UNITY_PATH }
    throw "UNITY_PATH does not exist: $env:UNITY_PATH"
  }

  $version = Get-VastcoreProjectVersion -ProjectPath $ProjectPath
  $roots = @()
  if ($env:OS -eq 'Windows_NT') {
    $roots += 'C:\Program Files\Unity\Hub\Editor'
    # Unity Hub keeps a user-chosen install folder here as a JSON string.
    $secondary = Join-Path $env:APPDATA 'UnityHub\secondaryInstallPath.json'
    if (Test-Path -LiteralPath $secondary) {
      try {
        $custom = Get-Content -LiteralPath $secondary -Raw | ConvertFrom-Json
        if ($custom -is [string] -and $custom) { $roots += $custom }
      } catch { }
    }
    $relative = 'Editor\Unity.exe'
  }
  elseif (Test-Path '/Applications/Unity/Hub/Editor') {
    $roots += '/Applications/Unity/Hub/Editor'
    $relative = 'Unity.app/Contents/MacOS/Unity'
  }
  else {
    $roots += (Join-Path $HOME 'Unity/Hub/Editor')
    $relative = 'Editor/Unity'
  }

  $installed = @()
  foreach ($root in $roots) {
    $candidate = Join-Path (Join-Path $root $version) $relative
    if (Test-Path -LiteralPath $candidate) { return $candidate }
    if (Test-Path -LiteralPath $root) {
      $installed += Get-ChildItem -LiteralPath $root -Directory | Select-Object -ExpandProperty Name
    }
  }
  $found = if ($installed) { ($installed | Sort-Object -Unique) -join ', ' } else { 'none' }
  throw "Unity $version is not installed (found: $found). Install it with Unity Hub, or pass -UnityPath / set UNITY_PATH."
}

# Lists what currently holds the project, so a batch run can refuse before Unity fails with
# "another Unity instance is running". Returns an empty array when the project is free.
function Get-VastcoreProjectUse {
  param([Parameter(Mandatory)][string]$ProjectPath)
  $holders = @()

  $lock = Join-Path $ProjectPath 'Temp/UnityLockfile'
  if (Test-Path -LiteralPath $lock) {
    # A leftover lockfile from a crash opens fine; one held by a live Unity does not.
    try {
      $stream = [IO.File]::Open($lock, [IO.FileMode]::Open, [IO.FileAccess]::ReadWrite, [IO.FileShare]::None)
      $stream.Dispose()
    }
    catch [IO.IOException] { $holders += 'Temp/UnityLockfile is held by a running Unity.' }
    catch [UnauthorizedAccessException] { $holders += 'Temp/UnityLockfile cannot be opened (held or protected).' }
  }

  if ($env:OS -eq 'Windows_NT') {
    $target = [IO.Path]::GetFullPath($ProjectPath).TrimEnd('\', '/')
    $processes = @(Get-CimInstance Win32_Process -Filter "Name='Unity.exe'" -ErrorAction SilentlyContinue)
    foreach ($process in $processes) {
      $commandLine = [string]$process.CommandLine
      if ($commandLine -notmatch '(?i)-projectpath\s+(?:"(?<q>[^"]+)"|(?<b>\S+))') { continue }
      $opened = if ($Matches['q']) { $Matches['q'] } else { $Matches['b'] }
      try { $opened = [IO.Path]::GetFullPath($opened).TrimEnd('\', '/') } catch { }
      if ($opened -ieq $target) {
        $kind = if ($commandLine -match '(?i)-batchmode') { 'batch' } else { 'Editor window' }
        $holders += "Unity PID $($process.ProcessId) ($kind) has this project open."
      }
    }
  }
  return , $holders
}

# Opens a file for reading while another process may still hold it for writing.
# Unity's helper processes keep the log open for a moment after Unity itself has exited, and a
# plain read then fails with a sharing violation. Returns $null if it stays unreadable.
function Open-VastcoreSharedRead {
  param([Parameter(Mandatory)][string]$Path)
  $share = [IO.FileShare]::ReadWrite -bor [IO.FileShare]::Delete
  for ($attempt = 0; $attempt -lt 20; $attempt++) {
    try { return New-Object IO.FileStream($Path, [IO.FileMode]::Open, [IO.FileAccess]::Read, $share) }
    catch [IO.IOException] { Start-Sleep -Milliseconds 250 }
  }
  return $null
}

# Reads a Unity log and separates "could not run" causes from compile errors.
function Get-VastcoreUnityLogDiagnosis {
  param([string]$LogPath)
  $diagnosis = [pscustomobject]@{ Blockers = @(); CompileErrors = @() }
  if (-not $LogPath -or -not (Test-Path -LiteralPath $LogPath)) { return $diagnosis }
  $stream = Open-VastcoreSharedRead -Path $LogPath
  if (-not $stream) {
    $diagnosis.Blockers = @("The Unity log could not be read (still held by another process): $LogPath")
    return $diagnosis
  }

  $blockerPatterns = [ordered]@{
    'No valid Unity Editor license found'              = 'No Unity license. Start Unity Hub, sign in, and run again (Unity exits with 198).'
    'another Unity instance is running'                = 'Another Unity instance has this project open. Close it, or check a copy with -ProjectPath.'
    'An error occurred while resolving packages'       = 'Package Manager could not resolve packages, so nothing was compiled. Read the lines above it in the log.'
    'Failed to resolve packages'                       = 'Package Manager could not resolve packages, so nothing was compiled. Read the lines above it in the log.'
  }
  $blockers = New-Object System.Collections.Generic.List[string]
  $errors = New-Object System.Collections.Generic.List[string]
  $reader = New-Object IO.StreamReader($stream)
  try {
    while ($null -ne ($line = $reader.ReadLine())) {
      foreach ($pattern in $blockerPatterns.Keys) {
        if ($line.IndexOf($pattern, [StringComparison]::OrdinalIgnoreCase) -ge 0 -and -not $blockers.Contains($blockerPatterns[$pattern])) {
          $blockers.Add($blockerPatterns[$pattern])
        }
      }
      if ($line -match 'error CS\d+') {
        $text = $line.Trim()
        if (-not $errors.Contains($text)) { $errors.Add($text) }
      }
    }
  }
  finally { $reader.Dispose() }
  $diagnosis.Blockers = $blockers.ToArray()
  $diagnosis.CompileErrors = $errors.ToArray()
  return $diagnosis
}

# Runs Unity in batch mode and returns its exit code. -TimeoutMinutes 0 waits without a limit.
# Only the process started here is stopped on timeout.
function Invoke-VastcoreUnityBatch {
  param(
    [Parameter(Mandatory)][string]$UnityExe,
    [Parameter(Mandatory)][string[]]$Arguments,
    [int]$TimeoutMinutes = 0
  )
  $process = Start-Process -FilePath $UnityExe -ArgumentList $Arguments -PassThru -NoNewWindow
  $null = $process.Handle   # keeps ExitCode readable after the process ends
  if ($TimeoutMinutes -gt 0) {
    if (-not $process.WaitForExit($TimeoutMinutes * 60 * 1000)) {
      try { $process.Kill() } catch { }
      Write-Host "Unity did not finish within $TimeoutMinutes minute(s); stopped PID $($process.Id)."
      return $null
    }
  }
  $process.WaitForExit()
  return $process.ExitCode
}

# Summarises a Unity Test Framework (NUnit 3) results file.
function Get-VastcoreTestSummary {
  param([Parameter(Mandatory)][string]$ResultsPath)
  # XmlDocument.Load honours the file's own encoding; Get-Content in Windows PowerShell 5.1 would
  # read the UTF-8 results as ANSI and garble non-ASCII failure messages.
  $xml = New-Object System.Xml.XmlDocument
  $stream = Open-VastcoreSharedRead -Path (Resolve-Path -LiteralPath $ResultsPath).Path
  if (-not $stream) { throw "The results file could not be read (still held by another process): $ResultsPath" }
  try { $xml.Load($stream) } finally { $stream.Dispose() }
  $run = $xml.'test-run'
  if (-not $run) { throw "Not a test results file (no test-run element): $ResultsPath" }
  $count = { param($name) $value = 0; [void][int]::TryParse([string]$run.GetAttribute($name), [ref]$value); $value }
  $failed = @()
  foreach ($case in $xml.SelectNodes("//test-case[@result='Failed']")) {
    $message = ''
    $node = $case.SelectSingleNode('failure/message')
    if ($node) { $message = (($node.InnerText -split "`r?`n") | Where-Object { $_.Trim() } | Select-Object -First 1) }
    $failed += [pscustomobject]@{ Name = $case.GetAttribute('fullname'); Message = ([string]$message).Trim() }
  }
  return [pscustomobject]@{
    Total        = & $count 'total'
    Passed       = & $count 'passed'
    Failed       = & $count 'failed'
    Inconclusive = & $count 'inconclusive'
    Skipped      = & $count 'skipped'
    FailedCases  = $failed
  }
}
