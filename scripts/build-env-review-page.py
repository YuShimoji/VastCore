"""Build a standardized DS-015 environment review HTML page from package-review.json.

Features:
    - Interactive drag sliders: (1) Target vs Final Unity, (2) Before vs Final Unity
    - Click-to-zoom fullscreen Lightbox on EVERY image (with keyboard Left/Right/Esc)
    - Automatic side-by-side closeup crops (Target / Before / Final) via Pillow
    - Goal-vs-Achievement evaluation matrix
    - Realtime WebGL 3D Orbit Viewer library cards for all models & props visible in the screenshot
      (grounded on Y=0 grid, free 360 orbit, pan, zoom, auto-rotate OFF by default, R to reset)
    - Ground 3-axis isolation (terrain / material / props), multi-seed & sun sweep gallery
    - Machine-computed target / before / after image metrics (scripts/env_look_preflight.py),
      stored as imageMetrics in package-review.json (--no-write-metrics to skip storing)

Usage:
    python scripts/build-env-review-page.py <review_dir> [--inventory-url <url>] [--props3d D:/AI-Runs/VastCore/props-3d]
"""

import argparse
import html
import json
import sys
from pathlib import Path
from PIL import Image

sys.path.insert(0, str(Path(__file__).resolve().parent))
from vc3d_viewer_embed import VC3D_CSS, VC3D_HTML, VC3D_JS
from env_look_preflight import VERDICT_JA, build_image_metrics


def esc(val) -> str:
    return html.escape(str(val if val is not None else ""))


def to_file_url(path: Path) -> str:
    return "file:///" + path.resolve().as_posix().lstrip("/")


def generate_crops(review_dir: Path, target_rel: str, before_rel: str, after_rel: str, regions: list[dict]) -> list[dict]:
    if not regions:
        return []
    crops_dir = review_dir / "crops"
    crops_dir.mkdir(parents=True, exist_ok=True)
    imgs = {}
    for key, rel in [("target", target_rel), ("before", before_rel), ("after", after_rel)]:
        p = review_dir / rel
        if p.exists():
            imgs[key] = Image.open(p).convert("RGB")
    results = []
    for idx, reg in enumerate(regions):
        box = reg["box"]
        entry = {"title": reg["title"], "note": reg.get("note", ""), "files": {}}
        for key, im in imgs.items():
            w, h = im.size
            crop_box = (
                max(0, int(w * box[0])), max(0, int(h * box[1])),
                min(w, int(w * box[2])), min(h, int(h * box[3])),
            )
            sub = im.crop(crop_box).resize((480, 300), Image.Resampling.LANCZOS)
            out_rel = f"crops/crop-{idx+1}-{key}.jpg"
            sub.save(review_dir / out_rel, format="JPEG", quality=90)
            entry["files"][key] = out_rel
        results.append(entry)
    return results


def status_badge(status: str) -> str:
    cls = {"達成": "ok", "大幅改善": "good", "一部改善": "mid", "残差あり": "warn"}.get(status, "mid")
    return f'<span class="badge {cls}">{esc(status)}</span>'


def metrics_section(m: dict) -> str:
    """Machine-computed target / before / after statistics (scripts/env_look_preflight.py)."""
    im = m.get("imageMetrics")
    if not im:
        return "<p class='muted'>定量比較なし（完成想定図または最終画像が無い）</p>"
    imgs = im.get("images", {})
    cols = [k for k in ("target", "before", "after") if k in imgs]
    head = {"target": "完成想定図", "before": "変更前", "after": "今回"}
    rows = ""
    for key, label in (("p5", "暗部 p5"), ("p50", "中央輝度 p50"), ("p95", "明部 p95"), ("p99", "ハイライト p99"),
                       ("std", "コントラスト std"), ("grad", "細部量（勾配平均）"), ("sat", "彩度"),
                       ("bandTop", "上1/3 輝度"), ("bandMid", "中1/3 輝度"), ("bandBottom", "下1/3 輝度"),
                       ("layoutCorr", "配置の相関（参考）")):
        rows += f"<tr><td>{esc(label)}</td>" + "".join(f"<td>{esc(imgs[c].get(key, '—'))}</td>" for c in cols) + "</tr>"
    gap = im.get("gap", {})
    dgap = im.get("detailGap", {})
    th = im.get("thresholds", {})
    verdict = im.get("verdict", "")
    worst = "".join(f"<li>{esc(w['label'])}: 目標 {esc(w['target'])} / 今回 {esc(w['value'])} → {esc(w['note'])}</li>"
                    for w in [*im.get("detailWorst", []), *im.get("worst", [])])
    pivot = "<p><strong>構造の見直しを推奨</strong>（差が遠いまま細部・構図の改善3割未満。DS-015 §4.1）</p>" if im.get("pivotRecommended") else ""
    tone_only = ("<p><strong>改善の大半が露出・彩度</strong>（色調の差だけが下がり、細部・構図の差は動いていない）。収束として記録しない。</p>"
                 if im.get("toneOnlyGain") else "")
    detail_line = (f"<p>細部・構図の差 detailGap（露出・彩度では動かない）: 変更前 {esc(dgap.get('before', '—'))} → 今回 {esc(dgap.get('after', '—'))}"
                   f"（改善率 {esc(im.get('detailImprovement', '—'))}、近い &lt; {esc(th.get('detailClose'))}、遠い ≥ {esc(th.get('detailFar'))}）</p>"
                   if dgap else "<p class='muted'>細部・構図の差は未算出（旧版の値。再生成する）</p>")
    return (
        f"<p>総合判定: <strong>{esc(VERDICT_JA.get(verdict, verdict))}</strong>（細部・構図と色調の悪い方）</p>{detail_line}"
        f"<p>色調の差 gap（露出・彩度・ポストで動く）: 変更前 {esc(gap.get('before', '—'))} → 今回 {esc(gap.get('after', '—'))}"
        f"（改善率 {esc(im.get('improvement', '—'))}、近い &lt; {esc(th.get('close'))}、遠い ≥ {esc(th.get('far'))}）</p>"
        f"{pivot}{tone_only}{'<ul>' + worst + '</ul>' if worst else ''}"
        f"<table><thead><tr><th>指標（sRGB 0-255）</th>{''.join(f'<th>{head[c]}</th>' for c in cols)}</tr></thead><tbody>{rows}</tbody></table>"
        f"<p class='muted'>scripts/env_look_preflight.py が画像から算出（手入力しない）。画像の SHA-256 を記録し、"
        f"check-env-package-review.ps1 -RequireSpatialTechGate が古い値を拒否する。どちらも想定図との差で、既存パッケージより良いかは測れない"
        f"（上の並べ比べで判断）。目の高さの草や樹冠の立体量も測れない（groundEvidence.volumeCheck と本人の目視で判断）。</p>"
    )


BASELINE_JA = {"not_below": "既存品を下回らない", "below": "既存品を下回る", "todo": "未判定"}
ROLE_JA = {"user": "本人", "independent_agent": "独立した監査", "self": "制作担当の自己判定"}


def baseline_section(m: dict) -> str:
    """Side-by-side with existing packages (scripts/env_look_preflight.py baseline)."""
    qb = m.get("qualityBaseline")
    if not qb:
        return ("<h3>既存パッケージとの並べ比べ</h3><p class='muted'>未作成（python scripts/env_look_preflight.py baseline "
                "&lt;作業フォルダ&gt;）。想定図との差の数値では、既存品より良いかは分からない。</p>")
    els = "".join(f"<tr><td>{esc(e.get('element'))}</td><td>{esc(BASELINE_JA.get(e.get('result'), e.get('result')))}</td>"
                  f"<td>{esc(e.get('note'))}</td></tr>" for e in qb.get("elements", []))
    quote = f"<blockquote>{esc(qb['userQuote'])}</blockquote>" if qb.get("userQuote") else ""
    return (
        f"<h3>既存パッケージとの並べ比べ（上段: 想定図 | 今回、下段: 既存 {esc(', '.join(qb.get('against', [])))}）</h3>"
        f"<img class='zoomable' style='max-width:100%' src='{esc(qb.get('sheet'))}' data-caption='既存パッケージとの並べ比べ'>"
        f"<p>判定: <strong>{esc(BASELINE_JA.get(qb.get('verdict'), qb.get('verdict')))}</strong>"
        f"（{esc(qb.get('reviewer') or '判定者未記入')}・{esc(ROLE_JA.get(qb.get('reviewerRole'), qb.get('reviewerRole') or '—'))}）</p>{quote}"
        + (f"<table><thead><tr><th>要素</th><th>判定</th><th>根拠</th></tr></thead><tbody>{els}</tbody></table>" if els else "")
    )


def build_html(review_dir: Path, m: dict, inventory_url: str, props3d_dir: Path, hub_url: str) -> str:
    target = m.get("targetConceptImage", "")
    before = m.get("unityBeforeImage", "")
    after = m.get("unityAfterImage", "")
    after_label = f"Unity 候補（第{len(m.get('iterations', []))}巡）"
    crops = generate_crops(review_dir, target, before, after, m.get("cropRegions", []))

    ref_photos = m.get("referenceImages", [])
    if ref_photos:
        cards = "".join(
            f'<figure><img class="zoomable" src="{esc(r["image"])}" data-caption="{esc(r.get("label", "参照実景"))}">'
            f'<figcaption><strong>{esc(r.get("label", "参照実景"))}</strong><br>'
            f'<a href="{esc(r.get("source", "#"))}" target="_blank" rel="noopener">{esc(r.get("source", ""))}</a>'
            f'<div class="muted">{esc(r.get("note", ""))}</div></figcaption></figure>'
            for r in ref_photos
        )
        ref_html = f'<div class="grid">{cards}</div>'
    else:
        refs_list = "".join(
            f'<li><strong>[{esc(r.get("range", ""))}]</strong> <a href="{esc(r.get("source", "#"))}" target="_blank" rel="noopener">{esc(r.get("source", ""))}</a> — {esc(" / ".join(r.get("takeaways", [])))}</li>'
            for r in m.get("references", [])
        )
        ref_html = f"<ul>{refs_list}</ul>"

    goals_rows = "".join(
        f"<tr><td><strong>{esc(g['item'])}</strong></td>"
        f"<td>{esc(g['target'])}</td><td>{esc(g['before'])}</td><td>{esc(g['achieved'])}</td>"
        f"<td>{status_badge(g.get('status', '改善'))}</td><td class='muted'>{esc(g.get('gap', 'なし'))}</td></tr>"
        for g in m.get("goals", [])
    )

    crop_blocks = ""
    for c in crops:
        t_src, b_src, a_src = c["files"].get("target", ""), c["files"].get("before", ""), c["files"].get("after", "")
        crop_blocks += f"""
        <div class="crop-block">
          <h3>{esc(c['title'])} <span class="muted">{esc(c['note'])}</span></h3>
          <div class="grid3">
            <figure><img class="zoomable" src="{esc(t_src)}" data-caption="{esc(c['title'])} — 完成想定図"><figcaption>完成想定図（目指した画）</figcaption></figure>
            <figure><img class="zoomable" src="{esc(b_src)}" data-caption="{esc(c['title'])} — 変更前"><figcaption>変更前（Before）</figcaption></figure>
            <figure><img class="zoomable" src="{esc(a_src)}" data-caption="{esc(c['title'])} — {after_label}"><figcaption>{after_label}</figcaption></figure>
          </div>
        </div>"""

    # Resolve 3D mesh bundles and grounded thumbnails for scene models
    scene_models = []
    for sm in m.get("sceneModels", []):
        item = dict(sm)
        mesh_id = item.get("model3dId") or item["id"]
        thumb_path = props3d_dir / "thumbs" / f"{mesh_id}.jpg"
        mesh_path = props3d_dir / "meshes" / f"{mesh_id}.js"
        item["model3dId"] = mesh_id
        item["thumb"] = to_file_url(thumb_path) if thumb_path.exists() else ""
        item["mesh3d"] = to_file_url(mesh_path) if mesh_path.exists() else ""
        scene_models.append(item)
    scene_models_json = json.dumps(scene_models, ensure_ascii=False)

    iter_parts = []
    for it in m.get("iterations", []):
        ev_img = it.get("evidenceImage")
        ev_cell = f'<img class="mini zoomable" src="{esc(ev_img)}" data-caption="Round {esc(it.get("round"))} 証拠画">' if ev_img else "—"
        kind_label = "構造ピボット" if it.get("structuralPivot") else "収束修正"
        iter_parts.append(
            f"<tr><td>Round {esc(it.get('round'))}</td><td>{esc(it.get('diagnosis'))}</td>"
            f"<td>{esc(it.get('action'))}</td><td>{kind_label}</td><td>{ev_cell}</td></tr>"
        )
    iter_rows = "".join(iter_parts)

    ground = m.get("groundEvidence", {})
    axis_cards = ""
    for axis, label in [("terrain", "地形（基準）"), ("material", "材質・樹冠（下層なし）"), ("props", "Props・接地（全部入り）")]:
        ae = ground.get(axis, {})
        if ae.get("comparisonImage"):
            axis_cards += (
                f'<figure><img class="zoomable" src="{esc(ae["comparisonImage"])}" data-caption="{label}">'
                f'<figcaption><strong>{label}</strong><div class="muted">{esc(ae.get("finding", ""))}</div></figcaption></figure>'
            )

    extra_cards = "".join(
        f'<figure><img class="zoomable" src="{esc(e["image"])}" data-caption="{esc(e["caption"])}"><figcaption>{esc(e["caption"])}</figcaption></figure>'
        for e in m.get("extraCaptures", [])
    )

    metrics = m.get("metrics", {})
    cov = ground.get("coverage", {})
    cov_str = " / ".join(f"{b['band']}: {b['measured']*100:.1f}% (目標 {b['target']*100:.0f}%)" for b in cov.get("bands", []))

    parts_rows = ""
    for pr in m.get("partsReadiness", []):
        cat_label = {"objects": "オブジェクト", "textures": "テクスチャ", "shaders": "シェーダー"}.get(pr.get("category", ""), pr.get("category", ""))
        st_val = pr.get("status", "")
        st_cls = {"reused": "ok", "extracted_shared": "good", "built_first": "good", "delegated": "mid", "not_needed": "ok"}.get(st_val, "mid")
        del_info = pr.get("delegateTarget") or pr.get("packetPath") or ""
        del_note = f"<div class='muted'>委任先: <code>{esc(del_info)}</code></div>" if del_info else ""
        parts_rows += (
            f"<tr><td><span class='tag'>{esc(cat_label)}</span></td>"
            f"<td><strong>{esc(pr.get('name'))}</strong></td>"
            f"<td><span class='badge {st_cls}'>{esc(st_val)}</span>{del_note}</td>"
            f"<td><code>{esc(pr.get('source'))}</code></td>"
            f"<td class='muted'>{esc(pr.get('notes', '—'))}</td></tr>"
        )
    parts_section = (
        f"<table><thead><tr><th>分類</th><th>部品名</th><th>調達状態</th><th>出所 / パス</th><th>備考</th></tr></thead><tbody>{parts_rows}</tbody></table>"
        if parts_rows
        else "<p class='muted'>partsReadiness 未記録（旧形式レビュー。新規提出では DS-015 §2.0 に従い記録）</p>"
    )

    spatial_tech = m.get("spatialTech", [])
    tech_badges = " ".join(f"<span class='badge good'>{esc(t)}</span>" for t in spatial_tech) if spatial_tech else ""
    prop_rows = "".join(
        f"<tr><td><code>{esc(p.get('techId', '—'))}</code></td>"
        f"<td><strong>{esc(p.get('target', ''))}</strong></td>"
        f"<td>{esc(p.get('benefit', ''))}</td>"
        f"<td class='muted'>{esc(p.get('cost', ''))}</td></tr>"
        for p in m.get("proactiveTechProposals", [])
    )
    spatial_tech_section = ""
    if tech_badges or prop_rows:
        tech_head = f"<p><strong>自律適用済み 3D 表現技術（DS-016）:</strong> {tech_badges or '—'}</p>"
        prop_tbl = (
            f"<h3>次段への能動 3D 技術提案（語彙外からの先回り提案）</h3>"
            f"<table><thead><tr><th>技術ID</th><th>適用対象</th><th>視覚・効率面の利得</th><th>コスト / 前提条件</th></tr></thead><tbody>{prop_rows}</tbody></table>"
            if prop_rows else ""
        )
        spatial_tech_section = f"<div style='margin-top:14px;'>{tech_head}{prop_tbl}</div>"

    res_rows = ""
    for rt in m.get("residualTasks", []):
        res_rows += (
            f"<tr><td><strong>{esc(rt.get('id', '—'))}</strong><div class='muted'>担当: {esc(rt.get('owner'))}</div></td>"
            f"<td><strong>目的:</strong> {esc(rt.get('purpose'))}<div class='muted'><strong>効果:</strong> {esc(rt.get('effect'))}</div></td>"
            f"<td class='muted'>{esc(rt.get('requirements'))}</td>"
            f"<td class='muted'>{esc(rt.get('currentState'))}</td>"
            f"<td>{esc(rt.get('nextMove'))}</td></tr>"
        )
    if res_rows:
        residual_section = f"<table><thead><tr><th>ID / 担当</th><th>目的・効果</th><th>完了要件</th><th>現在地</th><th>次の一手</th></tr></thead><tbody>{res_rows}</tbody></table>"
    else:
        gaps = m.get("remainingGaps", [])
        if gaps:
            residual_section = "<ul>" + "".join(f"<li>{esc(g)}</li>" for g in gaps) + "</ul>"
        else:
            residual_section = "<p class='muted'>残作業なし</p>"

    next_ep = m.get("nextEntrypoint")
    next_ep_html = (
        f"<div class='card' style='margin-top:12px;'><strong>次の導線:</strong> 担当 <code>{esc(next_ep.get('actor', '—'))}</code> ／ {esc(next_ep.get('summary', ''))}</div>"
        if isinstance(next_ep, dict)
        else ""
    )

    return f"""<!doctype html>
<html lang="ja">
<head>
<meta charset="utf-8">
<meta name="viewport" content="width=device-width, initial-scale=1">
<title>DS-015 比較レビュー: {esc(m.get('packageId'))}</title>
<style>
  :root {{
    --bg: #141714; --panel: #1d211d; --ink: #eef1ea; --muted: #aab5a2; --line: #323a31; --accent: #6da86f;
    font: 14.5px/1.6 system-ui, "Segoe UI", "Yu Gothic", sans-serif;
  }}
  * {{ box-sizing: border-box; }}
  body {{ margin: 0; background: var(--bg); color: var(--ink); }}
  .wrap {{ width: min(1320px, calc(100% - 40px)); margin-inline: auto; padding: 24px 0 64px; }}
  h1, h2, h3 {{ margin: 0 0 10px; }}
  h2 {{ margin-top: 32px; padding-bottom: 6px; border-bottom: 1px solid var(--line); }}
  h3 {{ margin-top: 18px; font-size: 1rem; }}
  a {{ color: #9cd49e; }}
  .muted {{ color: var(--muted); font-size: .88rem; }}
  .top-bar {{ display: flex; flex-wrap: wrap; justify-content: space-between; align-items: baseline; gap: 12px; margin-bottom: 16px; }}
  .meta-cards {{ display: grid; grid-template-columns: repeat(auto-fit, minmax(210px, 1fr)); gap: 10px; margin: 14px 0 22px; }}
  .card {{ background: var(--panel); border: 1px solid var(--line); border-radius: 8px; padding: 11px 14px; }}
  .card .val {{ font-size: 1.25rem; font-weight: 700; color: #b7e6b9; }}
  .grid {{ display: grid; grid-template-columns: repeat(auto-fit, minmax(360px, 1fr)); gap: 14px; }}
  .grid3 {{ display: grid; grid-template-columns: repeat(3, minmax(0, 1fr)); gap: 12px; }}
  @media (max-width: 900px) {{ .grid3 {{ grid-template-columns: 1fr; }} }}
  figure {{ margin: 0; background: var(--panel); border: 1px solid var(--line); border-radius: 8px; padding: 10px; }}
  figure img {{ width: 100%; height: auto; display: block; border-radius: 4px; }}
  img.zoomable {{ cursor: zoom-in; transition: opacity .15s; }}
  img.zoomable:hover {{ opacity: .92; }}
  figcaption {{ margin-top: 8px; font-size: .88rem; }}
  table {{ width: 100%; border-collapse: collapse; background: var(--panel); border: 1px solid var(--line); font-size: .88rem; }}
  th, td {{ padding: 9px 10px; border-bottom: 1px solid var(--line); text-align: left; vertical-align: top; }}
  th {{ background: #242a24; }}
  code {{ background: #262c25; padding: 1px 5px; border-radius: 3px; font-size: .82rem; }}
  .tag {{ display: inline-block; background: #2b352b; color: #cde6ce; padding: 2px 7px; border-radius: 4px; font-size: .78rem; }}
  .badge {{ display: inline-block; padding: 2px 8px; border-radius: 999px; font-size: .78rem; font-weight: 700; white-space: nowrap; }}
  .badge.ok {{ background: #23532c; color: #c7f7ce; }}
  .badge.good {{ background: #24486b; color: #cce6ff; }}
  .badge.mid {{ background: #5a481e; color: #ffe7a8; }}
  .badge.warn {{ background: #5e2929; color: #ffcccc; }}
  .mini {{ width: 220px; max-width: 100%; border-radius: 4px; display: block; }}
  .slider-wrap {{ background: var(--panel); border: 1px solid var(--line); border-radius: 8px; padding: 12px; }}
  .slider-head {{ display: flex; justify-content: space-between; align-items: center; gap: 8px; margin-bottom: 6px; }}
  .ba {{ position: relative; overflow: hidden; border-radius: 4px; aspect-ratio: 16 / 9; background: #000; }}
  .ba img {{ position: absolute; inset: 0; width: 100%; height: 100%; object-fit: cover; user-select: none; }}
  .ba .top-layer {{ clip-path: inset(0 50% 0 0); }}
  .ba .divider {{ position: absolute; top: 0; bottom: 0; left: 50%; width: 2px; background: #fff; box-shadow: 0 0 6px #000; pointer-events: none; }}
  .ba-label {{ position: absolute; top: 10px; padding: 3px 8px; background: rgba(0,0,0,.68); border-radius: 4px; font-size: .8rem; pointer-events: none; }}
  .ba-label.left {{ left: 10px; }}
  .ba-label.right {{ right: 10px; }}
  .slider-ctrl {{ width: 100%; margin-top: 8px; accent-color: var(--accent); }}
  .crop-block {{ margin-top: 14px; }}
  .lib-grid {{ display: grid; grid-template-columns: repeat(auto-fill, minmax(260px, 1fr)); gap: 14px; margin-top: 12px; }}
  .prop-card {{ background: var(--panel); border: 1px solid var(--line); border-radius: 8px; overflow: hidden; display: flex; flex-direction: column; }}
  .stage {{ position: relative; aspect-ratio: 1 / 1; background: #181c18; overflow: hidden; }}
  .stage img.thumb {{ width: 100%; height: 100%; object-fit: contain; display: block; cursor: pointer; transition: transform .18s; }}
  .stage img.thumb:hover {{ transform: scale(1.03); }}
  .stage img.preview {{ width: 100%; height: 100%; object-fit: contain; padding: 8px; cursor: zoom-in; background: repeating-conic-gradient(#242924 0% 25%, #1a1e1a 0% 50%) 50% / 18px 18px; }}
  .stage .placeholder {{ width: 100%; height: 100%; display: grid; place-items: center; text-align: center; padding: 14px; color: var(--muted); font-size: .85rem; }}
  .stage-hud {{ position: absolute; right: 8px; bottom: 8px; }}
  .pill {{ background: rgba(16,22,18,.82); color: #eef2ea; border: 1px solid rgba(255,255,255,.22); border-radius: 999px; padding: 3px 10px; font-size: .76rem; cursor: pointer; }}
  .pill:hover {{ background: #3b6b43; }}
  .card-body {{ padding: 10px 12px 12px; display: flex; flex-direction: column; gap: 5px; }}
  .lightbox {{ position: fixed; inset: 0; background: rgba(6,8,6,.92); display: none; flex-direction: column; align-items: center; justify-content: center; z-index: 999; padding: 20px; }}
  .lightbox.open {{ display: flex; }}
  .lb-img {{ max-width: 94vw; max-height: 82vh; border-radius: 6px; box-shadow: 0 10px 40px rgba(0,0,0,.7); cursor: zoom-out; }}
  .lb-img.actual {{ max-width: none; max-height: none; cursor: zoom-in; }}
  .lb-bar {{ display: flex; gap: 10px; align-items: center; margin-top: 10px; color: #dfe6da; font-size: .9rem; flex-wrap: wrap; justify-content: center; }}
  .lb-btn {{ background: #2a322a; color: #fff; border: 1px solid #485447; border-radius: 6px; padding: 5px 12px; cursor: pointer; font: inherit; }}
  {VC3D_CSS}
</style>
</head>
<body>
<div class="wrap">
  <div class="top-bar">
    <div>
      <h1>DS-015 目標 vs 実現レビュー: {esc(m.get('packageId'))}</h1>
      <div class="muted">通常入口: <code>{esc(m.get('entryMenu'))}</code> ／ 全画像クリックで拡大表示（←/→切替・Esc閉じる）・3Dモデルはクリックでリアルタイム自由操作</div>
    </div>
    <div><a href="{esc(hub_url)}">→ 全体進捗・部品導線ハブ</a> ／ <a href="{esc(inventory_url)}">→ 全Props 3Dライブラリ・バイオーム別一覧を開く</a></div>
  </div>

  <div class="meta-cards">
    <div class="card"><div class="muted">三角形数（最終）</div><div class="val">{metrics.get('triangles', 0):,}</div></div>
    <div class="card"><div class="muted">追加構築時間</div><div class="val">{esc(metrics.get('buildMs'))} ms</div></div>
    <div class="card"><div class="muted">地表被覆率（実測）</div><div class="val" style="font-size:1rem;">{esc(cov_str or '—')}</div></div>
    <div class="card"><div class="muted">反復・収束状態</div><div class="val">{len(m.get('iterations', []))} 巡 / {esc(m.get('stopReason'))}</div></div>
  </div>

  <h2>1. 何を目指し、どこまで実現できたか（スライダー比較・クリック拡大対応）</h2>
  <div class="grid">
    <div class="slider-wrap">
      <div class="slider-head">
        <h3 style="margin:0;">完成想定図（左） vs 今回実機（右）</h3>
        <div><button type="button" class="pill" onclick="openLightboxSrc('{esc(target)}','完成想定図（目標）')">想定図拡大</button> <button type="button" class="pill" onclick="openLightboxSrc('{esc(after)}','{after_label}')">候補拡大</button></div>
      </div>
      <div class="ba" data-slider="s1">
        <img src="{esc(after)}" alt="今回実機">
        <img class="top-layer" src="{esc(target)}" alt="完成想定図">
        <div class="divider"></div>
        <span class="ba-label left">完成想定図（目標）</span>
        <span class="ba-label right">{after_label}</span>
      </div>
      <input class="slider-ctrl" type="range" min="0" max="100" value="50" data-target="s1">
    </div>
    <div class="slider-wrap">
      <div class="slider-head">
        <h3 style="margin:0;">変更前（左） vs 今回実機（右）</h3>
        <div><button type="button" class="pill" onclick="openLightboxSrc('{esc(before)}','変更前（Before）')">変更前拡大</button> <button type="button" class="pill" onclick="openLightboxSrc('{esc(after)}','{after_label}')">候補拡大</button></div>
      </div>
      <div class="ba" data-slider="s2">
        <img src="{esc(after)}" alt="今回実機">
        <img class="top-layer" src="{esc(before)}" alt="変更前">
        <div class="divider"></div>
        <span class="ba-label left">変更前（Before）</span>
        <span class="ba-label right">{after_label}</span>
      </div>
      <input class="slider-ctrl" type="range" min="0" max="100" value="50" data-target="s2">
    </div>
  </div>
  {baseline_section(m)}

  <h2>2. 項目別：目指したこと vs 実現度マトリクス</h2>
  <table>
    <thead><tr><th>評価項目</th><th>目指したこと（理想図・実景）</th><th>変更前</th><th>今回実現したこと</th><th>達成度</th><th>残る差</th></tr></thead>
    <tbody>{goals_rows}</tbody>
  </table>
  <h3>定量比較（自動算出・完成想定図 / 変更前 / 今回）</h3>
  {metrics_section(m)}

  <h2>3. 部位別クローズアップ比較（想定図 / 変更前 / 今回実機）</h2>
  {crop_blocks}

  <h2>4. このスクショに映っている全モデル・Props 3Dライブラリ</h2>
  <p class="muted">カードをクリックするとリアルタイム WebGL 3D ビューアーが開きます（左ドラッグ: 上下左右 360° 回転・右ドラッグ/Shift: パン・ホイール: ズーム・自動回転は既定 OFF）。全バイオーム・全パッケージの網羅一覧は <a href="{esc(inventory_url)}">全Props 3Dライブラリ</a> を参照してください。</p>
  <div id="sceneModelsGrid" class="lib-grid"></div>

  <h2>5. 参照した実景写真・出典</h2>
  {ref_html}

  <h2>6. 地表3軸切り分け（地形 / 材質・樹冠 / Props）と別地点・多日照</h2>
  <div class="grid3">{axis_cards}</div>
  {f'<h3>別地点（seed 9）・遠景・多日照</h3><div class="grid">{extra_cards}</div>' if extra_cards else ''}

  <h2>7. 自律収束ループの診断・修正履歴</h2>
  <table>
    <thead><tr><th>巡</th><th>診断（理想図との乖離）</th><th>実施した修正</th><th>種別</th><th>証拠画</th></tr></thead>
    <tbody>{iter_rows}</tbody>
  </table>

  <h2>8. 部品先行チェック・3D空間表現技術（DS-015 / DS-016）</h2>
  {parts_section}
  {spatial_tech_section}

  <h2>9. 残作業・今後の課題と次の導線（6項目記録）</h2>
  {residual_section}
  {next_ep_html}
</div>

<div class="lightbox" id="lightbox">
  <div id="lbContent"></div>
  <div class="lb-bar">
    <button type="button" class="lb-btn" id="lbPrev">← 前</button>
    <span id="lbCaption"></span>
    <button type="button" class="lb-btn" id="lbActual">原寸 / フィット</button>
    <button type="button" class="lb-btn" id="lbNext">次 →</button>
    <button type="button" class="lb-btn" id="lbClose">閉じる (Esc)</button>
  </div>
</div>
{VC3D_HTML}

<script>
{VC3D_JS}
const SCENE_MODELS = {scene_models_json};
function esc(s) {{ return String(s).replace(/[&<>"']/g, c => ({{'&':'&amp;','<':'&lt;','>':'&gt;','"':'&quot;',"'":'&#39;'}}[c])); }}

const smGrid = document.getElementById('sceneModelsGrid');
smGrid.innerHTML = SCENE_MODELS.map((sm, idx) => {{
  let stageHtml = '';
  if (sm.mesh3d && sm.thumb) {{
    stageHtml = `<img class="thumb open-3d" data-idx="${{idx}}" src="${{esc(sm.thumb)}}" alt="${{esc(sm.nameJa)}}">
      <div class="stage-hud"><button type="button" class="pill open-3d" data-idx="${{idx}}">3D で閲覧</button></div>`;
  }} else if (sm.previewImage) {{
    stageHtml = `<img class="preview zoomable" src="${{esc(sm.previewImage)}}" data-caption="${{esc(sm.nameJa)}} (${{esc(sm.id)}})">
      <div class="stage-hud"><span class="pill">拡大表示</span></div>`;
  }} else {{
    stageHtml = `<div class="placeholder"><div><span class="tag">${{esc(sm.kind)}}</span><br><br>${{esc(sm.count)}}</div></div>`;
  }}
  return `<article class="prop-card">
    <div class="stage">${{stageHtml}}</div>
    <div class="card-body">
      <strong>${{esc(sm.nameJa)}}</strong>
      <div><code>${{esc(sm.id)}}</code> <span class="tag">${{esc(sm.kind)}}</span></div>
      <div class="muted">配置数: ${{esc(sm.count)}}</div>
      <div class="muted">役割: ${{esc(sm.role)}}</div>
      <div class="muted" style="font-size:.78rem;">資産: ${{esc(sm.assets)}}</div>
    </div>
  </article>`;
}}).join('');

smGrid.querySelectorAll('.open-3d').forEach(el => el.addEventListener('click', () => {{
  const sm = SCENE_MODELS[Number(el.dataset.idx)];
  window.openVC3DViewer(sm.model3dId, sm.nameJa, sm.mesh3d, `配置数: ${{sm.count}}`);
}}));

document.querySelectorAll('.slider-ctrl').forEach(input => {{
  input.addEventListener('input', () => {{
    const box = document.querySelector(`.ba[data-slider="${{input.dataset.target}}"]`);
    const pct = input.value + '%';
    box.querySelector('.top-layer').style.clipPath = `inset(0 ${{100 - input.value}}% 0 0)`;
    box.querySelector('.divider').style.left = pct;
  }});
}});

const lb = document.getElementById('lightbox');
const lbContent = document.getElementById('lbContent');
const lbCaption = document.getElementById('lbCaption');
let zoomList = [], lbIndex = -1;

function refreshZoomList() {{
  zoomList = Array.from(document.querySelectorAll('img.zoomable'));
  zoomList.forEach((img, idx) => {{ img.onclick = () => openLightboxIndex(idx); }});
}}
function openLightboxIndex(idx) {{
  lbIndex = (idx + zoomList.length) % zoomList.length;
  const img = zoomList[lbIndex];
  openLightboxSrc(img.getAttribute('src'), img.dataset.caption || img.alt || '');
}}
function openLightboxSrc(src, caption) {{
  lbContent.innerHTML = `<img class="lb-img" id="lbImg" src="${{esc(src)}}">`;
  lbCaption.textContent = caption;
  lb.classList.add('open');
}}
function closeLightbox() {{ lb.classList.remove('open'); }}

document.getElementById('lbClose').onclick = closeLightbox;
document.getElementById('lbPrev').onclick = () => {{ if (zoomList.length) openLightboxIndex(lbIndex - 1); }};
document.getElementById('lbNext').onclick = () => {{ if (zoomList.length) openLightboxIndex(lbIndex + 1); }};
document.getElementById('lbActual').onclick = () => {{ const im = document.getElementById('lbImg'); if (im) im.classList.toggle('actual'); }};
lb.addEventListener('click', e => {{ if (e.target === lb) closeLightbox(); }});
document.addEventListener('keydown', e => {{
  if (!lb.classList.contains('open')) return;
  if (e.key === 'Escape') closeLightbox();
  if (e.key === 'ArrowLeft' && zoomList.length) openLightboxIndex(lbIndex - 1);
  if (e.key === 'ArrowRight' && zoomList.length) openLightboxIndex(lbIndex + 1);
}});
refreshZoomList();
</script>
</body>
</html>
"""


def main() -> None:
    parser = argparse.ArgumentParser(description="Build DS-015 standardized review HTML page.")
    parser.add_argument("review_dir", type=Path)
    parser.add_argument("--inventory-url", default="file:///C:/Users/PLANNER007/VastCore/VastCore/docs/props-inventory.html")
    parser.add_argument("--hub-url", default="file:///D:/AI-Runs/VastCore/work-hub/index.html")
    parser.add_argument("--props3d", type=Path, default=Path("D:/AI-Runs/VastCore/props-3d"))
    parser.add_argument("--no-write-metrics", action="store_true", help="do not store imageMetrics in package-review.json")
    args = parser.parse_args()
    rdir = args.review_dir.resolve()
    manifest_path = rdir / "package-review.json"
    manifest = json.loads(manifest_path.read_text(encoding="utf-8-sig"))
    from review_gate import evaluate, describe
    result = evaluate(manifest_path)
    metrics = build_image_metrics(rdir, manifest)
    if metrics:
        manifest["imageMetrics"] = metrics
        if not args.no_write_metrics and result is None:
            manifest_path.write_text(json.dumps(manifest, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
        print(f"imageMetrics: gap {metrics['gap']} verdict={metrics['verdict']} pivotRecommended={metrics['pivotRecommended']}")
    out = rdir / "index.html"
    page = build_html(rdir, manifest, args.inventory_url, args.props3d, args.hub_url)
    if result:
        text = describe(result)
        print(text)
        links = " · ".join(f'<a href="{esc(ev["file"])}">{esc(role)}</a>'
                           for role, ev in manifest.get("reviewCase", {}).get("evidence", {}).items()
                           if ev.get("file") and ":" not in ev["file"])
        rows = []
        # Import prior comparison rows as read-only evidence, never as acceptance events.
        for prior in manifest.get("reviewCase", {}).get("priorComparisons", []):
            folder = rdir / prior["folder"]
            tiles = []
            for name in prior["shots"]:
                file = folder / name
                if file.is_file():
                    tiles.append(f'<a href="{esc(file.resolve().as_uri())}">{esc(name)}</a>')
            rows.append(f'<p>{esc(prior["label"])} · {" · ".join(tiles)}</p>')
        for row in manifest.get("reviewCase", {}).get("comparisons", []):
            tiles = []
            for role in row["roles"]:
                ev = manifest["reviewCase"]["evidence"].get(role, {})
                src = ev.get("file", "")
                if src and ":" not in src and (rdir / src).is_file():
                    tiles.append(f'<figure><a href="{esc(src)}"><img loading="lazy" width="100%" src="{esc(src)}"></a>'
                                 f'<figcaption>{esc(role)}</figcaption></figure>')
            rows.append(f'<h3>{esc(row["label"])}</h3><div class="grid3">{"".join(tiles)}</div>')
        observations = "".join(f"<li>{esc(item)}</li>" for item in result.get("issues", []))
        reasons = "、".join(dict.fromkeys(result["reasons"]))
        panel = (
            '<section style="max-width:1440px;margin:auto;padding:16px 24px;overflow-wrap:anywhere">'
            f'<h2>{esc(manifest.get("packageId"))}　指摘別の検収</h2>'
            f'<p><strong>{esc(result["next"])}</strong></p>'
            f'<p>{esc(result.get("limits", ""))}</p>'
            f'<details><summary>元の指摘・維持する景観・反証条件</summary><ol>{observations}</ol>'
            f'<p>{esc(reasons)}</p></details>'
            f'{"".join(rows)}<details><summary>証拠ファイル一覧</summary>{links}</details></section>'
        )
        page = page.replace("<body>", "<body>" + panel, 1)
    out.write_text(page, encoding="utf-8")
    print(f"Wrote {out} ({out.stat().st_size} bytes)")


if __name__ == "__main__":
    main()
