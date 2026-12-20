# REPO_LOCAL_RULES.md - VastCore repo-local operating rules

This is the short front-door for normal VastCore work. Keep it short enough to
read every restart. Do not store status snapshots, task history, or lane-specific
procedures here.

Detailed owners:

- Product / engineering boundaries: `docs/INVARIANTS.md`
- Current state / next action: `docs/runtime-state.md`
- Interaction failures and reporting style: `docs/INTERACTION_NOTES.md`
- Operator workflow and manual verification boundaries: `docs/OPERATOR_WORKFLOW.md`
- Durable requests and backlog deltas: `docs/USER_REQUEST_LEDGER.md`
- Document map: `docs/NAV.md`

## Restart Read Budget

Normal restart / continue reads only:

1. `AGENTS.md`
2. `docs/REPO_LOCAL_RULES.md`
3. `docs/runtime-state.md`

For environment or package visuals and LOD comparisons, also read
`docs/02_design/ENVIRONMENT_PRODUCTION_PIPELINE.md` (DS-015) and
`docs/02_design/SPATIAL_RENDERING_TECH_SPEC.md` (DS-016), run
`python scripts/build-work-hub.py --summary` (or read `docs/02_design/environment-readiness.json`)
to verify overall progress and part quality (a part that only exists on disk is
品質未評価 and is not progress; stage 9 order lives only in SP-021 §4.2), and read the relevant
[Mission Packet](OPERATOR_WORKFLOW.md#supervisor-to-developer-mission-packet)
guidance at entry. On resume, use the current procedure and evidence tied to
the same version, entry point, and conditions. Limit other reads to the relevant owner doc.

## Core Rules

- Repo-local authority comes first. Global Codex files and prompt helpers are
  fallback only.
- Stay inside this repo unless the user explicitly names cross-project scope. If
  cross-project scope is explicit, touch only that scope.
- `AGENTS.md`, `.claude/CLAUDE.md`, and `.codex/config.toml` are entry/config
  adapters. Do not put detailed procedures, status, roadmap, report templates,
  or history in them.
- Use Japanese for user-facing project reports unless the user requests another
  language.
- Do not read `docs/archive/` unless explicitly asked.
- Do not choose next work by pendulum logic or as the continuation of the last
  return. 次の作業は、完成想定図との差を生む最大の原因から選ぶ。部品の品質の天井を
  確かめる前に、つなぐ作業を重ねない（2026-11-29、段9 の街3巡）。
- During user-declared REFRESH / REANCHOR / SCAN / AUDIT phases, default to
  read-only behavior unless the same user block explicitly asks for mutation.
- Do not present documentation cleanup as product progress unless it makes the
  active artifact path easier, safer, or more verifiable.

## Execution Default And Stops

- Treat one supervisor prompt as authority to complete one coherent outcome,
  including related narrow fixes, verification, state sync, commit, and push.
  Do not stop after each file, command, or reversible implementation choice.
- For safe in-repo uncertainty, state the assumption, take the smallest
  reversible path, and verify it. A possible risk without a concrete harmful
  consequence is not a stop reason.
- Stop only when the next action would cross the approved outcome or materially
  change a destructive operation, dependency, database, authentication, public
  API/serialization contract, product invariant, or unresolved high-cost
  creative direction.
- A failed check is evidence, not an automatic new mission. Run one bounded
  diagnostic pass, record the exact blocker, then continue any work that does
  not depend on the failed check.
- For costly user-visible UX, visual, or content work, establish direction with
  two or three genuinely different routes before broad implementation. Once a
  route and proof slice are selected, execute that slice without asking again
  for routine details inside the agreed intent.
- Before any environment/visual work, reframe a request that names several
  packages into one package at a time (docs/INTERACTION_NOTES.md "Framing
  Environment / Look Requests"): get the painted target image accepted first,
  then build; a standalone sample returns as `standalone_unaccepted`.
  Showing the target means ending the turn and waiting for the user's reply;
  build in the same turn only if the user wrote that the target check is
  skipped. The first pass of a new package is one eye-level vignette within
  about 30 m (far views as a backdrop); Seed / dive integration and walk routes
  come after the look is accepted (2026-11-30 AlpineRiver: a whole valley in 45
  minutes, below the existing packages).
- For environment/visual packages, follow the **3-Track Data-Driven Pipeline** in
  `docs/02_design/ENVIRONMENT_PRODUCTION_PIPELINE.md` (DS-015) and `SPATIAL_RENDERING_TECH_SPEC.md`
  (DS-016), capping worker models at Claude `sonnet` (`high` effort; `haiku` for scans, split at 200k):
  - **Track A (Asset Kit, zero Unity)**: batch-procure real CC0 scans/PBR/decals (`scripts/asset_kit_batch.py`)
    and pass `python scripts/env_asset_kit_preflight.py <dir> --render [--natural]` + `scripts/check-textures.ps1`
    before opening Unity. Do not sculpt natural rocks with math/Voronoi cubes or stretch scans anisotropically (>1.25x).
    Pick each missing part's production method yourself from DS-015 §2.3 and `productionCapabilities` (summary [7]);
    do not ask the user to choose a method per part.
  - **Track B (Shared Rig)**: upgrade only shared shaders and `RegionEnvironmentPackageMenu` (`ClearAfternoon`,
    HeightBlend, `decals[]`, `grassScatter[]`). Package-specific C# `new Mesh` builders and `URP/Unlit` photo
    backdrops are prohibited.
  - **Track C (`layout.json` Assembly, 2-round hard cap)**: assemble in `Assets/Art/EnvironmentPackages/<Id>/layout.json`
    with continuous outer terrain (focusing hero density within 35 m, never cutting terrain off in mid-air at 30 m).
    Run `env_look_preflight.py round0`, iterate with `-environmentQuickReview true` (`unity recompile` when Editor is open),
    run both `env_look_preflight.py compare` (`detailGap`) and `scripts/env_package_code_audit.py` each round, and stop
    after 2 Look-Dev rounds—if an element stays `below`, return a Track A asset request instead of tweaking coordinates.
    Before returning, run `env_look_preflight.py baseline`, `build-env-review-page.py`, update `environment-readiness.json`
    + `build-work-hub.py`, and pass
    `scripts/check-env-package-review.ps1 -RequirePartsGate -RequireSpatialTechGate -RequireCodeAndVisualAudit`
    (plus `-RequireGroundEvidence` for ground/parts work). Never claim 3D volume from 2D coverage percentages alone.

## State Sync Is Part Of Completion

- Update `docs/runtime-state.md` in the same block when the branch, active
  outcome/artifact, bottleneck, trust evidence, acceptance state, or next action
  changes.
- Record durable user corrections in `docs/USER_REQUEST_LEDGER.md`; update
  `docs/OPERATOR_WORKFLOW.md` when the human/AI working agreement changes.
- The public Project Pulse is a generated projection of `runtime-state`, not a
  second source of truth. Never maintain its status text by hand.
- Only the branch that owns the declared current outcome may rewrite the global
  `runtime-state` position and publish Project Pulse. Parallel branches update
  their owning task/spec/PR until an explicit handoff makes one of them current.
- Repository variable `PROJECT_PULSE_BRANCH` names that single publishing branch.
  A branch handoff updates the variable and `runtime-state` together; validation
  remains read-only on all other branches.

## Unity Engineering Rules

- Before code changes, identify the owning assembly and check
  `docs/02_design/ASSEMBLY_ARCHITECTURE.md` when dependencies, namespaces, or
  asmdefs are involved.
- Keep assembly dependencies one-way. Do not add lower-to-upper asmdef references
  or duplicate fully qualified type names.
- Preserve Unity `.meta` file integrity. Moves and deletes must account for the
  matching `.meta` file.
- `ProjectSettings/` and `Packages/` changes require explicit task relevance and
  must be reported clearly.
- Follow C# 9.0 constraints used by this Unity project. Avoid parameterless
  struct constructors.
- Runtime logging should use the project logger path, not new raw `Debug.Log`
  calls, unless an existing local pattern requires otherwise.

## Git And Tests

- Git follow-through is assistant-owned after a validated slice unless the user
  says not to commit or push. Stop before destructive operations, pushed-history
  rewrites, ambiguous large deletions, cross-repo publication, or explicit user
  prohibition.
- For code changes, run the narrow relevant check first. Prefer the project
  scripts (`scripts/check-compile.ps1`, `scripts/run-tests.ps1`) when they match
  the change.
- Before Unity verification, confirm the candidate checkout, actual
  `-projectPath`, Editor process and `Temp/UnityLockfile`, and parallel edits
  that affect compilation or capture. Take the shared copy / GPU slot yourself
  with `pwsh scripts/unity-slot.ps1 acquire` and release it after restoring the
  copy ([共有Unity・GPU枠](OPERATOR_WORKFLOW.md#共有unitygpu枠)); a request to
  the traffic-control chat is not a precondition. Another project's Editor or a
  stale lockfile is not a reason to wait. Sync only the candidate files.
  During contention, continue independent work and retain valid evidence.
- Multi-element play-experience requests (controls, transitions, audio, UI art,
  rooms, dialogue; e.g. SP-022 Voyage) follow the `build-game-experience` skill.
  Here: capture entry `Vastcore.Voyage.Editor.VoyageSmoke.RunFromCommandLine`
  after its `wait_unity_quiet.ps1` returns 0; audio ledger `Assets/Audio/SOURCES.md`.
- When adding or changing textures, follow `docs/02_design/TEXTURE_PIPELINE_SPEC.md`
  and pass `scripts/check-textures.ps1` (no Unity needed; `-Pixels` adds the
  pixel checks through Unity).
- Do not run Unity-heavy checks for docs-only edits unless the docs changed an
  executable contract or verification command.
- Verify the intended action on the tested Unity candidate through its normal
  entry. For Play Mode, observe the scene and action after entering Play.
  Report the route used and any required checks still unverified.

## Reporting Rule

Use [Operational Safe Mode](OPERATOR_WORKFLOW.md#operational-safe-mode) for routing.
Before replying or returning work, apply the [Worker Output Contract](OPERATOR_WORKFLOW.md#worker-output-contract)
to choose the output type and preserve its meaning and destination.

When listing residual work, include each item's purpose, effect, requirements,
current state, owner, and next move. Avoid bare path lists, priority codes, or
test names as the whole explanation.

Keep output structure proportional. A small docs-only change can be a short
paragraph. A slice closeout should also preserve touched/untouched boundaries,
evidence, residual risk, recommended default, and next owner.

## Ask Hygiene

- Ask only decisions that change the bottleneck.
- Do not ask broad questions when repo evidence can decide the next move.
- Offer options only when they solve different bottlenecks.
- Do not mix manual verification with next-direction choice in one ask.
- Batch non-blocking uncertainties. Ask mid-block only when the answer changes
  the outcome, crosses a stop condition, or prevents meaningful progress.
- When corrected, verify against repo evidence and make the smallest safe fix in
  the same block.
