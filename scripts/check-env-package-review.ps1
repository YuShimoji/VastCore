[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [string]$ReviewDir,

    [string]$ManifestName = 'package-review.json',

    [switch]$RequireGroundEvidence,

    [switch]$RequirePartsGate,

    [switch]$RequireSpatialTechGate,

    # Runs scripts/env_package_code_audit.py on the review folder's final image, the shared environment code and
    # every layout.json; its ERROR findings fail this check (one-off `new Mesh` builders, URP/Unlit photo backdrops,
    # missing Forward+ cluster keyword, neon fringes, flat turf slopes, scaleXYZ beyond 1.35x).
    [switch]$RequireCodeAndVisualAudit,

    # Opt-out only for legacy historical review manifests predating 2026-12-01.
    [switch]$SkipCodeAndVisualAudit,

    # Code to audit instead of the shared environment rig (paths relative to the repository root).
    [string[]]$AuditCode = @()
)

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'tool-env.ps1')
$errors = [System.Collections.Generic.List[string]]::new()
$warnings = [System.Collections.Generic.List[string]]::new()

function Add-Err([string]$msg) { $errors.Add($msg) }
function Add-Warn([string]$msg) { $warnings.Add($msg) }

function Get-ReviewFile([string]$path) {
    if ([string]::IsNullOrWhiteSpace($path)) { return }

    $resolved = if ([System.IO.Path]::IsPathRooted($path)) { $path } else { Join-Path $ReviewDir $path }
    if (Test-Path -LiteralPath $resolved -PathType Leaf) {
        Get-Item -LiteralPath $resolved
    }
}

function Get-EvidenceImageHash([string]$field, [string]$path) {
    $file = Get-ReviewFile $path
    if (-not $file -or $file.Length -eq 0 -or $file.Extension -notin @('.png', '.jpg', '.jpeg', '.webp')) {
        Add-Err "$field must point to a nonempty PNG, JPEG, or WebP image: $path"
        return
    }

    (Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash
}

if (-not (Test-Path -LiteralPath $ReviewDir -PathType Container)) {
    throw "ReviewDir not found: $ReviewDir"
}

$manifestPath = Join-Path $ReviewDir $ManifestName
if (-not (Test-Path -LiteralPath $manifestPath -PathType Leaf)) {
    throw "Missing manifest: $manifestPath (see docs/02_design/ENVIRONMENT_PRODUCTION_PIPELINE.md §5)"
}

try {
    $raw = [System.IO.File]::ReadAllText($manifestPath, [System.Text.UTF8Encoding]::new($false, $true))
    $m = $raw | ConvertFrom-Json
}
catch {
    throw "Failed to parse UTF-8 JSON manifest ($manifestPath): $($_.Exception.Message)"
}

foreach ($field in @('packageId', 'specPath', 'entryMenu', 'targetConceptImage', 'unityBeforeImage', 'unityAfterImage', 'stopReason')) {
    if (-not $m.PSObject.Properties[$field] -or [string]::IsNullOrWhiteSpace([string]$m.$field)) {
        Add-Err "Missing or empty required string field: $field"
    }
}

$gate = Join-Path $PSScriptRoot 'review_gate.py'
$gateArgs = @($manifestPath)
if ($ManifestName -ne 'package-review.json' -and (Test-Path (Join-Path $ReviewDir 'package-review.json'))) {
    $canonical = Get-Content -Raw -Encoding utf8 (Join-Path $ReviewDir 'package-review.json') | ConvertFrom-Json
    if ($canonical.reviewCase -or $canonical.reviewRequired) { Add-Err 'Review case requires the canonical manifest.' }
}
$gatePython = Assert-VastCorePython -RepoRoot (Split-Path -Parent $PSScriptRoot) -RequireModules @('pillow')
$previousGateEncoding = $env:PYTHONIOENCODING
$env:PYTHONIOENCODING = 'utf-8'
try {
    & $gatePython $gate @gateArgs
    $gateExit = $LASTEXITCODE
}
finally {
    $env:PYTHONIOENCODING = $previousGateEncoding
}
if ($gateExit -ne 0) { Add-Err 'Issue review is incomplete. See the development action above.' }

$strictGround = $RequireGroundEvidence -or $m.PSObject.Properties['groundEvidence']
$imageFields = @('targetConceptImage', 'unityBeforeImage', 'unityAfterImage')
$beforeHash = $null
if ($strictGround) {
    $imageHashMap = @{}
    foreach ($field in $imageFields) {
        $h = Get-EvidenceImageHash $field $m.$field
        if ($h) { $imageHashMap[$field] = $h }
    }
    $beforeHash = $imageHashMap['unityBeforeImage']
    $imageHashes = @($imageHashMap.Values)
    if ($imageHashes.Count -ne @($imageHashes | Sort-Object -Unique).Count) {
        Add-Err 'Concept, baseline Unity, and final Unity comparisons must use different image files by content.'
    }
}
else {
    foreach ($field in $imageFields) {
        if (-not [string]::IsNullOrWhiteSpace([string]$m.$field) -and -not (Get-ReviewFile $m.$field)) {
            Add-Err "Image file does not exist for ${field}: $($m.$field)"
        }
    }
}

$refs = @($m.references)
if ($refs.Count -eq 0) {
    Add-Err "references must contain at least 1 sourced reference entry."
}
else {
    for ($i = 0; $i -lt $refs.Count; $i++) {
        if ([string]::IsNullOrWhiteSpace([string]$refs[$i].source)) {
            Add-Err "references[$i] is missing source URL/citation."
        }
    }
}

$reused = @($m.reusedAssets)
if ($reused.Count -eq 0) {
    Add-Err "reusedAssets must not be empty. Check existing shared assets/shaders/FBX first (DS-015 §2)."
}
else {
    for ($i = 0; $i -lt $reused.Count; $i++) {
        if ([string]::IsNullOrWhiteSpace([string]$reused[$i].path) -or [string]::IsNullOrWhiteSpace([string]$reused[$i].role)) {
            Add-Err "reusedAssets[$i] must specify both path and role."
        }
    }
}

$rmap = @($m.realizationMap)
if ($rmap.Count -eq 0) {
    Add-Err "realizationMap must not be empty (DS-015 §3)."
}
else {
    $rangesSeen = @{}
    for ($i = 0; $i -lt $rmap.Count; $i++) {
        $entry = $rmap[$i]
        $range = ([string]$entry.range).ToLowerInvariant()
        if ($range) { $rangesSeen[$range] = $true }
        if ([string]::IsNullOrWhiteSpace([string]$entry.element) -or [string]::IsNullOrWhiteSpace([string]$entry.method)) {
            Add-Err "realizationMap[$i] must specify element and method."
        }
        if ($strictGround -and $range -in @('mid', 'near')) {
            if ($entry.primitiveFallback -isnot [bool] -or $entry.primitiveFallback) {
                Add-Err "realizationMap[$i] must set primitiveFallback to false for final $range visuals (DS-015 §3.2)."
            }
            $mText = ([string]$entry.method).ToLowerInvariant()
            if ($mText -match '\b(albedo[- ]only|lambert[- ]only|vertex[- ]colou?r[- ]only|unlit)\b' -or $mText -match '単色メッシュ|アルベドのみ|法線なし') {
                Add-Err "realizationMap[$i] ($range) uses non-PBR/single-channel method '$($entry.method)'. Wire full PBR (Albedo+NormalGL+Roughness+AO) without waiting for user instruction (DS-016 §4.1)."
            }
        }
        elseif ($entry.primitiveFallback -eq $true -and [string]::IsNullOrWhiteSpace([string]$entry.fallbackReason)) {
            Add-Err "realizationMap[$i] uses primitiveFallback=true without fallbackReason (primitive/vertex-color final look is prohibited by DS-015 §3.2)."
        }
    }
    foreach ($reqRange in @('far', 'mid', 'near')) {
        if (-not $rangesSeen.ContainsKey($reqRange)) {
            Add-Err "realizationMap is missing distance band: $reqRange"
        }
    }
}

$allowedStops = @('converged', 'converged_round1', 'standalone_unaccepted', 'escalated_boundary', 'escalated_direction', 'escalated_after_pivot')
$stopReason = [string]$m.stopReason
if ($stopReason -and ($allowedStops -notcontains $stopReason)) {
    Add-Err "Invalid stopReason '$stopReason'. Allowed: $($allowedStops -join ', ')"
}

$iters = @($m.iterations)
$gaps = @($m.remainingGaps)
if ($iters.Count -eq 0) {
    Add-Err "iterations must contain at least 1 recorded diagnosis/action round."
}
elseif ($iters.Count -lt 2) {
    if ($strictGround -or -not ($stopReason -eq 'converged_round1' -and $gaps.Count -eq 0)) {
        Add-Err "Only $($iters.Count) iteration(s) recorded with remainingGaps=$($gaps.Count) and stopReason='$stopReason'. Complete at least 2 autonomous rounds before returning (DS-015 §4)."
    }
}

if ($strictGround -and $stopReason -eq 'converged_round1') {
    Add-Err "stopReason='converged_round1' is for historical reviews. Record the result after at least two rounds."
}

$hasPivot = $false
$rejectedRounds = 0
$roundHashes = @{}
for ($i = 0; $i -lt $iters.Count; $i++) {
    $it = $iters[$i]
    $round = $i + 1
    if ([string]::IsNullOrWhiteSpace([string]$it.diagnosis) -or [string]::IsNullOrWhiteSpace([string]$it.action)) {
        Add-Err "iterations[$i] must specify diagnosis and action."
    }
    if ($it.structuralPivot -eq $true) { $hasPivot = $true }

    if ($it.PSObject.Properties['kept'] -and ($it.kept -is [bool]) -and (-not $it.kept)) {
        $rejectedRounds++
        if ([string]::IsNullOrWhiteSpace([string]$it.rejectReason)) {
            Add-Err "iterations[$i] was not kept but has no rejectReason. Record it and add a row to DS-015 4.4."
        }
    }

    if ($strictGround) {
        if ([string]$it.round -ne [string]$round) {
            Add-Err "iterations[$i].round must be $round."
        }

        # DS-015 3.4 / 4.4: every round says whether its change was kept; a reverted change says why,
        # so the next package does not repeat it.
        if ($it.kept -isnot [bool]) {
            Add-Err "iterations[$i].kept must be true or false (DS-015 3.4)."
        }
    }

    if ($strictGround -or -not [string]::IsNullOrWhiteSpace([string]$it.evidenceImage)) {
        $hash = Get-EvidenceImageHash "iterations[$i].evidenceImage" $it.evidenceImage
        if ($hash) {
            if ($beforeHash -and $hash -eq $beforeHash) {
                Add-Err "Round $round repeats unityBeforeImage without visual change."
            }
            if ($roundHashes.ContainsKey($hash)) {
                Add-Err "Round $round repeats the evidence image from round $($roundHashes[$hash])."
            }
            else {
                $roundHashes[$hash] = $round
            }
        }
    }
}

if ($stopReason -eq 'escalated_after_pivot' -and -not $hasPivot) {
    Add-Err "stopReason='escalated_after_pivot' requires at least one iteration with structuralPivot=true."
}
if ($rejectedRounds -ge 2 -and -not $hasPivot) {
    Add-Err "Found $rejectedRounds rejected round(s) (kept=false) without any structuralPivot=true. After two failed adjustments, rebuild the underlying assets or switch rendering method (DS-015 §4.1)."
}

if ($strictGround) {
    $ground = $m.groundEvidence
    if ($null -eq $ground) {
        Add-Err 'groundEvidence object is required when -RequireGroundEvidence is set.'
    }
    else {
        foreach ($field in @('conceptSource', 'captureConditions', 'candidateRevision')) {
            if ([string]::IsNullOrWhiteSpace([string]$ground.$field)) {
                Add-Err "groundEvidence.$field is required."
            }
        }

        $play = Get-ReviewFile $ground.playEvidence
        if (-not $play -or $play.Length -eq 0) {
            Add-Err 'groundEvidence.playEvidence must point to a nonempty recording, screenshot, or log of the intended action.'
        }

        # Ground cover is a 2D lower bound against bare ground (DS-015 3.3), not a substitute for
        # eye-level 3D volume, silhouette height, or asset density.
        $cover = $ground.coverage
        if ($null -eq $cover -or [string]::IsNullOrWhiteSpace([string]$cover.method)) {
            Add-Err 'groundEvidence.coverage.method is required (for example RegionMapPreview --ground-cover).'
        }
        else {
            $bands = @($cover.bands)
            foreach ($required in @('near', 'mid')) {
                if (-not ($bands | Where-Object { $_.band -eq $required })) {
                    Add-Err "groundEvidence.coverage.bands needs a '$required' entry."
                }
            }
            foreach ($b in $bands) {
                $target = [double]$b.target
                $measured = [double]$b.measured
                if ($target -le 0 -or $target -gt 1 -or $measured -lt 0 -or $measured -gt 1) {
                    Add-Err "groundEvidence.coverage band '$($b.band)' needs target and measured as fractions between 0 and 1."
                }
                elseif ($measured -lt $target -and [string]::IsNullOrWhiteSpace([string]$b.belowTargetReason)) {
                    Add-Err "groundEvidence.coverage band '$($b.band)' covers $measured of the ground, below its target $target, without belowTargetReason."
                }
            }
        }

        $axisHashes = @{}
        foreach ($axis in @('terrain', 'material', 'props')) {
            $entry = $ground.$axis
            if ([string]::IsNullOrWhiteSpace([string]$entry.finding)) {
                Add-Err "groundEvidence.$axis.finding must describe an observed result."
            }
            $ah = Get-EvidenceImageHash "groundEvidence.$axis.comparisonImage" $entry.comparisonImage
            if ($ah) {
                if ($axisHashes.ContainsKey($ah)) {
                    Add-Err "groundEvidence.$axis.comparisonImage repeats groundEvidence.$($axisHashes[$ah]).comparisonImage."
                }
                else {
                    $axisHashes[$ah] = $axis
                }
            }
        }
    }
}

if ($m.metrics -and ($null -eq $m.metrics.gpuMs) -and [string]::IsNullOrWhiteSpace([string]$m.metrics.gpuBudgetNote)) {
    Add-Warn "metrics.gpuMs is null and gpuBudgetNote is empty; record GPU cost or note why it is unmeasured."
}

function Add-GateIssue([string]$msg) {
    if ($RequirePartsGate) { Add-Err $msg } else { Add-Warn $msg }
}

# Parts readiness gate (objects / textures / shaders)
$allowedPartCats = @('objects', 'textures', 'shaders')
$allowedPartStatus = @('reused', 'extracted_shared', 'built_first', 'delegated', 'not_needed')
$partsList = if ($m.PSObject.Properties['partsReadiness'] -and $null -ne $m.partsReadiness) { @($m.partsReadiness) } else { @() }
if ($partsList.Count -eq 0) {
    Add-GateIssue 'partsReadiness is missing or empty; record objects, textures, and shaders readiness (DS-015 §2.0).'
}
else {
    $catsSeen = @{}
    for ($i = 0; $i -lt $partsList.Count; $i++) {
        $pr = $partsList[$i]
        $cat = ([string]$pr.category).ToLowerInvariant()
        if ($allowedPartCats -notcontains $cat) {
            Add-Err "partsReadiness[$i].category must be one of: $($allowedPartCats -join ', ')"
        }
        else {
            $catsSeen[$cat] = $true
        }
        $pst = [string]$pr.status
        if ($allowedPartStatus -notcontains $pst) {
            Add-Err "partsReadiness[$i].status must be one of: $($allowedPartStatus -join ', ')"
        }
        if ([string]::IsNullOrWhiteSpace([string]$pr.name) -or [string]::IsNullOrWhiteSpace([string]$pr.source)) {
            Add-Err "partsReadiness[$i] must specify name and source."
        }
        if ($pst -eq 'delegated' -and [string]::IsNullOrWhiteSpace([string]$pr.delegateTarget) -and [string]::IsNullOrWhiteSpace([string]$pr.packetPath)) {
            Add-Err "partsReadiness[$i] has status='delegated' without delegateTarget or packetPath."
        }
    }
    foreach ($reqCat in $allowedPartCats) {
        if (-not $catsSeen.ContainsKey($reqCat)) {
            Add-Err "partsReadiness is missing category: $reqCat"
        }
    }
}

# DS-016 Spatial Rendering Tech & Proactive Proposal Gate
$allowedSpatialTech = @(
    'T1-PBR', 'T2-DETAIL', 'T3-SPECAA',
    'T4-POM', 'T5-SILHOUETTE',
    'T6-TRIPLANAR', 'T7-HEIGHTBLEND', 'T8-DECAL', 'T9-WEATHERING', 'T10-RVTSKIRT',
    'T11-BOUNCE', 'T12-SSS', 'T13-VOLUMETRIC', 'T14-INTERIOR',
    'T15-TRIMPROC', 'T16-STREAMING'
)
function Add-TechGateIssue([string]$msg) {
    if ($RequireSpatialTechGate) { Add-Err $msg }
    elseif ($RequirePartsGate) { Add-Warn $msg }
}

$hasSpatialProp = $m.PSObject.Properties['spatialTech'] -and $null -ne $m.spatialTech
$spatialTechList = if ($hasSpatialProp) { @($m.spatialTech | ForEach-Object { ([string]$_).Trim() } | Where-Object { $_ }) } else { @() }
if ($spatialTechList.Count -eq 0) {
    Add-TechGateIssue 'spatialTech is missing or empty; record applied DS-016 3D techniques starting with T1-PBR (docs/02_design/SPATIAL_RENDERING_TECH_SPEC.md).'
}
else {
    foreach ($tid in $spatialTechList) {
        if ($allowedSpatialTech -notcontains $tid) {
            Add-Err "spatialTech contains unknown DS-016 ID '$tid'. Allowed: $($allowedSpatialTech -join ', ')"
        }
    }
    if ($spatialTechList -notcontains 'T1-PBR') {
        Add-Err "spatialTech must include 'T1-PBR' (full Albedo+NormalGL+Roughness+AO PBR baseline without waiting for user instruction, DS-016 §4.1)."
    }
    if ($spatialTechList.Count -lt 2) {
        Add-TechGateIssue "spatialTech has only 1 entry ($($spatialTechList -join ', ')); combine T1-PBR with at least one spatial depth/blending/lighting technique from DS-016 (e.g. T4-POM, T6-TRIPLANAR, T7-HEIGHTBLEND, T9-WEATHERING, T11-BOUNCE)."
    }
}

$hasProposalsProp = $m.PSObject.Properties['proactiveTechProposals'] -and $null -ne $m.proactiveTechProposals
$techProposals = if ($hasProposalsProp) { @($m.proactiveTechProposals) } else { @() }
if ($techProposals.Count -eq 0) {
    Add-TechGateIssue 'proactiveTechProposals is missing or empty; propose 1-2 high-leverage 3D techniques beyond the user phrasing (DS-016 §4.3).'
}
else {
    for ($i = 0; $i -lt $techProposals.Count; $i++) {
        $tp = $techProposals[$i]
        foreach ($tf in @('techId', 'target', 'benefit', 'cost')) {
            if ([string]::IsNullOrWhiteSpace([string]$tp.$tf)) {
                Add-Err "proactiveTechProposals[$i] is missing required field: $tf"
            }
        }
        $tpid = ([string]$tp.techId).Trim()
        if ($tpid -and ($allowedSpatialTech -notcontains $tpid)) {
            Add-Err "proactiveTechProposals[$i].techId '$tpid' is not a valid DS-016 ID."
        }
    }
}

# DS-016 §4.4: Round 0 preflight, machine-computed image metrics, knowledge loopback (2026-11-30).
# Cumulonimbus Round 1-2 kept the split-box structure and was returned with hand-picked p50/p99;
# recomputed, the flat Round 1 was as far from the target as the baseline (gap 0.184 vs 0.183).
$r0 = if ($m.PSObject.Properties['round0Preflight']) { $m.round0Preflight } else { $null }
if ($null -eq $r0) {
    Add-TechGateIssue 'round0Preflight is missing; run python scripts/env_look_preflight.py round0 <review_dir> before Round 1 (DS-016 §4.4).'
}
else {
    $ceiling = @()
    foreach ($k in @('geometry', 'shaderWiring', 'postProcess', 'quantAnchor')) {
        $e = $r0.$k
        $st = if ($e) { [string]$e.status } else { '' }
        if (@('ok', 'ceiling', 'not_applicable') -notcontains $st) {
            Add-TechGateIssue "round0Preflight.$k.status is '$st'; decide ok / ceiling / not_applicable with a one-line note (DS-016 §4.4)."
        }
        elseif ([string]::IsNullOrWhiteSpace([string]$e.note)) {
            Add-TechGateIssue "round0Preflight.$k.note is empty; state the evidence in one line."
        }
        # 2026-11-30 AlpineRiver: all three were written 'ok' without looking, over clay-like rocks and flat grass.
        if ($k -ne 'quantAnchor' -and @('ok', 'ceiling') -contains $st) {
            $ev = Get-ReviewFile ([string]$e.evidenceImage)
            if (-not $ev -or $ev.Length -eq 0 -or $ev.Extension -notin @('.png', '.jpg', '.jpeg', '.webp')) {
                Add-TechGateIssue "round0Preflight.$k.evidenceImage must point to the capture the '$st' judgement was read from (geometry: clay/unlit view, shaderWiring: material-only view without props, postProcess: post on/off)."
            }
        }
        if ($st -eq 'ceiling') { $ceiling += $k }
    }
    if ($ceiling.Count -gt 0 -and $iters.Count -gt 0 -and $iters[0].structuralPivot -ne $true) {
        Add-TechGateIssue "round0Preflight found a structural ceiling ($($ceiling -join ', ')) but iterations[0].structuralPivot is not true; start Round 1 with the rebuild instead of number tweaks."
    }
}

$qb = if ($m.PSObject.Properties['qualityBaseline']) { $m.qualityBaseline } else { $null }
$im = if ($m.PSObject.Properties['imageMetrics']) { $m.imageMetrics } else { $null }
if ($null -eq $im -or [string]$im.generator -ne 'scripts/env_look_preflight.py') {
    Add-TechGateIssue 'imageMetrics is missing or not machine-generated; run python scripts/build-env-review-page.py <review_dir> (or scripts/env_look_preflight.py metrics).'
}
elseif ([int]$im.version -lt 2 -or $null -eq $im.detailGap) {
    Add-TechGateIssue 'imageMetrics is version 1 (tone gap only, which exposure alone can lower); regenerate with scripts/build-env-review-page.py to add detailGap.'
}
else {
    foreach ($pair in @(@('target', 'targetConceptImage'), @('before', 'unityBeforeImage'), @('after', 'unityAfterImage'))) {
        $entry = $im.images.($pair[0])
        $file = Get-ReviewFile ([string]$m.($pair[1]))
        if ($null -eq $entry) {
            if ($pair[0] -ne 'before') { Add-TechGateIssue "imageMetrics.images.$($pair[0]) is missing; regenerate the metrics." }
            continue
        }
        if ($file -and (Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash -ne [string]$entry.sha256) {
            Add-TechGateIssue "imageMetrics.images.$($pair[0]) does not match the current $($pair[1]) (image changed or value edited by hand); regenerate with scripts/build-env-review-page.py."
        }
    }
    $verdict = [string]$im.verdict
    $worstText = (@($im.detailWorst) + @($im.worst) | ForEach-Object { "$($_.label) $($_.value)/$($_.target) $($_.note)" }) -join '; '
    # A goal may not be called achieved while the same picture measures worse, or while a region is plainly off.
    $praised = @(@($m.goals) | Where-Object { $_ -and [string]$_.status -match '^(達成|大幅改善|achieved|done)' })
    if ($verdict -ne 'not_comparable' -and -not $im.PSObject.Properties['regionGap']) {
        Add-TechGateIssue 'imageMetrics.regionGap is missing; regenerate with scripts/env_look_preflight.py metrics.'
    }
    elseif ($verdict -ne 'not_comparable') {
        $far = @($im.regionGap.after.far | Where-Object { $_ })
        $farText = ($far | ForEach-Object { "$($_.cell) dE$($_.deltaE) black$($_.crushed)" }) -join ', '
        if ($far.Count -gt 0 -and $qb -and [string]$qb.verdict -eq 'not_below') {
            Add-TechGateIssue "qualityBaseline.verdict is not_below while $($far.Count) region(s) miss the target: $farText"
        }
        if ($praised.Count -gt 0 -and $null -ne $im.detailImprovement -and [double]$im.detailImprovement -lt 0) {
            Add-TechGateIssue "$($praised.Count) goal(s) are reported as achieved or much improved, but the detail gap got worse ($($im.detailGap.before) -> $($im.detailGap.after))."
        }
        if ($far.Count -gt 0) { Add-Warn "regions off the target, fix these first: $farText" }
    }
    if ($verdict -eq 'not_comparable') {
        Add-TechGateIssue 'targetConceptImage is a diagram or explanatory figure, not a painted view from the review camera; paint the target first (DS-015 §3).'
    }
    elseif ($stopReason -eq 'converged' -and $verdict -eq 'far') {
        Add-TechGateIssue "stopReason='converged' while imageMetrics.verdict='far' (detail gap $($im.detailGap.after), tone gap $($im.gap.after)): $worstText"
    }
    elseif ($stopReason -eq 'converged' -and $verdict -eq 'partial') {
        Add-Warn "imageMetrics.verdict='partial' (detail gap $($im.detailGap.after), tone gap $($im.gap.after)); record these as remaining gaps rather than 'none': $worstText"
    }
    if ($im.pivotRecommended -eq $true) {
        Add-Warn "imageMetrics.pivotRecommended: the gap stays far and the detail gap improved under 30%; change the structure in the next round (DS-015 §4.1): $worstText"
    }
    if ($im.toneOnlyGain -eq $true) {
        Add-Warn "imageMetrics.toneOnlyGain: the tone gap fell $($im.improvement) but the detail gap only $($im.detailImprovement); the gain is exposure/saturation, not structure. Do not report it as convergence."
    }
}

# Side-by-side with existing packages (2026-11-30): AlpineRiver had the smallest tone gap of all
# packages and was still judged far below them. Target-relative numbers cannot rank packages.
if ($null -eq $qb) {
    Add-TechGateIssue 'qualityBaseline is missing; run python scripts/env_look_preflight.py baseline <review_dir>, look at the sheet next to the existing packages, and record the verdict.'
}
else {
    $sheet = Get-ReviewFile ([string]$qb.sheet)
    if (-not $sheet) {
        Add-TechGateIssue "qualityBaseline.sheet '$($qb.sheet)' does not exist; rerun env_look_preflight.py baseline."
    }
    elseif ((Get-FileHash -LiteralPath $sheet.FullName -Algorithm SHA256).Hash -ne [string]$qb.sheetSha256) {
        Add-TechGateIssue 'qualityBaseline.sheet changed after the verdict was recorded; rerun env_look_preflight.py baseline and judge again.'
    }
    $qv = [string]$qb.verdict
    $role = [string]$qb.reviewerRole
    $qel = @($qb.elements)
    if (@('not_below', 'below') -notcontains $qv) {
        Add-TechGateIssue "qualityBaseline.verdict is '$qv'; open the sheet and decide not_below / below."
    }
    else {
        if ([string]::IsNullOrWhiteSpace([string]$qb.reviewer) -or @('user', 'independent_agent', 'self') -notcontains $role) {
            Add-TechGateIssue 'qualityBaseline needs reviewer and reviewerRole (user / independent_agent / self).'
        }
        if ($qel.Count -lt 3) {
            Add-TechGateIssue "qualityBaseline.elements has $($qel.Count) entries; compare at least 3 elements (ground material, mid-distance density, rock/tree form, water, far view)."
        }
        $belowEls = @($qel | Where-Object { [string]$_.result -eq 'below' })
        foreach ($el in $qel) {
            if ([string]::IsNullOrWhiteSpace([string]$el.element) -or @('not_below', 'below') -notcontains [string]$el.result -or [string]::IsNullOrWhiteSpace([string]$el.note)) {
                Add-Err 'qualityBaseline.elements entries need element, result (not_below / below), and note.'
                break
            }
        }
        if ($qv -eq 'not_below' -and $belowEls.Count -gt 0) {
            Add-Err "qualityBaseline.verdict is not_below while $($belowEls.Count) element(s) are below."
        }
        if ($qv -eq 'below' -and @('converged', 'converged_round1', 'standalone_unaccepted') -contains $stopReason) {
            Add-TechGateIssue "qualityBaseline.verdict is below the existing packages ($(($belowEls | ForEach-Object { $_.element }) -join ', ')); keep iterating, or return with an escalated_* stopReason that says what blocks it."
        }
        $earlierBelow = @(@($qb.history) | Where-Object { [string]$_.verdict -eq 'below' -and @('user', 'independent_agent') -contains [string]$_.reviewerRole })
        if ($qv -eq 'not_below' -and $role -eq 'self' -and $earlierBelow.Count -gt 0) {
            Add-TechGateIssue "qualityBaseline.history has a 'below' verdict by $($earlierBelow[-1].reviewer); the producing agent cannot overturn it. Ask the user or an independent reviewer to judge the new sheet."
        }
        if ($stopReason -eq 'converged' -and $role -eq 'self') {
            Add-TechGateIssue "stopReason='converged' needs the side-by-side verdict from the user or an independent reviewer (qualityBaseline.reviewerRole user / independent_agent), not the producing agent."
        }
    }
}

$pivoted = @($iters | Where-Object { $_.structuralPivot -eq $true }).Count -gt 0
if ($pivoted -and @('converged', 'standalone_unaccepted') -contains $stopReason) {
    $loop = if ($m.PSObject.Properties['knowledgeLoopback'] -and $null -ne $m.knowledgeLoopback) { @($m.knowledgeLoopback) } else { @() }
    if ($loop.Count -eq 0) {
        Add-TechGateIssue 'A structural pivot was made but knowledgeLoopback is empty; promote it to shared code/shaders, DS-016 §3, environment-readiness.json testedDecisions, or a check script and list {kind, path, note} (DS-016 §4.4).'
    }
    $repoRoot = Split-Path -Parent $PSScriptRoot
    for ($i = 0; $i -lt $loop.Count; $i++) {
        $kl = $loop[$i]
        if (@('shared_code', 'spec', 'check_script', 'tested_decision') -notcontains [string]$kl.kind) {
            Add-Err "knowledgeLoopback[$i].kind must be shared_code, spec, check_script, or tested_decision (environment-readiness.json testedDecisions)."
        }
        if ([string]::IsNullOrWhiteSpace([string]$kl.path) -or -not (Test-Path -LiteralPath (Join-Path $repoRoot ([string]$kl.path)))) {
            Add-Err "knowledgeLoopback[$i].path '$($kl.path)' does not exist in the repository."
        }
        if ([string]::IsNullOrWhiteSpace([string]$kl.note)) {
            Add-Err "knowledgeLoopback[$i].note is empty; say what was promoted."
        }
    }
}

# Scene models or explicit pure-terrain note
$sceneModels = if ($m.PSObject.Properties['sceneModels'] -and $null -ne $m.sceneModels) { @($m.sceneModels) } else { @() }
if ($sceneModels.Count -eq 0 -and [string]::IsNullOrWhiteSpace([string]$m.sceneModelsNote)) {
    Add-GateIssue 'sceneModels is empty without sceneModelsNote explaining why no models/props apply.'
}

# Structured residualTasks (6-field contract when remainingGaps is non-empty)
$resTasks = if ($m.PSObject.Properties['residualTasks'] -and $null -ne $m.residualTasks) { @($m.residualTasks) } else { @() }
if ($gaps.Count -gt 0 -and $resTasks.Count -eq 0) {
    Add-GateIssue 'remainingGaps is non-empty without structured residualTasks (purpose, effect, requirements, currentState, owner, nextMove).'
}
for ($i = 0; $i -lt $resTasks.Count; $i++) {
    $rt = $resTasks[$i]
    foreach ($rf in @('purpose', 'effect', 'requirements', 'currentState', 'owner', 'nextMove')) {
        if ([string]::IsNullOrWhiteSpace([string]$rt.$rf)) {
            Add-Err "residualTasks[$i] is missing required field: $rf"
        }
    }
}

# Judge the content, not only the fields (2026-11-29: three packages passed with an own round-0
# capture as the target, self-set cover targets far below DS-015 3.3, and no GPU cost).
$targetName = [System.IO.Path]::GetFileName([string]$m.targetConceptImage)
if ($targetName -match '^(round|unity|ground|overview|draft|final|play|before|after)[-_0-9]' -or
    [string]$m.targetConceptImage -eq [string]$m.unityBeforeImage -or
    [string]$m.targetConceptImage -eq [string]$m.unityAfterImage) {
    Add-Err "targetConceptImage '$targetName' looks like an own Unity capture. The target is a painted or generated view made before building (DS-015 §3)."
}
if ($stopReason -eq 'converged') {
    $why = 'Return with stopReason=standalone_unaccepted until it holds.'
    if ([string]::IsNullOrWhiteSpace([string]$m.targetAccepted)) {
        Add-Err "stopReason='converged' needs targetAccepted (who accepted the target image and when). $why"
    }
    if (-not $m.metrics -or $null -eq $m.metrics.gpuMs) {
        Add-Err "stopReason='converged' needs metrics.gpuMs measured on the normal route. $why"
    }
    if ($m.groundEvidence -and $m.groundEvidence.coverage) {
        foreach ($b in @($m.groundEvidence.coverage.bands)) {
            if ([double]$b.measured -lt [double]$b.target) {
                Add-Err "stopReason='converged' with coverage band '$($b.band)' at $($b.measured) below its target $($b.target); belowTargetReason does not make it converged. $why"
            }
        }
    }
    if ($RequireGroundEvidence -and $RequirePartsGate) {
        $vol = if ($m.groundEvidence -and $m.groundEvidence.PSObject.Properties['volumeCheck']) { $m.groundEvidence.volumeCheck } else { $null }
        if ($null -eq $vol -or [string]::IsNullOrWhiteSpace([string]$vol.finding) -or
            ([string]::IsNullOrWhiteSpace([string]$vol.referenceObject) -and [string]::IsNullOrWhiteSpace([string]$vol.comparisonImage))) {
            Add-Err "stopReason='converged' with -RequireGroundEvidence -RequirePartsGate requires groundEvidence.volumeCheck (finding plus referenceObject or comparisonImage verifying eye-level 3D volume/height and asset quality, DS-015 §3.3). $why"
        }
        elseif (-not [string]::IsNullOrWhiteSpace([string]$vol.comparisonImage)) {
            $null = Get-EvidenceImageHash 'groundEvidence.volumeCheck.comparisonImage' $vol.comparisonImage
        }
    }
}

# Code and visual-anomaly audit (scripts/env_package_code_audit.py)
if (($RequireCodeAndVisualAudit -or $RequireSpatialTechGate) -and -not $SkipCodeAndVisualAudit) {
    $repoRoot = Split-Path -Parent $PSScriptRoot
    $codePaths = if ($AuditCode.Count -gt 0) { $AuditCode } else {
        @(
            'Assets/Scripts/RegionMap/Editor/RegionEnvironmentPackageMenu.cs',
            'Assets/Scripts/RegionMap/Editor/RegionEnvironmentPackageMenu.Review.cs',
            'Assets/Scripts/RegionMap/View/RegionPackageGrassScatter.cs',
            'Assets/Scripts/RegionMap/View/RegionPackageDecal.cs',
            'Assets/Resources/RegionMap3D',
            'Assets/Environments',
            'Packages/com.vastcore.water/Runtime/Shaders',
            'Packages/com.vastcore.weather/Runtime/Resources'
        )
    }
    $codeFull = @($codePaths | ForEach-Object { if ([System.IO.Path]::IsPathRooted($_)) { $_ } else { Join-Path $repoRoot $_ } })
    $auditJson = Join-Path ([System.IO.Path]::GetTempPath()) ('env-package-audit-' + [guid]::NewGuid().ToString('N') + '.json')
    $auditPyRes = Resolve-VastCorePython -RepoRoot $repoRoot -RequireModules @('pillow', 'numpy')
    if (-not $auditPyRes.Found) {
        Write-Host "ERROR: python with pillow and numpy is required for -RequireCodeAndVisualAudit (missing: $($auditPyRes.Missing -join ', ')). Recovery: $($auditPyRes.Recovery)" -ForegroundColor Red
        exit 2
    }
    else {
        $previousEncoding = $env:PYTHONIOENCODING
        $env:PYTHONIOENCODING = 'utf-8'
        try {
            & $auditPyRes.Exe (Join-Path $PSScriptRoot 'env_package_code_audit.py') --review-dir $ReviewDir --code @codeFull `
                --layouts (Join-Path $repoRoot 'Assets/Art/EnvironmentPackages') --json-out $auditJson | Out-Host
            $auditExit = $LASTEXITCODE
        }
        finally {
            $env:PYTHONIOENCODING = $previousEncoding
        }
        if ($auditExit -notin @(0, 1) -or -not (Test-Path -LiteralPath $auditJson -PathType Leaf)) {
            Add-Err "env_package_code_audit.py did not finish (exit $auditExit)."
        }
        else {
            $audit = [System.IO.File]::ReadAllText($auditJson, [System.Text.UTF8Encoding]::new($false)) | ConvertFrom-Json
            foreach ($f in @($audit.findings)) {
                $where = Split-Path -Leaf ([string]$f.file)
                if ($f.severity -eq 'ERROR') { Add-Err "code/visual audit $($f.rule) ($where): $($f.detail)" }
                else { Add-Warn "code/visual audit $($f.rule) ($where): $($f.detail)" }
            }
            if (-not $audit.inspectedImage) {
                Add-Warn 'code/visual audit found no final image (package-review.json unityAfterImage, final/ground-38.png or ground-38.png).'
            }
            Remove-Item -LiteralPath $auditJson -ErrorAction SilentlyContinue
        }
    }
}

# Standardized HTML report page presence
$indexHtml = Join-Path $ReviewDir 'index.html'
if (-not (Test-Path -LiteralPath $indexHtml -PathType Leaf) -or (Get-Item -LiteralPath $indexHtml).Length -eq 0) {
    Add-GateIssue "Missing or empty review HTML page: $indexHtml (run scripts/build-env-review-page.py)."
}

foreach ($w in $warnings) {
    Write-Host "WARN: $w" -ForegroundColor Yellow
}

if ($errors.Count -gt 0) {
    foreach ($e in $errors) {
        Write-Host "ERROR: $e" -ForegroundColor Red
    }
    throw "Environment package review check failed with $($errors.Count) error(s)."
}

Write-Host "Environment package review OK (technical/asset check only; human art acceptance separate): packageId=$($m.packageId) rounds=$($iters.Count) reused=$($reused.Count) stopReason=$stopReason"
