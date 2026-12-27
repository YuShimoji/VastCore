#!/usr/bin/env python3
"""Unit and regression tests for DS-019 provenance, expansion, and meta-review."""
from __future__ import annotations

import json
import sys
import tempfile
import unittest
from pathlib import Path

SCRIPT_DIR = Path(__file__).resolve().parent
if str(SCRIPT_DIR) not in sys.path:
    sys.path.insert(0, str(SCRIPT_DIR))

import catalog_expand as ce  # noqa: E402
import catalog_metareview as cm  # noqa: E402
import check_proposal_provenance as cpp  # noqa: E402


def _make_legacy_ui_proposal(idx: int, title: str, copy_line: str) -> dict:
    """Mimic D:/AI-Runs/VastCore/ui-proposals/ silent dark-amber + AI cliché batch."""
    return {
        "schemaVersion": 1,
        "proposalId": f"legacy-ui-prop-{idx:02d}",
        "createdAt": "2026-12-27T00:00:00+09:00",
        "targetLineage": "SCR",
        "scope": "prototype",
        "title": title,
        "origin": {
            "method": "BRANCH",
            "trigger": "prompt-to-image",
            "operatorChain": ["TEXT_TO_IMAGE"],
            "seed": idx,
            "searchQueries": [],
        },
        "evidenceTrace": [
            {
                "url": "https://en.wikipedia.org/wiki/Heads-up_display",
                "title": "HUD",
                "domain": "en.wikipedia.org",
                "sourceKind": "primary_reference",
                "fetchedAt": "2026-12-27",
                "observedTraits": ["dark translucent corner boxes"],
                "appliedTraits": ["dark translucent corner boxes"],
                "excludedTraits": ["none"],
            }
        ],
        "decisionDecomposition": {
            "explicitInputs": [
                {"axis": "mood", "value": "sci-fi tactical", "decidedBy": "agent_hypothesis", "basis": "default"},
            ],
            "inheritedConstraints": [],
            "rejectedDefaults": [{"defaultPattern": "none", "reason": "kept existing"}],
            "modelDependentFills": [
                {
                    "axis": "layout",
                    "impact": "high",
                    "description": "Image model invented full layout, fonts, and satellite background",
                    "mitigation": "",
                }
            ],
        },
        "visualTokens": {
            "colorPolarity": "dark",
            "primarySurface": "#141920",
            "primaryAccent": "#e8aa46",
            "typographyScripts": ["Latin"],
            "surfaceGrammar": "rounded_frosted_glass_card",
            "layoutArchetype": "corner_floating_boxes",
            "diegesisMode": "non_diegetic",
            "copyLanguage": "ja",
            "sampleCopy": [copy_line, "Aethelgard Ridge", "TERM-04 // NAV"],
        },
        "critiqueHistory": [],
    }


def _make_valid_scr_proposal(
    pid: str,
    polarity: str,
    surface: str,
    accent: str,
    grammar: str,
    layout: str,
    domain: str,
    url: str,
) -> dict:
    return {
        "schemaVersion": 1,
        "proposalId": pid,
        "createdAt": "2026-12-27T14:00:00+09:00",
        "targetLineage": "SCR",
        "scope": "prototype",
        "title": f"Valid SCR {pid}",
        "origin": {
            "method": "DISCIPLINE-PORT",
            "trigger": "metareview:scr-convergence",
            "operatorChain": ["DISCIPLINE-PORT(cartography)"],
            "seed": 101,
            "searchQueries": ["Eduard Imhof marginalia"],
        },
        "evidenceTrace": [
            {
                "url": url,
                "title": "Primary Design Reference",
                "domain": domain,
                "sourceKind": "design_treatise",
                "fetchedAt": "2026-12-27",
                "observedTraits": ["外周整飾への情報退避"],
                "appliedTraits": ["中央無遮蔽と座標目盛分離"],
                "excludedTraits": ["機関ロゴと印刷固定余白"],
            }
        ],
        "decisionDecomposition": {
            "explicitInputs": [
                {"axis": "grid", "value": "12-col 8px base", "decidedBy": "theory_derived", "basis": "DS-020 §3.2"},
            ],
            "inheritedConstraints": [
                {
                    "constraint": "全面地図と透過UI",
                    "source": "USER_REQUEST_LEDGER.md",
                    "decisionDate": "2026-11-22",
                    "strength": "hard_invariant",
                }
            ],
            "rejectedDefaults": [
                {"defaultPattern": "暗色スレート＋琥珀色角丸カード", "reason": "暫定配色のサイレント継承排除"}
            ],
            "modelDependentFills": [],
        },
        "visualTokens": {
            "colorPolarity": polarity,
            "primarySurface": surface,
            "primaryAccent": accent,
            "typographyScripts": ["Japanese", "Latin Mono"],
            "surfaceGrammar": grammar,
            "layoutArchetype": layout,
            "diegesisMode": "non_diegetic",
            "copyLanguage": "ja",
            "sampleCopy": ["探索", "標高 412 m", "船内へ戻る"],
        },
        "critiqueHistory": [],
    }


class TestProposalProvenance(unittest.TestCase):
    def test_rejects_legacy_ui_proposals_homogeneity_and_cliches(self) -> None:
        with tempfile.TemporaryDirectory() as tmp:
            tdir = Path(tmp)
            for i in range(4):
                prop = _make_legacy_ui_proposal(i, f"案{i}", "VASTCORE // PROTOCOL")
                (tdir / f"legacy_{i}.json").write_text(json.dumps(prop, ensure_ascii=False), encoding="utf-8")

            report = cpp.check_paths(tdir, batch_diversity=True)
            self.assertEqual(report["status"], "FAIL")
            rule_ids = {issue["ruleId"] for issue in report["issues"]}
            self.assertIn("SILENT_DEFAULT_LEAK", rule_ids)
            self.assertIn("AI_CLICHE_COPY", rule_ids)
            self.assertIn("UNCONTROLLED_MODEL_FILL", rule_ids)
            self.assertIn("MISSING_JP_COPY", rule_ids)
            self.assertIn("BATCH_HOMOGENEITY", rule_ids)
            self.assertIn("SOURCE_MONOCULTURE", rule_ids)

    def test_passes_diverse_valid_scr_batch(self) -> None:
        with tempfile.TemporaryDirectory() as tmp:
            tdir = Path(tmp)
            samples = [
                _make_valid_scr_proposal("scr-l1-map", "mineral_neutral", "rgba(244,241,234,0.8)", "#c8432b", "edge_marginalia_hairline", "perimeter_marginalia", "gsi.go.jp", "https://www.gsi.go.jp/"),
                _make_valid_scr_proposal("scr-l3-inst", "light", "rgba(232,230,224,0.84)", "#2e8b57", "matte_tactile_rail", "bottom_instrument_bar", "vitsoe.com", "https://www.vitsoe.com/"),
                _make_valid_scr_proposal("scr-l4-ma", "dual_adaptive", "radial-scrim-no-box", "#4d8c7a", "boxless_ma_scrim", "asymmetric_corner_whisper", "w3.org", "https://www.w3.org/TR/jlreq/"),
                _make_valid_scr_proposal("scr-l6-data", "monochrome", "rgba(248,248,245,0.88)", "#2563eb", "zero_radius_rule_grid", "left_dense_table_rail", "edwardtufte.com", "https://www.edwardtufte.com/"),
            ]
            for p in samples:
                (tdir / f"{p['proposalId']}.json").write_text(json.dumps(p, ensure_ascii=False), encoding="utf-8")
            report = cpp.check_paths(tdir, batch_diversity=True)
            self.assertEqual(report["status"], "PASS", msg=str(report["issues"]))
            self.assertEqual(report["errorCount"], 0)


class TestCatalogExpandAndCCA(unittest.TestCase):
    def test_cca_excludes_invalid_pairs(self) -> None:
        enc = json.loads(ce.ENCYCLOPEDIA_PATH.read_text(encoding="utf-8-sig"))
        rules = enc["ccaRules"]
        self.assertEqual(
            ce.violates_cca({"climate": "polar", "entryId": "eco_tropical_mangrove_intertidal"}, rules),
            "cca_no_polar_mangrove",
        )
        self.assertEqual(
            ce.violates_cca({"diegesisMode": "diegetic", "surfaceGrammar": "floating_glass_card"}, rules),
            "cca_no_diegetic_floating_glass",
        )
        self.assertEqual(
            ce.violates_cca({"lineage": "SCR", "copyLanguage": "en_only"}, rules),
            "cca_no_en_only_screen",
        )
        self.assertIsNone(
            ce.violates_cca({"climate": "temperate", "entryId": "eco_temperate_meadow_strata"}, rules)
        )

    def test_expand_is_deterministic_and_passes_provenance_gate(self) -> None:
        enc = json.loads(ce.ENCYCLOPEDIA_PATH.read_text(encoding="utf-8-sig"))
        p1, _ = ce.generate_batch(enc, "ALL", ce.ALL_OPERATORS, seed=20261227, count=6)
        p2, _ = ce.generate_batch(enc, "ALL", ce.ALL_OPERATORS, seed=20261227, count=6)
        self.assertEqual([x["proposalId"] for x in p1], [x["proposalId"] for x in p2])
        self.assertEqual(len(p1), 6)

        with tempfile.TemporaryDirectory() as tmp:
            tdir = Path(tmp)
            for p in p1:
                (tdir / f"{p['proposalId']}.json").write_text(json.dumps(p, ensure_ascii=False), encoding="utf-8")
            report = cpp.check_paths(tdir, batch_diversity=True)
            self.assertEqual(report["status"], "PASS", msg=str(report["issues"]))

    def test_board_script_never_pins_model_or_kind(self) -> None:
        enc = json.loads(ce.ENCYCLOPEDIA_PATH.read_text(encoding="utf-8-sig"))
        props, _ = ce.generate_batch(enc, "ALL", ce.ALL_OPERATORS, seed=77, count=8)
        script, disp, pending = ce.build_board_command_script(props, max_cards=6)
        self.assertEqual(len(disp), 6)
        self.assertEqual(len(pending), 2)
        cmd_lines = [ln for ln in script.splitlines() if ln.strip() and not ln.strip().startswith("#")]
        cmd_blob = "\n".join(cmd_lines)
        self.assertIn("--for-agent claude,codex,antigravity,haiku", cmd_blob)
        self.assertIn("--review peer", cmd_blob)
        self.assertNotIn("--kind", cmd_blob)
        self.assertNotIn("--prefer", cmd_blob)


class TestCatalogMetaReview(unittest.TestCase):
    def test_detects_real_world_matrix_bias_and_emits_7_methods(self) -> None:
        with tempfile.TemporaryDirectory() as tmp:
            out_dir = Path(tmp)
            audit = cm.run_audit(out_dir, seed=20261227, live_random_web=False)
            wm = audit["worldMatrixAudit"]
            self.assertGreaterEqual(wm["topLandUseShare"], 0.85)
            self.assertEqual(wm["topLandUse"], "natural")
            self.assertGreaterEqual(wm["rowsContainingTopDomainShare"], 0.75)
            self.assertEqual(wm["topDomain"], "en.wikipedia.org")
            alert_ids = {a["id"] for a in wm["alerts"]}
            self.assertIn("WM_LANDUSE_CONCENTRATION", alert_ids)
            self.assertIn("WM_SOURCE_MONOCULTURE", alert_ids)

            methods = [s["method"] for s in audit["discoverySeeds"]["seeds"]]
            self.assertEqual(
                set(methods),
                {
                    "WEB-RAND-ARCHIVE",
                    "RAND-COORD-EO",
                    "DISCIPLINE-PORT",
                    "OBLIQUE-DISRUPT",
                    "COUNTER-EXAMPLE",
                    "CULTURAL-ERA-SWEEP",
                    "NEGATIVE-SPACE-SUBTRACT",
                },
            )
            self.assertTrue((out_dir / "audit.json").exists())
            self.assertTrue((out_dir / "report.md").exists())
            self.assertTrue((out_dir / "discovery-seeds.json").exists())


class TestScreenRedesignStudioR3(unittest.TestCase):
    def test_studio_round3_endpoints_and_html_contracts(self) -> None:
        import build_screen_redesign_studio as srs

        rc = srs.main()
        self.assertEqual(rc, 0)
        proposals_dir = srs.STUDIO_DIR / "proposals"
        report = cpp.check_paths(proposals_dir, batch_diversity=True)
        self.assertEqual(report["status"], "PASS", msg=str(report["issues"]))
        self.assertEqual(report["errorCount"], 0)
        self.assertEqual(report["warningCount"], 0)

        proposals = [json.loads(p.read_text(encoding="utf-8")) for p in sorted(proposals_dir.glob("*.json"))]
        self.assertEqual(len(proposals), 5)
        required_param_keys = {
            "layoutTopology",
            "figureGround",
            "surfaceOpacity",
            "backdropBlurPx",
            "colorPolarity",
            "primaryAccent",
            "secondaryAccent",
            "borderGrammar",
            "typeFamily",
            "jpOpticalScale",
            "letterSpacingEm",
            "lineHeight",
            "tabularNums",
            "densityAndInteraction",
            "diegesisAllocation",
        }
        for prop in proposals:
            self.assertEqual(prop["decisionDecomposition"]["modelDependentFills"], [])
            self.assertTrue(required_param_keys.issubset(set(prop["designParams"].keys())))
            self.assertTrue(any(c.get("round") == 2 for c in prop["critiqueHistory"]))

        html = (srs.STUDIO_DIR / "index.html").read_text(encoding="utf-8")
        for screen_id in ('"map2d"', '"ground3d"', '"drone3d"', '"title"', '"ship"'):
            self.assertIn(screen_id, html)
        for req_id in ("region", "coords", "scale", "zoom", "layers", "filter", "site", "actions", "return"):
            self.assertIn(f'"{req_id}"', html)
        # Ensure title & ship use calibration canvases, never map/salt backgrounds
        self.assertIn("専用Unity実背景未収録（他画面の流用禁止）", html)
        self.assertIn('id="diff-table"', html)
        self.assertIn('id="param-controls"', html)
        # Ensure banned legacy palette/copy tokens do not appear in active visualTokens or designParams
        for prop in proposals:
            blob = json.dumps({"visualTokens": prop["visualTokens"], "designParams": prop["designParams"]}, ensure_ascii=False).lower()
            for banned in ("#141920", "#0a0d12", "#e8aa46", "#4aded2", "aethelgard", "vespera"):
                self.assertNotIn(banned, blob)


if __name__ == "__main__":
    unittest.main()
