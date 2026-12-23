#!/usr/bin/env python3
"""品質の自動検査の判定（共通部品 quality-kit/1）。

同じファイルを VastCore（scripts/quality/judge.py）と block-anime-studio（tools/quality/judge.py）に置く。
直すときは両方を同じ内容にし、KIT_VERSION を上げる（check で食い違いを検出する）。

流れ:
  測定（各リポジトリの probe）→ measurements.json（値だけ。合否なし）
  → 判定（この judge）: 基準の台帳 criteria.json のしきい値で subject ごとに pass / warn / fail
  → 盤（BOARD.md）: 落ちている基準を優先順に1行ずつ。次に直す物はここから取る
  → 直しの票（fix-cards/）: 落ちた基準ごとに、悪い順の subject・証拠・直し方の入口
  → 指摘の台帳 complaints.json との照合: 本人の指摘のうち、検査が無いもの・検査は合格なのに未解決のもの（検査の穴）

使い方:
  python judge.py --criteria <criteria.json> --complaints <complaints.json> \
      --measurements <run>/measurements.json [--measurements ...] \
      --out <run>/judgment [--previous <old>/judgment/judgment.json] [--board docs/quality/BOARD.md]
  python judge.py check --criteria <criteria.json> --complaints <complaints.json>   # 台帳の形だけ確かめる

標準ライブラリだけで動く（Python 3.9 以上）。終了コード: 0 = fail なし、1 = fail あり、2 = 入力の誤り。
"""

from __future__ import annotations

import argparse
import fnmatch
import json
import sys
from datetime import datetime, timezone
from pathlib import Path

KIT_VERSION = "quality-kit/1"
VERDICT_ORDER = {"fail": 0, "warn": 1, "pass": 2, "n/a": 3}
DIRECTIONS = ("max", "min")  # max: 値は warn/fail 以下であること。min: 値は warn/fail 以上であること
PROVENANCE = ("human", "agent_proposal", "imported")


class InputError(Exception):
    pass


def load_json(path: Path):
    try:
        return json.loads(path.read_text(encoding="utf-8"))
    except FileNotFoundError:
        raise InputError(f"見つからない: {path}")
    except json.JSONDecodeError as e:
        raise InputError(f"JSON の誤り: {path}: {e}")


# ---------------------------------------------------------------- 台帳の検査

def check_ledgers(criteria_doc: dict, complaints_doc: dict | None) -> list[str]:
    problems = []
    if criteria_doc.get("kit") != KIT_VERSION:
        problems.append(f"criteria.kit が {KIT_VERSION} でない: {criteria_doc.get('kit')}")
    ids = set()
    for c in criteria_doc.get("criteria", []):
        cid = c.get("id")
        where = f"criteria[{cid}]"
        if not cid:
            problems.append("id の無い基準がある")
            continue
        if cid in ids:
            problems.append(f"{where}: id が重複")
        ids.add(cid)
        for key in ("title", "metric", "direction", "provenance", "basis", "fix"):
            if key not in c:
                problems.append(f"{where}: {key} が無い")
        if c.get("direction") not in DIRECTIONS:
            problems.append(f"{where}: direction は {DIRECTIONS} のどれか")
        if c.get("provenance") not in PROVENANCE:
            problems.append(f"{where}: provenance は {PROVENANCE} のどれか")
        if "fail" not in c and "warn" not in c:
            problems.append(f"{where}: warn か fail のしきい値が要る")
        if "warn" in c and "fail" in c:
            w, f = c["warn"], c["fail"]
            if c.get("direction") == "max" and w > f:
                problems.append(f"{where}: max なのに warn({w}) > fail({f})")
            if c.get("direction") == "min" and w < f:
                problems.append(f"{where}: min なのに warn({w}) < fail({f})")
        probe = c.get("probe")
        if probe and probe not in criteria_doc.get("probes", {}):
            problems.append(f"{where}: probe {probe} が probes に無い")
    if complaints_doc is not None:
        for k in complaints_doc.get("complaints", []):
            kid = k.get("id")
            for key in ("date", "words", "status", "criteria"):
                if key not in k:
                    problems.append(f"complaints[{kid}]: {key} が無い")
            for cid in k.get("criteria", []):
                if cid not in ids:
                    problems.append(f"complaints[{kid}]: 基準 {cid} が criteria に無い")
            if k.get("status") not in ("open", "resolved", "dropped"):
                problems.append(f"complaints[{kid}]: status は open / resolved / dropped")
    return problems


# ---------------------------------------------------------------- 判定

def parse_where(where: str | None) -> dict:
    out = {}
    if not where:
        return out
    for part in where.split(";"):
        if "=" in part:
            k, v = part.split("=", 1)
            out[k.strip()] = v.strip()
    return out


def matches(criterion: dict, m: dict) -> bool:
    if not fnmatch.fnmatchcase(m.get("metric", ""), criterion["metric"]):
        return False
    applies = criterion.get("applies_to") or {}
    if applies:
        w = parse_where(m.get("where"))
        for key, allowed in applies.items():
            if key.endswith("_min") or key.endswith("_max"):
                base = key[:-4]
                if base not in w:
                    return False
                try:
                    v = float(w[base])
                except ValueError:
                    return False
                if key.endswith("_min") and v < allowed:
                    return False
                if key.endswith("_max") and v > allowed:
                    return False
                continue
            values = allowed if isinstance(allowed, list) else [allowed]
            if w.get(key) not in [str(x) for x in values]:
                return False
    return True


def verdict_of(criterion: dict, value: float) -> str:
    d = criterion["direction"]
    fail, warn = criterion.get("fail"), criterion.get("warn")
    if d == "max":
        if fail is not None and value > fail:
            return "fail"
        if warn is not None and value > warn:
            return "warn"
        return "pass"
    if fail is not None and value < fail:
        return "fail"
    if warn is not None and value < warn:
        return "warn"
    return "pass"


def judge(criteria_doc: dict, runs: list[dict]) -> list[dict]:
    measurements = []
    for run in runs:
        for m in run.get("measurements", []):
            measurements.append({**m, "_probe": run.get("probe"), "_run": run.get("run", {})})
    results = []
    for c in criteria_doc.get("criteria", []):
        if c.get("disabled"):
            continue
        hits = [m for m in measurements if matches(c, m)]
        subjects = []
        for m in hits:
            v = float(m["value"])
            subjects.append({
                "subject": m.get("subject"),
                "metric": m.get("metric"),
                "value": v,
                "unit": m.get("unit"),
                "verdict": verdict_of(c, v),
                "where": m.get("where"),
                "evidence": m.get("evidence"),
            })
        # 悪い順（max は大きい順、min は小さい順）
        reverse = c["direction"] == "max"
        subjects.sort(key=lambda s: (VERDICT_ORDER[s["verdict"]], -s["value"] if reverse else s["value"]))
        counts = {k: sum(1 for s in subjects if s["verdict"] == k) for k in ("fail", "warn", "pass")}
        if not subjects:
            overall = "n/a"
        else:
            share = counts["fail"] / len(subjects)
            allowed = float(c.get("allowed_fail_share", 0.0))
            if counts["fail"] and share > allowed:
                overall = "fail"
            elif counts["fail"] or counts["warn"]:
                overall = "warn"
            else:
                overall = "pass"
        results.append({
            "id": c["id"],
            "title": c["title"],
            "kind": c.get("kind", ""),
            "verdict": overall,
            "counts": counts,
            "subjects_total": len(subjects),
            "worst": subjects[:8],
            "direction": c["direction"],
            "warn": c.get("warn"),
            "fail": c.get("fail"),
            "provenance": c["provenance"],
            "origin": c.get("origin", []),
            "fix": c["fix"],
            "probe": c.get("probe"),
            "priority": c.get("priority", 3),
        })
    return results


def complaint_gaps(complaints_doc: dict | None, results: list[dict]) -> list[dict]:
    if not complaints_doc:
        return []
    by_id = {r["id"]: r for r in results}
    gaps = []
    for k in complaints_doc.get("complaints", []):
        if k.get("status") != "open":
            continue
        linked = [by_id[c] for c in k.get("criteria", []) if c in by_id]
        measured = [r for r in linked if r["verdict"] != "n/a"]
        if not k.get("criteria"):
            gaps.append({"complaint": k["id"], "words": k["words"], "gap": "基準が無い（測る方法が未定）"})
        elif not measured:
            gaps.append({"complaint": k["id"], "words": k["words"], "gap": "基準はあるが今回は測っていない"})
        elif all(r["verdict"] == "pass" for r in measured):
            gaps.append({"complaint": k["id"], "words": k["words"],
                         "gap": "検査は全部合格なのに指摘は未解決（検査が指摘を捉えていないか、直っていて本人の確認待ち）"})
    return gaps


def compare_previous(results: list[dict], previous: dict | None) -> dict:
    if not previous:
        return {}
    old = {r["id"]: r for r in previous.get("results", [])}
    changes = {"new_fail": [], "fixed": [], "worse": [], "better": []}
    for r in results:
        o = old.get(r["id"])
        if not o:
            continue
        a, b = VERDICT_ORDER[o["verdict"]], VERDICT_ORDER[r["verdict"]]
        if r["verdict"] == "fail" and o["verdict"] != "fail":
            changes["new_fail"].append(r["id"])
        elif o["verdict"] in ("fail", "warn") and r["verdict"] == "pass":
            changes["fixed"].append(r["id"])
        elif b < a:
            changes["worse"].append(r["id"])
        elif b > a:
            changes["better"].append(r["id"])
    return changes


# ---------------------------------------------------------------- 出力

def fmt(v) -> str:
    if v is None:
        return "-"
    if isinstance(v, float):
        return f"{v:.3g}" if abs(v) < 1000 else f"{v:.0f}"
    return str(v)


def board_lines(results: list[dict]) -> list[dict]:
    open_items = [r for r in results if r["verdict"] in ("fail", "warn")]
    # 本人の指摘から来た基準を先に、次に fail、優先度、落ちた数
    open_items.sort(key=lambda r: (0 if r["origin"] else 1, VERDICT_ORDER[r["verdict"]], r["priority"],
                                   -(r["counts"]["fail"] + r["counts"]["warn"])))
    return open_items


def write_report(out: Path, results, gaps, changes, runs, criteria_path, complaints_path):
    lines = [f"# 品質の判定（{KIT_VERSION}）", ""]
    stamp = datetime.now().astimezone().strftime("%Y-%m-%d %H:%M %Z")
    lines.append(f"判定 {stamp}。基準 `{criteria_path}`、指摘 `{complaints_path}`。")
    for run in runs:
        r = run.get("run", {})
        lines.append(f"- 測定 {run.get('probe')} v{run.get('probe_version')} {run.get('measured_at', '')}: "
                     + ", ".join(f"{k}={v}" for k, v in r.items() if v != ""))
    n = {k: sum(1 for x in results if x["verdict"] == k) for k in ("fail", "warn", "pass", "n/a")}
    lines += ["", f"**fail {n['fail']} / warn {n['warn']} / pass {n['pass']} / 未測定 {n['n/a']}**", ""]
    if changes:
        for key, label in (("new_fail", "新しく fail"), ("worse", "悪化"), ("fixed", "直った"), ("better", "改善")):
            if changes.get(key):
                lines.append(f"- {label}: " + ", ".join(changes[key]))
        lines.append("")
    lines += ["## 基準ごと", "", "| 判定 | 基準 | 落ちた数 | 最悪の値 | しきい値 (warn / fail) | 出どころ |", "|---|---|---|---|---|---|"]
    for r in sorted(results, key=lambda r: (VERDICT_ORDER[r["verdict"]], r["id"])):
        worst = r["worst"][0] if r["worst"] else None
        worst_s = f"{fmt(worst['value'])} {worst.get('unit') or ''} ({worst['subject']})" if worst else "-"
        bad = r["counts"]["fail"] + r["counts"]["warn"]
        origin = "本人の指摘" if r["origin"] else ""
        lines.append(f"| {r['verdict']} | `{r['id']}` {r['title']} | {bad}/{r['subjects_total']} | {worst_s} | "
                     f"{'≤' if r['direction'] == 'max' else '≥'} {fmt(r['warn'])} / {fmt(r['fail'])} ({r['provenance']}) | {origin} |")
    if gaps:
        lines += ["", "## 検査の穴（本人の指摘との照合）", ""]
        for g in gaps:
            lines.append(f"- `{g['complaint']}` 「{g['words']}」: {g['gap']}")
    (out / "report.md").write_text("\n".join(lines) + "\n", encoding="utf-8")


def write_cards(out: Path, results):
    cards = out / "fix-cards"
    cards.mkdir(parents=True, exist_ok=True)
    for old in cards.glob("QF-*.md"):
        old.unlink()
    for r in board_lines(results):
        fix = r["fix"]
        body = [f"# QF-{r['id']}", "",
                f"- 判定: **{r['verdict']}**（落ちた {r['counts']['fail']} fail・{r['counts']['warn']} warn / {r['subjects_total']}）",
                f"- 基準: {r['title']}（`{'≤' if r['direction'] == 'max' else '≥'}` warn {fmt(r['warn'])} / fail {fmt(r['fail'])}、{r['provenance']}）",
                f"- 担当: {fix.get('owner', 'upper')}（Haiku に回せるのは測り直しと記録だけ。直し方・しきい値の変更は上位）",
                f"- 直す場所の入口: {fix.get('where', '-')}",
                f"- 直し方の方針: {fix.get('approach', '-')}",
                f"- 直ったかの確かめ方: 同じ測定を再実行し、この基準が pass になること（{r['probe']}）",
                ""]
        if r["origin"]:
            body.append("本人の指摘:")
            for o in r["origin"]:
                body.append(f"- {o.get('date', '')}「{o.get('words', '')}」")
            body.append("")
        body += ["悪い順の subject（最大8件）:", "", "| 判定 | subject | 値 | 場所 | 証拠 |", "|---|---|---|---|---|"]
        for s in r["worst"]:
            body.append(f"| {s['verdict']} | {s['subject']} | {fmt(s['value'])} {s.get('unit') or ''} | {s.get('where') or ''} | {s.get('evidence') or ''} |")
        (cards / f"QF-{r['id']}.md").write_text("\n".join(body) + "\n", encoding="utf-8")


def write_board(board: Path, results, gaps, runs):
    stamp = datetime.now().astimezone().strftime("%Y-%m-%d %H:%M")
    probes = []
    for run in runs:
        info = ", ".join(f"{k}={v}" for k, v in run.get("run", {}).items() if k in ("seed", "commit", "samples", "videos", "recipes", "fbx") and v)
        probes.append(f"{run.get('probe')}" + (f"（{info}）" if info else ""))
    lines = ["# 品質の盤（自動生成。手で書き換えない）", "",
             f"{stamp} の判定。測定: {'、'.join(probes)}。"
             "上から順に直す。生成は `judge.py --board`。直したら同じ測定を回し直し、行が消えることを確かめる。", "",
             "| 順 | 判定 | 基準 | 落ちた数 | 最悪 | 担当 | 直す場所 |", "|---|---|---|---|---|---|---|"]
    for i, r in enumerate(board_lines(results), 1):
        worst = r["worst"][0] if r["worst"] else None
        worst_s = f"{fmt(worst['value'])} {worst.get('unit') or ''}" if worst else "-"
        bad = r["counts"]["fail"] + r["counts"]["warn"]
        mark = "（本人の指摘）" if r["origin"] else ""
        lines.append(f"| {i} | {r['verdict']} | `{r['id']}` {r['title']}{mark} | {bad}/{r['subjects_total']} | {worst_s} | "
                     f"{r['fix'].get('owner', 'upper')} | {r['fix'].get('where', '-')} |")
    for run in runs:
        coverage = run.get("run", {}).get("density_coverage")
        if coverage:
            detail = " / ".join(f"{k} {v}" for k, v in sorted(coverage.items()))
            lines += ["", f"面密度の比較範囲（FBX、未判定・適用外を合格に含めない）: {detail}"]
    if gaps:
        lines += ["", "## 検査の穴", ""]
        for g in gaps:
            lines.append(f"- `{g['complaint']}` 「{g['words']}」: {g['gap']}")
    board.parent.mkdir(parents=True, exist_ok=True)
    board.write_text("\n".join(lines) + "\n", encoding="utf-8")


def main(argv=None) -> int:
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("mode", nargs="?", default="judge", choices=["judge", "check"])
    ap.add_argument("--criteria", required=True, type=Path)
    ap.add_argument("--complaints", type=Path)
    ap.add_argument("--measurements", action="append", type=Path, default=[])
    ap.add_argument("--out", type=Path)
    ap.add_argument("--previous", type=Path)
    ap.add_argument("--board", type=Path)
    a = ap.parse_args(argv)
    try:
        criteria_doc = load_json(a.criteria)
        complaints_doc = load_json(a.complaints) if a.complaints else None
        problems = check_ledgers(criteria_doc, complaints_doc)
        if problems:
            for p in problems:
                print("台帳:", p, file=sys.stderr)
            return 2
        if a.mode == "check":
            print(f"台帳 OK（基準 {len(criteria_doc.get('criteria', []))} 件、"
                  f"指摘 {len((complaints_doc or {}).get('complaints', []))} 件）")
            return 0
        if not a.measurements or not a.out:
            raise InputError("--measurements と --out が要る")
        runs = [load_json(p) for p in a.measurements]
        for p, run in zip(a.measurements, runs):
            if run.get("kit") != KIT_VERSION:
                raise InputError(f"{p}: kit が {KIT_VERSION} でない")
        results = judge(criteria_doc, runs)
        gaps = complaint_gaps(complaints_doc, results)
        previous = load_json(a.previous) if a.previous and a.previous.exists() else None
        changes = compare_previous(results, previous)
    except InputError as e:
        print(e, file=sys.stderr)
        return 2
    a.out.mkdir(parents=True, exist_ok=True)
    (a.out / "judgment.json").write_text(json.dumps({
        "kit": KIT_VERSION,
        "judged_at": datetime.now(timezone.utc).strftime("%Y-%m-%dT%H:%M:%SZ"),
        "measurements": [str(p) for p in a.measurements],
        "results": results,
        "gaps": gaps,
        "changes": changes,
    }, ensure_ascii=False, indent=2), encoding="utf-8")
    write_report(a.out, results, gaps, changes, runs, a.criteria, a.complaints)
    write_cards(a.out, results)
    if a.board:
        write_board(a.board, results, gaps, runs)
    n_fail = sum(1 for r in results if r["verdict"] == "fail")
    n_warn = sum(1 for r in results if r["verdict"] == "warn")
    print(f"fail {n_fail} / warn {n_warn} / 基準 {len(results)} / 検査の穴 {len(gaps)} → {a.out / 'report.md'}")
    return 1 if n_fail else 0


if __name__ == "__main__":
    sys.exit(main())
