[CmdletBinding()]
param(
  [string]$OutRoot = "D:\AI-Runs\VastCore\ground-state\VGS-026\visual",
  [string[]]$Sites = @("seed49", "seed38"),
  [string[]]$Modes = @("A", "B", "C", "D"),
  [string[]]$Passes = @("mono", "normal"),
  [int]$LimitMinutes = 8,
  [switch]$SkipSlot
)
# VGS-026: J の分離コピー D:\vcv\VastCore 上で消音・非前面(HiddenDesktop)の Unity 実描画を実行し、
# 終了後に分離コピーを元へ復元・SHA-256照合して unity-slot を返す。
$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent $PSScriptRoot
$copy = if ($env:VASTCORE_SLOT_COPY) { $env:VASTCORE_SLOT_COPY } else { 'D:\vcv\VastCore' }
$slot = Join-Path $PSScriptRoot 'unity-slot.ps1'
$unity = 'C:\Program Files\Unity\Hub\Editor\6000.3.6f1\Editor\Unity.exe'
$holder = 'VastCore VGS-026 multilayer-hills'

$syncFiles = @(
  'Assets/Scripts/RegionMap/Core/RegionMidTerrain.cs',
  'Assets/Scripts/RegionMap/Core/RegionEcologyScatter.cs',
  'Assets/Scripts/RegionMap/Core/RegionDigVolume.cs',
  'Assets/Scripts/RegionMap/Core/RegionDigVolume.cs.meta',
  'Assets/Scripts/RegionMap/Core/RegionDigSample.cs',
  'Assets/Scripts/RegionMap/Core/RegionDigSample.cs.meta',
  'Assets/Scripts/RegionMap/Core/RegionErosionFilter.cs',
  'Assets/Scripts/RegionMap/Core/RegionErosionFilter.cs.meta',
  'Assets/Scripts/RegionMap/Core/RegionMultilayerTerrain.cs',
  'Assets/Scripts/RegionMap/Core/RegionMultilayerTerrain.cs.meta',
  'Assets/Scripts/RegionMap/Core/RegionLocalRockMesh.cs',
  'Assets/Scripts/RegionMap/Core/RegionLocalRockMesh.cs.meta',
  'Assets/Scripts/RegionMap/Core/RegionChunkData.cs',
  'Assets/Scripts/RegionMap/View/RegionChunkView.cs',
  'Assets/Scripts/RegionMap/Editor/RegionMultilayerCompareCapture.cs',
  'Assets/Scripts/RegionMap/Editor/RegionMultilayerCompareCapture.cs.meta'
)
$teDir = Join-Path $repo 'Assets/Scripts/RegionMap/Core/TerrainEditor'
if (Test-Path $teDir) {
  Get-ChildItem -File $teDir | ForEach-Object {
    $syncFiles += ('Assets/Scripts/RegionMap/Core/TerrainEditor/' + $_.Name)
  }
}

New-Item -ItemType Directory -Force $OutRoot | Out-Null
$backupDir = Join-Path $OutRoot 'copy-before'
New-Item -ItemType Directory -Force $backupDir | Out-Null

Add-Type @'
using System;using System.Text;using System.Runtime.InteropServices;
public static class VgsHiddenDesktop{
 [DllImport("user32.dll",CharSet=CharSet.Unicode,SetLastError=true)]static extern IntPtr CreateDesktopW(string n,IntPtr a,IntPtr b,int f,uint acc,IntPtr s);
 [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]struct SI{public int cb;public string r;public string desktop;public string title;public int x,y,xs,ys,xc,yc,fill,flags;public short show,r2;public IntPtr r3,i,o,e;}
 [StructLayout(LayoutKind.Sequential)]struct PI{public IntPtr p,t;public int pid,tid;}
 [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]static extern bool CreateProcessW(string a,StringBuilder c,IntPtr pa,IntPtr ta,bool inh,uint f,IntPtr env,string dir,ref SI si,out PI pi);
 public static int Start(string exe,string args){
  if(CreateDesktopW("vgs026loop",IntPtr.Zero,IntPtr.Zero,0,0x10000000,IntPtr.Zero)==IntPtr.Zero)throw new System.ComponentModel.Win32Exception();
  var si=new SI();si.cb=Marshal.SizeOf(typeof(SI));si.desktop="winsta0\\vgs026loop";PI pi;
  if(!CreateProcessW(exe,new StringBuilder("\""+exe+"\" "+args),IntPtr.Zero,IntPtr.Zero,false,0,IntPtr.Zero,null,ref si,out pi))throw new System.ComponentModel.Win32Exception();
  return pi.pid;}
}
'@

function Move-SceneBackup([string]$tag) {
  $stale = Join-Path $copy 'Temp\__Backupscenes'
  if (Test-Path $stale) { Move-Item $stale (Join-Path $OutRoot "backupscenes-$tag-$(Get-Date -Format HHmmss)") }
}

$slotAcquired = $false
$restoreList = @()

try {
  if (-not $SkipSlot) {
    & pwsh -NoProfile -File $slot acquire -Kind visual -Holder $holder -Purpose 'VGS-026 Seed 49/38 A-D 単色+通常撮影' -Minutes 60 -Restore "$backupDir を $copy へ復元"
    if ($LASTEXITCODE -ne 0) { throw "unity-slot acquire failed ($LASTEXITCODE)" }
    $slotAcquired = $true
  }

  # Backup original state of D:\vcv\VastCore and record SHA-256 hashes
  foreach ($rel in $syncFiles) {
    $src = Join-Path $repo $rel
    $dst = Join-Path $copy $rel
    $bak = Join-Path $backupDir $rel
    $existed = Test-Path $dst
    $hash = if ($existed) { (Get-FileHash -Algorithm SHA256 $dst).Hash } else { $null }
    if ($existed) {
      New-Item -ItemType Directory -Force (Split-Path -Parent $bak) | Out-Null
      Copy-Item -Force $dst $bak
    }
    $restoreList += [PSCustomObject]@{ rel = $rel; existed = $existed; sha256 = $hash }
    New-Item -ItemType Directory -Force (Split-Path -Parent $dst) | Out-Null
    Copy-Item -Force $src $dst
  }
  $restoreList | ConvertTo-Json -Depth 4 | Set-Content -Encoding utf8 (Join-Path $OutRoot 'restore-manifest.json')

  foreach ($site in $Sites) {
    foreach ($mode in $Modes) {
      foreach ($pass in $Passes) {
        $monoFlag = if ($pass -eq 'mono') { 'true' } else { 'false' }
        $runDir = Join-Path $OutRoot "${site}_${mode}_${pass}"
        New-Item -ItemType Directory -Force $runDir | Out-Null
        Move-SceneBackup "${site}_${mode}_${pass}"
        $logFile = Join-Path $runDir 'unity.log'
        $argsStr = "-projectPath `"$copy`" -releaseCodeOptimization -executeMethod Vastcore.RegionMap.Editor.RegionMultilayerCompareCapture.RunFromCommandLine -regionOut `"$runDir`" -vgsSite $site -terrainMode $mode -monochrome $monoFlag -logFile `"$logFile`""
        Write-Host "=== VGS-026 Unity capture: $site mode=$mode pass=$pass ==="
        $pidVal = [VgsHiddenDesktop]::Start($unity, $argsStr)
        $proc = Get-Process -Id $pidVal
        $null = $proc.Handle
        $deadline = [DateTime]::UtcNow.AddMinutes($LimitMinutes)
        while (-not $proc.WaitForExit(3000)) {
          if (Test-Path $logFile) {
            $logTail = Get-Content -Tail 40 -ErrorAction SilentlyContinue $logFile | Out-String
            if ($logTail -match 'Script Compilation Error') {
              $proc.Kill($true)
              [void]$proc.WaitForExit(30000)
              Move-SceneBackup "${site}_${mode}_${pass}_compileerr"
              throw "Unity Script Compilation Error: $site $mode $pass ($logFile)"
            }
          }
          if ([DateTime]::UtcNow -gt $deadline) {
            $proc.Kill($true)
            [void]$proc.WaitForExit(30000)
            Move-SceneBackup "${site}_${mode}_${pass}_timeout"
            throw "Timeout (${LimitMinutes}m): $site $mode $pass ($logFile)"
          }
        }
        $statusFile = Join-Path $runDir 'status.txt'
        $status = if (Test-Path $statusFile) { (Get-Content -Raw -Encoding utf8 $statusFile).Trim() } else { 'NO_STATUS' }
        Write-Host "  -> $status (exit=$($proc.ExitCode))"
        if ($status -notlike 'PASS*') { throw "Capture failed: $site $mode $pass -> $status ($logFile)" }
      }
    }
  }
}
finally {
  # Always restore D:\vcv\VastCore and hash-verify every file
  $restoreOk = $true
  foreach ($item in $restoreList) {
    $dst = Join-Path $copy $item.rel
    $bak = Join-Path $backupDir $item.rel
    if ($item.existed) {
      Copy-Item -Force $bak $dst
      $nowHash = (Get-FileHash -Algorithm SHA256 $dst).Hash
      if ($nowHash -ne $item.sha256) {
        Write-Warning "Restore hash mismatch: $($item.rel)"
        $restoreOk = $false
      }
    } else {
      if (Test-Path $dst) { Remove-Item -Force $dst }
    }
  }
  Write-Host "Restore verified: $restoreOk"
  if ($slotAcquired) {
    & pwsh -NoProfile -File $slot release -Kind visual -Holder $holder -Note "VGS-026 restore_verified=$restoreOk"
  }
}
