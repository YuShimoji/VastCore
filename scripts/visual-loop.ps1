[CmdletBinding()]
param(
  # 出力の名前。D:/AI-Runs/VastCore/visual-loop/<Name>/<Place>/ に before・after・tests ができる。
  [Parameter(Mandatory)][string]$Name,
  # tools/VisualLoop/places.json の場所。
  [string]$Place = 'slope49',
  # 直す前の版。作業ツリーとの差のうち Assets/ の分だけを写しへ入れて比べる。
  [string]$Base = 'HEAD',
  # EditMode 試験の絞り込み。空なら試験は飛ばし、結果にそう書く。
  [string]$TestFilter = '',
  # 前回の before を使い、after だけを撮る（同じ場所・同じ Base の2巡目）。
  [switch]$AfterOnly,
  # 撮影1回の上限。コードを変えた直後は全コンパイルで5分ほどかかる。
  [int]$LimitMinutes = 9,
  # 枠が空くまで待つ分数（背後で走らせる）。
  [int]$WaitMinutes = 0
)
# 制作ループの1巡：直す前を撮る → 差分を写しへ入れる → 試験 → 同じ視点で撮る → 写しを戻す → 枠を返す。
#   pwsh scripts/visual-loop.ps1 -Name grass-blade -Place slope49 -TestFilter RegionOrchardGrass
# 終了コード 0 = 撮れた（見た目の合格ではない）、1 = 失敗、2 = 枠か写しの条件が合わず始めていない。
$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent $PSScriptRoot
$copy = if ($env:VASTCORE_SLOT_COPY) { $env:VASTCORE_SLOT_COPY } else { 'D:\vcv\VastCore' }
$root = "D:\AI-Runs\VastCore\visual-loop\$Name"
$out = "$root\$Place"
$holder = "VastCore visual-loop $Name"
$slot = "$PSScriptRoot\unity-slot.ps1"
$unity = 'C:\Program Files\Unity\Hub\Editor\6000.3.6f1\Editor\Unity.exe'
$editorDir = 'Assets/Scripts/RegionMap/Editor'
$spot = (Get-Content -Raw -Encoding utf8 "$repo\tools\VisualLoop\places.json" | ConvertFrom-Json).places | Where-Object id -eq $Place
if (-not $spot) { throw "places.json に $Place が無い" }

function BaseText([string]$path) { (& git -C $repo show "${Base}:$path" 2>$null) -join "`n" }
function SameAsBase([string]$path) {
  if (-not (Test-Path "$copy\$path")) { return $false }
  ((Get-Content -Encoding utf8 "$copy\$path") -join "`n").TrimEnd() -eq (BaseText $path).TrimEnd()
}

[Console]::OutputEncoding = [Text.UTF8Encoding]::new()
$changed = @(& git -C $repo -c core.quotepath=off diff --name-only $Base -- Assets) + @(& git -C $repo -c core.quotepath=off ls-files --others --exclude-standard -- Assets) | Where-Object { $_ }
if (-not $changed) { Write-Host 'Assets に差分が無い。比べる物が無いので始めない。'; exit 2 }
New-Item -ItemType Directory -Force $out | Out-Null

& pwsh -NoProfile -File $slot acquire -Kind visual -Holder $holder -Purpose "$Place の前後撮影" -Minutes 45 -WaitMinutes $WaitMinutes -Restore "$root\copy-before を $copy へ戻す（restore.json）"
if ($LASTEXITCODE -ne 0) { exit 2 }

Add-Type @'
using System;using System.Text;using System.Runtime.InteropServices;
public static class HiddenDesktop{
 [DllImport("user32.dll",CharSet=CharSet.Unicode,SetLastError=true)]static extern IntPtr CreateDesktopW(string n,IntPtr a,IntPtr b,int f,uint acc,IntPtr s);
 [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]struct SI{public int cb;public string r;public string desktop;public string title;public int x,y,xs,ys,xc,yc,fill,flags;public short show,r2;public IntPtr r3,i,o,e;}
 [StructLayout(LayoutKind.Sequential)]struct PI{public IntPtr p,t;public int pid,tid;}
 [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]static extern bool CreateProcessW(string a,StringBuilder c,IntPtr pa,IntPtr ta,bool inh,uint f,IntPtr env,string dir,ref SI si,out PI pi);
 public static int Start(string exe,string args){
  if(CreateDesktopW("visualloop",IntPtr.Zero,IntPtr.Zero,0,0x10000000,IntPtr.Zero)==IntPtr.Zero)throw new System.ComponentModel.Win32Exception();
  var si=new SI();si.cb=Marshal.SizeOf(typeof(SI));si.desktop="winsta0\\visualloop";PI pi;
  if(!CreateProcessW(exe,new StringBuilder("\""+exe+"\" "+args),IntPtr.Zero,IntPtr.Zero,false,0,IntPtr.Zero,null,ref si,out pi))throw new System.ComponentModel.Win32Exception();
  return pi.pid;}
}
'@

# 強制終了の跡が残ると、次に写しを使う人の Unity が復元の確認窓で止まる。消さずに退避する。
function Move-SceneBackup {
  $stale = "$copy\Temp\__Backupscenes"
  if (Test-Path $stale) { Move-Item $stale "$out\backupscenes-$(Get-Date -Format HHmmss)" }
}

# 本人の画面とは別のデスクトップで、消音・1920×1080 で撮る。
function Shoot([string]$round) {
  $dir = "$out\$round"
  New-Item -ItemType Directory -Force $dir | Out-Null
  Get-ChildItem $dir -File | Remove-Item
  $spot | ConvertTo-Json -Depth 5 | Set-Content -Encoding utf8 "$dir\place.json"
  Move-SceneBackup
  # 最適化なし（Debug）の Editor では、着地の準備が製品の上限15秒に間に合わない。
  $a = "-projectPath `"$copy`" -releaseCodeOptimization -executeMethod Vastcore.RegionMap.Editor.RegionLoopCapture.Run -regionOut `"$dir`" -regionSeed $($spot.seed) -regionWater true -regionStreets true -terrainRelief 1 -groundLook $($spot.look) -logFile `"$dir\unity.log`""
  $p = Get-Process -Id ([HiddenDesktop]::Start($unity, $a)); $null = $p.Handle
  if (-not $p.WaitForExit($LimitMinutes * 60000)) { $p.Kill($true); [void]$p.WaitForExit(30000); Move-SceneBackup; throw "$round：${LimitMinutes}分で終わらない（$dir\unity.log）" }
  $status = if (Test-Path "$dir\status.txt") { Get-Content -Raw "$dir\status.txt" } else { 'status なし' }
  if ($status -notlike 'PASS*') { throw "${round}：$status（$dir\unity.log）" }
  Write-Host "$round $status"; Get-Content "$dir\perf.csv" | Write-Host
}

$saved = @()
$code = 1
try {
  # before が「直す前の版」であることを、差分のファイルと RegionMap のコード全体で確かめる。
  $watch = @(& git -C $repo ls-tree -r --name-only $Base -- Assets/Scripts/RegionMap | Where-Object { $_ -match '\.(cs|asmdef)$' })
  $text = @($changed | Where-Object { $_ -match '\.(cs|json|asmdef|prefab|shader|hlsl)$' -and (& git -C $repo cat-file -t "${Base}:$_" 2>$null) })
  $stray = @(($watch + $text) | Select-Object -Unique | Where-Object { -not (SameAsBase $_) })
  if ($stray) { $code = 2; throw "写しが $Base と違うので比べられない（先に写しを合わせる。VLO-002）：`n  " + ($stray -join "`n  ") }

  $n = 0
  foreach ($f in $changed + "$editorDir/RegionLoopCapture.cs", "$editorDir/RegionLoopCapture.cs.meta") {
    $had = Test-Path "$copy\$f"
    if ($had) { New-Item -ItemType Directory -Force "$root\copy-before" | Out-Null; Copy-Item "$copy\$f" "$root\copy-before\$n" -Force }
    $saved += [pscustomobject]@{ path = $f; had = $had; file = "$n" }
    $n++
  }
  ConvertTo-Json @($saved) | Set-Content -Encoding utf8 "$root\restore.json"
  Copy-Item "$repo\tools\VisualLoop\RegionLoopCapture.cs" "$copy\$editorDir\RegionLoopCapture.cs" -Force

  if (-not $AfterOnly) { Shoot 'before' } elseif (-not (Test-Path "$out\before\status.txt")) { throw 'before がまだ無い' }
  foreach ($f in $changed) {
    if (Test-Path "$repo\$f") { New-Item -ItemType Directory -Force (Split-Path "$copy\$f") | Out-Null; Copy-Item "$repo\$f" "$copy\$f" -Force }
    elseif (Test-Path "$copy\$f") { Remove-Item "$copy\$f" }
  }
  $tested = '試験：していない'
  if ($TestFilter) {
    & pwsh -NoProfile -File "$PSScriptRoot\run-tests.ps1" -TestMode editmode -ProjectPath $copy -TestFilter $TestFilter -ResultsDir "$out\tests" -LogsDir "$out\tests" -TimeoutMinutes 8 | Out-Host
    $tested = "試験 $TestFilter：終了コード $LASTEXITCODE"
  }
  Shoot 'after'
  Write-Host "$tested"
  $code = if ($TestFilter -and $tested -notlike '*コード 0') { 1 } else { 0 }
}
catch { Write-Host "停止：$_" }
finally {
  foreach ($s in $saved) {
    if ($s.had) { Copy-Item "$root\copy-before\$($s.file)" "$copy\$($s.path)" -Force }
    elseif (Test-Path "$copy\$($s.path)") { Remove-Item "$copy\$($s.path)" }
  }
  $bad = @($saved | Where-Object { $_.had -and (Get-FileHash "$copy\$($_.path)").Hash -ne (Get-FileHash "$root\copy-before\$($_.file)").Hash })
  if ($bad) { Write-Host "写しを戻せていない：$($bad.path -join ', ')。枠を返さない。"; $code = 1 }
  else { & pwsh -NoProfile -File $slot release -Kind visual -Holder $holder -Note "$($saved.Count) 件を戻して照合済み" }
}
Write-Host "出力：$out"
exit $code
