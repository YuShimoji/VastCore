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
    "in-progress": "進行中",
    "testing": "実測待ち",
    "verified": "技術検収通過",
    "received": "監修受領済み",
    "hold": "採否保留",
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
                for media in event.get("media", []):
                    if not media.get("label") or not any(media.get(k) for k in ("run", "repo", "url")):
                        errors.append(f"workHub '{target_id}' media item needs label and run/repo/url")
                    if media.get("kind") is not None and media.get("kind") not in ("image", "video"):
                        errors.append(f"workHub '{target_id}' media kind invalid: {media.get('kind')}")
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


def scan_review_dirs(runs_dir: Path, current_dirs: list[Path], decisions=None) -> list[dict]:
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
        if decisions and manifest in decisions:
            m["stopReason"] = decisions[manifest]["next"]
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


def resolve_ref_url(ref: dict, runs_dir: Path) -> tuple[str, bool]:
    if "url" in ref:
        return ref["url"], True
    path = runs_dir / ref["run"] if "run" in ref else REPO_ROOT / ref["repo"]
    if not path.is_file():
        return "", False
    url = path.resolve().as_uri()
    if ref.get("fragment"):
        url += "#" + quote(ref["fragment"])
    return url, True


def progress_link(ref: dict, runs_dir: Path) -> str:
    label = esc(ref["label"])
    url, ok = resolve_ref_url(ref, runs_dir)
    if not ok:
        return f'<span class="muted">{label}（この端末にありません）</span>'
    if url.startswith("codex://"):
        return f'<a href="{esc(url)}">{label}</a>'
    return f'<a href="{esc(url)}" target="_blank" rel="noopener">{label}</a>'


def collect_target_media(target: dict, limit: int = 6) -> list[dict]:
    """Gather up to `limit` unique media entries for a target, newest milestone first."""
    seen: set[str] = set()
    items: list[dict] = []
    for ev in reversed(target["history"]):
        for m in ev.get("media", []):
            key = m.get("run") or m.get("repo") or m.get("url") or ""
            if key and key not in seen:
                seen.add(key)
                items.append(m)
                if len(items) >= limit:
                    return items
    return items


def render_media_gallery(media_list: list[dict], runs_dir: Path, group_id: str, extra_class: str = "") -> tuple[str, int]:
    """Render clickable screenshot thumbnails (or fallback/video tiles) and return (html, existing_image_count)."""
    if not media_list:
        return "", 0
    figs: list[str] = []
    img_count = 0
    for m in media_list:
        label = esc(m["label"])
        url, ok = resolve_ref_url(m, runs_dir)
        kind = m.get("kind") or "image"
        if not ok:
            figs.append(f'<div class="shot shot-missing"><span class="muted">{label}<br>（この端末に未配置）</span></div>')
            continue
        if kind == "video":
            figs.append(
                f'<div class="shot shot-video"><a href="{esc(url)}" target="_blank" rel="noopener">'
                f'<span class="video-pill">▶ 動画</span><span>{label}</span></a></div>'
            )
            continue
        img_count += 1
        figs.append(
            f'<figure class="shot"><img class="zoomable" loading="lazy" src="{esc(url)}" '
            f'data-group="{esc(group_id)}" data-caption="{label}" alt="{label}">'
            f'<figcaption>{label}</figcaption></figure>'
        )
    cls = f'shot-grid {extra_class}'.strip()
    return f'<div class="{cls}">{"".join(figs)}</div>', img_count


def render_timeline_items(rows: list[tuple[dict, str, str, str, str]], runs_dir: Path, group_prefix: str, show_track: bool = True) -> str:
    items: list[str] = []
    for idx, (event, track_id, track_title, target_id, target_name) in enumerate(rows):
        refs = "".join(f"<li>{progress_link(ref, runs_dir)}</li>" for ref in event["links"])
        gallery_html, _ = render_media_gallery(
            event.get("media", []),
            runs_dir,
            f"{group_prefix}-{idx}",
            extra_class="shot-grid-log",
        )
        track_badge = f'<span class="track-pill">{esc(track_title)}</span> ' if show_track else ""
        items.append(
            f'<li class="milestone" data-log-track="{esc(track_id)}">'
            f'<div class="ms-date"><time>{esc(event["date"])}</time>'
            f'<div class="muted">{esc(event["version"])}</div></div>'
            f'<div class="ms-body">'
            f'<div class="ms-head">{track_badge}<a class="ms-target" href="#target-{esc(target_id)}" data-show-target>{esc(target_name)}</a>'
            f'<span class="ms-kind">{esc(event["kind"])}</span></div>'
            f'<p>{esc(event["summary"])}</p>'
            f'{gallery_html}'
            f'<ul class="ref-links">{refs}</ul>'
            f'</div></li>'
        )
    return "".join(items)


def render_target_card(
    target: dict,
    track: dict,
    runs_dir: Path,
    id_attr: str,
    group_prefix: str,
    show_line_jump: bool,
) -> str:
    key = track["id"]
    title = track["title"]
    target_id = target["id"]
    name = target["title"]
    latest = target["history"][-1]
    status = latest["status"]
    badge = f'<span class="progress-status {esc(status)}">{esc(PROGRESS_STATUS[status])}</span>'
    evidence = "".join(f"<li>{progress_link(ref, runs_dir)}</li>" for ref in latest["links"])
    axes = "".join(
        f"<div><dt>{label}</dt><dd>{esc(latest[axis])}</dd></div>"
        for axis, label in PROGRESS_AXES.items()
    )
    places = "".join(f"<li>{progress_link(ref, runs_dir)}</li>" for ref in target.get("places", []))
    if places:
        places = f'<div class="sub-block"><span class="sub-label">個別比較ページ</span><ul class="ref-links">{places}</ul></div>'

    media_items = collect_target_media(target, limit=6)
    gallery_html, _ = render_media_gallery(media_items, runs_dir, f"{group_prefix}-{target_id}")

    meta_links: list[str] = []
    if target.get("owner"):
        meta_links.append(progress_link(target["owner"], runs_dir))
    if target.get("supervisor"):
        meta_links.append(f'<a href="{esc(target["supervisor"]["url"])}" target="_blank" rel="noopener" title="{esc(target["supervisor"]["label"])}">Web監修先</a>')
    if show_line_jump:
        meta_links.append(f'<button type="button" class="link-btn" data-open-line="{esc(key)}">制作ライン「{esc(title)}」を開く</button>')
    meta_links.append(f'<button type="button" class="link-btn" data-jump-line-log="{esc(key)}">個別時系列ログリンク</button>')

    id_part = f'id="{esc(id_attr)}" ' if id_attr else ""
    return (
        f'<article class="result" {id_part}tabindex="-1" data-track="{esc(key)}" data-status="{esc(status)}">'
        f'<div class="result-head"><div>'
        f'<div class="muted"><span class="track-pill">{esc(title)}</span> · <time>{esc(latest["date"])}</time> · {esc(latest["version"])}</div>'
        f'<h3>{esc(name)}</h3></div>{badge}</div>'
        f'<p>{esc(latest["summary"])}</p>'
        f'{gallery_html}'
        f'<dl class="progress-axes">{axes}</dl>'
        f'<p class="next-line"><strong>次の一手:</strong> {esc(latest["next"])}</p>'
        f'{places}'
        f'<div class="sub-block"><span class="sub-label">成果物と記録</span><ul class="ref-links">{evidence}</ul></div>'
        f'<div class="target-links">{" ".join(meta_links)}</div>'
        f'</article>'
    )


def progress_html(progress: dict, runs_dir: Path) -> tuple[str, str, str, int]:
    """Return (main_tab_buttons_html, overview_and_line_panels_html, total_screenshots_count_text, total_shots)."""
    tracks = progress["tracks"]
    decisions: list[str] = []
    summary_cards: list[str] = []
    overview_entries: list[str] = []
    all_timeline_rows: list[tuple[dict, str, str, str, str]] = []
    line_panels: list[str] = []
    line_tab_buttons: list[str] = []
    statuses: set[str] = set()
    total_unique_shots: set[str] = set()

    for track in tracks:
        key = track["id"]
        title = track["title"]
        track_timeline: list[tuple[dict, str, str, str, str]] = []
        track_latest_date = ""
        track_thumbs: list[dict] = []
        seen_thumb_keys: set[str] = set()
        area_cards: list[str] = []
        status_pills: list[str] = []

        for target in track["targets"]:
            target_id = target["id"]
            name = target["title"]
            latest = target["history"][-1]
            status = latest["status"]
            statuses.add(status)
            if latest["date"] > track_latest_date:
                track_latest_date = latest["date"]

            for ev in reversed(target["history"]):
                track_timeline.append((ev, key, title, target_id, name))
                all_timeline_rows.append((ev, key, title, target_id, name))
                for m in ev.get("media", []):
                    mk = m.get("run") or m.get("repo") or m.get("url") or ""
                    if mk:
                        url, ok = resolve_ref_url(m, runs_dir)
                        if ok and (m.get("kind") or "image") == "image":
                            total_unique_shots.add(mk)

            for m in collect_target_media(target, limit=2):
                mk = m.get("run") or m.get("repo") or m.get("url") or ""
                if mk and mk not in seen_thumb_keys and len(track_thumbs) < 2:
                    seen_thumb_keys.add(mk)
                    track_thumbs.append(m)

            badge = f'<span class="progress-status {esc(status)}">{esc(PROGRESS_STATUS[status])}</span>'
            status_pills.append(f'<div class="line-mini-row"><a href="#target-{esc(target_id)}" data-show-target>{esc(name)}</a>{badge}</div>')

            overview_entries.append(render_target_card(target, track, runs_dir, f"target-{target_id}", "ov", show_line_jump=True))
            area_cards.append(render_target_card(target, track, runs_dir, "", f"ln-{key}", show_line_jump=False))

            if status == "waiting-user":
                target_media = collect_target_media(target, limit=1)
                thumb_html = ""
                if target_media:
                    u, ok = resolve_ref_url(target_media[0], runs_dir)
                    if ok:
                        cap = esc(target_media[0]["label"])
                        thumb_html = f'<img class="decision-thumb zoomable" loading="lazy" src="{esc(u)}" data-group="decisions" data-caption="{esc(name)}: {cap}" alt="{cap}">'
                comparison = progress_link(latest["links"][0], runs_dir)
                decisions.append(
                    f'<li>{thumb_html}<div class="decision-body">'
                    f'<strong><a href="#target-{esc(target_id)}" data-show-target>{esc(name)}</a></strong>'
                    f'<p>{esc(latest["decision"])}</p>'
                    f'<div class="target-links">{comparison} '
                    f'<button type="button" class="link-btn" data-open-line="{esc(key)}">{esc(title)}へ</button></div>'
                    f'</div></li>'
                )

        short_date = track_latest_date[5:] if len(track_latest_date) >= 10 else track_latest_date
        line_tab_buttons.append(
            f'<button type="button" role="tab" class="tab-btn" id="tab-line-{esc(key)}" '
            f'data-main-tab="line-{esc(key)}" aria-selected="false" aria-controls="panel-line-{esc(key)}">'
            f'{esc(title)}<span class="tab-meta">{esc(short_date)} · {len(track["targets"])}</span></button>'
        )

        thumb_gallery, _ = render_media_gallery(track_thumbs, runs_dir, f"sum-{key}", extra_class="shot-grid-compact")
        summary_cards.append(
            f'<article class="current-card">'
            f'<div class="current-card-head"><h3><button type="button" class="title-jump" data-open-line="{esc(key)}">{esc(title)}</button></h3>'
            f'<span class="muted">最新 {esc(track_latest_date)}</span></div>'
            f'{thumb_gallery}'
            f'<div class="line-mini-list">{"".join(status_pills)}</div>'
            f'<div class="card-actions">'
            f'<button type="button" class="pill-btn" data-open-line="{esc(key)}">ラインを開く</button>'
            f'<button type="button" class="pill-btn" data-jump-results="{esc(key)}">成果物一覧</button>'
            f'<button type="button" class="pill-btn" data-jump-line-log="{esc(key)}">個別ログ</button>'
            f'</div></article>'
        )

        track_timeline_sorted = sorted(track_timeline, key=lambda row: row[0]["date"], reverse=True)
        start = min(row[0]["date"] for row in track_timeline_sorted)
        end = max(row[0]["date"] for row in track_timeline_sorted)
        line_log_html = render_timeline_items(track_timeline_sorted, runs_dir, f"linelog-{key}", show_track=False)

        line_panels.append(f"""
  <section class="tab-panel" id="panel-line-{esc(key)}" role="tabpanel" aria-labelledby="tab-line-{esc(key)}" hidden>
    <div class="line-header">
      <div>
        <div class="muted">制作ライン · 収録 {esc(start)}〜{esc(end)}（JST）· {len(track["targets"])}領域 / {len(track_timeline_sorted)}記録</div>
        <h2>{esc(title)}</h2>
        <p class="muted">{esc(track["coverage"])}</p>
      </div>
      <div class="line-nav-actions">
        <button type="button" class="action-pill" data-jump-results="{esc(key)}">成果物一覧リンク（全体総合へ）</button>
        <button type="button" class="action-pill" data-jump-line-log="{esc(key)}">個別時系列ログリンク</button>
      </div>
    </div>
    <div class="sub-tablist" role="tablist" aria-label="{esc(title)} 表示切替">
      <button type="button" role="tab" class="sub-tab-btn" id="tab-line-{esc(key)}-areas" data-line-tab="{esc(key)}" data-line-sub="areas" aria-selected="true" aria-controls="panel-line-{esc(key)}-areas">機能・領域ごと一覧 ({len(track["targets"])})</button>
      <button type="button" role="tab" class="sub-tab-btn" id="tab-line-{esc(key)}-log" data-line-tab="{esc(key)}" data-line-sub="log" aria-selected="false" aria-controls="panel-line-{esc(key)}-log">個別時系列ログ ({len(track_timeline_sorted)})</button>
    </div>
    <div id="panel-line-{esc(key)}-areas" role="tabpanel" aria-labelledby="tab-line-{esc(key)}-areas">
      {"".join(area_cards)}
    </div>
    <div id="panel-line-{esc(key)}-log" role="tabpanel" aria-labelledby="tab-line-{esc(key)}-log" hidden>
      <article class="history-track" id="history-{esc(key)}" data-history-track="{esc(key)}">
        <p class="muted">制作ライン「{esc(title)}」の個別時系列ログ（新しい順）。</p>
        <ol class="timeline">{line_log_html}</ol>
      </article>
    </div>
  </section>""")

    all_timeline_sorted = sorted(all_timeline_rows, key=lambda row: row[0]["date"], reverse=True)
    unified_log_html = render_timeline_items(all_timeline_sorted, runs_dir, "alllog", show_track=True)
    track_options = "".join(f'<option value="{esc(t["id"])}">{esc(t["title"])}</option>' for t in tracks)
    status_options = "".join(f'<option value="{k}">{v}</option>' for k, v in PROGRESS_STATUS.items() if k in statuses)
    decision_items = f'<ul>{"".join(decisions)}</ul>' if decisions else "<p>現在の判断待ちはありません。</p>"

    overview_panel = f"""
  <section class="tab-panel" id="panel-overview" role="tabpanel" aria-labelledby="tab-overview">
    <section class="decisions" id="decisions" aria-labelledby="decision-title">
      <h2 id="decision-title">本人の判断待ち ({len(decisions)}件)</h2>
      {decision_items}
    </section>

    <section aria-labelledby="current" class="overview-summary">
      <div class="section-head">
        <h2 id="current">制作ライン現在地 ({len(tracks)}ライン)</h2>
        <span class="muted">カード内の「ラインを開く」で各制作ラインの領域一覧・個別時系列ログへ移動します。</span>
      </div>
      <div class="current-grid">{"".join(summary_cards)}</div>
    </section>

    <div class="sub-tablist" role="tablist" aria-label="全体総合 切替" id="overview-tablist">
      <button type="button" role="tab" class="sub-tab-btn" id="tab-ov-results" data-ov-sub="results" aria-selected="true" aria-controls="panel-ov-results">成果物一覧 ({len(overview_entries)})</button>
      <button type="button" role="tab" class="sub-tab-btn" id="tab-ov-log" data-ov-sub="log" aria-selected="false" aria-controls="panel-ov-log">時系列ログ ({len(all_timeline_sorted)})</button>
    </div>

    <section id="panel-ov-results" role="tabpanel" aria-labelledby="tab-ov-results">
      <h2 id="results" class="sr-only">成果物一覧</h2>
      <div class="controls">
        <label for="result-track">制作ライン</label>
        <select id="result-track"><option value="all">すべて</option>{track_options}</select>
        <label for="result-status">進行状態</label>
        <select id="result-status"><option value="all">すべて</option>{status_options}</select>
        <label for="result-query">検索</label>
        <input id="result-query" type="search" placeholder="対象・版・成果物">
        <output id="result-count" aria-live="polite"></output>
      </div>
      <p id="no-results" hidden>条件に一致する成果物はありません。</p>
      {"".join(overview_entries)}
    </section>

    <section id="panel-ov-log" role="tabpanel" aria-labelledby="tab-ov-log" hidden>
      <h2 id="history" class="sr-only">時系列ログ</h2>
      <div class="controls">
        <label for="log-track">制作ライン</label>
        <select id="log-track"><option value="all">すべて</option>{track_options}</select>
        <label class="toggle-check"><input type="checkbox" id="log-show-media" checked> スクリーンショットを表示</label>
        <output id="log-count" aria-live="polite"></output>
      </div>
      <ol class="timeline" id="unified-timeline">{unified_log_html}</ol>
    </section>
  </section>"""

    return (
        "".join(line_tab_buttons),
        overview_panel + "".join(line_panels),
        f"{len(tracks)}ライン / {len(overview_entries)}領域 / スクリーンショット {len(total_unique_shots)}点",
        len(total_unique_shots),
    )


HUB_CSS = """
  :root {
    --bg: #111512; --panel: #191e1a; --panel-2: #202721; --ink: #edf1ea; --muted: #a4b09f; --line: #2e372f; --accent: #6da86f;
    font: 14px/1.6 system-ui, "Segoe UI", "Yu Gothic UI", "Yu Gothic", sans-serif;
  }
  * { box-sizing: border-box; }
  body { margin: 0; background: var(--bg); color: var(--ink); }
  .wrap { width: min(1400px, calc(100% - 32px)); margin-inline: auto; padding: 0 0 64px; }
  h1, h2, h3 { margin: 0 0 8px; }
  h2 { font-size: 1.2rem; }
  a { color: #9cd49e; }
  a:hover { color: #d1ecd2; }
  :focus-visible { outline: 2px solid #eec77b; outline-offset: 2px; }
  :target { scroll-margin-top: 120px; }
  [hidden] { display: none !important; }
  .sr-only { position: absolute; width: 1px; height: 1px; overflow: hidden; clip: rect(0,0,0,0); white-space: nowrap; }
  code { background: #262d26; padding: 1px 5px; border-radius: 3px; font-size: .82rem; }
  .muted { color: var(--muted); font-size: .84rem; }

  .sticky-header { position: sticky; top: 0; z-index: 50; background: rgba(17, 21, 18, .96); backdrop-filter: blur(8px); border-bottom: 1px solid var(--line); padding: 14px 0 10px; margin-bottom: 16px; }
  .top-row { display: flex; flex-wrap: wrap; align-items: baseline; justify-content: space-between; gap: 8px 20px; margin-bottom: 10px; }
  .top-row h1 { margin: 0; font-size: clamp(1.35rem, 2.4vw, 1.85rem); letter-spacing: -.02em; }
  .header-meta { display: flex; flex-wrap: wrap; gap: 8px 14px; align-items: center; }
  .stat-chip { background: var(--panel-2); border: 1px solid var(--line); border-radius: 999px; padding: 2px 10px; font-size: .8rem; color: #cde6ce; }

  .tab-bar { display: flex; flex-wrap: wrap; align-items: center; gap: 6px; }
  .tab-group-label { font-size: .78rem; color: var(--muted); padding: 0 4px 0 6px; border-left: 1px solid var(--line); margin-left: 2px; }
  .tab-btn, .sub-tab-btn, .pill-btn, .action-pill, .link-btn {
    font: inherit; cursor: pointer; border-radius: 6px; border: 1px solid var(--line);
    background: var(--panel); color: var(--ink); transition: background .12s, border-color .12s;
  }
  .tab-btn { padding: 6px 12px; font-weight: 600; font-size: .88rem; display: inline-flex; align-items: center; gap: 6px; }
  .tab-btn:hover, .sub-tab-btn:hover, .pill-btn:hover, .action-pill:hover { background: #242d25; border-color: #4a5a4b; }
  .tab-btn[aria-selected="true"] { background: #26482b; border-color: var(--accent); color: #fff; }
  .tab-meta { font-size: .74rem; font-weight: 500; color: #b9cab8; background: rgba(0,0,0,.25); padding: 1px 6px; border-radius: 999px; }
  .tab-btn[aria-selected="true"] .tab-meta { color: #e4f7e6; background: rgba(0,0,0,.35); }
  .ext-pill { padding: 6px 11px; border-radius: 6px; border: 1px solid var(--line); background: var(--panel); text-decoration: none; font-size: .85rem; font-weight: 600; }

  .sub-tablist { display: flex; flex-wrap: wrap; gap: 8px; margin: 18px 0 12px; border-bottom: 1px solid var(--line); padding-bottom: 8px; }
  .sub-tab-btn { padding: 7px 14px; font-weight: 650; font-size: .92rem; }
  .sub-tab-btn[aria-selected="true"] { background: #2d4c31; border-color: var(--accent); color: #fff; }

  .decisions { background: #262218; border: 1px solid #5c4b2e; border-left: 4px solid #e8b867; border-radius: 8px; padding: 12px 16px; margin-bottom: 18px; }
  .decisions h2 { color: #f4cd8d; border: 0; margin: 0 0 8px; padding: 0; font-size: 1rem; }
  .decisions ul { display: grid; grid-template-columns: repeat(auto-fit, minmax(320px, 1fr)); gap: 10px 18px; list-style: none; margin: 0; padding: 0; }
  .decisions li { display: flex; gap: 10px; align-items: flex-start; background: rgba(0,0,0,.22); padding: 8px 10px; border-radius: 6px; }
  .decision-thumb { width: 88px; height: 58px; object-fit: cover; border-radius: 4px; flex: none; cursor: zoom-in; border: 1px solid #4d422a; }
  .decision-body p { margin: 3px 0 5px; font-size: .86rem; }

  .section-head { display: flex; flex-wrap: wrap; align-items: baseline; justify-content: space-between; gap: 8px; margin: 4px 0 10px; }
  .current-grid { display: grid; grid-template-columns: repeat(3, minmax(0, 1fr)); gap: 12px; }
  .current-card, .result, .line-header { background: var(--panel); border: 1px solid var(--line); border-radius: 8px; padding: 14px; }
  .current-card { display: flex; flex-direction: column; gap: 10px; }
  .current-card-head { display: flex; justify-content: space-between; align-items: baseline; gap: 8px; border-bottom: 1px solid var(--line); padding-bottom: 6px; }
  .current-card-head h3 { margin: 0; font-size: 1.05rem; }
  .title-jump { background: none; border: 0; color: #b7e6b9; font: inherit; font-weight: 700; padding: 0; cursor: pointer; text-align: left; }
  .title-jump:hover { text-decoration: underline; color: #e2f8e3; }
  .line-mini-list { display: flex; flex-direction: column; gap: 5px; }
  .line-mini-row { display: flex; justify-content: space-between; align-items: center; gap: 8px; font-size: .86rem; }
  .line-mini-row a { font-weight: 600; text-decoration: none; }
  .line-mini-row a:hover { text-decoration: underline; }
  .card-actions { display: flex; flex-wrap: wrap; gap: 6px; margin-top: auto; padding-top: 6px; border-top: 1px solid var(--line); }
  .pill-btn { padding: 4px 10px; font-size: .8rem; font-weight: 600; }
  .action-pill { padding: 6px 12px; font-size: .84rem; font-weight: 600; background: var(--panel-2); }
  .link-btn { background: none; border: 0; color: #9cd49e; padding: 0; font-size: .85rem; text-decoration: underline; }
  .link-btn:hover { color: #d1ecd2; }

  .line-header { display: flex; flex-wrap: wrap; justify-content: space-between; align-items: flex-start; gap: 12px 20px; }
  .line-header p { margin: 4px 0 0; }
  .line-nav-actions { display: flex; flex-wrap: wrap; gap: 8px; align-items: center; }

  .shot-grid { display: grid; grid-template-columns: repeat(auto-fill, minmax(220px, 1fr)); gap: 10px; margin: 10px 0 12px; }
  .shot-grid-compact { grid-template-columns: repeat(2, minmax(0, 1fr)); gap: 8px; margin: 0; }
  .shot-grid-log { grid-template-columns: repeat(auto-fill, minmax(190px, 1fr)); gap: 8px; margin: 8px 0; }
  .shot { margin: 0; background: #121613; border: 1px solid var(--line); border-radius: 6px; overflow: hidden; display: flex; flex-direction: column; }
  .shot img { width: 100%; aspect-ratio: 16 / 10; object-fit: cover; display: block; cursor: zoom-in; background: #0b0e0c; transition: opacity .14s; }
  .shot img:hover { opacity: .9; }
  .shot figcaption { padding: 5px 8px; font-size: .78rem; color: #cfd8cb; line-height: 1.35; }
  .shot-missing, .shot-video { padding: 14px 10px; justify-content: center; align-items: center; text-align: center; min-height: 92px; }
  .shot-video a { display: flex; flex-direction: column; gap: 4px; align-items: center; text-decoration: none; font-size: .83rem; }
  .video-pill { background: #26482b; color: #dff7e2; padding: 2px 9px; border-radius: 999px; font-size: .76rem; font-weight: 700; }

  .result { margin: 12px 0; }
  .result:target { border-color: var(--accent); box-shadow: 0 0 0 1px var(--accent); }
  .result-head { display: flex; flex-wrap: wrap; align-items: baseline; justify-content: space-between; gap: 6px 12px; }
  .result h3 { margin: 2px 0 0; font-size: 1.08rem; }
  .result p { margin: 7px 0; }
  .track-pill { display: inline-block; background: #243326; color: #c7e8c9; padding: 1px 7px; border-radius: 4px; font-size: .76rem; font-weight: 650; }
  .progress-status { display: inline-block; border-radius: 4px; padding: 2px 8px; font-size: .78rem; font-weight: 650; background: #2b3731; color: #d2e9d9; white-space: nowrap; }
  .progress-status.waiting-user { background: #4a391e; color: #ffdc9b; }
  .progress-status.hold { background: #3b333f; color: #ecdcf2; }
  .progress-status.testing { background: #243c4c; color: #cfeaff; }
  .progress-status.in-progress { background: #1e4234; color: #b9f5dc; }
  .progress-status.verified { background: #23532c; color: #c7f7ce; }
  .progress-axes { display: grid; grid-template-columns: repeat(4, minmax(0, 1fr)); gap: 6px; margin: 8px 0; }
  .progress-axes div { background: var(--bg); padding: 5px 8px; border-radius: 4px; border: 1px solid #232a24; }
  .progress-axes dt { color: var(--muted); font-size: .78rem; }
  .progress-axes dd { margin: 0; font-size: .86rem; }
  .next-line { font-size: .9rem; }
  .sub-block { display: flex; flex-wrap: wrap; align-items: baseline; gap: 4px 10px; margin: 4px 0; }
  .sub-label { font-size: .78rem; color: var(--muted); min-width: 7em; }
  .ref-links { display: flex; flex-wrap: wrap; gap: 4px 14px; list-style: none; padding: 0; margin: 2px 0; font-size: .86rem; }
  .target-links { display: flex; flex-wrap: wrap; align-items: center; gap: 6px 14px; font-size: .85rem; margin-top: 8px; padding-top: 8px; border-top: 1px solid var(--line); }

  .timeline { list-style: none; margin: 10px 0 0; padding: 0; }
  .milestone { display: grid; grid-template-columns: 9.5em minmax(0, 1fr); gap: 4px 14px; padding: 12px 0; border-bottom: 1px solid var(--line); }
  .ms-date time { font-variant-numeric: tabular-nums; font-weight: 700; color: #d6e4d5; }
  .ms-head { display: flex; flex-wrap: wrap; align-items: baseline; gap: 4px 10px; margin-bottom: 4px; }
  .ms-target { font-weight: 700; text-decoration: none; }
  .ms-target:hover { text-decoration: underline; }
  .ms-kind { font-weight: 650; color: #e8efe7; }
  .ms-body p { margin: 3px 0 6px; }
  .timeline.hide-media .shot-grid { display: none; }

  .controls { display: flex; flex-wrap: wrap; gap: 8px 12px; margin: 10px 0 12px; align-items: center; }
  .controls select, .controls input[type="search"] { background: var(--panel); color: var(--ink); border: 1px solid var(--line); border-radius: 6px; padding: 6px 10px; font: inherit; }
  .toggle-check { display: inline-flex; align-items: center; gap: 6px; cursor: pointer; font-size: .88rem; }

  .ledger-nav { display: flex; flex-wrap: wrap; gap: 8px; margin-bottom: 12px; }
  .ledger-nav a { background: var(--panel); border: 1px solid var(--line); border-radius: 6px; padding: 5px 10px; text-decoration: none; font-size: .85rem; }
  .ledger-h2 { margin-top: 26px; padding-bottom: 6px; border-bottom: 1px solid var(--line); }
  .tag { display: inline-block; background: #2a342a; color: #cde6ce; padding: 2px 7px; border-radius: 4px; font-size: .76rem; white-space: nowrap; }
  .badge { display: inline-block; padding: 1px 7px; border-radius: 999px; font-size: .74rem; font-weight: 700; white-space: nowrap; }
  .badge.ok { background: #23532c; color: #c7f7ce; }
  .badge.good { background: #24486b; color: #cce6ff; }
  .badge.mid { background: #5a481e; color: #ffe7a8; }
  .badge.warn { background: #5e2929; color: #ffcccc; }
  .table-wrap { overflow-x: auto; }
  table { width: 100%; border-collapse: collapse; background: var(--panel); border: 1px solid var(--line); font-size: .85rem; }
  th, td { padding: 8px 10px; border-bottom: 1px solid var(--line); text-align: left; vertical-align: top; }
  th { background: #232a23; position: sticky; top: 0; }
  .mini-list { margin: 4px 0 0; padding-left: 16px; font-size: .8rem; color: #f6c2c2; }
  .mini { width: 170px; max-width: 100%; border-radius: 4px; display: block; cursor: zoom-in; }

  .lightbox { position: fixed; inset: 0; background: rgba(6,8,6,.94); display: none; flex-direction: column; align-items: center; justify-content: center; z-index: 999; padding: 18px; }
  .lightbox.open { display: flex; }
  .lb-stage { max-width: 95vw; max-height: 82vh; overflow: auto; display: grid; place-items: center; }
  .lb-img { max-width: 94vw; max-height: 80vh; border-radius: 6px; box-shadow: 0 10px 36px rgba(0,0,0,.75); }
  .lb-img.actual { max-width: none; max-height: none; }
  .lb-bar { display: flex; flex-wrap: wrap; gap: 8px 12px; align-items: center; justify-content: center; margin-top: 12px; color: #dfe6da; }
  .lb-btn { background: #2a322a; color: #fff; border: 1px solid #485447; border-radius: 6px; padding: 5px 12px; cursor: pointer; font: inherit; font-size: .86rem; }
  .lb-btn:hover { background: #374337; }
  .lb-link { color: #9cd49e; font-size: .86rem; }

  footer.hub-footer { margin-top: 32px; padding-top: 14px; border-top: 1px solid var(--line); display: flex; flex-wrap: wrap; gap: 8px 18px; font-size: .85rem; }

  @media (max-width: 1060px) {
    .current-grid { grid-template-columns: repeat(2, minmax(0, 1fr)); }
    .progress-axes { grid-template-columns: repeat(2, minmax(0, 1fr)); }
  }
  @media (max-width: 640px) {
    .wrap { width: calc(100% - 20px); }
    .current-grid, .milestone { grid-template-columns: 1fr; }
    .sticky-header { position: static; }
  }
"""

HUB_JS = """
const SHARED = __SHARED__;
const BACKLOG = __BACKLOG__;
function esc(s) { return String(s ?? '').replace(/[&<>"']/g, c => ({'&':'&amp;','<':'&lt;','>':'&gt;','"':'&quot;',"'":'&#39;'}[c])); }
function badge(v) {
  const m = {main_dive:'ok',both:'good',sample_only:'mid',high:'warn',medium:'mid',low:'ok',in_progress:'good',waiting_user:'good',pending:'mid',hold:'mid',unassessed:'warn',below_target:'warn',meets_target:'ok'};
  return `<span class="badge ${m[v]||'mid'}">${esc(v)}</span>`;
}
const QUALITY_LABEL = {unassessed:'品質未評価', below_target:'基準未達', meets_target:'基準到達'};
function qualityCell(x) {
  const q = x.quality || {};
  const st = q.status || 'unassessed';
  const facts = [`LOD: ${esc(q.lod || 'unknown')}`];
  if (q.lod0Triangles) facts.push(`LOD0 ${Number(q.lod0Triangles).toLocaleString()} 三角形`);
  if (q.licenseRecorded === false) facts.push('許可の記録なし');
  return `${badge(st)} ${esc(QUALITY_LABEL[st] || st)}<div class="muted">${facts.join('・')}</div>` +
    (q.targetGap ? `<div class="muted">${esc(q.targetGap)}</div>` : '');
}

function renderShared() {
  const cat = document.getElementById('scCat').value;
  const scope = document.getElementById('scScope').value;
  const q = document.getElementById('scQuery').value.trim().toLowerCase();
  const rows = SHARED.filter(x =>
    (cat === 'all' || x.category === cat) &&
    (scope === 'all' || x.scope === scope) &&
    (!q || `${x.id} ${x.nameJa} ${x.path} ${x.notes}`.toLowerCase().includes(q))
  ).map(x => `<tr>
    <td><strong>${esc(x.nameJa)}</strong><div class="muted"><code>${esc(x.id)}</code></div></td>
    <td><span class="tag">${esc(x.category)}</span></td>
    <td>${badge(x.scope)}</td>
    <td>${x.runtimeCallable ? badge('main_dive').replace('main_dive','Yes') : badge('sample_only').replace('sample_only','Editorのみ')}</td>
    <td style="min-width:190px">${qualityCell(x)}</td>
    <td><code>${esc(x.path)}</code></td>
    <td class="muted">${esc(x.license)}</td>
    <td class="muted">${esc(x.notes)}</td>
  </tr>`).join('');
  document.getElementById('sharedBody').innerHTML = rows || '<tr><td colspan="8" class="muted">該当なし</td></tr>';
}

function renderBacklog() {
  const owner = document.getElementById('blOwner').value;
  const status = document.getElementById('blStatus').value;
  const rows = BACKLOG.filter(x =>
    (owner === 'all' || x.owner === owner) &&
    (status === 'all' || x.status === status)
  ).map(x => `<tr>
    <td><code>${esc(x.id)}</code><br><strong>${esc(x.area)}</strong></td>
    <td>${badge(x.priority)} ${badge(x.status)}<div style="margin-top:4px;"><span class="tag">担当: ${esc(x.owner)}</span></div></td>
    <td><strong>目的:</strong> ${esc(x.purpose)}<br><span class="muted"><strong>効果:</strong> ${esc(x.effect)}</span></td>
    <td class="muted">${esc(x.requirements)}</td>
    <td class="muted">${esc(x.currentState)}</td>
    <td><div style="margin-bottom:4px;">${esc(x.nextMove)}</div>${x.packetUrl ? `<a href="${esc(x.packetUrl)}" target="_blank">Mission Packet を開く</a>` : ''}</td>
  </tr>`).join('');
  document.getElementById('backlogBody').innerHTML = rows || '<tr><td colspan="6" class="muted">該当なし</td></tr>';
}

['scCat','scScope','scQuery'].forEach(id => document.getElementById(id)?.addEventListener('input', renderShared));
['blOwner','blStatus'].forEach(id => document.getElementById(id)?.addEventListener('input', renderBacklog));
if (document.getElementById('sharedBody')) renderShared();
if (document.getElementById('backlogBody')) renderBacklog();

// --- Tabs & Routing ---
const mainTabs = [...document.querySelectorAll('[data-main-tab]')];
const mainPanels = [...document.querySelectorAll('.tab-panel')];
const ovSubTabs = [...document.querySelectorAll('[data-ov-sub]')];
const resultTrack = document.getElementById('result-track');
const resultStatus = document.getElementById('result-status');
const resultQuery = document.getElementById('result-query');
const entries = [...document.querySelectorAll('#panel-ov-results .result[data-track]')];
const logTrack = document.getElementById('log-track');
const logShowMedia = document.getElementById('log-show-media');
const unifiedTimeline = document.getElementById('unified-timeline');

function setMainTab(tabId, updateHash = true) {
  for (const btn of mainTabs) {
    const active = btn.dataset.mainTab === tabId;
    btn.setAttribute('aria-selected', active ? 'true' : 'false');
  }
  for (const panel of mainPanels) {
    panel.hidden = panel.id !== `panel-${tabId}`;
  }
  if (updateHash) {
    history.replaceState(null, '', `#tab=${tabId}`);
  }
}

function setOverviewSub(subId, updateHash = true) {
  for (const btn of ovSubTabs) {
    const active = btn.dataset.ovSub === subId;
    btn.setAttribute('aria-selected', active ? 'true' : 'false');
    const panel = document.getElementById(`panel-ov-${btn.dataset.ovSub}`);
    if (panel) panel.hidden = !active;
  }
  if (updateHash) {
    history.replaceState(null, '', `#tab=overview-${subId}`);
  }
}

function setLineSub(trackId, subId, updateHash = true) {
  const btns = document.querySelectorAll(`[data-line-tab="${trackId}"]`);
  for (const btn of btns) {
    const active = btn.dataset.lineSub === subId;
    btn.setAttribute('aria-selected', active ? 'true' : 'false');
    const panel = document.getElementById(`panel-line-${trackId}-${btn.dataset.lineSub}`);
    if (panel) panel.hidden = !active;
  }
  if (updateHash) {
    history.replaceState(null, '', `#tab=line-${trackId}${subId === 'log' ? '-log' : ''}`);
  }
}

function filterResults() {
  if (!resultTrack) return;
  const query = resultQuery.value.trim().toLowerCase();
  let visible = 0;
  for (const entry of entries) {
    const matchesTrack = resultTrack.value === 'all' || entry.dataset.track === resultTrack.value;
    const matchesStatus = resultStatus.value === 'all' || entry.dataset.status === resultStatus.value;
    entry.hidden = !(matchesTrack && matchesStatus && entry.textContent.toLowerCase().includes(query));
    if (!entry.hidden) visible++;
  }
  document.getElementById('result-count').textContent = `${visible}件`;
  document.getElementById('no-results').hidden = visible !== 0;
}

function filterUnifiedLog() {
  if (!logTrack || !unifiedTimeline) return;
  const rows = unifiedTimeline.querySelectorAll('.milestone[data-log-track]');
  let visible = 0;
  for (const row of rows) {
    const show = logTrack.value === 'all' || row.dataset.logTrack === logTrack.value;
    row.hidden = !show;
    if (show) visible++;
  }
  document.getElementById('log-count').textContent = `${visible}件`;
  unifiedTimeline.classList.toggle('hide-media', !logShowMedia.checked);
}

mainTabs.forEach(btn => btn.addEventListener('click', () => {
  setMainTab(btn.dataset.mainTab);
  window.scrollTo({ top: 0, behavior: 'smooth' });
}));

ovSubTabs.forEach(btn => btn.addEventListener('click', () => {
  setMainTab('overview', false);
  setOverviewSub(btn.dataset.ovSub);
}));

document.querySelectorAll('[data-line-tab]').forEach(btn => btn.addEventListener('click', () => {
  setMainTab(`line-${btn.dataset.lineTab}`, false);
  setLineSub(btn.dataset.lineTab, btn.dataset.lineSub);
}));

document.querySelectorAll('[data-open-line]').forEach(btn => btn.addEventListener('click', () => {
  const tid = btn.dataset.openLine;
  setMainTab(`line-${tid}`, false);
  setLineSub(tid, 'areas');
  window.scrollTo({ top: 0, behavior: 'smooth' });
}));

document.querySelectorAll('[data-jump-results]').forEach(btn => btn.addEventListener('click', () => {
  const tid = btn.dataset.jumpResults;
  setMainTab('overview', false);
  setOverviewSub('results');
  if (resultTrack) {
    resultTrack.value = tid;
    resultStatus.value = 'all';
    resultQuery.value = '';
    filterResults();
  }
  document.getElementById('overview-tablist')?.scrollIntoView({ behavior: 'smooth', block: 'start' });
}));

document.querySelectorAll('[data-jump-line-log]').forEach(btn => btn.addEventListener('click', () => {
  const tid = btn.dataset.jumpLineLog;
  setMainTab(`line-${tid}`, false);
  setLineSub(tid, 'log');
  document.getElementById(`panel-line-${tid}`)?.scrollIntoView({ behavior: 'smooth', block: 'start' });
}));

document.querySelectorAll('[data-show-target]').forEach(link => link.addEventListener('click', e => {
  const id = link.hash.slice(1);
  const entry = document.getElementById(id);
  if (!entry) return;
  e.preventDefault();
  setMainTab('overview', false);
  setOverviewSub('results', false);
  if (entry.hidden && resultTrack) {
    resultTrack.value = 'all';
    resultStatus.value = 'all';
    resultQuery.value = '';
    filterResults();
  }
  history.replaceState(null, '', `#${id}`);
  entry.scrollIntoView({ behavior: 'smooth', block: 'start' });
  entry.focus({ preventScroll: true });
}));

if (resultTrack) [resultTrack, resultStatus, resultQuery].forEach(c => c.addEventListener('input', filterResults));
if (logTrack) {
  logTrack.addEventListener('input', filterUnifiedLog);
  logShowMedia.addEventListener('change', filterUnifiedLog);
}

function applyHash() {
  const h = location.hash.replace(/^#/, '');
  if (!h) return;
  if (h === 'tab=overview' || h === 'decisions' || h === 'current') {
    setMainTab('overview', false);
  } else if (h === 'tab=overview-results' || h === 'results') {
    setMainTab('overview', false);
    setOverviewSub('results', false);
  } else if (h === 'tab=overview-log' || h === 'history') {
    setMainTab('overview', false);
    setOverviewSub('log', false);
  } else if (h === 'tab=ledger' || ['biomes', 'parts', 'backlog', 'reviews'].includes(h)) {
    setMainTab('ledger', false);
    if (h !== 'tab=ledger') document.getElementById(h)?.scrollIntoView();
  } else if (h.startsWith('tab=line-')) {
    const rest = h.slice('tab=line-'.length);
    const isLog = rest.endsWith('-log');
    const tid = isLog ? rest.slice(0, -4) : rest;
    if (document.getElementById(`panel-line-${tid}`)) {
      setMainTab(`line-${tid}`, false);
      setLineSub(tid, isLog ? 'log' : 'areas', false);
    }
  } else if (h.startsWith('history-')) {
    const tid = h.slice('history-'.length);
    if (document.getElementById(`panel-line-${tid}`)) {
      setMainTab(`line-${tid}`, false);
      setLineSub(tid, 'log', false);
    }
  } else if (h.startsWith('target-')) {
    const entry = document.getElementById(h);
    if (entry) {
      setMainTab('overview', false);
      setOverviewSub('results', false);
      if (entry.hidden && resultTrack) {
        resultTrack.value = 'all';
        resultStatus.value = 'all';
        resultQuery.value = '';
        filterResults();
      }
      entry.scrollIntoView();
    }
  }
}

window.addEventListener('hashchange', applyHash);
filterResults();
filterUnifiedLog();
applyHash();

// --- Lightbox with group navigation ---
const lb = document.getElementById('lightbox');
const lbImg = document.getElementById('lbImg');
const lbCaption = document.getElementById('lbCaption');
const lbCounter = document.getElementById('lbCounter');
const lbOpenRaw = document.getElementById('lbOpenRaw');
const lbActual = document.getElementById('lbActual');
let lbList = [];
let lbIndex = 0;
let lbTrigger = null;

function showLbIndex(idx) {
  if (!lbList.length) return;
  lbIndex = (idx + lbList.length) % lbList.length;
  const target = lbList[lbIndex];
  lbImg.src = target.src;
  lbImg.alt = target.dataset.caption || target.alt || '';
  lbImg.classList.remove('actual');
  lbActual.textContent = '原寸表示';
  lbCaption.textContent = target.dataset.caption || '';
  lbCounter.textContent = `${lbIndex + 1} / ${lbList.length}`;
  lbOpenRaw.href = target.src;
}

function openLightbox(img) {
  lbTrigger = img;
  const grp = img.dataset.group;
  const allImgs = [...document.querySelectorAll('img.zoomable')].filter(el => el.offsetParent !== null);
  const grouped = grp ? allImgs.filter(el => el.dataset.group === grp) : allImgs;
  lbList = grouped.length ? grouped : [img];
  const idx = Math.max(0, lbList.indexOf(img));
  showLbIndex(idx);
  lb.classList.add('open');
  document.getElementById('lbClose').focus();
}

function closeLightbox() {
  lb.classList.remove('open');
  if (lbTrigger && typeof lbTrigger.focus === 'function') lbTrigger.focus();
  lbTrigger = null;
}

document.addEventListener('click', e => {
  const img = e.target.closest('img.zoomable');
  if (img) openLightbox(img);
});
document.getElementById('lbPrev').onclick = () => showLbIndex(lbIndex - 1);
document.getElementById('lbNext').onclick = () => showLbIndex(lbIndex + 1);
lbActual.onclick = () => {
  const actual = lbImg.classList.toggle('actual');
  lbActual.textContent = actual ? '画面に合わせる' : '原寸表示';
};
document.getElementById('lbClose').onclick = closeLightbox;
lb.addEventListener('click', e => { if (e.target === lb) closeLightbox(); });
document.addEventListener('keydown', e => {
  if (!lb.classList.contains('open')) return;
  if (e.key === 'Escape') closeLightbox();
  else if (e.key === 'ArrowLeft') showLbIndex(lbIndex - 1);
  else if (e.key === 'ArrowRight') showLbIndex(lbIndex + 1);
});
"""


def build_html(data: dict, reviews: list[dict], runs_dir: Path = DEFAULT_RUNS_DIR) -> str:
    progress = data.get("workHub")
    if progress:
        line_tabs_html, main_panels_html, stats_text, _ = progress_html(progress, runs_dir)
        source_page = f'<a href="{esc(progress["supervisionPage"])}" target="_blank" rel="noopener">監修記録の入口</a>'
    else:
        line_tabs_html = ""
        main_panels_html = ""
        stats_text = "workHub 未設定"
        source_page = ""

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
            f'<img class="mini zoomable" loading="lazy" src="{esc(img_url)}" data-group="biomes" data-caption="{esc(b.get("nameJa"))} — {esc(rev.get("note", ""))}">'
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

    js_code = HUB_JS.replace("__SHARED__", shared_json).replace("__BACKLOG__", backlog_json)
    ledger_hidden = " hidden" if progress else ""
    overview_tab_btn = (
        '<button type="button" role="tab" class="tab-btn" id="tab-overview" data-main-tab="overview" aria-selected="true" aria-controls="panel-overview">全体総合</button>'
        '<span class="tab-group-label">制作ライン</span>'
        if progress else ""
    )

    return f"""<!doctype html>
<html lang="ja">
<head>
<meta charset="utf-8">
<meta name="viewport" content="width=device-width, initial-scale=1">
<title>VastCore 進捗・報告ハブ | Work Hub</title>
<style>{HUB_CSS}</style>
</head>
<body>
<header class="sticky-header">
  <div class="wrap" style="padding-bottom:0;">
    <div class="top-row">
      <h1>VastCore 進捗・報告ハブ</h1>
      <div class="header-meta">
        <span class="stat-chip">更新 {esc(data.get("updated", "?"))}</span>
        <span class="stat-chip">{esc(stats_text)}</span>
        {source_page}
      </div>
    </div>
    <nav class="tab-bar" role="tablist" aria-label="報告ページ階層切替" id="main-tablist">
      {overview_tab_btn}
      {line_tabs_html}
      <span class="tab-group-label">台帳</span>
      <button type="button" role="tab" class="tab-btn" id="tab-ledger" data-main-tab="ledger" aria-selected="{"false" if progress else "true"}" aria-controls="panel-ledger">環境台帳・比較</button>
      <a class="ext-pill" href="{esc(PROPS_INVENTORY_URL)}" target="_blank" rel="noopener">全Props ↗</a>
    </nav>
  </div>
</header>

<main class="wrap">
  {main_panels_html}

  <section class="tab-panel" id="panel-ledger" role="tabpanel" aria-labelledby="tab-ledger"{ledger_hidden}>
    <nav class="ledger-nav" aria-label="環境台帳セクション">
      <a href="#biomes">バイオーム</a>
      <a href="#parts">部品台帳</a>
      <a href="#backlog">残作業</a>
      <a href="#reviews">比較ページ一覧</a>
    </nav>

    <h2 class="ledger-h2" id="biomes">バイオーム・環境パッケージの進捗</h2>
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

    <h2 class="ledger-h2" id="parts">共有部品・資産台帳</h2>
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

    <h2 class="ledger-h2" id="backlog">残作業</h2>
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

    <h2 class="ledger-h2" id="reviews">環境パッケージの比較と検査記録</h2>
    <div class="table-wrap">
      <table>
        <thead><tr><th>フォルダ</th><th>packageId</th><th>巡 / 状態</th><th>三角形 / 構築時間</th><th>残差</th><th>新ゲート対応</th><th>想定図との差（自動算出）／既存品との並べ比べ</th><th>ページ</th></tr></thead>
        <tbody>{review_rows or '<tr><td colspan="8" class="muted">package-review.json が見つかりませんでした</td></tr>'}</tbody>
      </table>
    </div>
  </section>

  <footer class="hub-footer">
    <a href="{esc(to_file_url('CONTINUATION.md'))}" target="_blank" rel="noopener">再開先 (CONTINUATION.md)</a>
    <a href="{esc(to_file_url('docs/runtime-state.md'))}" target="_blank" rel="noopener">本編の現在地 (runtime-state.md)</a>
    <a href="{esc(to_file_url('docs/02_design/environment-readiness.json'))}" target="_blank" rel="noopener">環境台帳JSON</a>
    {source_page}
    <span class="muted">各作業単位の細部スライダー・動画・数値はカード内の個別比較ページから開けます。</span>
  </footer>
</main>

<div class="lightbox" id="lightbox" role="dialog" aria-modal="true" aria-label="画像拡大ビューア">
  <div class="lb-stage"><img class="lb-img" id="lbImg" src="" alt=""></div>
  <div class="lb-bar">
    <button type="button" class="lb-btn" id="lbPrev">← 前</button>
    <span id="lbCounter"></span>
    <button type="button" class="lb-btn" id="lbNext">次 →</button>
    <span id="lbCaption"></span>
    <button type="button" class="lb-btn" id="lbActual">原寸表示</button>
    <a class="lb-link" id="lbOpenRaw" href="" target="_blank" rel="noopener">元画像を開く ↗</a>
    <button type="button" class="lb-btn" id="lbClose">閉じる (Esc)</button>
  </div>
</div>

<script>{js_code}</script>
</body>
</html>
"""


def bind_issue_reviews(data: dict, runs_dir: Path) -> dict:
    # Only bind registered cases. Historical targets may legitimately share a package name.
    from review_gate import evaluate
    bindings = {target["id"]: target["reviewDir"]
                for track in load_readiness(DEFAULT_READINESS)["workHub"]["tracks"]
                for target in track["targets"] if target.get("reviewDir")}
    results = {}
    for track in data.get("workHub", {}).get("tracks", []):
        for target in track["targets"]:
            folder = bindings.get(target["id"], target.get("reviewDir"))
            if not folder or not target.get("history"):
                continue
            path = runs_dir / folder / "package-review.json"
            if path not in results:
                results[path] = evaluate(path, required=True)
            result = results[path]
            latest = target["history"][-1]
            # A generated page cannot send a request or establish adoption.
            latest.pop("decision", None)
            latest["status"] = "adopted" if result["route"] == "adopted" else "in-progress"
            latest["adoption"] = "当該版の採択記録あり" if result.get("adopted") else "未採択"
            latest["verification"] = "技術検証済み" if result.get("technical") else "未検証・不足あり"
            latest["next"] = result["next"] + "。 " + latest.get("next", "")
    return results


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
    decisions = bind_issue_reviews(data, args.runs_dir)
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
    reviews = scan_review_dirs(args.runs_dir, current_dirs, decisions)
    args.out.parent.mkdir(parents=True, exist_ok=True)
    args.out.write_text(build_html(data, reviews, args.runs_dir), encoding="utf-8")
    print(f"Wrote {args.out} ({args.out.stat().st_size} bytes)")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
