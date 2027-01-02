param(
  # play  : 探索版の設定で Windows Player を開く（人が一巡する用。終了は待たない）
  # smoke : 探索版の設定で Player を開き、地図→サーチ→降下→徒歩・バギー・ドローン→チャンク越え→帰還を
  #         地点を替えて自動で回し、水の下の地点と散らした地点にも降りて、完了条件 K1〜K8 の合否を出す
  #         （RegionExplorationSmoke）。結果は <Out>/results.md・results.json と着地ごとの画像
  # build : 探索版の Player を組む（scripts/region-map.ps1 -Mode build-windows と同じ。Unity のバッチ）
  [ValidateSet('play', 'smoke', 'build')] [string]$Mode = 'play',
  [string]$Exe = '',
  [int]$Seed = 9,
  [ValidatePattern('^\d+(\.\d+)?,\d+(\.\d+)?,\d+(\.\d+)?$')][string]$LocalDetail,
  [int]$Rounds = 3,
  # 一巡のあとに、生物群を替えて散らした地点へ降りて数えるだけの着地の数（完了条件 K1〜K5 の材料）
  [int]$Survey = 6,
  [string]$Out = '',
  # 探索版で入れる計測待ちの機能（既定値は変えず、この起動でだけ入れる。docs/haiku/EXPLORATION_PLAN.md の仮決め）
  [switch]$NoWater,
  [switch]$NoStreets,
  # 探索版の起伏（-terrainRelief 1）。のっぺりした丘に中くらい・細かい凹凸を足し、山は細かい凹凸だけ少し足す。
  # 2026-12-20 本人「起伏は歩ける強さに弱めて歩けることを試験で確かめながら再試作」。切って比べる時は -NoRelief
  [switch]$NoRelief,
  # 描画状態（PSO）の記録を取る（smoke の出力先に explore-<API>.graphicsstate）。取った記録は
  # Assets/StreamingAssets/RegionMap/ に置いて組み直すと、起動時に温める（K8）。-NoWarmup で温めを切る
  [switch]$TraceGraphicsStates,
  [switch]$NoWarmup,
  [int]$TimeoutMinutes = 20,
  # smoke のみ。毎回空の出力先で全周を実行し、開始と終了の記録を残す。
  [string]$EvidenceCard = '',
  [string]$Candidate = '',
  [string]$Device = $env:COMPUTERNAME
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
if (-not $NoRelief) { $playerArgs += @('-terrainRelief', '1') }
if ($NoWarmup) { $playerArgs += @('-noGraphicsWarmup') }
if ($LocalDetail) {
  if ($Mode -ne 'play') { throw 'Diagnostic detail must not enter smoke metrics' }
  $playerArgs += @('-localDetail', $LocalDetail)
}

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
if ($TraceGraphicsStates) { $smokeArgs += @('-traceGraphicsStates', "`"$(Join-Path $Out 'explore-Direct3D12.graphicsstate')`"") }
Write-Host "Player: $Exe"
Write-Host "出力:   $Out"
# 古い Player は音が出る。Unity の起動時処理に消音が登録されたビルドだけを起動する。
$Exe = (Resolve-Path -LiteralPath $Exe).Path
$manifest = Join-Path (Split-Path $Exe) "$([IO.Path]::GetFileNameWithoutExtension($Exe))_Data\RuntimeInitializeOnLoads.json"
$mute = if (Test-Path -LiteralPath $manifest) {
  (Get-Content -LiteralPath $manifest -Raw -Encoding utf8 | ConvertFrom-Json).root | Where-Object {
    $_.assemblyName -eq 'Vastcore.RegionMap' -and $_.className -eq 'RegionExplorationSmoke' -and
      $_.methodName -eq 'MuteExplorationSmokeBeforeSceneLoad' -and $_.loadTypes -eq 1 # BeforeSceneLoad
  }
}
if (!$mute) {
  throw '消音対応を確認できない Player。先に -Mode build で組み直してください。'
}
# 非表示・最小化では描画負荷が出ない。入力用に切り替えない別デスクトップ上に通常の窓を作る。
if (!('ExplorationDesktop' -as [type])) {
  Add-Type -Path "$PSScriptRoot\ExplorationDesktop.cs", "$PSScriptRoot\ExplorationAudioMeter.cs"
}
if ($EvidenceCard) {
  $receipt = @("$PSScriptRoot/quality/evidence.py", '--card', $EvidenceCard, '--candidate', $Candidate,
    '--device', $Device, '--out', $Out)
  & python @receipt --player $Exe --launch ($smokeArgs -join ' ')
  if ($LASTEXITCODE -ne 0) { throw '試験の開始を記録できません。候補版と空の出力先を確認してください。' }
}
$code = [ExplorationDesktop]::Run($Exe, ($smokeArgs -join ' '), $TimeoutMinutes * 60000)
if ($EvidenceCard) {
  $exitStatus = if ($null -eq $code) { 2 } else { $code }
  & python @receipt --exit-code $exitStatus
  if ($LASTEXITCODE -ne 0 -and $code -eq 0) { exit 2 }
}
if ($null -eq $code) {
  Write-Host "時間切れ（$TimeoutMinutes 分）。Player を止めた。ログ: $log"
  exit 2
}
$results = Join-Path $Out 'results.md'
if (Test-Path -LiteralPath $results) { Get-Content -LiteralPath $results -Encoding utf8 | Write-Host }
else { Write-Host "results.md が無い。ログ: $log"; exit 2 }
Write-Host "exit code: $code"
exit $code
