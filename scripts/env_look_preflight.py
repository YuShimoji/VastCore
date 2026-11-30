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

The metric set is fixed (no choosing the metrics that happen to match), the image hashes are
stored, and scripts/check-env-package-review.ps1 -RequireSpatialTechGate rejects stale or
hand-written values.
"""

from __future__ import annotations

import argparse
import hashlib
import json
import re
import sys
from pathlib import Path

import numpy as np
from PIL import Image

GENERATOR = "scripts/env_look_preflight.py"
METRICS_VERSION = 1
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
    images, gaps, worst = {}, {}, []
    box = m.get("targetConceptCrop")
    tstats = image_stats(paths["target"], box)
    for key, p in paths.items():
        if not p:
            continue
        stats = tstats if key == "target" else image_stats(p)
        images[key] = {"path": m.get({"target": "targetConceptImage", "before": "unityBeforeImage",
                                      "after": "unityAfterImage"}[key]), "sha256": sha256(p), **stats}
        if key == "target" and box:
            images[key]["crop"] = box
        if key != "target":
            gaps[key], terms = compare_stats(tstats, stats)
            images[key]["layoutCorr"] = layout_corr(paths["target"], p, box)
            if key == "after":
                worst = [t for t in terms[:3] if t["error"] >= 0.05]
    improvement = None
    if "before" in gaps and gaps["before"] > 0:
        improvement = round((gaps["before"] - gaps["after"]) / gaps["before"], 3)
    verdict = verdict_of(gaps["after"])
    if tstats["flat"] >= DIAGRAM_FLAT:
        verdict, worst = "not_comparable", []
    pivot = verdict == "far" and (improvement is None or improvement < 0.3)
    return {
        "generator": GENERATOR, "version": METRICS_VERSION,
        "thresholds": {"close": CLOSE_GAP, "far": FAR_GAP},
        "images": images, "gap": gaps, "improvement": improvement,
        "verdict": verdict, "pivotRecommended": pivot, "worst": worst,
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


def _print_compare(gap: float, terms: list[dict], corr: float | None) -> None:
    print(f"gap={gap:.3f} → {VERDICT_JA[verdict_of(gap)]}（close<{CLOSE_GAP}, far≥{FAR_GAP}）" +
          (f"  layoutCorr={corr}" if corr is not None else ""))
    for t in terms[:5]:
        print(f"  {t['label']}: 目標 {t['target']} / 候補 {t['value']}  誤差 {t['error']:.3f}  {t['note'] if t['error'] >= 0.05 else ''}")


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
    _print_compare(gap, terms, layout_corr(target, cand, box))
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
    print(f"  gap before={im['gap'].get('before')} after={im['gap']['after']} improvement={im['improvement']} "
          f"verdict={im['verdict']}（{VERDICT_JA[im['verdict']]}） pivotRecommended={im['pivotRecommended']}")
    if im["verdict"] == "not_comparable":
        print(f"  target flat={im['images']['target']['flat']}（≥{DIAGRAM_FLAT}）: 同じ視点で描いた完成想定図に差し替える")
    for t in im["worst"]:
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
    args = ap.parse_args()
    if hasattr(sys.stdout, "reconfigure"):
        sys.stdout.reconfigure(encoding="utf-8")
    return {"round0": cmd_round0, "compare": cmd_compare, "metrics": cmd_metrics}[args.cmd](args)


if __name__ == "__main__":
    sys.exit(main())
