[CmdletBinding()]
param(
  # status | acquire | extend | release
  [Parameter(Position = 0)]
  [ValidateSet('status', 'acquire', 'extend', 'release')]
  [string]$Action = 'status',
  # visual: look, placement, walking, screenshots in the copy D:/vcv/VastCore (may run beside other projects' Unity).
  # strict: GPU / frame / landing timing. Exclusive: no other lease, no Unity Editor of any project, other GPU load at most -GpuMaxPercent.
  [ValidateSet('visual', 'strict')]
  [string]$Kind = 'visual',
  # Borrower name, e.g. 'VastCore 地表 第1段'. Required for acquire, extend, release.
  [string]$Holder = '',
  [string]$Purpose = '',
  # Minutes from now until closeBy (acquire, extend). Default 40 for visual, 30 for strict.
  [int]$Minutes = 0,
  # Command that puts the copy back (shown to whoever finds the lease expired).
  [string]$Restore = '',
  # How to wake this borrower when the slot frees (session link, thread, README). Given on a refused acquire, it joins the queue.
  [string]$Resume = '',
  # Take over an expired lease after its restore was run and checked.
  [switch]$TakeOverExpired,
  # release: release a lease held by someone else (expired or abandoned).
  [switch]$Force,
  [string]$Note = '',
  [double]$GpuMaxPercent = 1.0,
  # acquire: keep checking for up to this many minutes until the slot can be taken (run it in the background).
  # For the strict slot this is how a measurement starts once the user has closed remote desktop, browsers and other Editors.
  [int]$WaitMinutes = 0,
  [int]$PollSeconds = 30,
  [switch]$Json
)

# Self-service ledger for the shared Unity / GPU slots (docs/OPERATOR_WORKFLOW.md, 共有Unity・GPU枠).
# Any borrower (Codex or Claude) takes and returns a slot here; the traffic-control chat is not needed for the normal path.
#
#   pwsh scripts/unity-slot.ps1 status
#   pwsh scripts/unity-slot.ps1 acquire -Kind visual -Holder 'VastCore 崖' -Purpose 'seed 8/9 撮影' -Minutes 40 -Restore 'python D:/AI-Runs/.../slot.py restore' -Resume '<session link>'
#   pwsh scripts/unity-slot.ps1 acquire -Kind strict -Holder 'VastCore 段9-3' -Purpose '着地計測' -WaitMinutes 720   # background; exits 0 once taken
#   pwsh scripts/unity-slot.ps1 extend  -Kind visual -Holder 'VastCore 崖' -Minutes 20
#   pwsh scripts/unity-slot.ps1 release -Kind visual -Holder 'VastCore 崖' -Note 'restore 照合済み'
#
# Exit code: 0 = done (or status shown), 2 = another lease holds the slot, 3 = a condition is not met (reason printed), 1 = error.
# Ledger: $env:VASTCORE_SLOT_DIR or D:/AI-Runs/VastCore/slots (visual.lease.json, strict.lease.json, queue.json, events.jsonl).

$ErrorActionPreference = 'Stop'
$LedgerDir = if ($env:VASTCORE_SLOT_DIR) { $env:VASTCORE_SLOT_DIR } else { 'D:\AI-Runs\VastCore\slots' }
$CopyPath = if ($env:VASTCORE_SLOT_COPY) { $env:VASTCORE_SLOT_COPY } else { 'D:\vcv\VastCore' }
$RepoPath = Split-Path -Parent $PSScriptRoot
New-Item -ItemType Directory -Force -Path $LedgerDir | Out-Null

function Now { [DateTimeOffset]::Now }
function Stamp([DateTimeOffset]$t) { $t.ToString('yyyy-MM-ddTHH:mm:sszzz') }
function NormPath([string]$p) { ($p -replace '\\', '/').TrimEnd('/').ToLowerInvariant() }
function LeaseFile([string]$k) { Join-Path $LedgerDir "$k.lease.json" }

function Read-JsonFile([string]$path) {
  if (-not (Test-Path $path)) { return $null }
  # Keep ISO stamps as text (no locale-formatted DateTime).
  Get-Content -Raw -Encoding utf8 $path | ConvertFrom-Json -DateKind String
}
function Write-JsonFile([string]$path, $obj) {
  $tmp = "$path.tmp"
  ConvertTo-Json -InputObject $obj -Depth 6 | Set-Content -Encoding utf8 -Path $tmp
  Move-Item -Force $tmp $path
}
function Add-Event([string]$event, [hashtable]$data) {
  $data['event'] = $event
  $data['at'] = Stamp (Now)
  $line = ($data | ConvertTo-Json -Compress -Depth 6)
  Add-Content -Encoding utf8 -Path (Join-Path $LedgerDir 'events.jsonl') -Value $line
}

function Get-LockState([string]$project) {
  $p = Join-Path $project 'Temp\UnityLockfile'
  if (-not (Test-Path $p)) { return 'none' }
  try { $f = [IO.File]::Open($p, 'Open', 'ReadWrite', 'None'); $f.Close(); return 'stale' } catch { return 'held' }
}

function Get-UnityEditors {
  $copy = NormPath $CopyPath; $repo = NormPath $RepoPath
  try { $found = @(Get-CimInstance Win32_Process -Filter "Name='Unity.exe'") }
  catch {
    # WMI can fail for hours (2026-12-13). The project is then unknown: strict still refuses any Editor, and the
    # copy stays guarded by its UnityLockfile.
    return Get-Process -Name Unity -ErrorAction SilentlyContinue |
      ForEach-Object { [pscustomobject]@{ pid = $_.Id; project = '(WMI 不調でプロジェクト不明)'; where = 'unknown'; batch = $false } }
  }
  $found | Where-Object { $_.CommandLine -notmatch 'AssetImportWorker' } | ForEach-Object {
    $proj = ''
    if ($_.CommandLine -match '(?i)-projectpath\s+"([^"]+)"') { $proj = $Matches[1] }
    elseif ($_.CommandLine -match '(?i)-projectpath\s+(\S+)') { $proj = $Matches[1] }
    $n = NormPath $proj
    $where = if ($n -eq $copy) { 'copy' } elseif ($n -eq $repo) { 'repo' } else { 'other' }
    [pscustomobject]@{ pid = $_.ProcessId; project = $proj; where = $where; batch = [bool]($_.CommandLine -match '(?i)-batchmode') }
  }
}

function Get-VramFree {
  try {
    $line = (& nvidia-smi --query-gpu=memory.used,memory.total --format=csv,noheader,nounits 2>$null | Select-Object -First 1)
    $used, $total = $line -split ',' | ForEach-Object { [int]$_.Trim() }
    return [pscustomobject]@{ freeMiB = $total - $used; totalMiB = $total }
  } catch { return $null }
}

# Other processes' GPU 3D / Compute utilisation, averaged over 3 one-second samples (Windows GPU Engine counters).
# $null = counters unreadable; an empty array = measured, nobody is using the GPU (the leading comma keeps it an array).
# A process that ends during a sample makes that instance invalid and Get-Counter reports a non-terminating error
# (2026-12-14 01:57 it stopped a measurement); valid sets are still returned, so drop the invalid instances and go on.
function Get-GpuLoad {
  try {
    $samples = @(Get-Counter '\GPU Engine(*)\Utilization Percentage' -SampleInterval 1 -MaxSamples 3 -ErrorAction SilentlyContinue -ErrorVariable counterErrors)
  } catch { return $null }
  if (-not $samples.Count) { return $null }
  $acc = @{}
  foreach ($s in $samples) {
    foreach ($c in $s.CounterSamples) {
      if ($c.Status -ne 0 -or $c.InstanceName -notmatch 'pid_(\d+)_.*engtype_(3d|compute)') { continue }
      $key = $Matches[1]
      $acc[$key] = ($acc[$key] ?? 0) + $c.CookedValue
    }
  }
  $n = [Math]::Max(1, @($samples).Count)
  $load = $acc.GetEnumerator() | ForEach-Object {
    $procId = [int]$_.Key
    $name = (Get-Process -Id $procId -ErrorAction SilentlyContinue).ProcessName
    [pscustomobject]@{ pid = $procId; name = $name; percent = [Math]::Round($_.Value / $n, 1) }
  } | Where-Object { $_.percent -gt 0 } | Sort-Object percent -Descending
  return , @($load)
}

function Get-Lease([string]$k) {
  $l = Read-JsonFile (LeaseFile $k)
  if ($null -eq $l) { return $null }
  $l | Add-Member -NotePropertyName expired -NotePropertyValue ([DateTimeOffset]::Parse($l.closeBy) -lt (Now)) -Force
  return $l
}

function Get-Queue { $q = Read-JsonFile (Join-Path $LedgerDir 'queue.json'); if ($null -eq $q) { @() } else { @($q) } }
function Set-Queue($q) { Write-JsonFile (Join-Path $LedgerDir 'queue.json') @($q) }

# Why $k cannot be taken now. Returns @{ code = 0|2|3; reasons = [...] }.
function Test-Slot([string]$k, $state, [bool]$takeOver) {
  $reasons = @(); $code = 0
  $own = $state.leases[$k]
  $otherKind = if ($k -eq 'visual') { 'strict' } else { 'visual' }
  $other = $state.leases[$otherKind]
  if ($own -and -not $own.expired) { $code = 2; $reasons += "貸出中: $($own.holder)（$($own.purpose)）closeBy $($own.closeBy)" }
  if ($own -and $own.expired -and -not $takeOver) {
    $code = [Math]::Max($code, 3)
    $reasons += "期限切れの貸出: $($own.holder) closeBy $($own.closeBy)。復元命令「$($own.restore)」で写しを戻して照合し、-TakeOverExpired で引き継ぐ"
  }
  if ($other -and -not $other.expired) { $code = 2; $reasons += "$otherKind 枠が貸出中: $($other.holder) closeBy $($other.closeBy)" }
  $copyEditors = @($state.editors | Where-Object where -eq 'copy')
  if ($copyEditors) { $code = [Math]::Max($code, 3); $reasons += "写しで Unity が起動中（PID $($copyEditors.pid -join ', ')）。台帳外の起動なら起動した担当が終えて戻す" }
  if ($state.copyLock -eq 'held') { $code = [Math]::Max($code, 3); $reasons += "写しの UnityLockfile が使用中" }
  if ($k -eq 'strict') {
    $any = @($state.editors)
    if ($any) { $code = [Math]::Max($code, 3); $reasons += "厳密計測は専有: Unity Editor が起動中（" + (($any | ForEach-Object { "PID $($_.pid) $($_.project)" }) -join '; ') + "）" }
    if ($null -eq $state.gpu) { $code = [Math]::Max($code, 3); $reasons += 'GPU 負荷を測れない（GPU Engine カウンタ）' }
    else {
      $over = @($state.gpu | Where-Object percent -gt $GpuMaxPercent)
      if ($over) { $code = [Math]::Max($code, 3); $reasons += "他プロセスの GPU 3D/Compute が $GpuMaxPercent% 超: " + (($over | ForEach-Object { "$($_.name)($($_.pid)) $($_.percent)%" }) -join ', ') }
    }
  }
  @{ code = $code; reasons = $reasons }
}

function Get-State([bool]$withGpu) {
  # Assigned directly: an if-expression would turn an empty array (idle GPU) into $null, read as "cannot measure".
  $gpu = $null
  if ($withGpu) { $gpu = Get-GpuLoad }
  @{
    leases   = @{ visual = (Get-Lease 'visual'); strict = (Get-Lease 'strict') }
    editors  = @(Get-UnityEditors)
    copyLock = Get-LockState $CopyPath
    repoLock = Get-LockState $RepoPath
    vram     = Get-VramFree
    gpu      = $gpu
    queue    = @(Get-Queue)
  }
}

function Show-State($state) {
  foreach ($k in 'visual', 'strict') {
    $l = $state.leases[$k]
    if ($l) {
      $tag = if ($l.expired) { '期限切れ' } else { '貸出中' }
      Write-Output ("[{0}] {1}: {2}（{3}）{4} 〜 {5}" -f $k, $tag, $l.holder, $l.purpose, $l.start, $l.closeBy)
    } else { Write-Output "[$k] 空き" }
    $t = Test-Slot $k $state $false
    if ($t.code -eq 0) { Write-Output "  今取れる" } else { $t.reasons | ForEach-Object { Write-Output "  取れない: $_" } }
  }
  Write-Output ("Unity Editor: " + $(if ($state.editors) { ($state.editors | ForEach-Object { "PID $($_.pid) [$($_.where)] $($_.project)" }) -join '; ' } else { 'なし' }))
  Write-Output "UnityLockfile: 写し=$($state.copyLock) 正本=$($state.repoLock)（stale は開ける残骸で、起動中の印ではない）"
  if ($state.vram) { Write-Output "VRAM 空き: $($state.vram.freeMiB) / $($state.vram.totalMiB) MiB" }
  $q = @($state.queue)
  if ($q) {
    Write-Output "待ち列（準備の整った順に取る。先頭が準備待ちなら次が取ってよい）:"
    $i = 0; foreach ($e in $q) { $i++; Write-Output ("  {0}. [{1}] {2}（{3}）再開: {4}" -f $i, $e.kind, $e.holder, $e.purpose, $e.resume) }
  }
}

function Require([string]$name, [string]$value) { if (-not $value) { throw "$name を指定してください" } }

$waiting = $Action -eq 'acquire' -and $WaitMinutes -gt 0
if ($waiting) {
  Require '-Holder' $Holder; Require '-Purpose' $Purpose
  $deadline = (Now).AddMinutes($WaitMinutes)
  Add-Event 'waiting' @{ kind = $Kind; holder = $Holder; purpose = $Purpose; until = (Stamp $deadline) }
  $first = $true
}

# One pass, except while waiting: the locked acquire can lose what the probe saw, and then the wait goes on.
while ($true) {
  while ($waiting) {
    # Read-only probe without the ledger lock; the locked acquire below checks again.
    $t = Test-Slot $Kind (Get-State ($Kind -eq 'strict')) $TakeOverExpired.IsPresent
    if ($t.code -eq 0 -or (Now) -ge $deadline) { break }
    if ($first) { $t.reasons | ForEach-Object { Write-Output "待つ: $_" }; Write-Output "条件がそろうまで $PollSeconds 秒ごとに確かめる（$(Stamp $deadline) まで）"; $first = $false }
    Start-Sleep -Seconds $PollSeconds
  }

$mutex = [Threading.Mutex]::new($false, 'Global\VastCoreUnitySlot')
if (-not $mutex.WaitOne(15000)) { throw '台帳のロックを15秒以内に取れない' }
try {
  switch ($Action) {
    'status' {
      $state = Get-State $true
      if ($Json) { $state | ConvertTo-Json -Depth 6; exit 0 }
      Show-State $state
      if ($state.gpu) { Write-Output ("GPU 3D/Compute（他プロセス、3秒平均）: " + (($state.gpu | Select-Object -First 5 | ForEach-Object { "$($_.name)($($_.pid)) $($_.percent)%" }) -join ', ')) }
      exit 0
    }
    'acquire' {
      Require '-Holder' $Holder; Require '-Purpose' $Purpose
      $state = Get-State ($Kind -eq 'strict')
      $t = Test-Slot $Kind $state $TakeOverExpired.IsPresent
      if ($t.code -ne 0 -and $waiting -and (Now) -lt $deadline) { break }
      if ($t.code -ne 0) {
        $t.reasons | ForEach-Object { Write-Output "取れない: $_" }
        if ($Resume) {
          $q = @(Get-Queue)
          if (-not ($q | Where-Object { $_.holder -eq $Holder -and $_.kind -eq $Kind })) {
            $q += [pscustomobject]@{ kind = $Kind; holder = $Holder; purpose = $Purpose; resume = $Resume; since = (Stamp (Now)) }
            Set-Queue $q; Add-Event 'queued' @{ kind = $Kind; holder = $Holder; purpose = $Purpose; resume = $Resume }
            Write-Output "待ち列へ追加（$($q.Count) 件目）。空いたら返した担当が再開先へ知らせる"
          }
        }
        Add-Event 'refused' @{ kind = $Kind; holder = $Holder; code = $t.code; reasons = $t.reasons }
        exit $t.code
      }
      $prev = $state.leases[$Kind]
      if ($prev) { Add-Event 'taken-over' @{ kind = $Kind; holder = $Holder; previous = $prev.holder; previousCloseBy = $prev.closeBy } }
      $mins = if ($Minutes -gt 0) { $Minutes } elseif ($Kind -eq 'strict') { 30 } else { 40 }
      $start = Now
      $lease = [ordered]@{
        kind = $Kind; holder = $Holder; purpose = $Purpose; restore = $Restore; resume = $Resume
        start = (Stamp $start); closeBy = (Stamp $start.AddMinutes($mins)); host = $env:COMPUTERNAME
        vramFreeMiB = $state.vram.freeMiB; gpu = $state.gpu
      }
      Write-JsonFile (LeaseFile $Kind) $lease
      Set-Queue @(Get-Queue | Where-Object { -not ($_.holder -eq $Holder -and $_.kind -eq $Kind) })
      Add-Event 'acquired' @{ kind = $Kind; holder = $Holder; purpose = $Purpose; closeBy = $lease.closeBy; vramFreeMiB = $lease.vramFreeMiB }
      Write-Output "貸出: [$Kind] $Holder $($lease.start) 〜 $($lease.closeBy)（VRAM 空き $($lease.vramFreeMiB) MiB）"
      exit 0
    }
    'extend' {
      Require '-Holder' $Holder
      $l = Read-JsonFile (LeaseFile $Kind)
      if (-not $l -or $l.holder -ne $Holder) { Write-Output "[$Kind] は $Holder の貸出ではない"; exit 3 }
      $mins = if ($Minutes -gt 0) { $Minutes } else { 20 }
      $l.closeBy = Stamp ((Now).AddMinutes($mins))
      Write-JsonFile (LeaseFile $Kind) $l
      Add-Event 'extended' @{ kind = $Kind; holder = $Holder; closeBy = $l.closeBy }
      Write-Output "延長: [$Kind] $Holder closeBy $($l.closeBy)"
      exit 0
    }
    'release' {
      $l = Read-JsonFile (LeaseFile $Kind)
      if (-not $l) { Write-Output "[$Kind] は貸出なし"; exit 0 }
      if (-not $Force) { Require '-Holder' $Holder; if ($l.holder -ne $Holder) { Write-Output "[$Kind] の借り手は $($l.holder)。他人の貸出は -Force で返す"; exit 3 } }
      $state = Get-State $false
      $copyEditors = @($state.editors | Where-Object where -eq 'copy')
      if ($copyEditors -or $state.copyLock -eq 'held') { Write-Output "写しの Unity が終わっていない（PID $($copyEditors.pid -join ', ') / lock $($state.copyLock)）。終えてから返す"; exit 3 }
      Remove-Item (LeaseFile $Kind)
      Add-Event 'released' @{ kind = $Kind; holder = $l.holder; by = $(if ($Holder) { $Holder } else { 'force' }); note = $Note }
      Write-Output "返却: [$Kind] $($l.holder)"
      $next = @(Get-Queue) | Where-Object { $_.kind -eq $Kind -or $Kind -eq 'strict' } | Select-Object -First 3
      if ($next) {
        Write-Output "待ち列の先頭へ再開を知らせる（準備が整っていなければ次へ）:"
        $next | ForEach-Object { Write-Output "  [$($_.kind)] $($_.holder)（$($_.purpose)）再開: $($_.resume)" }
      }
      exit 0
    }
  }
} finally { $mutex.ReleaseMutex(); $mutex.Dispose() }
Start-Sleep -Seconds $PollSeconds
}
