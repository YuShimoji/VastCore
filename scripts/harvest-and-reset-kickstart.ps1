<#
.SYNOPSIS
  VastCore 開発体制総点検後の一括回収・ゾンビプロセス清掃・再キックスタート準備スクリプト

.DESCRIPTION
  既定は読み取り専用の DryRun です（何も変更・停止・削除しません）。
  稼働中の Claude Code / Codex が停止したことを確認した後、-Apply を付けて実行すると以下を一括で行います:
    1. 6時間以上前の滞留 claude.exe CLI ワーカーおよび VastCore の孤児バッチ Unity.exe を安全停止 (-CleanStaleProcesses、他案件 Editor は非干渉)
    2. ワンオフ試作ファイル群 (AlpineRiverVignette / SeaCliffCove の専用 C#・Shader・FBX) を D:\AI-Runs\VastCore\salvage-20261201\ へ完全退避した上で git rm 隔離 (-QuarantineOneOffs、共有 _CLUSTER_LIGHT_LOOP 修正と保護 dirty は保持)
    3. 都市3パッケージ (UrbanMainStreet / UrbanSuburbanResidential / UrbanIndustrialYard = 計101 FBX) の main 統合確認・未統合時回収 (-HarvestUrbanKits)
    4. ahead=0 かつ dirty=0 (またはパッチ回収指定済み) の旧 worktree を証跡保存の上で整理 (-PruneMergedWorktrees)
    5. Unity CLI (com.unity.pipeline) 疎通とリポジトリ状態検査を実行
#>
[CmdletBinding()]
param(
    [switch]$Apply,
    [switch]$CleanStaleProcesses,
    [switch]$HarvestUrbanKits,
    [switch]$QuarantineOneOffs,
    [switch]$PruneMergedWorktrees,
    [string[]]$HarvestedWorktreePaths = @(),
    [int]$ActiveSessionMinutes = 12,
    [int]$StaleProcessHours = 6
)

$ErrorActionPreference = 'Stop'
$RepoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$SalvageBase = 'D:\AI-Runs\VastCore\salvage-20261201'
$RemovedLogDir = 'D:\AI-Runs\VastCore\removed'
$ModeLabel = if ($Apply) { 'APPLY (本実行)' } else { 'DRY-RUN (プレビューのみ・変更なし)' }

Write-Host "==================================================================" -ForegroundColor Cyan
Write-Host " VastCore Harvest & Reset Kickstart [$ModeLabel]" -ForegroundColor Cyan
Write-Host " RepoRoot: $RepoRoot" -ForegroundColor Cyan
Write-Host "==================================================================" -ForegroundColor Cyan

# ---------------------------------------------------------------------------
# 1. Active Agent Session Check (Claude Code / Codex)
# ---------------------------------------------------------------------------
Write-Host "`n[1/6] 直近 ${ActiveSessionMinutes} 分以内に書き込みがある VastCore セッション確認..." -ForegroundColor Yellow
$cutoffActive = (Get-Date).AddMinutes(-$ActiveSessionMinutes)
$activeLogs = @()

$claudeRoot = Join-Path $env:USERPROFILE '.claude\projects'
if (Test-Path $claudeRoot) {
    $candidates = Get-ChildItem -Path $claudeRoot -Recurse -Filter '*.jsonl' -ErrorAction SilentlyContinue |
        Where-Object { $_.FullName -match 'VastCore|vcv' -and $_.LastWriteTime -gt $cutoffActive }
    foreach ($c in $candidates) {
        $tailLine = [string](Get-Content -LiteralPath $c.FullName -Tail 1 -ErrorAction SilentlyContinue)
        if ($tailLine -notmatch '"type"\s*:\s*"(artifact-autoreact-ledger|file-history-snapshot)"') {
            $activeLogs += $c
        }
    }
}
$codexToday = Join-Path $env:USERPROFILE ('.codex\sessions\' + (Get-Date -Format 'yyyy\\MM\\dd'))
if (Test-Path $codexToday) {
    $activeLogs += Get-ChildItem -Path $codexToday -Filter '*.jsonl' -ErrorAction SilentlyContinue |
        Where-Object { $_.LastWriteTime -gt $cutoffActive }
}

if ($activeLogs.Count -gt 0) {
    foreach ($lg in $activeLogs) {
        Write-Host ("  [ACTIVE] {0} ({1:N1} KB) - {2}" -f $lg.LastWriteTime.ToString('HH:mm:ss'), ($lg.Length / 1KB), $lg.FullName) -ForegroundColor Magenta
    }
    if ($Apply) {
        throw "直近 ${ActiveSessionMinutes} 分以内に稼働中のエージェントログが $($activeLogs.Count) 件あります。停止後に再実行してください。"
    }
}
else {
    Write-Host "  稼働中の VastCore セッション書き込みは検出されませんでした。" -ForegroundColor Green
}

# ---------------------------------------------------------------------------
# 2. Stale / Orphan Process Audit & Cleanup (VastCore-safe)
# ---------------------------------------------------------------------------
Write-Host "`n[2/6] 滞留プロセス監査 (${StaleProcessHours} 時間以上経過の claude CLI / VastCore 孤児バッチ Unity)..." -ForegroundColor Yellow
$staleCutoff = (Get-Date).AddHours(-$StaleProcessHours)

$allProcs = Get-CimInstance Win32_Process | Where-Object { $_.Name -match '^(claude|Unity)(\.exe)?$' }
$staleClaude = @()
$staleUnity = @()
$skippedOtherUnity = @()

foreach ($p in $allProcs) {
    $cmd = [string]$p.CommandLine
    $created = $p.CreationDate
    if ($p.Name -match '^claude' -and $cmd -match 'claude-code' -and $created -lt $staleCutoff) {
        $staleClaude += $p
    }
    elseif ($p.Name -cmatch '^Unity(\.exe)?$' -and $cmd -notmatch 'UnityHub.*unity\.exe"\s+serve' -and $created -lt $staleCutoff) {
        if ($cmd -match '(?i)(VastCore|\\vcv)' -and $cmd -match '(?i)(-batchmode|-executeMethod|-adb2)') {
            $staleUnity += $p
        }
        else {
            $skippedOtherUnity += $p
        }
    }
}

Write-Host ("  滞留 claude-code CLI ワーカー     : {0} 件 (基準: {1} 以前起動)" -f $staleClaude.Count, $staleCutoff.ToString('MM/dd HH:mm'))
Write-Host ("  VastCore 孤児バッチ Unity.exe     : {0} 件" -f $staleUnity.Count)
foreach ($u in $staleUnity) {
    $shortCmd = ([string]$u.CommandLine)
    if ($shortCmd.Length -gt 130) { $shortCmd = $shortCmd.Substring(0, 130) + '...' }
    Write-Host ("    [TARGET] PID {0,6} ({1}) {2}" -f $u.ProcessId, $u.CreationDate.ToString('MM/dd HH:mm'), $shortCmd)
}
Write-Host ("  非干渉の他案件/GUI Unity.exe      : {0} 件 (保護・停止対象外)" -f $skippedOtherUnity.Count)

if ($Apply -and $CleanStaleProcesses) {
    $stoppedClaude = 0
    foreach ($p in $staleClaude) {
        try {
            Stop-Process -Id $p.ProcessId -Force -ErrorAction Stop
            $stoppedClaude++
        }
        catch {
            Write-Host ("  [SKIP] claude PID {0}: {1}" -f $p.ProcessId, $_.Exception.Message) -ForegroundColor DarkYellow
        }
    }
    Write-Host ("  [STOPPED] 滞留 claude-code CLI ワーカー {0} 件を停止しました。" -f $stoppedClaude) -ForegroundColor Green

    foreach ($p in $staleUnity) {
        try {
            Stop-Process -Id $p.ProcessId -Force -ErrorAction Stop
            Write-Host ("  [STOPPED] VastCore orphan Unity PID {0} ({1})" -f $p.ProcessId, $p.Name) -ForegroundColor Green
        }
        catch {
            Write-Host ("  [SKIP] Unity PID {0}: {1}" -f $p.ProcessId, $_.Exception.Message) -ForegroundColor DarkYellow
        }
    }

    Start-Sleep -Seconds 1
    $mainLock = Join-Path $RepoRoot 'Temp\UnityLockfile'
    if (Test-Path -LiteralPath $mainLock) {
        $liveMainUnity = Get-CimInstance Win32_Process | Where-Object {
            $_.Name -cmatch '^Unity(\.exe)?$' -and ([string]$_.CommandLine) -match [regex]::Escape($RepoRoot)
        }
        if (@($liveMainUnity).Count -eq 0) {
            Remove-Item -LiteralPath $mainLock -Force -ErrorAction SilentlyContinue
            Write-Host "  [UNLOCKED] 孤児ロック Temp\UnityLockfile を解放しました。" -ForegroundColor Green
        }
    }
}

# ---------------------------------------------------------------------------
# 3. Salvage & Quarantine One-Off Trial Code/Assets (Tracked + Untracked)
# ---------------------------------------------------------------------------
Write-Host "`n[3/6] ワンオフ試作ファイル棚卸し＆サルベージ..." -ForegroundColor Yellow
$oneOffCandidates = @(
    'Assets/Art/EnvironmentPackages/AlpineRiverVignette',
    'Assets/Art/EnvironmentPackages/AlpineRiverVignette.meta',
    'Assets/Scripts/RegionMap/View/RegionAlpineRiverVignette.cs',
    'Assets/Scripts/RegionMap/View/RegionAlpineRiverVignette.cs.meta',
    'Assets/Scripts/RegionMap/View/RegionAlpineRiverVignette.Detail.cs',
    'Assets/Scripts/RegionMap/View/RegionAlpineRiverVignette.Detail.cs.meta',
    'Assets/Scripts/RegionMap/Editor/RegionAlpineRiverVignetteReview.cs',
    'Assets/Scripts/RegionMap/Editor/RegionAlpineRiverVignetteReview.cs.meta',
    'scripts/blender/prepare_alpine_river.py',
    'Assets/Resources/RegionMap3D/SeaCliffCove.prefab',
    'Assets/Resources/RegionMap3D/SeaCliffCove.prefab.meta',
    'Assets/Resources/RegionMap3D/SeaCove',
    'Assets/Resources/RegionMap3D/SeaCove.meta',
    'Assets/Resources/RegionMap3D/RegionCoveGround.shader',
    'Assets/Resources/RegionMap3D/RegionCoveGround.shader.meta',
    'Assets/Resources/RegionMap3D/RegionCoveWater.shader',
    'Assets/Resources/RegionMap3D/RegionCoveWater.shader.meta',
    'Assets/Scripts/RegionMap/View/RegionSeaCove.cs',
    'Assets/Scripts/RegionMap/View/RegionSeaCove.cs.meta',
    'Assets/Scripts/RegionMap/View/RegionSeaCoveVisit.cs',
    'Assets/Scripts/RegionMap/View/RegionSeaCoveVisit.cs.meta',
    'Assets/Scripts/RegionMap/Editor/RegionSeaCoveReview.cs',
    'Assets/Scripts/RegionMap/Editor/RegionSeaCoveReview.cs.meta',
    'scripts/blender/build_sea_cove_rocks.py'
)

$existingOneOffs = @()
foreach ($rel in $oneOffCandidates) {
    $full = Join-Path $RepoRoot ($rel -replace '/', '\')
    if (Test-Path -LiteralPath $full) {
        $existingOneOffs += $rel
    }
}

Write-Host ("  隔離対象のワンオフ試作パス数: {0} 件" -f $existingOneOffs.Count)
foreach ($o in $existingOneOffs) { Write-Host "    - $o" }

$cc0SourceDir = 'D:\AI-Runs\VastCore\environment-packages\AlpineRiver\vignette\source-assets'
if (Test-Path $cc0SourceDir) {
    $cc0Items = @(Get-ChildItem -Path $cc0SourceDir -Force)
    Write-Host ("  保全済み CC0 原素材 (D:\AI-Runs 側で再利用可能): {0} 件 ({1})" -f $cc0Items.Count, (($cc0Items | Select-Object -ExpandProperty Name) -join ', '))
}

if ($Apply -and $QuarantineOneOffs -and $existingOneOffs.Count -gt 0) {
    $stamp = Get-Date -Format 'yyyyMMdd-HHmmss'
    $snapDir = Join-Path $SalvageBase $stamp
    New-Item -ItemType Directory -Path $snapDir -Force | Out-Null

    $headSha = (git -C $RepoRoot rev-parse HEAD).Trim()
    $manifest = [ordered]@{
        salvagedAt = (Get-Date -Format 'o')
        baseCommit = $headSha
        reason = 'Retire one-off C# mesh builders (AlpineRiverVignette, SeaCliffCove) in favor of 3-Track layout.json + shared rig pipeline'
        paths = $existingOneOffs
    }
    ($manifest | ConvertTo-Json -Depth 4) | Set-Content -Path (Join-Path $snapDir 'salvage-manifest.json') -Encoding UTF8

    foreach ($o in $existingOneOffs) {
        $src = Join-Path $RepoRoot ($o -replace '/', '\')
        if (Test-Path -LiteralPath $src) {
            $dst = Join-Path $snapDir ($o -replace '/', '\')
            $dstParent = Split-Path -Parent $dst
            New-Item -ItemType Directory -Path $dstParent -Force | Out-Null
            Copy-Item -LiteralPath $src -Destination $dst -Recurse -Force
        }
    }
    Write-Host "  [BACKUP] ワンオフ試作一式を $snapDir へ完全保存しました (base=$headSha)。" -ForegroundColor Green

    foreach ($o in $existingOneOffs) {
        $tracked = @(git -C $RepoRoot ls-files -- $o)
        if ($tracked.Count -gt 0) {
            git -C $RepoRoot rm -rf --quiet -- $o
        }
        else {
            $src = Join-Path $RepoRoot ($o -replace '/', '\')
            if (Test-Path -LiteralPath $src) {
                Remove-Item -LiteralPath $src -Recurse -Force
            }
        }
    }
    Write-Host "  [QUARANTINED] ワンオフ試作ファイルをアクティブ構成から隔離しました（共有シェーダー・保護dirtyは保持）。" -ForegroundColor Green
}

# ---------------------------------------------------------------------------
# 4. Verify / Harvest 101 FBX Urban Kits
# ---------------------------------------------------------------------------
Write-Host "`n[4/6] 都市3パッケージ (計101 FBX) の統合確認..." -ForegroundColor Yellow
$urbanSources = @(
    @{ Branch = 'env/urban-main-street';          PkgDir = 'Assets/Art/EnvironmentPackages/UrbanMainStreet';          Script = 'scripts/build-urban-main-street.py' },
    @{ Branch = 'env/urban-suburban-residential'; PkgDir = 'Assets/Art/EnvironmentPackages/UrbanSuburbanResidential'; Script = 'scripts/build-urban-suburban-residential.py' },
    @{ Branch = 'env/urban-industrial-yard';      PkgDir = 'Assets/Art/EnvironmentPackages/UrbanIndustrialYard';      Script = 'scripts/build-urban-industrial-yard.py' }
)

foreach ($u in $urbanSources) {
    $existsInMain = Test-Path (Join-Path $RepoRoot $u.PkgDir)
    $commitSha = (git -C $RepoRoot rev-parse --short $u.Branch 2>$null)
    Write-Host ("  Branch {0,-32} ({1}) -> {2} [main導入済={3}]" -f $u.Branch, $commitSha, $u.PkgDir, $existsInMain)
    if ($Apply -and $HarvestUrbanKits -and -not $existsInMain) {
        git -C $RepoRoot checkout $u.Branch -- $u.PkgDir "$($u.PkgDir).meta" $u.Script
        Write-Host ("    [HARVESTED] {0} + {1}" -f $u.PkgDir, $u.Script) -ForegroundColor Green
    }
}

# ---------------------------------------------------------------------------
# 5. Worktree Hygiene (Merged & Clean Old Worktrees)
# ---------------------------------------------------------------------------
Write-Host "`n[5/6] Worktree 整理対象判定..." -ForegroundColor Yellow
$wtRaw = git -C $RepoRoot worktree list --porcelain
$wtPaths = @($wtRaw | Where-Object { $_ -like 'worktree *' } | ForEach-Object { $_.Substring(9).Trim() })
$baseRef = (git -C $RepoRoot rev-parse HEAD).Trim()
$normalizedHarvested = @($HarvestedWorktreePaths | ForEach-Object { ($_ -replace '\\', '/').TrimEnd('/').ToLowerInvariant() })
$removedRecords = @()

foreach ($wp in $wtPaths) {
    $resolvedWp = Resolve-Path $wp -ErrorAction SilentlyContinue
    if ($resolvedWp -and $resolvedWp.Path -eq $RepoRoot) { continue }
    if (-not (Test-Path $wp) -or -not (Test-Path (Join-Path $wp '.git'))) {
        Write-Host "  [STALE-WT  ] $wp (git worktree prune 対象)" -ForegroundColor DarkYellow
        if ($Apply -and $PruneMergedWorktrees) {
            git -C $RepoRoot worktree prune
        }
        continue
    }
    $normWp = ($wp -replace '\\', '/').TrimEnd('/').ToLowerInvariant()
    $dirtyCnt = @(git -C $wp status --porcelain).Count
    $aheadCnt = [int](git -C $wp rev-list --count "$baseRef..HEAD")
    $tipSha = (git -C $wp rev-parse HEAD).Trim()
    $branchName = (git -C $wp rev-parse --abbrev-ref HEAD).Trim()
    $lockExists = Test-Path (Join-Path $wp 'Temp\UnityLockfile')
    $explicitlyHarvested = $normalizedHarvested -contains $normWp
    $canPrune = ($dirtyCnt -eq 0) -and (-not $lockExists) -and (($aheadCnt -eq 0) -or $explicitlyHarvested)
    $tag = if ($canPrune) { 'PRUNE-SAFE' } else { 'KEEP      ' }
    $color = if ($canPrune) { 'Green' } else { 'Gray' }
    Write-Host ("  [{0}] ahead={1,-2} dirty={2,-3} lock={3,-5} | {4} ({5} @ {6})" -f $tag, $aheadCnt, $dirtyCnt, $lockExists, $wp, $branchName, $tipSha.Substring(0, 7)) -ForegroundColor $color

    if ($Apply -and $PruneMergedWorktrees -and $canPrune) {
        git -C $RepoRoot worktree remove $wp
        $removedRecords += [ordered]@{
            path = $wp
            branch = $branchName
            tipCommit = $tipSha
            aheadBeforeRemove = $aheadCnt
            explicitlyHarvested = $explicitlyHarvested
            removedAt = (Get-Date -Format 'o')
        }
        Write-Host "    [REMOVED WORKTREE] $wp" -ForegroundColor Green
    }
}

if ($Apply -and $removedRecords.Count -gt 0) {
    New-Item -ItemType Directory -Path $RemovedLogDir -Force | Out-Null
    $logPath = Join-Path $RemovedLogDir ('worktrees-pruned-' + (Get-Date -Format 'yyyyMMdd-HHmmss') + '.json')
    ($removedRecords | ConvertTo-Json -Depth 4) | Set-Content -Path $logPath -Encoding UTF8
    Write-Host "  [LOGGED] 削除済み worktree 証跡を $logPath に記録しました。" -ForegroundColor Green
}

# ---------------------------------------------------------------------------
# 6. Hot-Reload Unity CLI & Repo Readiness Check
# ---------------------------------------------------------------------------
Write-Host "`n[6/6] Unity CLI (com.unity.pipeline) ＆ 正本検査..." -ForegroundColor Yellow
$unityCli = Get-Command unity -ErrorAction SilentlyContinue
if ($unityCli) {
    Write-Host "  Unity CLI 検出: $($unityCli.Source)" -ForegroundColor Green
}
else {
    Write-Host "  Unity CLI: PATH 上に未検出" -ForegroundColor DarkYellow
}

$env:PYTHONUTF8 = '1'
python (Join-Path $RepoRoot 'scripts\build-work-hub.py') --check
Write-Host "`n完了: [$ModeLabel] 処理が正常終了しました。" -ForegroundColor Cyan
