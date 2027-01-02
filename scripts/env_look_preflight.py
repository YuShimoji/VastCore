"""Round 0 structural-ceiling preflight and quantitative look comparison (DS-016 §4.4).

All agents (Codex / Claude Code / Antigravity) run the same commands, so first-pass quality
does not depend on which agent or which prompt wording started the work.

Usage:
    # 1. Before Round 1: create/extend package-review.json with the Round 0 checklist,
    #    auto-fill the quantitative anchor from the target image, and list the shared
    #    techniques and tested decisions that already exist.
    python scripts/env_look_preflight.py round0 <review_dir> [--target target.png] [--package-id ID] [--keywords grass,cloud]

    # 2. Look-Dev loop (1 view, 1 sun angle): compare any candidate capture with the target.
    python scripts/env_look_preflight.py compare <review_dir> <candidate.png> [--target target.png]

    # 3. Before review: write imageMetrics (target / before / after) into package-review.json.
    #    scripts/build-env-review-page.py also does this and shows the table on the page.
    python scripts/env_look_preflight.py metrics <review_dir>

    # 4. Before returning: put the result next to the existing packages (target | result | others)
    #    and record whether it is below them in qualityBaseline.
    python scripts/env_look_preflight.py baseline <review_dir> [--against <other_review_dir> ...]

The metric set is fixed (no choosing the metrics that happen to match), the image hashes are
stored, and scripts/check-env-package-review.ps1 -RequireSpatialTechGate rejects stale or
hand-written values. Two gaps are kept apart: the tone gap (exposure, contrast, saturation; post
processing moves it) and the detail gap (tone-normalized detail per band and layout; exposure does
not move it). Neither ranks packages against each other: AlpineRiver (2026-11-30) had the smallest
tone gap of all packages while the user judged it the weakest, so the side-by-side baseline decides.
"""

from __future__ import annotations

import argparse
import hashlib
import json
import re
import sys
from pathlib import Path

import numpy as np
from PIL import Image, ImageDraw, ImageFilter

GENERATOR = "scripts/env_look_preflight.py"
METRICS_VERSION = 2
RUNS_ROOT = Path(r"D:\AI-Runs\VastCore")
REPO_ROOT = Path(__file__).resolve().parent.parent
SHARED_HLSL = [
    "Assets/Resources/RegionMap3D/VastcoreSurfaceTech.hlsl",
    "Assets/Resources/RegionMap3D/RegionAtmosphere.hlsl",
]
READINESS = "docs/02_design/environment-readiness.json"

# A collage target sets "targetConceptCrop": [x0, y0, x1, y1] (0-1) in package-review.json.
# Gap thresholds were calibrated on D:/AI-Runs/VastCore/cumulonimbus-realism
# (flat split-box Round 2 = far, unified HDR Round 4 = partial: dark end and contrast short).
CLOSE_GAP = 0.06
FAR_GAP = 0.15
# Detail gap thresholds, calibrated on 2026-11-30 reviews: grassland multibiome final 0.116,
# Stage 9 town round 2 0.140, woodland forest 0.192 (close); cumulonimbus Round 1 0.620 -> Round 4
# 0.374 and AlpineRiver Round 1 0.552 -> Round 5 0.369 (partial); RuralCoastal 0.53-0.78 (far).
DETAIL_CLOSE = 0.20
DETAIL_FAR = 0.40

ROUND0_CHECKS = {
    "geometry": "ジオメトリ／ボリューム構造：分割ボックス・単枚板・低ポリで自己影や立体の輪郭が出ない構造になっていないか",
    "shaderWiring": "シェーダー物理配線：Albedo単枚・Lambert・定数アンビエントのままでないか（フルPBR・IBL・HeightBlend・落影）",
    "postProcess": "ポストプロセス・URP連携：対象シーンで ACES・HDR・DepthNormals・DBuffer Decal が切れていないか",
    "quantAnchor": "定量アンカー：完成想定図から輝度・コントラスト・細部量の目標値を決めたか（target から自動算出）",
}
ROUND0_STATUSES = ("todo", "ok", "ceiling", "not_applicable")

METRIC_LABELS = {
    "p5": ("暗部（p5）", "暗部が浅い（黒が締まらない）", "暗部が沈みすぎ"),
    "p50": ("中央輝度（p50）", "全体が明るすぎ", "全体が暗すぎ"),
    "p95": ("明部（p95）", "明部が飛びすぎ", "明部が伸びない"),
    "p99": ("ハイライト（p99）", "ハイライトが強すぎ", "ハイライトが伸びない"),
    "std": ("コントラスト（std）", "コントラストが強すぎ", "コントラスト不足（平坦）"),
    "grad": ("細部量（勾配平均）", "細部・ノイズが多すぎ", "細部・立体の起伏が足りない"),
    "sat": ("彩度（平均）", "彩度が高すぎ", "彩度が低すぎ"),
    "bandTop": ("上1/3の輝度", "上部が明るすぎ", "上部が暗すぎ"),
    "bandMid": ("中1/3の輝度", "中部が明るすぎ", "中部が暗すぎ"),
    "bandBottom": ("下1/3の輝度", "下部（地表）が明るすぎ", "下部（地表）が暗すぎ"),
}


def sha256(path: Path) -> str:
    h = hashlib.sha256()
    with path.open("rb") as f:
        for chunk in iter(lambda: f.read(1 << 20), b""):
            h.update(chunk)
    return h.hexdigest().upper()


def _luma(rgb: np.ndarray) -> np.ndarray:
    return 0.2126 * rgb[..., 0] + 0.7152 * rgb[..., 1] + 0.0722 * rgb[..., 2]


DIAGRAM_FLAT = 0.6  # share of exactly flat pixels: diagrams ~0.86, renders/photos <= 0.4


def _open(path: Path, box: list | None = None) -> Image.Image:
    im = Image.open(path).convert("RGB")
    if box:
        w, h = im.size
        im = im.crop((int(w * box[0]), int(h * box[1]), int(w * box[2]), int(h * box[3])))
    return im


def image_stats(path: Path, box: list | None = None) -> dict:
    """Fixed metric set on 8-bit sRGB values (0-255). Gradient is measured at 800 px width so
    resolution does not change the detail figure. box crops a panel of a collage target."""
    im = _open(path, box)
    if im.width != 800:
        im = im.resize((800, max(1, round(im.height * 800 / im.width))), Image.Resampling.BILINEAR)
    rgb = np.asarray(im).astype(np.float32)
    lum = _luma(rgb)
    mx, mn = rgb.max(axis=2), rgb.min(axis=2)
    sat = np.where(mx > 0, (mx - mn) / np.maximum(mx, 1e-6), 0.0) * 255.0
    dx, dy = np.abs(np.diff(lum, axis=1)), np.abs(np.diff(lum, axis=0))
    gx, gy = dx.mean(), dy.mean()
    flat = float(((dx[:-1, :] < 0.75) & (dy[:, :-1] < 0.75)).mean())
    h = lum.shape[0]
    thirds = [lum[: h // 3], lum[h // 3: 2 * h // 3], lum[2 * h // 3:]]
    p5, p50, p95, p99 = (float(np.percentile(lum, q)) for q in (5, 50, 95, 99))
    r = lambda v: round(float(v), 2)  # noqa: E731
    return {
        "p5": r(p5), "p50": r(p50), "p95": r(p95), "p99": r(p99),
        "std": r(lum.std()), "span": r(p95 - p5), "grad": r((gx + gy) / 2), "sat": r(sat.mean()),
        "bandTop": r(np.median(thirds[0])), "bandMid": r(np.median(thirds[1])), "bandBottom": r(np.median(thirds[2])),
        "flat": r(flat),
    }


def _thumb(path: Path, box: list | None = None) -> np.ndarray:
    im = _open(path, box).resize((48, 27), Image.Resampling.BOX)
    return _luma(np.asarray(im).astype(np.float32)).ravel()


def compare_stats(target: dict, cand: dict) -> tuple[float, list[dict]]:
    """Mean normalized error over the fixed metric set (each term capped at 1)."""
    scale = {
        "p5": 255.0, "p50": 255.0, "p95": 255.0, "p99": 255.0,
        "bandTop": 255.0, "bandMid": 255.0, "bandBottom": 255.0, "sat": 255.0,
        "std": max(target["std"], 1.0), "grad": max(target["grad"], 0.5),
    }
    terms = []
    for key, s in scale.items():
        diff = cand[key] - target[key]
        err = min(abs(diff) / s, 1.0)
        label, too_high, too_low = METRIC_LABELS[key]
        terms.append({"metric": key, "label": label, "target": target[key], "value": cand[key],
                      "error": round(err, 3), "note": too_high if diff > 0 else too_low})
    gap = float(np.mean([t["error"] for t in terms]))
    terms.sort(key=lambda t: t["error"], reverse=True)
    return round(gap, 3), terms


def verdict_of(gap: float) -> str:
    return "close" if gap < CLOSE_GAP else ("partial" if gap < FAR_GAP else "far")


VERDICT_JA = {"close": "近い", "partial": "一部の差", "far": "遠い（構造の見直し候補）",
              "not_comparable": "比較不能（目標が図面・説明図で、同じ視点の絵ではない）"}


def layout_corr(a: Path, b: Path, box: list | None = None) -> float:
    x, y = _thumb(a, box), _thumb(b)
    if x.std() < 1e-6 or y.std() < 1e-6:
        return 0.0
    return round(float(np.corrcoef(x, y)[0, 1]), 3)


# Where the picture is wrong. Whole-image means hid an ultramarine sky and a lower half crushed to black
# (Highland sky 74, Basalt 77% crushed, 2027-01-03) while the package was reported as achieved.
REGION_FAR = 20.0     # CIE76 distance of a cell's mean colour from the same cell of the target
REGION_CRUSHED = 0.25  # extra share of near-black pixels (L* < 10) in a cell
REGION_ROWS, REGION_COLS = ("上", "中", "下"), ("左端", "左寄り", "右寄り", "右端")


def _cells(path: Path, box: list | None = None) -> tuple[np.ndarray, np.ndarray]:
    x = np.asarray(_open(path, box).resize((400, 300), Image.BOX), float) / 255
    x = np.where(x <= 0.04045, x / 12.92, ((x + 0.055) / 1.055) ** 2.4)
    xyz = x @ np.array([[0.4124, 0.3576, 0.1805], [0.2126, 0.7152, 0.0722], [0.0193, 0.1192, 0.9505]]).T
    xyz = xyz / np.array([0.9505, 1.0, 1.089])
    f = np.where(xyz > 0.008856, np.cbrt(xyz), 7.787 * xyz + 16 / 116)
    lab = np.stack([116 * f[..., 1] - 16, 500 * (f[..., 0] - f[..., 1]), 200 * (f[..., 1] - f[..., 2])], -1)
    return lab.reshape(3, 100, 4, 100, 3).mean((1, 3)), (lab[..., 0] < 10).reshape(3, 100, 4, 100).mean((1, 3))


def region_gap(target: Path, candidate: Path, box: list | None = None) -> dict:
    """Colour distance per cell of a 3x4 grid, and the cells a reader would point at."""
    (a, ca), (b, cb) = _cells(target, box), _cells(candidate)
    dist, crushed = np.sqrt(((a - b) ** 2).sum(-1)), cb - ca
    far = [{"cell": REGION_ROWS[r] + REGION_COLS[c], "deltaE": round(float(dist[r, c]), 1),
            "crushed": round(float(max(crushed[r, c], 0)), 2)}
           for r in range(3) for c in range(4) if dist[r, c] > REGION_FAR or crushed[r, c] > REGION_CRUSHED]
    far.sort(key=lambda e: -(e["deltaE"] + 100 * e["crushed"]))
    return {"mean": round(float(dist.mean()), 1), "max": round(float(dist.max()), 1), "far": far}


DETAIL_LABELS = {
    "gradTop": ("上1/3の輪郭・起伏（色調補正後）", "上部の細部が多すぎ", "上部（空・遠景）の起伏が足りない"),
    "gradMid": ("中1/3の輪郭・起伏（色調補正後）", "中景の細部が多すぎ", "中景（林・岩壁）の輪郭が足りない"),
    "gradBottom": ("下1/3の輪郭・起伏（色調補正後）", "近景の細部が多すぎ", "近景（地表・岩）の起伏が足りない"),
    "texMid": ("中1/3の細かな質感（色調補正後）", "中景の質感がざらつきすぎ", "中景の質感が平ら・ぼけている"),
    "texBottom": ("下1/3の細かな質感（色調補正後）", "近景の質感がざらつきすぎ", "近景の材質が平ら・ぼけている"),
    "layout": ("構図（明暗の配置）", "", "明暗の配置が想定図と違う（視点・地形・主役の位置）"),
}


def detail_stats(path: Path, box: list | None = None) -> dict:
    """Tone-normalized detail: luminance is z-scored before measuring, so exposure, contrast and
    saturation changes do not move these values. grad* = mean gradient per third, tex* = fine
    residual against a 3 px box blur (material grain) in the middle and lower thirds."""
    im = _open(path, box)
    im = im.resize((800, max(3, round(im.height * 800 / im.width))), Image.Resampling.BILINEAR)
    lum = _luma(np.asarray(im).astype(np.float32))
    mean, std = lum.mean(), max(float(lum.std()), 1e-3)
    blur = np.asarray(Image.fromarray(np.clip(lum, 0, 255).astype(np.uint8), "L")
                      .filter(ImageFilter.BoxBlur(3))).astype(np.float32)
    z, zb = (lum - mean) / std, (blur - mean) / std
    grad = (np.abs(np.diff(z, axis=1))[:-1, :] + np.abs(np.diff(z, axis=0))[:, :-1]) / 2
    tex = np.abs(z - zb)
    h, ht = grad.shape[0], tex.shape[0]
    r = lambda v: round(float(v), 4)  # noqa: E731
    return {
        "gradTop": r(grad[: h // 3].mean()), "gradMid": r(grad[h // 3: 2 * h // 3].mean()),
        "gradBottom": r(grad[2 * h // 3:].mean()),
        "texMid": r(tex[ht // 3: 2 * ht // 3].mean()), "texBottom": r(tex[2 * ht // 3:].mean()),
    }


def compare_detail(target: dict, cand: dict, corr: float) -> tuple[float, list[dict]]:
    """Mean relative error of the tone-normalized detail terms plus layout (1 - correlation)."""
    terms = []
    for key in ("gradTop", "gradMid", "gradBottom", "texMid", "texBottom"):
        diff = cand[key] - target[key]
        err = min(abs(diff) / max(target[key], 1e-3), 1.0)
        label, too_high, too_low = DETAIL_LABELS[key]
        terms.append({"metric": key, "label": label, "target": target[key], "value": cand[key],
                      "error": round(err, 3), "note": too_high if diff > 0 else too_low})
    label, _, low = DETAIL_LABELS["layout"]
    terms.append({"metric": "layout", "label": label, "target": 1.0, "value": corr,
                  "error": round(min(1.0, max(0.0, 1.0 - corr)), 3), "note": low})
    gap = float(np.mean([t["error"] for t in terms]))
    terms.sort(key=lambda t: t["error"], reverse=True)
    return round(gap, 3), terms


def detail_verdict_of(gap: float) -> str:
    return "close" if gap < DETAIL_CLOSE else ("partial" if gap < DETAIL_FAR else "far")


_RANK = {"close": 0, "partial": 1, "far": 2}


def resolve(review_dir: Path, rel: str | None) -> Path | None:
    if not rel:
        return None
    p = Path(rel)
    p = p if p.is_absolute() else (review_dir / p)
    return p.resolve() if p.is_file() else None


def build_image_metrics(review_dir: Path, m: dict) -> dict | None:
    paths = {
        "target": resolve(review_dir, m.get("targetConceptImage")),
        "before": resolve(review_dir, m.get("unityBeforeImage")),
        "after": resolve(review_dir, m.get("unityAfterImage")),
    }
    if not paths["target"] or not paths["after"]:
        return None
    images, gaps, dgaps, regions, worst, dworst = {}, {}, {}, {}, [], []
    box = m.get("targetConceptCrop")
    tstats = image_stats(paths["target"], box)
    tdet = detail_stats(paths["target"], box)
    for key, p in paths.items():
        if not p:
            continue
        stats = tstats if key == "target" else image_stats(p)
        det = tdet if key == "target" else detail_stats(p)
        images[key] = {"path": m.get({"target": "targetConceptImage", "before": "unityBeforeImage",
                                      "after": "unityAfterImage"}[key]), "sha256": sha256(p), **stats, "detail": det}
        if key == "target" and box:
            images[key]["crop"] = box
        if key != "target":
            gaps[key], terms = compare_stats(tstats, stats)
            corr = layout_corr(paths["target"], p, box)
            images[key]["layoutCorr"] = corr
            dgaps[key], dterms = compare_detail(tdet, det, corr)
            regions[key] = region_gap(paths["target"], p, box)
            if key == "after":
                worst = [t for t in terms[:3] if t["error"] >= 0.05]
                dworst = [t for t in dterms[:3] if t["error"] >= 0.1]
    rel = lambda g: round((g["before"] - g["after"]) / g["before"], 3) if g.get("before") else None  # noqa: E731
    improvement, detail_improvement = rel(gaps), rel(dgaps)
    tone_verdict, detail_verdict = verdict_of(gaps["after"]), detail_verdict_of(dgaps["after"])
    verdict = max(tone_verdict, detail_verdict, key=_RANK.get)
    if tstats["flat"] >= DIAGRAM_FLAT:
        verdict, worst, dworst = "not_comparable", [], []
    # Structure is judged by the detail gap: exposure tweaks lower only the tone gap.
    pivot = verdict == "far" and (detail_improvement is None or detail_improvement < 0.3)
    tone_only = (improvement is not None and detail_improvement is not None
                 and improvement >= 0.2 and detail_improvement < 0.1)
    return {
        "generator": GENERATOR, "version": METRICS_VERSION,
        "thresholds": {"close": CLOSE_GAP, "far": FAR_GAP, "detailClose": DETAIL_CLOSE, "detailFar": DETAIL_FAR},
        "images": images, "gap": gaps, "improvement": improvement, "toneVerdict": tone_verdict,
        "detailGap": dgaps, "detailImprovement": detail_improvement, "detailVerdict": detail_verdict,
        "verdict": verdict, "pivotRecommended": pivot, "toneOnlyGain": tone_only,
        "worst": worst, "detailWorst": dworst, "regionGap": regions,
    }


def load_manifest(review_dir: Path) -> tuple[Path, dict]:
    path = review_dir / "package-review.json"
    if path.is_file():
        return path, json.loads(path.read_text(encoding="utf-8-sig"))
    return path, {}


def save_manifest(path: Path, m: dict) -> None:
    path.write_text(json.dumps(m, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")


def shared_inventory() -> list[str]:
    lines = []
    for rel in SHARED_HLSL:
        p = REPO_ROOT / rel
        if not p.is_file():
            continue
        names = re.findall(r"^(?:float[234]?|half[234]?|void|float3x3)\s+(\w+)\s*\(", p.read_text(encoding="utf-8", errors="replace"), re.M)
        lines.append(f"  {rel}: {', '.join(dict.fromkeys(names))}")
    return lines


def tested_decisions(keywords: list[str]) -> list[str]:
    """Tested decisions live in environment-readiness.json testedDecisions (not size-capped and
    not evicted to docs/archive/). Filter by tag or by any word in the row."""
    p = REPO_ROOT / READINESS
    if not p.is_file():
        return []
    rows = json.loads(p.read_text(encoding="utf-8-sig")).get("testedDecisions", [])
    if keywords:
        kws = [k.lower() for k in keywords]
        rows = [r for r in rows if any(k in " ".join([*r.get("tags", []), r.get("method", ""), r.get("decision", "")]).lower() for k in kws)]
    return [f"  {r['id']} {r['method'][:70]} → {r['decision'][:90]}" for r in rows]


def cmd_round0(args: argparse.Namespace) -> int:
    rdir = args.review_dir.resolve()
    rdir.mkdir(parents=True, exist_ok=True)
    path, m = load_manifest(rdir)
    if args.package_id:
        m.setdefault("packageId", args.package_id)
    if args.target:
        m["targetConceptImage"] = args.target
    pre = m.setdefault("round0Preflight", {})
    for key in ROUND0_CHECKS:
        pre.setdefault(key, {"status": "todo", "note": ""})
    target = resolve(rdir, m.get("targetConceptImage"))
    if target:
        stats = image_stats(target, m.get("targetConceptCrop"))
        qa = pre["quantAnchor"]
        qa["targets"] = {k: stats[k] for k in ("p5", "p50", "p95", "p99", "std", "grad", "bandBottom")}
        qa["targetSha256"] = sha256(target)
        if stats["flat"] >= DIAGRAM_FLAT:
            qa["status"] = "ceiling"
            qa["note"] = "完成想定図が図面・説明図（平坦画素の割合が大きい）。同じ視点の絵を先に描く（DS-015 §3）"
        elif qa.get("status") in (None, "", "todo"):
            qa["status"] = "ok"
            qa["note"] = f"{m['targetConceptImage']} から自動算出（{GENERATOR} round0）"
    save_manifest(path, m)

    print(f"Round 0 preflight: {path}")
    for key, question in ROUND0_CHECKS.items():
        entry = pre[key]
        print(f"  [{entry.get('status', 'todo'):>14}] {key}: {question}")
        if entry.get("note"):
            print(f"                   note: {entry['note']}")
    if not target:
        print("  ! targetConceptImage が無い。完成想定図を先に用意し --target で指定する（DS-015 §3）。")
    print("\n判定の書き方: 各項目の status を ok / ceiling（天井を塞ぐ構造欠陥あり）/ not_applicable にし、note に根拠を1行。")
    print("geometry・shaderWiring・postProcess は ok／ceiling の根拠画像 evidenceImage を必須とする（geometry=単色表示、")
    print("shaderWiring=物を外した材質だけの画、postProcess=ポスト入切）。画を見ずに ok と書かない（2026-11-30 AlpineRiver）。")
    print("ceiling が1つでもあれば Round 1 から構造刷新（iterations[0].structuralPivot=true）で始める。数値の微調整から入らない。")
    print("\n既にある共有の技法（使う前に作り直さない。DS-016 §3 のレシピ）:")
    for ln in shared_inventory():
        print(ln)
    kws = [k.strip() for k in (args.keywords or "").split(",") if k.strip()]
    rows = tested_decisions(kws)
    print(f"\n検証済みの判断（environment-readiness.json testedDecisions。同条件で繰り返さない）{'・絞込 ' + ','.join(kws) if kws else ''}: {len(rows)} 行")
    for ln in rows[:15]:
        print(ln)
    print("\nLook-Dev の回し方: 1視点・1太陽角で撮り `compare` で目標との差を見る。収束後にだけ全視点・太陽4角・PlayMode を1回撮る。")
    open_items = [k for k in ROUND0_CHECKS if pre[k].get("status") == "todo"]
    return 1 if open_items and args.strict else 0


def _print_compare(gap: float, terms: list[dict], dgap: float, dterms: list[dict]) -> None:
    print(f"細部・構図の差 detailGap={dgap:.3f} → {VERDICT_JA[detail_verdict_of(dgap)]}"
          f"（close<{DETAIL_CLOSE}, far≥{DETAIL_FAR}。露出・彩度では動かない。構造の改善はこちらで判断）")
    for t in dterms[:4]:
        print(f"  {t['label']}: 目標 {t['target']} / 候補 {t['value']}  誤差 {t['error']:.3f}  {t['note'] if t['error'] >= 0.1 else ''}")
    print(f"色調の差 gap={gap:.3f} → {VERDICT_JA[verdict_of(gap)]}（close<{CLOSE_GAP}, far≥{FAR_GAP}。露出・彩度・ポストで動く）")
    for t in terms[:4]:
        print(f"  {t['label']}: 目標 {t['target']} / 候補 {t['value']}  誤差 {t['error']:.3f}  {t['note'] if t['error'] >= 0.05 else ''}")
    print("注: どちらも想定図との差で、既存パッケージより良いかは測れない。返却前に baseline で並べて見る。")


def cmd_compare(args: argparse.Namespace) -> int:
    rdir = args.review_dir.resolve()
    _, m = load_manifest(rdir)
    target = resolve(rdir, args.target or m.get("targetConceptImage"))
    cand = resolve(rdir, str(args.candidate))
    if not target or not cand:
        print("ERROR: target または candidate の画像が見つからない", file=sys.stderr)
        return 2
    box = None if args.target else m.get("targetConceptCrop")
    tstats = image_stats(target, box)
    if tstats["flat"] >= DIAGRAM_FLAT:
        print(f"ERROR: {VERDICT_JA['not_comparable']}（flat={tstats['flat']}）", file=sys.stderr)
        return 3
    gap, terms = compare_stats(tstats, image_stats(cand))
    dgap, dterms = compare_detail(detail_stats(target, box), detail_stats(cand), layout_corr(target, cand, box))
    _print_compare(gap, terms, dgap, dterms)
    region = region_gap(target, cand, box)
    print(f"部位差: 平均 {region['mean']} / 最大 {region['max']}（{REGION_FAR:.0f} 超か黒潰れ {REGION_CRUSHED:.0%} 超の部位 {len(region['far'])}）")
    for e in region["far"]:
        print(f"  {e['cell']}: 色差 {e['deltaE']} 黒潰れ {e['crushed']:.0%}")
    return 0


BASELINE_VERDICTS = ("not_below", "below")
BASELINE_ROLES = ("user", "independent_agent", "self")


def _quality_baselines() -> list[tuple[str, Path]]:
    """Latest images of biomes whose parts all meet the target in environment-readiness.json.

    These are the project's accepted quality floor; the environment-packages folder alone holds
    only unassessed prop packages, which made a weak result look fine (AlpineRiver, 2026-11-30)."""
    path = REPO_ROOT / "docs" / "02_design" / "environment-readiness.json"
    try:
        biomes = json.loads(path.read_text(encoding="utf-8-sig")).get("biomes", [])
    except (OSError, ValueError):
        return []
    out = []
    for b in biomes:
        parts = (b.get("parts") or {}).values()
        if not parts or any((p.get("quality") or {}).get("status") != "meets_target" for p in parts):
            continue
        img = Path(((b.get("latestReview") or {}).get("image")) or "")
        if img.is_file():
            out.append((f"BASELINE {b.get('id')}", img))
    return out


def _existing_packages(self_dir: Path) -> list[tuple[str, Path]]:
    """Accepted quality baselines first, then other environment packages (converged, then newest)."""
    found = []
    for mp in (RUNS_ROOT / "environment-packages").glob("**/package-review.json"):
        d = mp.parent
        if d.resolve() == self_dir or "ground-refinement" in d.parts:
            continue
        try:
            om = json.loads(mp.read_text(encoding="utf-8-sig"))
        except (OSError, ValueError):
            continue
        img = resolve(d, om.get("unityAfterImage"))
        if img:
            found.append((om.get("stopReason") != "converged", -mp.stat().st_mtime, om.get("packageId") or d.name, img))
    return _quality_baselines() + [(name, img) for _, _, name, img in sorted(found)]


def _tile(path: Path, label: str, w: int, h: int, box: list | None = None) -> Image.Image:
    im = _open(path, box)
    scale = min(w / im.width, h / im.height)
    im = im.resize((max(1, int(im.width * scale)), max(1, int(im.height * scale))), Image.Resampling.LANCZOS)
    canvas = Image.new("RGB", (w, h + 22), (24, 26, 24))
    canvas.paste(im, ((w - im.width) // 2, 22 + (h - im.height) // 2))
    ImageDraw.Draw(canvas).text((6, 5), label, fill=(235, 235, 225))
    return canvas


def cmd_baseline(args: argparse.Namespace) -> int:
    rdir = args.review_dir.resolve()
    path, m = load_manifest(rdir)
    target, after = resolve(rdir, m.get("targetConceptImage")), resolve(rdir, m.get("unityAfterImage"))
    if not target or not after:
        print("ERROR: targetConceptImage と unityAfterImage の画像が必要", file=sys.stderr)
        return 2
    if args.against:
        others = []
        for d in args.against:
            dd = Path(d).resolve()
            _, om = load_manifest(dd)
            img = resolve(dd, om.get("unityAfterImage"))
            if img:
                others.append((om.get("packageId") or dd.name, img))
    else:
        others = _existing_packages(rdir)
    others = others[: args.limit]
    if not others:
        print("ERROR: 並べる既存パッケージの最終画像が見つからない（--against で指定する）", file=sys.stderr)
        return 2
    big_w, big_h, sm_w, sm_h = 800, 450, 400, 225
    rows = [[_tile(target, "TARGET (painted concept)", big_w, big_h, m.get("targetConceptCrop")),
             _tile(after, f"THIS: {m.get('packageId', rdir.name)}", big_w, big_h)]]
    smalls = [_tile(img, f"EXISTING: {name}", sm_w, sm_h) for name, img in others]
    for i in range(0, len(smalls), 4):
        rows.append(smalls[i:i + 4])
    width = 2 * big_w
    sheet = Image.new("RGB", (width, sum(max(t.height for t in r) for r in rows)), (24, 26, 24))
    y = 0
    for r in rows:
        x = 0
        for t in r:
            sheet.paste(t, (x, y))
            x += t.width
        y += max(t.height for t in r)
    out = rdir / args.out
    sheet.save(out, quality=90)
    sha = sha256(out)
    qb = m.get("qualityBaseline") or {}
    if qb.get("sheetSha256") != sha:
        # Keep earlier verdicts: a user's or reviewer's 'below' must not vanish when the image is retaken.
        history = list(qb.get("history", []))
        if qb.get("verdict") in BASELINE_VERDICTS:
            history.append({k: qb.get(k) for k in ("sheetSha256", "verdict", "reviewer", "reviewerRole", "userQuote") if qb.get(k)})
        qb = {"sheet": args.out, "sheetSha256": sha, "against": [n for n, _ in others],
              "verdict": "todo", "reviewer": "", "reviewerRole": "", "elements": [], "history": history}
    m["qualityBaseline"] = qb
    save_manifest(path, m)
    print(f"並べ比べ: {out}（上段: 想定図 | 今回、下段: 既存 {len(others)} 件 {', '.join(n for n, _ in others)}）")
    print("この画像を開いて、地表の材質・中景の密度・岩や樹の形・水・遠景を既存品と比べ、qualityBaseline に書く:")
    print('  "verdict": "not_below" | "below"（1要素でも below なら below）, "reviewer": 判定者, '
          '"reviewerRole": "user" | "independent_agent" | "self",')
    print('  "elements": [{"element": "地表の材質", "result": "not_below" | "below", "note": "どの既存品と比べて何が違うか"}, ...]（3件以上）')
    print("below のまま standalone_unaccepted や converged で返さない。巡を続けるか escalated_* で持ち主へ返す。")
    print("converged には本人か独立した監査（reviewerRole user / independent_agent）の判定が要る。")
    if any(h.get("verdict") == "below" and h.get("reviewerRole") in ("user", "independent_agent") for h in qb.get("history", [])):
        print("履歴に本人か監査の below がある。制作担当の自己判定（self）で not_below に覆すと検査で止まる。")
    return 0


def cmd_metrics(args: argparse.Namespace) -> int:
    rdir = args.review_dir.resolve()
    path, m = load_manifest(rdir)
    if not m:
        print(f"ERROR: {path} が無い", file=sys.stderr)
        return 2
    im = build_image_metrics(rdir, m)
    if im is None:
        print("ERROR: targetConceptImage と unityAfterImage の画像が必要", file=sys.stderr)
        return 2
    m["imageMetrics"] = im
    if not args.dry_run:
        save_manifest(path, m)
    print(f"imageMetrics {'(dry-run) ' if args.dry_run else ''}→ {path}")
    print(f"  detailGap before={im['detailGap'].get('before')} after={im['detailGap']['after']} "
          f"improvement={im['detailImprovement']} detailVerdict={im['detailVerdict']}")
    print(f"  tone gap before={im['gap'].get('before')} after={im['gap']['after']} improvement={im['improvement']} "
          f"toneVerdict={im['toneVerdict']}")
    print(f"  verdict={im['verdict']}（{VERDICT_JA[im['verdict']]}） pivotRecommended={im['pivotRecommended']} "
          f"toneOnlyGain={im['toneOnlyGain']}")
    if im["verdict"] == "not_comparable":
        print(f"  target flat={im['images']['target']['flat']}（≥{DIAGRAM_FLAT}）: 同じ視点で描いた完成想定図に差し替える")
    for t in [*im["detailWorst"], *im["worst"]]:
        print(f"  差の大きい項目: {t['label']} 目標 {t['target']} / 今回 {t['value']} → {t['note']}")
    return 0


def main() -> int:
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    sub = ap.add_subparsers(dest="cmd", required=True)
    r0 = sub.add_parser("round0", help="Round 0 checklist + quantitative anchor + shared technique inventory")
    r0.add_argument("review_dir", type=Path)
    r0.add_argument("--target")
    r0.add_argument("--package-id")
    r0.add_argument("--keywords", help="comma-separated filter for testedDecisions (tags such as grass,cloud,town,shader)")
    r0.add_argument("--strict", action="store_true", help="exit 1 while any check is still todo")
    cp = sub.add_parser("compare", help="Look-Dev: compare one candidate capture with the target")
    cp.add_argument("review_dir", type=Path)
    cp.add_argument("candidate", type=Path)
    cp.add_argument("--target")
    mt = sub.add_parser("metrics", help="write imageMetrics into package-review.json")
    mt.add_argument("review_dir", type=Path)
    mt.add_argument("--dry-run", action="store_true")
    bl = sub.add_parser("baseline", help="side-by-side sheet with existing packages + qualityBaseline skeleton")
    bl.add_argument("review_dir", type=Path)
    bl.add_argument("--against", nargs="*", help="other review dirs (default: environment packages, converged first)")
    bl.add_argument("--limit", type=int, default=4)
    bl.add_argument("--out", default="baseline-compare.jpg")
    args = ap.parse_args()
    if hasattr(sys.stdout, "reconfigure"):
        sys.stdout.reconfigure(encoding="utf-8")
    return {"round0": cmd_round0, "compare": cmd_compare, "metrics": cmd_metrics,
            "baseline": cmd_baseline}[args.cmd](args)


if __name__ == "__main__":
    sys.exit(main())
