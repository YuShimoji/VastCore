#!/usr/bin/env python3
"""Validate VastCore proposal provenance JSON files (DS-019).

Enforces:
- Required provenance fields (origin, evidenceTrace, decisionDecomposition, critiqueHistory)
- Silent legacy programmer default leakage checks (colors, '//' headers, AI cliché names)
- Uncontrolled model-dependent fill gate (high impact / prototype core structural axes)
- Batch homogeneity & source-domain concentration gates (--batch-diversity)
- Japanese UI copy authenticity check for SCR proposals

Usage:
    python scripts/check_proposal_provenance.py <file_or_dir> [--batch-diversity] [--json-out <path>]

Exit codes:
    0 = PASS (warnings allowed)
    1 = FAIL
    2 = Invalid arguments / unreadable path
"""
from __future__ import annotations

import argparse
import collections
import json
import math
import re
import sys
from pathlib import Path
from typing import Any
from urllib.parse import urlparse

VALID_LINEAGES = {"TER", "ECO", "WAT", "ARC", "INF", "MEG", "PRP", "MOB", "MAT", "SCR"}
VALID_SCOPES = {"research", "concept", "prototype", "asset_card", "screen_system"}
VALID_METHODS = {
    "BRANCH",
    "MIX",
    "MUTATE",
    "VIEWPOINT",
    "INVERT",
    "SERENDIPITY",
    "WEB-RAND-ARCHIVE",
    "RAND-COORD-EO",
    "DISCIPLINE-PORT",
    "OBLIQUE-DISRUPT",
    "COUNTER-EXAMPLE",
    "CULTURAL-ERA-SWEEP",
    "NEGATIVE-SPACE-SUBTRACT",
    "USER-DIRECTIVE",
}
VALID_SOURCE_KINDS = {
    "primary_reference",
    "academic_paper",
    "official_standard",
    "open_archive",
    "field_observation",
    "design_treatise",
    "repo_code",
}
VALID_DECIDED_BY = {
    "user_decision",
    "theory_derived",
    "operator_generated",
    "repo_ground_truth",
    "agent_hypothesis",
}
VALID_CONSTRAINT_STRENGTH = {"hard_invariant", "revisable_precedent"}
VALID_IMPACT = {"none", "low", "medium", "high"}
VALID_COLOR_POLARITY = {"light", "dark", "dual_adaptive", "mineral_neutral", "monochrome"}
VALID_DIEGESIS = {"diegetic", "spatial", "meta", "non_diegetic", "hybrid_spatial_non_diegetic"}

PROPOSAL_ID_RE = re.compile(r"^[a-z0-9][a-z0-9._-]{2,80}$")
ISO_DATE_RE = re.compile(r"^\d{4}-\d{2}-\d{2}")
JP_CHAR_RE = re.compile(r"[\u3040-\u30ff\u3400-\u4dbf\u4e00-\u9fff]")

BANNED_LEGACY_HEX = {"#141920", "#0a0d12", "#e8aa46", "#4aded2"}
BANNED_AI_NAMES = (
    "aethelgard",
    "vespera",
    "kestrel",
    "aurelia",
    "port veyra",
    "veyra",
    "siren's reach",
)
CORE_STRUCTURAL_AXES = {"layout", "color", "typography", "widget_geometry", "grid", "structure"}


def _is_nonempty_str(val: Any, min_len: int = 1) -> bool:
    return isinstance(val, str) and len(val.strip()) >= min_len


def _is_str_list(val: Any, min_items: int = 0) -> bool:
    if not isinstance(val, list) or len(val) < min_items:
        return False
    return all(_is_nonempty_str(item) for item in val)


def _valid_http_url(url: Any) -> bool:
    if not isinstance(url, str):
        return False
    parsed = urlparse(url.strip())
    return parsed.scheme in ("http", "https") and bool(parsed.netloc)


def _shannon_entropy(counts: collections.Counter[str]) -> float:
    total = sum(counts.values())
    if total <= 0:
        return 0.0
    ent = 0.0
    for c in counts.values():
        p = c / total
        if p > 0:
            ent -= p * math.log2(p)
    return ent


def _add_issue(
    issues: list[dict[str, str]],
    severity: str,
    rule_id: str,
    proposal_id: str,
    message: str,
) -> None:
    issues.append(
        {
            "severity": severity,
            "ruleId": rule_id,
            "proposalId": proposal_id,
            "message": message,
        }
    )


def validate_proposal(data: Any, source_label: str) -> list[dict[str, str]]:
    issues: list[dict[str, str]] = []
    if not isinstance(data, dict):
        _add_issue(issues, "ERROR", "SCHEMA_TYPE", source_label, "Proposal JSON must be an object.")
        return issues

    pid = data.get("proposalId") if isinstance(data.get("proposalId"), str) else source_label

    required_top = [
        "schemaVersion",
        "proposalId",
        "createdAt",
        "targetLineage",
        "scope",
        "title",
        "origin",
        "evidenceTrace",
        "decisionDecomposition",
        "critiqueHistory",
    ]
    for key in required_top:
        if key not in data:
            _add_issue(issues, "ERROR", "MISSING_FIELD", pid, f"Missing required top-level field: {key}")

    if data.get("schemaVersion") != 1:
        _add_issue(issues, "ERROR", "SCHEMA_VERSION", pid, f"schemaVersion must be 1, got {data.get('schemaVersion')!r}")
    if not (isinstance(data.get("proposalId"), str) and PROPOSAL_ID_RE.match(data["proposalId"])):
        _add_issue(issues, "ERROR", "INVALID_PROPOSAL_ID", pid, "proposalId must match ^[a-z0-9][a-z0-9._-]{2,80}$")
    if not (isinstance(data.get("createdAt"), str) and ISO_DATE_RE.match(data["createdAt"].strip())):
        _add_issue(issues, "ERROR", "INVALID_CREATED_AT", pid, "createdAt must start with ISO-8601 date YYYY-MM-DD")
    if data.get("targetLineage") not in VALID_LINEAGES:
        _add_issue(issues, "ERROR", "INVALID_LINEAGE", pid, f"targetLineage must be one of {sorted(VALID_LINEAGES)}")
    if data.get("scope") not in VALID_SCOPES:
        _add_issue(issues, "ERROR", "INVALID_SCOPE", pid, f"scope must be one of {sorted(VALID_SCOPES)}")
    if not _is_nonempty_str(data.get("title"), 3):
        _add_issue(issues, "ERROR", "INVALID_TITLE", pid, "title must be a non-empty string (>=3 chars)")

    # origin
    origin = data.get("origin")
    if not isinstance(origin, dict):
        _add_issue(issues, "ERROR", "INVALID_ORIGIN", pid, "origin must be an object")
    else:
        if origin.get("method") not in VALID_METHODS:
            _add_issue(issues, "ERROR", "INVALID_ORIGIN_METHOD", pid, f"origin.method invalid: {origin.get('method')!r}")
        if not _is_nonempty_str(origin.get("trigger"), 3):
            _add_issue(issues, "ERROR", "INVALID_ORIGIN_TRIGGER", pid, "origin.trigger must be >=3 chars")
        if not _is_str_list(origin.get("operatorChain"), min_items=1):
            _add_issue(issues, "ERROR", "INVALID_OPERATOR_CHAIN", pid, "origin.operatorChain must be a non-empty list of strings")
        if not isinstance(origin.get("seed"), int) or isinstance(origin.get("seed"), bool):
            _add_issue(issues, "ERROR", "INVALID_SEED", pid, "origin.seed must be an integer")
        if not _is_str_list(origin.get("searchQueries"), min_items=0):
            _add_issue(issues, "ERROR", "INVALID_SEARCH_QUERIES", pid, "origin.searchQueries must be a list of strings")

    # evidenceTrace
    ev = data.get("evidenceTrace")
    if not isinstance(ev, list) or len(ev) < 1:
        _add_issue(issues, "ERROR", "MISSING_EVIDENCE", pid, "evidenceTrace must contain at least 1 reference")
    else:
        for i, item in enumerate(ev):
            if not isinstance(item, dict):
                _add_issue(issues, "ERROR", "INVALID_EVIDENCE_ITEM", pid, f"evidenceTrace[{i}] must be an object")
                continue
            if not _valid_http_url(item.get("url")):
                _add_issue(issues, "ERROR", "INVALID_EVIDENCE_URL", pid, f"evidenceTrace[{i}].url must be http(s) URL")
            if not _is_nonempty_str(item.get("title")):
                _add_issue(issues, "ERROR", "MISSING_EVIDENCE_FIELD", pid, f"evidenceTrace[{i}].title required")
            if not _is_nonempty_str(item.get("domain"), 3):
                _add_issue(issues, "ERROR", "MISSING_EVIDENCE_FIELD", pid, f"evidenceTrace[{i}].domain required")
            if item.get("sourceKind") not in VALID_SOURCE_KINDS:
                _add_issue(issues, "ERROR", "INVALID_SOURCE_KIND", pid, f"evidenceTrace[{i}].sourceKind invalid: {item.get('sourceKind')!r}")
            if not (isinstance(item.get("fetchedAt"), str) and ISO_DATE_RE.match(item["fetchedAt"].strip())):
                _add_issue(issues, "ERROR", "INVALID_FETCHED_AT", pid, f"evidenceTrace[{i}].fetchedAt must be ISO date")
            for arr_key in ("observedTraits", "appliedTraits", "excludedTraits"):
                if not _is_str_list(item.get(arr_key), min_items=1):
                    _add_issue(issues, "ERROR", "EMPTY_EVIDENCE_TRAITS", pid, f"evidenceTrace[{i}].{arr_key} must have >=1 non-empty item")

    # decisionDecomposition
    dec = data.get("decisionDecomposition")
    if not isinstance(dec, dict):
        _add_issue(issues, "ERROR", "INVALID_DECISION_DECOMP", pid, "decisionDecomposition must be an object")
    else:
        exp = dec.get("explicitInputs")
        if not isinstance(exp, list) or len(exp) < 1:
            _add_issue(issues, "ERROR", "MISSING_EXPLICIT_INPUTS", pid, "decisionDecomposition.explicitInputs must have >=1 item")
        else:
            for i, row in enumerate(exp):
                if not isinstance(row, dict):
                    _add_issue(issues, "ERROR", "INVALID_EXPLICIT_INPUT", pid, f"explicitInputs[{i}] must be an object")
                    continue
                for k in ("axis", "value", "basis"):
                    if not _is_nonempty_str(row.get(k)):
                        _add_issue(issues, "ERROR", "MISSING_EXPLICIT_FIELD", pid, f"explicitInputs[{i}].{k} required")
                if row.get("decidedBy") not in VALID_DECIDED_BY:
                    _add_issue(issues, "ERROR", "INVALID_DECIDED_BY", pid, f"explicitInputs[{i}].decidedBy invalid: {row.get('decidedBy')!r}")

        inh = dec.get("inheritedConstraints")
        if not isinstance(inh, list):
            _add_issue(issues, "ERROR", "INVALID_INHERITED", pid, "inheritedConstraints must be a list")
        else:
            for i, row in enumerate(inh):
                if not isinstance(row, dict):
                    _add_issue(issues, "ERROR", "INVALID_INHERITED", pid, f"inheritedConstraints[{i}] must be an object")
                    continue
                for k in ("constraint", "source"):
                    if not _is_nonempty_str(row.get(k)):
                        _add_issue(issues, "ERROR", "MISSING_INHERITED_FIELD", pid, f"inheritedConstraints[{i}].{k} required")
                if not (isinstance(row.get("decisionDate"), str) and ISO_DATE_RE.match(row["decisionDate"].strip())):
                    _add_issue(issues, "ERROR", "INVALID_INHERITED_DATE", pid, f"inheritedConstraints[{i}].decisionDate must be YYYY-MM-DD")
                if row.get("strength") not in VALID_CONSTRAINT_STRENGTH:
                    _add_issue(issues, "ERROR", "INVALID_CONSTRAINT_STRENGTH", pid, f"inheritedConstraints[{i}].strength invalid")

        rej = dec.get("rejectedDefaults")
        if not isinstance(rej, list) or len(rej) < 1:
            _add_issue(issues, "ERROR", "MISSING_REJECTED_DEFAULTS", pid, "rejectedDefaults must have >=1 item explaining discarded defaults")
        else:
            for i, row in enumerate(rej):
                if not isinstance(row, dict) or not _is_nonempty_str(row.get("defaultPattern")) or not _is_nonempty_str(row.get("reason")):
                    _add_issue(issues, "ERROR", "INVALID_REJECTED_DEFAULT", pid, f"rejectedDefaults[{i}] needs defaultPattern and reason")

        mdf = dec.get("modelDependentFills")
        if not isinstance(mdf, list):
            _add_issue(issues, "ERROR", "INVALID_MODEL_FILLS", pid, "modelDependentFills must be a list")
        else:
            scope = data.get("scope")
            for i, row in enumerate(mdf):
                if not isinstance(row, dict):
                    _add_issue(issues, "ERROR", "INVALID_MODEL_FILL", pid, f"modelDependentFills[{i}] must be an object")
                    continue
                axis = str(row.get("axis", "")).strip()
                impact = row.get("impact")
                desc = row.get("description")
                mitigation = str(row.get("mitigation", "")).strip()
                if not axis or impact not in VALID_IMPACT or not _is_nonempty_str(desc):
                    _add_issue(issues, "ERROR", "INVALID_MODEL_FILL", pid, f"modelDependentFills[{i}] requires axis, valid impact, description")
                    continue
                if impact == "high" and not mitigation:
                    _add_issue(
                        issues,
                        "ERROR",
                        "UNCONTROLLED_MODEL_FILL",
                        pid,
                        f"modelDependentFills[{i}] ({axis}) has impact=high without mitigation",
                    )
                if scope in ("prototype", "screen_system") and axis.lower() in CORE_STRUCTURAL_AXES and impact in ("medium", "high"):
                    _add_issue(
                        issues,
                        "ERROR",
                        "UNCONTROLLED_MODEL_FILL",
                        pid,
                        f"scope={scope} cannot leave core structural axis '{axis}' to model fill (impact={impact})",
                    )

    # critiqueHistory
    crit = data.get("critiqueHistory")
    if not isinstance(crit, list):
        _add_issue(issues, "ERROR", "INVALID_CRITIQUE_HISTORY", pid, "critiqueHistory must be a list")
    else:
        for i, row in enumerate(crit):
            if not isinstance(row, dict):
                _add_issue(issues, "ERROR", "INVALID_CRITIQUE_ITEM", pid, f"critiqueHistory[{i}] must be an object")
                continue
            if not isinstance(row.get("round"), int) or row["round"] < 1:
                _add_issue(issues, "ERROR", "INVALID_CRITIQUE_ITEM", pid, f"critiqueHistory[{i}].round must be >=1")
            for k in ("detectedShortcut", "reconstructionAction", "deltaSummary"):
                if not _is_nonempty_str(row.get(k)):
                    _add_issue(issues, "ERROR", "INVALID_CRITIQUE_ITEM", pid, f"critiqueHistory[{i}].{k} required")

    # visualTokens (required for SCR)
    vt = data.get("visualTokens")
    if data.get("targetLineage") == "SCR" and not isinstance(vt, dict):
        _add_issue(issues, "ERROR", "MISSING_VISUAL_TOKENS", pid, "SCR proposals must include visualTokens")

    if isinstance(vt, dict):
        req_vt = [
            "colorPolarity",
            "primarySurface",
            "primaryAccent",
            "typographyScripts",
            "surfaceGrammar",
            "layoutArchetype",
            "diegesisMode",
            "copyLanguage",
            "sampleCopy",
        ]
        for k in req_vt:
            if k not in vt:
                _add_issue(issues, "ERROR", "MISSING_VISUAL_TOKEN", pid, f"visualTokens.{k} required")
        if vt.get("colorPolarity") not in VALID_COLOR_POLARITY:
            _add_issue(issues, "ERROR", "INVALID_COLOR_POLARITY", pid, f"visualTokens.colorPolarity invalid: {vt.get('colorPolarity')!r}")
        if vt.get("diegesisMode") not in VALID_DIEGESIS:
            _add_issue(issues, "ERROR", "INVALID_DIEGESIS", pid, f"visualTokens.diegesisMode invalid: {vt.get('diegesisMode')!r}")
        if not _is_str_list(vt.get("typographyScripts"), min_items=1):
            _add_issue(issues, "ERROR", "INVALID_TYPOGRAPHY_SCRIPTS", pid, "visualTokens.typographyScripts must be non-empty list")
        if not _is_str_list(vt.get("sampleCopy"), min_items=1):
            _add_issue(issues, "ERROR", "INVALID_SAMPLE_COPY", pid, "visualTokens.sampleCopy must be non-empty list")

        # Silent legacy programmer default leakage check
        legacy_just = _is_nonempty_str(vt.get("silentLegacyJustification"), 10)
        color_blob = f"{vt.get('primarySurface', '')} {vt.get('primaryAccent', '')}".lower()
        hit_hex = sorted({hx for hx in BANNED_LEGACY_HEX if hx in color_blob})
        if hit_hex and not legacy_just:
            _add_issue(
                issues,
                "ERROR",
                "SILENT_DEFAULT_LEAK",
                pid,
                f"Legacy programmer palette hex leaked without silentLegacyJustification: {', '.join(hit_hex)}",
            )

        # Copy cliché & Japanese authenticity check
        sample_copy = vt.get("sampleCopy") if isinstance(vt.get("sampleCopy"), list) else []
        joined_copy = " | ".join(str(x) for x in sample_copy)
        joined_copy_lower = joined_copy.lower()

        if "//" in joined_copy and not legacy_just:
            _add_issue(
                issues,
                "ERROR",
                "AI_CLICHE_COPY",
                pid,
                "Double-slash '//' military-style placeholder micro-copy detected in visualTokens.sampleCopy",
            )

        hit_names = [name for name in BANNED_AI_NAMES if name in joined_copy_lower]
        if hit_names:
            _add_issue(
                issues,
                "ERROR",
                "AI_CLICHE_COPY",
                pid,
                f"Banned AI-default fantasy placeholder name(s) detected: {', '.join(hit_names)}",
            )

        if data.get("targetLineage") == "SCR":
            copy_lang = str(vt.get("copyLanguage", "")).lower()
            if "ja" in copy_lang or "jp" in copy_lang or "日本語" in copy_lang:
                if not JP_CHAR_RE.search(joined_copy):
                    _add_issue(
                        issues,
                        "ERROR",
                        "MISSING_JP_COPY",
                        pid,
                        "SCR proposal declares Japanese UI copyLanguage but sampleCopy contains no Japanese characters",
                    )
            else:
                _add_issue(
                    issues,
                    "ERROR",
                    "MISSING_JP_COPY",
                    pid,
                    f"VastCore SCR proposal must target Japanese UI (copyLanguage={vt.get('copyLanguage')!r})",
                )

    return issues


def validate_batch_diversity(proposals: list[tuple[str, dict[str, Any]]]) -> tuple[list[dict[str, str]], dict[str, Any]]:
    issues: list[dict[str, str]] = []
    stats: dict[str, Any] = {
        "count": len(proposals),
        "domainEntropyBits": 0.0,
        "topDomain": None,
        "topDomainShare": 0.0,
        "visualTripleTopShare": 0.0,
        "layoutArchetypeTopShare": 0.0,
    }
    if len(proposals) < 3:
        return issues, stats

    # Domain concentration across all proposals
    domain_counts: collections.Counter[str] = collections.Counter()
    for _, data in proposals:
        ev = data.get("evidenceTrace")
        if isinstance(ev, list):
            for item in ev:
                if isinstance(item, dict) and _is_nonempty_str(item.get("domain")):
                    domain_counts[item["domain"].strip().lower()] += 1
    if domain_counts:
        total_refs = sum(domain_counts.values())
        top_domain, top_count = domain_counts.most_common(1)[0]
        share = top_count / total_refs
        stats["domainEntropyBits"] = round(_shannon_entropy(domain_counts), 3)
        stats["topDomain"] = top_domain
        stats["topDomainShare"] = round(share, 3)
        if len(proposals) >= 4 and share >= 1.0:
            _add_issue(
                issues,
                "ERROR",
                "SOURCE_MONOCULTURE",
                "BATCH",
                f"100% of evidenceTrace references come from single domain '{top_domain}' across {len(proposals)} proposals",
            )
        elif share > 0.70:
            _add_issue(
                issues,
                "WARN",
                "SOURCE_CONCENTRATION",
                "BATCH",
                f"{share:.0%} of evidenceTrace references come from single domain '{top_domain}' (>70%)",
            )

    # Visual homogeneity across proposals carrying visualTokens
    vt_items = [
        (pid, data["visualTokens"])
        for pid, data in proposals
        if isinstance(data.get("visualTokens"), dict)
    ]
    if len(vt_items) >= 3:
        triple_counts: collections.Counter[tuple[str, str, str]] = collections.Counter()
        layout_counts: collections.Counter[str] = collections.Counter()
        for _, vt in vt_items:
            triple = (
                str(vt.get("colorPolarity", "")).strip().lower(),
                str(vt.get("primaryAccent", "")).strip().lower(),
                str(vt.get("surfaceGrammar", "")).strip().lower(),
            )
            triple_counts[triple] += 1
            layout_counts[str(vt.get("layoutArchetype", "")).strip().lower()] += 1

        top_triple, top_triple_n = triple_counts.most_common(1)[0]
        t_share = top_triple_n / len(vt_items)
        stats["visualTripleTopShare"] = round(t_share, 3)
        if t_share > 0.50:
            _add_issue(
                issues,
                "ERROR",
                "BATCH_HOMOGENEITY",
                "BATCH",
                f"{top_triple_n}/{len(vt_items)} proposals ({t_share:.0%}) collapse onto the same visual triple {top_triple}",
            )

        top_layout, top_layout_n = layout_counts.most_common(1)[0]
        l_share = top_layout_n / len(vt_items)
        stats["layoutArchetypeTopShare"] = round(l_share, 3)
        if l_share > 0.50:
            _add_issue(
                issues,
                "ERROR",
                "BATCH_HOMOGENEITY",
                "BATCH",
                f"{top_layout_n}/{len(vt_items)} proposals ({l_share:.0%}) share the same layoutArchetype '{top_layout}'",
            )

    return issues, stats


def load_proposals(target: Path) -> list[tuple[str, Any]]:
    if target.is_file():
        files = [target]
    elif target.is_dir():
        files = sorted(
            p for p in target.glob("*.json")
            if p.name not in ("summary.json", "pending-approval.json", "discovery-seeds.json", "critique-round1.json", "board-dispatch-report.json")
        )
    else:
        raise FileNotFoundError(f"Path not found: {target}")

    loaded: list[tuple[str, Any]] = []
    for p in files:
        text = p.read_text(encoding="utf-8-sig")
        loaded.append((p.name, json.loads(text)))
    return loaded


def check_paths(target: Path, batch_diversity: bool = False) -> dict[str, Any]:
    loaded = load_proposals(target)
    all_issues: list[dict[str, str]] = []
    valid_proposals: list[tuple[str, dict[str, Any]]] = []

    for fname, data in loaded:
        file_issues = validate_proposal(data, fname)
        all_issues.extend(file_issues)
        if isinstance(data, dict):
            valid_proposals.append((str(data.get("proposalId", fname)), data))

    batch_stats: dict[str, Any] = {"count": len(valid_proposals)}
    if batch_diversity:
        b_issues, batch_stats = validate_batch_diversity(valid_proposals)
        all_issues.extend(b_issues)

    errors = [i for i in all_issues if i["severity"] == "ERROR"]
    warnings = [i for i in all_issues if i["severity"] == "WARN"]
    return {
        "target": str(target),
        "filesChecked": len(loaded),
        "status": "FAIL" if errors else "PASS",
        "errorCount": len(errors),
        "warningCount": len(warnings),
        "batchStats": batch_stats,
        "issues": all_issues,
    }


def main(argv: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser(description="Validate VastCore proposal provenance JSON files (DS-019).")
    parser.add_argument("target", help="Proposal JSON file or directory containing proposal JSON files")
    parser.add_argument("--batch-diversity", action="store_true", help="Run batch homogeneity and source diversity checks")
    parser.add_argument("--json-out", help="Optional path to write structured JSON report")
    args = parser.parse_args(argv)

    target = Path(args.target)
    if not target.exists():
        print(f"ERROR: Target path does not exist: {target}", file=sys.stderr)
        return 2

    try:
        report = check_paths(target, batch_diversity=args.batch_diversity)
    except (json.JSONDecodeError, OSError) as exc:
        print(f"ERROR: Failed to read/parse proposals: {exc}", file=sys.stderr)
        return 2

    if args.json_out:
        out_path = Path(args.json_out)
        out_path.parent.mkdir(parents=True, exist_ok=True)
        out_path.write_text(json.dumps(report, ensure_ascii=False, indent=2), encoding="utf-8")

    print(f"[{report['status']}] checked={report['filesChecked']} errors={report['errorCount']} warnings={report['warningCount']}")
    if args.batch_diversity:
        bs = report["batchStats"]
        print(
            f"  batch: count={bs.get('count', 0)} "
            f"topDomain={bs.get('topDomain')}({bs.get('topDomainShare', 0):.0%}) "
            f"entropy={bs.get('domainEntropyBits', 0)} bits "
            f"visualTripleTopShare={bs.get('visualTripleTopShare', 0):.0%} "
            f"layoutTopShare={bs.get('layoutArchetypeTopShare', 0):.0%}"
        )
    for issue in report["issues"]:
        print(f"  {issue['severity']} {issue['ruleId']} [{issue['proposalId']}]: {issue['message']}")

    return 1 if report["status"] == "FAIL" else 0


if __name__ == "__main__":
    raise SystemExit(main())
