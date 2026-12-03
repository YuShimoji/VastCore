"""Build the VastCore Environment Progress & Workflow Hub (CLI summary, schema check, and HTML dashboard).

Usage:
    python scripts/build-work-hub.py --summary
    python scripts/build-work-hub.py --check
    python scripts/build-work-hub.py [--out D:/AI-Runs/VastCore/work-hub/index.html]
"""

from __future__ import annotations

import argparse
import html
import json
import sys
from datetime import date
from pathlib import Path
from urllib.parse import quote

REPO_ROOT = Path(__file__).resolve().parent.parent
DEFAULT_READINESS = REPO_ROOT / "docs/02_design/environment-readiness.json"
DEFAULT_OUT = Path("D:/AI-Runs/VastCore/work-hub/index.html")
DEFAULT_RUNS_DIR = Path("D:/AI-Runs/VastCore")
PROPS_INVENTORY_URL = "file:///" + (REPO_ROOT / "docs/props-inventory.html").resolve().as_posix().lstrip("/")

REQUIRED_PART_CATS = ("objects", "textures", "shaders")
REQUIRED_RESIDUAL_FIELDS = ("purpose", "effect", "requirements", "currentState", "owner", "nextMove")

# A part that only exists on disk is not progress: without an assessed quality it reads as "unassessed".
QUALITY_LABELS = {"unassessed": "品質未評価", "below_target": "基準未達", "meets_target": "基準到達"}
LOD_VALUES = ("none", "lod", "lod+billboard", "impostor", "unknown")
# Production capability per object family (DS-015 §2.3). Maturity is evidence-based, never estimated.
MATURITY_LABELS = {"proven": "実証済み", "prototype": "試作", "unverified": "未検証"}
PROGRESS_STATUS = {
    "waiting-user": "本人判断待ち",
    "received": "監修受領済み",
    "hold": "採否保留",
    "testing": "実測待ち",
    "adopted": "本人採択済み",
}
PROGRESS_AXES = {
    "implementation": "実装",
    "verification": "技術検収",
    "receipt": "監修受領",
    "adoption": "本人採択",
}


def validate_capabilities(caps: dict) -> list[str]:
    errors: list[str] = []
    method_ids = [m.get("id") for m in caps.get("methods", [])]
    interface_ids = {i.get("id") for i in caps.get("interfaces", [])}
    if len(method_ids) != len(set(method_ids)):
        errors.append("productionCapabilities.methods has duplicate ids")
    known = set(method_ids)
    for fam in caps.get("families", []):
        fid = fam.get("id", "<unknown>")
        std = fam.get("standardRoute") or {}
        routes = [std] + list(fam.get("alternateRoutes", []))
        for route in routes:
            for m in route.get("methods", []):
                if m not in known:
                    errors.append(f"productionCapabilities '{fid}' route uses unknown method: {m}")
        if not std.get("methods") or std.get("interface") not in interface_ids:
            errors.append(f"productionCapabilities '{fid}' standardRoute needs methods and a known interface")
        for cap in fam.get("capabilities", []):
            if cap.get("method") not in known:
                errors.append(f"productionCapabilities '{fid}' capability uses unknown method: {cap.get('method')}")
            if cap.get("maturity") not in MATURITY_LABELS:
                errors.append(f"productionCapabilities '{fid}' maturity invalid: {cap.get('maturity')}")
            evidence = cap.get("evidence", [])
            if cap.get("maturity") == "proven" and not evidence:
                errors.append(f"productionCapabilities '{fid}' {cap.get('method')} is proven without evidence")
            for p in evidence:
                if not (REPO_ROOT / p).exists():
                    errors.append(f"productionCapabilities '{fid}' evidence does not exist in repo: {p}")
        for meas in fam.get("measured", []):
            if not str(meas.get("source", "")).strip():
                errors.append(f"productionCapabilities '{fid}' measured value has no source: {meas.get('value')}")
    return errors


def quality_status(obj: dict) -> str:
    return (obj.get("quality") or {}).get("status") or "unassessed"


def availability_label(status: str, quality: str) -> str:
    """'ready' counts only when the quality meets the target; otherwise say what is missing."""
    if status == "ready" and quality != "meets_target":
        return f"揃う({QUALITY_LABELS.get(quality, quality)})"
    return status


def esc(val: object) -> str:
    return html.escape(str(val if val is not None else ""))


def to_file_url(path_str: str) -> str:
    if not path_str:
        return ""
    p = Path(path_str)
    if not p.is_absolute():
        p = (REPO_ROOT / path_str).resolve()
    return "file:///" + p.as_posix().lstrip("/")


def load_readiness(path: Path) -> dict:
    return json.loads(path.read_text(encoding="utf-8-sig"))


def validate_readiness(data: dict) -> list[str]:
    errors: list[str] = []
    if not data.get("workflowGates"):
        errors.append("workflowGates is empty or missing.")
    biomes = data.get("biomes", [])
    if not biomes:
        errors.append("biomes is empty or missing.")
    for b in biomes:
        bid = b.get("id", "<unknown>")
        spec = b.get("specPath", "")
        if not spec or not (REPO_ROOT / spec).exists():
            errors.append(f"biome '{bid}' specPath does not exist in repo: {spec}")
        parts = b.get("parts", {})
        for cat in REQUIRED_PART_CATS:
            if cat not in parts:
                errors.append(f"biome '{bid}' parts is missing '{cat}'.")
            else:
                st = parts[cat].get("status")
                if st not in ("ready", "partial", "missing"):
                    errors.append(f"biome '{bid}' parts.{cat}.status invalid: {st}")
                qs = quality_status(parts[cat])
                if qs not in QUALITY_LABELS:
                    errors.append(f"biome '{bid}' parts.{cat}.quality.status invalid: {qs}")
        nm = b.get("nextMove", {})
        if not nm.get("actor") or not nm.get("summary"):
            errors.append(f"biome '{bid}' nextMove requires actor and summary.")
        pkt = nm.get("packetPath", "")
        if pkt and not Path(pkt).exists():
            errors.append(f"biome '{bid}' nextMove.packetPath does not exist: {pkt}")

    for sc in data.get("sharedComponents", []):
        sid = sc.get("id", "<unknown>")
        p = sc.get("path", "")
        if not p or not (REPO_ROOT / p).exists():
            errors.append(f"sharedComponent '{sid}' path does not exist in repo: {p}")
        quality = sc.get("quality") or {}
        if quality_status(sc) not in QUALITY_LABELS:
            errors.append(f"sharedComponent '{sid}' quality.status invalid: {quality.get('status')}")
        if quality.get("lod") is not None and quality["lod"] not in LOD_VALUES:
            errors.append(f"sharedComponent '{sid}' quality.lod invalid: {quality['lod']}")
        if quality_status(sc) == "meets_target" and not quality.get("evidence"):
            errors.append(f"sharedComponent '{sid}' meets_target requires quality.evidence")

    for item in data.get("residualBacklog", []):
        rid = item.get("id", "<unknown>")
        for field in REQUIRED_RESIDUAL_FIELDS:
            if not str(item.get(field, "")).strip():
                errors.append(f"residualBacklog '{rid}' missing required field: {field}")
        pkt = item.get("packetPath", "")
        if pkt and not Path(pkt).exists():
            errors.append(f"residualBacklog '{rid}' packetPath does not exist: {pkt}")

    # Tested decisions are read by scripts/env_look_preflight.py round0 before Round 1.
    for td in data.get("testedDecisions", []):
        for field in ("id", "method", "result", "decision", "revisit"):
            if not str(td.get(field, "")).strip():
                errors.append(f"testedDecisions '{td.get('id', '<unknown>')}' missing required field: {field}")
        if not isinstance(td.get("tags"), list):
            errors.append(f"testedDecisions '{td.get('id', '<unknown>')}' tags must be a list")
    errors.extend(validate_capabilities(data.get("productionCapabilities", {})))
    if "workHub" in data:
        errors.extend(validate_progress(data["workHub"]))
    return errors


def validate_progress(progress: dict) -> list[str]:
    errors = []
    track_ids = set()
    target_ids = set()
    for track in progress["tracks"]:
        track_id = track["id"]
        if track_id in track_ids or not track.get("coverage") or not track.get("targets"):
            errors.append(f"workHub '{track_id}' needs a unique track ID, coverage and targets")
        track_ids.add(track_id)
        for target in track["targets"]:
            target_id = target["id"]
            if target_id in target_ids:
                errors.append(f"workHub duplicate target: {target_id}")
            target_ids.add(target_id)
            history = target["history"]
            if not history:
                errors.append(f"workHub '{target_id}' has no history")
                continue
            try:
                dates = [date.fromisoformat(event["date"]) for event in history]
                if dates != sorted(dates):
                    errors.append(f"workHub '{target_id}' history must be oldest first")
            except ValueError:
                errors.append(f"workHub '{target_id}' history needs valid ISO dates")
            for event in history:
                if any(not event.get(key) for key in ("version", "kind", "summary", "links")):
                    errors.append(f"workHub '{target_id}' milestone needs version, kind, summary and evidence")
            latest = history[-1]
            if latest.get("status") not in PROGRESS_STATUS or any(not latest.get(key) for key in (*PROGRESS_AXES, "next")):
                errors.append(f"workHub '{target_id}' latest milestone needs status, outcomes and next action")
            if latest.get("status") == "waiting-user" and not latest.get("decision"):
                errors.append(f"workHub '{target_id}' is waiting without a decision to show")
    return errors


def print_summary(data: dict) -> None:
    print(f"=== VastCore 環境制作・部品導線サマリー (updated: {data.get('updated', '?')}) ===")
    rule = data.get("qualityRule", {})
    if rule.get("stagePlan"):
        print(f"段9 の工程の正本: {rule['stagePlan']}")
    print("\n[1] バイオーム別 進捗・部品充足 (単独 | ダイブ本編 | 理想図 | Obj / Tex / Shd。品質が基準到達でない部品は ready と数えない)")
    delegate_items: list[str] = []
    for b in data.get("biomes", []):
        parts = b.get("parts", {})
        p_str = " / ".join(
            availability_label(parts.get(c, {}).get("status", "?"), quality_status(parts.get(c, {})))
            for c in REQUIRED_PART_CATS
        )
        ideal = b.get("idealTarget", {}).get("status", "?")
        nm = b.get("nextMove", {})
        print(
            f"  - {b.get('id')} ({b.get('nameJa')} / {b.get('stageSection')}): "
            f"単独={b.get('standaloneStatus')} | 本編={b.get('diveIntegrationStatus')} | "
            f"理想図={ideal} | 部品={p_str}"
        )
        print(f"      次の一手 [{nm.get('actor')}/{nm.get('actionType')}]: {nm.get('summary')}")
        if nm.get("packetPath"):
            print(f"      Packet: {nm.get('packetPath')}")
        for cat in REQUIRED_PART_CATS:
            cobj = parts.get(cat, {})
            if cobj.get("delegateRecommended"):
                missing = ", ".join(cobj.get("missing", []))
                delegate_items.append(f"  - {b.get('id')}.{cat}: {missing}")

    print_quality_summary(data)

    if delegate_items:
        print("\n[3] 部品不足・別セッション委任推奨 (OPERATOR_WORKFLOW の Mission Packet)")
        for line in delegate_items:
            print(line)

    sample_only = [sc for sc in data.get("sharedComponents", []) if sc.get("scope") == "sample_only"]
    if sample_only:
        print("\n[4] 本編未接続のサンプル専用部品 (重複実装に注意・要抽出/接続)")
        for sc in sample_only:
            print(f"  - {sc.get('id')} [{sc.get('category')}]: {sc.get('path')} — {sc.get('notes')}")

    backlog = data.get("residualBacklog", [])
    open_items = [r for r in backlog if r.get("status") != "done"]
    print(f"\n[5] 残作業バックログ ({len(open_items)}件)")
    for r in open_items:
        pkt = f" | Packet: {r.get('packetPath')}" if r.get("packetPath") else ""
        print(f"  - {r.get('id')} [{r.get('priority')}/{r.get('status')}/担当:{r.get('owner')}] {r.get('area')}: {r.get('nextMove')}{pkt}")

    tds = data.get("testedDecisions", [])
    tags = sorted({t for td in tds for t in td.get("tags", [])})
    print(f"\n[6] 検証済みの判断 {len(tds)}件（同条件で繰り返さない）。着手前に "
          f"`python scripts/env_look_preflight.py round0 <review_dir> --keywords <tag>` で該当行を表示（tag: {', '.join(tags)}）")

    caps = data.get("productionCapabilities", {})
    if caps.get("families"):
        print(f"\n[7] 物体群ごとの制作能力（方式の選び方は {caps.get('spec')}。方式=成熟度、標準経路）")
        for fam in caps["families"]:
            have = ", ".join(f"{c['method']}={MATURITY_LABELS.get(c.get('maturity'), c.get('maturity'))}"
                             for c in fam.get("capabilities", []))
            std = fam.get("standardRoute", {})
            print(f"  - {fam.get('id')} ({fam.get('nameJa')}): 標準 {'+'.join(std.get('methods', []))} / {std.get('interface')} | {have}")


def print_quality_summary(data: dict) -> None:
    """List every part whose quality is not yet at the target, worst first."""
    rows: list[tuple[int, str]] = []
    order = {"below_target": 0, "unassessed": 1}
    for b in data.get("biomes", []):
        for cat in REQUIRED_PART_CATS:
            cobj = b.get("parts", {}).get(cat, {})
            qs = quality_status(cobj)
            if qs != "meets_target":
                gap = (cobj.get("quality") or {}).get("targetGap") or ""
                rows.append((order.get(qs, 2), f"  - [{QUALITY_LABELS.get(qs, qs)}] {b.get('id')}.{cat}" + (f": {gap}" if gap else "")))
    for sc in data.get("sharedComponents", []):
        quality = sc.get("quality") or {}
        qs = quality_status(sc)
        if qs == "meets_target":
            continue
        facts = [f"LOD={quality.get('lod') or 'unknown'}"]
        if quality.get("lod0Triangles"):
            facts.append(f"LOD0={quality['lod0Triangles']:,}三角形")
        if quality.get("licenseRecorded") is False:
            facts.append("許可の記録なし")
        gap = quality.get("targetGap") or ""
        rows.append((order.get(qs, 2), f"  - [{QUALITY_LABELS.get(qs, qs)}] {sc.get('id')} ({', '.join(facts)})" + (f": {gap}" if gap else "")))
    print(f"\n[2] 品質未評価・基準未達の部品 ({len(rows)}件。基準到達＝想定図との差・三角形の予算・LOD・許可を確かめて evidence を付けたもの)")
    for _, line in sorted(rows, key=lambda r: r[0]):
        print(line)


def scan_review_dirs(runs_dir: Path, current_dirs: list[Path]) -> list[dict]:
    results: list[dict] = []
    if not runs_dir.exists():
        return results
    manifests = [*runs_dir.glob("*/package-review.json"),
                 *(runs_dir / "environment-packages").glob("*/package-review.json"),
                 *(runs_dir / "environment-packages").glob("*/*/package-review.json")]
    current = {runs_dir / path / "package-review.json" for path in current_dirs}
    for manifest in sorted(set(manifests) - current) + sorted(current):
        rdir = manifest.parent
        try:
            m = json.loads(manifest.read_text(encoding="utf-8-sig"))
        except Exception:
            continue
        idx = rdir / "index.html"
        metrics = m.get("metrics", {})
        package_id = m.get("packageId", rdir.name)
        if manifest in current and idx.is_file():
            results = [row for row in results if row["packageId"] != package_id]
        results.append({
            "folder": rdir.name,
            "packageId": package_id,
            "stopReason": m.get("stopReason", "—"),
            "rounds": len(m.get("iterations", [])),
            "triangles": metrics.get("triangles"),
            "buildMs": metrics.get("buildMs"),
            "gapsCount": len(m.get("remainingGaps", [])),
            "hasPartsReadiness": bool(m.get("partsReadiness")),
            "hasResidualTasks": bool(m.get("residualTasks")),
            "verdict": (m.get("imageMetrics") or {}).get("verdict"),
            "gapAfter": ((m.get("imageMetrics") or {}).get("gap") or {}).get("after"),
            "detailAfter": ((m.get("imageMetrics") or {}).get("detailGap") or {}).get("after"),
            "baseline": (m.get("qualityBaseline") or {}).get("verdict"),
            "round0": bool(m.get("round0Preflight")),
            "indexUrl": to_file_url(str(idx)) if idx.exists() else "",
        })
    return results


def status_badge(val: str) -> str:
    cls_map = {
        "done": "ok",
        "ready": "ok",
        "accepted": "ok",
        "converged": "ok",
        "main_dive": "ok",
        "both": "good",
        "in_progress": "good",
        "partial": "mid",
        "branch_unmerged": "warn",
        "not_started": "warn",
        "missing": "warn",
        "sample_only": "mid",
        "high": "warn",
        "medium": "mid",
        "low": "ok",
        "waiting_user": "good",
        "hold": "mid",
        "pending": "mid",
        "unassessed": "warn",
        "below_target": "warn",
        "meets_target": "ok",
    }
    cls = cls_map.get(val, "mid")
    return f'<span class="badge {cls}">{esc(val)}</span>'


def progress_link(ref: dict, runs_dir: Path) -> str:
    label = esc(ref["label"])
    if "url" in ref:
        url = ref["url"]
    else:
        path = runs_dir / ref["run"] if "run" in ref else REPO_ROOT / ref["repo"]
        if not path.is_file():
            return f'<span class="muted">{label}（この端末にありません）</span>'
        url = path.resolve().as_uri()
        if ref.get("fragment"):
            url += "#" + quote(ref["fragment"])
    if url.startswith("codex://"):
        return f'<a href="{esc(url)}">{label}</a>'
    return f'<a href="{esc(url)}" target="_blank" rel="noopener">{label}</a>'


def progress_html(progress: dict, runs_dir: Path) -> str:
    tracks = progress["tracks"]
    decisions = []
    cards = []
    related = []
    histories = []
    entries = []
    statuses = set()
    for track in tracks:
        key = esc(track["id"])
        title = esc(track["title"])
        track_cards = []
        history = []
        for target in track["targets"]:
            target_id = esc(target["id"])
            name = esc(target["title"])
            latest = target["history"][-1]
            status = latest["status"]
            statuses.add(status)
            badge = f'<span class="progress-status {esc(status)}">{esc(PROGRESS_STATUS[status])}</span>'
            link = f'<a href="#target-{target_id}" data-show-target>{name}</a>'
            history_link = f'<a href="#history-{key}" data-show-history="{key}">履歴</a>'
            list_link = f'<a href="#results" data-show-track="{key}">一覧</a>'
            owner = progress_link(target["owner"], runs_dir)
            supervisor = progress_link(target["supervisor"], runs_dir)
            evidence = "".join(f"<li>{progress_link(ref, runs_dir)}</li>" for ref in latest["links"])
            summary = esc(latest["summary"])
            headline = esc(latest.get("headline", latest["summary"]))
            next_move = esc(latest["next"])
            track_cards.append(
                f'<div class="current-target"><div class="current-name">{link}{badge}</div>'
                f'<p>{headline}</p><p class="next-move"><strong>次の一手</strong> {next_move}</p>'
                f'<div class="target-links">{owner} {history_link} {list_link}</div></div>'
            )
            history.extend((event, name) for event in reversed(target["history"]))
            axes = "".join(
                f"<div><dt>{label}</dt><dd>{esc(latest[axis])}</dd></div>"
                for axis, label in PROGRESS_AXES.items()
            )
            places = "".join(f"<li>{progress_link(ref, runs_dir)}</li>" for ref in target.get("places", []))
            if places:
                places = f'<ul class="ref-links" aria-label="対象ごとの比較">{places}</ul>'
            entries.append(
                f'<article class="result" id="target-{target_id}" tabindex="-1" data-track="{key}" '
                f'data-status="{esc(status)}"><div class="result-head">'
                f'<div><div class="muted">{title} · <time>{esc(latest["date"])}</time> · {esc(latest["version"])}</div>'
                f'<h3>{name}</h3></div>{badge}</div><p>{summary}</p>'
                f'<dl class="progress-axes">{axes}</dl><p><strong>次の一手</strong> {next_move}</p>'
                f'{places}<ul class="ref-links" aria-label="成果物と監修返信">{evidence}</ul>'
                f'<div class="target-links">{owner} <a href="{esc(target["supervisor"]["url"])}" target="_blank" '
                f'rel="noopener" title="{esc(target["supervisor"]["label"])}">Web監修先</a> {history_link}</div></article>'
            )
            if status == "waiting-user":
                comparison = progress_link(latest["links"][0], runs_dir)
                decisions.append(f'<li><strong>{link}</strong><p>{esc(latest["decision"])}</p>{comparison}</li>')

        if track.get("related"):
            related.extend(track_cards)
        else:
            cards.append(f'<article class="current-card"><h3>{title}</h3>{"".join(track_cards)}</article>')
        events = []
        for event, name in sorted(history, key=lambda row: row[0]["date"], reverse=True):
            refs = "".join(f"<li>{progress_link(ref, runs_dir)}</li>" for ref in event["links"])
            events.append(
                f'<li class="milestone"><time>{esc(event["date"])}</time>'
                f'<div><span class="muted">{name} · {esc(event["version"])}</span>'
                f'<h4>{esc(event["kind"])}</h4><p>{esc(event["summary"])}</p>'
                f'<ul class="ref-links">{refs}</ul></div></li>'
            )
        start = min(event["date"] for event, _ in history)
        end = max(event["date"] for event, _ in history)
        histories.append(
            f'<article class="history-track" id="history-{key}" data-history-track="{key}">'
            f'<h3>{title}</h3><p class="muted">収録 {esc(start)}〜{esc(end)}（JST）。'
            f'{esc(track["coverage"])}</p><ol>{"".join(events)}</ol></article>'
        )

    track_options = "".join(f'<option value="{esc(t["id"])}">{esc(t["title"])}</option>' for t in tracks)
    status_options = "".join(f'<option value="{key}">{label}</option>' for key, label in PROGRESS_STATUS.items() if key in statuses)
    decision_items = f'<ul>{"".join(decisions)}</ul>' if decisions else "<p>現在の判断待ちはありません。</p>"
    related_html = f'<aside class="related"><h3>本編の関連工程</h3>{"".join(related)}</aside>' if related else ""
    return f"""
  <section class="decisions" id="decisions" aria-labelledby="decision-title">
    <h2 id="decision-title">本人の判断待ち</h2>{decision_items}
  </section>
  <section aria-labelledby="current">
    <h2 id="current">現在地</h2>
    <div class="current-grid">{"".join(cards)}</div>
    {related_html}
  </section>
  <section aria-labelledby="history">
    <h2 id="history">累積履歴</h2>
    <div class="controls"><label for="history-filter">系統</label>
      <select id="history-filter"><option value="all">すべて</option>{track_options}</select>
    </div>
    {"".join(histories)}
  </section>
  <section aria-labelledby="results">
    <h2 id="results">成果物一覧</h2>
    <div class="controls">
      <label for="result-track">系統</label>
      <select id="result-track"><option value="all">すべて</option>{track_options}</select>
      <label for="result-status">進行状態</label>
      <select id="result-status"><option value="all">すべて</option>{status_options}</select>
      <label for="result-query">検索</label>
      <input id="result-query" type="search" placeholder="対象・版・成果物">
      <output id="result-count" aria-live="polite"></output>
    </div>
    <p id="no-results" hidden>条件に一致する成果物はありません。</p>
    {"".join(entries)}
  </section>
"""


def build_html(data: dict, reviews: list[dict], runs_dir: Path = DEFAULT_RUNS_DIR) -> str:
    progress = data.get("workHub")
    progress_sections = progress_html(progress, runs_dir) if progress else ""
    source_page = (
        f'<a href="{esc(progress["supervisionPage"])}" target="_blank" rel="noopener">監修記録の入口</a>'
        if progress else ""
    )

    biome_rows = ""
    for b in data.get("biomes", []):
        parts = b.get("parts", {})
        parts_cells = ""
        for cat in REQUIRED_PART_CATS:
            cobj = parts.get(cat, {})
            st = cobj.get("status", "?")
            del_tag = ' <span class="badge warn">要委任</span>' if cobj.get("delegateRecommended") else ""
            missing_list = "".join(f"<li>不足: {esc(x)}</li>" for x in cobj.get("missing", []))
            missing_ul = f'<ul class="mini-list">{missing_list}</ul>' if missing_list else ""
            existing_count = len(cobj.get("existing", []))
            qs = quality_status(cobj)
            gap = (cobj.get("quality") or {}).get("targetGap") or ""
            gap_div = f"<div class='muted'>{esc(gap)}</div>" if gap else ""
            parts_cells += (
                f"<td>{status_badge(st)}{del_tag} {status_badge(qs)}"
                f"<div class='muted'>既存 {existing_count}件・{esc(QUALITY_LABELS.get(qs, qs))}</div>"
                f"{gap_div}{missing_ul}</td>"
            )

        ideal = b.get("idealTarget", {})
        ideal_url = to_file_url(ideal.get("path", ""))
        ideal_link = f'<a href="{esc(ideal_url)}" target="_blank">理想図を開く</a>' if ideal_url else "—"

        rev = b.get("latestReview", {})
        rev_url = to_file_url(rev.get("path", ""))
        img_url = to_file_url(rev.get("image", ""))
        thumb_html = (
            f'<img class="mini zoomable" src="{esc(img_url)}" data-caption="{esc(b.get("nameJa"))} — {esc(rev.get("note", ""))}">'
            if img_url and Path(rev.get("image", "")).exists()
            else ""
        )
        rev_link = f'<a href="{esc(rev_url)}" target="_blank">報告ページ</a>' if rev_url else "—"

        nm = b.get("nextMove", {})
        pkt = nm.get("packetPath", "")
        pkt_link = f'<div style="margin-top:4px;"><a href="{esc(to_file_url(pkt))}" target="_blank">Mission Packet を開く</a></div>' if pkt else ""
        biome_rows += (
            f"<tr>"
            f"<td><strong>{esc(b.get('nameJa'))}</strong><div class='muted'><code>{esc(b.get('id'))}</code> / {esc(b.get('stageSection'))}</div>"
            f"<div class='muted'><a href='{esc(to_file_url(b.get('specPath', '')))}' target='_blank'>{esc(b.get('specPath'))}</a></div></td>"
            f"<td>単独: {status_badge(b.get('standaloneStatus', '?'))}<br>本編: {status_badge(b.get('diveIntegrationStatus', '?'))}</td>"
            f"<td>{status_badge(ideal.get('status', '?'))}<br>{ideal_link}<div class='muted'>{esc(ideal.get('note', ''))}</div></td>"
            f"{parts_cells}"
            f"<td>{thumb_html}<div style='margin-top:4px;'>{rev_link}</div><div class='muted'>{esc(rev.get('date', ''))}</div></td>"
            f"<td><span class='tag'>{esc(nm.get('actor'))} / {esc(nm.get('actionType'))}</span><div>{esc(nm.get('summary'))}</div>{pkt_link}</td>"
            f"</tr>"
        )

    backlog_items = []
    for item in data.get("residualBacklog", []):
        entry = dict(item)
        if entry.get("packetPath"):
            entry["packetUrl"] = to_file_url(entry["packetPath"])
        backlog_items.append(entry)
    shared_json = json.dumps(data.get("sharedComponents", []), ensure_ascii=False)
    backlog_json = json.dumps(backlog_items, ensure_ascii=False)

    review_rows = ""
    for rv in reviews:
        tri = f"{rv['triangles']:,}" if isinstance(rv.get("triangles"), int) else "—"
        ms = f"{rv['buildMs']} ms" if rv.get("buildMs") is not None else "—"
        link = f'<a href="{esc(rv["indexUrl"])}" target="_blank">index.html</a>' if rv.get("indexUrl") else "未生成"
        parts_ok = status_badge("ready" if rv["hasPartsReadiness"] else "partial")
        res_ok = status_badge("ready" if rv["hasResidualTasks"] else "partial")
        r0_ok = status_badge("ready" if rv.get("round0") else "partial")
        quant = {"close": "近い", "partial": "一部の差", "far": "遠い", "not_comparable": "比較不能"}.get(rv.get("verdict") or "", "未算出")
        quant += f" (細部 {rv['detailAfter']} / 色調 {rv['gapAfter']})" if rv.get("detailAfter") is not None else (
            f" (色調 {rv['gapAfter']}・旧版)" if rv.get("gapAfter") is not None else "")
        quant += " ／既存品比: " + {"not_below": "下回らない", "below": "下回る", "todo": "未判定"}.get(rv.get("baseline") or "", "未作成")
        review_rows += (
            f"<tr><td><code>{esc(rv['folder'])}</code></td><td>{esc(rv['packageId'])}</td>"
            f"<td>{rv['rounds']} 巡 / {status_badge(rv['stopReason'])}</td>"
            f"<td>{tri} / {ms}</td><td>{rv['gapsCount']}件</td>"
            f"<td>部品:{parts_ok} 残課題:{res_ok} Round0:{r0_ok}</td><td>{esc(quant)}</td><td>{link}</td></tr>"
        )

    return f"""<!doctype html>
<html lang="ja">
<head>
<meta charset="utf-8">
<meta name="viewport" content="width=device-width, initial-scale=1">
<title>VastCore 進捗 | Work Hub</title>
<style>
  :root {{
    --bg: #121613; --panel: #1b201c; --ink: #edf1ea; --muted: #a4b09f; --line: #2f3830; --accent: #6da86f;
    font: 14px/1.6 system-ui, "Segoe UI", "Yu Gothic", sans-serif;
  }}
  * {{ box-sizing: border-box; }}
  body {{ margin: 0; background: var(--bg); color: var(--ink); }}
  .wrap {{ width: min(1360px, calc(100% - 40px)); margin-inline: auto; padding: 24px 0 64px; }}
  h1, h2, h3 {{ margin: 0 0 10px; }}
  h2 {{ margin-top: 32px; padding-bottom: 6px; border-bottom: 1px solid var(--line); font-size: 1.25rem; }}
  a {{ color: #9cd49e; }}
  a:hover {{ color: #d1ecd2; }}
  :focus-visible {{ outline: 2px solid #eec77b; outline-offset: 4px; }}
  :target {{ scroll-margin-top: 16px; }}
  [hidden] {{ display: none !important; }}
  code {{ background: #262d26; padding: 1px 5px; border-radius: 3px; font-size: .82rem; }}
  .muted {{ color: var(--muted); font-size: .84rem; }}
  .top-bar {{ display: flex; flex-wrap: wrap; align-items: center; justify-content: space-between; gap: 10px 24px; border-bottom: 1px solid var(--line); padding-bottom: 16px; }}
  .top-bar h1 {{ margin: 0; font-size: clamp(1.8rem, 3vw, 2.5rem); letter-spacing: -.035em; }}
  .nav-pills {{ display: flex; flex-wrap: wrap; gap: 8px; }}
  .nav-pills a {{ background: var(--panel); border: 1px solid var(--line); border-radius: 6px; padding: 6px 12px; text-decoration: none; font-weight: 600; }}
  .decisions {{ background: #262218; border: 1px solid #5c4b2e; border-left: 4px solid #e8b867; border-radius: 6px; padding: 11px 16px 13px; margin-top: 16px; }}
  .decisions h2 {{ color: #f4cd8d; border: 0; margin: 0 0 6px; padding: 0; font-size: 1rem; }}
  .decisions ul {{ display: grid; grid-template-columns: repeat(2, minmax(0, 1fr)); gap: 10px 24px; list-style: none; margin: 0; padding: 0; }}
  .decisions p {{ margin: 2px 0; }}
  .current-grid {{ display: grid; grid-template-columns: repeat(4, minmax(0, 1fr)); gap: 12px; }}
  .current-card, .result {{ background: var(--panel); border: 1px solid var(--line); border-radius: 8px; padding: 14px; }}
  .current-card > h3 {{ color: #f0f4ed; border-bottom: 1px solid var(--line); padding-bottom: 7px; }}
  .current-name, .target-links, .result-head {{ display: flex; flex-wrap: wrap; align-items: baseline; gap: 5px 12px; }}
  .current-name a {{ font-weight: 650; }}
  .current-target p {{ margin: 6px 0; }}
  .current-target + .current-target {{ margin-top: 12px; border-top: 1px solid var(--line); padding-top: 10px; }}
  .next-move {{ color: var(--muted); }}
  .target-links {{ font-size: .85rem; }}
  .progress-status {{ display: inline-block; border-radius: 4px; padding: 1px 7px; font-size: .78rem; background: #2b3731; color: #d2e9d9; }}
  .progress-status.waiting-user {{ background: #4a391e; color: #ffdc9b; }}
  .progress-status.hold {{ background: #3b333f; color: #ecdcf2; }}
  .progress-status.testing {{ background: #243c4c; color: #cfeaff; }}
  .related {{ margin-top: 12px; border-left: 2px solid var(--line); padding: 4px 14px; }}
  .related h3 {{ font-size: .85rem; color: var(--muted); margin: 0 0 4px; }}
  .history-track {{ margin-top: 20px; }}
  .history-track > p {{ margin: 0 0 6px; }}
  .history-track ol {{ list-style: none; margin: 0; padding: 0; }}
  .milestone {{ display: grid; grid-template-columns: 8em minmax(0, 1fr); gap: 3px 12px; padding: 9px 0; border-bottom: 1px solid var(--line); }}
  .milestone time {{ font-variant-numeric: tabular-nums; color: var(--muted); }}
  .milestone h4, .milestone p, .result h3 {{ margin: 1px 0 3px; }}
  .ref-links {{ display: flex; flex-wrap: wrap; gap: 2px 14px; list-style: none; padding: 0; margin: 6px 0; }}
  .result {{ margin: 10px 0; }}
  .result:target {{ border-color: var(--accent); }}
  .result-head {{ justify-content: space-between; }}
  .result p {{ margin: 7px 0; }}
  .progress-axes {{ display: grid; grid-template-columns: repeat(4, minmax(0, 1fr)); gap: 6px; margin: 8px 0; }}
  .progress-axes div {{ background: var(--bg); padding: 5px 8px; border-radius: 4px; }}
  .progress-axes dt {{ color: var(--muted); font-size: .8rem; }}
  .progress-axes dd {{ margin: 0; }}
  #result-query {{ max-width: 100%; }}
  @media (max-width: 1060px) {{
    .current-grid, .progress-axes {{ grid-template-columns: repeat(2, minmax(0, 1fr)); }}
  }}
  @media (max-width: 580px) {{
    .wrap {{ width: calc(100% - 24px); }}
    .current-grid, .decisions ul, .milestone {{ grid-template-columns: 1fr; }}
  }}
  .tag {{ display: inline-block; background: #2a342a; color: #cde6ce; padding: 2px 7px; border-radius: 4px; font-size: .76rem; white-space: nowrap; }}
  .badge {{ display: inline-block; padding: 1px 7px; border-radius: 999px; font-size: .74rem; font-weight: 700; white-space: nowrap; }}
  .badge.ok {{ background: #23532c; color: #c7f7ce; }}
  .badge.good {{ background: #24486b; color: #cce6ff; }}
  .badge.mid {{ background: #5a481e; color: #ffe7a8; }}
  .badge.warn {{ background: #5e2929; color: #ffcccc; }}
  .table-wrap {{ overflow-x: auto; }}
  table {{ width: 100%; border-collapse: collapse; background: var(--panel); border: 1px solid var(--line); font-size: .85rem; }}
  th, td {{ padding: 8px 10px; border-bottom: 1px solid var(--line); text-align: left; vertical-align: top; }}
  th {{ background: #232a23; position: sticky; top: 0; }}
  .mini-list {{ margin: 4px 0 0; padding-left: 16px; font-size: .8rem; color: #f6c2c2; }}
  .mini {{ width: 170px; max-width: 100%; border-radius: 4px; display: block; cursor: zoom-in; }}
  .controls {{ display: flex; flex-wrap: wrap; gap: 8px; margin: 10px 0 12px; align-items: center; }}
  .controls select, .controls input {{ background: var(--panel); color: var(--ink); border: 1px solid var(--line); border-radius: 6px; padding: 6px 10px; font: inherit; }}
  .lightbox {{ position: fixed; inset: 0; background: rgba(6,8,6,.92); display: none; flex-direction: column; align-items: center; justify-content: center; z-index: 999; padding: 20px; }}
  .lightbox.open {{ display: flex; }}
  .lb-img {{ max-width: 94vw; max-height: 82vh; border-radius: 6px; }}
  .lb-bar {{ display: flex; gap: 10px; align-items: center; margin-top: 10px; color: #dfe6da; }}
  .lb-btn {{ background: #2a322a; color: #fff; border: 1px solid #485447; border-radius: 6px; padding: 5px 12px; cursor: pointer; }}
</style>
</head>
<body>
<main class="wrap">
  <header class="top-bar">
    <h1>VastCore 進捗</h1>
    <nav class="nav-pills" aria-label="Work Hub">
      {'<a href="#current">現在地</a><a href="#history">累積履歴</a><a href="#results">成果物一覧</a>' if progress else ''}
      <a href="#biomes">バイオーム</a>
      <a href="#parts">部品台帳</a>
      <a href="#backlog">残作業</a>
      <a href="#reviews">比較ページ</a>
      <a href="{esc(PROPS_INVENTORY_URL)}" target="_blank" rel="noopener">全Props</a>
    </nav>
  </header>

  {progress_sections}

  <h2 id="biomes">バイオーム・環境パッケージの進捗</h2>
  <div class="table-wrap">
    <table>
      <thead>
        <tr>
          <th>環境 / 工程 / 仕様</th>
          <th>単独 vs ダイブ本編</th>
          <th>完成想定図（理想図）</th>
          <th>オブジェクト</th>
          <th>テクスチャ</th>
          <th>シェーダー</th>
          <th>最新報告ページ</th>
          <th>次の一手（担当・種別）</th>
        </tr>
      </thead>
      <tbody>{biome_rows}</tbody>
    </table>
  </div>

  <h2 id="parts">共有部品・資産台帳</h2>
  <div class="controls">
    <select id="scCat">
      <option value="all">全カテゴリ</option>
      <option value="object">object</option>
      <option value="texture">texture</option>
      <option value="shader">shader</option>
      <option value="generator">generator</option>
    </select>
    <select id="scScope">
      <option value="all">全スコープ</option>
      <option value="main_dive">本編統合済み (main_dive)</option>
      <option value="both">共通利用可 (both)</option>
      <option value="sample_only">サンプル専用・要注意 (sample_only)</option>
    </select>
    <input id="scQuery" type="search" placeholder="名前・パス・用途で検索...">
  </div>
  <div class="table-wrap">
    <table>
      <thead><tr><th>ID / 名称</th><th>種別</th><th>スコープ</th><th>実行時呼出</th><th>品質（想定図との差・LOD・LOD0）</th><th>パス</th><th>出所・ライセンス</th><th>備考</th></tr></thead>
      <tbody id="sharedBody"></tbody>
    </table>
  </div>

  <h2 id="backlog">残作業</h2>
  <div class="controls">
    <select id="blOwner">
      <option value="all">全担当</option>
      <option value="assistant">assistant</option>
      <option value="delegate">delegate (委任推奨)</option>
      <option value="user">user (本人)</option>
    </select>
    <select id="blStatus">
      <option value="all">全状態</option>
      <option value="in_progress">in_progress</option>
      <option value="pending">pending</option>
      <option value="waiting_user">waiting_user</option>
      <option value="hold">hold</option>
    </select>
  </div>
  <div class="table-wrap">
    <table>
      <thead><tr><th>ID / 領域</th><th>優先 / 状態 / 担当</th><th>目的・効果</th><th>要件・完了条件</th><th>現在地</th><th>次の一手</th></tr></thead>
      <tbody id="backlogBody"></tbody>
    </table>
  </div>

  <h2 id="reviews">環境パッケージの比較と検査記録</h2>
  <div class="table-wrap">
    <table>
      <thead><tr><th>フォルダ</th><th>packageId</th><th>巡 / 状態</th><th>三角形 / 構築時間</th><th>残差</th><th>新ゲート対応</th><th>想定図との差（自動算出）／既存品との並べ比べ</th><th>ページ</th></tr></thead>
      <tbody>{review_rows or '<tr><td colspan="8" class="muted">package-review.json が見つかりませんでした</td></tr>'}</tbody>
    </table>
  </div>

  <footer class="target-links">
    <a href="{esc(to_file_url('docs/runtime-state.md'))}" target="_blank" rel="noopener">本編の現在地</a>
    <a href="{esc(to_file_url('docs/02_design/environment-readiness.json'))}" target="_blank" rel="noopener">環境台帳</a>
    {source_page}
  </footer>
</main>

<div class="lightbox" id="lightbox">
  <img class="lb-img" id="lbImg" src="" alt="">
  <div class="lb-bar"><span id="lbCaption"></span><button type="button" class="lb-btn" id="lbClose">閉じる (Esc)</button></div>
</div>

<script>
const SHARED = {shared_json};
const BACKLOG = {backlog_json};
function esc(s) {{ return String(s ?? '').replace(/[&<>"']/g, c => ({{'&':'&amp;','<':'&lt;','>':'&gt;','"':'&quot;',"'":'&#39;'}}[c])); }}
function badge(v) {{
  const m = {{main_dive:'ok',both:'good',sample_only:'mid',high:'warn',medium:'mid',low:'ok',in_progress:'good',waiting_user:'good',pending:'mid',hold:'mid',unassessed:'warn',below_target:'warn',meets_target:'ok'}};
  return `<span class="badge ${{m[v]||'mid'}}">${{esc(v)}}</span>`;
}}
const QUALITY_LABEL = {{unassessed:'品質未評価', below_target:'基準未達', meets_target:'基準到達'}};
function qualityCell(x) {{
  const q = x.quality || {{}};
  const st = q.status || 'unassessed';
  const facts = [`LOD: ${{esc(q.lod || 'unknown')}}`];
  if (q.lod0Triangles) facts.push(`LOD0 ${{Number(q.lod0Triangles).toLocaleString()}} 三角形`);
  if (q.licenseRecorded === false) facts.push('許可の記録なし');
  return `${{badge(st)}} ${{esc(QUALITY_LABEL[st] || st)}}<div class="muted">${{facts.join('・')}}</div>` +
    (q.targetGap ? `<div class="muted">${{esc(q.targetGap)}}</div>` : '');
}}

function renderShared() {{
  const cat = document.getElementById('scCat').value;
  const scope = document.getElementById('scScope').value;
  const q = document.getElementById('scQuery').value.trim().toLowerCase();
  const rows = SHARED.filter(x =>
    (cat === 'all' || x.category === cat) &&
    (scope === 'all' || x.scope === scope) &&
    (!q || `${{x.id}} ${{x.nameJa}} ${{x.path}} ${{x.notes}}`.toLowerCase().includes(q))
  ).map(x => `<tr>
    <td><strong>${{esc(x.nameJa)}}</strong><div class="muted"><code>${{esc(x.id)}}</code></div></td>
    <td><span class="tag">${{esc(x.category)}}</span></td>
    <td>${{badge(x.scope)}}</td>
    <td>${{x.runtimeCallable ? badge('main_dive').replace('main_dive','Yes') : badge('sample_only').replace('sample_only','Editorのみ')}}</td>
    <td style="min-width:190px">${{qualityCell(x)}}</td>
    <td><code>${{esc(x.path)}}</code></td>
    <td class="muted">${{esc(x.license)}}</td>
    <td class="muted">${{esc(x.notes)}}</td>
  </tr>`).join('');
  document.getElementById('sharedBody').innerHTML = rows || '<tr><td colspan="8" class="muted">該当なし</td></tr>';
}}

function renderBacklog() {{
  const owner = document.getElementById('blOwner').value;
  const status = document.getElementById('blStatus').value;
  const rows = BACKLOG.filter(x =>
    (owner === 'all' || x.owner === owner) &&
    (status === 'all' || x.status === status)
  ).map(x => `<tr>
    <td><code>${{esc(x.id)}}</code><br><strong>${{esc(x.area)}}</strong></td>
    <td>${{badge(x.priority)}} ${{badge(x.status)}}<div style="margin-top:4px;"><span class="tag">担当: ${{esc(x.owner)}}</span></div></td>
    <td><strong>目的:</strong> ${{esc(x.purpose)}}<br><span class="muted"><strong>効果:</strong> ${{esc(x.effect)}}</span></td>
    <td class="muted">${{esc(x.requirements)}}</td>
    <td class="muted">${{esc(x.currentState)}}</td>
    <td><div style="margin-bottom:4px;">${{esc(x.nextMove)}}</div>${{x.packetUrl ? `<a href="${{esc(x.packetUrl)}}" target="_blank">Mission Packet を開く</a>` : ''}}</td>
  </tr>`).join('');
  document.getElementById('backlogBody').innerHTML = rows || '<tr><td colspan="6" class="muted">該当なし</td></tr>';
}}

['scCat','scScope','scQuery'].forEach(id => document.getElementById(id).addEventListener('input', renderShared));
['blOwner','blStatus'].forEach(id => document.getElementById(id).addEventListener('input', renderBacklog));
renderShared();
renderBacklog();

const historyFilter = document.getElementById('history-filter');
if (historyFilter) {{
  const historyTracks = document.querySelectorAll('[data-history-track]');
  const resultTrack = document.getElementById('result-track');
  const resultStatus = document.getElementById('result-status');
  const resultQuery = document.getElementById('result-query');
  const entries = [...document.querySelectorAll('.result[data-track]')];

  function filterHistory() {{
    for (const item of historyTracks) {{
      item.hidden = historyFilter.value !== 'all' && item.dataset.historyTrack !== historyFilter.value;
    }}
  }}

  function filterResults() {{
    const query = resultQuery.value.trim().toLowerCase();
    let visible = 0;
    for (const entry of entries) {{
      const matchesTrack = resultTrack.value === 'all' || entry.dataset.track === resultTrack.value;
      const matchesStatus = resultStatus.value === 'all' || entry.dataset.status === resultStatus.value;
      entry.hidden = !(matchesTrack && matchesStatus && entry.textContent.toLowerCase().includes(query));
      if (!entry.hidden) visible++;
    }}
    document.getElementById('result-count').textContent = visible + '件';
    document.getElementById('no-results').hidden = visible !== 0;
  }}

  function showResults(track) {{
    resultTrack.value = track;
    resultStatus.value = 'all';
    resultQuery.value = '';
    filterResults();
  }}

  historyFilter.addEventListener('input', filterHistory);
  [resultTrack, resultStatus, resultQuery].forEach(control => control.addEventListener('input', filterResults));
  document.querySelectorAll('[data-show-history]').forEach(link => link.addEventListener('click', () => {{
    historyFilter.value = link.dataset.showHistory;
    filterHistory();
  }}));
  document.querySelectorAll('[data-show-track]').forEach(link => link.addEventListener('click', () => {{
    showResults(link.dataset.showTrack);
  }}));
  document.querySelectorAll('[data-show-target]').forEach(link => link.addEventListener('click', () => {{
    const entry = document.getElementById(link.hash.slice(1));
    if (entry.hidden) showResults(entry.dataset.track);
  }}));

  function revealHash() {{
    const item = document.getElementById(location.hash.slice(1));
    if (item?.hidden && item.dataset.historyTrack) {{
      historyFilter.value = item.dataset.historyTrack;
      filterHistory();
    }}
    if (item?.hidden && item.dataset.track) showResults(item.dataset.track);
  }}

  window.addEventListener('hashchange', revealHash);
  filterHistory();
  filterResults();
  revealHash();
}}

const lb = document.getElementById('lightbox');
document.querySelectorAll('img.zoomable').forEach(img => {{
  img.onclick = () => {{
    document.getElementById('lbImg').src = img.src;
    document.getElementById('lbCaption').textContent = img.dataset.caption || '';
    lb.classList.add('open');
  }};
}});
document.getElementById('lbClose').onclick = () => lb.classList.remove('open');
lb.addEventListener('click', e => {{ if (e.target === lb) lb.classList.remove('open'); }});
document.addEventListener('keydown', e => {{ if (e.key === 'Escape') lb.classList.remove('open'); }});
</script>
</body>
</html>
"""


def main() -> int:
    parser = argparse.ArgumentParser(description="VastCore environment readiness hub CLI & HTML generator.")
    parser.add_argument("--readiness", type=Path, default=DEFAULT_READINESS)
    parser.add_argument("--out", type=Path, default=DEFAULT_OUT)
    parser.add_argument("--runs-dir", type=Path, default=DEFAULT_RUNS_DIR)
    parser.add_argument("--summary", action="store_true", help="Print CLI summary for session start")
    parser.add_argument("--check", action="store_true", help="Validate environment-readiness.json")
    args = parser.parse_args()

    # Redirected output on a cp932 Windows console cannot encode '—' and similar; always write UTF-8.
    for stream in (sys.stdout, sys.stderr):
        if hasattr(stream, "reconfigure"):
            stream.reconfigure(encoding="utf-8", errors="replace")

    data = load_readiness(args.readiness)
    if args.check:
        errs = validate_readiness(data)
        if errs:
            for e in errs:
                print(f"ERROR: {e}", file=sys.stderr)
            return 1
        print(f"Readiness check OK: {len(data.get('biomes', []))} biomes, {len(data.get('sharedComponents', []))} sharedComponents, {len(data.get('residualBacklog', []))} backlog items")
        if not args.summary:
            return 0

    if args.summary:
        print_summary(data)
        return 0

    current_dirs = [Path(sc["reviewDir"]) for sc in data.get("sharedComponents", []) if sc.get("reviewDir")]
    reviews = scan_review_dirs(args.runs_dir, current_dirs)
    args.out.parent.mkdir(parents=True, exist_ok=True)
    args.out.write_text(build_html(data, reviews, args.runs_dir), encoding="utf-8")
    print(f"Wrote {args.out} ({args.out.stat().st_size} bytes)")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
