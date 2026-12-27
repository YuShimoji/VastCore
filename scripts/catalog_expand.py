#!/usr/bin/env python3
"""Morphological expansion engine and Kanban dispatcher (DS-019).

Reads docs/02_design/asset-encyclopedia.json, applies 6 expansion operators
(BRANCH, MIX, MUTATE, VIEWPOINT, INVERT, SERENDIPITY), enforces Zwicky CCA
consistency rules, emits proposal-provenance.schema.json compliant JSONs,
validates them with check_proposal_provenance.py --batch-diversity, and
optionally emits or dispatches up to 6 Kanban cards via Recordinator CLI
(universal agent flags per AGENTS.md: --for-agent claude,codex,antigravity,haiku --review peer).
"""
from __future__ import annotations

import argparse
import json
import random
import re
import subprocess
import sys
from datetime import datetime, timezone
from pathlib import Path
from typing import Any

REPO_ROOT = Path(__file__).resolve().parent.parent
ENCYCLOPEDIA_PATH = REPO_ROOT / "docs/02_design/asset-encyclopedia.json"
BOARD_CARDS_DIR = REPO_ROOT / "board/cards"
CONNECTION_PS1 = Path(r"C:\Users\user\.agents\skills\recordinator-forms\scripts\connection.ps1")

SCRIPT_DIR = Path(__file__).resolve().parent
if str(SCRIPT_DIR) not in sys.path:
    sys.path.insert(0, str(SCRIPT_DIR))

import check_proposal_provenance as cpp  # noqa: E402

ALL_OPERATORS = ["BRANCH", "MIX", "MUTATE", "VIEWPOINT", "INVERT", "SERENDIPITY"]
HARD_AUTO_DISPATCH_CAP = 6

# Orthogonal visual token palettes for SCR proposals generated via expansion
SCR_TOKEN_POOL = [
    {
        "colorPolarity": "mineral_neutral",
        "primarySurface": "rgba(244, 241, 234, 0.80)",
        "primaryAccent": "#c8432b",
        "typographyScripts": ["Japanese (Gothic/Mincho)", "Latin (Tabular Mono)"],
        "surfaceGrammar": "edge_marginalia_hairline",
        "layoutArchetype": "perimeter_marginalia",
        "diegesisMode": "non_diegetic",
        "copyLanguage": "ja",
        "sampleCopy": ["探索", "標高 412 m", "座標 30.2 / 77.5", "縮尺 1:25000", "船内へ戻る"],
    },
    {
        "colorPolarity": "light",
        "primarySurface": "rgba(232, 230, 224, 0.84)",
        "primaryAccent": "#2e8b57",
        "typographyScripts": ["Japanese (Neo-Grotesk)", "Latin (Monospace)"],
        "surfaceGrammar": "matte_tactile_rail",
        "layoutArchetype": "bottom_instrument_bar",
        "diegesisMode": "hybrid_spatial_non_diegetic",
        "copyLanguage": "ja",
        "sampleCopy": ["雲 濃い", "地名 表示", "ダイブ", "艦橋", "格納庫"],
    },
    {
        "colorPolarity": "dual_adaptive",
        "primarySurface": "radial-scrim-no-box",
        "primaryAccent": "#4d8c7a",
        "typographyScripts": ["Japanese (Optical Kana/Kanji)", "Latin (Humanist Sans)"],
        "surfaceGrammar": "boxless_ma_scrim",
        "layoutArchetype": "asymmetric_corner_whisper",
        "diegesisMode": "spatial",
        "copyLanguage": "ja",
        "sampleCopy": ["この地点を調べる", "北東へ 420 m", "風向 南西", "洞窟入口"],
    },
    {
        "colorPolarity": "monochrome",
        "primarySurface": "rgba(248, 248, 245, 0.88)",
        "primaryAccent": "#2563eb",
        "typographyScripts": ["Japanese (Sans)", "Latin (Tabular Mono)"],
        "surfaceGrammar": "zero_radius_rule_grid",
        "layoutArchetype": "left_dense_table_rail",
        "diegesisMode": "non_diegetic",
        "copyLanguage": "ja",
        "sampleCopy": ["地点一覧", "種別 すべて", "標高順", "座標検索", "地図へ戻る"],
    },
    {
        "colorPolarity": "dark",
        "primarySurface": "viewfinder-optical-hairline",
        "primaryAccent": "#f2f0ea",
        "typographyScripts": ["Japanese (Clear Sans)", "Latin (Technical Mono)"],
        "surfaceGrammar": "viewfinder_ticks",
        "layoutArchetype": "crosshair_corner_evf",
        "diegesisMode": "spatial",
        "copyLanguage": "ja",
        "sampleCopy": ["高度 240 m", "方位 312°", "ドローン切替", "視界のみ"],
    },
]

MUTATIONS = [
    ("abandoned_overgrown", "放棄・植生侵食状態（人の痕跡を残したまま自然回帰）"),
    ("flooded_submerged", "水位上昇・半水没状態（濡れ帯・水際反映）"),
    ("winter_snowbound", "積雪・凍結状態（高輝度白飛び反例と低彩度影）"),
    ("night_low_angle", "薄明・低太陽角（逆光透過とシルエット優先）"),
    ("subtractive_minimal", "要素削減（冗長装飾・二重構成を外した最小骨格）"),
]

VIEWPOINTS = [
    ("satellite_macro", "衛星・超広域俯瞰（1画素 10〜50 m）"),
    ("drone_oblique_150m", "ドローン斜め偵察（高度 120〜240 m）"),
    ("eye_level_1_6m", "歩行者目線 1.6 m（約30 m先の展開変化を含む）"),
    ("threshold_looking_out", "内側から外側への閾値視点（軒下・洞窟口・窓越し）"),
    ("section_cutaway", "断面・底面見上げ視点（構造の成り立ちと接地確認）"),
]


def _slugify(text: str) -> str:
    s = re.sub(r"[^a-z0-9]+", "-", text.lower()).strip("-")
    return s[:48] or "item"


def _load_existing_titles() -> set[str]:
    titles: set[str] = set()
    if BOARD_CARDS_DIR.is_dir():
        for p in BOARD_CARDS_DIR.glob("*.md"):
            try:
                for line in p.read_text(encoding="utf-8-sig").splitlines()[:20]:
                    if line.startswith("title:"):
                        titles.add(line.split(":", 1)[1].strip().lower())
                        break
            except OSError:
                continue
    return titles


def violates_cca(candidate_ctx: dict[str, Any], cca_rules: list[dict[str, Any]]) -> str | None:
    """Return rule id if candidate violates any Zwicky CCA rule, else None."""
    for rule in cca_rules:
        if rule.get("action") != "exclude":
            continue
        cond = rule.get("when", {})
        if not cond:
            continue
        if all(candidate_ctx.get(k) == v for k, v in cond.items()):
            return str(rule.get("id", "cca_unknown"))
    return None


def _base_inherited_constraints(lineage_id: str) -> list[dict[str, str]]:
    items = [
        {
            "constraint": "担当AI・検収AIを名指しせず、全端末/全エージェント共通形式でかんばん起票する",
            "source": "AGENTS.md (2026-12-25 本人決定)",
            "decisionDate": "2026-12-25",
            "strength": "hard_invariant",
        }
    ]
    if lineage_id == "SCR":
        items.extend(
            [
                {
                    "constraint": "鳥瞰図・探索画面は全面表示とし、重なるUI面は透過して互いが見えやすい構成にする",
                    "source": "docs/USER_REQUEST_LEDGER.md",
                    "decisionDate": "2026-11-22",
                    "strength": "hard_invariant",
                },
                {
                    "constraint": "タイトルロゴは「積み荷の刷り込み」（ステンシル文字＋コンテナ隅金具）を継承する",
                    "source": "docs/02_design/VOYAGE_SPEC.md §2",
                    "decisionDate": "2026-11-28",
                    "strength": "hard_invariant",
                },
            ]
        )
    return items


def _build_evidence(entry: dict[str, Any], extra_note: str, now_date: str) -> list[dict[str, Any]]:
    refs = entry.get("references") or []
    out: list[dict[str, Any]] = []
    for ref in refs[:2]:
        url = str(ref.get("url", "https://www.usgs.gov/"))
        dom = str(ref.get("domain", "usgs.gov"))
        title = str(ref.get("title", entry.get("nameJa", "Primary Reference")))
        out.append(
            {
                "url": url,
                "title": title,
                "domain": dom,
                "sourceKind": "primary_reference",
                "fetchedAt": now_date,
                "observedTraits": [f"{entry.get('morphology', '')[:80]}（{extra_note}）"],
                "appliedTraits": [f"構造原理・比率・材質文法を {entry.get('id')} 展開へ適用"],
                "excludedTraits": ["固有名・既存機関ロゴ・原画像の直接転用"],
            }
        )
    if not out:
        out.append(
            {
                "url": "https://www.usgs.gov/",
                "title": "Primary Reference Fallback",
                "domain": "usgs.gov",
                "sourceKind": "official_standard",
                "fetchedAt": now_date,
                "observedTraits": [extra_note],
                "appliedTraits": ["形態素軸の設計根拠として適用"],
                "excludedTraits": ["固有名・ロゴの直接転用"],
            }
        )
    return out


def generate_batch(
    encyclopedia: dict[str, Any],
    lineage_filter: str,
    operators: list[str],
    seed: int,
    count: int,
    metareview_seeds: dict[str, Any] | None = None,
) -> tuple[list[dict[str, Any]], list[dict[str, Any]]]:
    rng = random.Random(seed)
    now_iso = datetime.now(timezone.utc).isoformat()
    now_date = now_iso[:10]
    cca_rules = encyclopedia.get("ccaRules", [])
    existing_titles = _load_existing_titles()

    lineages = [
        lin for lin in encyclopedia.get("lineages", [])
        if lineage_filter == "ALL" or lin["id"] == lineage_filter
    ]
    if not lineages:
        raise ValueError(f"Unknown lineage filter: {lineage_filter}")

    all_entries = [e for lin in lineages for e in lin.get("entries", [])]
    all_entries_global = [e for lin in encyclopedia.get("lineages", []) for e in lin.get("entries", [])]
    if not all_entries:
        raise ValueError("No entries available for expansion")

    mr_list = list((metareview_seeds or {}).get("seeds", []))
    proposals: list[dict[str, Any]] = []
    pruned_log: list[dict[str, Any]] = []
    used_scr_tokens = 0
    seen_domains: set[str] = set()
    attempts = 0
    max_attempts = max(40, count * 20)

    while len(proposals) < count and attempts < max_attempts:
        attempts += 1
        op = operators[(len(proposals) + (attempts - 1 - len(proposals))) % len(operators)] if attempts - 1 > len(proposals) else operators[len(proposals) % len(operators)]

        # Prefer entries whose primary domain hasn't been heavily repeated in this batch
        rng.shuffle(all_entries)
        primary = next(
            (e for e in all_entries if not e.get("references") or e["references"][0].get("domain") not in seen_domains),
            all_entries[0],
        )
        lid = primary["lineage"]
        lin_obj = next(l for l in encyclopedia["lineages"] if l["id"] == lid)

        ctx_check: dict[str, Any] = {
            "lineage": lid,
            "entryId": primary["id"],
            "climate": (primary.get("context", {}).get("climates") or ["temperate"])[0],
            "era": (primary.get("context", {}).get("eras") or ["modern"])[0],
            "landUse": (primary.get("context", {}).get("landUses") or ["natural"])[0],
        }

        proposal_id = ""
        title = ""
        op_chain: list[str] = []
        search_queries: list[str] = []
        evidence: list[dict[str, Any]] = []
        explicit_inputs: list[dict[str, str]] = []
        approval_required = False
        approval_reason = ""
        origin_method = op
        scr_tokens: dict[str, Any] | None = None

        if lid == "SCR":
            scr_tokens = dict(SCR_TOKEN_POOL[used_scr_tokens % len(SCR_TOKEN_POOL)])
            used_scr_tokens += 1
            ctx_check["diegesisMode"] = scr_tokens["diegesisMode"]
            ctx_check["surfaceGrammar"] = scr_tokens["surfaceGrammar"]
            ctx_check["copyLanguage"] = scr_tokens["copyLanguage"]

        if op == "BRANCH":
            axes = {k: v for k, v in lin_obj.get("morphologicalAxes", {}).items() if k != "lineageClass"}
            axis_name = rng.choice(list(axes.keys())) if axes else "variation"
            axis_val = rng.choice(axes[axis_name]) if axes else "branch_a"
            ctx_check[axis_name] = axis_val
            proposal_id = f"exp-{lid.lower()}-branch-{_slugify(primary['id'])}-{_slugify(axis_val)}-{seed % 1000}"
            title = f"[{lid}/枝葉] {primary['nameJa']} × {axis_name}={axis_val}"
            op_chain = [f"BRANCH({primary['id']}:{axis_name}={axis_val})"]
            search_queries = [f"{primary['nameJa']} {axis_val} 構造 事例"]
            evidence = _build_evidence(primary, f"BRANCH軸 {axis_name}={axis_val}", now_date)
            explicit_inputs = [
                {"axis": axis_name, "value": str(axis_val), "decidedBy": "operator_generated", "basis": f"DS-019 BRANCH seed={seed}"},
                {"axis": "morphology", "value": primary["morphology"], "decidedBy": "repo_ground_truth", "basis": f"asset-encyclopedia:{primary['id']}"},
            ]

        elif op == "MIX":
            partner_pool = [e for e in all_entries_global if e["id"] != primary["id"]]
            cross = [e for e in partner_pool if e["lineage"] != lid]
            partner = rng.choice(cross if cross else partner_pool)
            # Test a deliberate climate/era merge through CCA
            p_clim = (partner.get("context", {}).get("climates") or ["temperate"])[0]
            ctx_check["climate"] = p_clim
            proposal_id = f"exp-{lid.lower()}-mix-{_slugify(primary['id'][:16])}-{_slugify(partner['id'][:16])}-{seed % 1000}"
            title = f"[{lid}×{partner['lineage']}/交配] {primary['nameJa']} × {partner['nameJa']}"
            op_chain = [f"MIX({primary['id']} x {partner['id']})"]
            search_queries = [f"{primary['nameJa']} {partner['nameJa']} 境界 統合設計"]
            evidence = _build_evidence(primary, f"主軸 {primary['id']}", now_date) + _build_evidence(partner, f"副軸 {partner['id']}", now_date)[:1]
            explicit_inputs = [
                {"axis": "primaryLineage", "value": f"{lid}:{primary['id']}", "decidedBy": "operator_generated", "basis": f"DS-019 MIX seed={seed}"},
                {"axis": "secondaryLineage", "value": f"{partner['lineage']}:{partner['id']}", "decidedBy": "operator_generated", "basis": f"DS-019 MIX seed={seed}"},
            ]

        elif op == "MUTATE":
            mut_id, mut_label = rng.choice(MUTATIONS)
            proposal_id = f"exp-{lid.lower()}-mut-{_slugify(primary['id'][:18])}-{mut_id}-{seed % 1000}"
            title = f"[{lid}/変化] {primary['nameJa']}（{mut_label}）"
            op_chain = [f"MUTATE({primary['id']}:{mut_id})"]
            search_queries = [f"{primary['nameJa']} {mut_id} 劣化 遷移 資料"]
            evidence = _build_evidence(primary, f"MUTATE変換 {mut_id}", now_date)
            explicit_inputs = [
                {"axis": "mutationState", "value": f"{mut_id}: {mut_label}", "decidedBy": "operator_generated", "basis": f"DS-019 MUTATE seed={seed}"},
            ]

        elif op == "VIEWPOINT":
            vp_id, vp_label = rng.choice(VIEWPOINTS)
            proposal_id = f"exp-{lid.lower()}-vp-{_slugify(primary['id'][:18])}-{vp_id}-{seed % 1000}"
            title = f"[{lid}/視点] {primary['nameJa']}（{vp_label}）"
            op_chain = [f"VIEWPOINT({primary['id']}:{vp_id})"]
            search_queries = [f"{primary['nameJa']} {vp_id} 構図 視認性"]
            evidence = _build_evidence(primary, f"VIEWPOINT {vp_id}", now_date)
            explicit_inputs = [
                {"axis": "viewpoint", "value": f"{vp_id}: {vp_label}", "decidedBy": "operator_generated", "basis": f"DS-019 VIEWPOINT seed={seed}"},
            ]

        elif op == "INVERT":
            proposal_id = f"exp-{lid.lower()}-inv-{_slugify(primary['id'][:18])}-{seed % 1000}"
            title = f"[{lid}/反転] {primary['nameJa']} の支配前提反転"
            op_chain = [f"INVERT({primary['id']}:invert-dominant-defaults)"]
            search_queries = [f"{primary['nameJa']} 非対称 明暗反転 代替構造"]
            evidence = _build_evidence(primary, "支配前提の反転検討", now_date)
            explicit_inputs = [
                {"axis": "inversionTarget", "value": "現行バッチの暗色・対称・温帯・標準視点の反転", "decidedBy": "operator_generated", "basis": f"DS-019 INVERT seed={seed}"},
            ]

        elif op == "SERENDIPITY":
            if mr_list:
                mr_seed = mr_list[attempts % len(mr_list)]
                lid = mr_seed.get("targetLineage", lid)
                origin_method = mr_seed.get("method", "SERENDIPITY")
                if lid == "SCR" and scr_tokens is None:
                    scr_tokens = dict(SCR_TOKEN_POOL[used_scr_tokens % len(SCR_TOKEN_POOL)])
                    used_scr_tokens += 1
                proposal_id = f"exp-{lid.lower()}-ser-{_slugify(mr_seed.get('seedId', 'ext'))}-{attempts}"
                title = f"[{lid}/外部種:{origin_method}] {mr_seed['title']}"
                op_chain = [f"SERENDIPITY({origin_method}:{mr_seed.get('seedId')})"]
                search_queries = list(mr_seed.get("searchQueries", []))
                evidence = [
                    {
                        "url": mr_seed["url"],
                        "title": mr_seed["title"],
                        "domain": mr_seed["domain"],
                        "sourceKind": mr_seed.get("sourceKind", "open_archive"),
                        "fetchedAt": mr_seed.get("fetchedAt", now_date),
                        "observedTraits": mr_seed.get("observedTraits", ["外部探索由来"]),
                        "appliedTraits": mr_seed.get("appliedTraits", ["図鑑外からの新規観点追加"]),
                        "excludedTraits": mr_seed.get("excludedTraits", ["固有表現の直接複製"]),
                    }
                ]
                explicit_inputs = [
                    {"axis": "discoverySeed", "value": mr_seed.get("title", ""), "decidedBy": "operator_generated", "basis": f"metareview:{origin_method} seed={seed}"},
                ]
                approval_required = bool(mr_seed.get("approvalRequired", False))
            else:
                proposal_id = f"exp-{lid.lower()}-ser-{_slugify(primary['id'][:18])}-{seed % 1000}"
                title = f"[{lid}/外部種] {primary['nameJa']} の異分野参照探索"
                op_chain = [f"SERENDIPITY({primary['id']}:cross-domain-archive)"]
                search_queries = [f"{primary['nameJa']} museum archive diagram standard"]
                evidence = _build_evidence(primary, "外部アーカイブ起点", now_date)
                explicit_inputs = [
                    {"axis": "discoveryAxis", "value": "archive_serendipity", "decidedBy": "operator_generated", "basis": f"DS-019 SERENDIPITY seed={seed}"},
                ]

        # Enforce Zwicky CCA rules
        cca_hit = violates_cca(ctx_check, cca_rules)
        if cca_hit:
            pruned_log.append({"operator": op, "entry": primary["id"], "ruleId": cca_hit, "context": ctx_check})
            continue

        # Deduplicate by proposalId or existing board title
        if any(p["proposalId"] == proposal_id for p in proposals) or title.lower() in existing_titles:
            continue

        # Avoid duplicate lineage+op monotony if possible
        primary_dom = evidence[0]["domain"].lower() if evidence else ""
        if primary_dom:
            seen_domains.add(primary_dom)

        prop: dict[str, Any] = {
            "schemaVersion": 1,
            "proposalId": proposal_id,
            "createdAt": now_iso,
            "targetLineage": lid,
            "scope": "research",
            "title": title,
            "approvalRequired": approval_required,
            "approvalReason": approval_reason,
            "origin": {
                "method": origin_method,
                "trigger": f"catalog_expand:seed={seed}:lineage={lineage_filter}",
                "operatorChain": op_chain,
                "seed": seed,
                "searchQueries": search_queries,
            },
            "evidenceTrace": evidence,
            "decisionDecomposition": {
                "explicitInputs": explicit_inputs,
                "inheritedConstraints": _base_inherited_constraints(lid),
                "rejectedDefaults": [
                    {
                        "defaultPattern": "既存目録（natural 89.3% / en.wikipedia.org 79.1%行出現）の単純踏襲",
                        "reason": "メタレビュー監査で検出した偏りの再生産を防ぐため",
                    },
                    {
                        "defaultPattern": "暫定暗色スレート(#141920)・琥珀(#E8AA46)・英語'//'定型句",
                        "reason": "DS-019/DS-020 によりサイレント採用を禁止しているため",
                    },
                ],
                "modelDependentFills": [],
            },
            "critiqueHistory": [],
        }
        if scr_tokens is not None:
            prop["visualTokens"] = scr_tokens

        proposals.append(prop)

    return proposals, pruned_log


def _ps_quote(val: str) -> str:
    return "'" + val.replace("'", "''") + "'"


def build_board_command_script(proposals: list[dict[str, Any]], max_cards: int) -> tuple[str, list[dict[str, Any]], list[dict[str, Any]]]:
    dispatchable: list[dict[str, Any]] = []
    pending: list[dict[str, Any]] = []
    for p in proposals:
        if p.get("approvalRequired"):
            pending.append(p)
        elif len(dispatchable) < min(max_cards, HARD_AUTO_DISPATCH_CAP):
            dispatchable.append(p)
        else:
            pending.append(p)

    lines = [
        "# Auto-generated by scripts/catalog_expand.py (DS-019)",
        "# Universal Kanban dispatch: NO --kind, NO --prefer, NO model pinning (AGENTS.md 2026-12-25)",
        "$ErrorActionPreference = 'Stop'",
        f". {_ps_quote(str(CONNECTION_PS1))}",
        "$riConnection = Get-RecordinatorConnection",
        "$env:RECORDINATOR_HOME = $riConnection.Home",
        "$env:PYTHONUTF8 = '1'",
        "",
    ]
    for p in dispatchable:
        body_summary = (
            f"origin={p['origin']['method']} chain={','.join(p['origin']['operatorChain'])} "
            f"source={p['evidenceTrace'][0]['url']} provenance_id={p['proposalId']}"
        )
        done_when = f"一次資料と DS-019 経緯JSON ({p['proposalId']}) を検証し、図鑑・設計への差分または試作比較結果を記録する"
        cmd = (
            f"& $riConnection.Cli board add "
            f"--repo {_ps_quote(str(REPO_ROOT))} "
            f"--title {_ps_quote(p['title'])} "
            f"--done-when {_ps_quote(done_when)} "
            f"--for-agent claude,codex,antigravity,haiku "
            f"--review peer "
            f"--source {_ps_quote('ds019-expand:' + p['proposalId'])} "
            f"--body {_ps_quote(body_summary)}"
        )
        lines.append(cmd)
        lines.append("if ($LASTEXITCODE -ne 0) { throw \"board add failed for " + p["proposalId"] + "\" }")
        lines.append("")

    return "\n".join(lines) + "\n", dispatchable, pending


def main(argv: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser(description="VastCore DS-019 Morphological Catalog Expansion Engine")
    parser.add_argument("--lineage", default="ALL", help="Lineage ID (TER..SCR) or ALL")
    parser.add_argument("--operators", default=",".join(ALL_OPERATORS), help="Comma-separated operators")
    parser.add_argument("--seed", type=int, default=20261227, help="Deterministic seed")
    parser.add_argument("--count", type=int, default=6, help="Number of candidates to emit")
    parser.add_argument("--max-cards", type=int, default=6, help="Hard cap on Kanban auto-dispatch (max 6)")
    parser.add_argument("--metareview-seeds", help="Path to discovery-seeds.json from catalog_metareview.py")
    parser.add_argument("--out", default="D:/AI-Runs/VastCore/catalog-proposals/latest", help="Output directory")
    parser.add_argument("--emit-board-commands", action="store_true", help="Write dispatch-board.ps1 script")
    parser.add_argument("--apply-board", action="store_true", help="Validate then run dispatch-board.ps1 via Recordinator CLI")
    args = parser.parse_args(argv)

    operators = [op.strip().upper() for op in args.operators.split(",") if op.strip()]
    invalid_ops = [op for op in operators if op not in ALL_OPERATORS]
    if invalid_ops:
        print(f"ERROR: Invalid operators: {invalid_ops}", file=sys.stderr)
        return 2

    encyclopedia = json.loads(ENCYCLOPEDIA_PATH.read_text(encoding="utf-8-sig"))
    mr_seeds = None
    if args.metareview_seeds:
        mr_seeds = json.loads(Path(args.metareview_seeds).read_text(encoding="utf-8-sig"))

    proposals, pruned = generate_batch(
        encyclopedia,
        lineage_filter=args.lineage.upper(),
        operators=operators,
        seed=args.seed,
        count=max(1, args.count),
        metareview_seeds=mr_seeds,
    )

    out_dir = Path(args.out)
    out_dir.mkdir(parents=True, exist_ok=True)
    for p in proposals:
        (out_dir / f"{p['proposalId']}.json").write_text(json.dumps(p, ensure_ascii=False, indent=2), encoding="utf-8")

    summary = {
        "schemaVersion": 1,
        "generatedAt": datetime.now(timezone.utc).isoformat(),
        "seed": args.seed,
        "lineage": args.lineage.upper(),
        "operators": operators,
        "count": len(proposals),
        "ccaPrunedCount": len(pruned),
        "ccaPruned": pruned,
        "proposalIds": [p["proposalId"] for p in proposals],
    }
    (out_dir / "summary.json").write_text(json.dumps(summary, ensure_ascii=False, indent=2), encoding="utf-8")

    validation = cpp.check_paths(out_dir, batch_diversity=True)
    print(f"[EXPAND] out={out_dir} generated={len(proposals)} ccaPruned={len(pruned)} provenance={validation['status']}")
    for issue in validation["issues"]:
        print(f"  {issue['severity']} {issue['ruleId']} [{issue['proposalId']}]: {issue['message']}")

    if args.emit_board_commands or args.apply_board:
        script_text, dispatchable, pending = build_board_command_script(proposals, max_cards=min(args.max_cards, HARD_AUTO_DISPATCH_CAP))
        ps_path = out_dir / "dispatch-board.ps1"
        ps_path.write_text(script_text, encoding="utf-8-sig")
        (out_dir / "pending-approval.json").write_text(json.dumps(pending, ensure_ascii=False, indent=2), encoding="utf-8")
        print(f"  board-script={ps_path} dispatchable={len(dispatchable)} pendingApproval={len(pending)}")

        if args.apply_board:
            if validation["status"] != "PASS":
                print("ERROR: Refusing to dispatch board cards because provenance gate FAILED.", file=sys.stderr)
                return 1
            if not CONNECTION_PS1.exists():
                print(f"ERROR: Recordinator connection script missing: {CONNECTION_PS1}", file=sys.stderr)
                return 2
            res = subprocess.run(
                ["powershell", "-NoProfile", "-ExecutionPolicy", "Bypass", "-File", str(ps_path)],
                capture_output=True,
                text=True,
                encoding="utf-8",
                errors="replace",
            )
            dispatch_report = {
                "exitCode": res.returncode,
                "stdout": res.stdout,
                "stderr": res.stderr,
                "dispatchedCount": len(dispatchable) if res.returncode == 0 else 0,
            }
            (out_dir / "board-dispatch-report.json").write_text(json.dumps(dispatch_report, ensure_ascii=False, indent=2), encoding="utf-8")
            print(f"  apply-board exit={res.returncode}")
            if res.stdout.strip():
                print(res.stdout.strip()[:1200])
            if res.returncode != 0:
                if res.stderr.strip():
                    print(res.stderr.strip()[:1200], file=sys.stderr)
                return res.returncode

    return 0 if validation["status"] == "PASS" else 1


if __name__ == "__main__":
    raise SystemExit(main())
