"""Finish the stage 9 street props (P2): baked PNGs -> repo textures, Unity .meta files, source records.

    python scripts/finish-street-props.py --repo . --bake D:/AI-Runs/VastCore/stage9-street-props-p1p2/bake
    python scripts/finish-street-props.py --repo . --pack-only     (only the URP Lit mask maps, from the repo maps)

Reads <bake>/<type>/{Color,Roughness}_{light,heavy}.png, NormalGL.png, Metallic.png, TexAO.png, GeoAO.png and
stats.json (scripts/blender/build_street_props.py). Writes to Assets/Art/StreetProps/Textures/:
    <type>_light_Color.jpg, <type>_heavy_Color.jpg          albedo (sRGB), wear kept / wear old
    <type>_light_Roughness.jpg, <type>_heavy_Roughness.jpg  roughness (linear)
    <type>_NormalGL.jpg                                      tangent normal, OpenGL (Y up)
    <type>_AmbientOcclusion.jpg                              baked geometry AO x surface AO
    <type>_Metallic.jpg                                      only when some part is metal
    <type>_light_MetallicSmoothness.png, <type>_heavy_...    URP Lit _MetallicGlossMap: R metallic, A 1 - roughness
and the .meta files, Assets/Art/StreetProps/Textures/texture-source.json, Assets/Art/StreetProps/model-source.json
and <bake>/summary.json (triangles, texel density, maps and their URP Lit wiring per type).
"""
import argparse
import json
import sys
from pathlib import Path

import numpy as np
from PIL import Image

sys.path.insert(0, str(Path(__file__).resolve().parent))
from street_texture_lib import ensure_folder_metas, guid_for, save, write_json, write_meta  # noqa: E402

DATE = "2026-12-09"
WIRING = {
    "Color": "URP Lit _BaseMap (light = kept, heavy = old; swap the map to change the wear state)",
    "NormalGL": "URP Lit _BumpMap (Texture Type Normal map, OpenGL green up as Unity expects)",
    "Roughness": "URP Lit smoothness = 1 - Roughness, packed into the alpha of <type>_<wear>_MetallicSmoothness.png",
    "Metallic": "URP Lit _MetallicGlossMap red (types without the file are metallic 0)",
    "AmbientOcclusion": "URP Lit _OcclusionMap",
}


def load(p):
    return np.asarray(Image.open(p).convert("RGB"), np.float32) / 255.0


def load_l(p):
    return np.asarray(Image.open(p).convert("L"), np.float32) / 255.0


def fbx_meta(guid, template):
    lines = template.splitlines()
    lines[1] = f"guid: {guid}"
    return "\n".join(lines) + "\n"


def pack_masks(tex_dir, t):
    """URP Lit reads metallic from R and smoothness from A of one map: pack Metallic and 1 - Roughness per wear state."""
    files = []
    metal_p = tex_dir / f"{t}_Metallic.jpg"
    for wear in ("light", "heavy"):
        rough = load_l(tex_dir / f"{t}_{wear}_Roughness.jpg")
        metal = load_l(metal_p) if metal_p.exists() else np.zeros_like(rough)
        if metal.shape != rough.shape:
            raise SystemExit(f"{t}: Metallic {metal.shape} and Roughness {rough.shape} differ")
        rgba = np.stack([metal, metal, metal, 1.0 - rough], axis=-1)
        files.append(save(tex_dir / f"{t}_{wear}_MetallicSmoothness.png", rgba).name)
    return files


def pack_only(repo, tex_dir):
    types = sorted({p.name[:-len("_light_Roughness.jpg")] for p in tex_dir.glob("*_light_Roughness.jpg")})
    for t in types:
        for name in pack_masks(tex_dir, t):
            write_meta(repo, tex_dir / name)
        print(f"  {t}: mask maps packed", flush=True)
    sets = json.loads((tex_dir / "texture-source.json").read_text(encoding="utf-8"))
    for entry in sets["sets"]:
        t = next((t for t in types if any(f.startswith(t + "_") for f in entry["files"])), None)
        if t:
            masks = [f"{t}_light_MetallicSmoothness.png", f"{t}_heavy_MetallicSmoothness.png"]
            entry["files"] = [f for f in entry["files"] if f not in masks] + masks
    write_json(tex_dir / "texture-source.json", sets)


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--repo", type=Path, default=Path("."))
    ap.add_argument("--bake", type=Path)
    ap.add_argument("--pack-only", action="store_true", help="only write the URP Lit mask maps from the repo maps")
    a = ap.parse_args()
    repo = a.repo.resolve()
    root = repo / "Assets/Art/StreetProps"
    tex_dir = root / "Textures"
    if a.pack_only:
        pack_only(repo, tex_dir)
        return
    if a.bake is None:
        ap.error("--bake is required unless --pack-only")
    tex_dir.mkdir(parents=True, exist_ok=True)
    template = (repo / "Assets/Art/EnvironmentPackages/UrbanMainStreet/StreetBench_lod0.fbx.meta").read_text(encoding="utf-8")
    summary, tex_sets, model_sets = {}, [], []
    for stats_p in sorted(a.bake.glob("*/stats.json")):
        st = json.loads(stats_p.read_text(encoding="utf-8"))
        t = st["type"]
        d = stats_p.parent
        files = []
        for wear in ("light", "heavy"):
            files.append(save(tex_dir / f"{t}_{wear}_Color.jpg", load(d / f"Color_{wear}.png"), 92).name)
            files.append(save(tex_dir / f"{t}_{wear}_Roughness.jpg", load_l(d / f"Roughness_{wear}.png"), 92).name)
        files.append(save(tex_dir / f"{t}_NormalGL.jpg", load(d / "NormalGL.png"), 95).name)
        ao = np.clip(load_l(d / "GeoAO.png") * load_l(d / "TexAO.png"), 0, 1)
        files.append(save(tex_dir / f"{t}_AmbientOcclusion.jpg", ao, 92).name)
        metal = load_l(d / "Metallic.png")
        has_metal = float(metal.max()) > 0.05
        if has_metal:
            files.append(save(tex_dir / f"{t}_Metallic.jpg", metal, 92).name)
        else:
            old = tex_dir / f"{t}_Metallic.jpg"
            if old.exists():
                old.unlink()
                Path(str(old) + ".meta").unlink(missing_ok=True)
        files += pack_masks(tex_dir, t)
        fbx = [f"{t}_LOD{n}.fbx" for n in (0, 1, 2)]
        for f in fbx:
            meta = root / (f + ".meta")
            if not meta.exists():
                meta.write_text(fbx_meta(guid_for((root / f).relative_to(repo).as_posix()), template), encoding="utf-8",
                                newline="\n")
        forms = st["forms"]
        tris = "; ".join(f"{f['form']} {f['trisLOD0']}/{f['trisLOD1']}/{f['trisLOD2']}" for f in forms)
        tex_sets.append({
            "files": files, "origin": "generated", "generator": "scripts/blender/build_street_props.py",
            "license": "project", "retrieved": DATE, "tileMetres": 0,
            "notes": f"Baked unique-UV maps of {t} ({st['title']}), {st['texturePx']} px, {st['pxPerMetre']} px/m over "
                     "all forms (one packed UV square). Inputs: the P1 surfaces of scripts/build-street-surfaces.py "
                     "and its invented sign faces; wear from Cycles nodes (edge wear from a Bevel node, ground grime by "
                     "height, cavity dirt by AO, run streaks). light = wear 0.3, heavy = wear 1.0. Finished by "
                     "scripts/finish-street-props.py."})
        model_sets.append({
            "files": fbx, "source": "scripts/blender/build_street_props.py", "origin": "generated", "license": "project",
            "author": "VastCore (Blender 5.2 script)", "retrieved": DATE,
            "notes": f"{st['title']} ({t}). Forms (objects {t}_<form>_LOD<n>): " + ", ".join(f["form"] for f in forms)
                     + f". Triangles LOD0/LOD1/LOD2: {tris}. LOD1 and LOD2 are collapse-decimated LOD0 (about 40 % and "
                     "12 %), UVs kept. Origin at the base centre on the ground, Z up in Blender (FBX -Z forward, Y up); "
                     "street side -Y, arms reach +X. Shapes are scripted from the P0 reference photos (Goulburn NSW, "
                     "Bozeman MT, Galena IL) and common street hardware sizes; no CC0 or third-party mesh is used. "
                     f"One material slot street_{t} (street_wire on the wire span) for Textures/{t}_*. "
                     "Rebuild: blender -b --factory-startup -P scripts/blender/build_street_props.py -- --surfaces "
                     "<P1 work folder> --out Assets/Art/StreetProps --work <bake folder> --only " + t
                     + ", then python scripts/finish-street-props.py."})
        summary[t] = {"title": st["title"], "texturePx": st["texturePx"], "pxPerMetre": st["pxPerMetre"],
                      "uvFill": st["uvFill"], "forms": forms, "maps": files, "metallic": has_metal,
                      "wiring": {k: v for k, v in WIRING.items() if k != "Metallic" or has_metal},
                      "bakeSeconds": st.get("bakeSeconds")}
        print(f"  {t}: {len(files)} maps, {st['pxPerMetre']} px/m, {tris}", flush=True)
    write_json(tex_dir / "texture-source.json", {"sets": tex_sets})
    write_json(root / "model-source.json", {"sets": model_sets})
    ensure_folder_metas(repo, tex_dir)
    for p in sorted(tex_dir.iterdir()):
        if p.suffix != ".meta":
            write_meta(repo, p)
    write_meta(repo, root / "model-source.json")
    write_json(a.bake / "summary.json", summary)


if __name__ == "__main__":
    main()
