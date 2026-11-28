"""Build a standardized DS-015 environment review HTML page from package-review.json.

Features:
    - Reference photos (sourced) -> Target concept -> Final Unity 3-column overview
    - Interactive drag sliders: (1) Target vs Final Unity, (2) Before vs Final Unity
    - Automatic side-by-side closeup crops (Target / Before / Final) via Pillow
    - Goal-vs-Achievement evaluation matrix (what was targeted, how far achieved, remaining gaps)
    - Full table of all models & props visible in the current screenshot, linked to docs/props-inventory.html
    - Ground 3-axis isolation (terrain / material / props), multi-seed & sun sweep gallery

Usage:
    python scripts/build-env-review-page.py <review_dir> [--inventory-url <url>]
"""

import argparse
import html
import json
from pathlib import Path
from PIL import Image


def esc(val) -> str:
    return html.escape(str(val if val is not None else ""))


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
        box = reg["box"]  # [x0, y0, x1, y1] fractions 0..1
        entry = {"title": reg["title"], "note": reg.get("note", ""), "files": {}}
        for key, im in imgs.items():
            w, h = im.size
            crop_box = (
                max(0, int(w * box[0])),
                max(0, int(h * box[1])),
                min(w, int(w * box[2])),
                min(h, int(h * box[3])),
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


def build_html(review_dir: Path, m: dict, inventory_url: str) -> str:
    target = m.get("targetConceptImage", "")
    before = m.get("unityBeforeImage", "")
    after = m.get("unityAfterImage", "")
    crops = generate_crops(review_dir, target, before, after, m.get("cropRegions", []))

    # Reference photo cards
    ref_photos = m.get("referenceImages", [])
    ref_html = ""
    if ref_photos:
        cards = "".join(
            f'<figure><img src="{esc(r["image"])}"><figcaption><strong>{esc(r.get("label", "参照実景"))}</strong><br>'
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

    # Goals vs achievement matrix
    goals = m.get("goals", [])
    goals_rows = "".join(
        f"<tr><td><strong>{esc(g['item'])}</strong></td>"
        f"<td>{esc(g['target'])}</td>"
        f"<td>{esc(g['before'])}</td>"
        f"<td>{esc(g['achieved'])}</td>"
        f"<td>{status_badge(g.get('status', '改善'))}</td>"
        f"<td class='muted'>{esc(g.get('gap', 'なし'))}</td></tr>"
        for g in goals
    )

    # Closeup crop rows
    crop_blocks = ""
    for c in crops:
        crop_blocks += f"""
        <div class="crop-block">
          <h3>{esc(c['title'])} <span class="muted">{esc(c['note'])}</span></h3>
          <div class="grid3">
            <figure><img src="{esc(c['files'].get('target', ''))}"><figcaption>完成想定図（目指した画）</figcaption></figure>
            <figure><img src="{esc(c['files'].get('before', ''))}"><figcaption>変更前（Before）</figcaption></figure>
            <figure><img src="{esc(c['files'].get('after', ''))}"><figcaption>今回実機（After / Round 2）</figcaption></figure>
          </div>
        </div>"""

    # Scene models/props table
    scene_models = m.get("sceneModels", [])
    model_rows = "".join(
        f"<tr><td><strong>{esc(sm['nameJa'])}</strong><br><code>{esc(sm['id'])}</code></td>"
        f"<td><span class='tag'>{esc(sm['kind'])}</span></td>"
        f"<td>{esc(sm['count'])}</td>"
        f"<td>{esc(sm['assets'])}</td>"
        f"<td>{esc(sm['role'])}</td></tr>"
        for sm in scene_models
    )

    # Iterations table
    iter_parts = []
    for it in m.get("iterations", []):
        ev_img = it.get("evidenceImage")
        ev_cell = f'<img class="mini" src="{esc(ev_img)}">' if ev_img else "—"
        kind_label = "構造ピボット" if it.get("structuralPivot") else "収束修正"
        iter_parts.append(
            f"<tr><td>Round {esc(it.get('round'))}</td>"
            f"<td>{esc(it.get('diagnosis'))}</td>"
            f"<td>{esc(it.get('action'))}</td>"
            f"<td>{kind_label}</td>"
            f"<td>{ev_cell}</td></tr>"
        )
    iter_rows = "".join(iter_parts)

    # Ground 3-axis isolation
    ground = m.get("groundEvidence", {})
    axis_cards = ""
    for axis, label in [("terrain", "地形（基準）"), ("material", "材質・樹冠（下層なし）"), ("props", "Props・接地（全部入り）")]:
        ae = ground.get(axis, {})
        if ae.get("comparisonImage"):
            axis_cards += f'<figure><img src="{esc(ae["comparisonImage"])}"><figcaption><strong>{label}</strong><div class="muted">{esc(ae.get("finding", ""))}</div></figcaption></figure>'

    # Extra gallery images
    extra_cards = "".join(
        f'<figure><img src="{esc(e["image"])}"><figcaption>{esc(e["caption"])}</figcaption></figure>'
        for e in m.get("extraCaptures", [])
    )

    metrics = m.get("metrics", {})
    cov = ground.get("coverage", {})
    cov_str = " / ".join(f"{b['band']}: {b['measured']*100:.1f}% (目標 {b['target']*100:.0f}%)" for b in cov.get("bands", []))

    return f"""<!doctype html>
<html lang="ja">
<head>
<meta charset="utf-8">
<meta name="viewport" content="width=device-width, initial-scale=1">
<title>DS-015 比較レビュー: {esc(m.get('packageId'))}</title>
<style>
  :root {{
    --bg: #141714;
    --panel: #1d211d;
    --ink: #eef1ea;
    --muted: #aab5a2;
    --line: #323a31;
    --accent: #6da86f;
    font: 14.5px/1.6 system-ui, "Segoe UI", "Yu Gothic", sans-serif;
  }}
  * {{ box-sizing: border-box; }}
  body {{ margin: 0; background: var(--bg); color: var(--ink); }}
  .wrap {{ width: min(1320px, calc(100% - 40px)); margin-inline: auto; padding: 24px 0 60px; }}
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
  .ba {{ position: relative; overflow: hidden; border-radius: 4px; aspect-ratio: 16 / 9; background: #000; }}
  .ba img {{ position: absolute; inset: 0; width: 100%; height: 100%; object-fit: cover; user-select: none; }}
  .ba .top-layer {{ clip-path: inset(0 50% 0 0); }}
  .ba .divider {{ position: absolute; top: 0; bottom: 0; left: 50%; width: 2px; background: #fff; box-shadow: 0 0 6px #000; pointer-events: none; }}
  .ba-label {{ position: absolute; top: 10px; padding: 3px 8px; background: rgba(0,0,0,.68); border-radius: 4px; font-size: .8rem; pointer-events: none; }}
  .ba-label.left {{ left: 10px; }}
  .ba-label.right {{ right: 10px; }}
  .slider-ctrl {{ width: 100%; margin-top: 8px; accent-color: var(--accent); }}
  .crop-block {{ margin-top: 14px; }}
</style>
</head>
<body>
<div class="wrap">
  <div class="top-bar">
    <div>
      <h1>DS-015 目標 vs 実現レビュー: {esc(m.get('packageId'))}</h1>
      <div class="muted">通常入口: <code>{esc(m.get('entryMenu'))}</code> ／ 撮影条件: {esc(ground.get('captureConditions', ''))}</div>
    </div>
    <div><a href="{esc(inventory_url)}">→ 全Props バイオーム・パッケージ別一覧を開く</a></div>
  </div>

  <div class="meta-cards">
    <div class="card"><div class="muted">三角形数（最終）</div><div class="val">{metrics.get('triangles', 0):,}</div></div>
    <div class="card"><div class="muted">追加構築時間</div><div class="val">{esc(metrics.get('buildMs'))} ms</div></div>
    <div class="card"><div class="muted">地表被覆率（実測）</div><div class="val" style="font-size:1rem;">{esc(cov_str or '—')}</div></div>
    <div class="card"><div class="muted">反復・収束状態</div><div class="val">{len(m.get('iterations', []))} 巡 / {esc(m.get('stopReason'))}</div></div>
  </div>

  <h2>1. 何を目指し、どこまで実現できたか（スライダー比較）</h2>
  <div class="grid">
    <div class="slider-wrap">
      <h3>完成想定図（左） vs 今回実機（右）</h3>
      <div class="ba" data-slider="s1">
        <img src="{esc(after)}" alt="今回実機">
        <img class="top-layer" src="{esc(target)}" alt="完成想定図">
        <div class="divider"></div>
        <span class="ba-label left">完成想定図（目標）</span>
        <span class="ba-label right">今回実機（Round 2）</span>
      </div>
      <input class="slider-ctrl" type="range" min="0" max="100" value="50" data-target="s1">
    </div>
    <div class="slider-wrap">
      <h3>変更前（左） vs 今回実機（右）</h3>
      <div class="ba" data-slider="s2">
        <img src="{esc(after)}" alt="今回実機">
        <img class="top-layer" src="{esc(before)}" alt="変更前">
        <div class="divider"></div>
        <span class="ba-label left">変更前（Before）</span>
        <span class="ba-label right">今回実機（Round 2）</span>
      </div>
      <input class="slider-ctrl" type="range" min="0" max="100" value="50" data-target="s2">
    </div>
  </div>

  <h2>2. 項目別：目指したこと vs 実現度マトリクス</h2>
  <table>
    <thead><tr><th>評価項目</th><th>目指したこと（理想図・実景）</th><th>変更前</th><th>今回実現したこと</th><th>達成度</th><th>残る差</th></tr></thead>
    <tbody>{goals_rows}</tbody>
  </table>

  <h2>3. 部位別クローズアップ比較（想定図 / 変更前 / 今回実機）</h2>
  {crop_blocks}

  <h2>4. このスクショに映っている全モデル・Props 一覧</h2>
  <p class="muted">画面内の実モデル FBX・CC0 枝葉カード・下層植生・林床地被の全内訳です。プロジェクト全体のバイオーム・パッケージ別一覧は <a href="{esc(inventory_url)}">全Props一覧</a> を参照してください。</p>
  <table>
    <thead><tr><th>モデル / Props 名（ID）</th><th>表現方式</th><th>配置数（seed 8）</th><th>使用アセット・テクスチャ・出典</th><th>画面内の役割・位置</th></tr></thead>
    <tbody>{model_rows}</tbody>
  </table>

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
</div>
<script>
document.querySelectorAll('.slider-ctrl').forEach(input => {{
  input.addEventListener('input', () => {{
    const box = document.querySelector(`.ba[data-slider="${{input.dataset.target}}"]`);
    const pct = input.value + '%';
    box.querySelector('.top-layer').style.clipPath = `inset(0 ${{100 - input.value}}% 0 0)`;
    box.querySelector('.divider').style.left = pct;
  }});
}});
</script>
</body>
</html>
"""


def main() -> None:
    parser = argparse.ArgumentParser(description="Build DS-015 standardized review HTML page.")
    parser.add_argument("review_dir", type=Path)
    parser.add_argument("--inventory-url", default="file:///C:/Users/PLANNER007/VastCore/VastCore/docs/props-inventory.html")
    args = parser.parse_args()
    rdir = args.review_dir.resolve()
    manifest = json.loads((rdir / "package-review.json").read_text(encoding="utf-8-sig"))
    out = rdir / "index.html"
    out.write_text(build_html(rdir, manifest, args.inventory_url), encoding="utf-8")
    print(f"Wrote {out} ({out.stat().st_size} bytes)")


if __name__ == "__main__":
    main()
