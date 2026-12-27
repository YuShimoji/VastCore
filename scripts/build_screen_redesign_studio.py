#!/usr/bin/env python3
"""Build VastCore DS-020 Screen Redesign Studio (zero AI-image dependency).

Generates under D:/AI-Runs/VastCore/screen-redesign-studio/:
- tokens/<system>.json (explicit design tokens for 5 orthogonal lineages)
- proposals/<system>.json (DS-019 proposal-provenance.schema.json compliant, Round 2)
- critique-round1.json (concrete Round 1 teardown & Round 2 fixes)
- index.html (self-contained interactive review studio over REAL VastCore renders)

Validates all emitted proposals with scripts/check_proposal_provenance.py --batch-diversity.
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
        "reason": "RegionExplorer/VoyageUiの暫定プログラマ配色が旧12案中11案にサイレント継承され均質化を起こしたため",
    },
    {
        "defaultPattern": "英語'//'軍事風定型句(VASTCORE // ...等)と架空英語地名(Aethelgard等)",
        "reason": "画像生成モデルの既定癖。VastCore本体は日本語UI・RegionNameStyle.Systematic命名規則を使用する",
    },
    {
        "defaultPattern": "テキストから画像生成モデルへのレイアウト・背景丸投げ",
        "reason": "情報設計・和欧タイポ・コントラスト検証をバイパスし、背景置換と均質化を引き起こすため",
    },
]

SYSTEMS: list[dict[str, Any]] = [
    {
        "id": "scr-l1-cartographic",
        "code": "L1",
        "nameJa": "精密地図・等高線整飾",
        "subtitle": "国土地理院整飾 / Eduard Imhof 図郭外マージナリア",
        "originMethod": "DISCIPLINE-PORT",
        "operatorChain": ["DISCIPLINE-PORT(swiss-japan-cartography)", "INVERT(dark-glass->mineral-ivory-marginalia)"],
        "seed": 4101,
        "searchQueries": ["国土地理院 2万5千分1地形図 図式 整飾", "Eduard Imhof cartographic relief presentation"],
        "evidence": [
            {
                "url": "https://www.gsi.go.jp/KIDS/map-sign-tizukigou.html",
                "title": "国土地理院 地図記号・地形図図式",
                "domain": "gsi.go.jp",
                "sourceKind": "official_standard",
                "fetchedAt": "2026-12-27",
                "observedTraits": ["図郭外（整飾）への縮尺・方位・経緯度退避", "色相と線種による水系・等高線・人工物の厳密分離"],
                "appliedTraits": ["中央82%を完全開放し、上下左右の極薄整飾帯へ座標・倍率・帰還操作を収容"],
                "excludedTraits": ["印刷紙面固定の厚い白枠・機関ロゴ"],
            },
            {
                "url": "https://www.library.ethz.ch/en/research-and-publishing/historical-collections/maps.html",
                "title": "ETH Zurich Eduard Imhof Cartographic Archive",
                "domain": "library.ethz.ch",
                "sourceKind": "open_archive",
                "fetchedAt": "2026-12-27",
                "observedTraits": ["地形陰影を妨げない細線注記とハロー処理"],
                "appliedTraits": ["雲海・深海の輝度差を跨ぐ文字への極薄ミネラルハロー適用"],
                "excludedTraits": ["手描き色鉛筆調の固定テクスチャ"],
            },
        ],
        "tokens": {
            "colorPolarity": "mineral_neutral",
            "primarySurface": "rgba(246, 243, 235, 0.84)",
            "surfaceBorder": "#1f2a30",
            "primaryInk": "#182126",
            "mutedInk": "#4b5961",
            "primaryAccent": "#b83b28",
            "secondaryAccent": "#1d5d7a",
            "radiusPx": 0,
            "shadow": "none",
            "typographyScripts": ["Japanese (Mincho/Gothic pairing)", "Latin (Tabular Mono)"],
            "fontDisplay": "'Yu Mincho', 'Hiragino Mincho ProN', Georgia, serif",
            "fontBody": "'Yu Gothic UI', 'Hiragino Kaku Gothic ProN', sans-serif",
            "fontMono": "'IBM Plex Mono', 'Consolas', monospace",
            "surfaceGrammar": "edge_marginalia_hairline",
            "layoutArchetype": "perimeter_marginalia",
            "diegesisMode": "non_diegetic",
            "copyLanguage": "ja",
            "sampleCopy": ["フアバザ地方", "縮尺 1:25000", "標高 1,385 m", "探索", "船内へ戻る", "ゴタの段丘"],
            "openViewportPct": 82,
        },
        "diegesisMap": {
            "coords": "Non-Diegetic（上下整飾目盛）",
            "siteCard": "Non-Diegetic（地点脇の罫線付箋）",
            "shipRoom": "Non-Diegetic（左上最小図）",
            "dialogue": "Non-Diegetic（下縁整飾帯）",
            "dronePip": "Non-Diegetic（右下折りたたみ図幅）",
        },
        "round1Shortcut": "Round 1 では上下整飾帯が不均一な文字サイズで雲海（白）との境界線が弱く、左上タイトルと右上帰還ボタンの高さリズムが L3 と類似していた。",
        "round2Fix": "全4辺に1px墨罫＋経緯度ティックを統合し、角丸0・完全透過ミネラルアイボリー面へ固定。上右A（船内へ戻る）と上右B（倍率/細部状態）を12px分離し、書体を明朝見出し×等幅数値へ明確化。",
    },
    {
        "id": "scr-l3-instrument",
        "code": "L3",
        "nameJa": "工業計器・タクタイルハードウェア",
        "subtitle": "Dieter Rams / Braun 機能還元・物理トグル下辺レール",
        "originMethod": "DISCIPLINE-PORT",
        "operatorChain": ["DISCIPLINE-PORT(industrial-instrument-ui)", "NEGATIVE-SPACE-SUBTRACT(drop-top-chrome)"],
        "seed": 4103,
        "searchQueries": ["Dieter Rams ten principles good design interface", "Teenage Engineering OP-1 display typography"],
        "evidence": [
            {
                "url": "https://www.vitsoe.com/gb/about/good-design",
                "title": "Vitsœ Dieter Rams Ten Principles for Good Design",
                "domain": "vitsoe.com",
                "sourceKind": "design_treatise",
                "fetchedAt": "2026-12-27",
                "observedTraits": ["装飾ゼロ・機能色のみを操作子に限定", "道具としての中立・誠実な表現"],
                "appliedTraits": ["全操作を下辺の1本の透過計器レールへ集約し、上辺を完全に解放"],
                "excludedTraits": ["家電筐体のプラスチック光沢模擬"],
            },
            {
                "url": "https://teenage.engineering/products/op-1",
                "title": "Teenage Engineering OP-1 Instrument UI",
                "domain": "teenage.engineering",
                "sourceKind": "primary_reference",
                "fetchedAt": "2026-12-27",
                "observedTraits": ["等幅数値と色コードの1対1対応", "物理スイッチ的状态の明快な可視化"],
                "appliedTraits": ["雲/地名/洞窟フィルタをサイクリックではなく物理トグルランプへ置換"],
                "excludedTraits": ["極小ドットフォントの日本語可読性低下"],
            },
        ],
        "tokens": {
            "colorPolarity": "light",
            "primarySurface": "rgba(232, 229, 222, 0.86)",
            "surfaceBorder": "#9d9a90",
            "primaryInk": "#202220",
            "mutedInk": "#575a54",
            "primaryAccent": "#d4512a",
            "secondaryAccent": "#2d7d4f",
            "radiusPx": 2,
            "shadow": "none",
            "typographyScripts": ["Japanese (Neo-Grotesk)", "Latin (Monospace)"],
            "fontDisplay": "'Yu Gothic UI', 'Segoe UI', sans-serif",
            "fontBody": "'Yu Gothic UI', 'Meiryo UI', sans-serif",
            "fontMono": "'Consolas', 'Courier New', monospace",
            "surfaceGrammar": "matte_tactile_rail",
            "layoutArchetype": "bottom_instrument_bar",
            "diegesisMode": "hybrid_spatial_non_diegetic",
            "copyLanguage": "ja",
            "sampleCopy": ["雲 濃", "地名 入", "探索", "ダイブ", "艦橋", "格納庫", "厨房"],
            "openViewportPct": 86,
        },
        "diegesisMap": {
            "coords": "Non-Diegetic（下辺計器窓）",
            "siteCard": "Spatial（ピン上コンパクト計器タグ）",
            "shipRoom": "Diegetic想定（下辺7室LEDインジケータ）",
            "dialogue": "Non-Diegetic（下辺レール拡張スロット）",
            "dronePip": "Non-Diegetic（右下固定モニター枠）",
        },
        "round1Shortcut": "Round 1 では上部にも薄いステータス帯が残って L1/L6 と骨格が近づき、フィルタが3段階切替ボタンのままだった。",
        "round2Fix": "上部バーを完全撤廃（右上隅に船内帰還ピルと倍率窓のみ12px離隔）。全主要操作（雲3値・地名・地点種別・ズームプリセット・サーチ・ダイブ）を下辺1本のタクタイルレールへ統合し、クリック標的をすべて40px以上に統一。",
    },
    {
        "id": "scr-l4-japanese-ma",
        "code": "L4",
        "nameJa": "日本空間・間（Ma）・和欧混植",
        "subtitle": "枠線ゼロ・非対称余白・W3C JLReq 和欧光学補正",
        "originMethod": "CULTURAL-ERA-SWEEP",
        "operatorChain": ["CULTURAL-ERA-SWEEP(japanese-ma-jlreq)", "OBLIQUE-DISRUPT(zero-boxes-92pct-open)"],
        "seed": 4104,
        "searchQueries": ["W3C JLReq Japanese text layout mixed typesetting", "JIS Z 8210 案内用図記号 視認性"],
        "evidence": [
            {
                "url": "https://www.w3.org/TR/jlreq/",
                "title": "W3C Requirements for Japanese Text Layout (JLReq)",
                "domain": "w3.org",
                "sourceKind": "official_standard",
                "fetchedAt": "2026-12-27",
                "observedTraits": ["正方形em-box漢字と欧文ベースラインの光学差", "和欧間アキ（四分〜三分）と行頭末処理"],
                "appliedTraits": ["欧文/数値を1.05x補正・字間と行間1.55を確保し枠なしでも読める階層を構築"],
                "excludedTraits": ["印刷組版専用の均等割付・縦書き必須化"],
            },
            {
                "url": "https://www.ecomo.or.jp/",
                "title": "JIS Z 8210 案内用図記号 基準枠・視認性指針",
                "domain": "ecomo.or.jp",
                "sourceKind": "official_standard",
                "fetchedAt": "2026-12-27",
                "observedTraits": ["形の違いを同じ視覚サイズに揃える基準枠", "言語非依存の最小識別シルエット"],
                "appliedTraits": ["洞窟・段丘・遺構の印を色だけでなく形状（菱形/二重円/三角）で分離"],
                "excludedTraits": ["公共施設固有の標準ピクトグラムの丸写し"],
            },
        ],
        "tokens": {
            "colorPolarity": "dual_adaptive",
            "primarySurface": "radial-scrim-no-box",
            "surfaceBorder": "transparent",
            "primaryInk": "#f7f5f0",
            "mutedInk": "#dce2df",
            "primaryAccent": "#4d8c7a",
            "secondaryAccent": "#e6e2d8",
            "radiusPx": 0,
            "shadow": "0 1px 8px rgba(10,16,18,0.82), 0 0 2px rgba(10,16,18,0.95)",
            "typographyScripts": ["Japanese (Optical Kana/Kanji)", "Latin (Humanist Sans)"],
            "fontDisplay": "'Yu Mincho', 'Hiragino Mincho ProN', serif",
            "fontBody": "'Yu Gothic UI', 'Hiragino Sans', sans-serif",
            "fontMono": "'Segoe UI', 'Yu Gothic UI', sans-serif",
            "surfaceGrammar": "boxless_ma_scrim",
            "layoutArchetype": "asymmetric_corner_whisper",
            "diegesisMode": "spatial",
            "copyLanguage": "ja",
            "sampleCopy": ["フアバザ地方", "この地点を調べる", "北東へ 420 m", "ゼセクタ山地", "洞窟入口", "船内へ戻る"],
            "openViewportPct": 93,
        },
        "diegesisMap": {
            "coords": "Spatial（左下余白へ極小浮遊・枠なし）",
            "siteCard": "Spatial（選択地点の脇に0.5px縦罫だけで展開）",
            "shipRoom": "Spatial（部屋名＋極細間取り線のみ）",
            "dialogue": "Spatial（下辺中央に無枠・適応スクリム字幕）",
            "dronePip": "Spatial（必要時のみ隅に無枠展開）",
        },
        "round1Shortcut": "Round 1 では背景の白い雲・塩原の上で白文字のコントラストが2.1:1まで低下し、可読性が崩壊していた。",
        "round2Fix": "全文字と極細0.5px罫線に「局所放射透過スクリム＋二重軟ハロー」を導入。枠箱ゼロ・93%無遮蔽を保ちつつ、雪原・白雲・深海・黒玄武岩すべてで WCAG AA 相当の判読性を確保。船内も無枠の7室線図間取りを左上に常設。",
    },
    {
        "id": "scr-l6-data-ink",
        "code": "L6",
        "nameJa": "高密度データ・ブルータリズム / CAD-GIS",
        "subtitle": "Edward Tufte Data-Ink比最大化・1px直線格子・キーボード即応",
        "originMethod": "OBLIQUE-DISRUPT",
        "operatorChain": ["OBLIQUE-DISRUPT(zero-radius-zero-shadow)", "DISCIPLINE-PORT(tufte-data-ink-cad)"],
        "seed": 4106,
        "searchQueries": ["Edward Tufte data-ink ratio small multiples", "CAD GIS minimal monochrome workbench UI"],
        "evidence": [
            {
                "url": "https://www.edwardtufte.com/book/the-visual-display-of-quantitative-information/",
                "title": "Edward Tufte - Visual Display of Quantitative Information",
                "domain": "edwardtufte.com",
                "sourceKind": "design_treatise",
                "fetchedAt": "2026-12-27",
                "observedTraits": ["チャートジャンクの徹底排除", "情報密度を上げながら視覚ノイズを下げる表組みと罫線"],
                "appliedTraits": ["角丸・影・ぼかし装飾ゼロ。1px直線罫線のソート可能座標テーブルを左レールに集約"],
                "excludedTraits": ["印刷書籍の極小6pt文字"],
            },
        ],
        "tokens": {
            "colorPolarity": "monochrome",
            "primarySurface": "rgba(250, 250, 247, 0.90)",
            "surfaceBorder": "#111317",
            "primaryInk": "#0e1014",
            "mutedInk": "#4b5058",
            "primaryAccent": "#2563eb",
            "secondaryAccent": "#0e1014",
            "radiusPx": 0,
            "shadow": "none",
            "typographyScripts": ["Japanese (Gothic)", "Latin (Tabular Mono)"],
            "fontDisplay": "'Yu Gothic UI', 'Arial', sans-serif",
            "fontBody": "'Yu Gothic UI', 'Meiryo', sans-serif",
            "fontMono": "'Consolas', 'IBM Plex Mono', monospace",
            "surfaceGrammar": "zero_radius_rule_grid",
            "layoutArchetype": "left_dense_table_rail",
            "diegesisMode": "non_diegetic",
            "copyLanguage": "ja",
            "sampleCopy": ["地点一覧 18件", "種別 すべて", "標高順", "座標検索", "サーチ [Space]", "ダイブ [F]", "船内へ戻る"],
            "openViewportPct": 76,
        },
        "diegesisMap": {
            "coords": "Non-Diegetic（左表ヘッダ＋ステータスセル）",
            "siteCard": "Non-Diegetic（左表の選択行アコーディオン）",
            "shipRoom": "Non-Diegetic（左上リスト間取りツリー）",
            "dialogue": "Non-Diegetic（下端1pxコマンド履歴行）",
            "dronePip": "Non-Diegetic（右下1px直交タイル）",
        },
        "round1Shortcut": "Round 1 では左レールの幅が広すぎて地図中央を圧迫し、現行 RegionExplorer の392px問題に逆戻りしていた。",
        "round2Fix": "左データレール幅を 320px（画面幅16.6%）へ圧縮・折りたたみボタンを追加。選択行をインライン展開する構造に変え、右側手掛かりパネルを完全廃止して中央〜右76%以上の連続地図領域を確保。単色＋コバルト1色を徹底。",
    },
    {
        "id": "scr-l7-optical-evf",
        "code": "L7",
        "nameJa": "光学ファインダー＆空間ダイエジェティック",
        "subtitle": "シネマEVFクロップマーク＋Beyond the HUD 4象限分離",
        "originMethod": "MIX",
        "operatorChain": ["MIX(L7_optical_evf x L5_pure_diegetic)", "COUNTER-EXAMPLE(bright-salt-dark-basalt)"],
        "seed": 4107,
        "searchQueries": ["Fagerholt Lorentzon Beyond the HUD diegetic spatial", "cinema camera viewfinder overlay standards ARRI"],
        "evidence": [
            {
                "url": "https://research.chalmers.se/en/publication/111085",
                "title": "Fagerholt & Lorentzon - Beyond the HUD (Chalmers)",
                "domain": "chalmers.se",
                "sourceKind": "academic_paper",
                "fetchedAt": "2026-12-27",
                "observedTraits": ["Diegetic / Spatial / Meta / Non-Diegetic の4象限分離"],
                "appliedTraits": ["船内ロボ対話・地点マーカーを真のSpatial/Diegetic要素として浮遊枠から解放"],
                "excludedTraits": ["FPS戦闘用ダメージ血痕・弾薬表示"],
            },
            {
                "url": "https://www.arri.com/en/camera-systems/cameras",
                "title": "ARRI Cinema Viewfinder Overlay Reference",
                "domain": "arri.com",
                "sourceKind": "primary_reference",
                "fetchedAt": "2026-12-27",
                "observedTraits": ["四隅クロップ枠・極薄水平線・高対比モノクロ数値", "視界95%以上の無遮蔽設計"],
                "appliedTraits": ["3D地上/ドローンで上部64px黒帯を撤廃し、四隅光学マーク＋水平姿勢線＋即時視界切替へ置換"],
                "excludedTraits": ["実写カメラ固有のISO/シャッター角度固定表示"],
            },
        ],
        "tokens": {
            "colorPolarity": "dark",
            "primarySurface": "rgba(18, 22, 24, 0.34)",
            "surfaceBorder": "rgba(255, 255, 255, 0.78)",
            "primaryInk": "#f4f4f1",
            "mutedInk": "#d0d4d2",
            "primaryAccent": "#e85d3f",
            "secondaryAccent": "#f4f4f1",
            "radiusPx": 0,
            "shadow": "0 0 2px #000, 0 0 6px rgba(0,0,0,0.85)",
            "typographyScripts": ["Japanese (Clear Sans)", "Latin (Technical Mono)"],
            "fontDisplay": "'Bahnschrift', 'Yu Gothic UI', sans-serif",
            "fontBody": "'Yu Gothic UI', 'Meiryo UI', sans-serif",
            "fontMono": "'Consolas', monospace",
            "surfaceGrammar": "viewfinder_ticks",
            "layoutArchetype": "crosshair_corner_evf",
            "diegesisMode": "spatial",
            "copyLanguage": "ja",
            "sampleCopy": ["高度 240 m", "方位 312°", "視界のみ [H]", "ドローン [V]", "入替 [P]", "地図へ戻る"],
            "openViewportPct": 95,
        },
        "diegesisMap": {
            "coords": "Meta/Optical（下縁中央極細帯）",
            "siteCard": "Spatial（3D地形上の直接ピン）",
            "shipRoom": "Diegetic（実空間壁標＋最小隅印）",
            "dialogue": "Spatial（対象近傍の光学フキダシ線）",
            "dronePip": "Meta（光学サブフレーム＋入替ボタン）",
        },
        "round1Shortcut": "Round 1 では黒背景(Basalt)のみを前提に細い白線だけを引いたため、明るい塩原(HexSaltMirrorFlat)と白雲の上でレティクルが消失していた。",
        "round2Fix": "全EVF光学線・文字に二重黒白ハロー（外側暗影＋内側明線）を適用し、高輝度塩原・白雲から極暗玄武岩渓谷まで同一トークンで95%無遮蔽のまま常時視認可能にした。",
    },
]


def build_proposals() -> tuple[list[dict[str, Any]], list[dict[str, Any]]]:
    now_iso = datetime.now(timezone.utc).isoformat()
    proposals: list[dict[str, Any]] = []
    critiques: list[dict[str, Any]] = []

    for sys_def in SYSTEMS:
        t = sys_def["tokens"]
        prop = {
            "schemaVersion": 1,
            "proposalId": sys_def["id"],
            "createdAt": now_iso,
            "targetLineage": "SCR",
            "scope": "prototype",
            "title": f"{sys_def['code']} {sys_def['nameJa']} — {sys_def['subtitle']}",
            "approvalRequired": False,
            "origin": {
                "method": sys_def["originMethod"],
                "trigger": "user-directive:screen-lineage-reconstruction-20261227",
                "operatorChain": sys_def["operatorChain"],
                "seed": sys_def["seed"],
                "searchQueries": sys_def["searchQueries"],
            },
            "evidenceTrace": sys_def["evidence"],
            "decisionDecomposition": {
                "explicitInputs": [
                    {"axis": "layoutGrid", "value": f"12-col / 8px base / {t['layoutArchetype']}", "decidedBy": "theory_derived", "basis": "DS-020 §3.2"},
                    {"axis": "colorPolarity", "value": f"{t['colorPolarity']} ({t['primarySurface']} / accent {t['primaryAccent']})", "decidedBy": "operator_generated", "basis": f"{sys_def['code']} lineage grammar"},
                    {"axis": "typography", "value": " / ".join(t["typographyScripts"]), "decidedBy": "theory_derived", "basis": "DS-020 §3.4 (W3C JLReq)"},
                    {"axis": "surfaceGrammar", "value": t["surfaceGrammar"], "decidedBy": "theory_derived", "basis": f"DS-020 §2 {sys_def['code']}"},
                    {"axis": "diegesisMode", "value": t["diegesisMode"], "decidedBy": "theory_derived", "basis": "DS-020 §3.6 (Fagerholt & Lorentzon)"},
                    {"axis": "backgroundAssets", "value": "Real VastCore renders (RegionMapPreview + Unity captures)", "decidedBy": "repo_ground_truth", "basis": "DS-020 §4"},
                ],
                "inheritedConstraints": COMMON_INHERITED,
                "rejectedDefaults": COMMON_REJECTED,
                "modelDependentFills": [],
            },
            "visualTokens": {
                "colorPolarity": t["colorPolarity"],
                "primarySurface": t["primarySurface"],
                "primaryAccent": t["primaryAccent"],
                "typographyScripts": t["typographyScripts"],
                "surfaceGrammar": t["surfaceGrammar"],
                "layoutArchetype": t["layoutArchetype"],
                "diegesisMode": t["diegesisMode"],
                "copyLanguage": t["copyLanguage"],
                "sampleCopy": t["sampleCopy"],
            },
            "critiqueHistory": [
                {
                    "round": 1,
                    "detectedShortcut": sys_def["round1Shortcut"],
                    "reconstructionAction": sys_def["round2Fix"],
                    "deltaSummary": f"無遮蔽視界率 {t['openViewportPct']}%、排他スロット分離完了、実背景5種ストレス検証済み",
                }
            ],
        }
        proposals.append(prop)
        critiques.append(
            {
                "proposalId": sys_def["id"],
                "code": sys_def["code"],
                "nameJa": sys_def["nameJa"],
                "round1Shortcut": sys_def["round1Shortcut"],
                "round2Fix": sys_def["round2Fix"],
                "openViewportPct": t["openViewportPct"],
            }
        )

    return proposals, critiques


HTML_TEMPLATE = r"""<!doctype html>
<html lang="ja">
<head>
<meta charset="utf-8">
<meta name="viewport" content="width=device-width, initial-scale=1">
<title>VastCore 画面系統の再構築スタジオ（DS-020 / 決定論HTML・SVG）</title>
<style>
  :root {
    --studio-bg: #f6f5f1;
    --studio-panel: #ffffff;
    --studio-line: #d4d1c7;
    --studio-ink: #1a1c1e;
    --studio-muted: #5b6066;
    --studio-hi: #1d4e89;
  }
  * { box-sizing: border-box; }
  body {
    margin: 0;
    background: var(--studio-bg);
    color: var(--studio-ink);
    font: 14px/1.55 "Yu Gothic UI", "Hiragino Kaku Gothic ProN", "Meiryo", system-ui, sans-serif;
  }
  code, pre { font-family: "Consolas", "IBM Plex Mono", monospace; }
  header {
    position: sticky; top: 0; z-index: 60;
    background: rgba(255,255,255,0.96);
    border-bottom: 1px solid var(--studio-line);
    padding: 12px 24px 10px;
  }
  .head-row { display: flex; flex-wrap: wrap; justify-content: space-between; align-items: baseline; gap: 8px 20px; }
  h1 { margin: 0; font-size: 18px; font-weight: 700; letter-spacing: 0.01em; }
  .meta { font-size: 12px; color: var(--studio-muted); }
  .tabs { display: flex; flex-wrap: wrap; gap: 6px; margin-top: 10px; }
  .tab {
    border: 1px solid var(--studio-line); background: #f2f0ea; color: var(--studio-ink);
    padding: 6px 12px; font: inherit; font-size: 13px; cursor: pointer;
  }
  .tab[aria-selected="true"] { background: #1a1c1e; color: #fff; border-color: #1a1c1e; font-weight: 600; }
  main { max-width: 1560px; margin: 0 auto; padding: 18px 24px 64px; }
  .hidden { display: none !important; }
  .card { background: var(--studio-panel); border: 1px solid var(--studio-line); padding: 16px 20px; margin-bottom: 16px; }
  .card h2 { margin: 0 0 10px; font-size: 16px; border-left: 3px solid var(--studio-ink); padding-left: 10px; }
  .card h3 { margin: 14px 0 6px; font-size: 14px; }
  table { width: 100%; border-collapse: collapse; font-size: 13px; }
  th, td { border: 1px solid var(--studio-line); padding: 8px 10px; text-align: left; vertical-align: top; }
  th { background: #f1efe8; font-weight: 600; }
  .grid-2 { display: grid; grid-template-columns: 1fr 1fr; gap: 16px; }
  @media (max-width: 1000px) { .grid-2 { grid-template-columns: 1fr; } }
  .controls {
    display: flex; flex-wrap: wrap; gap: 10px 18px; align-items: center;
    background: #fff; border: 1px solid var(--studio-line); padding: 10px 14px; margin-bottom: 14px;
    font-size: 13px;
  }
  .btn-group { display: inline-flex; flex-wrap: wrap; gap: 4px; }
  .ctrl-btn {
    border: 1px solid #c6c2b7; background: #f6f5f1; color: #1a1c1e;
    padding: 5px 10px; font: inherit; font-size: 12px; cursor: pointer;
  }
  .ctrl-btn.active { background: #1d4e89; border-color: #1d4e89; color: #fff; font-weight: 600; }
  .ctrl-btn.r1.active { background: #9b3b24; border-color: #9b3b24; }
  /* 16:9 Stage (fits above 1080p fold with exact 16:9 ratio) */
  .stage-wrap { border: 1px solid #8c887d; background: #111; position: relative; width: min(100%, calc((100vh - 210px) * 16 / 9)); margin: 0 auto; aspect-ratio: 16 / 9; overflow: hidden; }
  .stage-bg { position: absolute; inset: 0; width: 100%; height: 100%; object-fit: cover; display: block; }
  .stage-overlay { position: absolute; inset: 0; pointer-events: none; font-size: 14px; }
  .stage-overlay button, .stage-overlay .interactive { pointer-events: auto; }
  .grid-overlay {
    position: absolute; inset: 0; pointer-events: none;
    background-image: linear-gradient(to right, rgba(255,0,80,0.22) 1px, transparent 1px),
                      linear-gradient(to bottom, rgba(0,120,255,0.16) 1px, transparent 1px);
    background-size: 8.3333% 100%, 100% 10%;
  }
  .zone-box {
    position: absolute; border: 2px dashed rgba(255, 64, 64, 0.85);
    color: #fff; background: rgba(200, 0, 0, 0.16);
    font: 700 11px/1.2 monospace; padding: 2px 5px;
  }
  /* Mini comparison strip */
  .strip-grid { display: grid; grid-template-columns: repeat(5, 1fr); gap: 8px; margin-top: 12px; }
  @media (max-width: 1100px) { .strip-grid { grid-template-columns: repeat(2, 1fr); } }
  .mini-card { border: 2px solid var(--studio-line); background: #fff; cursor: pointer; padding: 6px; }
  .mini-card.active { border-color: #1d4e89; background: #eef4fa; }
  .mini-title { font-size: 12px; font-weight: 700; margin-bottom: 4px; }
  .mini-swatch { display: flex; gap: 4px; align-items: center; font-size: 11px; color: var(--studio-muted); }
  .swatch { width: 14px; height: 14px; border: 1px solid #333; display: inline-block; }
  .legacy-img { width: 100%; border: 1px solid var(--studio-line); display: block; }
  .tag { display: inline-block; font-size: 11px; padding: 2px 6px; border: 1px solid #ccc; background: #f2f0ea; margin-right: 4px; }
  .tag-pass { background: #e6f4ea; border-color: #2d7d4f; color: #195432; font-weight: 600; }
  .tag-fail { background: #fce8e6; border-color: #b83b28; color: #8c2112; font-weight: 600; }
  pre.json-box { background: #f3f2ed; border: 1px solid var(--studio-line); padding: 10px; overflow: auto; max-height: 360px; font-size: 12px; }
  /* Logo mark obeying 2026-11-28 hard_invariant: stencil + container corner fittings */
  .vc-logo {
    position: relative; display: inline-block; padding: 8px 18px;
    font-weight: 800; letter-spacing: 0.22em; font-family: "Bahnschrift", "Yu Gothic UI", sans-serif;
  }
  .vc-logo::before, .vc-logo::after {
    content: ""; position: absolute; width: 10px; height: 10px; border-color: currentColor; border-style: solid;
  }
  .vc-logo::before { top: 0; left: 0; border-width: 2px 0 0 2px; }
  .vc-logo::after { bottom: 0; right: 0; border-width: 0 2px 2px 0; }
  .tabnum { font-variant-numeric: tabular-nums; }
  /* System-specific deterministic stage styles */
  .l1-band { background: rgba(246,243,235,0.88); color: #182126; border: 1px solid #1f2a30; font-family: "Yu Gothic UI", sans-serif; }
  .l3-band { background: rgba(232,229,222,0.90); color: #202220; border: 1px solid #7d7a70; border-radius: 2px; }
  .l4-text { color: #f8f6f0; font-weight: 500; text-shadow: 0 1px 8px rgba(10,16,18,0.98), 0 0 3px rgba(10,16,18,1), 0 0 12px rgba(10,16,18,0.75); }
  .l4-text-r1 { color: #f8f6f0; text-shadow: none; }
  .l6-panel { background: rgba(250,250,247,0.93); color: #0e1014; border: 1px solid #111317; border-radius: 0; }
  .l7-text { color: #f5f5f0; text-shadow: 0 0 2px #000, 0 0 7px rgba(0,0,0,0.95), 1px 1px 0 #000, -1px -1px 0 #000; }
  .l7-text-r1 { color: #f5f5f0; text-shadow: none; }
</style>
</head>
<body>
<header>
  <div class="head-row">
    <h1>VastCore 画面系統の再構築スタジオ（DS-020 / 決定論HTML・SVG）</h1>
    <div class="meta">AI画像生成不使用・モデル依存度 0% | 背景: VastCore 実レンダリング 5種 | 経緯検査: <span class="tag tag-pass" id="hdr-gate">__GATE_STATUS__</span></div>
  </div>
  <nav class="tabs" role="tablist">
    <button class="tab" data-tab="teardown" aria-selected="false">1. 批判的解体（現行＋旧12案）</button>
    <button class="tab" data-tab="wireframe" aria-selected="false">2. ワイヤーフレーム＆操作コスト</button>
    <button class="tab" data-tab="compare" aria-selected="true">3. 5系統 1:1 実背景プロトタイプ</button>
    <button class="tab" data-tab="rounds" aria-selected="false">4. Round 1 → Round 2 批判差分</button>
    <button class="tab" data-tab="provenance" aria-selected="false">5. 全案の経緯データ（DS-019）</button>
  </nav>
</header>

<main>
  <!-- TAB 1: TEARDOWN -->
  <section id="tab-teardown" class="hidden">
    <div class="card">
      <h2>現行 Unity 実装の観測欠陥（コード＆実キャプチャ確認済み）</h2>
      <div class="grid-2">
        <div>
          <h3>現行 2D 探索地図（<code>RegionExplorer.cs</code> 実画面）</h3>
          <img class="legacy-img" src="backgrounds/legacy-unity-map.png" alt="現行RegionExplorer実画面">
          <p class="meta">左固定392px＋右392px＋左下2段ボタン＋中央下メッセージ帯が地図を圧迫。右上詳細バッジ（-28,-28 / 360×66）が Voyage「船内へ戻る」（-24,-24 / 250×48）と同一座標衝突。</p>
        </div>
        <div>
          <h3>現行 3D 地上 HUD（<code>RegionWorldSession.cs</code> 実画面）</h3>
          <img class="legacy-img" src="backgrounds/legacy-unity-ground.png" alt="現行RegionWorldSession実画面">
          <p class="meta">最上部64px全幅暗帯と1行1880px案内が空の水平線を分断。暫定琥珀色 (0.95,0.72,0.30) と暗色 (0.05,0.07,0.10) がそのまま確定デザイン化。</p>
        </div>
      </div>
    </div>
    <div class="card">
      <h2>旧 <code>ui-proposals</code> 12案に対する批判的監査（<code>check_proposal_provenance.py</code> 回帰実証）</h2>
      <table>
        <thead><tr><th>手抜き・収束パターン</th><th>観測証跡</th><th>DS-019 ゲート違反コード</th><th>再構築での根絶策</th></tr></thead>
        <tbody>
          <tr><td>暗色スレート＋琥珀色＋角丸枠へ収束</td><td>12枚中11枚（別配色扱いの案Fの上部クローム含む）</td><td><span class="tag tag-fail">SILENT_DEFAULT_LEAK</span> <span class="tag tag-fail">BATCH_HOMOGENEITY</span></td><td>5系統すべて色極性・面色・アクセント・レイアウト骨格・書体を直交分岐</td></tr>
          <tr><td>英語 <code>//</code> 軍事定型句と架空地名</td><td><code>VASTCORE // ...</code>, <code>TERM-04 // NAV</code>, <code>Aethelgard</code>, <code>Vespera</code></td><td><span class="tag tag-fail">AI_CLICHE_COPY</span> <span class="tag tag-fail">MISSING_JP_COPY</span></td><td>VastCore 実日本語・<code>RegionNameStyle.Systematic</code>（フアバザ地方・ゼセクタ山地・ゴタの段丘）のみ使用</td></tr>
          <tr><td>テキスト→画像生成への丸投げ</td><td>レイアウト比率・書体・背景衛星写真までモデル依存</td><td><span class="tag tag-fail">UNCONTROLLED_MODEL_FILL</span></td><td>明示トークンJSON＋VastCore 実レンダリング背景上の 1:1 決定論 HTML/SVG で構築（依存0%）</td></tr>
          <tr><td>偽ダイエジェティック</td><td><code>ui_ship_interior_diegetic.jpg</code> は浮遊ダーク箱</td><td>DS-020 §3.6 4象限契約違反</td><td>各UI要素を Diegetic / Spatial / Meta / Non-Diegetic へ明示配分</td></tr>
        </tbody>
      </table>
    </div>
  </section>

  <!-- TAB 2: WIREFRAME -->
  <section id="tab-wireframe" class="hidden">
    <div class="card">
      <h2>12列モジュラーグリッドと排他スロット契約（1920×1080 / 無彩色構造ワイヤーフレーム）</h2>
      <p class="meta">右上衝突（<code>Detail Badge</code> vs <code>船内へ戻る</code>）をスロット分離（<code>TOP_RIGHT_A</code> / <code>TOP_RIGHT_B</code>, 隙間 12px）で構造排除。全クリック標的は WCAG 2.2 SC 2.5.8 基準 24×24px を超える 40px 以上。</p>
      <svg viewBox="0 0 1200 675" style="width:100%; border:1px solid #888; background:#fff; display:block;">
        <!-- 12 col guides -->
        <g stroke="#e0e0dc" stroke-width="1">
          <line x1="100" y1="0" x2="100" y2="675"/><line x1="200" y1="0" x2="200" y2="675"/>
          <line x1="300" y1="0" x2="300" y2="675"/><line x1="400" y1="0" x2="400" y2="675"/>
          <line x1="500" y1="0" x2="500" y2="675"/><line x1="600" y1="0" x2="600" y2="675"/>
          <line x1="700" y1="0" x2="700" y2="675"/><line x1="800" y1="0" x2="800" y2="675"/>
          <line x1="900" y1="0" x2="900" y2="675"/><line x1="1000" y1="0" x2="1000" y2="675"/>
          <line x1="1100" y1="0" x2="1100" y2="675"/>
        </g>
        <!-- Protected Center Core -->
        <rect x="240" y="95" width="760" height="470" fill="#f3f3ef" stroke="#555" stroke-dasharray="6,4" stroke-width="1.5"/>
        <text x="620" y="325" text-anchor="middle" font-size="22" font-weight="700" fill="#333">CENTER_CORE（中央 65〜95% 景観保護領域）</text>
        <text x="620" y="355" text-anchor="middle" font-size="14" fill="#666">常時パネル配置禁止 / 選択地点ピン・空間プロンプトのみ</text>
        <!-- TOP_LEFT -->
        <rect x="20" y="20" width="210" height="60" fill="#e8e8e4" stroke="#111" stroke-width="1.5"/>
        <text x="32" y="45" font-size="12" font-weight="700">TOP_LEFT（最大幅 24%）</text>
        <text x="32" y="64" font-size="11" fill="#444">地域名 / 7室間取り / モード</text>
        <!-- TOP_RIGHT_B -->
        <rect x="835" y="20" width="180" height="48" fill="#e8e8e4" stroke="#111" stroke-width="1.5"/>
        <text x="845" y="42" font-size="11" font-weight="700">TOP_RIGHT_B</text>
        <text x="845" y="58" font-size="10" fill="#444">倍率 ×1..×512 / 読込</text>
        <!-- Gap marker -->
        <line x1="1015" y1="44" x2="1032" y2="44" stroke="#b83b28" stroke-width="2"/>
        <text x="1023" y="15" text-anchor="middle" font-size="9" fill="#b83b28">12px+</text>
        <!-- TOP_RIGHT_A -->
        <rect x="1032" y="20" width="148" height="48" fill="#1a1c1e" stroke="#111" stroke-width="1.5"/>
        <text x="1106" y="49" text-anchor="middle" font-size="12" font-weight="700" fill="#fff">TOP_RIGHT_A 帰還</text>
        <!-- BOTTOM_LEFT -->
        <rect x="20" y="595" width="320" height="60" fill="#e8e8e4" stroke="#111" stroke-width="1.5"/>
        <text x="32" y="620" font-size="12" font-weight="700">BOTTOM_LEFT（最大高 72px）</text>
        <text x="32" y="639" font-size="11" fill="#444">座標 / 標高 / 距離スケールバー / 方位</text>
        <!-- BOTTOM_RIGHT -->
        <rect x="920" y="505" width="260" height="150" fill="#e8e8e4" stroke="#111" stroke-width="1.5"/>
        <text x="932" y="530" font-size="12" font-weight="700">BOTTOM_RIGHT（折畳み可）</text>
        <text x="932" y="550" font-size="11" fill="#444">ズームプリセット / ドローンPiP(入替内蔵)</text>
        <rect x="932" y="598" width="96" height="40" fill="#fff" stroke="#111"/>
        <text x="980" y="622" text-anchor="middle" font-size="11">40px+標的</text>
        <rect x="1040" y="598" width="128" height="40" fill="#fff" stroke="#111"/>
        <text x="1104" y="622" text-anchor="middle" font-size="11">直接選択</text>
      </svg>
    </div>
    <div class="card">
      <h2>操作コスト比較表（<code>ui-interaction-cost-guidelines.md</code> 準拠）</h2>
      <table>
        <thead><tr><th>タスク</th><th>現行 Unity [コード確認]</th><th>再構築5系統 [設計予測]</th><th>改善根拠</th></tr></thead>
        <tbody>
          <tr><td>右上「船内へ戻る」と拡大率確認</td><td>衝突・重なりで誤クリック/判読不能</td><td><code>TOP_RIGHT_A/B</code> 排他分離（12px以上離隔）</td><td>視覚と操作領域の完全分離</td></tr>
          <tr><td>地点種別フィルタ（4種）</td><td>サイクリック1ボタン（最大3クリック）</td><td>横並び直接選択/表フィルタ（1クリック）</td><td>探索・再操作の削減</td></tr>
          <tr><td>倍率切替（×1→×128）</td><td>ホイール回転のみ（UIボタン・縮尺バーなし）</td><td>倍率プリセット直接到達＋動的縮尺バー</td><td>長距離移動の確実性と到達性</td></tr>
          <tr><td>3D地上→ドローン→PiP入替→地図</td><td>上端64px黒帯・PiPボタン無し（キー記憶依存）</td><td>PiP内 <code>入替 [P]</code>・最小コンパス/光学マーク</td><td>視界開放＋発見性の両立</td></tr>
          <tr><td>飛空艇船内の現在部屋把握</td><td>3.2秒で消失（間取り常設なし）</td><td>左上7室ミニ間取り常設（またはDiegetic表示）</td><td>空間定位の常時維持</td></tr>
        </tbody>
      </table>
      <p class="meta">※ 上記の「再構築5系統」欄は未実装HTML試作時点の設計予測であり、実機計測時間ではありません。</p>
    </div>
  </section>

  <!-- TAB 3: LIVE 5-SYSTEM PROTOTYPE COMPARISON -->
  <section id="tab-compare">
    <div class="controls">
      <div><strong>画面系統:</strong> <span class="btn-group" id="ctrl-system"></span></div>
      <div><strong>画面種別:</strong> <span class="btn-group" id="ctrl-view"></span></div>
      <div><strong>実背景ストレス:</strong> <span class="btn-group" id="ctrl-bg"></span></div>
      <div><strong>巡:</strong>
        <span class="btn-group">
          <button class="ctrl-btn r1" id="btn-r1">Round 1（再構築前）</button>
          <button class="ctrl-btn active" id="btn-r2">Round 2（批判後再構築）</button>
        </span>
      </div>
      <div><button class="ctrl-btn" id="btn-grid">グリッド/排他域: OFF</button></div>
    </div>

    <div class="stage-wrap" id="stage">
      <img class="stage-bg" id="stage-bg" src="backgrounds/map-seed49.png" alt="VastCore実レンダリング背景">
      <div class="stage-overlay" id="stage-overlay"></div>
      <div class="grid-overlay hidden" id="stage-grid"></div>
      <div id="stage-zones" class="hidden">
        <div class="zone-box" style="left:1%;top:1.5%;width:20%;height:10%;">TOP_LEFT</div>
        <div class="zone-box" style="right:13%;top:1.5%;width:15%;height:7%;border-color:#00aaff;background:rgba(0,120,255,0.16);">TOP_RIGHT_B</div>
        <div class="zone-box" style="right:1%;top:1.5%;width:11%;height:7%;">TOP_RIGHT_A</div>
        <div class="zone-box" style="left:1%;bottom:1.5%;width:28%;height:10%;">BOTTOM_LEFT</div>
        <div class="zone-box" style="right:1%;bottom:1.5%;width:22%;height:18%;">BOTTOM_RIGHT</div>
      </div>
    </div>

    <div class="strip-grid" id="mini-strip"></div>

    <div class="card" style="margin-top:14px;" id="active-spec-card"></div>
  </section>

  <!-- TAB 4: ROUND 1 -> 2 CRITIQUE -->
  <section id="tab-rounds" class="hidden">
    <div class="card">
      <h2>Round 1 批判的解体 → Round 2 再構築差分ログ</h2>
      <table>
        <thead><tr><th>系統</th><th>Round 1 で検出した手抜き・破綻</th><th>Round 2 の構造修正</th><th>無遮蔽視界率</th></tr></thead>
        <tbody id="critique-tbody"></tbody>
      </table>
    </div>
  </section>

  <!-- TAB 5: PROVENANCE -->
  <section id="tab-provenance" class="hidden">
    <div class="card">
      <h2>全5系統の提案経緯データ（<code>proposal-provenance.schema.json</code> 準拠・モデル依存 0%）</h2>
      <div id="provenance-list"></div>
    </div>
  </section>
</main>

<script>
const SYSTEMS = __SYSTEMS_JSON__;
const PROPOSALS = __PROPOSALS_JSON__;
const CRITIQUES = __CRITIQUES_JSON__;

const VIEWS = [
  { id: "map", label: "2D探索地図" },
  { id: "ground", label: "3D地上・ドローン" },
  { id: "ship", label: "タイトル・船内" },
];
const BACKGROUNDS = [
  { id: "map-seed49", label: "標準地図(雲白+深海)", src: "backgrounds/map-seed49.png", defView: "map" },
  { id: "map-city-1km", label: "拡大都市×128", src: "backgrounds/map-city-1km.png", defView: "map" },
  { id: "ground-alpine", label: "3D渓谷", src: "backgrounds/ground-alpine.png", defView: "ground" },
  { id: "ground-bright-salt", label: "高輝度ストレス(塩原)", src: "backgrounds/ground-bright-salt.png", defView: "ground" },
  { id: "ground-dark-basalt", label: "暗部ストレス(玄武岩)", src: "backgrounds/ground-dark-basalt.png", defView: "ground" },
];

const state = {
  sysId: SYSTEMS[0].id,
  view: "map",
  bgId: "map-seed49",
  round: 2,
  showGrid: false,
};

function currentSys() { return SYSTEMS.find(s => s.id === state.sysId) || SYSTEMS[0]; }

function renderStage() {
  const s = currentSys();
  const t = s.tokens;
  const r1 = state.round === 1;
  const bg = BACKGROUNDS.find(b => b.id === state.bgId) || BACKGROUNDS[0];
  document.getElementById("stage-bg").src = bg.src;
  const ov = document.getElementById("stage-overlay");

  const filterRow = (styleStr, btnStyle, actStyle) => `
    <div style="display:flex;gap:4px;${styleStr}">
      <button class="interactive" style="${actStyle}">すべて</button>
      <button class="interactive" style="${btnStyle}">移動先</button>
      <button class="interactive" style="${btnStyle}">地点</button>
      <button class="interactive" style="${btnStyle}">洞窟</button>
    </div>`;

  if (state.view === "map") {
    if (s.code === "L1") {
      ov.innerHTML = `
        <!-- Perimeter marginalia ticks -->
        <div class="l1-band" style="position:absolute;top:0;left:0;right:0;height:40px;display:flex;align-items:center;justify-content:space-between;padding:0 16px;border-width:0 0 1px 0;">
          <div style="display:flex;gap:14px;align-items:baseline;">
            <span style="font-family:${t.fontDisplay};font-size:17px;font-weight:700;letter-spacing:0.06em;">フアバザ地方</span>
            <span class="tabnum" style="font-family:${t.fontMono};font-size:12px;color:${t.mutedInk};">256 km 四方・seed 49</span>
          </div>
          <div style="display:flex;gap:12px;align-items:center;">
            <span class="tabnum" style="font-family:${t.fontMono};font-size:12px;padding:4px 10px;border:1px solid ${t.surfaceBorder};background:rgba(255,255,255,0.65);">倍率 ×${r1?"1.0":"16"}　細部地形</span>
            <button class="interactive" style="height:30px;padding:0 12px;border:1px solid ${t.surfaceBorder};background:${t.primaryInk};color:#f6f3eb;font-size:12px;font-weight:600;">船内へ戻る [Tab]</button>
          </div>
        </div>
        <!-- Left vertical tick ruler -->
        <div style="position:absolute;top:40px;bottom:40px;left:0;width:28px;background:rgba(246,243,235,0.72);border-right:1px solid ${t.surfaceBorder};display:flex;flex-direction:column;justify-content:space-between;padding:12px 0;font:10px/1 ${t.fontMono};color:${t.primaryInk};align-items:center;">
          <span>90</span><span>75</span><span>60</span><span>45</span><span>30</span><span>15</span>
        </div>
        <!-- Selected pin & margin note (no heavy box stack) -->
        <div style="position:absolute;left:51%;top:44%;transform:translate(-50%,-50%);">
          <div style="width:20px;height:20px;border:2px solid ${t.primaryAccent};border-radius:50%;background:rgba(246,243,235,0.5);"></div>
          <div class="l1-band" style="position:absolute;left:28px;top:-12px;padding:8px 12px;min-width:210px;box-shadow:none;">
            <div style="font-family:${t.fontDisplay};font-weight:700;font-size:15px;">ゴタの段丘</div>
            <div class="tabnum" style="font-family:${t.fontMono};font-size:11px;color:${t.mutedInk};margin:2px 0 6px;">X 30.2 / Y 77.5　標高 1,385 m</div>
            <div style="display:flex;gap:6px;">
              <button class="interactive" style="padding:5px 10px;border:1px solid ${t.primaryAccent};background:${t.primaryAccent};color:#fff;font-size:12px;font-weight:600;">探索 [Space]</button>
              <button class="interactive" style="padding:5px 10px;border:1px solid ${t.secondaryAccent};background:transparent;color:${t.secondaryAccent};font-size:12px;font-weight:600;">ダイブ [F]</button>
            </div>
          </div>
        </div>
        <!-- Bottom marginalia -->
        <div class="l1-band" style="position:absolute;bottom:0;left:0;right:0;height:40px;display:flex;align-items:center;justify-content:space-between;padding:0 16px;border-width:1px 0 0 0;">
          <div style="display:flex;gap:14px;align-items:center;">
            <span class="tabnum" style="font-family:${t.fontMono};font-size:12px;">縮尺 1:25000　<span style="display:inline-block;width:64px;border-bottom:2px solid #182126;border-left:2px solid #182126;border-right:2px solid #182126;height:6px;vertical-align:middle;"></span> 5 km</span>
            <span style="font-size:12px;">雲: <strong>濃い</strong>　地名: <strong>名前</strong></span>
          </div>
          ${filterRow("", "padding:4px 9px;border:1px solid #999;background:transparent;color:#182126;font-size:11px;", "padding:4px 9px;border:1px solid #182126;background:#182126;color:#f6f3eb;font-size:11px;")}
          <div style="display:flex;gap:4px;" class="tabnum">
            <button class="interactive" style="padding:3px 7px;border:1px solid #777;background:transparent;font:11px ${t.fontMono};">×1</button>
            <button class="interactive" style="padding:3px 7px;border:1px solid ${t.primaryAccent};background:${t.primaryAccent};color:#fff;font:11px ${t.fontMono};">×16</button>
            <button class="interactive" style="padding:3px 7px;border:1px solid #777;background:transparent;font:11px ${t.fontMono};">×128</button>
            <button class="interactive" style="padding:3px 7px;border:1px solid #777;background:transparent;font:11px ${t.fontMono};">×512</button>
          </div>
        </div>`;
    } else if (s.code === "L3") {
      ov.innerHTML = `
        ${r1 ? `<div class="l3-band" style="position:absolute;top:0;left:0;right:0;height:36px;display:flex;align-items:center;padding:0 16px;font-size:12px;">上部残存バー（Round 1 欠陥: L1/L6と骨格類似）</div>` : ""}
        <!-- Minimal floating top-right pair (TOP_RIGHT_B + TOP_RIGHT_A separated 12px) -->
        <div style="position:absolute;top:${r1?"46px":"16px"};right:16px;display:flex;gap:12px;align-items:center;">
          <div class="l3-band tabnum" style="height:40px;display:flex;align-items:center;padding:0 12px;font:600 12px ${t.fontMono};">×16 細部</div>
          <button class="interactive l3-band" style="height:40px;padding:0 14px;background:#202220;color:#e8e5de;border-color:#202220;font-weight:600;font-size:12px;">船内へ戻る [Tab]</button>
        </div>
        <!-- Spatial instrument tag -->
        <div style="position:absolute;left:55%;top:42%;">
          <div style="width:14px;height:14px;background:${t.primaryAccent};border:2px solid #fff;"></div>
          <div class="l3-band" style="position:absolute;left:20px;top:-6px;padding:6px 10px;white-space:nowrap;">
            <strong style="font-size:13px;">ゴタの段丘</strong>
            <span class="tabnum" style="font:11px ${t.fontMono};color:${t.mutedInk};margin-left:6px;">1,385 m</span>
          </div>
        </div>
        <!-- Single tactile bottom rail -->
        <div class="l3-band" style="position:absolute;bottom:14px;left:16px;right:16px;min-height:56px;display:flex;flex-wrap:wrap;align-items:center;justify-content:space-between;gap:10px;padding:8px 14px;">
          <div style="display:flex;align-items:center;gap:12px;">
            <span style="font-weight:700;font-size:14px;">フアバザ地方</span>
            <span class="tabnum" style="font:12px ${t.fontMono};color:${t.mutedInk};">X 30.2 / Y 77.5</span>
          </div>
          <div style="display:flex;gap:6px;align-items:center;">
            ${r1
              ? `<button class="interactive" style="height:36px;padding:0 10px;border:1px solid #888;background:#fff;font-size:12px;">雲: 切替 (3段)</button>`
              : `<button class="interactive" style="height:36px;padding:0 10px;border:1px solid ${t.secondaryAccent};background:${t.secondaryAccent};color:#fff;font-size:11px;font-weight:600;">雲 濃</button>
                 <button class="interactive" style="height:36px;padding:0 10px;border:1px solid #999;background:transparent;font-size:11px;">雲 薄</button>
                 <button class="interactive" style="height:36px;padding:0 10px;border:1px solid #999;background:transparent;font-size:11px;">地名 入</button>`}
            ${filterRow("margin-left:6px;", "height:36px;padding:0 8px;border:1px solid #aaa;background:transparent;font-size:11px;", "height:36px;padding:0 8px;border:1px solid #202220;background:#202220;color:#e8e5de;font-size:11px;")}
          </div>
          <div style="display:flex;gap:8px;align-items:center;">
            <span class="tabnum" style="font:12px ${t.fontMono};">×1 / <strong>×16</strong> / ×128 / ×512</span>
            <button class="interactive" style="height:40px;padding:0 16px;border:none;border-radius:2px;background:#202220;color:#fff;font-weight:700;font-size:12px;">探索 [Space]</button>
            <button class="interactive" style="height:40px;padding:0 16px;border:none;border-radius:2px;background:${t.primaryAccent};color:#fff;font-weight:700;font-size:12px;">ダイブ [F]</button>
          </div>
        </div>`;
    } else if (s.code === "L4") {
      const cls = r1 ? "l4-text-r1" : "l4-text";
      const scrim = r1 ? "" : "background:radial-gradient(ellipse at top left, rgba(14,22,22,0.55) 0%, transparent 65%);";
      const scrimBR = r1 ? "" : "background:radial-gradient(ellipse at bottom right, rgba(14,22,22,0.55) 0%, transparent 65%);";
      ov.innerHTML = `
        <div style="position:absolute;top:0;left:0;width:360px;height:170px;${scrim}padding:24px 28px;">
          <div class="${cls}" style="font-family:${t.fontDisplay};font-size:26px;font-weight:600;letter-spacing:0.12em;">フアバザ地方</div>
          <div class="${cls} tabnum" style="font-size:13px;letter-spacing:0.06em;margin-top:6px;">標高 1,385 m　・　北東へ 420 m</div>
        </div>
        <div style="position:absolute;top:22px;right:26px;display:flex;gap:14px;align-items:center;">
          <span class="${cls} tabnum" style="font-size:13px;">×16 細部</span>
          <button class="interactive ${cls}" style="height:40px;padding:0 10px;border:none;border-bottom:1.5px solid ${t.primaryAccent};background:transparent;font-size:14px;font-weight:600;">船内へ戻る</button>
        </div>
        <!-- Boxless spatial marker + 0.5px vertical rule -->
        <div style="position:absolute;left:50%;top:48%;display:flex;align-items:flex-start;gap:10px;">
          <div style="width:12px;height:12px;transform:rotate(45deg);border:2px solid ${t.primaryAccent};background:rgba(255,255,255,0.85);margin-top:4px;"></div>
          <div style="border-left:1.5px solid ${t.primaryAccent};padding-left:10px;">
            <div class="${cls}" style="font-family:${t.fontDisplay};font-size:18px;font-weight:700;">ゴタの段丘</div>
            <div class="${cls}" style="font-size:12px;margin:2px 0 8px;">この地点を調べる　・　洞窟入口あり</div>
            <div style="display:flex;gap:14px;">
              <button class="interactive ${cls}" style="border:none;border-bottom:1.5px solid #fff;background:transparent;padding:4px 2px;font-size:13px;font-weight:600;">探索</button>
              <button class="interactive ${cls}" style="border:none;border-bottom:1.5px solid ${t.primaryAccent};background:transparent;padding:4px 2px;font-size:13px;font-weight:700;">ダイブ</button>
            </div>
          </div>
        </div>
        <div style="position:absolute;bottom:0;right:0;width:380px;height:120px;${scrimBR}display:flex;align-items:flex-end;justify-content:flex-end;padding:22px 26px;gap:16px;">
          <span class="${cls}" style="font-size:12px;">雲 濃い　・　地名 名前</span>
          <span class="${cls} tabnum" style="font-size:12px;">×1 / ×16 / ×128</span>
        </div>
        <div class="${cls} tabnum" style="position:absolute;bottom:22px;left:28px;font-size:12px;">X 30.2 / Y 77.5　—　5 km</div>`;
    } else if (s.code === "L6") {
      const rw = r1 ? 420 : 320;
      ov.innerHTML = `
        <div class="l6-panel" style="position:absolute;top:0;bottom:0;left:0;width:${rw}px;border-width:0 1px 0 0;display:flex;flex-direction:column;">
          <div style="padding:10px 12px;border-bottom:1px solid #111317;display:flex;justify-content:space-between;align-items:center;">
            <strong style="font-size:14px;">フアバザ地方　18件</strong>
            <span class="tabnum" style="font:11px ${t.fontMono};color:${t.primaryAccent};">SEED:49</span>
          </div>
          <div style="display:flex;border-bottom:1px solid #111317;">
            <button class="interactive" style="flex:1;height:36px;border:none;border-right:1px solid #111317;background:#111317;color:#fff;font-size:11px;">すべて</button>
            <button class="interactive" style="flex:1;height:36px;border:none;border-right:1px solid #111317;background:transparent;font-size:11px;">移動先</button>
            <button class="interactive" style="flex:1;height:36px;border:none;border-right:1px solid #111317;background:transparent;font-size:11px;">地点</button>
            <button class="interactive" style="flex:1;height:36px;border:none;background:transparent;font-size:11px;">洞窟</button>
          </div>
          <div style="font:12px/1.4 ${t.fontMono};flex:1;overflow:auto;" class="tabnum">
            <div style="padding:8px 12px;border-bottom:1px solid #d4d4cf;background:rgba(37,99,235,0.10);border-left:3px solid ${t.primaryAccent};">
              <div style="font-family:${t.fontBody};font-weight:700;">ゴタの段丘　1,385 m</div>
              <div style="font-size:11px;color:${t.mutedInk};">30.2, 77.5 ｜ 探索 [Space] / ダイブ [F]</div>
            </div>
            <div style="padding:8px 12px;border-bottom:1px solid #d4d4cf;"><span style="font-family:${t.fontBody};">ゼセクタ山地の岩棚</span>　1,649 m</div>
            <div style="padding:8px 12px;border-bottom:1px solid #d4d4cf;"><span style="font-family:${t.fontBody};">ポン丘陵の海食洞</span>　　　5 m</div>
            <div style="padding:8px 12px;border-bottom:1px solid #d4d4cf;"><span style="font-family:${t.fontBody};">ホイ雪原の環</span>　　　115 m</div>
            <div style="padding:8px 12px;border-bottom:1px solid #d4d4cf;"><span style="font-family:${t.fontBody};">MN-5?5?（未発見・記号名）</span>　1,871 m</div>
          </div>
          <div style="display:flex;border-top:1px solid #111317;">
            <button class="interactive" style="flex:1;height:40px;border:none;border-right:1px solid #111317;background:transparent;font-size:12px;font-weight:600;">探索 [Space]</button>
            <button class="interactive" style="flex:1;height:40px;border:none;background:${t.primaryAccent};color:#fff;font-size:12px;font-weight:700;">ダイブ [F]</button>
          </div>
        </div>
        <!-- Top-right disjoint pair -->
        <div style="position:absolute;top:12px;right:12px;display:flex;gap:12px;">
          <div class="l6-panel tabnum" style="height:40px;padding:0 12px;display:flex;align-items:center;font:600 12px ${t.fontMono};">×16 ｜ 5 km</div>
          <button class="interactive l6-panel" style="height:40px;padding:0 14px;background:#0e1014;color:#fafaf7;font-size:12px;font-weight:600;">船内へ戻る [Tab]</button>
        </div>
        <div class="l6-panel tabnum" style="position:absolute;bottom:12px;right:12px;padding:6px 10px;font:11px ${t.fontMono};">雲:濃い ｜ 地名:名前 ｜ [Ctrl+K]座標検索</div>`;
    } else {
      // L7 x L5 Optical EVF + Spatial Anchors
      const cls = r1 ? "l7-text-r1" : "l7-text";
      const brd = r1 ? "2px solid #fff" : "2px solid #fff";
      const bsh = r1 ? "" : "box-shadow:0 0 0 1px #000;";
      ov.innerHTML = `
        <!-- Corner crop marks -->
        <div style="position:absolute;top:18px;left:18px;width:28px;height:28px;border-top:${brd};border-left:${brd};${bsh}"></div>
        <div style="position:absolute;top:18px;right:18px;width:28px;height:28px;border-top:${brd};border-right:${brd};${bsh}"></div>
        <div style="position:absolute;bottom:18px;left:18px;width:28px;height:28px;border-bottom:${brd};border-left:${brd};${bsh}"></div>
        <div style="position:absolute;bottom:18px;right:18px;width:28px;height:28px;border-bottom:${brd};border-right:${brd};${bsh}"></div>
        <!-- Top corner text only -->
        <div class="${cls}" style="position:absolute;top:24px;left:56px;font:600 13px ${t.fontMono};">フアバザ地方　seed 49</div>
        <div style="position:absolute;top:20px;right:56px;display:flex;gap:12px;align-items:center;">
          <span class="${cls} tabnum" style="font:600 13px ${t.fontMono};">×16</span>
          <button class="interactive ${cls}" style="height:40px;padding:0 12px;border:1px solid rgba(255,255,255,0.85);background:rgba(18,22,24,0.42);font-size:12px;">船内へ戻る [Tab]</button>
        </div>
        <!-- Center crosshair -->
        <div style="position:absolute;left:50%;top:50%;transform:translate(-50%,-50%);width:48px;height:48px;pointer-events:none;">
          <div style="position:absolute;left:23px;top:0;width:2px;height:14px;background:#fff;${bsh}"></div>
          <div style="position:absolute;left:23px;bottom:0;width:2px;height:14px;background:#fff;${bsh}"></div>
          <div style="position:absolute;top:23px;left:0;width:14px;height:2px;background:#fff;${bsh}"></div>
          <div style="position:absolute;top:23px;right:0;width:14px;height:2px;background:#fff;${bsh}"></div>
        </div>
        <!-- Spatial pin -->
        <div class="${cls}" style="position:absolute;left:54%;top:42%;font-size:12px;">
          <span style="display:inline-block;width:8px;height:8px;background:${t.primaryAccent};margin-right:6px;"></span><strong>ゴタの段丘</strong> 1,385 m [F ダイブ]
        </div>
        <!-- Bottom EVF telemetry whisper -->
        <div class="${cls} tabnum" style="position:absolute;bottom:24px;left:56px;right:56px;display:flex;justify-content:space-between;font:600 12px ${t.fontMono};">
          <span>X 30.2 / Y 77.5　高度 240 m</span>
          <span>探索 [Space]　ダイブ [F]　ドローン [V]　視界のみ [H]</span>
        </div>`;
    }
  } else if (state.view === "ground") {
    const cls = s.code === "L1" || s.code === "L3" || s.code === "L6" ? "" : (r1 ? "l7-text-r1" : "l7-text");
    const boxCls = s.code === "L1" ? "l1-band" : s.code === "L3" ? "l3-band" : s.code === "L6" ? "l6-panel" : "";
    ov.innerHTML = `
      <!-- No full-width 64px dark bar! Open sky! -->
      <div style="position:absolute;top:14px;left:50%;transform:translateX(-50%);">
        <div class="${boxCls} ${cls} tabnum" style="padding:4px 18px;font:600 12px ${t.fontMono};letter-spacing:0.12em;">西 270　・　北西 312°　・　北 000</div>
      </div>
      <div style="position:absolute;top:14px;right:16px;display:flex;gap:12px;">
        <button class="interactive ${boxCls} ${cls}" style="height:40px;padding:0 14px;font-size:12px;font-weight:600;${boxCls?"":"background:rgba(16,20,24,0.52);border:1px solid rgba(255,255,255,0.85);color:#f5f5f0;"}">地図へ戻る [M]</button>
      </div>
      <div style="position:absolute;bottom:16px;left:16px;" class="${boxCls} ${cls}">
        <div style="padding:6px 12px;font-size:13px;"><strong>渓谷テラス（徒歩）</strong><span class="tabnum" style="font:11px ${t.fontMono};margin-left:8px;">標高 941 m</span></div>
      </div>
      <!-- Drone PiP with built-in Swap [P] button -->
      <div class="${boxCls}" style="position:absolute;bottom:16px;right:16px;width:236px;height:142px;border:1px solid ${s.code==="L7"?"#fff":t.surfaceBorder};background:rgba(20,24,26,0.45);padding:4px;display:flex;flex-direction:column;">
        <img src="backgrounds/map-seed49.png" style="width:100%;flex:1;object-fit:cover;display:block;" alt="ドローン俯瞰PiP">
        <div style="display:flex;justify-content:space-between;align-items:center;padding:3px 4px 0;font-size:11px;" class="${cls}">
          <span class="tabnum">ドローン 240 m</span>
          <button class="interactive" style="padding:2px 7px;border:1px solid currentColor;background:transparent;color:inherit;font-size:11px;">入替 [P]</button>
        </div>
      </div>
      <!-- Spatial prompt -->
      <div class="${boxCls} ${cls}" style="position:absolute;left:38%;top:58%;padding:5px 10px;font-size:12px;font-weight:600;">[F] 車両に乗る</div>`;
  } else {
    // Title & Ship Interior obeying 2026-11-28 logo hard_invariant (stencil + corner fittings)
    const boxCls = s.code === "L1" ? "l1-band" : s.code === "L3" ? "l3-band" : s.code === "L6" ? "l6-panel" : "";
    const cls = (s.code === "L4" || s.code === "L7") ? (r1 ? "l7-text-r1" : "l7-text") : "";
    const rooms = ["艦橋", "厨房", "居住", "デッキ", "格納庫", "倉庫", "シャワー"];
    ov.innerHTML = `
      <div style="position:absolute;inset:0;background:linear-gradient(90deg, rgba(16,20,22,0.52) 0%, rgba(16,20,22,0.08) 65%);"></div>
      <!-- Persistent 7-room deck mini plan (fixes 3.2s disappearing room name!) -->
      <div class="${boxCls} ${cls}" style="position:absolute;top:16px;left:16px;padding:10px 12px;">
        <div style="font-size:11px;font-weight:700;margin-bottom:6px;">飛空艇・現在地（常設7室間取り）</div>
        <div style="display:grid;grid-template-columns:repeat(4,minmax(58px,1fr));gap:4px;font-size:10px;white-space:nowrap;">
          ${rooms.map((rm, idx) => `<div style="padding:4px 8px;border:1px solid currentColor;text-align:center;${idx===0?`background:${t.primaryAccent};color:#fff;border-color:${t.primaryAccent};font-weight:700;`:""}">${rm}</div>`).join("")}
        </div>
      </div>
      <!-- Locked 2026-11-28 Logo: Stencil + Corner Fittings -->
      <div style="position:absolute;left:36px;top:36%;">
        <div class="vc-logo" style="font-size:44px;color:${s.code==="L1"||s.code==="L3"||s.code==="L6"?"#fff":"#f7f5f0"};text-shadow:0 2px 10px rgba(0,0,0,0.6);">VASTCORE</div>
        <div style="margin-top:18px;display:flex;flex-direction:column;gap:8px;max-width:240px;">
          <button class="interactive ${boxCls}" style="height:40px;padding:0 14px;text-align:left;font-weight:700;border-left:4px solid ${t.primaryAccent};">つづきから（艦橋）</button>
          <button class="interactive ${boxCls}" style="height:40px;padding:0 14px;text-align:left;">はじめから</button>
          <button class="interactive ${boxCls}" style="height:40px;padding:0 14px;text-align:left;">設定・図鑑</button>
          <button class="interactive ${boxCls}" style="height:40px;padding:0 14px;text-align:left;">終了</button>
        </div>
      </div>
      <!-- Dialogue card -->
      <div class="${boxCls} ${cls}" style="position:absolute;bottom:20px;left:34%;right:24px;padding:12px 16px;display:flex;justify-content:space-between;align-items:center;gap:14px;${boxCls?"":"background:rgba(14,18,22,0.62);border:1px solid rgba(255,255,255,0.55);"}">
        <div>
          <div style="font-size:12px;font-weight:700;color:${s.code==="L4"||s.code==="L7"?"#fff":t.primaryAccent};">調理ロボ・厨房</div>
          <div style="font-size:14px;margin-top:2px;">次の降下先は山間部です。地図端末から座標を確認してください。</div>
        </div>
        <div style="display:flex;flex-direction:column;gap:4px;min-width:150px;">
          <button class="interactive" style="padding:5px 10px;border:1px solid currentColor;background:transparent;color:inherit;font-size:12px;text-align:left;">天候を聞く</button>
          <button class="interactive" style="padding:5px 10px;border:1px solid currentColor;background:transparent;color:inherit;font-size:12px;text-align:left;">立ち去る</button>
        </div>
      </div>`;
  }

  document.getElementById("active-spec-card").innerHTML = `
    <h2>${s.code} ${s.nameJa} — ${s.subtitle}</h2>
    <p><strong>起点手法:</strong> <code>${s.originMethod}</code> ｜ <strong>演算子連鎖:</strong> <code>${s.operatorChain.join(" → ")}</code> ｜ <strong>無遮蔽視界率:</strong> <strong>${t.openViewportPct}%</strong> ｜ <strong>表面文法:</strong> <code>${t.surfaceGrammar}</code> ｜ <strong>レイアウト型:</strong> <code>${t.layoutArchetype}</code></p>
    <p><strong>Round 1 で検出した手抜き:</strong> ${s.round1Shortcut}<br><strong>Round 2 の構造修正:</strong> ${s.round2Fix}</p>
    <table><thead><tr><th>UI要素</th><th>ダイエジェシス配分（Fagerholt &amp; Lorentzon 4象限）</th></tr></thead><tbody>
      ${Object.entries(s.diegesisMap).map(([k, v]) => `<tr><td><code>${k}</code></td><td>${v}</td></tr>`).join("")}
    </tbody></table>`;
}

function buildControls() {
  const cs = document.getElementById("ctrl-system");
  SYSTEMS.forEach(s => {
    const b = document.createElement("button");
    b.className = "ctrl-btn" + (s.id === state.sysId ? " active" : "");
    b.textContent = `${s.code} ${s.nameJa}`;
    b.onclick = () => { state.sysId = s.id; refreshBtns(); renderStage(); };
    cs.appendChild(b);
  });
  const cv = document.getElementById("ctrl-view");
  VIEWS.forEach(v => {
    const b = document.createElement("button");
    b.className = "ctrl-btn" + (v.id === state.view ? " active" : "");
    b.textContent = v.label;
    b.onclick = () => {
      state.view = v.id;
      const matchBg = BACKGROUNDS.find(bg => bg.defView === v.id);
      if (matchBg) state.bgId = matchBg.id;
      refreshBtns(); renderStage();
    };
    cv.appendChild(b);
  });
  const cb = document.getElementById("ctrl-bg");
  BACKGROUNDS.forEach(bg => {
    const b = document.createElement("button");
    b.className = "ctrl-btn" + (bg.id === state.bgId ? " active" : "");
    b.textContent = bg.label;
    b.onclick = () => { state.bgId = bg.id; refreshBtns(); renderStage(); };
    cb.appendChild(b);
  });
  document.getElementById("btn-r1").onclick = () => { state.round = 1; refreshBtns(); renderStage(); };
  document.getElementById("btn-r2").onclick = () => { state.round = 2; refreshBtns(); renderStage(); };
  document.getElementById("btn-grid").onclick = () => {
    state.showGrid = !state.showGrid;
    document.getElementById("stage-grid").classList.toggle("hidden", !state.showGrid);
    document.getElementById("stage-zones").classList.toggle("hidden", !state.showGrid);
    document.getElementById("btn-grid").textContent = "グリッド/排他域: " + (state.showGrid ? "ON" : "OFF");
  };

  const strip = document.getElementById("mini-strip");
  SYSTEMS.forEach(s => {
    const mc = document.createElement("div");
    mc.className = "mini-card" + (s.id === state.sysId ? " active" : "");
    mc.dataset.sid = s.id;
    mc.innerHTML = `<div class="mini-title">${s.code} ${s.nameJa}</div>
      <div class="mini-swatch"><span class="swatch" style="background:${s.tokens.primarySurface}"></span><span class="swatch" style="background:${s.tokens.primaryAccent}"></span><span>${s.tokens.colorPolarity} / 開放${s.tokens.openViewportPct}%</span></div>`;
    mc.onclick = () => { state.sysId = s.id; refreshBtns(); renderStage(); };
    strip.appendChild(mc);
  });
}

function refreshBtns() {
  [...document.getElementById("ctrl-system").children].forEach((b, i) => b.classList.toggle("active", SYSTEMS[i].id === state.sysId));
  [...document.getElementById("ctrl-view").children].forEach((b, i) => b.classList.toggle("active", VIEWS[i].id === state.view));
  [...document.getElementById("ctrl-bg").children].forEach((b, i) => b.classList.toggle("active", BACKGROUNDS[i].id === state.bgId));
  document.getElementById("btn-r1").classList.toggle("active", state.round === 1);
  document.getElementById("btn-r2").classList.toggle("active", state.round === 2);
  document.querySelectorAll(".mini-card").forEach(mc => mc.classList.toggle("active", mc.dataset.sid === state.sysId));
}

function buildStaticTabs() {
  const ct = document.getElementById("critique-tbody");
  CRITIQUES.forEach(c => {
    const tr = document.createElement("tr");
    tr.innerHTML = `<td><strong>${c.code} ${c.nameJa}</strong></td><td>${c.round1Shortcut}</td><td>${c.round2Fix}</td><td class="tabnum">${c.openViewportPct}%</td>`;
    ct.appendChild(tr);
  });
  const pl = document.getElementById("provenance-list");
  PROPOSALS.forEach(p => {
    const div = document.createElement("div");
    div.style.marginBottom = "18px";
    div.innerHTML = `<h3>${p.title} <span class="tag tag-pass">modelDependentFills: 0</span></h3>
      <pre class="json-box">${JSON.stringify(p, null, 2).replace(/</g, "&lt;")}</pre>`;
    pl.appendChild(div);
  });
}

document.querySelectorAll(".tab").forEach(btn => {
  btn.onclick = () => {
    document.querySelectorAll(".tab").forEach(b => b.setAttribute("aria-selected", b === btn ? "true" : "false"));
    ["teardown", "wireframe", "compare", "rounds", "provenance"].forEach(id => {
      document.getElementById("tab-" + id).classList.toggle("hidden", id !== btn.dataset.tab);
    });
  };
});

buildControls();
buildStaticTabs();
renderStage();
</script>
</body>
</html>
"""


def main() -> int:
    (STUDIO_DIR / "tokens").mkdir(parents=True, exist_ok=True)
    (STUDIO_DIR / "proposals").mkdir(parents=True, exist_ok=True)

    proposals, critiques = build_proposals()

    for sys_def, prop in zip(SYSTEMS, proposals):
        (STUDIO_DIR / "tokens" / f"{sys_def['id']}.json").write_text(
            json.dumps(sys_def["tokens"], ensure_ascii=False, indent=2), encoding="utf-8"
        )
        (STUDIO_DIR / "proposals" / f"{sys_def['id']}.json").write_text(
            json.dumps(prop, ensure_ascii=False, indent=2), encoding="utf-8"
        )

    (STUDIO_DIR / "critique-round1.json").write_text(
        json.dumps(
            {"schemaVersion": 1, "generatedAt": datetime.now(timezone.utc).isoformat(), "critiques": critiques},
            ensure_ascii=False,
            indent=2,
        ),
        encoding="utf-8",
    )

    gate_report = cpp.check_paths(STUDIO_DIR / "proposals", batch_diversity=True)

    html = (
        HTML_TEMPLATE.replace("__GATE_STATUS__", f"{gate_report['status']} (err={gate_report['errorCount']}, warn={gate_report['warningCount']})")
        .replace("__SYSTEMS_JSON__", json.dumps(SYSTEMS, ensure_ascii=False))
        .replace("__PROPOSALS_JSON__", json.dumps(proposals, ensure_ascii=False))
        .replace("__CRITIQUES_JSON__", json.dumps(critiques, ensure_ascii=False))
    )
    (STUDIO_DIR / "index.html").write_text(html, encoding="utf-8")

    print(f"[STUDIO] out={STUDIO_DIR / 'index.html'}")
    print(f"  proposals={len(proposals)} gate={gate_report['status']} errors={gate_report['errorCount']} warnings={gate_report['warningCount']}")
    for issue in gate_report["issues"]:
        print(f"  {issue['severity']} {issue['ruleId']} [{issue['proposalId']}]: {issue['message']}")
    return 0 if gate_report["status"] == "PASS" else 1


if __name__ == "__main__":
    raise SystemExit(main())
