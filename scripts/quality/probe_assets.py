#!/usr/bin/env python3
"""品質の自動検査のモデルの測定（docs/quality/README.md、quality-kit/1）。

Unity も Blender も使わず、Assets/ の FBX（バイナリ）を読んで、モデルの大きさ・面の数・UV の有無・
近くのテクスチャの解像度を測り、同じ種類（面は用途、テクセルはフォルダ）の中で外れているものと、目録（DS-011）の寸法と食い違うものを出す。
「モデルの差し替えが要る」を本人が見つける前に、粗い・大きさが合わない・模様が貼れないモデルを一覧にする。

基本色の測定には Pillow が必要。未導入なら他の測定だけを実行する。

使い方:
  python scripts/quality/probe_assets.py --out <run>/assets [--root Assets] [--catalog docs/02_design/environment-props-catalog.json]

出力: <out>/measurements.json（共通の形）と assets.csv。git LFS の実体が無い（ポインタだけの）FBX は数えて飛ばす。
"""

from __future__ import annotations

import argparse
import csv
import json
import math
import re
import struct
import sys
import zlib
from datetime import datetime, timezone
from importlib.util import find_spec
from pathlib import Path
from statistics import median

PIL_AVAILABLE = find_spec("PIL") is not None
FBX_MAGIC = b"Kaydara FBX Binary  \x00"
IMAGE_EXT = {".png", ".jpg", ".jpeg", ".tga", ".tif", ".tiff", ".psd", ".exr"}


# ---------------------------------------------------------------- FBX（バイナリ）の最小限の読み取り

class Node:
    __slots__ = ("name", "props", "children")

    def __init__(self, name, props, children):
        self.name, self.props, self.children = name, props, children

    def child(self, name):
        for c in self.children:
            if c.name == name:
                return c
        return None

    def all(self, name):
        return [c for c in self.children if c.name == name]


def _read_prop(buf, off):
    t = chr(buf[off])
    off += 1
    if t == "Y":
        return struct.unpack_from("<h", buf, off)[0], off + 2
    if t == "C":
        return buf[off] != 0, off + 1
    if t == "I":
        return struct.unpack_from("<i", buf, off)[0], off + 4
    if t == "F":
        return struct.unpack_from("<f", buf, off)[0], off + 4
    if t == "D":
        return struct.unpack_from("<d", buf, off)[0], off + 8
    if t == "L":
        return struct.unpack_from("<q", buf, off)[0], off + 8
    if t in "SR":
        n = struct.unpack_from("<I", buf, off)[0]
        return bytes(buf[off + 4:off + 4 + n]), off + 4 + n
    if t in "fdlib":
        count, enc, clen = struct.unpack_from("<III", buf, off)
        off += 12
        raw = bytes(buf[off:off + clen])
        if enc == 1:
            raw = zlib.decompress(raw)
        fmt = {"f": "f", "d": "d", "l": "q", "i": "i", "b": "?"}[t]
        size = struct.calcsize(fmt)
        return list(struct.unpack_from(f"<{count}{fmt}", raw[:count * size])), off + clen
    raise ValueError(f"unknown FBX property type {t!r}")


def _read_node(buf, off, wide):
    if wide:
        end, nprops, _plen = struct.unpack_from("<QQQ", buf, off)
        off += 24
    else:
        end, nprops, _plen = struct.unpack_from("<III", buf, off)
        off += 12
    nlen = buf[off]
    off += 1
    if end == 0:
        return None, off
    name = bytes(buf[off:off + nlen]).decode("ascii", "replace")
    off += nlen
    props = []
    for _ in range(nprops):
        v, off = _read_prop(buf, off)
        props.append(v)
    children = []
    null_len = 25 if wide else 13
    while off < end:
        if end - off == null_len:
            off = end
            break
        child, off = _read_node(buf, off, wide)
        if child is None:
            break
        children.append(child)
    return Node(name, props, children), end


def read_fbx(path: Path):
    buf = memoryview(path.read_bytes())
    if bytes(buf[:21]) != FBX_MAGIC:
        return None
    version = struct.unpack_from("<I", buf, 23)[0]
    wide = version >= 7500
    off = 27
    top = []
    while off < len(buf) - 160:
        node, off = _read_node(buf, off, wide)
        if node is None:
            break
        top.append(node)
    return Node("root", [], top)


def props70(node):
    out = {}
    p = node.child("Properties70") if node else None
    if not p:
        return out
    for c in p.all("P"):
        if c.props:
            key = c.props[0].decode("utf-8", "replace") if isinstance(c.props[0], bytes) else str(c.props[0])
            out[key] = c.props[4:]
    return out


def _euler_matrix(rx, ry, rz):
    # FBX の既定の回転順 XYZ（R = Rz * Ry * Rx）
    cx, sx = math.cos(math.radians(rx)), math.sin(math.radians(rx))
    cy, sy = math.cos(math.radians(ry)), math.sin(math.radians(ry))
    cz, sz = math.cos(math.radians(rz)), math.sin(math.radians(rz))
    rxm = [[1, 0, 0], [0, cx, -sx], [0, sx, cx]]
    rym = [[cy, 0, sy], [0, 1, 0], [-sy, 0, cy]]
    rzm = [[cz, -sz, 0], [sz, cz, 0], [0, 0, 1]]

    def mul(a, b):
        return [[sum(a[i][k] * b[k][j] for k in range(3)) for j in range(3)] for i in range(3)]
    return mul(rzm, mul(rym, rxm))


def _transform(model_node):
    p = props70(model_node)
    t = [float(x) for x in (p.get("Lcl Translation") or [0, 0, 0])[:3]]
    r = [float(x) for x in (p.get("Lcl Rotation") or [0, 0, 0])[:3]]
    s = [float(x) for x in (p.get("Lcl Scaling") or [1, 1, 1])[:3]]
    pre = [float(x) for x in (p.get("PreRotation") or [0, 0, 0])[:3]]
    rot = _euler_matrix(*r)
    if any(pre):
        prem = _euler_matrix(*pre)
        rot = [[sum(prem[i][k] * rot[k][j] for k in range(3)) for j in range(3)] for i in range(3)]
    return t, rot, s


def measure_fbx(path: Path):
    root = read_fbx(path)
    if root is None:
        return None
    gs = props70(root.child("GlobalSettings"))
    unit_cm = float((gs.get("UnitScaleFactor") or [1.0])[0])  # 1 単位 = unit_cm センチ
    objects = root.child("Objects")
    if not objects:
        return None
    models = {n.props[0]: n for n in objects.all("Model")}
    geoms = {n.props[0]: n for n in objects.all("Geometry")}
    textures = objects.all("Texture")
    parent = {}
    geom_model = {}
    conns = root.child("Connections")
    for c in (conns.all("C") if conns else []):
        if len(c.props) >= 3 and c.props[0] == b"OO":
            child, par = c.props[1], c.props[2]
            if child in geoms and par in models:
                geom_model[child] = par
            elif child in models and par in models:
                parent[child] = par
    lo = [math.inf] * 3
    hi = [-math.inf] * 3
    tris = 0
    has_uv = True
    for gid, g in geoms.items():
        vnode, inode = g.child("Vertices"), g.child("PolygonVertexIndex")
        if not vnode or not inode or not vnode.props:
            continue
        verts = vnode.props[0]
        idx = inode.props[0]
        # 多角形の頂点数 k から三角形 k-2
        k = 0
        for i in idx:
            k += 1
            if i < 0:
                tris += max(0, k - 2)
                k = 0
        if not g.child("LayerElementUV"):
            has_uv = False
        chain = []
        m = geom_model.get(gid)
        while m is not None and len(chain) < 16:
            chain.append(models[m])
            m = parent.get(m)
        xforms = [_transform(n) for n in chain]
        for vi in range(0, len(verts) - 2, 3):
            p = [verts[vi], verts[vi + 1], verts[vi + 2]]
            for t, rot, s in xforms:
                q = [p[0] * s[0], p[1] * s[1], p[2] * s[2]]
                p = [sum(rot[i][j] * q[j] for j in range(3)) + t[i] for i in range(3)]
            for a in range(3):
                lo[a] = min(lo[a], p[a])
                hi[a] = max(hi[a], p[a])
    if tris == 0 or not all(math.isfinite(v) for v in lo + hi):
        return None
    meters = unit_cm / 100.0
    dims = [(hi[a] - lo[a]) * meters for a in range(3)]
    tex_files = []
    for t in textures:
        for key in ("RelativeFilename", "FileName"):
            c = t.child(key)
            if c and c.props and isinstance(c.props[0], bytes) and c.props[0]:
                tex_files.append(c.props[0].decode("utf-8", "replace"))
                break
    slots = [n.props[1].split(b"\x00")[0].decode("utf-8", "replace")
             for n in objects.all("Material") if len(n.props) > 1 and isinstance(n.props[1], bytes)]
    return {"lo": [v * meters for v in lo], "material_slots": slots, "dims": dims, "tris": tris, "has_uv": has_uv, "textures": tex_files, "unit_cm": unit_cm}


def image_size(path: Path):
    try:
        with path.open("rb") as f:
            head = f.read(32)
            if head[:8] == b"\x89PNG\r\n\x1a\n":
                return struct.unpack(">II", head[16:24])
            if head[:2] == b"\xff\xd8":
                f.seek(2)
                while True:
                    marker = f.read(2)
                    if len(marker) < 2 or marker[0] != 0xFF:
                        return None
                    seg_len = struct.unpack(">H", f.read(2))[0]
                    if marker[1] in (0xC0, 0xC1, 0xC2):
                        f.read(1)
                        h, w = struct.unpack(">HH", f.read(4))
                        return w, h
                    f.seek(seg_len - 2, 1)
            if path.suffix.lower() == ".tga" and len(head) >= 16:
                return struct.unpack("<HH", head[12:16])
    except OSError:
        return None
    return None


def is_lfs_pointer(path: Path) -> bool:
    try:
        with path.open("rb") as f:
            return f.read(40).startswith(b"version https://git-lfs")
    except OSError:
        return False


# ---------------------------------------------------------------- 測定

def category_of(rel: Path) -> str:
    """同じ種類として比べる単位。Art/Models は領域（NAT・STR など）、他は Art/<種類> と RegionMap3D/<種類>、
    EnvironmentPackages/<パッケージ>。"""
    parts = rel.parts
    if "Models" in parts:
        i = parts.index("Models")
        if i + 1 < len(parts) - 1:
            return "/".join(parts[i:i + 2])
    for anchor in ("RegionMap3D", "EnvironmentPackages", "Art"):
        if anchor in parts:
            i = parts.index(anchor)
            if i + 1 < len(parts) - 1:
                return "/".join(parts[i:i + 2])
    return "/".join(parts[:-1][-2:])


GUID_RE = re.compile(r"^guid: ([0-9a-f]{32})", re.M)
EXTERNAL_RE = re.compile(r"type: UnityEngine:Material[\s\S]*?name: (.+?)\n\s*second: \{fileID: \d+, guid: ([0-9a-f]{32})")
TEXENV_RE = re.compile(r"- (_BaseMap|_MainTex|_BaseColorMap|_Albedo\w*):\s*\n\s*m_Texture: \{fileID: (-?\d+)(?:, guid: ([0-9a-f]{32}))?")


def build_guid_index(root: Path) -> dict:
    index = {}
    for meta in root.rglob("*.meta"):
        target = meta.with_suffix("")
        if target.suffix.lower() not in IMAGE_EXT and target.suffix.lower() not in (".mat", ".fbx"):
            continue
        try:
            m = GUID_RE.search(meta.read_text(encoding="utf-8", errors="replace")[:400])
        except OSError:
            continue
        if m:
            index[m.group(1)] = target
    return index


def unity_materials(fbx: Path, guid_index: dict):
    """FBX の .meta が割り当てた Unity のマテリアルと、それぞれの基本色のテクスチャ（無ければ None = 単色）。"""
    meta = fbx.with_name(fbx.name + ".meta")
    if not meta.exists():
        return []
    out = []
    for name, guid in EXTERNAL_RE.findall(meta.read_text(encoding="utf-8", errors="replace")):
        mat = guid_index.get(guid)
        tex = None
        if mat and mat.exists():
            for _, file_id, tguid in TEXENV_RE.findall(mat.read_text(encoding="utf-8", errors="replace")):
                if file_id != "0" and tguid and tguid in guid_index:
                    tex = guid_index[tguid]
                    break
        out.append((name.strip(), mat, tex))
    return out


def texture_px_near(fbx: Path, referenced: list[str]) -> int:
    """FBX が参照する画像、無ければ同じフォルダ（と Textures/）の画像のうち、名前が一番近いものの長辺。"""
    candidates = []
    for ref in referenced:
        name = Path(ref.replace("\\", "/")).name
        for d in (fbx.parent, fbx.parent / "Textures", fbx.parent.parent / "Textures"):
            p = d / name
            if p.exists():
                candidates.append(p)
    if not candidates:
        stem = re.sub(r"(_lod\d+|_near|_far|_\d+k)$", "", fbx.stem.lower())
        for d in (fbx.parent, fbx.parent / "Textures"):
            if d.is_dir():
                for p in d.iterdir():
                    if p.suffix.lower() in IMAGE_EXT and (stem[:6] in p.stem.lower()):
                        candidates.append(p)
    best = 0
    for p in candidates:
        if is_lfs_pointer(p):
            continue
        size = image_size(p)
        if size:
            best = max(best, max(size))
    return best


# パッケージは場所の単位。面数・測定結果に依存せず、表示用途で横断比較する。
PACKAGE_ROLES = {
    "thin-panel": "OfficeGlazing RainPilotCottageDoor EntryFloor RoadMarkings worn_road_marking Film OfficeFloor",
    "leaf-card": "FloatingLeaves VergeHerbs woodland_undergrowth",
    "shell": "OfficeShell QuarterEnvelope QuarterStructure ContextShopBlock",
    "hero-building": "Library RainPilotCottage Cottage QuarterDwelling",
    "industrial-building": "SiteOffice Warehouse Workshop",
    "interior": "OfficeInteriorDetails OfficeTrimAndPantry ReadingBay",
    "interior-fixture": "OfficeFileDrawer OfficeLinearLuminaire OfficeLockerLeaf OfficeStationeryCase",
    "context-building": "BrickBungalow WeatherboardCottage StuccoCottage Carport",
    "deck": "DeckFrame StonePlinth WalkDeck",
    "tree": "BankTree SpreadingTree woodland_tree",
    "understory": "GardenShrub forest_fern CourtyardFlowers",
    "ground-cover": "GroundFoliage graded_verge_grass raised_litter woodland_floor",
    "hero-deadwood": "StrandedWillowRoot uprooted_nurse_log",
    "deadwood": "decayed_stump wood_fragments",
    "drainage": "concrete_culvert_end corrugated_pipe_end rain_tank rainwater_connector",
    "gravel": "outlet_riprap_fan settled_shoulder_gravel",
    "grate": "AccessCover PitGrate TrenchGrate DrainGrate",
    "quay-fitting": "MooringBollard TireFender",
    "road-barrier": "GuidePost PipeBollard WheelStop TimberBollard StoneEdging",
    "fence": "BoundaryFence SlidingGate ServiceFence PicketFence",
    "utility": "RoofVentilator Switchboard WallPipeRun ACCondenser ExhaustDuct ServiceBox",
    "street-furniture": "StreetBench StreetTrashBin Mailbox ParkBench WheelieBin",
    "street-light": "StreetLamp YardLightPole",
    "sign": "ProjectingSign",
}
PACKAGE_ROLE = {name.lower(): role for role, names in PACKAGE_ROLES.items() for name in names.split()}


def is_lod0(row):
    return not re.search(r"_lod[1-9]|_far|far_", Path(row["path"]).stem.lower())


def density_group(row):
    category = row["category"]
    name = re.sub(r"_lod0$", "", Path(row["path"]).stem.lower())
    if category.startswith("EnvironmentPackages/"):
        if name.startswith("shopbuilding_"):
            role = "context-building"
        elif re.fullmatch(r"(plantedbeds|reedstand(east|west)?)[0-9]+", name):
            role = re.sub(r"(east|west)?[0-9]+$", "", name)
        else:
            role = PACKAGE_ROLE.get(name)
        if role == "deadwood":
            return "nature/deadwood"
        return "package/" + role if role else None
    if category == "Models/NAT":
        family = name.split("__")[0]
        if family == "nat_dry_root_log":
            return "nature/deadwood"
        if family.startswith(("nat_scan_", "nat_granite_", "nat_grassland_outcrop", "fractured_boulder",
                              "eroded_caprock", "stratified_ledge", "weathered_slab")):
            return "nature/rock"
        if family in ("nat_meadow_broadleaf", "nat_meadow_wind_broadleaf", "nat_alpine_conifer", "nat_riparian_fir"):
            return "nature/tree"
        if family in ("nat_meadow_leafy_shrub", "nat_meadow_shrub", "nat_meadow_thicket", "nat_meadow_cushion", "nat_coastal_shrub"):
            return "nature/shrub"
        if family in ("nat_pebble_cluster", "nat_river_pebble_patch"):
            return "nature/pebbles"
        return "nature/" + family
    if category == "Art/StreetProps" and name.startswith("car_"):
        return "street/vehicle"
    return category


def measure_density(rows, limit):
    groups = {}
    for r in rows:
        r.update(density_vs_category=None, density_side="", density_group="", density_group_size=0,
                 density_status="", density_view="near/LOD0")
        if not is_lod0(r) or Path(r["path"]).stem.lower().startswith(("farridges", "farcanyon", "distant")):
            r.update(density_status="excluded:far-or-lower-lod", density_view="far/lower-LOD")
        elif r["extent_m"] > limit:
            r["density_status"] = f"excluded:extent>{limit}m"
        else:
            group = density_group(r)
            if group is None:
                r["density_status"] = "unassessed:unknown-role"
                continue
            r["density_group"] = group
            groups.setdefault(group, []).append(r)
    for items in groups.values():
        for r in items:
            r["density_group_size"] = len(items)
            r["density_status"] = "measured" if len(items) >= 6 else "unassessed:group<6"
        pts = [(math.log10(max(r["area_m2"], 1e-4)), math.log10(max(r["tris"], 1))) for r in items]
        if len(pts) >= 6:
            mx = sum(p[0] for p in pts) / len(pts)
            my = sum(p[1] for p in pts) / len(pts)
            sxx = sum((p[0] - mx) ** 2 for p in pts)
            slope = sum((p[0] - mx) * (p[1] - my) for p in pts) / sxx if sxx > 1e-9 else 0.0
            slope = min(1.5, max(0.0, slope))
            icpt = median(p[1] - slope * p[0] for p in pts)
            for r, (x, y) in zip(items, pts):
                resid = y - (icpt + slope * x)
                r["density_vs_category"] = abs(resid)
                r["density_side"] = "coarse" if resid < 0 else "dense"


def read_registry(path: Path):
    # 目録の部品 → 実際の FBX（RegionPropAssetRegistry の Lod0/Lod1/Lod2）
    registry = []
    if path.exists() and not is_lfs_pointer(path):
        cat_id = None
        variant = None
        for line in path.read_text(encoding="utf-8", errors="replace").splitlines():
            m = re.match(r"\s*CatalogId: (\S+)", line)
            if m:
                cat_id = m.group(1)
                continue
            m = re.match(r"\s*- Variant: (.+)", line)
            if m:
                variant = {"catalog": cat_id, "variant": m.group(1).strip(), "lod0": None, "lod1": None, "lod2": None}
                registry.append(variant)
                continue
            m = re.match(r"\s*(Lod[012]): \{fileID: -?\d+(?:, guid: ([0-9a-f]{32}))?", line)
            if m and variant is not None:
                variant[m.group(1).lower()] = m.group(2)
    return registry


def pivot_score(rule, bottom, height):
    """許容範囲からの距離を、高さの5%と5cmの大きい方で割る。"""
    limits = {
        "stackable_upright": (0, 0),
        "modular_snap": (0, 0),
        "rubble_scatter": (-0.20, -0.08),
        "natural_embed": (-0.35 * height, -0.15 * height),
    }
    if rule not in limits:
        return None
    low, high = limits[rule]
    return max(low - bottom, bottom - high, 0) / max(0.05, height * 0.05)


def image_sv(path):
    """基本色の非透明画素の平均彩度・明度（HSV、0～255）。画像の読取には Pillow が必要。"""
    from PIL import Image, ImageStat
    try:
        with Image.open(path) as image:
            rgba = image.convert("RGBA")
            mask = rgba.getchannel("A")
            if mask.getbbox() is None:
                return None
            stats = ImageStat.Stat(rgba.convert("RGB").convert("HSV"), mask)
            return tuple(stats.mean[1:])
    except OSError:
        return None


def color_scores(samples):
    """同一 deformClass 内で S と V のうち大きい偏差を返す。"""
    if len(samples) < 6:
        return {}
    scores = dict.fromkeys(samples, 0.0)
    for axis in (0, 1):
        values = [pair[axis] for pair in samples.values()]
        center = median(values)
        mad = median(abs(value - center) for value in values)
        for key, pair in samples.items():
            delta = abs(pair[axis] - center)
            # MAD=0 なら中央値以外は全て5倍超。JSON に無限大を出さない。
            score = delta / mad if mad else (6.0 if delta else 0.0)
            scores[key] = max(scores[key], score)
    return scores


def main(argv=None) -> int:
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("--root", type=Path, default=Path("Assets"))
    ap.add_argument("--catalog", type=Path, default=Path("docs/02_design/environment-props-catalog.json"))
    ap.add_argument("--out", type=Path, required=True)
    ap.add_argument("--registry", type=Path, default=Path("Assets/Resources/RegionMap3D/RegionPropAssetRegistry.asset"))
    ap.add_argument("--criteria", type=Path, default=Path(__file__).resolve().parents[2] / "docs/quality/criteria.json")
    ap.add_argument("--commit", default="")
    a = ap.parse_args(argv)
    a.out.mkdir(parents=True, exist_ok=True)

    props = {}
    catalog = {}
    catalog_variants = {}
    if a.catalog.exists():
        doc = json.loads(a.catalog.read_text(encoding="utf-8"))
        for p in doc.get("props", []):
            cid = p["id"].lower()
            props[cid] = p
            d = p.get("dimensionsM") or {}
            if d:
                catalog[cid] = max(float(d.get(k, 0)) for k in ("x", "y", "z"))
            for vname, vd in (p.get("variantDimensionsM") or {}).items():
                if vd:
                    catalog_variants[(cid, vname.lower())] = max(float(vd.get(k, 0)) for k in ("x", "y", "z"))
    registry = read_registry(a.registry)

    guid_index = build_guid_index(a.root)
    base_maps = {}
    rows, pointers, unreadable = [], 0, 0
    for fbx in sorted(a.root.rglob("*")):
        if fbx.suffix.lower() != ".fbx" or not fbx.is_file():
            continue
        if is_lfs_pointer(fbx):
            pointers += 1
            continue
        try:
            m = measure_fbx(fbx)
        except (ValueError, struct.error, zlib.error, IndexError):
            m = None
        if not m:
            unreadable += 1
            continue
        rel = fbx.relative_to(a.root.parent) if a.root.parent != Path("") else fbx
        dims = m["dims"]
        extent = max(dims)
        # 表面積の目安（外接箱の表面）。面の細かさ = 三角形 / m²
        area = 2 * (dims[0] * dims[1] + dims[1] * dims[2] + dims[0] * dims[2])
        mats = unity_materials(fbx, guid_index)
        base_maps[rel.as_posix()] = {t for _, _, t in mats if t and t.is_file() and not is_lfs_pointer(t)}
        tex = 0
        for _, _, t in mats:
            if t is not None and t.exists() and not is_lfs_pointer(t):
                size = image_size(t)
                if size:
                    tex = max(tex, max(size))
        if not tex:
            tex = texture_px_near(fbx, m["textures"])
        untextured = sum(1 for _, _, t in mats if t is None) / len(mats) if mats else None
        rows.append({
            "path": str(rel).replace("\\", "/"),
            "category": category_of(rel),
            "extent_m": extent,
            "height_m": dims[1],
            "bottom_m": m["lo"][1],
            "color_status": "unassessed",
            "tris": m["tris"],
            "tri_density": m["tris"] / max(area, 1e-4),
            "area_m2": area,
            "has_uv": m["has_uv"],
            "texture_px": tex,
            "texel_density": tex / extent if tex and extent > 0 else 0.0,
            "catalog_extent_m": catalog.get(fbx.stem.lower()),
            "materials": len(mats),
            "material_slots": json.dumps(m["material_slots"], ensure_ascii=False),
            "untextured_share": untextured,
        })

    by_path = {r["path"]: r for r in rows}
    guid_to_row = {}
    for guid, target in guid_index.items():
        if target.suffix.lower() == ".fbx":
            rel = str(target.relative_to(a.root.parent) if a.root.parent != Path("") else target).replace("\\", "/")
            if rel in by_path:
                guid_to_row[guid] = by_path[rel]
    registry_rows = []
    for v in registry:
        r0, r1 = guid_to_row.get(v["lod0"]), guid_to_row.get(v["lod1"])
        registry_rows.append((v, r0, r1))

    criteria = json.loads(a.criteria.read_text(encoding="utf-8"))
    limit = next(c for c in criteria["criteria"] if c["id"] == "asset.density_consistency")["applies_to"]["extent_m_max"]
    measure_density(rows, limit)

    # テクセル比較は従来のフォルダ単位・寸法制限なし。
    by_cat = {}
    for r in rows:
        r["texel_vs_category"] = None
        if is_lod0(r):
            by_cat.setdefault(r["category"], []).append(r)
    for items in by_cat.values():
        texs = [r["texel_density"] for r in items if r["texel_density"] > 0]
        mt = median(texs) if len(texs) >= 3 else None
        for r in items:
            r["texel_vs_category"] = abs(math.log10(r["texel_density"] / mt)) if mt and r["texel_density"] > 0 else None

    ms = []

    def add(metric, subject, value, unit, where=None):
        if value is None or (isinstance(value, float) and not math.isfinite(value)):
            return
        item = {"metric": metric, "subject": subject, "value": round(float(value), 6), "unit": unit}
        if where:
            item["where"] = where
        ms.append(item)

    for r in rows:
        where = f"category={r['category']};extent_m={r['extent_m']:.2f}"
        add("asset.tri_density", r["path"], r["tri_density"], "tris/m2", where)
        add("asset.has_uv", r["path"], 1.0 if r["has_uv"] else 0.0, "bool", where)
        add("asset.density_spread_log10", r["path"], r["density_vs_category"], "log10",
            where + f";group={r['density_group']};n={r['density_group_size']};side={r['density_side']}")
        add("asset.texel_spread_log10", r["path"], r["texel_vs_category"], "log10", where)
        if r["untextured_share"] is not None:
            add("asset.untextured_material_share", r["path"], r["untextured_share"], "share",
                where + f";materials={r['materials']}")
        if r["texture_px"]:
            add("asset.texel_density_px_per_m", r["path"], r["texel_density"], "px/m", where)
        if r["catalog_extent_m"]:
            add("asset.catalog_extent_ratio_log10", r["path"],
                abs(math.log10(max(r["extent_m"], 1e-4) / r["catalog_extent_m"])), "log10",
                where + f";catalog_extent_m={r['catalog_extent_m']:.2f}")
    groups = {}
    colors = {}
    if not PIL_AVAILABLE:
        print("Pillow が無いため基本色は未測定", file=sys.stderr)
    for v, r0, r1 in registry_rows:
        subject = f"{v['catalog']}/{v['variant']}"
        cid = (v["catalog"] or "").lower()
        var = (v["variant"] or "").lower()
        cat_extent = (
            catalog_variants.get((cid, var))
            or catalog_variants.get((cid, f"{cid}__{var}"))
            or catalog.get(cid)
        )
        if r0 and cid in props:
            rule = props[cid].get("pivotRule")
            group = props[cid].get("deformClass")
            bottom, height = r0["bottom_m"], r0["height_m"]
            add("asset.pivot_error_ratio", subject, pivot_score(rule, bottom, height), "ratio",
                f"pivotRule={rule};bottom_m={bottom:.4f};height_m={height:.4f}")
            if group and PIL_AVAILABLE:
                pairs = []
                for path in sorted(base_maps[r0["path"]]):
                    if path not in colors:
                        colors[path] = image_sv(path)
                    if colors[path] is not None:
                        pairs.append(colors[path])
                if pairs:
                    pair = tuple(sum(axis) / len(axis) for axis in zip(*pairs))
                    groups.setdefault(group, {})[subject] = (r0, pair)
        if r0 and cat_extent:
            add("asset.catalog_extent_ratio_log10", subject, abs(math.log10(max(r0["extent_m"], 1e-4) / cat_extent)), "log10",
                f"path={r0['path']};extent_m={r0['extent_m']:.2f};catalog_extent_m={cat_extent:.2f}")
        if r0 and r1:
            add("asset.lod_extent_ratio_log10", subject, abs(math.log10(max(r1["extent_m"], 1e-4) / max(r0["extent_m"], 1e-4))), "log10",
                f"lod0={r0['path']};lod1={r1['path']}")
    for group, entries in groups.items():
        scores = color_scores({key: pair for key, (_, pair) in entries.items()})
        for key, (row, (sat, val)) in entries.items():
            row["color_status"] = "measured" if scores else "unassessed:group<6"
            add("asset.color_mad", key, scores.get(key), "MAD",
                f"deformClass={group};n={len(entries)};S={sat:.3f};V={val:.3f}")
    add("asset.registry_variants", "RegionPropAssetRegistry", float(len(registry_rows)), "variants",
        f"Lod0 の FBX が見つかった {sum(1 for _, r0, _ in registry_rows if r0)} 件")
    add("asset.lfs_pointer_count", "Assets", float(pointers), "files", "LFS の実体が無く測れなかった FBX")
    add("asset.unreadable_count", "Assets", float(unreadable), "files", "読めなかった FBX（ASCII 形式・壊れ）")

    with (a.out / "assets.csv").open("w", newline="", encoding="utf-8") as f:
        w = csv.DictWriter(f, fieldnames=list(rows[0].keys()) if rows else ["path"])
        w.writeheader()
        for r in rows:
            w.writerow(r)
    coverage = {}
    for r in rows:
        status = r["density_status"]
        coverage[status] = coverage.get(status, 0) + 1
    doc = {
        "kit": "quality-kit/1",
        "probe": "vastcore.assets",
        "probe_version": "4",
        "measured_at": datetime.now(timezone.utc).strftime("%Y-%m-%dT%H:%M:%SZ"),
        "run": {"root": str(a.root), "fbx": str(len(rows)), "lfs_pointers": str(pointers),
                "unreadable": str(unreadable), "commit": a.commit, "density_coverage": coverage},
        "measurements": ms,
    }
    (a.out / "measurements.json").write_text(json.dumps(doc, ensure_ascii=False, indent=1), encoding="utf-8")
    print(f"FBX {len(rows)} 件を測定（LFS ポインタ {pointers}、読めない {unreadable}）→ {a.out / 'measurements.json'}")
    return 0


if __name__ == "__main__":
    sys.exit(main())
