[CmdletBinding()]
param(
    [ValidateSet('check', 'python', 'dotnet')]
    [string]$Action = 'check',
    [string[]]$RequireModules = @(),
    [int]$MinSdkMajor = 9,
    [string]$RepoRoot = '',
    [switch]$Json
)

# Shared tool runtime resolver for VastCore scripts (DS-021 §7.2, VLO-001).
# Compatible with Windows PowerShell 5.1 and PowerShell 7+.
# Can be dot-sourced for functions or invoked directly as a CLI.
#
# Python priority:
#   1. $env:VASTCORE_PYTHON
#   2. <repo>\.venv\Scripts\python.exe (created by scripts/bootstrap-env.ps1)
#   3. Blender bundled Python (Blender 5.2, then newest Blender *)
#   4. Global python / python3 on PATH
#
# Dotnet priority:
#   1. $env:VASTCORE_DOTNET
#   2. Global dotnet on PATH
#   3. $env:DOTNET_ROOT\dotnet.exe
#   4. $HOME\.dotnet\dotnet.exe
# Set $env:VASTCORE_DISABLE_DOTNET=1 to simulate a machine without dotnet/SDK.

function Get-VastCoreRepoRoot {
    param([string]$Override = '')
    if (-not [string]::IsNullOrWhiteSpace($Override)) {
        return (Resolve-Path -LiteralPath $Override).Path
    }
    return (Split-Path -Parent $PSScriptRoot)
}

function ConvertTo-VastCoreModuleList {
    param([string[]]$Modules = @())
    $result = [System.Collections.Generic.List[string]]::new()
    foreach ($item in @($Modules)) {
        if ([string]::IsNullOrWhiteSpace($item)) { continue }
        foreach ($part in ($item -split ',')) {
            $trimmed = $part.Trim()
            if ($trimmed.Length -gt 0 -and -not $result.Contains($trimmed)) {
                $result.Add($trimmed)
            }
        }
    }
    return @($result)
}

function ConvertTo-VastCoreImportName {
    param([string]$ModuleName)
    switch ($ModuleName.ToLowerInvariant()) {
        'pillow' { return 'PIL' }
        'pil' { return 'PIL' }
        default { return $ModuleName }
    }
}

function Test-VastCorePythonModules {
    param(
        [Parameter(Mandatory = $true)]
        [string]$PythonExe,
        [string[]]$Modules = @()
    )
    $list = ConvertTo-VastCoreModuleList -Modules $Modules
    if ($list.Count -eq 0) {
        return @()
    }
    $pairs = [System.Collections.Generic.List[string]]::new()
    foreach ($m in $list) {
        $imp = ConvertTo-VastCoreImportName -ModuleName $m
        $escapedM = $m -replace "'", "\'"
        $escapedImp = $imp -replace "'", "\'"
        $pairs.Add("('$escapedM', '$escapedImp')")
    }
    $pyCode = "import importlib, json; missing = []; " +
              "checks = [" + ($pairs -join ', ') + "]; " +
              "exec('for name, imp in checks:\n try:\n  importlib.import_module(imp)\n except Exception:\n  missing.append(name)'); " +
              "print('MISSING:' + json.dumps(missing))"
    try {
        $output = & $PythonExe -c $pyCode 2>$null
        if ($LASTEXITCODE -ne 0) {
            return @($list)
        }
        foreach ($line in @($output)) {
            $text = [string]$line
            if ($text.StartsWith('MISSING:')) {
                $jsonPart = $text.Substring(8)
                $parsed = ConvertFrom-Json -InputObject $jsonPart
                return @($parsed)
            }
        }
        return @($list)
    }
    catch {
        return @($list)
    }
}

function Get-VastCorePythonCandidates {
    param([string]$RepoRoot = '')
    $root = Get-VastCoreRepoRoot -Override $RepoRoot
    $candidates = [System.Collections.Generic.List[object]]::new()
    $seen = @{}

    function Add-Candidate {
        param([string]$Exe, [string]$Source)
        if ([string]::IsNullOrWhiteSpace($Exe)) { return }
        if (-not (Test-Path -LiteralPath $Exe -PathType Leaf)) { return }
        $full = [System.IO.Path]::GetFullPath($Exe)
        $key = $full.ToLowerInvariant()
        if ($seen.ContainsKey($key)) { return }
        $seen[$key] = $true
        $candidates.Add([pscustomobject]@{ Exe = $full; Source = $Source })
    }

    if (-not [string]::IsNullOrWhiteSpace($env:VASTCORE_PYTHON)) {
        Add-Candidate -Exe $env:VASTCORE_PYTHON -Source 'env'
    }

    $venvPy = Join-Path (Join-Path (Join-Path $root '.venv') 'Scripts') 'python.exe'
    Add-Candidate -Exe $venvPy -Source 'repo-venv'

    $blender52 = 'C:\Program Files\Blender Foundation\Blender 5.2\5.2\python\bin\python.exe'
    Add-Candidate -Exe $blender52 -Source 'blender'

    $blenderRoot = 'C:\Program Files\Blender Foundation'
    if (Test-Path -LiteralPath $blenderRoot -PathType Container) {
        $dirs = Get-ChildItem -LiteralPath $blenderRoot -Directory -Filter 'Blender *' -ErrorAction SilentlyContinue |
            Sort-Object Name -Descending
        foreach ($d in $dirs) {
            $subDirs = Get-ChildItem -LiteralPath $d.FullName -Directory -ErrorAction SilentlyContinue |
                Where-Object { $_.Name -match '^\d+\.\d+' } |
                Sort-Object Name -Descending
            foreach ($sd in $subDirs) {
                $bpy = Join-Path (Join-Path (Join-Path $sd.FullName 'python') 'bin') 'python.exe'
                Add-Candidate -Exe $bpy -Source 'blender'
            }
        }
    }

    foreach ($cmdName in @('python', 'python3')) {
        $cmd = Get-Command $cmdName -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1
        if ($cmd -and $cmd.Source) {
            Add-Candidate -Exe $cmd.Source -Source 'global'
        }
    }

    return @($candidates)
}

function Resolve-VastCorePython {
    param(
        [string]$RepoRoot = '',
        [string[]]$RequireModules = @()
    )
    $root = Get-VastCoreRepoRoot -Override $RepoRoot
    $required = ConvertTo-VastCoreModuleList -Modules $RequireModules
    $candidates = Get-VastCorePythonCandidates -RepoRoot $root
    $checked = [System.Collections.Generic.List[object]]::new()
    $bestMissing = @($required)

    foreach ($c in $candidates) {
        $missing = Test-VastCorePythonModules -PythonExe $c.Exe -Modules $required
        $checked.Add([pscustomobject]@{
            Exe = $c.Exe
            Source = $c.Source
            Missing = @($missing)
        })
        if ($missing.Count -eq 0) {
            return [pscustomobject]@{
                Found = $true
                Exe = $c.Exe
                Source = $c.Source
                Missing = @()
                Checked = @($checked)
                Recovery = '.\scripts\bootstrap-env.ps1'
            }
        }
        if ($missing.Count -lt $bestMissing.Count) {
            $bestMissing = @($missing)
        }
    }

    return [pscustomobject]@{
        Found = $false
        Exe = $null
        Source = $null
        Missing = @($bestMissing)
        Checked = @($checked)
        Recovery = '.\scripts\bootstrap-env.ps1'
    }
}

function Assert-VastCorePython {
    param(
        [string]$RepoRoot = '',
        [string[]]$RequireModules = @()
    )
    $res = Resolve-VastCorePython -RepoRoot $RepoRoot -RequireModules $RequireModules
    if ($res.Found) {
        return $res.Exe
    }
    $missingText = if ($res.Missing.Count -gt 0) { $res.Missing -join ', ' } else { '(python executable not found)' }
    Write-Host "ERROR: No suitable Python environment found. Missing: $missingText" -ForegroundColor Red
    foreach ($entry in $res.Checked) {
        $m = if ($entry.Missing.Count -gt 0) { $entry.Missing -join ', ' } else { 'none' }
        Write-Host ("  checked [{0}] {1} (missing: {2})" -f $entry.Source, $entry.Exe, $m) -ForegroundColor Yellow
    }
    Write-Host "Recovery: run $($res.Recovery)" -ForegroundColor Yellow
    exit 2
}

function Resolve-VastCoreDotnet {
    param([int]$MinSdkMajor = 9)
    if ($env:VASTCORE_DISABLE_DOTNET -eq '1') {
        return [pscustomobject]@{
            Exe = $null
            HasSdk = $false
            SdkVersion = $null
            DotnetRoot = $null
            Source = 'disabled'
            HasRuntime = $false
        }
    }

    $candidates = [System.Collections.Generic.List[object]]::new()
    $seen = @{}

    function Add-DotnetCandidate {
        param([string]$Exe, [string]$Source)
        if ([string]::IsNullOrWhiteSpace($Exe)) { return }
        if (-not (Test-Path -LiteralPath $Exe -PathType Leaf)) { return }
        $full = [System.IO.Path]::GetFullPath($Exe)
        $key = $full.ToLowerInvariant()
        if ($seen.ContainsKey($key)) { return }
        $seen[$key] = $true
        $candidates.Add([pscustomobject]@{ Exe = $full; Source = $Source })
    }

    if (-not [string]::IsNullOrWhiteSpace($env:VASTCORE_DOTNET)) {
        Add-DotnetCandidate -Exe $env:VASTCORE_DOTNET -Source 'env'
    }
    $globalCmd = Get-Command dotnet -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1
    if ($globalCmd -and $globalCmd.Source) {
        Add-DotnetCandidate -Exe $globalCmd.Source -Source 'global'
    }
    if (-not [string]::IsNullOrWhiteSpace($env:DOTNET_ROOT)) {
        Add-DotnetCandidate -Exe (Join-Path $env:DOTNET_ROOT 'dotnet.exe') -Source 'dotnet-root'
    }
    if (-not [string]::IsNullOrWhiteSpace($HOME)) {
        Add-DotnetCandidate -Exe (Join-Path (Join-Path $HOME '.dotnet') 'dotnet.exe') -Source 'home-dotnet'
    }

    $fallbackRuntime = $null
    foreach ($c in $candidates) {
        $dir = Split-Path -Parent $c.Exe
        $sdks = @()
        try {
            $sdks = @(& $c.Exe --list-sdks 2>$null)
        }
        catch {
            $sdks = @()
        }
        $matchedSdk = $null
        foreach ($line in $sdks) {
            if ([string]$line -match '^(\d+)\.(\d+)\.(\S+)') {
                $major = [int]$Matches[1]
                if ($major -ge $MinSdkMajor) {
                    $matchedSdk = "$($Matches[1]).$($Matches[2]).$($Matches[3])"
                }
            }
        }
        if ($matchedSdk) {
            return [pscustomobject]@{
                Exe = $c.Exe
                HasSdk = $true
                SdkVersion = $matchedSdk
                DotnetRoot = $dir
                Source = $c.Source
                HasRuntime = $true
            }
        }
        if ($null -eq $fallbackRuntime) {
            $hasRt = $false
            try {
                $rts = @(& $c.Exe --list-runtimes 2>$null)
                $hasRt = ($rts.Count -gt 0)
            }
            catch {
                $hasRt = $false
            }
            $fallbackRuntime = [pscustomobject]@{
                Exe = $c.Exe
                HasSdk = $false
                SdkVersion = $null
                DotnetRoot = $dir
                Source = $c.Source
                HasRuntime = $hasRt
            }
        }
    }

    if ($null -ne $fallbackRuntime) {
        return $fallbackRuntime
    }
    return [pscustomobject]@{
        Exe = $null
        HasSdk = $false
        SdkVersion = $null
        DotnetRoot = $null
        Source = 'none'
        HasRuntime = $false
    }
}

if ($MyInvocation.InvocationName -ne '.') {
    $ErrorActionPreference = 'Stop'
    switch ($Action) {
        'python' {
            $res = Resolve-VastCorePython -RepoRoot $RepoRoot -RequireModules $RequireModules
            if ($Json) {
                $res | ConvertTo-Json -Depth 5
                if ($res.Found) { exit 0 } else { exit 2 }
            }
            if ($res.Found) {
                Write-Output $res.Exe
                exit 0
            }
            $null = Assert-VastCorePython -RepoRoot $RepoRoot -RequireModules $RequireModules
        }
        'dotnet' {
            $dn = Resolve-VastCoreDotnet -MinSdkMajor $MinSdkMajor
            if ($Json) {
                $dn | ConvertTo-Json -Depth 5
                if ($dn.HasSdk) { exit 0 } else { exit 2 }
            }
            if ($dn.HasSdk) {
                Write-Output $dn.Exe
                exit 0
            }
            Write-Host "ERROR: No .NET SDK >= $MinSdkMajor found (source=$($dn.Source))." -ForegroundColor Red
            exit 2
        }
        'check' {
            $pyRes = Resolve-VastCorePython -RepoRoot $RepoRoot -RequireModules $RequireModules
            $dnRes = Resolve-VastCoreDotnet -MinSdkMajor $MinSdkMajor
            if ($Json) {
                [pscustomobject]@{
                    python = $pyRes
                    dotnet = $dnRes
                } | ConvertTo-Json -Depth 6
                if ($pyRes.Found) { exit 0 } else { exit 2 }
            }
            if ($pyRes.Found) {
                Write-Host ("Python OK [{0}]: {1}" -f $pyRes.Source, $pyRes.Exe) -ForegroundColor Green
            }
            else {
                Write-Host ("Python MISSING ({0}). Recovery: {1}" -f ($pyRes.Missing -join ', '), $pyRes.Recovery) -ForegroundColor Red
            }
            if ($dnRes.HasSdk) {
                Write-Host ("Dotnet SDK OK [{0}]: {1} ({2})" -f $dnRes.Source, $dnRes.Exe, $dnRes.SdkVersion) -ForegroundColor Green
            }
            elseif ($dnRes.HasRuntime) {
                Write-Host ("Dotnet Runtime only [{0}]: {1} (no SDK >= {2}; Python fallback available)" -f $dnRes.Source, $dnRes.Exe, $MinSdkMajor) -ForegroundColor Yellow
            }
            else {
                Write-Host ("Dotnet unavailable (source={0}; Python fallback available)" -f $dnRes.Source) -ForegroundColor Yellow
            }
            if ($pyRes.Found) { exit 0 } else { exit 2 }
        }
    }
}
