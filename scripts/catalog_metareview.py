#!/usr/bin/env python3
"""Meta-review auditor and 7-method out-of-catalog discovery seed generator (DS-019).

Audits:
- docs/02_design/asset-encyclopedia.json
- docs/02_design/environment-props-catalog.json (props + worldMatrix bias/concentration)
- docs/02_design/environment-readiness.json
- Optional --proposals-dir (batch visual/structural convergence & provenance)

Outputs:
- audit.json
- report.md
- discovery-seeds.json (consumable by scripts/catalog_expand.py --metareview-seeds)

Usage:
    python scripts/catalog_metareview.py --audit [--proposals-dir <dir>] [--seed 20261227] [--live-random-web] --out <dir>
"""
from __future__ import annotations

import argparse
import collections
import json
import math
import random
import sys
import urllib.error
import urllib.request
from datetime import datetime, timezone
from pathlib import Path
from typing import Any
from urllib.parse import urlparse

REPO_ROOT = Path(__file__).resolve().parent.parent
ENCYCLOPEDIA_PATH = REPO_ROOT / "docs/02_design/asset-encyclopedia.json"
PROPS_CATALOG_PATH = REPO_ROOT / "docs/02_design/environment-props-catalog.json"
READINESS_PATH = REPO_ROOT / "docs/02_design/environment-readiness.json"

SCRIPT_DIR = Path(__file__).resolve().parent
if str(SCRIPT_DIR) not in sys.path:
    sys.path.insert(0, str(SCRIPT_DIR))

import check_proposal_provenance as cpp  # noqa: E402


def _read_json(path: Path) -> dict[str, Any]:
    return json.loads(path.read_text(encoding="utf-8-sig"))


def _entropy(counts: collections.Counter[str]) -> float:
    total = sum(counts.values())
    if total <= 0:
        return 0.0
    h = 0.0
    for c in counts.values():
        p = c / total
        if p > 0:
            h -= p * math.log2(p)
    return round(h, 3)


def _domain_of(url: str) -> str:
    try:
        return urlparse(url).netloc.lower()
    except ValueError:
        return ""


def audit_world_matrix(props_catalog: dict[str, Any]) -> dict[str, Any]:
    wm = props_catalog.get("worldMatrix", {})
    rows = wm.get("rows", []) if isinstance(wm, dict) else []
    land_use_counts: collections.Counter[str] = collections.Counter()
    domain_counts: collections.Counter[str] = collections.Counter()
    biome_counts: collections.Counter[str] = collections.Counter()
    layer_counts: collections.Counter[str] = collections.Counter()
    supply_counts: collections.Counter[str] = collections.Counter()

    for r in rows:
        land_use_counts[str(r.get("landUse", "unknown"))] += 1
        layer_counts[str(r.get("layer", "unknown"))] += 1
        supply_counts[str(r.get("supply", "unknown"))] += 1
        for b in r.get("biomes", []):
            biome_counts[str(b)] += 1
        for src in r.get("sources", []):
            dom = _domain_of(str(src))
            if dom:
                domain_counts[dom] += 1

    total_rows = len(rows)
    top_land, top_land_n = land_use_counts.most_common(1)[0] if land_use_counts else ("none", 0)
    top_dom, top_dom_n = domain_counts.most_common(1)[0] if domain_counts else ("none", 0)
    rows_with_top_dom = 0
    if top_dom != "none":
        for r in rows:
            if any(_domain_of(str(s)) == top_dom for s in r.get("sources", [])):
                rows_with_top_dom += 1

    total_refs = sum(domain_counts.values())
    all_land_uses = set(wm.get("landUses", []))
    covered_land_uses = set(land_use_counts.keys())
    missing_land_uses = sorted(all_land_uses - covered_land_uses)

    alerts: list[dict[str, Any]] = []
    if total_rows > 0 and top_land_n / total_rows >= 0.70:
        alerts.append(
            {
                "id": "WM_LANDUSE_CONCENTRATION",
                "severity": "HIGH",
                "detail": f"worldMatrix landUse '{top_land}' accounts for {top_land_n}/{total_rows} rows ({top_land_n/total_rows:.1%}); missing={missing_land_uses}",
            }
        )
    if total_rows > 0 and rows_with_top_dom / total_rows >= 0.70:
        alerts.append(
            {
                "id": "WM_SOURCE_MONOCULTURE",
                "severity": "HIGH",
                "detail": f"Domain '{top_dom}' appears in {rows_with_top_dom}/{total_rows} worldMatrix rows ({rows_with_top_dom/total_rows:.1%}); raw ref share={top_dom_n}/{total_refs} ({top_dom_n/max(1,total_refs):.1%})",
            }
        )
    if missing_land_uses:
        alerts.append(
            {
                "id": "WM_EMPTY_LANDUSES",
                "severity": "MEDIUM",
                "detail": f"Declared landUses with zero rows: {missing_land_uses}",
            }
        )

    return {
        "totalRows": total_rows,
        "landUseCounts": dict(land_use_counts),
        "missingLandUses": missing_land_uses,
        "topLandUse": top_land,
        "topLandUseShare": round(top_land_n / max(1, total_rows), 4),
        "domainEntropyBits": _entropy(domain_counts),
        "topDomain": top_dom,
        "topDomainRefShare": round(top_dom_n / max(1, total_refs), 4),
        "rowsContainingTopDomain": rows_with_top_dom,
        "rowsContainingTopDomainShare": round(rows_with_top_dom / max(1, total_rows), 4),
        "topDomains": domain_counts.most_common(10),
        "biomeCounts": dict(biome_counts),
        "layerCounts": dict(layer_counts),
        "supplyCounts": dict(supply_counts),
        "alerts": alerts,
    }


def audit_encyclopedia(encyclopedia: dict[str, Any]) -> dict[str, Any]:
    lineage_summary: list[dict[str, Any]] = []
    domain_counts: collections.Counter[str] = collections.Counter()
    status_totals: collections.Counter[str] = collections.Counter()
    region_counts: collections.Counter[str] = collections.Counter()
    climate_counts: collections.Counter[str] = collections.Counter()
    gaps: list[str] = []

    for lin in encyclopedia.get("lineages", []):
        lid = lin["id"]
        entries = lin.get("entries", [])
        st: collections.Counter[str] = collections.Counter()
        for e in entries:
            s = str(e.get("repoStatus", "unknown"))
            st[s] += 1
            status_totals[s] += 1
            if s == "unexplored_gap":
                gaps.append(f"{lid}:{e.get('id')} ({e.get('nameJa')})")
            for ref in e.get("references", []):
                dom = str(ref.get("domain") or _domain_of(str(ref.get("url", "")))).lower()
                if dom:
                    domain_counts[dom] += 1
            ctx = e.get("context", {})
            for r in ctx.get("regions", []):
                region_counts[str(r)] += 1
            for c in ctx.get("climates", []):
                climate_counts[str(c)] += 1
        lineage_summary.append(
            {
                "id": lid,
                "nameJa": lin.get("nameJa"),
                "entryCount": len(entries),
                "axesCount": len(lin.get("morphologicalAxes", {})),
                "statusBreakdown": dict(st),
            }
        )

    total_refs = sum(domain_counts.values())
    top_dom, top_dom_n = domain_counts.most_common(1)[0] if domain_counts else ("none", 0)
    return {
        "lineageCount": len(lineage_summary),
        "totalEntries": sum(x["entryCount"] for x in lineage_summary),
        "statusTotals": dict(status_totals),
        "lineageSummary": lineage_summary,
        "domainEntropyBits": _entropy(domain_counts),
        "uniqueDomains": len(domain_counts),
        "topDomain": top_dom,
        "topDomainShare": round(top_dom_n / max(1, total_refs), 4),
        "unexploredGaps": gaps,
        "climateCounts": dict(climate_counts),
        "regionCounts": dict(region_counts),
    }


def _fetch_live_random_wikimedia(limit: int = 3) -> list[dict[str, Any]]:
    url = (
        "https://commons.wikimedia.org/w/api.php"
        f"?action=query&generator=random&grnnamespace=6&grnlimit={limit}"
        "&prop=imageinfo&iiprop=url|mime&format=json"
    )
    req = urllib.request.Request(url, headers={"User-Agent": "VastCoreCatalogMetaReview/1.0"})
    try:
        with urllib.request.urlopen(req, timeout=8) as resp:
            payload = json.loads(resp.read().decode("utf-8"))
        pages = payload.get("query", {}).get("pages", {})
        hits: list[dict[str, Any]] = []
        for _, p in pages.items():
            info = (p.get("imageinfo") or [{}])[0]
            page_url = info.get("descriptionurl") or f"https://commons.wikimedia.org/wiki/{p.get('title', '').replace(' ', '_')}"
            hits.append(
                {
                    "title": str(p.get("title", "")),
                    "url": str(page_url),
                    "domain": "commons.wikimedia.org",
                    "mime": str(info.get("mime", "")),
                }
            )
        return hits
    except (OSError, urllib.error.URLError, json.JSONDecodeError, ValueError):
        return []


def build_discovery_seeds(
    encyclopedia: dict[str, Any],
    wm_audit: dict[str, Any],
    enc_audit: dict[str, Any],
    seed: int,
    live_random_web: bool = False,
) -> dict[str, Any]:
    rng = random.Random(seed)
    now_date = datetime.now(timezone.utc).strftime("%Y-%m-%d")
    playbooks = {p["id"]: p for p in encyclopedia.get("discoveryPlaybooks", [])}

    seeds: list[dict[str, Any]] = []

    # 1. WEB-RAND-ARCHIVE
    pb1 = playbooks.get("WEB-RAND-ARCHIVE", {})
    endpoints = list(pb1.get("endpoints", []))
    chosen_ep = rng.choice(endpoints) if endpoints else {"name": "David Rumsey Map Collection", "url": "https://www.davidrumsey.com/"}
    live_hits = _fetch_live_random_wikimedia(3) if live_random_web else []
    seeds.append(
        {
            "seedId": f"seed-web-rand-{seed}",
            "method": "WEB-RAND-ARCHIVE",
            "targetLineage": rng.choice(["TER", "ARC", "INF", "MEG", "SCR"]),
            "title": f"公開アーカイブランダム抽出: {chosen_ep['name']}",
            "url": chosen_ep["url"],
            "domain": _domain_of(chosen_ep["url"]) or "davidrumsey.com",
            "sourceKind": "open_archive",
            "fetchedAt": now_date,
            "searchQueries": [
                f"{chosen_ep['name']} morphological structure survey",
                "historical topographic relief marginalia specimen plate",
            ],
            "observedTraits": [
                f"抽出元 {chosen_ep['name']} の未網羅分類からのランダム標本"
                + (f"（実取得 {len(live_hits)} 件）" if live_hits else "（オフライン決定論シード）")
            ],
            "appliedTraits": ["既存目録にない形態・配置・記号文法を1軸以上抽出して図鑑候補化する"],
            "excludedTraits": ["固有名・著作権のある個別作品意匠の直接複製"],
            "liveHits": live_hits,
            "approvalRequired": False,
        }
    )

    # 2. RAND-COORD-EO
    pb2 = playbooks.get("RAND-COORD-EO", {})
    strata = list(pb2.get("strata", []))
    chosen_zone = rng.choice(strata) if strata else {"zone": "Dfc_subarctic_siberia", "latRange": [58.0, 67.0], "lonRange": [85.0, 145.0]}
    lat = round(rng.uniform(chosen_zone["latRange"][0], chosen_zone["latRange"][1]), 3)
    lon = round(rng.uniform(chosen_zone["lonRange"][0], chosen_zone["lonRange"][1]), 3)
    eo_url = f"https://www.openstreetmap.org/#map=11/{lat}/{lon}"
    seeds.append(
        {
            "seedId": f"seed-rand-coord-{seed}",
            "method": "RAND-COORD-EO",
            "targetLineage": "ECO" if "subarctic" in chosen_zone["zone"] or "tropical" in chosen_zone["zone"] else "TER",
            "title": f"未網羅気候帯ランダム座標観測: {chosen_zone['zone']} ({lat}, {lon})",
            "url": eo_url,
            "domain": "openstreetmap.org",
            "sourceKind": "field_observation",
            "fetchedAt": now_date,
            "coordinates": {"zone": chosen_zone["zone"], "lat": lat, "lon": lon},
            "searchQueries": [
                f"{chosen_zone['zone']} landform settlement road hydrology pattern",
                f"satellite morphology {lat} {lon}",
            ],
            "observedTraits": [f"気候帯 {chosen_zone['zone']} の緯度経度 ({lat}, {lon}) における水系・植生・土地利用パターン"],
            "appliedTraits": ["既存 worldMatrix の natural/温帯偏重を崩す地形・植生・集落境界条件の抽出"],
            "excludedTraits": ["実在地点の地図タイル画像そのものの転用"],
            "approvalRequired": False,
        }
    )

    # 3. DISCIPLINE-PORT
    pb3 = playbooks.get("DISCIPLINE-PORT", {})
    disciplines = list(pb3.get("disciplines", []))
    chosen_disc = rng.choice(disciplines) if disciplines else {"domain": "nautical_chart", "label": "海図・水深等深線と灯標記号", "url": "https://www1.kaiho.mlit.go.jp/KAIYO/syoukai/kaizu.html"}
    seeds.append(
        {
            "seedId": f"seed-discipline-{seed}",
            "method": "DISCIPLINE-PORT",
            "targetLineage": "SCR" if chosen_disc["domain"] in ("nautical_chart", "railway_diagram", "aviation_efis", "museum_placard") else "ARC",
            "title": f"異分野設計言語移植: {chosen_disc['label']}",
            "url": chosen_disc["url"],
            "domain": _domain_of(chosen_disc["url"]) or "kaiho.mlit.go.jp",
            "sourceKind": "official_standard",
            "fetchedAt": now_date,
            "searchQueries": [f"{chosen_disc['label']} 記号 階層 レイアウト 基準"],
            "observedTraits": [f"{chosen_disc['label']} における視認距離別記号体系・線幅階層・外周整飾"],
            "appliedTraits": ["ゲームUI/3D既定の装飾を捨て、専門領域の明快な構造文法だけを移植"],
            "excludedTraits": ["機関ロゴ・固有用語・印刷紙面固定余白"],
            "approvalRequired": False,
        }
    )

    # 4. OBLIQUE-DISRUPT
    pb4 = playbooks.get("OBLIQUE-DISRUPT", {})
    cards = list(pb4.get("cards", []))
    chosen_card = rng.choice(cards) if cards else "すべての四角い枠線と角丸を削除し、文字サイズ・太さ・0.5px罫線・余白のみで情報階層を組む"
    seeds.append(
        {
            "seedId": f"seed-oblique-{seed}",
            "method": "OBLIQUE-DISRUPT",
            "targetLineage": "SCR",
            "title": "制約破壊カードによる既存共通項の強制排除",
            "url": "https://www.edwardtufte.com/book/the-visual-display-of-quantitative-information/",
            "domain": "edwardtufte.com",
            "sourceKind": "design_treatise",
            "fetchedAt": now_date,
            "constraintCard": chosen_card,
            "searchQueries": ["Tufte data-ink ratio minimal non-box UI hierarchy"],
            "observedTraits": [f"強制制約: {chosen_card}"],
            "appliedTraits": ["直近提案バッチの共通デフォルト（角丸・暗色・枠線過多）を構造レベルで破壊"],
            "excludedTraits": ["可読性・アクセシビリティ標的寸法（WCAG 2.5.8）を損なう過度な縮小"],
            "approvalRequired": False,
        }
    )

    # 5. COUNTER-EXAMPLE
    pb5 = playbooks.get("COUNTER-EXAMPLE", {})
    cases = list(pb5.get("cases", []))
    chosen_case = rng.choice(cases) if cases else "高輝度雪原/白亜崖でのUI白文字消失"
    seeds.append(
        {
            "seedId": f"seed-counter-{seed}",
            "method": "COUNTER-EXAMPLE",
            "targetLineage": "SCR",
            "title": f"極端反例ストレステスト: {chosen_case}",
            "url": "https://www.w3.org/TR/WCAG22/",
            "domain": "w3.org",
            "sourceKind": "official_standard",
            "fetchedAt": now_date,
            "searchQueries": ["WCAG 2.2 contrast dynamic background snow foliage HUD legibility"],
            "observedTraits": [f"現行UI/表現が破綻しやすい極端条件: {chosen_case}"],
            "appliedTraits": ["動的背景・長文日本語・色覚多様性下で破綻しない適応コントラスト構造を設計"],
            "excludedTraits": ["単一の暗背景スクリーンショットだけで合格とする評価法"],
            "approvalRequired": False,
        }
    )

    # 6. CULTURAL-ERA-SWEEP
    pb6 = playbooks.get("CULTURAL-ERA-SWEEP", {})
    targets = list(pb6.get("targets", []))
    chosen_target = rng.choice(targets) if targets else "中東・北アフリカの版築・中庭・風採塔・階段井戸"
    seeds.append(
        {
            "seedId": f"seed-cultural-{seed}",
            "method": "CULTURAL-ERA-SWEEP",
            "targetLineage": "ARC" if "版築" in chosen_target or "里山" in chosen_target or "石段" in chosen_target else "INF",
            "title": f"非欧米・歴史時代走査: {chosen_target}",
            "url": "https://whc.unesco.org/en/list/",
            "domain": "whc.unesco.org",
            "sourceKind": "primary_reference",
            "fetchedAt": now_date,
            "searchQueries": [f"{chosen_target} 建築形態 気候適応 配置"],
            "observedTraits": [
                f"worldMatrix の natural 占有率 {wm_audit['topLandUseShare']:.0%} を崩す文化・時代軸: {chosen_target}"
            ],
            "appliedTraits": ["土地利用（village/farmland/industrial）と非欧米の空間構成・材料文法を追加"],
            "excludedTraits": ["特定の宗教・文化記号の表層的ステレオタイプ模倣"],
            "approvalRequired": False,
        }
    )

    # 7. NEGATIVE-SPACE-SUBTRACT
    pb7 = playbooks.get("NEGATIVE-SPACE-SUBTRACT", {})
    checks = list(pb7.get("checks", []))
    chosen_check = rng.choice(checks) if checks else "パネル背景のぼかし（backdrop-filter）を切っても読めるか"
    seeds.append(
        {
            "seedId": f"seed-subtract-{seed}",
            "method": "NEGATIVE-SPACE-SUBTRACT",
            "targetLineage": "SCR",
            "title": "引き算・冗長構造の削除監査",
            "url": "https://www.vitsoe.com/gb/about/good-design",
            "domain": "vitsoe.com",
            "sourceKind": "design_treatise",
            "fetchedAt": now_date,
            "searchQueries": ["Dieter Rams less but better subtractive interface design"],
            "observedTraits": [f"検証問: {chosen_check}"],
            "appliedTraits": ["二重装飾（枠＋影＋ぼかし）や重複情報表示を削り Data-Ink 比を引き上げる"],
            "excludedTraits": ["必要な操作ヒント・復帰ボタン・アクセシビリティ情報の削除"],
            "approvalRequired": False,
        }
    )

    return {
        "schemaVersion": 1,
        "generatedAt": datetime.now(timezone.utc).isoformat(),
        "seed": seed,
        "triggerAlerts": [a["id"] for a in wm_audit.get("alerts", [])],
        "unexploredGapsCount": len(enc_audit.get("unexploredGaps", [])),
        "seeds": seeds,
    }


def render_markdown(audit: dict[str, Any]) -> str:
    wm = audit["worldMatrixAudit"]
    enc = audit["encyclopediaAudit"]
    lines = [
        "# VastCore メタレビュー監査レポート（DS-019）",
        "",
        f"- 生成日時: {audit['generatedAt']}",
        f"- 監査シード: `{audit['seed']}`",
        f"- 図鑑系統数: {enc['lineageCount']} / 収載エントリ: {enc['totalEntries']} / 未開拓ギャップ: {len(enc['unexploredGaps'])}",
        f"- 図鑑出典ドメイン数: {enc['uniqueDomains']}（シャノンエントロピー: `{enc['domainEntropyBits']} bit`、最頻 `{enc['topDomain']}` `{enc['topDomainShare']:.1%}`）",
        "",
        "## 1. 既存 worldMatrix（DS-011）の偏り監査",
        "",
        f"- 総行数: {wm['totalRows']}",
        f"- 最頻 landUse: `{wm['topLandUse']}`（`{wm['topLandUseShare']:.1%}`） / 行ゼロの landUse: `{wm['missingLandUses']}`",
        f"- 出典ドメイン多様性: `{wm['domainEntropyBits']} bit` / 最頻 `{wm['topDomain']}`（参照比率 `{wm['topDomainRefShare']:.1%}`、行出現率 **`{wm['rowsContainingTopDomainShare']:.1%}`**）",
        "",
    ]
    for a in wm["alerts"]:
        lines.append(f"- **[{a['severity']}] {a['id']}**: {a['detail']}")

    lines += ["", "## 2. 全10大系統の網羅状況", "", "| 系統 | 名称 | エントリ数 | 軸数 | 状態内訳 |", "|---|---|---|---|---|"]
    for row in enc["lineageSummary"]:
        lines.append(f"| `{row['id']}` | {row['nameJa']} | {row['entryCount']} | {row['axesCount']} | `{row['statusBreakdown']}` |")

    if enc["unexploredGaps"]:
        lines += ["", "## 3. 未開拓ギャップ（unexplored_gap）", ""]
        for g in enc["unexploredGaps"]:
            lines.append(f"- {g}")

    if audit.get("proposalBatchAudit"):
        pa = audit["proposalBatchAudit"]
        lines += [
            "",
            "## 4. 提案バッチ監査",
            "",
            f"- 対象: `{pa['target']}`",
            f"- 判定: **`{pa['status']}`**（errors={pa['errorCount']}, warnings={pa['warningCount']}）",
            f"- バッチ統計: `{pa['batchStats']}`",
        ]

    lines += ["", "## 5. 目録外探索シード（7手法）", "", "| 手法 | 対象系統 | タイトル | 参照ドメイン |", "|---|---|---|---|"]
    for s in audit["discoverySeeds"]["seeds"]:
        lines.append(f"| `{s['method']}` | `{s['targetLineage']}` | {s['title']} | `{s['domain']}` |")

    return "\n".join(lines) + "\n"


def run_audit(
    out_dir: Path,
    seed: int = 20261227,
    proposals_dir: Path | None = None,
    live_random_web: bool = False,
) -> dict[str, Any]:
    encyclopedia = _read_json(ENCYCLOPEDIA_PATH)
    props_catalog = _read_json(PROPS_CATALOG_PATH)
    readiness = _read_json(READINESS_PATH)

    wm_audit = audit_world_matrix(props_catalog)
    enc_audit = audit_encyclopedia(encyclopedia)
    prop_batch_audit = None
    if proposals_dir and proposals_dir.exists():
        prop_batch_audit = cpp.check_paths(proposals_dir, batch_diversity=True)

    discovery_seeds = build_discovery_seeds(
        encyclopedia, wm_audit, enc_audit, seed=seed, live_random_web=live_random_web
    )

    audit = {
        "schemaVersion": 1,
        "generatedAt": datetime.now(timezone.utc).isoformat(),
        "seed": seed,
        "worldMatrixAudit": wm_audit,
        "encyclopediaAudit": enc_audit,
        "readinessBiomesCount": len(readiness.get("biomes", [])),
        "testedDecisionsCount": len(readiness.get("testedDecisions", [])),
        "proposalBatchAudit": prop_batch_audit,
        "discoverySeeds": discovery_seeds,
    }

    out_dir.mkdir(parents=True, exist_ok=True)
    (out_dir / "audit.json").write_text(json.dumps(audit, ensure_ascii=False, indent=2), encoding="utf-8")
    (out_dir / "discovery-seeds.json").write_text(json.dumps(discovery_seeds, ensure_ascii=False, indent=2), encoding="utf-8")
    (out_dir / "report.md").write_text(render_markdown(audit), encoding="utf-8")
    return audit


def main(argv: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser(description="VastCore DS-019 Meta-Review Auditor & Discovery Seed Generator")
    parser.add_argument("--audit", action="store_true", help="Run full meta-review audit")
    parser.add_argument("--proposals-dir", help="Optional proposals directory to check for convergence")
    parser.add_argument("--seed", type=int, default=20261227, help="Deterministic RNG seed")
    parser.add_argument("--live-random-web", action="store_true", help="Attempt read-only Wikimedia Commons random query")
    parser.add_argument("--out", default="D:/AI-Runs/VastCore/catalog-metareview/latest", help="Output directory")
    args = parser.parse_args(argv)

    if not args.audit:
        parser.print_help()
        return 2

    out_dir = Path(args.out)
    pdir = Path(args.proposals_dir) if args.proposals_dir else None
    audit = run_audit(out_dir, seed=args.seed, proposals_dir=pdir, live_random_web=args.live_random_web)
    wm = audit["worldMatrixAudit"]
    enc = audit["encyclopediaAudit"]
    print(f"[META-REVIEW] out={out_dir}")
    print(f"  encyclopedia: lineages={enc['lineageCount']} entries={enc['totalEntries']} domains={enc['uniqueDomains']} entropy={enc['domainEntropyBits']} bits gaps={len(enc['unexploredGaps'])}")
    print(f"  worldMatrix: rows={wm['totalRows']} topLandUse={wm['topLandUse']}({wm['topLandUseShare']:.1%}) topDomain={wm['topDomain']}(rows={wm['rowsContainingTopDomainShare']:.1%})")
    print(f"  discoverySeeds: {len(audit['discoverySeeds']['seeds'])} generated (7-method playbook)")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
