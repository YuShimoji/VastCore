[CmdletBinding()]
param(
    [switch]$Check,
    [switch]$Force,
    [switch]$IncludeOnnx,
    [string]$Python = ''
)

# Bootstraps the repo-local Python tool environment at <repo>\.venv (DS-021 §7.2, VLO-001).
# Compatible with Windows PowerShell 5.1 and PowerShell 7+.
#
# Usage:
#   .\scripts\bootstrap-env.ps1               # Create/update .venv with requirements-tools.txt
#   .\scripts\bootstrap-env.ps1 -Check        # Read-only diagnostic (exit 0 if pillow+numpy ready, else 2)
#   .\scripts\bootstrap-env.ps1 -Force        # Recreate .venv from scratch
#   .\scripts\bootstrap-env.ps1 -IncludeOnnx  # Also install onnxruntime (optional Phase 3 dependency)

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'tool-env.ps1')

$repoRoot = Get-VastCoreRepoRoot
$venvDir = Join-Path $repoRoot '.venv'
$venvPy = Join-Path (Join-Path $venvDir 'Scripts') 'python.exe'
$reqFile = Join-Path $PSScriptRoot 'requirements-tools.txt'

if ($Check) {
    $core = Resolve-VastCorePython -RepoRoot $repoRoot -RequireModules @('pillow', 'numpy')
    $scipy = Resolve-VastCorePython -RepoRoot $repoRoot -RequireModules @('scipy')
    $onnx = Resolve-VastCorePython -RepoRoot $repoRoot -RequireModules @('onnxruntime')
    $dn = Resolve-VastCoreDotnet -MinSdkMajor 9

    if ($core.Found) {
        Write-Host ("Core Python OK (pillow, numpy) [{0}]: {1}" -f $core.Source, $core.Exe) -ForegroundColor Green
    }
    else {
        Write-Host ("Core Python MISSING: {0}" -f ($core.Missing -join ', ')) -ForegroundColor Red
        Write-Host "Recovery: .\scripts\bootstrap-env.ps1" -ForegroundColor Yellow
    }
    if ($scipy.Found) {
        Write-Host ("scipy OK [{0}]: {1}" -f $scipy.Source, $scipy.Exe) -ForegroundColor Green
    }
    else {
        Write-Host "scipy missing (run .\scripts\bootstrap-env.ps1)" -ForegroundColor Yellow
    }
    if ($onnx.Found) {
        Write-Host ("onnxruntime OK [{0}]: {1}" -f $onnx.Source, $onnx.Exe) -ForegroundColor Green
    }
    else {
        Write-Host "onnxruntime not installed (optional; use .\scripts\bootstrap-env.ps1 -IncludeOnnx)" -ForegroundColor DarkGray
    }
    if ($dn.HasSdk) {
        Write-Host ("Dotnet SDK OK [{0}]: {1} ({2})" -f $dn.Source, $dn.Exe, $dn.SdkVersion) -ForegroundColor Green
    }
    elseif ($dn.HasRuntime) {
        Write-Host ("Dotnet Runtime only [{0}]: {1} (check-textures.ps1 will use prebuilt or Python fallback)" -f $dn.Source, $dn.Exe) -ForegroundColor Yellow
    }
    else {
        Write-Host ("Dotnet unavailable (source={0}; check-textures.ps1 will use Python fallback)" -f $dn.Source) -ForegroundColor Yellow
    }

    if ($core.Found) { exit 0 } else { exit 2 }
}

if (-not (Test-Path -LiteralPath $reqFile -PathType Leaf)) {
    Write-Host "ERROR: Missing requirements file: $reqFile" -ForegroundColor Red
    exit 2
}

if ($Force -and (Test-Path -LiteralPath $venvDir)) {
    Write-Host "Removing existing .venv: $venvDir"
    Remove-Item -LiteralPath $venvDir -Recurse -Force
}

$uvCmd = Get-Command uv -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1

if (-not (Test-Path -LiteralPath $venvPy -PathType Leaf)) {
    if ($uvCmd -and $uvCmd.Source) {
        Write-Host "Creating .venv using uv: $venvDir"
        if (-not [string]::IsNullOrWhiteSpace($Python)) {
            & $uvCmd.Source venv --python $Python $venvDir
        }
        else {
            & $uvCmd.Source venv $venvDir
        }
        if ($LASTEXITCODE -ne 0) {
            Write-Host "ERROR: uv venv failed (exit $LASTEXITCODE)." -ForegroundColor Red
            exit 2
        }
    }
    else {
        $basePy = $Python
        if ([string]::IsNullOrWhiteSpace($basePy)) {
            $pyCmd = Get-Command python -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1
            if ($pyCmd -and $pyCmd.Source) { $basePy = $pyCmd.Source }
        }
        if ([string]::IsNullOrWhiteSpace($basePy) -or -not (Test-Path -LiteralPath $basePy -PathType Leaf)) {
            Write-Host "ERROR: No base python found to create .venv. Pass -Python <path> or install uv/Python 3.11+." -ForegroundColor Red
            exit 2
        }
        Write-Host "Creating .venv using python -m venv: $basePy -> $venvDir"
        & $basePy -m venv $venvDir
        if ($LASTEXITCODE -ne 0) {
            Write-Host "ERROR: python -m venv failed (exit $LASTEXITCODE)." -ForegroundColor Red
            exit 2
        }
    }
}

if ($uvCmd -and $uvCmd.Source) {
    Write-Host "Installing dependencies with uv pip: $reqFile"
    & $uvCmd.Source pip install --python $venvPy -r $reqFile
    if ($LASTEXITCODE -ne 0) {
        Write-Host "ERROR: uv pip install failed (exit $LASTEXITCODE)." -ForegroundColor Red
        exit 2
    }
    if ($IncludeOnnx) {
        Write-Host "Installing optional onnxruntime with uv pip..."
        & $uvCmd.Source pip install --python $venvPy "onnxruntime>=1.18.0"
        if ($LASTEXITCODE -ne 0) {
            Write-Host "ERROR: onnxruntime install failed (exit $LASTEXITCODE)." -ForegroundColor Red
            exit 2
        }
    }
}
else {
    Write-Host "Installing dependencies with pip: $reqFile"
    & $venvPy -m pip install -r $reqFile
    if ($LASTEXITCODE -ne 0) {
        Write-Host "ERROR: pip install failed (exit $LASTEXITCODE)." -ForegroundColor Red
        exit 2
    }
    if ($IncludeOnnx) {
        Write-Host "Installing optional onnxruntime with pip..."
        & $venvPy -m pip install "onnxruntime>=1.18.0"
        if ($LASTEXITCODE -ne 0) {
            Write-Host "ERROR: onnxruntime install failed (exit $LASTEXITCODE)." -ForegroundColor Red
            exit 2
        }
    }
}

$verifyCode = "import sys, PIL, numpy, scipy; print('python=' + sys.version.split()[0]); print('pillow=' + PIL.__version__); print('numpy=' + numpy.__version__); print('scipy=' + scipy.__version__)"
if ($IncludeOnnx) {
    $verifyCode += "; import onnxruntime; print('onnxruntime=' + onnxruntime.__version__)"
}
& $venvPy -c $verifyCode
if ($LASTEXITCODE -ne 0) {
    Write-Host "ERROR: Verification import failed in $venvPy." -ForegroundColor Red
    exit 2
}

Write-Host "Bootstrap complete: $venvPy" -ForegroundColor Green
exit 0
