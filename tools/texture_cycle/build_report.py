"""Build a self-contained HTML verification report for a texture_cycle run.

Shows:
  1. Source image -> Delighted Seamless Albedo -> 2x2 Tiling check
  2. Generated PBR maps (NormalGL, Displacement/Height, Roughness, AO, Metallic, MaskMap)
  3. DS-012 offline pixel quality metrics (TQ101-TQ105) & static audit (TX*)
  4. Unity visual-loop Before/After comparison screenshots (when available)
"""
from __future__ import annotations

import base64
import html
import io
import json
from pathlib import Path

from PIL import Image


def _img_data_uri(path: Path, max_side: int = 512) -> str:
    img = Image.open(path)
    if max(img.size) > max_side:
        img.thumbnail((max_side, max_side), Image.Resampling.LANCZOS)
    buf = io.BytesIO()
    img.save(buf, format="PNG")
    b64 = base64.b64encode(buf.getvalue()).decode("ascii")
    return f"data:image/png;base64,{b64}"


def _tiling_preview_uri(albedo_path: Path, tile_side: int = 256) -> str:
    tile = Image.open(albedo_path).convert("RGB").resize((tile_side, tile_side), Image.Resampling.LANCZOS)
    grid = Image.new("RGB", (tile_side * 2, tile_side * 2))
    for gy in range(2):
        for gx in range(2):
            grid.paste(tile, (gx * tile_side, gy * tile_side))
    buf = io.BytesIO()
    grid.save(buf, format="PNG")
    return "data:image/png;base64," + base64.b64encode(buf.getvalue()).decode("ascii")


def render_report(
    out_html: Path,
    title: str,
    source_image: Path,
    pbr_result: dict,
    static_audit: dict | None = None,
    visual_loop_dir: Path | None = None,
) -> Path:
    files = {k: Path(v) for k, v in pbr_result.get("files", {}).items()}
    quality = pbr_result.get("quality", {})
    findings = pbr_result.get("findings", [])

    cards_html = []
    if source_image.exists():
        cards_html.append(
            f'<div class="card"><h3>Source (Nano Banana / Input)</h3>'
            f'<img src="{_img_data_uri(source_image)}" alt="source"></div>'
        )
    if "color" in files and files["color"].exists():
        cards_html.append(
            f'<div class="card"><h3>Albedo (_Color, Delighted)</h3>'
            f'<img src="{_img_data_uri(files["color"])}" alt="albedo"></div>'
        )
        if pbr_result.get("tiling", True):
            cards_html.append(
                f'<div class="card"><h3>2x2 Tiling Check</h3>'
                f'<img src="{_tiling_preview_uri(files["color"])}" alt="tiling"></div>'
            )

    label_map = [
        ("normal", "NormalGL (_NormalGL)"),
        ("height", "Height (_Displacement)"),
        ("roughness", "Roughness (_Roughness)"),
        ("occlusion", "Ambient Occlusion (_AmbientOcclusion)"),
        ("metallic", "Metallic (_Metallic)"),
        ("mask", "URP MaskMap (_MaskMap)"),
    ]
    for key, label in label_map:
        if key in files and files[key].exists():
            cards_html.append(
                f'<div class="card"><h3>{html.escape(label)}</h3>'
                f'<img src="{_img_data_uri(files[key])}" alt="{key}"></div>'
            )

    rows_html = []
    for kind, m in quality.items():
        seam = "-" if m.get("seam_ratio") is None else f"{m['seam_ratio']:.2f} (&le;1.6)"
        clip = "-" if m.get("clipped_fraction") is None else f"{m['clipped_fraction']*100:.2f}% (&le;1%)"
        rng = "-" if m.get("p1") is None else f"{m['p1']:.0f}..{m['p99']:.0f} (30..243)"
        cv = "-" if m.get("lighting_cv") is None else f"{m['lighting_cv']*100:.1f}% (&le;12%)"
        norm = "-" if m.get("normal_convention") is None else f"{m['normal_convention'].upper()} (ratio {m['normal_curl_ratio']:.2f})"
        rows_html.append(
            f"<tr><td>{html.escape(kind)}</td><td>{html.escape(m.get('file',''))}</td>"
            f"<td>{seam}</td><td>{clip}</td><td>{rng}</td><td>{cv}</td><td>{norm}</td></tr>"
        )

    findings_html = "<p class='pass'>TQ101-TQ105: PASS (0 findings)</p>"
    if findings:
        items = "".join(
            f"<li><b>[{html.escape(f['severity'].upper())}] {html.escape(f['code'])}</b> "
            f"{html.escape(f['file'])}: {html.escape(f['message'])}</li>"
            for f in findings
        )
        findings_html = f"<ul class='fail'>{items}</ul>"

    tx_html = ""
    if static_audit is not None:
        tx_status = "PASS" if static_audit.get("exit_code") == 0 else f"EXIT {static_audit.get('exit_code')}"
        tx_cls = "pass" if static_audit.get("exit_code") == 0 else "fail"
        tx_html = (
            f"<h2>Static Audit (DS-012 TX*)</h2>"
            f"<p class='{tx_cls}'>Status: {html.escape(tx_status)}</p>"
            f"<pre>{html.escape(static_audit.get('summary', ''))}</pre>"
        )

    vl_html = ""
    if visual_loop_dir and visual_loop_dir.exists():
        before_dir = visual_loop_dir / "before"
        after_dir = visual_loop_dir / "after"
        shots = sorted({p.name for p in after_dir.glob("*.png")} if after_dir.exists() else set())
        if shots:
            pair_blocks = []
            for s in shots:
                bp = before_dir / s
                ap = after_dir / s
                b_img = f'<img src="{_img_data_uri(bp, 768)}" alt="before {s}">' if bp.exists() else "<p>no before</p>"
                a_img = f'<img src="{_img_data_uri(ap, 768)}" alt="after {s}">' if ap.exists() else "<p>no after</p>"
                pair_blocks.append(
                    f"<h3>{html.escape(s)}</h3>"
                    f"<div class='pair'><div><h4>Before</h4>{b_img}</div><div><h4>After</h4>{a_img}</div></div>"
                )
            vl_html = "<h2>Unity Visual Loop (Before / After)</h2>" + "".join(pair_blocks)

    doc = f"""<!doctype html>
<html lang="ja"><head><meta charset="utf-8"><title>{html.escape(title)}</title>
<style>
body {{ font-family: system-ui, sans-serif; margin: 20px; background: #14161a; color: #e6e9ef; }}
h1, h2, h3, h4 {{ margin: 0.6em 0 0.3em; }}
.meta {{ color: #a5b0c2; font-size: 13px; margin-bottom: 16px; }}
.grid {{ display: grid; grid-template-columns: repeat(auto-fill, minmax(260px, 1fr)); gap: 12px; }}
.card {{ background: #1d2129; padding: 10px; border-radius: 6px; border: 1px solid #2d3340; }}
.card img {{ width: 100%; height: auto; display: block; border-radius: 4px; }}
.pair {{ display: grid; grid-template-columns: 1fr 1fr; gap: 12px; margin-bottom: 16px; }}
.pair img {{ width: 100%; height: auto; border-radius: 4px; border: 1px solid #2d3340; }}
table {{ border-collapse: collapse; width: 100%; margin: 12px 0; font-size: 13px; }}
th, td {{ border: 1px solid #2d3340; padding: 6px 8px; text-align: left; }}
th {{ background: #1d2129; }}
.pass {{ color: #6ee7b7; font-weight: 600; }}
.fail {{ color: #fca5a5; }}
pre {{ background: #1d2129; padding: 10px; border-radius: 6px; overflow-x: auto; font-size: 12px; }}
</style></head><body>
<h1>{html.escape(title)}</h1>
<div class="meta">Profile: {html.escape(str(pbr_result.get('profile')))} | Size: {pbr_result.get('size')}px | Tile: {pbr_result.get('tileMetres')} m | Tiling: {pbr_result.get('tiling')}</div>
<h2>Generated PBR Maps</h2>
<div class="grid">{"".join(cards_html)}</div>
<h2>Offline Pixel Quality Gate (DS-012 TQ101-TQ105)</h2>
{findings_html}
<table>
<thead><tr><th>Kind</th><th>File</th><th>Seam (TQ101)</th><th>Clip (TQ102)</th><th>p1..p99 (TQ103)</th><th>Lighting CV (TQ104)</th><th>Normal (TQ105)</th></tr></thead>
<tbody>{"".join(rows_html)}</tbody>
</table>
{tx_html}
{vl_html}
</body></html>
"""
    out_html.parent.mkdir(parents=True, exist_ok=True)
    out_html.write_text(doc, encoding="utf-8")
    return out_html
