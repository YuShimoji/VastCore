# NAV.md - VastCore document map

Use this file when you are unsure where to look. It is an index, not a source of
truth for rules, status, or implementation details. Updated 2026-11-26.

## Normal Restart

1. `AGENTS.md` - repo entry pointer
2. `docs/REPO_LOCAL_RULES.md` - short operating rules
3. `docs/runtime-state.md` - current position and next action

Stop there unless the task needs more evidence.

Kanban: `board/README.md` - cards any agent on any device takes one at a time (Haiku cards in `docs/haiku/cards/` and quality-board cards `VCQ-*` in `board/cards/`, 2026-12-20).

## Next Work Entry

The current work is SP-021: generate a region from a seed, draw it as a bird's-eye
map, and run a point-and-search exploration on top (user direction, 2026-11-21).

1. `docs/runtime-state.md` - `Next Action`
2. `docs/02_design/REGION_MAP_EXPLORATION_SPEC.md` - user's original request,
   whole-process table (§4), how to run (§7), open decisions (§9)
3. Code: `Assets/Scripts/RegionMap/`, scene `Assets/Scenes/RegionExplorer.unity`,
   preview console `tools/RegionMapPreview/`, batch entry `scripts/region-map.ps1`
4. SP-022 `docs/02_design/VOYAGE_SPEC.md` - title, airship interior, transitions and sound
   built on SP-021; code `Assets/Scripts/Voyage/`, scene `Assets/Scenes/Voyage.unity`

On hold (not the next work unless the user reopens it): SP-017 Arch round trip
(`docs/02_design/STAMP_EXPORT_PIPELINE_SPEC.md`) and SP-020
(`docs/02_design/DESIGNER_PIPELINE_SPEC.md`). Their last state is in
`docs/restart/VC_RESTART_20261101_HISTORY.md`.

## Core Owners

- [全体進捗・部品充足台帳](02_design/environment-readiness.json) — バイオーム進捗・共有部品・残課題の単一正本データ（CLI照会: `python scripts/build-work-hub.py --summary` / ハブ生成: `python scripts/build-work-hub.py` → `D:\AI-Runs\VastCore\work-hub\index.html`）
- [内部構造つき建物の制作ループと、世界の参照の供給路](02_design/BUILDING_DEFINITION_SPEC.md) — 末尾の節。参照は `tools/world_refs/world.py`、どの制作作業からも使う
- [スクリーンショットと進捗](project-gallery.html) — ブラウザーで開く画像一覧・確認ページ・開発履歴
- [全Props バイオーム・パッケージ別一覧](props-inventory.html) — DS-011 カタログ・実FBX・Prefab・CC0アトラスの自動集計一覧（再生成: `python scripts/build-props-inventory.py`）
- [環境パッケージと Props の制作一覧](02_design/ENVIRONMENT_PACKAGE_CATALOG.md) — 環境から場所、部品、形状・材質差分までの分類と、Unity の独立パッケージ。
- [全アセット図鑑・展開・メタレビュー・経緯データ化 (DS-019)](02_design/ASSET_ENCYCLOPEDIA_AND_PROVENANCE_SPEC.md) — 10大系統図鑑 [asset-encyclopedia.json](02_design/asset-encyclopedia.json)、経緯スキーマ [proposal-provenance.schema.json](02_design/proposal-provenance.schema.json)、`scripts/check_proposal_provenance.py` / `catalog_expand.py` / `catalog_metareview.py`。
- [画面系統図鑑・UIデザイン理論体系 (DS-020)](02_design/SCREEN_LINEAGE_AND_UI_THEORY_SPEC.md) — 8画面系統・7本柱のUI理論・決定論HTML/SVG再構築スタジオ（`D:\AI-Runs\VastCore\screen-redesign-studio\index.html`）。
- [広域景観・マップ作成システム全面改修仕様 (DS-021)](02_design/LANDSCAPE_OVERHAUL_SPEC.md) — `scaleProfile`・8層マルチスケール地形シェーダー・滝/森林共有リグ・複数図案→Field IR変換・検証環境刷新。カード `VLO-001〜009`。
- Product purpose and world-level priority: `docs/SSOT_WORLD.md`
- Current state and active bottleneck: `docs/runtime-state.md`
- Public current-state projection: pinned GitHub Issue
  [#48 Project Pulse](https://github.com/YuShimoji/VastCore/issues/48), generated
  from `docs/runtime-state.md`
- Durable decisions and handoff history: `docs/project-context.md`
- Assembly boundaries: `docs/02_design/ASSEMBLY_ARCHITECTURE.md`
- Code standards: `docs/03_guides/UNITY_CODE_STANDARDS.md`
- Compile diagnosis: `docs/03_guides/COMPILATION_GUARD_PROTOCOL.md`
- Architecture overview: `docs/ARCHITECTURE.md`
- Spec registry and viewer data: `docs/spec-index.json` (`docs/spec-viewer.html`)
- Designer Cockpit feature and checks: `docs/PROJECT_COCKPIT.md`,
  `docs/DESIGNER_COCKPIT_SMOKE_TEST.md`, `docs/DESIGNER_COCKPIT_UX_NOTES.md`

## AI / Agent Rule Owners

- Thin entry pointer: `AGENTS.md`
- Repo-local daily rules: `docs/REPO_LOCAL_RULES.md`
- Vendor-neutral gates: `docs/ai/*.md`
- Non-negotiables: `docs/INVARIANTS.md`
- User request ledger: `docs/USER_REQUEST_LEDGER.md`
- Operator workflow: `docs/OPERATOR_WORKFLOW.md`
- Interaction/reporting notes: `docs/INTERACTION_NOTES.md`
- Claude Code pointer: `.claude/CLAUDE.md`
- Codex local config: `.codex/config.toml`; Cloud Codex: `docs/CLOUD_CODEX.md`
- State validation and external projection: `scripts/check-project-state.ps1`
  and `.github/workflows/project-pulse.yml`

## Folder Roles

"History" means evidence from a past date. Do not read its status, test counts,
branches, or next steps as current. Retain the owning evidence and active
references. Use the Normal Restart entry above for current work.

Use the root Work Hub listed under Core Owners for current environment status.
A `work-hub.html` alongside a comparison is a snapshot of that run. Use the
comparison page and its technical evidence for measurements, and the current
line owner or Web review for the next instruction. When a worker report repeats
the receipt, use the receipt for internal execution readback.

| Path | Role |
|---|---|
| `docs/` root | Current owners listed above, plus history: `HANDOVER.md`, `WORKFLOW_STATE_SSOT.md`, `MILESTONE_PLAN.md`, `SESSION_SUMMARY_2026-03-04.md`, `DOCS_INDEX.md` (old index; use this file instead) |
| `docs/01_planning/` | Plans up to 2026-03. `DEVELOPMENT_ROADMAP_2026.md` is the long-range plan (dated 2026-03-17); the rest is history |
| `docs/02_design/` | Feature specs. Active: SP-021 `REGION_MAP_EXPLORATION_SPEC.md` (3D look target: `REGION_TERRAIN_LOOK_SPEC.md`, surface materials: `REGION_SURFACE_MATERIALS_SPEC.md`), DS-011 `ENVIRONMENT_PROPS_CATALOG_SPEC.md` (`environment-props-catalog.json`), DS-012 `TEXTURE_PIPELINE_SPEC.md` (texture placement, provenance, import rules and checks; rules in `texture-rules.json`), DS-014 `NATURAL_ENVIRONMENT_PACKAGES_SPEC.md`, DS-015 `ENVIRONMENT_PRODUCTION_PIPELINE.md` (unified environment package look/reuse/convergence pipeline and `scripts/check-env-package-review.ps1`), DS-016 `SPATIAL_RENDERING_TECH_SPEC.md` (5-layer 3D spatial rendering tech matrix, full-PBR shader baseline, and proactive proposal rules), `ASSEMBLY_ARCHITECTURE.md`. On hold: SP-017 `STAMP_EXPORT_PIPELINE_SPEC.md`, SP-020 `DESIGNER_PIPELINE_SPEC.md`. Status per spec in `spec-index.json` |
| [DS-013 水環境](02_design/COASTAL_WATER_SPEC.md) | 水面パッケージ、浜と道路の環境、海況の差し替え、水中の雛形 |
| `docs/03_guides/` | How-to guides. Active: `UNITY_CODE_STANDARDS.md`, `COMPILATION_GUARD_PROTOCOL.md` |
| `docs/04_reports/` | History reports. `LEGACY_UI_MIGRATION_REPORT.md`, `A3-2_UI_MIGRATION_APPLY_REPORT.md`, `UI_MIGRATION_RULES_DRYRUN.md` are rewritten by Unity editor tools |
| `docs/restart/` | History of restart and UPM investigations (2026-06 to 2026-07). `VC_RESTART_20261101_HISTORY.md` holds the moved 2026-11-01/16/21 state bodies and SP-017/SP-020 run records |
| `docs/tasks/` | Task tickets frozen at 2026-03-17 (`TASK_INDEX.md`). SP-017/SP-020 work has no ticket here |
| `docs/terrain/`, `docs/inbox/`, `docs/EXAMPLES/` | History (2026-01 to 2026-03) and samples |
| `docs/architecture/` | 2026-06-15 compile and dependency risk evidence (M0) |
| `docs/ai/` | Vendor-neutral gates (current) |
| `Documentation/` (repo root) | Concept art images |

## Staleness Rule

If this index or another doc points to a missing file, treat that pointer as
stale. Do not block the task just because an old reference exists.
