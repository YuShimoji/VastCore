param(
  # play  : 探索版の設定で Windows Player を開く（人が一巡する用。終了は待たない）
  # smoke : 探索版の設定で Player を開き、地図→サーチ→降下→徒歩・バギー・ドローン→チャンク越え→帰還を
  #         地点を替えて自動で回し、水の下の地点と散らした地点にも降りて、完了条件 K1〜K8 の合否を出す
  #         （RegionExplorationSmoke）。結果は <Out>/results.md・results.json と着地ごとの画像
  # build : 探索版の Player を組む（scripts/region-map.ps1 -Mode build-windows と同じ。Unity のバッチ）
  [ValidateSet('play', 'smoke', 'build')] [string]$Mode = 'play',
  [string]$Exe = '',
  [int]$Seed = 9,
  [int]$Rounds = 3,
  # 一巡のあとに、生物群を替えて散らした地点へ降りて数えるだけの着地の数（完了条件 K1〜K5 の材料）
  [int]$Survey = 6,
  [string]$Out = '',
  # 探索版で入れる計測待ちの機能（既定値は変えず、この起動でだけ入れる。docs/haiku/EXPLORATION_PLAN.md の仮決め）
  [switch]$NoWater,
  [switch]$NoStreets,
  # 山肌の起伏を強める試し（-terrainRelief 1）。山で歩けなくなる（コラの塔で12秒12 m）ので既定では入れない。
  # 強さと採否は本人が決める（2026-12-20）
  [switch]$Relief,
  [int]$TimeoutMinutes = 20
)

$ErrorActionPreference = 'Stop'
$ProjectPath = (Resolve-Path "$PSScriptRoot/..").Path
if (-not $Exe) { $Exe = Join-Path $ProjectPath 'artifacts/region-map/windows/VastCoreRegionExplorer.exe' }

if ($Mode -eq 'build') {
  $outDir = Split-Path -Parent $Exe
  & (Join-Path $PSScriptRoot 'region-map.ps1') -Mode build-windows -OutDir $outDir
  exit $LASTEXITCODE
}

if (-not (Test-Path -LiteralPath $Exe)) { throw "Player が無い: $Exe（先に -Mode build）" }

# 探索版の設定：現代試作の seed 9、水路と水面（W1）、都市の路面（R1）
$playerArgs = @('-regionSeed', $Seed, '-regionModern', 'true')
$playerArgs += @('-regionWater', $(if ($NoWater) { 'false' } else { 'true' }))
$playerArgs += @('-regionStreets', $(if ($NoStreets) { 'false' } else { 'true' }))
if ($Relief) { $playerArgs += @('-terrainRelief', '1') }

if ($Mode -eq 'play') {
  $p = Start-Process -FilePath $Exe -ArgumentList $playerArgs -PassThru
  Write-Host "探索版の Player を開いた（PID $($p.Id)）: $($playerArgs -join ' ')"
  exit 0
}

if (-not $Out) { $Out = Join-Path 'D:\AI-Runs\VastCore\exploration-v1' (Get-Date -Format 'yyyyMMdd-HHmm') }
New-Item -ItemType Directory -Force -Path $Out | Out-Null
$Out = (Resolve-Path $Out).Path
$log = Join-Path $Out 'player.log'
$smokeArgs = $playerArgs + @(
  '-explorationSmoke', "`"$Out`"", '-explorationRounds', $Rounds, '-explorationSurvey', $Survey,
  '-screen-fullscreen', '0', '-screen-width', '1600', '-screen-height', '900',
  '-logFile', "`"$log`""
)
Write-Host "Player: $Exe"
Write-Host "出力:   $Out"
# 隠れたウィンドウは描画されず、草や着地の負荷が出ない（2026-12-14）。通常のウィンドウで開く
$p = Start-Process -FilePath $Exe -ArgumentList $smokeArgs -PassThru
if (-not $p.WaitForExit($TimeoutMinutes * 60 * 1000)) {
  Stop-Process -Id $p.Id -Force
  Write-Host "時間切れ（$TimeoutMinutes 分）。Player を止めた。ログ: $log"
  exit 2
}
$results = Join-Path $Out 'results.md'
if (Test-Path -LiteralPath $results) { Get-Content -LiteralPath $results -Encoding utf8 | Write-Host }
else { Write-Host "results.md が無い。ログ: $log"; exit 2 }
Write-Host "exit code: $($p.ExitCode)"
exit $p.ExitCode
