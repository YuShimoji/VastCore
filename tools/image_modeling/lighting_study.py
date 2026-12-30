"""VIM-002: same model, same solved camera, only the light (or only the material) changes.

    python lighting_study.py --asset <VIM-001 folder> --view check --out <new folder> --blender <blender.exe> [--set light|material|geometry]

The asset folder is read, never written. Output: <out>/<id>_<view>__<case>.png plus cases.json.
"""
import argparse
import json
import subprocess
from pathlib import Path

LIGHTS = {  # the reference plates are flat overcast daylight: grey sky, no hard shadow
    "L0_current": {"sky": [0.80, 0.84, 0.90], "skyStrength": 1.0, "sun": 0.35},
    "L1_sun_hard": {"sky": [0.50, 0.62, 0.80], "skyStrength": 0.55, "sun": 3.2, "sunRot": [52, -38]},
    "L2_overcast": {"sky": [0.86, 0.87, 0.90], "skyStrength": 1.6, "sun": 0.0},
    "L3_overcast_soft_sun": {"sky": [0.86, 0.87, 0.90], "skyStrength": 1.2, "sun": 1.0, "sunRot": [62, -38], "sunAngle": 0.45},
    "L4_overcast_agx": {"sky": [0.86, 0.87, 0.90], "skyStrength": 1.6, "sun": 0.0, "transform": "AgX"},
    "L6_tuned": {"sky": [0.88, 0.86, 0.79], "skyStrength": 1.2, "sun": 1.0, "sunRot": [62, -38], "sunAngle": 0.45},  # L3 + warmer (blue/red 0.9x) plus a per-asset --exposure (measured against the plates)
    "L5_cool_dim": {"sky": [0.74, 0.80, 0.90], "skyStrength": 1.0, "sun": 0.4, "sunRot": [62, -38], "sunAngle": 0.45},
}

# EV on top of L6_tuned that matches each plate's mean wall brightness (measured with lighting_sheet.py, VIM-002)
EXPOSURE = {"exp_mine_engine_house": -0.47, "aqueduct_bay": -0.23, "cinder_cone": -0.27}

if __name__ == "__main__":
    p = argparse.ArgumentParser()
    p.add_argument("--asset", type=Path, required=True)
    p.add_argument("--view", default="check")
    p.add_argument("--out", type=Path, required=True)
    p.add_argument("--blender", required=True)
    p.add_argument("--set", default="light")
    p.add_argument("--light", default="L2_overcast", help="light for the material set")
    p.add_argument("--exposure", type=float, default=None, help="EV; default = EXPOSURE[id] for L6_tuned, 0 for the others")
    p.add_argument("--only", default="", help="comma list of light names")
    p.add_argument("--size", type=int, default=0, help="long edge in px, 0 = the plate size")
    a = p.parse_args()
    book = json.loads((a.asset / "solution.json").read_text("utf-8"))
    cams = {**book["plates"], **{n: c for n, c in book.get("holdout", {}).items() if c}}
    cam = cams[a.view]
    size = cam["size"]
    ident = json.loads((a.asset / "recipe.json").read_text("utf-8"))["id"]
    ev = lambda name: a.exposure if a.exposure is not None else (EXPOSURE.get(ident, 0.0) if name == "L6_tuned" else 0.0)
    base = {"camera": cam, "size": size, "lod": 0}
    cases = {}
    if a.set == "light":
        for k, v in LIGHTS.items():
            if a.only and k not in a.only.split(","):
                continue
            cases[k] = {**base, "mat": "skin", "light": {"exposure": ev(k), **v}}
    elif a.set == "material":
        for m in ("skin", "albedo", "flat", "noao", "nonormal"):
            cases["M_" + m] = {**base, "mat": m, "light": {"exposure": ev(a.light), **LIGHTS[a.light]}}
        cases["M_clay"] = {**base, "clay": True, "light": {"exposure": ev(a.light), **LIGHTS[a.light]}}
    elif a.set == "geometry":  # transparent background: a see-through opening stays transparent whatever the light does
        cases["G_alpha"] = {**base, "mat": "skin", "alpha": True, "light": {**LIGHTS[a.light]}}
    named = [{"name": f"{ident}_{a.view}__{k}", **v} for k, v in cases.items()]
    a.out.mkdir(parents=True, exist_ok=True)
    (a.out / f"{ident}_{a.view}_{a.set}.json").write_text(json.dumps(named, indent=1), "utf-8")
    subprocess.run([a.blender, "-b", "--factory-startup", "-P", str(Path(__file__).with_name("export.py")), "--", "--asset", str(a.asset),
                    "--no-fbx", "--views", str(a.out / f"{ident}_{a.view}_{a.set}.json"), "--out", str(a.out)], check=True)
