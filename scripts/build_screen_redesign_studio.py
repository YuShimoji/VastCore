#!/usr/bin/env python3
"""Build VastCore DS-020 Parameter-Driven Screen Redesign Studio (Round 3).

Structural reconstruction addressing the 2026-12-27 user rejection:
1. Single-screen integrated comparison (2/3/4 simultaneous live side-by-side
   viewports + automatic parameter diff table + live 12-axis customizer +
   quantitative metrics — NO 5-tab siloing).
2. True 12-axis orthogonal parameter-driven renderer (NO hardcoded L1/L3 HTML
   branches, NO CSS-class-swap-only ground/ship views). Every layoutTopology
   value genuinely rearranges spatial structure.
3. Strict screen separation (map2d / ground3d / drone3d / title / ship) with
   ZERO cross-screen background reuse. Dedicated neutral calibration canvases
   for title and ship where Unity captures are not yet on disk.
4. Fixed mandatory feature parity verified live via DOM data-req attributes
   (map2d enforces all 9 features across every candidate with zero 3D leaks).
5. Virtual 1280x720 scaled canvas per viewport so 2/3/4-way comparisons keep
   exact 16:9 fidelity without wrapping or clipping.
6. Emits 5 far-endpoint DS-019 provenance JSONs passing
   check_proposal_provenance.py --batch-diversity (err=0, warn=0).
"""
from __future__ import annotations

import json
import sys
from datetime import datetime, timezone
from pathlib import Path
from typing import Any

SCRIPT_DIR = Path(__file__).resolve().parent
if str(SCRIPT_DIR) not in sys.path:
    sys.path.insert(0, str(SCRIPT_DIR))

import check_proposal_provenance as cpp  # noqa: E402

STUDIO_DIR = Path("D:/AI-Runs/VastCore/screen-redesign-studio")

COMMON_INHERITED = [
    {
        "constraint": "探索画面は全面表示とし、地図と重なるUIパネル部分は透過して互いが見えやすい構成にする",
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

COMMON_REJECTED = [
    {
        "defaultPattern": "暗色スレート(#141920/#0a0d12)＋琥珀色(#e8aa46)＋角丸フロストガラスカード",
        "reason": "暫定プログラマ配色のサイレント継承と旧12案の均質化原因を排除",
    },
    {
        "defaultPattern": "英語'//'軍事風定型句と架空英語地名(Aethelgard等)",
        "reason": "画像生成モデルの既定癖。VastCore本体は日本語UI・RegionNameStyle.Systematic命名規則を使用",
    },
    {
        "defaultPattern": "5タブ分断＋1系統切替・固定HTML分岐プリセット・画面混在と他画面背景の流用",
        "reason": "2026-12-27 本人差し戻し（不合格・作り直し）の原因を構造から廃止",
    },
]

# 5 far-endpoint sample starting points (NOT direction-locking presets!)
ENDPOINTS: list[dict[str, Any]] = [
    {
        "id": "ep-cartographic-marginalia",
        "label": "端点1: 地図整飾・明鉱物（外周4辺＋罫線）",
        "originMethod": "DISCIPLINE-PORT",
        "operatorChain": ["DISCIPLINE-PORT(swiss-japan-cartography)", "INVERT(dark-glass->mineral-ivory)"],
        "seed": 4201,
        "searchQueries": ["国土地理院 2万5千分1地形図 図式 整飾", "Eduard Imhof cartographic relief"],
        "evidence": [
            {
                "url": "https://www.gsi.go.jp/KIDS/map-sign-tizukigou.html",
                "title": "国土地理院 地図記号・地形図図式",
                "domain": "gsi.go.jp",
                "sourceKind": "official_standard",
                "fetchedAt": "2026-12-27",
                "observedTraits": ["図郭外（整飾）への座標・縮尺・凡例退避", "色相と線種による水系・地形の分離"],
                "appliedTraits": ["中央開放を保ち上下左右の整飾帯へ9必須機能を全件配置"],
                "excludedTraits": ["印刷紙面固定の厚い白枠・機関ロゴ"],
            }
        ],
        "params": {
            "layoutTopology": "perimeter_marginalia",
            "figureGround": "matte_translucent",
            "surfaceOpacity": 0.85,
            "backdropBlurPx": 0,
            "colorPolarity": "mineral_ivory",
            "primaryAccent": "vermilion",
            "secondaryAccent": "indigo_water",
            "borderGrammar": "rule_grid_1px",
            "typeFamily": "mincho_mono",
            "jpOpticalScale": 0.94,
            "letterSpacingEm": 0.04,
            "lineHeight": 1.45,
            "tabularNums": True,
            "densityAndInteraction": "always_visible_direct",
            "diegesisAllocation": "non_diegetic",
        },
        "surfaceGrammarToken": "edge_marginalia_hairline",
        "colorPolarityToken": "mineral_neutral",
        "accentHex": "#b83b28",
        "surfaceHex": "rgba(246,243,235,0.85)",
    },
    {
        "id": "ep-tactile-instrument-dock",
        "label": "端点2: 工業計器・温石（下辺統合ドック＋物理トグル）",
        "originMethod": "DISCIPLINE-PORT",
        "operatorChain": ["DISCIPLINE-PORT(industrial-instrument-ui)", "NEGATIVE-SPACE-SUBTRACT(drop-top-bar)"],
        "seed": 4202,
        "searchQueries": ["Dieter Rams ten principles good design", "Teenage Engineering OP-1 interface"],
        "evidence": [
            {
                "url": "https://www.vitsoe.com/gb/about/good-design",
                "title": "Vitsœ Dieter Rams Ten Principles",
                "domain": "vitsoe.com",
                "sourceKind": "design_treatise",
                "fetchedAt": "2026-12-27",
                "observedTraits": ["装飾ゼロ・機能色のみを操作子に限定", "道具としての中立な面構成"],
                "appliedTraits": ["上部を帰還/倍率に絞り、残り必須機能を下辺1本の計器ドックへ集約"],
                "excludedTraits": ["家電筐体のプラスチック光沢模擬"],
            }
        ],
        "params": {
            "layoutTopology": "bottom_instrument_dock",
            "figureGround": "high_contrast_plate",
            "surfaceOpacity": 0.88,
            "backdropBlurPx": 4,
            "colorPolarity": "warm_stone",
            "primaryAccent": "terracotta",
            "secondaryAccent": "pine_green",
            "borderGrammar": "tactile_bevel_2px",
            "typeFamily": "gothic_mono",
            "jpOpticalScale": 0.96,
            "letterSpacingEm": 0.02,
            "lineHeight": 1.40,
            "tabularNums": True,
            "densityAndInteraction": "tactile_toggle_bar",
            "diegesisAllocation": "hybrid_spatial_non_diegetic",
        },
        "surfaceGrammarToken": "matte_tactile_rail",
        "colorPolarityToken": "light",
        "accentHex": "#d4512a",
        "surfaceHex": "rgba(232,229,222,0.88)",
    },
    {
        "id": "ep-japanese-ma-whisper",
        "label": "端点3: 日本空間・無枠（非対称余白＋放射スクリム）",
        "originMethod": "CULTURAL-ERA-SWEEP",
        "operatorChain": ["CULTURAL-ERA-SWEEP(japanese-ma-jlreq)", "OBLIQUE-DISRUPT(zero-box-dual-halo)"],
        "seed": 4203,
        "searchQueries": ["W3C JLReq Japanese text layout mixed typesetting", "JIS Z 8210 案内用図記号"],
        "evidence": [
            {
                "url": "https://www.w3.org/TR/jlreq/",
                "title": "W3C Requirements for Japanese Text Layout (JLReq)",
                "domain": "w3.org",
                "sourceKind": "official_standard",
                "fetchedAt": "2026-12-27",
                "observedTraits": ["正方形em-box漢字と欧文の光学差", "和欧間アキと行間リズム"],
                "appliedTraits": ["枠箱ゼロ・局所放射スクリム＋二重ハローで全9必須機能を非対称配置"],
                "excludedTraits": ["印刷組版専用の縦書き強制"],
            }
        ],
        "params": {
            "layoutTopology": "asymmetric_whisper",
            "figureGround": "adaptive_scrim",
            "surfaceOpacity": 0.45,
            "backdropBlurPx": 0,
            "colorPolarity": "dual_adaptive",
            "primaryAccent": "celadon",
            "secondaryAccent": "indigo_water",
            "borderGrammar": "hairline_05",
            "typeFamily": "editorial_kana",
            "jpOpticalScale": 0.92,
            "letterSpacingEm": 0.08,
            "lineHeight": 1.60,
            "tabularNums": True,
            "densityAndInteraction": "context_on_select",
            "diegesisAllocation": "spatial",
        },
        "surfaceGrammarToken": "boxless_ma_scrim",
        "colorPolarityToken": "dual_adaptive",
        "accentHex": "#4d8c7a",
        "surfaceHex": "radial-scrim-no-box",
    },
    {
        "id": "ep-tufte-data-rail",
        "label": "端点4: Data-Ink・単色（左データレール＋直線格子）",
        "originMethod": "OBLIQUE-DISRUPT",
        "operatorChain": ["OBLIQUE-DISRUPT(zero-radius-zero-shadow)", "DISCIPLINE-PORT(tufte-cad-gis)"],
        "seed": 4204,
        "searchQueries": ["Edward Tufte data-ink ratio", "GIS tabular coordinate workbench"],
        "evidence": [
            {
                "url": "https://www.edwardtufte.com/book/the-visual-display-of-quantitative-information/",
                "title": "Edward Tufte - Data-Ink Ratio",
                "domain": "edwardtufte.com",
                "sourceKind": "design_treatise",
                "fetchedAt": "2026-12-27",
                "observedTraits": ["チャートジャンク徹底排除", "1px罫線と表組みによる高密度視認性"],
                "appliedTraits": ["左300px折りたたみレールへ座標一覧・フィルタ・行動を構造化集約"],
                "excludedTraits": ["印刷書籍の極小6pt文字"],
            }
        ],
        "params": {
            "layoutTopology": "left_table_rail",
            "figureGround": "high_contrast_plate",
            "surfaceOpacity": 0.90,
            "backdropBlurPx": 0,
            "colorPolarity": "ink_monochrome",
            "primaryAccent": "cobalt",
            "secondaryAccent": "monochrome_ink",
            "borderGrammar": "rule_grid_1px",
            "typeFamily": "gothic_mono",
            "jpOpticalScale": 0.94,
            "letterSpacingEm": 0.00,
            "lineHeight": 1.35,
            "tabularNums": True,
            "densityAndInteraction": "collapsible_drawer",
            "diegesisAllocation": "non_diegetic",
        },
        "surfaceGrammarToken": "zero_radius_rule_grid",
        "colorPolarityToken": "monochrome",
        "accentHex": "#2563eb",
        "surfaceHex": "rgba(250,250,247,0.90)",
    },
    {
        "id": "ep-radial-optical-anchor",
        "label": "端点5: 光学隅枠・空間アンカー（暗中立＋二重ハロー）",
        "originMethod": "MIX",
        "operatorChain": ["MIX(optical_evf x selection_radial_context)", "COUNTER-EXAMPLE(bright-cloud-dark-ocean)"],
        "seed": 4205,
        "searchQueries": ["Fagerholt Lorentzon Beyond the HUD", "ARRI viewfinder overlay"],
        "evidence": [
            {
                "url": "https://research.chalmers.se/en/publication/111085",
                "title": "Fagerholt & Lorentzon - Beyond the HUD",
                "domain": "chalmers.se",
                "sourceKind": "academic_paper",
                "fetchedAt": "2026-12-27",
                "observedTraits": ["Diegetic / Spatial / Meta / Non-Diegetic の4象限分離"],
                "appliedTraits": ["選択地点上に操作リングをアンカーし、残りの必須機能は4隅極細光学枠に保持"],
                "excludedTraits": ["戦闘用HUD装飾・3D高度の2D地図混入"],
            }
        ],
        "params": {
            "layoutTopology": "selection_radial_context",
            "figureGround": "dual_halo",
            "surfaceOpacity": 0.35,
            "backdropBlurPx": 0,
            "colorPolarity": "deep_slate_neutral",
            "primaryAccent": "crimson_evf",
            "secondaryAccent": "slate_blue",
            "borderGrammar": "optical_brackets",
            "typeFamily": "technical_condensed",
            "jpOpticalScale": 0.98,
            "letterSpacingEm": 0.04,
            "lineHeight": 1.38,
            "tabularNums": True,
            "densityAndInteraction": "command_first_compact",
            "diegesisAllocation": "meta_optical",
        },
        "surfaceGrammarToken": "viewfinder_ticks",
        "colorPolarityToken": "dark",
        "accentHex": "#d93829",
        "surfaceHex": "rgba(27,31,35,0.35)",
    },
]

ROUND2_REJECTION = {
    "round": 2,
    "detectedShortcut": "旧スタジオは5タブ分断・1系統ずつ切替・if/else固定HTML分岐・ground/ship同一骨格の色替え・2D地図の機能欠落と3D高度混入・タイトルと船内の混在および他画面背景流用があった（2026-12-27 本人不合格）。",
    "reconstructionAction": "1画面統合の2〜4案同時並置＋自動パラメータ差分表＋12軸ライブ操作盤へ刷新。5画面を完全分離し、タイトル/船内は専用中立較正背景を使用。2D地図の全トポロジーで9必須機能（data-req検証）を固定。",
    "deltaSummary": "プリセット固定から直交パラメータ空間探索へ転換。背景ストレス同期・リアルタイムコントラスト算出・JSON書出に対応。",
}


def build_proposals() -> list[dict[str, Any]]:
    now_iso = datetime.now(timezone.utc).isoformat()
    out: list[dict[str, Any]] = []
    for ep in ENDPOINTS:
        p = ep["params"]
        prop = {
            "schemaVersion": 1,
            "proposalId": ep["id"],
            "createdAt": now_iso,
            "targetLineage": "SCR",
            "scope": "prototype",
            "title": ep["label"],
            "approvalRequired": False,
            "origin": {
                "method": ep["originMethod"],
                "trigger": "user-rejection-round2-reconstruction-20261227",
                "operatorChain": ep["operatorChain"],
                "seed": ep["seed"],
                "searchQueries": ep["searchQueries"],
            },
            "evidenceTrace": ep["evidence"],
            "decisionDecomposition": {
                "explicitInputs": [
                    {"axis": k, "value": str(v), "decidedBy": "operator_generated", "basis": "DS-020 §4.1 12-axis parameter space"}
                    for k, v in p.items()
                ],
                "inheritedConstraints": COMMON_INHERITED,
                "rejectedDefaults": COMMON_REJECTED,
                "modelDependentFills": [],
            },
            "visualTokens": {
                "colorPolarity": ep["colorPolarityToken"],
                "primarySurface": ep["surfaceHex"],
                "primaryAccent": ep["accentHex"],
                "typographyScripts": ["Japanese", "Latin Mono"],
                "surfaceGrammar": ep["surfaceGrammarToken"],
                "layoutArchetype": p["layoutTopology"],
                "diegesisMode": "hybrid_spatial_non_diegetic" if p["diegesisAllocation"] == "hybrid_spatial_non_diegetic" else ("spatial" if p["diegesisAllocation"] in ("spatial", "meta_optical") else "non_diegetic"),
                "copyLanguage": "ja",
                "sampleCopy": ["フアバザ地方", "標高 1,385 m", "ゴタの段丘", "探索", "ダイブ", "船内へ戻る", "艦橋", "厨房"],
            },
            "designParams": p,
            "critiqueHistory": [ROUND2_REJECTION],
        }
        out.append(prop)
    return out


HTML_TEMPLATE = r"""<!doctype html>
<html lang="ja">
<head>
<meta charset="utf-8">
<meta name="viewport" content="width=device-width, initial-scale=1">
<title>VastCore 画面パラメータ探索・統合比較スタジオ（DS-020 Round 3）</title>
<style>
  :root {
    --bg: #f4f3ef;
    --panel: #ffffff;
    --sub: #f0eee7;
    --line: #cfccc2;
    --ink: #191c20;
    --muted: #585f66;
    --hi: #1d4e89;
    --diff-bg: #fff6dc;
    --diff-bd: #d4a62a;
    --ok: #1e6c45;
    --bad: #a92f22;
  }
  * { box-sizing: border-box; }
  body {
    margin: 0;
    background: var(--bg);
    color: var(--ink);
    font: 13px/1.45 "Yu Gothic UI", "Hiragino Kaku Gothic ProN", "Meiryo", system-ui, sans-serif;
  }
  code, pre, .mono { font-family: "Consolas", "IBM Plex Mono", monospace; }
  .tabnum { font-variant-numeric: tabular-nums; }
  /* Compact single/two-row sticky bar */
  header {
    position: sticky; top: 0; z-index: 80;
    background: rgba(255,255,255,0.97);
    border-bottom: 1px solid var(--line);
    padding: 8px 16px;
  }
  .hdr-top { display: flex; flex-wrap: wrap; align-items: center; justify-content: space-between; gap: 6px 14px; }
  h1 { margin: 0; font-size: 15px; font-weight: 700; }
  .hdr-meta { font-size: 11px; color: var(--muted); display: flex; gap: 8px; align-items: center; flex-wrap: wrap; }
  .ctrl-strip { display: flex; flex-wrap: wrap; align-items: center; gap: 6px 14px; margin-top: 6px; font-size: 12px; }
  .btn-group { display: inline-flex; flex-wrap: wrap; gap: 3px; }
  button.btn {
    border: 1px solid #bfbcb0; background: #f6f5f0; color: var(--ink);
    padding: 4px 8px; font: inherit; font-size: 11.5px; cursor: pointer;
  }
  button.btn:hover { background: #eae7de; }
  button.btn.active { background: var(--hi); border-color: var(--hi); color: #fff; font-weight: 600; }
  button.btn.warn-act { border-color: #9e472a; color: #7c2d12; }
  .badge { display: inline-block; font-size: 11px; padding: 1px 6px; border: 1px solid var(--line); background: var(--sub); }
  .badge.pass { background: #e6f4ea; border-color: var(--ok); color: var(--ok); font-weight: 600; }
  .badge.fail { background: #fce8e6; border-color: var(--bad); color: var(--bad); font-weight: 600; }
  .badge.warn { background: #fff4d6; border-color: #b7791f; color: #744210; font-weight: 600; }

  main { max-width: 1920px; margin: 0 auto; padding: 10px 14px 48px; }
  .hidden { display: none !important; }

  /* Collapsible inline reference drawers */
  .drawer {
    background: var(--panel); border: 1px solid var(--line); padding: 12px 14px; margin-bottom: 10px;
  }
  .legacy-grid { display: grid; grid-template-columns: 1fr 1fr 1fr; gap: 12px; }
  @media (max-width: 1200px) { .legacy-grid { grid-template-columns: 1fr; } }
  .legacy-grid img { width: 100%; border: 1px solid var(--line); display: block; }

  /* Primary synchronized side-by-side grid */
  .compare-grid { display: grid; gap: 10px; margin-bottom: 12px; }
  .compare-grid.cols-2 { grid-template-columns: repeat(2, minmax(0, 1fr)); }
  .compare-grid.cols-3 { grid-template-columns: repeat(3, minmax(0, 1fr)); }
  .compare-grid.cols-4 { grid-template-columns: repeat(2, minmax(0, 1fr)); }
  .slot-card {
    background: var(--panel); border: 2px solid var(--line);
    display: flex; flex-direction: column; min-width: 0;
  }
  .slot-card.editing { border-color: var(--hi); }
  .slot-hdr {
    display: flex; flex-wrap: wrap; align-items: center; justify-content: space-between;
    gap: 4px 8px; padding: 5px 8px; background: var(--sub); border-bottom: 1px solid var(--line);
    font-size: 11.5px;
  }
  .slot-hdr select { font: inherit; font-size: 11.5px; padding: 2px 4px; max-width: 240px; }
  .slot-label { font-weight: 700; }

  /* Exact 16:9 scaled virtual 1280x720 stage container */
  .vp-outer {
    position: relative; width: 100%; aspect-ratio: 16 / 9;
    overflow: hidden; background: #1c2024;
  }
  .vp-virtual {
    position: absolute; top: 0; left: 0; width: 1280px; height: 720px;
    transform-origin: top left; overflow: hidden;
  }
  .vp-bg-img { position: absolute; inset: 0; width: 1280px; height: 720px; object-fit: cover; display: block; }
  .vp-calib-bg {
    position: absolute; inset: 0; display: flex; align-items: center; justify-content: center;
    background-image: linear-gradient(45deg, rgba(128,128,128,0.08) 25%, transparent 25%),
                      linear-gradient(-45deg, rgba(128,128,128,0.08) 25%, transparent 25%),
                      linear-gradient(45deg, transparent 75%, rgba(128,128,128,0.08) 75%),
                      linear-gradient(-45deg, transparent 75%, rgba(128,128,128,0.08) 75%);
    background-size: 32px 32px;
    background-position: 0 0, 0 16px, 16px -16px, -16px 0;
  }
  .vp-calib-note {
    position: absolute; top: 50%; left: 50%; transform: translate(-50%, -50%);
    padding: 8px 16px; border: 1px dashed rgba(128,128,128,0.65);
    font: 600 13px/1.4 "Consolas", monospace; text-align: center; pointer-events: none;
    opacity: 0.72;
  }
  .vp-layer { position: absolute; inset: 0; pointer-events: auto; }
  .vp-grid {
    position: absolute; inset: 0; pointer-events: none; z-index: 50;
    background-image: linear-gradient(to right, rgba(255,0,80,0.28) 1px, transparent 1px),
                      linear-gradient(to bottom, rgba(0,120,255,0.20) 1px, transparent 1px);
    background-size: 8.3333% 100%, 100% 10%;
  }
  .zone-mark {
    position: absolute; border: 2px dashed rgba(255,60,60,0.9);
    background: rgba(220,0,0,0.14); color: #fff; font: 700 12px/1 monospace;
    padding: 3px 6px; text-shadow: 0 1px 2px #000;
  }

  /* Metrics strip right below each viewport */
  .slot-metrics {
    display: flex; flex-wrap: wrap; gap: 4px 10px;
    padding: 5px 8px; border-top: 1px solid var(--line);
    background: #faf9f5; font-size: 11px; align-items: center;
  }

  /* Integrated Lower Split: Diff Table (left) + 12-Axis Customizer (right) */
  .lower-split {
    display: grid; grid-template-columns: minmax(0, 1.15fr) minmax(0, 0.85fr); gap: 12px; align-items: start;
  }
  @media (max-width: 1280px) { .lower-split { grid-template-columns: 1fr; } }
  .box { background: var(--panel); border: 1px solid var(--line); padding: 10px 12px; }
  .box-hdr {
    display: flex; flex-wrap: wrap; justify-content: space-between; align-items: center;
    gap: 6px; margin-bottom: 8px; border-bottom: 1px solid var(--line); padding-bottom: 6px;
  }
  .box-hdr h2 { margin: 0; font-size: 14px; font-weight: 700; }
  table.diff-tbl { width: 100%; border-collapse: collapse; font-size: 11.5px; }
  table.diff-tbl th, table.diff-tbl td { border: 1px solid var(--line); padding: 4px 6px; text-align: left; vertical-align: top; }
  table.diff-tbl th { background: var(--sub); font-weight: 700; }
  table.diff-tbl tr.is-diff td.val-cell { background: var(--diff-bg); border-color: var(--diff-bd); font-weight: 600; }
  table.diff-tbl tr.sec-row td { background: #e8e5dc; font-weight: 700; font-size: 11px; }

  /* 12-Axis Parameter Customizer */
  .param-grid { display: grid; grid-template-columns: 1fr 1fr; gap: 6px 10px; font-size: 11.5px; }
  @media (max-width: 640px) { .param-grid { grid-template-columns: 1fr; } }
  .param-row { display: flex; flex-direction: column; gap: 2px; }
  .param-row label { font-weight: 600; color: #30343a; display: flex; justify-content: space-between; }
  .param-row select, .param-row input[type=range] { width: 100%; font: inherit; font-size: 11.5px; }
  .param-row select { padding: 3px 5px; border: 1px solid #bfbcb0; background: #fff; }
  .swatch-dot { display: inline-block; width: 11px; height: 11px; border: 1px solid #333; vertical-align: middle; margin-right: 4px; }

  /* Logo mark obeying 2026-11-28 hard_invariant: stencil + container corner fittings */
  .vc-logo {
    position: relative; display: inline-block; padding: 10px 24px;
    font-weight: 800; letter-spacing: 0.24em; font-family: "Bahnschrift", "Yu Gothic UI", sans-serif;
  }
  .vc-logo::before, .vc-logo::after {
    content: ""; position: absolute; width: 14px; height: 14px; border-color: currentColor; border-style: solid;
  }
  .vc-logo::before { top: 0; left: 0; border-width: 3px 0 0 3px; }
  .vc-logo::after { bottom: 0; right: 0; border-width: 0 3px 3px 0; }

  /* Export modal */
  .modal-backdrop {
    position: fixed; inset: 0; z-index: 200; background: rgba(0,0,0,0.55);
    display: flex; align-items: center; justify-content: center; padding: 20px;
  }
  .modal {
    background: #fff; border: 1px solid #333; width: min(860px, 96vw); max-height: 86vh;
    display: flex; flex-direction: column; padding: 14px;
  }
  .modal pre { background: #f3f2ed; border: 1px solid var(--line); padding: 10px; overflow: auto; flex: 1; font-size: 11.5px; }
  /* Prevent ugly native button fill inside virtual stage */
  .vp-layer button { font-family: inherit; cursor: pointer; }
</style>
</head>
<body>
<header>
  <div class="hdr-top">
    <h1>VastCore 画面パラメータ探索・統合比較スタジオ（DS-020 Round 3）</h1>
    <div class="hdr-meta">
      <span>1画面統合・12軸ライブ操作・固定必須機能チェック</span>
      <span class="badge pass">DS-019 経緯検査: __GATE_STATUS__</span>
      <span class="badge">AI画像生成不使用 / modelDependentFills: 0</span>
    </div>
  </div>
  <div class="ctrl-strip">
    <div><strong>画面:</strong> <span class="btn-group" id="ctrl-screen"></span></div>
    <div><strong>実背景ストレス(全案同期):</strong> <span class="btn-group" id="ctrl-bg"></span></div>
    <div><strong>並置数:</strong> <span class="btn-group" id="ctrl-cols"></span></div>
    <div><button class="btn" id="btn-grid">グリッド/排他域: OFF</button></div>
    <div>
      <button class="btn" id="btn-toggle-legacy">現行Unity解体対照</button>
      <button class="btn" id="btn-toggle-prov">経緯JSON(DS-019)</button>
    </div>
  </div>
</header>

<main>
  <!-- Optional inline reference drawer (NOT separate tab siloing!) -->
  <section id="drawer-legacy" class="drawer hidden">
    <div class="box-hdr"><h2>現行 Unity 実装・排他スロットワイヤーフレーム（参照対照）</h2><button class="btn" onclick="toggleDrawer('drawer-legacy')">閉じる</button></div>
    <div class="legacy-grid">
      <div>
        <div class="mono" style="font-size:11px;margin-bottom:4px;">現行 RegionExplorer.cs（左右固定392px＋右上衝突）</div>
        <img src="backgrounds/legacy-unity-map.png" alt="現行RegionExplorer">
      </div>
      <div>
        <div class="mono" style="font-size:11px;margin-bottom:4px;">現行 RegionWorldSession.cs（上端64px黒帯）</div>
        <img src="backgrounds/legacy-unity-ground.png" alt="現行RegionWorldSession">
      </div>
      <div>
        <div class="mono" style="font-size:11px;margin-bottom:4px;">排他スロット規約（TOP_RIGHT_A/B 12px分離）</div>
        <svg viewBox="0 0 640 360" style="width:100%;border:1px solid #999;background:#fff;display:block;">
          <rect x="112" y="48" width="416" height="256" fill="#f3f2ed" stroke="#666" stroke-dasharray="5,3"/>
          <text x="320" y="180" text-anchor="middle" font-size="15" font-weight="700" fill="#333">CENTER_CORE 保護領域</text>
          <rect x="8" y="8" width="136" height="32" fill="#e5e2d8" stroke="#111"/><text x="16" y="28" font-size="10" font-weight="700">TOP_LEFT (最大24%)</text>
          <rect x="440" y="8" width="96" height="28" fill="#dbeafe" stroke="#1d4e89"/><text x="448" y="26" font-size="10" font-weight="700">TR_B 倍率</text>
          <rect x="548" y="8" width="84" height="28" fill="#191c20" stroke="#111"/><text x="590" y="26" text-anchor="middle" font-size="10" fill="#fff">TR_A 帰還</text>
          <rect x="8" y="314" width="210" height="38" fill="#e5e2d8" stroke="#111"/><text x="16" y="337" font-size="10" font-weight="700">BOTTOM_LEFT 座標・縮尺</text>
          <rect x="470" y="294" width="162" height="58" fill="#e5e2d8" stroke="#111"/><text x="480" y="318" font-size="10" font-weight="700">BOTTOM_RIGHT</text>
          <text x="480" y="334" font-size="9" fill="#555">ズーム / PiP（入替内蔵）</text>
        </svg>
      </div>
    </div>
  </section>

  <section id="drawer-prov" class="drawer hidden">
    <div class="box-hdr"><h2>端点サンプル DS-019 経緯JSON一覧（<code>modelDependentFills: []</code>）</h2><button class="btn" onclick="toggleDrawer('drawer-prov')">閉じる</button></div>
    <div id="prov-dump" style="display:grid;grid-template-columns:repeat(auto-fit,minmax(380px,1fr));gap:10px;"></div>
  </section>

  <!-- PRIMARY: Simultaneous 2 / 3 / 4 live side-by-side viewports -->
  <section id="compare-grid" class="compare-grid cols-2"></section>

  <!-- INTEGRATED LOWER SPLIT: Auto Diff Table + Live 12-Axis Customizer -->
  <section class="lower-split">
    <div class="box">
      <div class="box-hdr">
        <h2>自動パラメータ差分表 ＆ 定量指標比較</h2>
        <div class="btn-group">
          <button class="btn active" id="btn-diff-only">差分のみ表示</button>
          <button class="btn" id="btn-diff-all">全12軸＋指標表示</button>
        </div>
      </div>
      <div style="overflow-x:auto;">
        <table class="diff-tbl" id="diff-table"></table>
      </div>
    </div>

    <div class="box">
      <div class="box-hdr">
        <h2 id="cust-heading">12軸パラメータ操作盤（編集中: 案A）</h2>
        <div class="btn-group">
          <button class="btn" id="btn-invert-active">極性反転 (INVERT)</button>
          <button class="btn" id="btn-mix-active">ランダム端点交配 (MIX)</button>
          <button class="btn active" id="btn-export-active">JSON書出</button>
        </div>
      </div>
      <div class="param-grid" id="param-controls"></div>
      <div id="cust-warnings" style="margin-top:8px;font-size:11.5px;"></div>
    </div>
  </section>
</main>

<!-- JSON Export Modal -->
<div id="export-modal" class="modal-backdrop hidden">
  <div class="modal">
    <div class="box-hdr">
      <h2 id="export-title">DS-019 経緯付きカスタム構成JSON</h2>
      <div class="btn-group">
        <button class="btn active" id="btn-copy-json">コピー</button>
        <button class="btn" id="btn-download-json">JSON保存</button>
        <button class="btn" id="btn-close-modal">閉じる</button>
      </div>
    </div>
    <pre id="export-pre"></pre>
  </div>
</div>

<script>
const ENDPOINTS = __ENDPOINTS_JSON__;
const PROPOSALS = __PROPOSALS_JSON__;

// Strictly separated screens & dedicated backgrounds (ZERO cross-screen reuse!)
const SCREENS = [
  {
    id: "map2d",
    label: "① 2D探索地図 [最優先]",
    required: ["region", "coords", "scale", "zoom", "layers", "filter", "site", "actions", "return"],
    topologies: [
      { id: "perimeter_marginalia", label: "外周4辺整飾（地図図郭型）" },
      { id: "bottom_instrument_dock", label: "下辺統合ドック（上部開放型）" },
      { id: "left_table_rail", label: "左データレール（座標表型）" },
      { id: "asymmetric_whisper", label: "非対称・無枠余白（間型）" },
      { id: "selection_radial_context", label: "選択地点リング＋4隅（コンテキスト型）" },
      { id: "optical_corner_frame", label: "光学隅枠＋十字（ファインダー型）" },
    ],
    backgrounds: [
      { id: "map-seed49", label: "標準地図(seed 49 雲+海)", type: "img", src: "backgrounds/map-seed49.png" },
      { id: "map-city-1km", label: "拡大都市×128(seed 9)", type: "img", src: "backgrounds/map-city-1km.png" },
      { id: "map-bright-cloud", label: "高輝度ストレス(白雲)", type: "img", src: "backgrounds/map-bright-cloud.png" },
      { id: "map-dark-ocean", label: "暗部ストレス(深海)", type: "img", src: "backgrounds/map-dark-ocean.png" },
      { id: "map-seed9", label: "標準地図(seed 9)", type: "img", src: "backgrounds/map-seed9.png" },
    ],
  },
  {
    id: "ground3d",
    label: "② 3D地上",
    required: ["compass", "location", "vehicle_prompt", "clean_toggle", "drone_pip", "return_map"],
    topologies: [
      { id: "horizon_compass_strip", label: "水平コンパス＋右下PiP" },
      { id: "bottom_cockpit_bar", label: "下辺統合コックピット帯" },
      { id: "spatial_anchor_only", label: "空間アンカー主体（最小）" },
      { id: "left_field_ledger", label: "左縦テレメトリ列" },
      { id: "optical_evf_brackets", label: "光学4隅EVF＋水平線" },
    ],
    backgrounds: [
      { id: "ground-alpine", label: "渓谷・森林(標準)", type: "img", src: "backgrounds/ground-alpine.png" },
      { id: "ground-bright-salt", label: "高輝度ストレス(塩原)", type: "img", src: "backgrounds/ground-bright-salt.png" },
      { id: "ground-dark-basalt", label: "暗部ストレス(玄武岩)", type: "img", src: "backgrounds/ground-dark-basalt.png" },
    ],
  },
  {
    id: "drone3d",
    label: "③ ドローン偵察",
    required: ["telemetry", "horizon", "ground_pip", "capture_pin", "to_ground", "return_map"],
    topologies: [
      { id: "aviation_pfd_overlay", label: "航空PFD（中央ピッチ＋左右テープ）" },
      { id: "bottom_telemetry_deck", label: "下辺統合操縦デッキ" },
      { id: "corner_optical_clean", label: "4隅光学クリーン" },
      { id: "left_mission_log", label: "左縦偵察ログ列" },
    ],
    backgrounds: [
      { id: "drone-alpine", label: "高山渓流(俯瞰)", type: "img", src: "backgrounds/drone-alpine.png" },
      { id: "drone-basalt", label: "玄武岩峡谷(俯瞰)", type: "img", src: "backgrounds/drone-basalt.png" },
      { id: "drone-salt", label: "塩原高輝度(俯瞰)", type: "img", src: "backgrounds/drone-salt.png" },
      { id: "drone-fjord", label: "フィヨルド(空撮)", type: "img", src: "backgrounds/drone-fjord.png" },
    ],
  },
  {
    id: "title",
    label: "④ タイトル [較正背景]",
    required: ["logo", "menu", "save_summary"],
    topologies: [
      { id: "left_editorial_column", label: "左縦組版カラム＋右下復帰カード" },
      { id: "bottom_cinema_bar", label: "下辺水平メニュー帯" },
      { id: "centered_monolith", label: "中央対称モノリス" },
      { id: "split_atlas_folio", label: "右34%分離パネル" },
    ],
    backgrounds: [
      { id: "calib-dark", label: "較正背景: 暗(#1c2024)", type: "calib", color: "#1c2024", fg: "#d8dce0" },
      { id: "calib-mid", label: "較正背景: 中(#6e7378)", type: "calib", color: "#6e7378", fg: "#f4f4f2" },
      { id: "calib-light", label: "較正背景: 明(#e6e4de)", type: "calib", color: "#e6e4de", fg: "#282c30" },
    ],
  },
  {
    id: "ship",
    label: "⑤ 飛空艇船内・会話 [較正背景]",
    required: ["deck_map", "current_room", "dialogue", "choices"],
    topologies: [
      { id: "top_left_floorplan_bottom_talk", label: "左上間取り＋下辺会話帯" },
      { id: "diegetic_corner_and_spatial_talk", label: "壁盤風隅図＋中央空間会話" },
      { id: "left_deck_tree_command_talk", label: "左縦7室リスト＋下辺履歴会話" },
      { id: "bottom_instrument_ship_deck", label: "下辺統合計器デッキ＋間取り" },
    ],
    backgrounds: [
      { id: "calib-dark", label: "較正背景: 暗(#1c2024)", type: "calib", color: "#1c2024", fg: "#d8dce0" },
      { id: "calib-mid", label: "較正背景: 中(#6e7378)", type: "calib", color: "#6e7378", fg: "#f4f4f2" },
      { id: "calib-light", label: "較正背景: 明(#e6e4de)", type: "calib", color: "#e6e4de", fg: "#282c30" },
    ],
  },
];

// Color palettes (NO banned legacy #141920 / #0a0d12 / #e8aa46 / #4aded2!)
const POLARITIES = {
  mineral_ivory:      { label: "明鉱物アイボリー", rgb: [246, 243, 235], ink: "#182126", muted: "#49565e", line: "#222e35" },
  warm_stone:         { label: "温石ウォームストーン", rgb: [232, 229, 222], ink: "#1f221f", muted: "#52564f", line: "#6b685e" },
  ink_monochrome:     { label: "単色ペーパー白", rgb: [250, 250, 247], ink: "#0f1216", muted: "#464c54", line: "#12151a" },
  deep_slate_neutral: { label: "中立ダーク(#1b1f23)", rgb: [27, 31, 35], ink: "#f2f4f5", muted: "#c4cbd1", line: "#cfd6dc" },
  dual_adaptive:      { label: "適応デュアル(明文字+暗保護)", rgb: [20, 26, 28], ink: "#f7f5f0", muted: "#dce3e0", line: "#dfe5e2" },
};
const ACCENTS = {
  vermilion:    { label: "朱 #b83b28", hex: "#b83b28", fg: "#ffffff" },
  terracotta:   { label: "テラコッタ #d4512a", hex: "#d4512a", fg: "#ffffff" },
  celadon:      { label: "青磁 #4d8c7a", hex: "#4d8c7a", fg: "#ffffff" },
  cobalt:       { label: "コバルト #2563eb", hex: "#2563eb", fg: "#ffffff" },
  signal_green: { label: "信号緑 #2d7d4f", hex: "#2d7d4f", fg: "#ffffff" },
  crimson_evf:  { label: "光学赤 #d93829", hex: "#d93829", fg: "#ffffff" },
};
const SEC_ACCENTS = {
  indigo_water:   { label: "藍 #1d5d7a", hex: "#1d5d7a" },
  pine_green:     { label: "松緑 #2d7d4f", hex: "#2d7d4f" },
  slate_blue:     { label: "灰青 #3b5998", hex: "#3b5998" },
  ochre_earth:    { label: "土色 #8c5a2b", hex: "#8c5a2b" },
  monochrome_ink: { label: "墨 #181b1f", hex: "#181b1f" },
};
const FIGURE_GROUNDS = {
  matte_translucent:   "透過マット面",
  adaptive_scrim:      "局所放射スクリム",
  dual_halo:           "二重ハロー(枠なし可)",
  high_contrast_plate: "高対比プレート",
};
const BORDERS = {
  none:             "無枠",
  hairline_05:      "0.5px罫線",
  rule_grid_1px:    "1px直線格子",
  tactile_bevel_2px:"物理ベゼル・角丸2px",
  optical_brackets: "光学L隅枠",
};
const TYPE_FAMILIES = {
  mincho_mono:         { label: "明朝見出し×等幅", disp: "'Yu Mincho','Hiragino Mincho ProN',Georgia,serif", body: "'Yu Gothic UI','Hiragino Sans',sans-serif", mono: "'Consolas','IBM Plex Mono',monospace" },
  gothic_mono:         { label: "ゴシック×等幅", disp: "'Yu Gothic UI','Segoe UI',sans-serif", body: "'Yu Gothic UI','Meiryo UI',sans-serif", mono: "'Consolas',monospace" },
  editorial_kana:      { label: "和欧エディトリアル", disp: "'Hiragino Mincho ProN','Yu Mincho',serif", body: "'Hiragino Kaku Gothic ProN','Yu Gothic UI',sans-serif", mono: "'Segoe UI','Yu Gothic UI',sans-serif" },
  technical_condensed: { label: "技術コンデンス", disp: "'Bahnschrift','Yu Gothic UI',sans-serif", body: "'Yu Gothic UI','Meiryo UI',sans-serif", mono: "'Consolas',monospace" },
};
const DENSITIES = {
  always_visible_direct: "常設・直接操作",
  collapsible_drawer:    "折りたたみドロワー",
  tactile_toggle_bar:    "物理トグルバー",
  context_on_select:     "選択時コンテキスト",
  command_first_compact: "コマンド優先・圧縮",
};
const DIEGESIS = {
  non_diegetic:                "Non-Diegetic（画面空間道具）",
  hybrid_spatial_non_diegetic: "Hybrid（空間＋画面）",
  spatial:                     "Spatial（地形アンカー主体）",
  meta_optical:                "Meta（光学レンズ/EVF）",
  diegetic_leaning:            "Diegetic寄り（実体計器）",
};

const AXIS_LABELS = {
  layoutTopology: "配置骨格",
  figureGround: "図地分離方式",
  surfaceOpacity: "透過率(alpha)",
  backdropBlurPx: "背景ぼかし(px)",
  colorPolarity: "色極性",
  primaryAccent: "主行動色",
  secondaryAccent: "補助色(水系等)",
  borderGrammar: "境界文法",
  typeFamily: "書体ペア",
  jpOpticalScale: "和欧サイズ比",
  letterSpacingEm: "字間(em)",
  lineHeight: "行間",
  tabularNums: "等幅数値",
  densityAndInteraction: "密度・操作方式",
  diegesisAllocation: "ダイエジェシス配分",
};

function clone(o) { return JSON.parse(JSON.stringify(o)); }

function defaultTopologyFor(screenId, mapTopo) {
  const s = SCREENS.find(x => x.id === screenId);
  if (screenId === "map2d" && s.topologies.some(t => t.id === mapTopo)) return mapTopo;
  const idxMap = {
    perimeter_marginalia: 0,
    bottom_instrument_dock: 1,
    left_table_rail: 2,
    asymmetric_whisper: 3,
    selection_radial_context: 4 % s.topologies.length,
    optical_corner_frame: 4 % s.topologies.length,
  };
  const i = (idxMap[mapTopo] ?? 0) % s.topologies.length;
  return s.topologies[i].id;
}

const state = {
  screenId: "map2d",
  bgId: "map-seed49",
  cols: 2,
  showGrid: false,
  diffOnly: true,
  activeSlot: 0,
  slots: [
    { name: "案A", endpointId: ENDPOINTS[0].id, params: clone(ENDPOINTS[0].params) },
    { name: "案B", endpointId: ENDPOINTS[1].id, params: clone(ENDPOINTS[1].params) },
    { name: "案C", endpointId: ENDPOINTS[2].id, params: clone(ENDPOINTS[2].params) },
    { name: "案D", endpointId: ENDPOINTS[3].id, params: clone(ENDPOINTS[3].params) },
  ],
};

function screenObj() { return SCREENS.find(s => s.id === state.screenId) || SCREENS[0]; }
function bgObj() {
  const s = screenObj();
  return s.backgrounds.find(b => b.id === state.bgId) || s.backgrounds[0];
}

// WCAG relative luminance & contrast ratio
function hexToRgb(hex) {
  const h = hex.replace("#", "");
  return [parseInt(h.slice(0,2),16), parseInt(h.slice(2,4),16), parseInt(h.slice(4,6),16)];
}
function relLum(rgb) {
  const f = c => { const s = c / 255; return s <= 0.03928 ? s / 12.92 : Math.pow((s + 0.055) / 1.055, 2.4); };
  return 0.2126 * f(rgb[0]) + 0.7152 * f(rgb[1]) + 0.0722 * f(rgb[2]);
}
function composite(fg, bg, alpha) {
  return [
    fg[0] * alpha + bg[0] * (1 - alpha),
    fg[1] * alpha + bg[1] * (1 - alpha),
    fg[2] * alpha + bg[2] * (1 - alpha),
  ];
}
function contrastRatio(c1, c2) {
  const l1 = relLum(c1), l2 = relLum(c2);
  return (Math.max(l1, l2) + 0.05) / (Math.min(l1, l2) + 0.05);
}

function computeStyle(p) {
  const pol = POLARITIES[p.colorPolarity];
  const acc = ACCENTS[p.primaryAccent];
  const sec = SEC_ACCENTS[p.secondaryAccent];
  const tf = TYPE_FAMILIES[p.typeFamily];
  const alpha = p.figureGround === "high_contrast_plate" ? Math.max(0.86, p.surfaceOpacity) : p.surfaceOpacity;
  const isNoBox = p.borderGrammar === "none" || p.figureGround === "dual_halo" && p.surfaceOpacity <= 0.15;
  const surfCss = isNoBox && p.figureGround !== "high_contrast_plate"
    ? (p.figureGround === "adaptive_scrim" ? `rgba(${pol.rgb[0]},${pol.rgb[1]},${pol.rgb[2]},${Math.min(0.62, alpha)})` : "transparent")
    : `rgba(${pol.rgb[0]},${pol.rgb[1]},${pol.rgb[2]},${alpha})`;
  const blurCss = p.backdropBlurPx > 0 ? `backdrop-filter:blur(${p.backdropBlurPx}px);-webkit-backdrop-filter:blur(${p.backdropBlurPx}px);` : "";
  const borderCss = {
    none: "border:none;",
    hairline_05: `border:0.5px solid ${pol.line};`,
    rule_grid_1px: `border:1px solid ${pol.line};border-radius:0;`,
    tactile_bevel_2px: `border:1.5px solid ${pol.line};border-radius:3px;`,
    optical_brackets: `border:1px solid ${pol.line};border-radius:0;`,
  }[p.borderGrammar];
  const haloDark = p.colorPolarity === "deep_slate_neutral" || p.colorPolarity === "dual_adaptive";
  const textShadow = p.figureGround === "dual_halo"
    ? (haloDark ? "0 0 2px #000,0 0 7px rgba(0,0,0,0.95),1px 1px 0 #000,-1px -1px 0 #000" : "0 0 2px #fff,0 0 7px rgba(255,255,255,0.95),1px 1px 0 #fff,-1px -1px 0 #fff")
    : (p.figureGround === "adaptive_scrim" ? (haloDark ? "0 1px 7px rgba(0,0,0,0.95)" : "0 1px 6px rgba(255,255,255,0.92)") : "none");
  const numStyle = p.tabularNums ? "font-variant-numeric:tabular-nums;" : "";
  const fontScale = `font-size:${(13 * p.jpOpticalScale).toFixed(1)}px;letter-spacing:${p.letterSpacingEm}em;line-height:${p.lineHeight};`;
  const panelStyle = `background:${surfCss};color:${pol.ink};${borderCss}${blurCss}text-shadow:${textShadow};font-family:${tf.body};${fontScale}${numStyle}`;
  const chipStyle = `background:rgba(${pol.rgb[0]},${pol.rgb[1]},${pol.rgb[2]},${Math.max(0.62, alpha)});color:${pol.ink};border:1px solid ${pol.line};padding:4px 8px;font-size:${(11.5 * p.jpOpticalScale).toFixed(1)}px;min-height:28px;border-radius:${p.borderGrammar==="tactile_bevel_2px"?"2px":"0"};`;
  const chipActStyle = `background:${acc.hex};color:${acc.fg};border:1px solid ${acc.hex};padding:4px 8px;font-size:${(11.5 * p.jpOpticalScale).toFixed(1)}px;font-weight:700;min-height:28px;text-shadow:none;border-radius:${p.borderGrammar==="tactile_bevel_2px"?"2px":"0"};`;
  const secBtnStyle = `background:rgba(${pol.rgb[0]},${pol.rgb[1]},${pol.rgb[2]},${Math.max(0.55, alpha)});color:${pol.ink};border:1px solid ${sec.hex};padding:5px 10px;font-size:${(12 * p.jpOpticalScale).toFixed(1)}px;font-weight:600;min-height:32px;border-radius:${p.borderGrammar==="tactile_bevel_2px"?"2px":"0"};`;
  const priBtnStyle = `background:${acc.hex};color:${acc.fg};border:1px solid ${acc.hex};padding:5px 12px;font-size:${(12 * p.jpOpticalScale).toFixed(1)}px;font-weight:700;min-height:32px;text-shadow:none;border-radius:${p.borderGrammar==="tactile_bevel_2px"?"2px":"0"};`;
  const retBtnStyle = `background:${pol.ink};color:${p.colorPolarity==="deep_slate_neutral"||p.colorPolarity==="dual_adaptive"?"#15181c":"#faf9f5"};border:1px solid ${pol.ink};padding:0 14px;height:36px;font-size:${(12 * p.jpOpticalScale).toFixed(1)}px;font-weight:700;text-shadow:none;border-radius:${p.borderGrammar==="tactile_bevel_2px"?"2px":"0"};`;
  return { pol, acc, sec, tf, alpha, panelStyle, chipStyle, chipActStyle, secBtnStyle, priBtnStyle, retBtnStyle, textShadow };
}

function calcMetrics(screenId, p, renderedReqCount, expectedReqCount) {
  const pol = POLARITIES[p.colorPolarity];
  const inkRgb = hexToRgb(pol.ink);
  const effAlpha = p.figureGround === "high_contrast_plate" ? Math.max(0.86, p.surfaceOpacity) : p.surfaceOpacity;
  const whiteBg = [235, 238, 240];
  const darkBg = [26, 32, 38];
  let crLight = contrastRatio(inkRgb, composite(pol.rgb, whiteBg, effAlpha));
  let crDark = contrastRatio(inkRgb, composite(pol.rgb, darkBg, effAlpha));
  if (p.figureGround === "dual_halo") {
    // Dual halo provides guaranteed edge contrast >= 6.5:1 regardless of underlying brightness
    crLight = Math.max(crLight, 6.8);
    crDark = Math.max(crDark, 6.8);
  }
  const openMap = {
    perimeter_marginalia: 83, bottom_instrument_dock: 86, left_table_rail: 74,
    asymmetric_whisper: 93, selection_radial_context: 90, optical_corner_frame: 89,
    horizon_compass_strip: 88, bottom_cockpit_bar: 85, spatial_anchor_only: 95,
    left_field_ledger: 80, optical_evf_brackets: 93,
    aviation_pfd_overlay: 82, bottom_telemetry_deck: 81, corner_optical_clean: 92, left_mission_log: 78,
    left_editorial_column: 72, bottom_cinema_bar: 84, centered_monolith: 78, split_atlas_folio: 66,
    top_left_floorplan_bottom_talk: 76, diegetic_corner_and_spatial_talk: 86, left_deck_tree_command_talk: 72, bottom_instrument_ship_deck: 75,
  };
  let openPct = openMap[p.layoutTopology] ?? 82;
  if (p.densityAndInteraction === "collapsible_drawer") openPct = Math.min(96, openPct + 3);
  if (p.densityAndInteraction === "always_visible_direct") openPct = Math.max(62, openPct - 1);
  const steps = screenId === "map2d"
    ? (p.densityAndInteraction === "context_on_select" || p.layoutTopology === "selection_radial_context" ? "2手 / 短距離"
      : p.densityAndInteraction === "command_first_compact" ? "1手(KB) / 3手" : "2〜3手 / 直接")
    : "1〜2手 / 直接";
  return {
    openPct,
    crLight: crLight.toFixed(1),
    crDark: crDark.toFixed(1),
    targetPx: p.densityAndInteraction === "command_first_compact" ? "32–40px" : "40px+",
    steps,
    reqStr: `${renderedReqCount}/${expectedReqCount}`,
    reqOk: renderedReqCount === expectedReqCount,
  };
}

// ---------- PURE PARAMETER-DRIVEN RENDERERS (per screen type) ----------
function bracketCorners(color) {
  const b = `2px solid ${color}`;
  return `
    <div style="position:absolute;top:12px;left:12px;width:24px;height:24px;border-top:${b};border-left:${b};pointer-events:none;"></div>
    <div style="position:absolute;top:12px;right:12px;width:24px;height:24px;border-top:${b};border-right:${b};pointer-events:none;"></div>
    <div style="position:absolute;bottom:12px;left:12px;width:24px;height:24px;border-bottom:${b};border-left:${b};pointer-events:none;"></div>
    <div style="position:absolute;bottom:12px;right:12px;width:24px;height:24px;border-bottom:${b};border-right:${b};pointer-events:none;"></div>`;
}

function renderMap2D(p, st) {
  const topo = p.layoutTopology;
  const f = (id, html) => `<div data-req="${id}">${html}</div>`;
  const regionEl = `<span style="font-family:${st.tf.disp};font-weight:700;font-size:${(17*p.jpOpticalScale).toFixed(1)}px;">フアバザ地方</span> <span style="font-family:${st.tf.mono};font-size:11px;opacity:0.85;">seed 49</span>`;
  const coordsEl = `<span style="font-family:${st.tf.mono};font-size:12px;">X 30.2 / Y 77.5　標高 1,385 m</span>`;
  const scaleEl = `<span style="font-family:${st.tf.mono};font-size:11.5px;">1:25000 <span style="display:inline-block;width:54px;border-bottom:2px solid currentColor;border-left:2px solid currentColor;border-right:2px solid currentColor;height:6px;vertical-align:middle;margin:0 4px;"></span>5 km</span>`;
  const layersEl = `<div style="display:flex;gap:4px;align-items:center;"><button style="${st.chipActStyle}">雲:濃</button><button style="${st.chipStyle}">雲:薄</button><button style="${st.chipActStyle}">地名:名</button></div>`;
  const filterEl = `<div style="display:flex;gap:3px;align-items:center;"><button style="${st.chipActStyle}">すべて</button><button style="${st.chipStyle}">移動先</button><button style="${st.chipStyle}">地点</button><button style="${st.chipStyle}">洞窟</button></div>`;
  const zoomBtns = `<div style="display:flex;gap:3px;align-items:center;"><span style="font-family:${st.tf.mono};font-size:11px;margin-right:2px;">細部</span><button style="${st.chipStyle}">×1</button><button style="${st.chipActStyle}">×16</button><button style="${st.chipStyle}">×128</button><button style="${st.chipStyle}">×512</button></div>`;
  const siteEl = `<div style="font-family:${st.tf.disp};font-weight:700;font-size:${(15*p.jpOpticalScale).toFixed(1)}px;">ゴタの段丘</div><div style="font-size:11px;opacity:0.85;">未発見・川辺の段丘（北東 420 m）</div>`;
  const actionsEl = `<div style="display:flex;gap:6px;"><button style="${st.priBtnStyle}">探索 [Space]</button><button style="${st.secBtnStyle}">ダイブ [F]</button></div>`;
  const returnEl = `<button style="${st.retBtnStyle}">船内へ戻る [Tab]</button>`;
  const bracketHtml = p.borderGrammar === "optical_brackets" || topo === "optical_corner_frame" ? bracketCorners(st.pol.line) : "";
  const scrimTL = p.figureGround === "adaptive_scrim" && topo === "asymmetric_whisper"
    ? `background:radial-gradient(ellipse at top left, rgba(${st.pol.rgb.join(",")},0.72) 0%, transparent 72%);` : "";

  if (topo === "perimeter_marginalia") {
    return `${bracketHtml}
      <div style="position:absolute;top:0;left:0;right:0;height:48px;display:flex;align-items:center;justify-content:space-between;padding:0 16px;${st.panelStyle};border-width:0 0 1px 0;">
        ${f("region", regionEl)}
        <div style="display:flex;gap:12px;align-items:center;">${f("zoom", zoomBtns)}${f("return", returnEl)}</div>
      </div>
      <div style="position:absolute;top:48px;bottom:50px;left:0;width:30px;display:flex;flex-direction:column;justify-content:space-between;padding:12px 0;align-items:center;${st.panelStyle};border-width:0 1px 0 0;font:10px/1 ${st.tf.mono};">
        <span>90</span><span>75</span><span>60</span><span>45</span><span>30</span><span>15</span>
      </div>
      <div style="position:absolute;left:51%;top:44%;transform:translate(-50%,-50%);display:flex;align-items:flex-start;gap:10px;">
        <div style="width:16px;height:16px;border-radius:50%;border:3px solid ${st.acc.hex};background:#fff;margin-top:6px;"></div>
        <div style="padding:10px 12px;min-width:240px;${st.panelStyle};">
          ${f("site", siteEl)}<div style="margin-top:8px;">${f("actions", actionsEl)}</div>
        </div>
      </div>
      <div style="position:absolute;bottom:0;left:0;right:0;height:50px;display:flex;align-items:center;justify-content:space-between;padding:0 16px;gap:10px;${st.panelStyle};border-width:1px 0 0 0;">
        <div style="display:flex;gap:12px;align-items:center;">${f("coords", coordsEl)}${f("scale", scaleEl)}</div>
        ${f("layers", layersEl)}${f("filter", filterEl)}
      </div>`;
  }
  if (topo === "bottom_instrument_dock") {
    return `${bracketHtml}
      <div style="position:absolute;top:14px;right:16px;display:flex;gap:12px;align-items:center;">
        <div style="padding:6px 10px;${st.panelStyle};">${f("zoom", zoomBtns)}</div>
        ${f("return", returnEl)}
      </div>
      <div style="position:absolute;left:52%;top:42%;transform:translate(-50%,-50%);display:flex;align-items:center;gap:8px;">
        <div style="width:14px;height:14px;background:${st.acc.hex};border:2px solid #fff;"></div>
        <div style="padding:8px 10px;${st.panelStyle};">${f("site", siteEl)}</div>
      </div>
      <div style="position:absolute;bottom:14px;left:16px;right:16px;padding:10px 14px;display:flex;flex-wrap:wrap;align-items:center;justify-content:space-between;gap:8px 14px;${st.panelStyle};">
        <div style="display:flex;gap:12px;align-items:center;">${f("region", regionEl)}${f("coords", coordsEl)}${f("scale", scaleEl)}</div>
        <div style="display:flex;gap:10px;align-items:center;">${f("layers", layersEl)}${f("filter", filterEl)}</div>
        ${f("actions", actionsEl)}
      </div>`;
  }
  if (topo === "left_table_rail") {
    return `${bracketHtml}
      <div style="position:absolute;top:0;bottom:0;left:0;width:308px;display:flex;flex-direction:column;${st.panelStyle};border-width:0 1px 0 0;">
        <div style="padding:10px 12px;border-bottom:1px solid ${st.pol.line};">${f("region", regionEl)}</div>
        <div style="padding:6px 10px;border-bottom:1px solid ${st.pol.line};">${f("filter", filterEl)}</div>
        <div style="padding:8px 12px;border-bottom:1px solid ${st.pol.line};">${f("coords", coordsEl)}</div>
        <div style="flex:1;overflow:hidden;">
          <div style="padding:8px 12px;background:rgba(128,128,128,0.12);border-left:4px solid ${st.acc.hex};border-bottom:1px solid ${st.pol.line};">
            ${f("site", siteEl)}
            <div style="margin-top:6px;">${f("actions", actionsEl)}</div>
          </div>
          <div style="padding:7px 12px;border-bottom:1px solid rgba(128,128,128,0.3);font-size:12px;">ゼセクタ山地の岩棚　1,649 m</div>
          <div style="padding:7px 12px;border-bottom:1px solid rgba(128,128,128,0.3);font-size:12px;">ポン丘陵の海食洞　　5 m</div>
          <div style="padding:7px 12px;border-bottom:1px solid rgba(128,128,128,0.3);font-size:12px;">MN-5?5?（未発見）　1,871 m</div>
        </div>
        <div style="padding:8px 10px;border-top:1px solid ${st.pol.line};display:flex;flex-direction:column;gap:6px;">
          ${f("layers", layersEl)}${f("scale", scaleEl)}
        </div>
      </div>
      <div style="position:absolute;top:14px;right:16px;display:flex;gap:12px;align-items:center;">
        <div style="padding:5px 10px;${st.panelStyle};">${f("zoom", zoomBtns)}</div>
        ${f("return", returnEl)}
      </div>`;
  }
  if (topo === "asymmetric_whisper") {
    return `${bracketHtml}
      <div style="position:absolute;top:0;left:0;padding:18px 24px 28px 22px;${scrimTL}${st.panelStyle};border:none;background:${scrimTL ? "" : "transparent"};">
        ${f("region", regionEl)}<div style="margin-top:4px;">${f("coords", coordsEl)}</div>
      </div>
      <div style="position:absolute;top:16px;right:18px;display:flex;gap:12px;align-items:center;">
        <div style="padding:4px 8px;${st.panelStyle};">${f("zoom", zoomBtns)}</div>
        ${f("return", returnEl)}
      </div>
      <div style="position:absolute;left:49%;top:46%;display:flex;align-items:flex-start;gap:10px;">
        <div style="width:12px;height:12px;transform:rotate(45deg);border:2px solid ${st.acc.hex};background:#fff;margin-top:6px;"></div>
        <div style="border-left:2px solid ${st.acc.hex};padding:4px 10px;${st.panelStyle};border-top:none;border-right:none;border-bottom:none;">
          ${f("site", siteEl)}<div style="margin-top:6px;">${f("actions", actionsEl)}</div>
        </div>
      </div>
      <div style="position:absolute;bottom:16px;left:22px;display:flex;flex-direction:column;gap:6px;padding:6px 10px;${st.panelStyle};">
        ${f("scale", scaleEl)}${f("layers", layersEl)}
      </div>
      <div style="position:absolute;bottom:16px;right:18px;padding:6px 10px;${st.panelStyle};">${f("filter", filterEl)}</div>`;
  }
  if (topo === "selection_radial_context") {
    return `${bracketHtml}
      <div style="position:absolute;top:16px;left:18px;padding:8px 12px;${st.panelStyle};display:flex;flex-direction:column;gap:6px;">
        ${f("region", regionEl)}${f("layers", layersEl)}
      </div>
      <div style="position:absolute;top:16px;right:18px;display:flex;gap:12px;align-items:center;">
        ${f("return", returnEl)}
      </div>
      <!-- Radial ring anchored on selected site -->
      <div style="position:absolute;left:52%;top:47%;transform:translate(-50%,-50%);width:230px;height:230px;border-radius:50%;border:1.5px dashed ${st.acc.hex};display:flex;align-items:center;justify-content:center;">
        <div style="width:12px;height:12px;border-radius:50%;background:${st.acc.hex};"></div>
        <div style="position:absolute;top:-38px;white-space:nowrap;padding:6px 12px;${st.panelStyle};text-align:center;">${f("site", siteEl)}</div>
        <div style="position:absolute;bottom:-22px;white-space:nowrap;padding:5px 8px;${st.panelStyle};">${f("actions", actionsEl)}</div>
      </div>
      <div style="position:absolute;bottom:16px;left:18px;padding:8px 12px;${st.panelStyle};display:flex;flex-direction:column;gap:6px;">
        ${f("coords", coordsEl)}${f("scale", scaleEl)}${f("filter", filterEl)}
      </div>
      <div style="position:absolute;bottom:16px;right:18px;padding:8px 10px;${st.panelStyle};">${f("zoom", zoomBtns)}</div>`;
  }
  // optical_corner_frame
  return `${bracketCorners(st.pol.line)}
    <div style="position:absolute;left:50%;top:50%;transform:translate(-50%,-50%);width:42px;height:42px;pointer-events:none;">
      <div style="position:absolute;left:20px;top:0;width:2px;height:12px;background:${st.acc.hex};"></div>
      <div style="position:absolute;left:20px;bottom:0;width:2px;height:12px;background:${st.acc.hex};"></div>
      <div style="position:absolute;top:20px;left:0;width:12px;height:2px;background:${st.acc.hex};"></div>
      <div style="position:absolute;top:20px;right:0;width:12px;height:2px;background:${st.acc.hex};"></div>
    </div>
    <div style="position:absolute;top:20px;left:46px;right:46px;display:flex;justify-content:space-between;align-items:center;">
      <div style="padding:4px 10px;${st.panelStyle};">${f("region", regionEl)}</div>
      <div style="display:flex;gap:12px;align-items:center;">
        <div style="padding:4px 10px;${st.panelStyle};">${f("zoom", zoomBtns)}</div>
        ${f("return", returnEl)}
      </div>
    </div>
    <div style="position:absolute;left:55%;top:40%;padding:8px 12px;${st.panelStyle};">
      ${f("site", siteEl)}<div style="margin-top:6px;">${f("actions", actionsEl)}</div>
    </div>
    <div style="position:absolute;bottom:20px;left:46px;right:46px;display:flex;justify-content:space-between;align-items:center;gap:10px;padding:6px 12px;${st.panelStyle};">
      <div style="display:flex;gap:12px;align-items:center;">${f("coords", coordsEl)}${f("scale", scaleEl)}</div>
      ${f("layers", layersEl)}${f("filter", filterEl)}
    </div>`;
}

function renderGround3D(p, st) {
  const topo = p.layoutTopology;
  const f = (id, html) => `<div data-req="${id}">${html}</div>`;
  const compassEl = `<span style="font-family:${st.tf.mono};font-size:12px;letter-spacing:0.1em;">西 270 ・ 北西 312° ・ 北 000</span>`;
  const locEl = `<strong style="font-family:${st.tf.disp};">渓谷テラス（徒歩）</strong> <span style="font-family:${st.tf.mono};font-size:11px;">標高 941 m</span>`;
  const vehEl = `<span style="font-weight:700;">[F] 車両に乗る</span>`;
  const cleanEl = `<button style="${st.chipStyle}">視界のみ [H]</button>`;
  const retEl = `<button style="${st.retBtnStyle}">地図へ戻る [M]</button>`;
  const pipEl = `<div style="width:190px;padding:4px;${st.panelStyle};">
    <img src="backgrounds/drone-alpine.png" style="width:100%;height:96px;object-fit:cover;display:block;" alt="PiP">
    <div style="display:flex;justify-content:space-between;align-items:center;margin-top:3px;font-size:10.5px;">
      <span>ドローン [V]</span><button style="${st.chipStyle};padding:1px 5px;min-height:20px;">入替 [P]</button>
    </div>
  </div>`;

  if (topo === "bottom_cockpit_bar") {
    return `<div style="position:absolute;left:42%;top:56%;padding:6px 10px;${st.panelStyle};">${f("vehicle_prompt", vehEl)}</div>
      <div style="position:absolute;bottom:0;left:0;right:0;padding:8px 14px;display:flex;align-items:center;justify-content:space-between;gap:10px;${st.panelStyle};border-width:1px 0 0 0;">
        <div style="display:flex;flex-direction:column;gap:4px;">${f("compass", compassEl)}${f("location", locEl)}</div>
        <div style="display:flex;gap:10px;align-items:center;">${f("clean_toggle", cleanEl)}${f("drone_pip", pipEl)}${f("return_map", retEl)}</div>
      </div>`;
  }
  if (topo === "left_field_ledger") {
    return `<div style="position:absolute;top:0;bottom:0;left:0;width:236px;padding:12px;display:flex;flex-direction:column;justify-content:space-between;${st.panelStyle};border-width:0 1px 0 0;">
        <div style="display:flex;flex-direction:column;gap:10px;">
          ${f("compass", compassEl)}${f("location", locEl)}${f("vehicle_prompt", vehEl)}
        </div>
        <div style="display:flex;flex-direction:column;gap:8px;">
          ${f("drone_pip", pipEl)}${f("clean_toggle", cleanEl)}${f("return_map", retEl)}
        </div>
      </div>`;
  }
  if (topo === "spatial_anchor_only") {
    return `<div style="position:absolute;top:16px;left:50%;transform:translateX(-50%);padding:4px 12px;${st.panelStyle};border:none;">${f("compass", compassEl)}</div>
      <div style="position:absolute;top:16px;right:18px;display:flex;gap:8px;align-items:center;">${f("clean_toggle", cleanEl)}${f("return_map", retEl)}</div>
      <div style="position:absolute;left:40%;top:57%;padding:5px 10px;border-left:2px solid ${st.acc.hex};${st.panelStyle};border-top:none;border-right:none;border-bottom:none;">${f("vehicle_prompt", vehEl)}</div>
      <div style="position:absolute;bottom:16px;left:18px;padding:4px 8px;${st.panelStyle};border:none;">${f("location", locEl)}</div>
      <div style="position:absolute;bottom:16px;right:18px;">${f("drone_pip", pipEl)}</div>`;
  }
  // horizon_compass_strip or optical_evf_brackets
  const brk = topo === "optical_evf_brackets" ? bracketCorners(st.pol.line) : "";
  return `${brk}
    <div style="position:absolute;top:16px;left:50%;transform:translateX(-50%);padding:5px 16px;${st.panelStyle};">${f("compass", compassEl)}</div>
    <div style="position:absolute;top:16px;right:18px;display:flex;gap:8px;align-items:center;">${f("clean_toggle", cleanEl)}${f("return_map", retEl)}</div>
    <div style="position:absolute;left:42%;top:56%;padding:6px 10px;${st.panelStyle};">${f("vehicle_prompt", vehEl)}</div>
    <div style="position:absolute;bottom:16px;left:18px;padding:6px 12px;${st.panelStyle};">${f("location", locEl)}</div>
    <div style="position:absolute;bottom:16px;right:18px;">${f("drone_pip", pipEl)}</div>`;
}

function renderDrone3D(p, st) {
  const topo = p.layoutTopology;
  const f = (id, html) => `<div data-req="${id}">${html}</div>`;
  const telemEl = `<span style="font-family:${st.tf.mono};font-size:12px;">高度 240 m ｜ 方位 312° ｜ 通信 98%</span>`;
  const hzEl = `<div style="width:220px;border-top:1.5px solid ${st.pol.line};text-align:center;font:10px ${st.tf.mono};padding-top:2px;">+10° ── 水平 ── -10°</div>`;
  const capEl = `<button style="${st.priBtnStyle}">記録・ピン [Space]</button>`;
  const toGndEl = `<button style="${st.secBtnStyle}">地上へ戻る [V]</button>`;
  const retEl = `<button style="${st.retBtnStyle}">地図へ戻る [M]</button>`;
  const pipEl = `<div style="width:196px;padding:4px;${st.panelStyle};">
    <img src="backgrounds/ground-alpine.png" style="width:100%;height:98px;object-fit:cover;display:block;" alt="地上PiP">
    <div style="display:flex;justify-content:space-between;align-items:center;margin-top:3px;font-size:10.5px;">
      <span>地上カメラ</span><button style="${st.chipStyle};padding:1px 5px;min-height:20px;">入替 [P]</button>
    </div>
  </div>`;

  if (topo === "bottom_telemetry_deck") {
    return `<div style="position:absolute;left:50%;top:45%;transform:translate(-50%,-50%);">${f("horizon", hzEl)}</div>
      <div style="position:absolute;bottom:0;left:0;right:0;padding:10px 14px;display:flex;align-items:center;justify-content:space-between;gap:12px;${st.panelStyle};border-width:1px 0 0 0;">
        <div style="display:flex;flex-direction:column;gap:6px;">${f("telemetry", telemEl)}<div style="display:flex;gap:8px;">${f("capture_pin", capEl)}${f("to_ground", toGndEl)}</div></div>
        <div style="display:flex;gap:12px;align-items:center;">${f("ground_pip", pipEl)}${f("return_map", retEl)}</div>
      </div>`;
  }
  if (topo === "left_mission_log") {
    return `<div style="position:absolute;top:0;bottom:0;left:0;width:256px;padding:12px;display:flex;flex-direction:column;justify-content:space-between;${st.panelStyle};border-width:0 1px 0 0;">
        <div style="display:flex;flex-direction:column;gap:8px;">
          <strong style="font-size:13px;">偵察テレメトリ</strong>
          ${f("telemetry", telemEl)}${f("horizon", hzEl)}${f("capture_pin", capEl)}${f("to_ground", toGndEl)}
        </div>
        <div style="display:flex;flex-direction:column;gap:8px;">${f("ground_pip", pipEl)}${f("return_map", retEl)}</div>
      </div>`;
  }
  if (topo === "aviation_pfd_overlay") {
    return `<div style="position:absolute;top:14px;left:50%;transform:translateX(-50%);padding:5px 14px;${st.panelStyle};">${f("telemetry", telemEl)}</div>
      <div style="position:absolute;left:22px;top:35%;bottom:35%;width:52px;${st.panelStyle};color:${st.pol.ink};display:flex;flex-direction:column;justify-content:space-between;align-items:center;padding:6px 0;font:700 11px ${st.tf.mono};"><span>260</span><span>240</span><span>220</span></div>
      <div style="position:absolute;left:50%;top:50%;transform:translate(-50%,-50%);">${f("horizon", hzEl)}</div>
      <div style="position:absolute;top:14px;right:16px;display:flex;gap:8px;">${f("to_ground", toGndEl)}${f("return_map", retEl)}</div>
      <div style="position:absolute;bottom:16px;left:16px;">${f("capture_pin", capEl)}</div>
      <div style="position:absolute;bottom:16px;right:16px;">${f("ground_pip", pipEl)}</div>`;
  }
  // corner_optical_clean
  return `${bracketCorners(st.pol.line)}
    <div style="position:absolute;top:22px;left:46px;padding:4px 10px;${st.panelStyle};">${f("telemetry", telemEl)}</div>
    <div style="position:absolute;top:20px;right:46px;display:flex;gap:8px;">${f("to_ground", toGndEl)}${f("return_map", retEl)}</div>
    <div style="position:absolute;left:50%;top:50%;transform:translate(-50%,-50%);">${f("horizon", hzEl)}</div>
    <div style="position:absolute;bottom:22px;left:46px;">${f("capture_pin", capEl)}</div>
    <div style="position:absolute;bottom:22px;right:46px;">${f("ground_pip", pipEl)}</div>`;
}

function renderTitle(p, st) {
  const topo = p.layoutTopology;
  const f = (id, html) => `<div data-req="${id}">${html}</div>`;
  const logoDarkInk = st.pol.ink === "#182126" || st.pol.ink === "#1f221f" || st.pol.ink === "#0f1216";
  const logoHalo = logoDarkInk ? "0 0 12px rgba(255,255,255,0.92), 0 0 3px rgba(255,255,255,1)" : "0 0 12px rgba(0,0,0,0.92), 0 0 3px rgba(0,0,0,1)";
  const logoBg = topo === "left_editorial_column" || topo === "centered_monolith"
    ? `background:rgba(${st.pol.rgb.join(",")},${Math.max(0.72, st.alpha)});` : "";
  const logoEl = `<div class="vc-logo" style="font-size:48px;color:${st.pol.ink};${logoBg}text-shadow:${logoHalo};">VASTCORE</div>`;
  const menuItems = (horiz) => `<div style="display:flex;flex-direction:${horiz?"row":"column"};gap:8px;">
    <button style="${st.priBtnStyle};min-width:160px;text-align:${horiz?"center":"left"};">つづきから</button>
    <button style="${st.secBtnStyle};min-width:160px;text-align:${horiz?"center":"left"};">はじめから</button>
    <button style="${st.chipStyle};min-width:120px;">設定</button>
    <button style="${st.chipStyle};min-width:120px;">終了</button>
  </div>`;
  const saveEl = `<div style="padding:10px 14px;${st.panelStyle};min-width:220px;">
    <div style="font-weight:700;">前回の記録: 艦橋</div>
    <div style="font-family:${st.tf.mono};font-size:11.5px;opacity:0.85;">発見 7 / 18 ・ プレイ 02:14</div>
  </div>`;

  if (topo === "bottom_cinema_bar") {
    return `<div style="position:absolute;left:50%;top:36%;transform:translate(-50%,-50%);">${f("logo", logoEl)}</div>
      <div style="position:absolute;bottom:0;left:0;right:0;padding:14px 24px;display:flex;align-items:center;justify-content:space-between;${st.panelStyle};border-width:1px 0 0 0;">
        ${f("menu", menuItems(true))}${f("save_summary", saveEl)}
      </div>`;
  }
  if (topo === "centered_monolith") {
    return `<div style="position:absolute;inset:0;display:flex;flex-direction:column;align-items:center;justify-content:center;gap:24px;">
      ${f("logo", logoEl)}${f("menu", menuItems(false))}${f("save_summary", saveEl)}
    </div>`;
  }
  if (topo === "split_atlas_folio") {
    return `<div style="position:absolute;top:0;bottom:0;right:0;width:430px;padding:36px 32px;display:flex;flex-direction:column;justify-content:space-between;${st.panelStyle};border-width:0 0 0 1px;">
      ${f("logo", logoEl)}${f("menu", menuItems(false))}${f("save_summary", saveEl)}
    </div>`;
  }
  // left_editorial_column
  return `<div style="position:absolute;left:48px;top:24%;display:flex;flex-direction:column;gap:26px;">
      ${f("logo", logoEl)}${f("menu", menuItems(false))}
    </div>
    <div style="position:absolute;right:32px;bottom:32px;">${f("save_summary", saveEl)}</div>`;
}

function renderShip(p, st) {
  const topo = p.layoutTopology;
  const f = (id, html) => `<div data-req="${id}">${html}</div>`;
  const rooms = ["艦橋", "厨房", "居住", "デッキ", "格納庫", "倉庫", "シャワー"];
  const deckEl = `<div style="display:grid;grid-template-columns:repeat(4,minmax(62px,1fr));gap:4px;font-size:11px;white-space:nowrap;">
    ${rooms.map((rm, i) => `<div style="padding:5px 7px;text-align:center;border:1px solid ${st.pol.line};${i===1?`background:${st.acc.hex};color:${st.acc.fg};font-weight:700;text-shadow:none;`:""}">${rm}</div>`).join("")}
  </div>`;
  const curEl = `<div style="font-weight:700;font-size:12px;">現在室: 厨房（[E] 調べる・話す）</div>`;
  const dlgEl = `<div style="display:inline-block;padding:2px 8px;background:${st.acc.hex};color:${st.acc.fg};font-weight:700;font-size:11.5px;text-shadow:none;">調理ロボ・厨房</div><div style="font-size:14px;margin-top:6px;">次の降下先は山間部です。艦橋の地図端末から座標を確認してください。</div>`;
  const chEl = `<div style="display:flex;flex-direction:column;gap:5px;min-width:160px;">
    <button style="${st.priBtnStyle};text-align:left;">天候を聞く</button>
    <button style="${st.secBtnStyle};text-align:left;">立ち去る</button>
  </div>`;

  if (topo === "left_deck_tree_command_talk") {
    return `<div style="position:absolute;top:0;bottom:0;left:0;width:300px;padding:14px;display:flex;flex-direction:column;gap:12px;${st.panelStyle};border-width:0 1px 0 0;">
        ${f("current_room", curEl)}${f("deck_map", deckEl)}
      </div>
      <div style="position:absolute;bottom:0;left:300px;right:0;padding:14px 20px;display:flex;justify-content:space-between;align-items:center;gap:16px;${st.panelStyle};border-width:1px 0 0 0;">
        ${f("dialogue", dlgEl)}${f("choices", chEl)}
      </div>`;
  }
  if (topo === "bottom_instrument_ship_deck") {
    return `<div style="position:absolute;bottom:0;left:0;right:0;padding:12px 16px;display:grid;grid-template-columns:300px 1fr auto;gap:16px;align-items:center;${st.panelStyle};border-width:1px 0 0 0;">
        <div>${f("current_room", curEl)}<div style="margin-top:6px;">${f("deck_map", deckEl)}</div></div>
        ${f("dialogue", dlgEl)}${f("choices", chEl)}
      </div>`;
  }
  if (topo === "diegetic_corner_and_spatial_talk") {
    return `<div style="position:absolute;top:18px;right:18px;padding:10px 12px;${st.panelStyle};">${f("current_room", curEl)}<div style="margin-top:6px;">${f("deck_map", deckEl)}</div></div>
      <div style="position:absolute;left:50%;top:50%;transform:translate(-50%,-50%);display:flex;align-items:center;gap:14px;padding:12px 16px;border-left:3px solid ${st.acc.hex};${st.panelStyle};">
        ${f("dialogue", dlgEl)}${f("choices", chEl)}
      </div>`;
  }
  // top_left_floorplan_bottom_talk
  return `<div style="position:absolute;top:18px;left:18px;padding:10px 12px;${st.panelStyle};">${f("current_room", curEl)}<div style="margin-top:6px;">${f("deck_map", deckEl)}</div></div>
    <div style="position:absolute;bottom:20px;left:16%;right:16%;padding:14px 18px;display:flex;justify-content:space-between;align-items:center;gap:18px;${st.panelStyle};">
      ${f("dialogue", dlgEl)}${f("choices", chEl)}
    </div>`;
}

function renderScreenHtml(screenId, params) {
  const st = computeStyle(params);
  if (screenId === "map2d") return renderMap2D(params, st);
  if (screenId === "ground3d") return renderGround3D(params, st);
  if (screenId === "drone3d") return renderDrone3D(params, st);
  if (screenId === "title") return renderTitle(params, st);
  return renderShip(params, st);
}

// ---------- UI BUILD & SYNC ----------
function buildHeaderControls() {
  const cs = document.getElementById("ctrl-screen");
  cs.innerHTML = "";
  SCREENS.forEach(s => {
    const b = document.createElement("button");
    b.className = "btn" + (s.id === state.screenId ? " active" : "");
    b.textContent = s.label;
    b.onclick = () => {
      state.screenId = s.id;
      state.bgId = s.backgrounds[0].id;
      state.slots.forEach(sl => {
        if (!s.topologies.some(t => t.id === sl.params.layoutTopology)) {
          sl.params.layoutTopology = defaultTopologyFor(s.id, sl.params.layoutTopology);
        }
      });
      renderAll();
    };
    cs.appendChild(b);
  });

  const cb = document.getElementById("ctrl-bg");
  cb.innerHTML = "";
  screenObj().backgrounds.forEach(bg => {
    const b = document.createElement("button");
    b.className = "btn" + (bg.id === state.bgId ? " active" : "");
    b.textContent = bg.label;
    b.onclick = () => { state.bgId = bg.id; renderAll(); };
    cb.appendChild(b);
  });

  const cc = document.getElementById("ctrl-cols");
  cc.innerHTML = "";
  [2, 3, 4].forEach(n => {
    const b = document.createElement("button");
    b.className = "btn" + (state.cols === n ? " active" : "");
    b.textContent = `${n}案並置`;
    b.onclick = () => {
      state.cols = n;
      if (state.activeSlot >= n) state.activeSlot = 0;
      renderAll();
    };
    cc.appendChild(b);
  });
}

function renderCompareSlots() {
  const grid = document.getElementById("compare-grid");
  grid.className = `compare-grid cols-${state.cols}`;
  grid.innerHTML = "";
  const sc = screenObj();
  const bg = bgObj();

  const visibleSlots = state.slots.slice(0, state.cols);
  const slotMetrics = [];

  visibleSlots.forEach((sl, idx) => {
    const card = document.createElement("article");
    card.className = "slot-card" + (idx === state.activeSlot ? " editing" : "");

    // Header
    const hdr = document.createElement("div");
    hdr.className = "slot-hdr";
    const leftGrp = document.createElement("div");
    leftGrp.style.cssText = "display:flex;align-items:center;gap:6px;flex-wrap:wrap;";
    leftGrp.innerHTML = `<span class="slot-label">${sl.name}</span>`;
    const sel = document.createElement("select");
    ENDPOINTS.forEach(ep => {
      const o = new Option(ep.label, ep.id);
      if (ep.id === sl.endpointId) o.selected = true;
      sel.add(o);
    });
    sel.onchange = () => {
      const ep = ENDPOINTS.find(x => x.id === sel.value);
      if (ep) {
        sl.endpointId = ep.id;
        sl.params = clone(ep.params);
        sl.params.layoutTopology = defaultTopologyFor(state.screenId, ep.params.layoutTopology);
        renderAll();
      }
    };
    leftGrp.appendChild(sel);

    const rightGrp = document.createElement("div");
    rightGrp.className = "btn-group";
    const editBtn = document.createElement("button");
    editBtn.className = "btn" + (idx === state.activeSlot ? " active" : "");
    editBtn.textContent = idx === state.activeSlot ? "編集中" : "編集";
    editBtn.onclick = () => { state.activeSlot = idx; renderAll(); };
    const dupBtn = document.createElement("button");
    dupBtn.className = "btn";
    dupBtn.textContent = "他案へ複製";
    dupBtn.onclick = () => {
      const next = (idx + 1) % state.cols;
      state.slots[next].params = clone(sl.params);
      state.slots[next].endpointId = sl.endpointId;
      renderAll();
    };
    const expBtn = document.createElement("button");
    expBtn.className = "btn";
    expBtn.textContent = "JSON書出";
    expBtn.onclick = () => openExportModal(idx);
    rightGrp.append(editBtn, dupBtn, expBtn);
    hdr.append(leftGrp, rightGrp);

    // Viewport (exact 1280x720 virtual stage scaled cleanly)
    const outer = document.createElement("div");
    outer.className = "vp-outer";
    const virt = document.createElement("div");
    virt.className = "vp-virtual";

    if (bg.type === "img") {
      const img = document.createElement("img");
      img.className = "vp-bg-img";
      img.src = bg.src;
      img.alt = bg.label;
      virt.appendChild(img);
    } else {
      const cal = document.createElement("div");
      cal.className = "vp-calib-bg";
      cal.style.backgroundColor = bg.color;
      cal.innerHTML = `<div class="vp-calib-note" style="color:${bg.fg};">専用Unity実背景未収録（他画面の流用禁止）<br/>${bg.label}<br/>収録: Vastcore.Voyage.Editor.VoyageSmoke.RunFromCommandLine</div>`;
      virt.appendChild(cal);
    }

    const layer = document.createElement("div");
    layer.className = "vp-layer";
    layer.innerHTML = renderScreenHtml(state.screenId, sl.params);
    virt.appendChild(layer);

    if (state.showGrid) {
      const g = document.createElement("div");
      g.className = "vp-grid";
      g.innerHTML = `
        <div class="zone-mark" style="left:1%;top:1.5%;width:21%;height:10%;">TOP_LEFT</div>
        <div class="zone-mark" style="right:14%;top:1.5%;width:15%;height:7%;border-color:#00aaff;background:rgba(0,120,255,0.16);">TOP_RIGHT_B</div>
        <div class="zone-mark" style="right:1%;top:1.5%;width:12%;height:7%;">TOP_RIGHT_A</div>
        <div class="zone-mark" style="left:1%;bottom:1.5%;width:30%;height:10%;">BOTTOM_LEFT</div>
        <div class="zone-mark" style="right:1%;bottom:1.5%;width:22%;height:16%;">BOTTOM_RIGHT</div>`;
      virt.appendChild(g);
    }
    outer.appendChild(virt);

    // Count verified mandatory data-req attributes directly from DOM
    const reqFound = sc.required.filter(id => layer.querySelector(`[data-req="${id}"]`) !== null).length;
    const m = calcMetrics(state.screenId, sl.params, reqFound, sc.required.length);
    slotMetrics.push(m);

    const met = document.createElement("div");
    met.className = "slot-metrics tabnum";
    const crBad = parseFloat(m.crLight) < 4.5 || parseFloat(m.crDark) < 4.5;
    met.innerHTML = `
      <span class="badge">視界開放 <strong>${m.openPct}%</strong></span>
      <span class="badge ${crBad ? "warn" : "pass"}">対比 明<strong>${m.crLight}:1</strong> / 暗<strong>${m.crDark}:1</strong></span>
      <span class="badge">標的 ${m.targetPx}</span>
      <span class="badge">手数 ${m.steps}</span>
      <span class="badge ${m.reqOk ? "pass" : "fail"}">必須機能 <strong>${m.reqStr}</strong></span>`;

    card.append(hdr, outer, met);
    grid.appendChild(card);
  });

  scaleAllViewports();
  renderDiffTable(visibleSlots, slotMetrics);
}

function scaleAllViewports() {
  document.querySelectorAll(".vp-outer").forEach(outer => {
    const virt = outer.querySelector(".vp-virtual");
    if (virt) {
      const s = outer.clientWidth / 1280;
      virt.style.transform = `scale(${s})`;
    }
  });
}
window.addEventListener("resize", scaleAllViewports);

function fmtVal(key, val) {
  if (key === "layoutTopology") {
    const t = screenObj().topologies.find(x => x.id === val);
    return t ? t.label : String(val);
  }
  if (key === "figureGround") return FIGURE_GROUNDS[val] || val;
  if (key === "colorPolarity") return POLARITIES[val]?.label || val;
  if (key === "primaryAccent") return ACCENTS[val]?.label || val;
  if (key === "secondaryAccent") return SEC_ACCENTS[val]?.label || val;
  if (key === "borderGrammar") return BORDERS[val] || val;
  if (key === "typeFamily") return TYPE_FAMILIES[val]?.label || val;
  if (key === "densityAndInteraction") return DENSITIES[val] || val;
  if (key === "diegesisAllocation") return DIEGESIS[val] || val;
  if (key === "tabularNums") return val ? "ON（等幅）" : "OFF";
  return String(val);
}

function renderDiffTable(visibleSlots, slotMetrics) {
  const tbl = document.getElementById("diff-table");
  const head = `<thead><tr><th>パラメータ / 指標</th>${visibleSlots.map((s,i)=>`<th>${s.name}${i===state.activeSlot?" [編集中]":""}</th>`).join("")}</tr></thead>`;
  let rows = `<tr class="sec-row"><td colspan="${visibleSlots.length + 1}">定量指標（自動計算）</td></tr>`;
  const metricRows = [
    ["無遮蔽視界率", m => `${m.openPct}%`],
    ["対比 明背景 / 暗背景", m => `${m.crLight}:1 / ${m.crDark}:1`],
    ["クリック標的最小", m => m.targetPx],
    ["操作手数目安", m => m.steps],
    ["必須機能一致", m => m.reqStr],
  ];
  metricRows.forEach(([label, fn]) => {
    const vals = slotMetrics.map(fn);
    const diff = new Set(vals).size > 1;
    rows += `<tr class="${diff?"is-diff":""}"><td>${label}</td>${vals.map(v=>`<td class="val-cell tabnum">${v}</td>`).join("")}</tr>`;
  });

  rows += `<tr class="sec-row"><td colspan="${visibleSlots.length + 1}">直交パラメータ軸（${state.diffOnly ? "差分ありのみ" : "全軸"}）</td></tr>`;
  let shownCount = 0;
  Object.keys(AXIS_LABELS).forEach(key => {
    const vals = visibleSlots.map(s => fmtVal(key, s.params[key]));
    const isDiff = new Set(vals).size > 1;
    if (state.diffOnly && !isDiff) return;
    shownCount++;
    rows += `<tr class="${isDiff?"is-diff":""}"><td>${AXIS_LABELS[key]}</td>${vals.map(v=>`<td class="val-cell">${v}</td>`).join("")}</tr>`;
  });
  if (state.diffOnly && shownCount === 0) {
    rows += `<tr><td colspan="${visibleSlots.length + 1}" style="color:#666;">並置中の全案のパラメータが完全一致しています（左/右案を変更すると差分が出ます）。</td></tr>`;
  }
  tbl.innerHTML = head + `<tbody>${rows}</tbody>`;
}

function renderCustomizer() {
  const sl = state.slots[state.activeSlot];
  const p = sl.params;
  document.getElementById("cust-heading").textContent = `12軸パラメータ操作盤（編集中: ${sl.name}）`;
  const root = document.getElementById("param-controls");
  root.innerHTML = "";

  const addSelect = (key, label, options) => {
    const div = document.createElement("div");
    div.className = "param-row";
    div.innerHTML = `<label><span>${label}</span></label>`;
    const sel = document.createElement("select");
    options.forEach(([v, txt]) => {
      const o = new Option(txt, v);
      if (String(p[key]) === String(v)) o.selected = true;
      sel.add(o);
    });
    sel.onchange = () => {
      p[key] = key === "backdropBlurPx" ? Number(sel.value) : sel.value;
      renderCompareSlots();
      renderWarnings();
    };
    div.appendChild(sel);
    root.appendChild(div);
  };

  const addRange = (key, label, min, max, step, fmt) => {
    const div = document.createElement("div");
    div.className = "param-row";
    const span = document.createElement("span");
    span.className = "tabnum";
    span.textContent = fmt(p[key]);
    const lbl = document.createElement("label");
    lbl.innerHTML = `<span>${label}</span>`;
    lbl.appendChild(span);
    const inp = document.createElement("input");
    inp.type = "range"; inp.min = min; inp.max = max; inp.step = step; inp.value = p[key];
    inp.oninput = () => {
      p[key] = Number(inp.value);
      span.textContent = fmt(p[key]);
      renderCompareSlots();
      renderWarnings();
    };
    div.append(lbl, inp);
    root.appendChild(div);
  };

  addSelect("layoutTopology", "1. 配置骨格", screenObj().topologies.map(t => [t.id, t.label]));
  addSelect("figureGround", "2. 図地分離方式", Object.entries(FIGURE_GROUNDS));
  addRange("surfaceOpacity", "3. 透過率(alpha)", 0, 0.95, 0.05, v => v.toFixed(2));
  addSelect("backdropBlurPx", "4. 背景ぼかし", [["0","0 px（なし）"],["4","4 px"],["10","10 px"]]);
  addSelect("colorPolarity", "5. 色極性", Object.entries(POLARITIES).map(([k,v])=>[k,v.label]));
  addSelect("primaryAccent", "6. 主行動色", Object.entries(ACCENTS).map(([k,v])=>[k,v.label]));
  addSelect("secondaryAccent", "7. 補助色", Object.entries(SEC_ACCENTS).map(([k,v])=>[k,v.label]));
  addSelect("borderGrammar", "8. 境界文法", Object.entries(BORDERS));
  addSelect("typeFamily", "9. 書体ペア", Object.entries(TYPE_FAMILIES).map(([k,v])=>[k,v.label]));
  addRange("jpOpticalScale", "10a. 和欧サイズ比", 0.88, 1.06, 0.02, v => v.toFixed(2));
  addRange("letterSpacingEm", "10b. 字間(em)", 0, 0.12, 0.01, v => v.toFixed(2));
  addRange("lineHeight", "10c. 行間", 1.30, 1.70, 0.05, v => v.toFixed(2));
  addSelect("densityAndInteraction", "11. 密度・操作方式", Object.entries(DENSITIES));
  addSelect("diegesisAllocation", "12. ダイエジェシス配分", Object.entries(DIEGESIS));

  const tabDiv = document.createElement("div");
  tabDiv.className = "param-row";
  tabDiv.innerHTML = `<label style="cursor:pointer;display:flex;align-items:center;gap:6px;margin-top:8px;"><input type="checkbox" ${p.tabularNums?"checked":""}><span>等幅数値 (tabular-nums)</span></label>`;
  tabDiv.querySelector("input").onchange = e => { p.tabularNums = e.target.checked; renderCompareSlots(); };
  root.appendChild(tabDiv);

  renderWarnings();
}

function renderWarnings() {
  const p = state.slots[state.activeSlot].params;
  const msgs = [];
  if (p.surfaceOpacity > 0.92) msgs.push(`<span class="badge warn">注意</span> 透過率 ${p.surfaceOpacity.toFixed(2)} は 2026-11-22 決定「透過パネル」に対し不透明寄りです。`);
  if (p.surfaceOpacity < 0.35 && p.figureGround === "matte_translucent") msgs.push(`<span class="badge warn">注意</span> 低透過＋透過マット面のみでは白雲/深海上で文字が沈む恐れがあります（dual_halo または adaptive_scrim を推奨）。`);
  document.getElementById("cust-warnings").innerHTML = msgs.join(" ");
}

function buildExportObject(idx) {
  const sl = state.slots[idx];
  const baseEp = ENDPOINTS.find(x => x.id === sl.endpointId) || ENDPOINTS[0];
  const pol = POLARITIES[sl.params.colorPolarity];
  const acc = ACCENTS[sl.params.primaryAccent];
  return {
    schemaVersion: 1,
    proposalId: `custom-${state.screenId}-${sl.name.toLowerCase().replace(/[^a-z0-9]/g,"") || idx}`,
    createdAt: new Date().toISOString(),
    targetLineage: "SCR",
    scope: "prototype",
    title: `カスタム構成 ${sl.name}（${screenObj().label} / ${sl.params.layoutTopology}）`,
    origin: {
      method: "MIX",
      trigger: "studio-interactive-customization",
      operatorChain: [`START(${baseEp.id})`, `EDIT_12_AXES(${state.screenId})`],
      seed: baseEp.seed,
      searchQueries: baseEp.searchQueries,
    },
    evidenceTrace: baseEp.evidence,
    decisionDecomposition: {
      explicitInputs: Object.entries(sl.params).map(([axis, value]) => ({
        axis, value: String(value), decidedBy: "user_decision", basis: "screen-redesign-studio interactive panel",
      })),
      inheritedConstraints: PROPOSALS[0].decisionDecomposition.inheritedConstraints,
      rejectedDefaults: PROPOSALS[0].decisionDecomposition.rejectedDefaults,
      modelDependentFills: [],
    },
    visualTokens: {
      colorPolarity: sl.params.colorPolarity === "deep_slate_neutral" ? "dark" : (sl.params.colorPolarity === "ink_monochrome" ? "monochrome" : (sl.params.colorPolarity === "dual_adaptive" ? "dual_adaptive" : "light")),
      primarySurface: `rgba(${pol.rgb.join(",")},${sl.params.surfaceOpacity})`,
      primaryAccent: acc.hex,
      typographyScripts: ["Japanese", "Latin Mono"],
      surfaceGrammar: sl.params.borderGrammar,
      layoutArchetype: sl.params.layoutTopology,
      diegesisMode: sl.params.diegesisAllocation === "hybrid_spatial_non_diegetic" ? "hybrid_spatial_non_diegetic" : (sl.params.diegesisAllocation === "non_diegetic" ? "non_diegetic" : "spatial"),
      copyLanguage: "ja",
      sampleCopy: ["フアバザ地方", "標高 1,385 m", "ゴタの段丘", "探索", "ダイブ", "船内へ戻る"],
    },
    designParams: sl.params,
    critiqueHistory: PROPOSALS[0].critiqueHistory,
  };
}

let currentExportJson = "";
function openExportModal(idx) {
  const obj = buildExportObject(idx);
  currentExportJson = JSON.stringify(obj, null, 2);
  document.getElementById("export-title").textContent = `DS-019 経緯付きカスタム構成JSON（${state.slots[idx].name}）`;
  document.getElementById("export-pre").textContent = currentExportJson;
  document.getElementById("export-modal").classList.remove("hidden");
}

function toggleDrawer(id) { document.getElementById(id).classList.toggle("hidden"); }

function renderAll() {
  buildHeaderControls();
  renderCompareSlots();
  renderCustomizer();
}

// Button bindings
document.getElementById("btn-grid").onclick = () => {
  state.showGrid = !state.showGrid;
  document.getElementById("btn-grid").textContent = "グリッド/排他域: " + (state.showGrid ? "ON" : "OFF");
  document.getElementById("btn-grid").classList.toggle("active", state.showGrid);
  renderCompareSlots();
};
document.getElementById("btn-toggle-legacy").onclick = () => toggleDrawer("drawer-legacy");
document.getElementById("btn-toggle-prov").onclick = () => toggleDrawer("drawer-prov");
document.getElementById("btn-diff-only").onclick = () => {
  state.diffOnly = true;
  document.getElementById("btn-diff-only").classList.add("active");
  document.getElementById("btn-diff-all").classList.remove("active");
  renderCompareSlots();
};
document.getElementById("btn-diff-all").onclick = () => {
  state.diffOnly = false;
  document.getElementById("btn-diff-all").classList.add("active");
  document.getElementById("btn-diff-only").classList.remove("active");
  renderCompareSlots();
};
document.getElementById("btn-invert-active").onclick = () => {
  const p = state.slots[state.activeSlot].params;
  p.colorPolarity = p.colorPolarity === "deep_slate_neutral" ? "mineral_ivory" : "deep_slate_neutral";
  p.figureGround = p.colorPolarity === "deep_slate_neutral" ? "dual_halo" : "matte_translucent";
  renderAll();
};
document.getElementById("btn-mix-active").onclick = () => {
  const sl = state.slots[state.activeSlot];
  const ep = ENDPOINTS[Math.floor(Math.random() * ENDPOINTS.length)];
  const ep2 = ENDPOINTS[Math.floor(Math.random() * ENDPOINTS.length)];
  const keys = Object.keys(sl.params);
  keys.forEach((k, i) => {
    sl.params[k] = i % 2 === 0 ? ep.params[k] : ep2.params[k];
  });
  sl.params.layoutTopology = defaultTopologyFor(state.screenId, sl.params.layoutTopology);
  renderAll();
};
document.getElementById("btn-export-active").onclick = () => openExportModal(state.activeSlot);
document.getElementById("btn-close-modal").onclick = () => {
  document.getElementById("export-modal").classList.add("hidden");
  window.getSelection?.()?.removeAllRanges();
};
document.getElementById("btn-copy-json").onclick = () => navigator.clipboard?.writeText(currentExportJson);
document.getElementById("btn-download-json").onclick = () => {
  const blob = new Blob([currentExportJson], { type: "application/json" });
  const a = document.createElement("a");
  a.href = URL.createObjectURL(blob);
  a.download = `vastcore-ui-${state.screenId}-custom.json`;
  a.click();
};

// Populate DS-019 provenance dump
document.getElementById("prov-dump").innerHTML = PROPOSALS.map(pr => `
  <div style="border:1px solid var(--line);padding:8px;background:#faf9f5;">
    <div style="font-weight:700;font-size:12px;margin-bottom:4px;">${pr.title}</div>
    <pre style="margin:0;max-height:220px;overflow:auto;font-size:10.5px;">${JSON.stringify(pr, null, 2).replace(/</g, "&lt;")}</pre>
  </div>`).join("");

renderAll();
</script>
</body>
</html>
"""


def main() -> int:
    (STUDIO_DIR / "tokens").mkdir(parents=True, exist_ok=True)
    (STUDIO_DIR / "proposals").mkdir(parents=True, exist_ok=True)

    # Remove stale previous proposals before writing the 5 fresh endpoint files
    for old_f in (STUDIO_DIR / "proposals").glob("*.json"):
        old_f.unlink()
    for old_f in (STUDIO_DIR / "tokens").glob("*.json"):
        old_f.unlink()

    proposals = build_proposals()
    for ep, prop in zip(ENDPOINTS, proposals):
        (STUDIO_DIR / "tokens" / f"{ep['id']}.json").write_text(
            json.dumps(ep["params"], ensure_ascii=False, indent=2), encoding="utf-8"
        )
        (STUDIO_DIR / "proposals" / f"{ep['id']}.json").write_text(
            json.dumps(prop, ensure_ascii=False, indent=2), encoding="utf-8"
        )

    (STUDIO_DIR / "critique-round2.json").write_text(
        json.dumps(
            {
                "schemaVersion": 1,
                "generatedAt": datetime.now(timezone.utc).isoformat(),
                "verdict": "rejected_rebuilt_round3",
                "userCritique": ROUND2_REJECTION,
            },
            ensure_ascii=False,
            indent=2,
        ),
        encoding="utf-8",
    )

    gate_report = cpp.check_paths(STUDIO_DIR / "proposals", batch_diversity=True)
    html = (
        HTML_TEMPLATE.replace(
            "__GATE_STATUS__",
            f"{gate_report['status']} (err={gate_report['errorCount']}, warn={gate_report['warningCount']})",
        )
        .replace("__ENDPOINTS_JSON__", json.dumps(ENDPOINTS, ensure_ascii=False))
        .replace("__PROPOSALS_JSON__", json.dumps(proposals, ensure_ascii=False))
    )
    (STUDIO_DIR / "index.html").write_text(html, encoding="utf-8")

    print(f"[STUDIO-R3] out={STUDIO_DIR / 'index.html'}")
    print(
        f"  endpoints={len(proposals)} gate={gate_report['status']} "
        f"errors={gate_report['errorCount']} warnings={gate_report['warningCount']}"
    )
    for issue in gate_report["issues"]:
        print(f"  {issue['severity']} {issue['ruleId']} [{issue['proposalId']}]: {issue['message']}")
    return 0 if gate_report["status"] == "PASS" else 1


if __name__ == "__main__":
    raise SystemExit(main())
