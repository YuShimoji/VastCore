[CmdletBinding()]
param(
    [string]$StatePath = 'docs/runtime-state.md',
    [string]$ExpectedBranch = ''
)

$ErrorActionPreference = 'Stop'
$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$errors = [System.Collections.Generic.List[string]]::new()
$strictUtf8 = [System.Text.UTF8Encoding]::new($false, $true)
$commonMojibakeChars = @(
    [char]0x7E3A,
    [char]0x7E67,
    [char]0x8B41,
    [char]0x873F,
    [char]0x8B07
)

function Add-StateError {
    param([string]$Message)
    $errors.Add($Message)
}

function Read-StrictUtf8 {
    param([string]$RelativePath)

    $fullPath = Join-Path $repoRoot $RelativePath
    if (-not (Test-Path -LiteralPath $fullPath -PathType Leaf)) {
        Add-StateError "Missing canonical file: $RelativePath"
        return ''
    }

    try {
        return $strictUtf8.GetString([System.IO.File]::ReadAllBytes($fullPath))
    }
    catch {
        Add-StateError "File is not valid UTF-8: $RelativePath ($($_.Exception.Message))"
        return ''
    }
}

# Repo-relative markdown links must resolve. URLs, other schemes (codex:, recordinator:) and
# machine-local absolute paths (D:/AI-Runs/...) are outside the repository and are not checked.
function Test-RelativeLinks {
    param([string]$RelativePath, [string]$Text)

    $directory = Split-Path -Parent (Join-Path $repoRoot $RelativePath)
    $seen = @{}
    foreach ($match in [regex]::Matches($Text, '\]\(\s*<?([^)>\s]+)>?[^)]*\)')) {
        $target = $match.Groups[1].Value
        if ($seen.ContainsKey($target)) { continue }
        $seen[$target] = $true
        if ($target -match '^[a-zA-Z][a-zA-Z0-9+.-]*:' -or $target.StartsWith('#') -or $target.StartsWith('/')) { continue }
        $filePart = [Uri]::UnescapeDataString(($target -split '#', 2)[0])
        if (-not $filePart) { continue }
        if (-not (Test-Path -LiteralPath (Join-Path $directory $filePart))) {
            Add-StateError "Dead link in ${RelativePath}: $target"
        }
    }
}

$canonicalPaths = @(
    'AGENTS.md',
    'CONTINUATION.md',
    'docs/REPO_LOCAL_RULES.md',
    'docs/runtime-state.md',
    'docs/INVARIANTS.md',
    'docs/USER_REQUEST_LEDGER.md',
    'docs/OPERATOR_WORKFLOW.md',
    'docs/INTERACTION_NOTES.md',
    'docs/project-context.md',
    'docs/ai/CORE_RULESET.md',
    'docs/ai/DECISION_GATES.md',
    'docs/ai/STATUS_AND_HANDOFF.md',
    'docs/ai/WORKFLOWS_AND_PHASES.md'
)

foreach ($path in $canonicalPaths) {
    $text = Read-StrictUtf8 $path
    $hasCommonMojibake = $commonMojibakeChars | Where-Object { $text.Contains($_) }
    if ($text.Contains([char]0xFFFD) -or $hasCommonMojibake) {
        Add-StateError "Possible mojibake in canonical file: $path"
    }
    Test-RelativeLinks -RelativePath $path -Text $text
}

# CONTINUATION.md at the repository root is the restart entry (current position, pending decisions,
# next step). The authoring hook checks the same contract only inside one agent's sessions; checking
# it here makes every agent and CI agree: the six headings in this order, 150 lines, 32 KB.
$continuationHeadings = @('目標と完成条件', '現在地', '判断待ち', '次の一手', 'ブロッカー', '引き継ぎ')
$continuation = (Read-StrictUtf8 'CONTINUATION.md').TrimStart([char]0xFEFF)
if ($continuation) {
    $continuationLines = ($continuation -replace '\r?\n$', '') -split '\r?\n'
    if ($continuationLines.Count -gt 150) {
        Add-StateError "CONTINUATION.md has $($continuationLines.Count) lines, over the 150-line limit."
    }
    $continuationBytes = [System.Text.Encoding]::UTF8.GetByteCount($continuation)
    if ($continuationBytes -gt 32768) {
        Add-StateError "CONTINUATION.md is $continuationBytes bytes, over the 32768-byte limit."
    }
    $next = 0
    foreach ($line in $continuationLines) {
        if ($next -lt $continuationHeadings.Count -and $line.StartsWith("## $($continuationHeadings[$next])")) { $next++ }
    }
    if ($next -lt $continuationHeadings.Count) {
        Add-StateError "CONTINUATION.md is missing heading '## $($continuationHeadings[$next])' or has it out of order."
    }
}

$state = Read-StrictUtf8 $StatePath
foreach ($heading in @('# VastCore Runtime State', '## Current Position', '## Current Trust Assessment', '## Next Action')) {
    if (-not $state.Contains($heading)) {
        Add-StateError "runtime-state is missing required heading: $heading"
    }
}

$dateMatch = [regex]::Match($state, '(?m)^Last Updated:\s*(\d{4}-\d{2}-\d{2})\s*$')
if (-not $dateMatch.Success) {
    Add-StateError 'runtime-state must contain Last Updated: YYYY-MM-DD.'
}
else {
    $updated = [DateTime]::MinValue
    if (-not [DateTime]::TryParseExact(
            $dateMatch.Groups[1].Value,
            'yyyy-MM-dd',
            [Globalization.CultureInfo]::InvariantCulture,
            [Globalization.DateTimeStyles]::None,
            [ref]$updated)) {
        Add-StateError "Invalid Last Updated date: $($dateMatch.Groups[1].Value)"
    }
    elseif ($updated.Date -gt [DateTime]::UtcNow.Date.AddDays(1)) {
        Add-StateError "Last Updated is unexpectedly in the future: $($updated.ToString('yyyy-MM-dd'))"
    }
}

$branchMatch = [regex]::Match($state, '(?m)^\|\s*Branch\s*\|\s*`([^`]+)`\s*\|')
if (-not $branchMatch.Success) {
    Add-StateError 'runtime-state Current Position must contain a Branch table row.'
}
elseif ($ExpectedBranch -and $branchMatch.Groups[1].Value -ne $ExpectedBranch) {
    Add-StateError "runtime-state branch '$($branchMatch.Groups[1].Value)' does not match '$ExpectedBranch'."
}

$artifactMatch = [regex]::Match($state, '(?m)^\|\s*Active artifact\s*\|\s*`([^`]+)`\s*\|')
if (-not $artifactMatch.Success) {
    Add-StateError 'runtime-state Current Position must contain an Active artifact table row.'
}
else {
    $artifact = $artifactMatch.Groups[1].Value.Replace('/', [IO.Path]::DirectorySeparatorChar)
    if (-not (Test-Path -LiteralPath (Join-Path $repoRoot $artifact) -PathType Leaf)) {
        Add-StateError "Active artifact does not exist: $($artifactMatch.Groups[1].Value)"
    }
}

foreach ($field in @('Project', 'Current bottleneck', 'Change relation')) {
    if ($state -notmatch "(?m)^\|\s*$([regex]::Escape($field))\s*\|") {
        Add-StateError "runtime-state Current Position is missing table field: $field"
    }
}

# Document size limits (see AGENTS.md). Move old lines verbatim to docs/archive/ before adding when over.
$sizeLimits = @(
    @{ Pattern = 'docs/runtime-state.md'; MaxBytes = 24KB; MaxLines = 100 },
    @{ Pattern = 'docs/02_design/*.md'; MaxBytes = 40KB; MaxLines = 0 }
)
foreach ($limit in $sizeLimits) {
    foreach ($file in Get-ChildItem -Path (Join-Path $repoRoot $limit.Pattern) -File -ErrorAction SilentlyContinue) {
        $relative = $file.FullName.Substring($repoRoot.Length).TrimStart('\', '/').Replace('\', '/')
        if ($file.Length -gt $limit.MaxBytes) {
            Add-StateError "$relative is $($file.Length) bytes, over the $($limit.MaxBytes)-byte limit. Move old lines verbatim to docs/archive/ before adding."
        }
        if ($limit.MaxLines -gt 0) {
            $lines = [IO.File]::ReadAllLines($file.FullName).Count
            if ($lines -gt $limit.MaxLines) {
                Add-StateError "$relative has $lines lines, over the $($limit.MaxLines)-line limit."
            }
        }
    }
}

# Cross-platform guard for environment-readiness.json schema drift (prevents build-work-hub.py --summary crashes)
$readinessRel = 'docs/02_design/environment-readiness.json'
$readinessRaw = Read-StrictUtf8 $readinessRel
if ($readinessRaw) {
    try {
        $readiness = $readinessRaw | ConvertFrom-Json
        $allowedQuality = @('unassessed', 'below_target', 'meets_target')
        foreach ($b in @($readiness.biomes)) {
            foreach ($cat in @('objects', 'textures', 'shaders')) {
                $qs = [string]$b.parts.$cat.quality.status
                if ($allowedQuality -notcontains $qs) {
                    Add-StateError "$readinessRel biome '$($b.id)' parts.$cat.quality.status invalid '$qs' (allowed: $($allowedQuality -join ', '))."
                }
            }
        }
        foreach ($sc in @($readiness.sharedComponents)) {
            $qs = [string]$sc.quality.status
            if ($allowedQuality -notcontains $qs) {
                Add-StateError "$readinessRel sharedComponent '$($sc.id)' quality.status invalid '$qs' (allowed: $($allowedQuality -join ', '))."
            }
        }
    }
    catch {
        Add-StateError "$readinessRel is not valid JSON: $($_.Exception.Message)"
    }
}

if ($errors.Count -gt 0) {
    $errors | ForEach-Object { Write-Host "ERROR: $_" -ForegroundColor Red }
    throw "Project state validation failed with $($errors.Count) error(s)."
}

$reportedBranch = $branchMatch.Groups[1].Value
$reportedDate = $dateMatch.Groups[1].Value
Write-Host "Project state OK: branch=$reportedBranch updated=$reportedDate artifact=$($artifactMatch.Groups[1].Value)"
