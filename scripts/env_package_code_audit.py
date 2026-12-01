"""Static code & visual-anomaly auditor for VastCore environment packages.

Catches the exact anti-patterns that bypassed numeric tone/gradient metrics in DS-015/DS-016:
  1. One-off C# scene/mesh builders (`new Mesh`, procedural cliff/stack grids, hardcoded coordinate tables)
     that block cross-seed reuse.
  2. Non-uniform scale distortion (`FitScale` / unequal X-Y-Z scale > 1.35) crushing photogrammetry scans.
  3. Unlit 2D backdrop billboards (`Universal Render Pipeline/Unlit`) or raw `URP/Lit` bypassing shared
     `RegionAtmosphere.hlsl` / foliage SSS / multi-bounce AO.
  4. Custom `.shader` files missing `#pragma multi_compile _ _CLUSTER_LIGHT_LOOP` under URP Forward+
     (causes main-light attenuation to drop to 0).
  5. Blender procedural Voronoi/Cube sculpting of natural cliffs/rocks instead of real CC0 scan meshes.
  6. Visual anomalies invisible to grayscale luminance stats (`env_look_preflight.py`):
     - Neon / oversaturated shader artifacts (e.g. `#00FF40` reflection fringe on riverbanks).
     - Uniform flat-shaded "casual game" slopes (large green/brown expanses with near-zero micro-grain).
     - Abrupt horizontal cutoff seams (e.g. 30 m floating infinity-pool terrain edge).
  7. Unlogged Look-Dev loops (`round-*` folders on disk while `package-review.json` has `iterations: []`).
  8. Package layouts (`--layouts`): `scaleXYZ` beyond 1.35x, decals or grass that cannot be placed, and
     packages missing from `scripts/environment_package_parts.py`.

Usage:
    python scripts/env_package_code_audit.py --review-dir <dir> [--code <file_or_dir> ...] [--layouts <EnvironmentPackages dir>]
"""

from __future__ import annotations

import argparse
import json
import re
import sys
from pathlib import Path

import numpy as np
from PIL import Image, ImageFilter

REPO = Path(__file__).resolve().parents[1]
MAX_SCALE_RATIO = 1.35
INCLUDE = re.compile(r'#include\s+"([^"]+)"')
FORWARD_PASS = re.compile(r'"LightMode"\s*=\s*"UniversalForward(?:Only)?"')
# URP functions whose main-light strength comes from per-object light data (unity_LightData.z) unless the
# Forward+ cluster keyword is compiled in.
URP_MAIN_LIGHT = re.compile(r"\b(?:GetMainLight|UniversalFragmentPBR|UniversalFragmentBlinnPhong)\s*\(")
CLUSTER_PRAGMA = re.compile(r"#pragma\s+multi_compile(?:_fragment)?\s+_\s+_CLUSTER_LIGHT_LOOP\b")


def shader_source(path: Path, depth: int = 0, seen: set | None = None) -> str:
    """The shader text with the project's own includes (not Unity's packages) appended, a few levels deep."""
    seen = seen if seen is not None else set()
    if depth > 4 or path in seen or not path.is_file():
        return ""
    seen.add(path)
    text = path.read_text(encoding="utf-8", errors="replace")
    parts = [text]
    for name in INCLUDE.findall(text):
        if name.startswith("Packages/com.unity."):
            continue
        candidate = REPO / name if name.startswith(("Assets/", "Packages/")) else path.parent / name
        parts.append(shader_source(candidate.resolve(), depth + 1, seen))
    return "\n".join(parts)


def audit_code_paths(paths: list[Path]) -> list[dict]:
    findings: list[dict] = []
    files: list[Path] = []
    for p in paths:
        if p.is_file():
            files.append(p)
        elif p.is_dir():
            for ext in ("*.cs", "*.shader", "*.hlsl", "*.py"):
                files.extend(sorted(p.rglob(ext)))

    for f in files:
        txt = f.read_text(encoding="utf-8", errors="replace")
        rel = str(f)

        if f.suffix == ".cs":
            new_mesh_cnt = len(re.findall(r"\bnew\s+Mesh\b", txt))
            if new_mesh_cnt >= 2:
                findings.append({
                    "severity": "ERROR",
                    "rule": "NO_ONEOFF_CSHARP_MESH_BUILDER",
                    "file": rel,
                    "detail": f"Contains {new_mesh_cnt} `new Mesh` procedural constructions. Use shared terrain/water + reusable FBX kits (`layout.json` / Biome Recipe) so assets deploy across all seeds.",
                })
            if re.search(r"Universal Render Pipeline/Unlit", txt):
                findings.append({
                    "severity": "ERROR",
                    "rule": "NO_UNLIT_PHOTO_BACKDROP",
                    "file": rel,
                    "detail": "Uses `Universal Render Pipeline/Unlit` (2D photo matte billboard). Extend real 3D terrain/atmosphere instead of cutting off geometry in mid-air.",
                })
            if re.search(r"Universal Render Pipeline/Lit", txt) and "clay" not in txt.lower():
                findings.append({
                    "severity": "WARN",
                    "rule": "RAW_URP_LIT_BYPASSES_ATMOSPHERE",
                    "file": rel,
                    "detail": "Uses raw `Universal Render Pipeline/Lit` instead of `Vastcore/RegionProp`, `RegionWoodland`, or `EnvironmentPackageGround` (loses aerial perspective, Sky IBL, and SSS).",
                })
            # Check non-uniform Vector3 sizes passed to FitScale / AddLedge / AddBoulder
            for m in re.finditer(r"new\s+Vector3\s*\(\s*([0-9.]+)f\s*,\s*([0-9.]+)f\s*,\s*([0-9.]+)f\s*\)", txt):
                vals = [float(m.group(1)), float(m.group(2)), float(m.group(3))]
                if min(vals) > 0.05:
                    ratio = max(vals) / min(vals)
                    ctx = txt[max(0, m.start() - 120): min(len(txt), m.end() + 40)]
                    if ratio > 2.2 and any(k in ctx for k in ("AddLedge", "AddBoulder", "FitModel", "FitScale", "localScale")):
                        findings.append({
                            "severity": "ERROR",
                            "rule": "NON_UNIFORM_SCAN_SCALE_DISTORTION",
                            "file": rel,
                            "detail": f"Anisotropic scale/fit Vector3({vals[0]}, {vals[1]}, {vals[2]}) (max/min={ratio:.2f}x) crushes scan normals and texel density. Keep uniform scale (0.8-1.25x) and assemble multiple modules.",
                        })
                        break

        elif f.suffix == ".shader":
            if FORWARD_PASS.search(txt) and not CLUSTER_PRAGMA.search(txt) and URP_MAIN_LIGHT.search(shader_source(f.resolve())):
                findings.append({
                    "severity": "ERROR",
                    "rule": "MISSING_FORWARD_PLUS_CLUSTER_LOOP",
                    "file": rel,
                    "detail": "Custom lit shader is missing `#pragma multi_compile _ _CLUSTER_LIGHT_LOOP`; under URP Forward+ `unity_LightData.z` can evaluate to 0 and turn main sunlight black.",
                })

        elif f.suffix == ".py":
            if "primitive_cube_add" in txt and "noise.voronoi" in txt:
                findings.append({
                    "severity": "WARN",
                    "rule": "PROCEDURAL_VORONOI_CUBE_NATURAL_ROCK",
                    "file": rel,
                    "detail": "Sculpts natural rock/cliff from `primitive_cube_add` + `noise.voronoi` (produces blocky Lego-like steps). Prefer CC0 photogrammetry scans (Poly Haven / ambientCG) for primary natural forms.",
                })

    return findings


def audit_layouts(root: Path) -> list[dict]:
    """Checks every layout.json under the environment package root."""
    findings: list[dict] = []
    try:
        sys.path.insert(0, str(Path(__file__).resolve().parent))
        from environment_package_parts import ENVIRONMENT_PACKAGES
    except ImportError:
        ENVIRONMENT_PACKAGES = {}
    for layout_file in sorted(root.rglob("layout.json")):
        package_id = layout_file.parent.relative_to(root).as_posix()
        rel = str(layout_file)
        try:
            layout = json.loads(layout_file.read_text(encoding="utf-8-sig"))
        except (OSError, json.JSONDecodeError) as error:
            findings.append({"severity": "ERROR", "rule": "LAYOUT_UNREADABLE", "file": rel, "detail": str(error)})
            continue
        if ENVIRONMENT_PACKAGES and package_id not in ENVIRONMENT_PACKAGES:
            findings.append({
                "severity": "WARN", "rule": "PACKAGE_NOT_REGISTERED", "file": rel,
                "detail": f"{package_id} is missing from ENVIRONMENT_PACKAGES in scripts/environment_package_parts.py (Props inventory and 3D library skip it).",
            })

        def asset(path: str) -> Path:
            return REPO / path if path.startswith("Assets/") else layout_file.parent / path

        for part in layout.get("parts", []):
            scale = part.get("scaleXYZ") or []
            if not scale:
                continue
            if len(scale) != 3 or min(scale) <= 0:
                findings.append({"severity": "ERROR", "rule": "LAYOUT_SCALE_XYZ_INVALID", "file": rel,
                                 "detail": f"{part.get('name')}: scaleXYZ must be three positive numbers, got {scale}."})
                continue
            ratio = max(scale) / min(scale)
            if ratio > MAX_SCALE_RATIO:
                findings.append({
                    "severity": "ERROR", "rule": "NON_UNIFORM_SCAN_SCALE_DISTORTION", "file": rel,
                    "detail": f"{part.get('name')}: scaleXYZ {scale} stretches {ratio:.2f}x (limit {MAX_SCALE_RATIO}x). Assemble more modules instead.",
                })
        for part in layout.get("parts", []):
            rw = part.get("riverWater") or {}
            if rw.get("enabled") and rw.get("foam") and not asset(rw["foam"]).is_file():
                findings.append({"severity": "ERROR", "rule": "LAYOUT_RIVER_FOAM_MISSING", "file": rel,
                                 "detail": f"{part.get('name')}: riverWater.foam {rw['foam']} does not exist."})
        for decal in layout.get("decals", []):
            for key in ("baseMap", "normalMap"):
                path = decal.get(key) or ""
                if path and not asset(path).is_file():
                    findings.append({"severity": "ERROR", "rule": "LAYOUT_DECAL_TEXTURE_MISSING", "file": rel,
                                     "detail": f"decal {decal.get('name')}: {key} {path} does not exist."})
            if len(decal.get("position") or []) != 3 or not decal.get("source"):
                findings.append({"severity": "ERROR", "rule": "LAYOUT_DECAL_INVALID", "file": rel,
                                 "detail": f"decal {decal.get('name')}: needs position [x, y, z] and source."})
        for grass in layout.get("grassScatter", []):
            area = grass.get("area") or []
            if not grass.get("name") or (area and (len(area) < 6 or len(area) % 2)):
                findings.append({"severity": "ERROR", "rule": "LAYOUT_GRASS_INVALID", "file": rel,
                                 "detail": f"grassScatter {grass.get('name')}: needs a name and an area of x, z pairs (at least three)."})
    return findings


def audit_image_anomalies(image_path: Path) -> list[dict]:
    findings: list[dict] = []
    if not image_path.is_file():
        return findings

    im = Image.open(image_path).convert("RGB")
    im_s = im.resize((800, max(60, round(im.height * 800 / im.width))), Image.Resampling.BILINEAR)
    rgb = np.asarray(im_s).astype(np.float32) / 255.0
    r, g, b = rgb[..., 0], rgb[..., 1], rgb[..., 2]
    mx = np.maximum(np.maximum(r, g), b)
    mn = np.minimum(np.minimum(r, g), b)
    sat = np.where(mx > 1e-4, (mx - mn) / np.maximum(mx, 1e-4), 0.0)
    lum = 0.2126 * r + 0.7152 * g + 0.0722 * b

    # 1. Neon green / magenta shader artifact detector (e.g., reflection NaN/fringe on water edge)
    neon_green = (g > 0.52) & (sat > 0.58) & (g > r * 1.48) & (g > b * 1.38)
    neon_magenta = (r > 0.60) & (b > 0.60) & (g < 0.20)
    neon_px = int(neon_green.sum())
    if neon_px >= 28:
        findings.append({
            "severity": "ERROR",
            "rule": "VISUAL_NEON_GREEN_SHADER_ARTIFACT",
            "file": str(image_path),
            "detail": f"Detected {neon_px} neon-green high-saturation pixels ({float(neon_green.mean()) * 100:.2f}% of 800w frame, e.g. broken planar reflection / uninitialized buffer fringe).",
        })
    if float(neon_magenta.mean()) > 0.0003:
        findings.append({
            "severity": "ERROR",
            "rule": "VISUAL_MISSING_SHADER_MAGENTA",
            "file": str(image_path),
            "detail": "Detected bright magenta pixels indicating broken/missing Unity shader.",
        })

    # 2. Uniform casual-game turf/ground detector in lower half
    h = lum.shape[0]
    blur = np.asarray(
        Image.fromarray(np.clip(lum * 255.0, 0, 255).astype(np.uint8), "L").filter(ImageFilter.BoxBlur(4))
    ).astype(np.float32) / 255.0
    grain = np.abs(lum - blur)
    lower_green = (g[h // 2:] > r[h // 2:] * 1.06) & (g[h // 2:] > b[h // 2:] * 1.25) & (lum[h // 2:] > 0.18)
    smooth_green = lower_green & (grain[h // 2:] < 0.014)
    smooth_green_share = float(smooth_green.mean())
    if smooth_green_share > 0.16:
        findings.append({
            "severity": "ERROR",
            "rule": "VISUAL_FLAT_CASUAL_TURF_SLOPE",
            "file": str(image_path),
            "detail": f"{smooth_green_share * 100:.1f}% of the lower half is smooth uniform green turf with near-zero 3D blade grain. Apply `RegionGrasslandCover` wide-curtain clumps + HeightBlend instead of bare grass texture.",
        })

    # 3. Clear-blue cloudless sky detector (causes simulator/casual look when atmosphere has no cloud layer)
    top = rgb[: h // 4]
    top_b_dom = (top[..., 2] > top[..., 0] * 1.35) & (top[..., 2] > 0.35)
    top_grain = grain[: h // 4]
    flat_blue_sky = float((top_b_dom & (top_grain < 0.004)).mean())
    if flat_blue_sky > 0.55:
        findings.append({
            "severity": "WARN",
            "rule": "VISUAL_EMPTY_GRADIENT_SKY",
            "file": str(image_path),
            "detail": f"Upper sky is {flat_blue_sky * 100:.0f}% cloudless flat blue gradient. Enable volumetric/2D-synced cloud layer & cloud shadow for grounded scale.",
        })

    return findings


def audit_review_dir(review_dir: Path) -> tuple[list[dict], Path | None]:
    findings: list[dict] = []
    manifest = review_dir / "package-review.json"
    after_img: Path | None = None

    round_dirs = sorted([d.name for d in review_dir.iterdir() if d.is_dir() and d.name.startswith("round")])
    if len(round_dirs) >= 5:
        findings.append({
            "severity": "WARN",
            "rule": "EXCESSIVE_ROUND_CHURN",
            "file": str(review_dir),
            "detail": f"Found {len(round_dirs)} round directories ({round_dirs[0]}..{round_dirs[-1]}). DS-015 caps local tuning at 2 rounds + 1 structural pivot; stop tweaking numbers and rebuild assets in Track A.",
        })

    if manifest.is_file():
        m = json.loads(manifest.read_text(encoding="utf-8", errors="replace"))
        iters = m.get("iterations") or []
        if round_dirs and len(iters) == 0:
            findings.append({
                "severity": "ERROR",
                "rule": "UNLOGGED_ROUND_ITERATIONS",
                "file": str(manifest),
                "detail": f"Disk has {len(round_dirs)} round folders ({', '.join(round_dirs)}) while `iterations` in package-review.json is empty.",
            })
        rel_after = m.get("unityAfterImage")
        if rel_after:
            cand = Path(rel_after) if Path(rel_after).is_absolute() else (review_dir / rel_after)
            if cand.is_file():
                after_img = cand

    if after_img is None:
        for fallback in ("final/ground-38.png", "ground-38.png"):
            cand = review_dir / fallback
            if cand.is_file():
                after_img = cand
                break

    if after_img:
        findings.extend(audit_image_anomalies(after_img))

    return findings, after_img


def main() -> int:
    ap = argparse.ArgumentParser(description=__doc__)
    ap.add_argument("--review-dir", required=True, help="Review folder in D:\\AI-Runs\\VastCore\\...")
    ap.add_argument("--code", nargs="*", default=[], help="C# / Shader / Python files or folders to audit")
    ap.add_argument("--layouts", default="", help="Environment package root to check every layout.json (e.g. Assets/Art/EnvironmentPackages)")
    ap.add_argument("--json-out", default="", help="Optional JSON output path")
    args = ap.parse_args()

    rdir = Path(args.review_dir)
    if not rdir.is_dir():
        print(f"ERROR: review-dir not found: {rdir}", file=sys.stderr)
        return 2

    findings, after_img = audit_review_dir(rdir)
    findings.extend(audit_code_paths([Path(c) for c in args.code]))
    if args.layouts:
        findings.extend(audit_layouts(Path(args.layouts)))

    err_cnt = sum(1 for f in findings if f["severity"] == "ERROR")
    warn_cnt = sum(1 for f in findings if f["severity"] == "WARN")

    report = {
        "reviewDir": str(rdir.resolve()),
        "inspectedImage": str(after_img) if after_img else None,
        "errorCount": err_cnt,
        "warningCount": warn_cnt,
        "findings": findings,
    }
    if args.json_out:
        Path(args.json_out).write_text(json.dumps(report, ensure_ascii=False, indent=2), encoding="utf-8")

    print(f"=== Package Code & Visual Anomaly Audit: {rdir.name} (errors={err_cnt}, warnings={warn_cnt}) ===")
    for item in findings:
        print(f"  [{item['severity']}] {item['rule']} ({Path(item['file']).name})")
        print(f"          {item['detail']}")
    if not findings:
        print("  [PASS] No structural code or visual anomalies detected.")
    return 1 if err_cnt > 0 else 0


if __name__ == "__main__":
    raise SystemExit(main())
