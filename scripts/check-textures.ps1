[CmdletBinding()]
param(
    # 検査そのものの試験（tools/TextureAudit の --self-test）
    [switch]$SelfTest,
    # warning も失敗にする
    [switch]$Strict,
    # Unity のバッチで画素の検査（継ぎ目・白飛び・明るさの範囲・照明のむら・法線の向き）も行う。Unity Hub の起動が要り、同じプロジェクトを Editor で開いている間は動かない
    [switch]$Pixels,
    # .NET SDK / プリビルドバイナリを使わず純 Python＋Pillow 軽量検査へ強制切替する
    [switch]$ForcePythonFallback,
    [string]$OutDir = 'artifacts/texture-audit',
    [string]$UnityPath = ''
)

# テクスチャの検査の入口。規則は docs/02_design/texture-rules.json、説明は docs/02_design/TEXTURE_PIPELINE_SPEC.md。
# 静的検査は 3 層フォールバック（DS-021 §7.2）:
#   層 0: .NET SDK 9+（dotnet build & run）
#   層 1: プリビルド済み TextureAudit.dll / TextureAudit.exe（SDK 不要）
#   層 2: scripts/check_textures_lite.py（Pillow のみ）
# 終了コード: 0 = 通過、1 = 指摘あり、2 = 実行できない。
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'tool-env.ps1')

$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$project = Join-Path $repoRoot 'tools/TextureAudit/TextureAudit.csproj'

if (-not $Pixels) {
    $auditArgs = @()
    if ($SelfTest) {
        $auditArgs += '--self-test'
    }
    else {
        $auditArgs += @('--root', $repoRoot, '--out', $OutDir)
        if ($Strict) { $auditArgs += '--strict' }
    }

    if (-not $ForcePythonFallback) {
        $dn = Resolve-VastCoreDotnet -MinSdkMajor 9

        # 層 0: .NET SDK 9+
        if ($dn.HasSdk -and $dn.Exe) {
            $prevRoot = $env:DOTNET_ROOT
            if ($dn.DotnetRoot) { $env:DOTNET_ROOT = $dn.DotnetRoot }
            try {
                & $dn.Exe build $project -c Release -v q -nologo | Out-Null
                if ($LASTEXITCODE -ne 0) {
                    & $dn.Exe build $project -c Release -nologo
                    exit 2
                }
                $runArgs = @('run', '--project', $project, '-c', 'Release', '--no-build', '--') + $auditArgs
                & $dn.Exe @runArgs
                exit $LASTEXITCODE
            }
            finally {
                $env:DOTNET_ROOT = $prevRoot
            }
        }

        # 層 1: プリビルド済み DLL / EXE（SDK 不要）
        if ($env:VASTCORE_DISABLE_DOTNET -ne '1') {
            $prebuiltExeCandidates = @(
                'D:\AI-Runs\VastCore\tools\TextureAudit.exe'
            )
            foreach ($exe in $prebuiltExeCandidates) {
                if (Test-Path -LiteralPath $exe -PathType Leaf) {
                    Write-Host "[check-textures] プリビルド実行ファイルを使用: $exe" -ForegroundColor Yellow
                    & $exe @auditArgs
                    exit $LASTEXITCODE
                }
            }
            $prebuiltDllCandidates = @(
                (Join-Path $repoRoot 'tools\TextureAudit\bin\Release\net9.0\TextureAudit.dll'),
                (Join-Path $repoRoot 'artifacts\texture-audit-bin\TextureAudit.dll')
            )
            if ($dn.Exe -and $dn.HasRuntime) {
                foreach ($dll in $prebuiltDllCandidates) {
                    if (Test-Path -LiteralPath $dll -PathType Leaf) {
                        Write-Host "[check-textures] プリビルド DLL を使用: $dll" -ForegroundColor Yellow
                        & $dn.Exe $dll @auditArgs
                        exit $LASTEXITCODE
                    }
                }
            }
        }
    }

    # 層 2: 純 Python＋Pillow 軽量検査フォールバック
    $pyRes = Resolve-VastCorePython -RepoRoot $repoRoot -RequireModules @('pillow')
    if (-not $pyRes.Found) {
        Write-Host 'dotnet SDK 9+ もプリビルド TextureAudit も見つからず、Pillow を備えた Python もありません。' -ForegroundColor Red
        Write-Host '復旧: .\scripts\bootstrap-env.ps1 を実行してください。' -ForegroundColor Yellow
        exit 2
    }
    if ($ForcePythonFallback) {
        Write-Host "[check-textures] Python 軽量検査 (scripts/check_textures_lite.py) を使用: $($pyRes.Exe)" -ForegroundColor Yellow
    }
    else {
        Write-Host "[check-textures] .NET SDK 不在のため Python 軽量検査 (scripts/check_textures_lite.py) へフォールバックします: $($pyRes.Exe)" -ForegroundColor Yellow
    }
    $liteScript = Join-Path $PSScriptRoot 'check_textures_lite.py'
    $prevEnc = $env:PYTHONIOENCODING
    $env:PYTHONIOENCODING = 'utf-8'
    try {
        & $pyRes.Exe $liteScript @auditArgs
        exit $LASTEXITCODE
    }
    finally {
        $env:PYTHONIOENCODING = $prevEnc
    }
}

# 画素の検査（Unity のバッチ）
$unity = $UnityPath
if (-not $unity -and $env:UNITY_PATH) { $unity = $env:UNITY_PATH }
if (-not $unity) {
    $versionLine = Get-Content (Join-Path $repoRoot 'ProjectSettings/ProjectVersion.txt') | Select-Object -First 1
    if ($versionLine -notmatch 'm_EditorVersion:\s*(?<v>\S+)') { throw 'ProjectVersion.txt から Unity の版を読めない' }
    $unity = "C:\Program Files\Unity\Hub\Editor\$($Matches['v'])\Editor\Unity.exe"
}
if (-not (Test-Path $unity)) {
    Write-Host "Unity が見つからない: $unity（-UnityPath か UNITY_PATH で指定）" -ForegroundColor Red
    exit 2
}
$logDir = Join-Path $repoRoot 'artifacts/logs'
New-Item -ItemType Directory -Force -Path $logDir | Out-Null
$log = Join-Path $logDir 'texture-audit-unity.log'
$unityArgs = @('-batchmode', '-nographics', '-projectPath', "`"$repoRoot`"", '-logFile', "`"$log`"",
    '-executeMethod', 'Vastcore.TexturePipeline.Editor.TextureAuditMenu.RunBatch')
if ($Strict) { $unityArgs += '-strict' }
$process = Start-Process -FilePath $unity -ArgumentList $unityArgs -Wait -PassThru -NoNewWindow
if (Test-Path $log) {
    Get-Content $log | Where-Object { $_ -match '^(ERROR|WARNING) T[XQ]\d{3} |^texture audit' } | ForEach-Object { Write-Host $_ }
}
Write-Host "Unity の終了コード $($process.ExitCode)。ログ: $log"
exit $process.ExitCode
