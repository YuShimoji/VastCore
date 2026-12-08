"""Cycles bake materials for the stage 9 street props.

Each material key builds a node tree that outputs albedo, roughness, metallic, texture AO and a shading normal,
from the P1 surface tiles (scripts/build-street-surfaces.py, 4 m periodic tiles at 512 px/m sampled through the
`metric` UV) plus wear that depends on the object:
    edge wear   Bevel-node normal vs the true normal (convex edges) broken up by noise; paint chips to primer and
                rust, timber bleaches, plastic scuffs paler, concrete chips paler
    base grime  object height above the ground (z = 0) with noise: soil and splash on the lowest 0.2-0.6 m
    cavity dirt ambient occlusion within 0.12 m
    run streaks vertically stretched noise under painted and galvanized parts
One value node per material (WEAR) scales all of it: 0.3 = kept, 1.0 = old. The bake swaps the material output
between an Emission of each channel and the Principled BSDF (for the normal pass).
"""
import math
import os

import bpy

TILE_M = 4.0  # metres per tile

# base colours of the P1 tiles (sRGB 0-255), to recolour a tile: albedo * lin(target) / lin(base)
TILE_BASE = {
    "paint_rustbrown": (128, 74, 50), "paint_green": (40, 66, 50), "galvanized": (150, 154, 156),
    "timber_pole": (104, 90, 76), "concrete": (170, 167, 160), "hdpe": (42, 74, 54), "rubber": (36, 35, 34),
    "rust": (110, 62, 38),
}


def lin(c):
    c = c / 255.0
    return c / 12.92 if c <= 0.04045 else ((c + 0.055) / 1.055) ** 2.4


def lin3(rgb):
    return tuple(lin(c) for c in rgb)


# key -> spec. kind decides the wear rules; tile = P1 surface; recolor = target sRGB colour of the tile;
# flat = constant albedo (sRGB) without a tile; image = sign face (work/signs/<name>.png) on the img UV.
SPECS = {
    "paint_rustbrown": dict(kind="paint", tile="paint_rustbrown"),
    "paint_green": dict(kind="paint", tile="paint_green"),
    "paint_black": dict(kind="paint", tile="paint_green", recolor=(36, 38, 38)),
    "paint_grey": dict(kind="paint", tile="paint_green", recolor=(98, 100, 100)),
    "paint_cream": dict(kind="paint", tile="paint_green", recolor=(206, 196, 170)),
    "galvanized": dict(kind="galv", tile="galvanized"),
    "aluminium": dict(kind="galv", tile="galvanized", recolor=(182, 184, 186), rough_add=0.06),
    "timber_pole": dict(kind="timber", tile="timber_pole"),
    "timber_bench": dict(kind="timber", tile="timber_pole", recolor=(142, 104, 72), rough_add=-0.12),
    "concrete": dict(kind="concrete", tile="concrete"),
    "concrete_yellow": dict(kind="concrete_paint", tile="concrete", paint=(214, 172, 44)),
    "hdpe_green": dict(kind="plastic", tile="hdpe"),
    "hdpe_red": dict(kind="plastic", tile="hdpe", recolor=(158, 38, 34)),
    "hdpe_yellow": dict(kind="plastic", tile="hdpe", recolor=(222, 182, 38)),
    "plastic_black": dict(kind="plastic", tile="hdpe", recolor=(30, 30, 30)),
    "rubber": dict(kind="rubber", tile="rubber"),
    "rust": dict(kind="rubber", tile="rust"),
    "rubber_stripes": dict(kind="rubber", tile="rubber", stripes=(232, 188, 28)),
    "tyre": dict(kind="rubber", tile="rubber", recolor=(30, 30, 30)),
    "porcelain": dict(kind="glazed", tile="paint_rustbrown", recolor=(104, 58, 38), rough_set=0.18),
    "fibreglass": dict(kind="plastic", tile="hdpe", recolor=(214, 210, 198)),
    "glass": dict(kind="glass", flat=(18, 22, 24), rough=0.05, metal=0.0),
    "lamp_glass": dict(kind="glass", flat=(214, 210, 196), rough=0.35, metal=0.0),
    "lens_red": dict(kind="glass", flat=(150, 20, 18), rough=0.12, metal=0.0),
    "lens_amber": dict(kind="glass", flat=(214, 120, 20), rough=0.12, metal=0.0),
    "lens_clear": dict(kind="glass", flat=(170, 176, 180), rough=0.08, metal=0.3),
    "chrome": dict(kind="chrome", flat=(196, 198, 200), rough=0.16, metal=1.0),
    "alloy": dict(kind="chrome", flat=(168, 170, 172), rough=0.3, metal=1.0),
    "wire": dict(kind="flat", flat=(38, 38, 38), rough=0.6, metal=0.0),
}
CARPAINT = {"white": (226, 226, 222), "red": (128, 14, 20), "silver": (150, 154, 158), "blue": (34, 52, 92),
            "charcoal": (52, 54, 58)}
for _n, _c in CARPAINT.items():
    SPECS["carpaint_" + _n] = dict(kind="carpaint", flat=_c, rough=0.28, metal=0.0 if _n != "silver" else 0.45)


def spec_for(key):
    if key.startswith("img:"):
        return dict(kind="image", image=key[4:])
    if key.startswith("fabric:"):
        return dict(kind="fabric", image=key[7:])
    return SPECS[key]


class NB:
    def __init__(self, mat):
        mat.use_nodes = True
        self.t = mat.node_tree
        self.t.nodes.clear()

    def node(self, kind, **props):
        n = self.t.nodes.new(kind)
        for k, v in props.items():
            setattr(n, k, v)
        return n

    def link(self, a, b):
        self.t.links.new(a, b)

    def put(self, sock, v):
        if isinstance(v, bpy.types.NodeSocket):
            self.link(v, sock)
        elif sock.type in ("VECTOR", "RGBA") and not isinstance(v, (tuple, list)):
            sock.default_value = (v,) * len(sock.default_value)
        else:
            sock.default_value = v

    def val(self, v):
        n = self.node("ShaderNodeValue")
        n.outputs[0].default_value = v
        return n.outputs[0]

    def vec(self, c):
        n = self.node("ShaderNodeCombineXYZ")
        for i in range(3):
            n.inputs[i].default_value = c[i]
        return n.outputs[0]

    def m(self, op, a, b=None, clamp=False):
        n = self.node("ShaderNodeMath", operation=op, use_clamp=clamp)
        self.put(n.inputs[0], a)
        if b is not None:
            self.put(n.inputs[1], b)
        return n.outputs[0]

    def v(self, op, a, b=None, scale=None):
        n = self.node("ShaderNodeVectorMath", operation=op)
        self.put(n.inputs[0], a)
        if b is not None:
            self.put(n.inputs[1], b)
        if scale is not None:
            self.put(n.inputs[3], scale)
        return n.outputs[1] if op in ("DOT_PRODUCT", "LENGTH", "DISTANCE") else n.outputs[0]

    def rng(self, x, a, b, c=0.0, d=1.0):
        n = self.node("ShaderNodeMapRange", clamp=True)
        self.put(n.inputs[0], x)
        self.put(n.inputs[1], a)
        self.put(n.inputs[2], b)
        self.put(n.inputs[3], c)
        self.put(n.inputs[4], d)
        return n.outputs[0]

    def clerp(self, a, b, t):
        return self.v("ADD", a, self.v("SCALE", self.v("SUBTRACT", b, a), scale=t))

    def flerp(self, a, b, t):
        return self.m("ADD", a, self.m("MULTIPLY", self.m("SUBTRACT", b, a), t))

    def noise(self, vec, scale, detail=4.0, rough=0.55):
        n = self.node("ShaderNodeTexNoise")
        self.put(n.inputs["Vector"], vec)
        n.inputs["Scale"].default_value = scale
        n.inputs["Detail"].default_value = detail
        n.inputs["Roughness"].default_value = rough
        return n.outputs[0]

    def image(self, img, uv):
        n = self.node("ShaderNodeTexImage", image=img, interpolation="Linear")
        self.put(n.inputs[0], uv)
        return n


_IMAGES = {}


def clear_cache():
    """Forget loaded images (a factory reset removes them)."""
    _IMAGES.clear()


def load_image(path, colour):
    key = (path, colour)
    if key not in _IMAGES:
        img = bpy.data.images.load(path, check_existing=True)
        img.colorspace_settings.name = "sRGB" if colour else "Non-Color"
        _IMAGES[key] = img
    return _IMAGES[key]


def build_material(key, surfaces, signs_dir):
    """Returns (material, handles). handles: wear value socket owner, channel sockets, output nodes."""
    sp = spec_for(key)
    mat = bpy.data.materials.new("bake_" + key.replace(":", "_"))
    nb = NB(mat)
    kind = sp["kind"]
    tc = nb.node("ShaderNodeTexCoord")
    obj = tc.outputs["Object"]
    uvm = nb.node("ShaderNodeUVMap", uv_map="metric").outputs[0]
    uvi = nb.node("ShaderNodeUVMap", uv_map="img").outputs[0]
    tuv = nb.v("SCALE", uvm, scale=1.0 / TILE_M)
    wear_node = nb.node("ShaderNodeValue")
    wear_node.outputs[0].default_value = 0.3
    W = wear_node.outputs[0]
    sep = nb.node("ShaderNodeSeparateXYZ")
    nb.link(obj, sep.inputs[0])
    z = sep.outputs[2]

    # ---- base surface
    nrm_col = None
    tex_ao = nb.val(1.0)
    if "tile" in sp:
        t = sp["tile"]
        col = nb.image(load_image(os.path.join(surfaces, f"{t}_Color.jpg"), True), tuv).outputs[0]
        rough = nb.image(load_image(os.path.join(surfaces, f"{t}_Roughness.jpg"), False), tuv).outputs[0]
        metal = nb.image(load_image(os.path.join(surfaces, f"{t}_Metallic.jpg"), False), tuv).outputs[0]
        tex_ao = nb.image(load_image(os.path.join(surfaces, f"{t}_AmbientOcclusion.jpg"), False), tuv).outputs[0]
        nrm_col = nb.image(load_image(os.path.join(surfaces, f"{t}_NormalGL.jpg"), False), tuv).outputs[0]
        if "recolor" in sp:
            base = lin3(TILE_BASE[t])
            tgt = lin3(sp["recolor"])
            col = nb.v("MULTIPLY", col, nb.vec([tgt[i] / base[i] for i in range(3)]))
        if "rough_add" in sp:
            rough = nb.m("ADD", rough, sp["rough_add"], clamp=True)
        if "rough_set" in sp:
            rough = nb.val(sp["rough_set"])
        rough = nb.m("MULTIPLY", rough, 1.0)
    elif kind in ("image", "fabric"):
        img = load_image(os.path.join(signs_dir, sp["image"] + ".png"), True)
        col = nb.image(img, uvi).outputs[0]
        fine = nb.noise(obj, 90.0, 3.0)
        col = nb.v("MULTIPLY", col, nb.m("ADD", 0.94, nb.m("MULTIPLY", fine, 0.1)))
        rough = nb.val(0.45 if kind == "image" else 0.85)
        metal = nb.val(0.0)
    else:
        c = lin3(sp["flat"])
        fine = nb.noise(obj, 40.0, 3.0)
        col = nb.v("MULTIPLY", nb.vec(c), nb.m("ADD", 0.97, nb.m("MULTIPLY", fine, 0.06)))
        rough = nb.val(sp["rough"])
        metal = nb.val(sp["metal"])

    if "stripes" in sp:  # yellow reflective bands across a wheel stop (object x in metres)
        sx = nb.m("ABSOLUTE", sep.outputs[0])
        band = nb.rng(nb.m("PINGPONG", sx, 0.275), 0.2, 0.21)
        band = nb.m("MULTIPLY", band, nb.rng(z, 0.03, 0.035))
        col = nb.clerp(col, nb.vec(lin3(sp["stripes"])), band)
        rough = nb.flerp(rough, 0.55, band)
    if kind == "concrete_paint":
        paint_n = nb.noise(obj, 3.0, 6.0, 0.6)
        keep = nb.rng(nb.m("SUBTRACT", paint_n, nb.m("MULTIPLY", W, 0.25)), 0.32, 0.4)
        paint_col = nb.v("MULTIPLY", nb.vec(lin3(sp["paint"])), nb.m("ADD", 0.85, nb.m("MULTIPLY", paint_n, 0.3)))
        col = nb.clerp(col, paint_col, keep)
        rough = nb.flerp(rough, 0.7, keep)

    # ---- masks
    bev = nb.node("ShaderNodeBevel", samples=8)
    bev.inputs["Radius"].default_value = 0.012
    geo = nb.node("ShaderNodeNewGeometry")
    edge = nb.m("SUBTRACT", 1.0, nb.v("DOT_PRODUCT", bev.outputs[0], geo.outputs["Normal"]))
    edge = nb.rng(edge, 0.004, 0.06)
    n_mid = nb.noise(obj, 7.0, 6.0, 0.6)
    n_fine = nb.noise(obj, 38.0, 3.0, 0.5)
    brk = nb.m("ADD", nb.m("MULTIPLY", nb.m("SUBTRACT", n_mid, 0.5), 1.1), nb.m("MULTIPLY", nb.m("SUBTRACT", n_fine, 0.5), 0.5))
    thr = nb.m("SUBTRACT", 1.0, nb.m("MULTIPLY", W, 0.62))
    ew = nb.rng(nb.m("ADD", edge, brk), thr, nb.m("ADD", thr, 0.12))
    edge_scale = {"paint": 1.0, "galv": 0.6, "timber": 0.8, "concrete": 0.7, "concrete_paint": 0.7, "plastic": 0.7,
                  "rubber": 0.3, "glazed": 0.3, "carpaint": 0.12, "chrome": 0.0, "glass": 0.0, "image": 0.25,
                  "fabric": 0.0, "flat": 0.0}[kind]
    ew = nb.m("MULTIPLY", ew, edge_scale)
    lift = nb.m("ADD", 0.18, nb.m("MULTIPLY", W, 0.45))
    ground = nb.rng(nb.m("ADD", z, nb.m("MULTIPLY", nb.m("SUBTRACT", n_mid, 0.5), 0.3)), 0.0, lift, 1.0, 0.0)
    ground = nb.m("MULTIPLY", ground, nb.m("ADD", 0.25, nb.m("MULTIPLY", W, 0.75)))
    ao = nb.node("ShaderNodeAmbientOcclusion", samples=8, only_local=True)
    ao.inputs["Distance"].default_value = 0.12
    cav = nb.m("MULTIPLY", nb.m("SUBTRACT", 1.0, ao.outputs["AO"]), nb.m("ADD", 0.2, nb.m("MULTIPLY", W, 0.6)))
    stretch = nb.v("MULTIPLY", obj, nb.vec((16.0, 16.0, 0.9)))
    streak = nb.rng(nb.noise(stretch, 1.0, 3.0, 0.5), 0.56, 0.74)
    streak_scale = {"paint": 0.55, "galv": 0.45, "concrete": 0.35, "concrete_paint": 0.35, "timber": 0.25,
                    "carpaint": 0.25, "image": 0.3, "plastic": 0.15}.get(kind, 0.0)
    streak = nb.m("MULTIPLY", streak, nb.m("MULTIPLY", W, streak_scale))

    # ---- wear colour
    if kind == "paint":
        rustc = nb.image(load_image(os.path.join(surfaces, "rust_Color.jpg"), True), tuv).outputs[0]
        primer = nb.vec(lin3((118, 114, 106)))
        worn = nb.clerp(primer, rustc, nb.rng(n_fine, 0.45, 0.6))
        worn_rough = 0.82
    elif kind == "galv":
        worn = nb.v("SCALE", col, scale=0.62)
        worn_rough = 0.75
    elif kind == "timber":
        worn = nb.v("MULTIPLY", col, nb.vec((1.35, 1.32, 1.28)))
        worn_rough = 0.9
    elif kind in ("concrete", "concrete_paint"):
        worn = nb.v("MULTIPLY", col, nb.vec((1.2, 1.2, 1.18)))
        worn_rough = 0.95
    elif kind == "plastic":
        worn = nb.v("ADD", nb.v("SCALE", col, scale=1.25), nb.vec((0.035, 0.035, 0.035)))
        worn_rough = 0.85
    else:
        worn = nb.v("SCALE", col, scale=0.85)
        worn_rough = 0.7
    col = nb.clerp(col, worn, ew)
    rough = nb.flerp(rough, worn_rough, ew)
    if kind in ("paint", "galv"):
        metal = nb.flerp(metal, 0.0 if kind == "paint" else 0.5, ew)
    dirt = nb.vec(lin3((96, 84, 66)) if kind != "carpaint" else lin3((150, 130, 104)))
    col = nb.clerp(col, nb.v("MULTIPLY", dirt, nb.m("ADD", 0.7, nb.m("MULTIPLY", n_fine, 0.6))), nb.m("MULTIPLY", ground, 0.85))
    rough = nb.flerp(rough, 0.92, ground)
    metal = nb.flerp(metal, 0.0, ground)
    col = nb.v("SCALE", col, scale=nb.m("SUBTRACT", 1.0, nb.m("MULTIPLY", cav, 0.55)))
    col = nb.clerp(col, nb.v("MULTIPLY", col, nb.vec((0.62, 0.52, 0.42))), streak)
    rough = nb.flerp(rough, 0.85, nb.m("MULTIPLY", streak, 0.6))

    # ---- normal: tile detail + rounded edges
    if nrm_col is not None:
        nm = nb.node("ShaderNodeNormalMap", space="TANGENT", uv_map="metric")
        nb.link(nrm_col, nm.inputs["Color"])
        nm.inputs["Strength"].default_value = 1.0
        bev2 = nb.node("ShaderNodeBevel", samples=8)
        bev2.inputs["Radius"].default_value = 0.004
        nb.link(nm.outputs[0], bev2.inputs["Normal"])
        normal = bev2.outputs[0]
    else:
        bev2 = nb.node("ShaderNodeBevel", samples=8)
        bev2.inputs["Radius"].default_value = 0.004
        normal = bev2.outputs[0]

    bsdf = nb.node("ShaderNodeBsdfPrincipled")
    nb.put(bsdf.inputs["Base Color"], col)
    nb.put(bsdf.inputs["Roughness"], nb.m("MAXIMUM", nb.m("MINIMUM", rough, 1.0), 0.02))
    nb.put(bsdf.inputs["Metallic"], metal)
    nb.link(normal, bsdf.inputs["Normal"])
    emit = nb.node("ShaderNodeEmission")
    emit.inputs["Strength"].default_value = 1.0
    out = nb.node("ShaderNodeOutputMaterial")
    target = nb.node("ShaderNodeTexImage")
    mat.node_tree.nodes.active = target
    handles = dict(wear=wear_node, color=col, rough=nb.m("MAXIMUM", nb.m("MINIMUM", rough, 1.0), 0.02), metal=metal,
                   texao=tex_ao, bsdf=bsdf, emit=emit, out=out, target=target, nb=nb)
    nb.link(bsdf.outputs[0], out.inputs["Surface"])
    return mat, handles


def set_channel(h, channel):
    nb = h["nb"]
    links = nb.t.links
    for l in list(h["out"].inputs["Surface"].links):
        links.remove(l)
    for l in list(h["emit"].inputs["Color"].links):
        links.remove(l)
    if channel == "normal":
        links.new(h["bsdf"].outputs[0], h["out"].inputs["Surface"])
        return
    links.new(h[channel], h["emit"].inputs["Color"])
    links.new(h["emit"].outputs[0], h["out"].inputs["Surface"])


def preview_material(name, maps):
    """Principled material wired like URP Lit from baked maps: dict channel -> image path."""
    mat = bpy.data.materials.new(name)
    nb = NB(mat)
    uv = nb.node("ShaderNodeUVMap", uv_map="UVMap").outputs[0]
    bsdf = nb.node("ShaderNodeBsdfPrincipled")
    col = nb.image(load_image(maps["Color"], True), uv).outputs[0]
    if "AmbientOcclusion" in maps:  # preview only: darken the albedo a little by AO (Unity applies it to ambient)
        ao = nb.image(load_image(maps["AmbientOcclusion"], False), uv).outputs[0]
        col = nb.v("MULTIPLY", col, nb.m("ADD", 0.45, nb.m("MULTIPLY", ao, 0.55)))
    nb.put(bsdf.inputs["Base Color"], col)
    nb.put(bsdf.inputs["Roughness"], nb.image(load_image(maps["Roughness"], False), uv).outputs[0])
    if "Metallic" in maps:
        nb.put(bsdf.inputs["Metallic"], nb.image(load_image(maps["Metallic"], False), uv).outputs[0])
    nm = nb.node("ShaderNodeNormalMap", space="TANGENT", uv_map="UVMap")
    nb.link(nb.image(load_image(maps["NormalGL"], False), uv).outputs[0], nm.inputs["Color"])
    nb.link(nm.outputs[0], bsdf.inputs["Normal"])
    out = nb.node("ShaderNodeOutputMaterial")
    nb.link(bsdf.outputs[0], out.inputs["Surface"])
    return mat


def flat_material(name, rgb, rough):
    mat = bpy.data.materials.new(name)
    nb = NB(mat)
    bsdf = nb.node("ShaderNodeBsdfPrincipled")
    bsdf.inputs["Base Color"].default_value = (*lin3(rgb), 1.0)
    bsdf.inputs["Roughness"].default_value = rough
    out = nb.node("ShaderNodeOutputMaterial")
    nb.link(bsdf.outputs[0], out.inputs["Surface"])
    return mat
