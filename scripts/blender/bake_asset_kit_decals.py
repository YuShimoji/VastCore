"""Bake procedural URP decal maps (color, opacity, roughness, height, OpenGL normal) with Cycles nodes.

    blender -b --factory-startup --python scripts/blender/bake_asset_kit_decals.py -- <decals.json>

Called by scripts/asset_kit_batch.py (step "decals") for the weathering decals ambientCG does not publish. Each decal
is a plane of the projector's real size (metres); patterns are built in metric object space, so 1 m of pattern is
1 m on the street regardless of the image size. Output PNGs go to <work>/ and the batch script packs the final set.
"""

import json
import math
import sys
from pathlib import Path

import bpy


class Graph:
    """Small helper to wire Cycles shader nodes from Python."""

    def __init__(self, material):
        self.tree = material.node_tree
        self.tree.nodes.clear()
        self.coords = self.node("ShaderNodeTexCoord").outputs["Object"]
        xyz = self.node("ShaderNodeSeparateXYZ", Vector=self.coords)
        self.x, self.y = xyz.outputs["X"], xyz.outputs["Y"]

    def node(self, kind, **inputs):
        n = self.tree.nodes.new(kind)
        for key, value in inputs.items():
            self.set(n.inputs[key], value)
        return n

    def set(self, socket, value):
        if isinstance(value, bpy.types.NodeSocket):
            self.tree.links.new(value, socket)
        else:
            socket.default_value = value

    def math(self, op, a, b=0.0, clamp=False):
        n = self.tree.nodes.new("ShaderNodeMath")
        n.operation = op
        n.use_clamp = clamp
        self.set(n.inputs[0], a)
        self.set(n.inputs[1], b)
        return n.outputs[0]

    def remap(self, value, lo, hi, to_lo=0.0, to_hi=1.0, smooth=True):
        n = self.tree.nodes.new("ShaderNodeMapRange")
        n.interpolation_type = "SMOOTHSTEP" if smooth else "LINEAR"
        n.clamp = True
        self.set(n.inputs["Value"], value)
        n.inputs["From Min"].default_value = lo
        n.inputs["From Max"].default_value = hi
        n.inputs["To Min"].default_value = to_lo
        n.inputs["To Max"].default_value = to_hi
        return n.outputs["Result"]

    def vec(self, x, y, z=0.0):
        return self.node("ShaderNodeCombineXYZ", X=x, Y=y, Z=z).outputs["Vector"]

    def noise(self, vector, scale, detail=4.0, roughness=0.55):
        n = self.node("ShaderNodeTexNoise", Vector=vector, Scale=scale, Detail=detail, Roughness=roughness)
        return n.outputs["Fac"]

    def voronoi(self, vector, scale, randomness=1.0):
        n = self.node("ShaderNodeTexVoronoi", Vector=vector, Scale=scale, Randomness=randomness)
        return n.outputs["Distance"]

    def mix(self, a, b, factor):
        n = self.tree.nodes.new("ShaderNodeMix")
        n.data_type = "RGBA"
        self.set(n.inputs["Factor"], factor)
        self.set(n.inputs["A"], a)
        self.set(n.inputs["B"], b)
        return n.outputs["Result"]

    def lerp(self, a, b, factor):
        return self.math("ADD", a, self.math("MULTIPLY", self.math("SUBTRACT", b, a), factor))


def asphalt_sealed_patch(g, w, h):
    # Cut-and-fill road repair: fresh dark binder with exposed aggregate, ringed by a glossy tar seal.
    jitter = g.math("MULTIPLY", g.math("SUBTRACT", g.noise(g.coords, 3.0), 0.5), 0.07)
    box = g.math("MAXIMUM", g.math("DIVIDE", g.math("ABSOLUTE", g.x), w * 0.43),
                 g.math("DIVIDE", g.math("ABSOLUTE", g.y), h * 0.40))
    d = g.math("ADD", box, jitter)
    inner = g.remap(d, 0.965, 1.0, 1.0, 0.0)
    seal_width = g.lerp(0.018, 0.05, g.noise(g.coords, 7.0))
    band = g.remap(g.math("DIVIDE", g.math("ABSOLUTE", g.math("SUBTRACT", d, 1.0)), seal_width), 0.0, 1.0, 1.0, 0.0)
    stones = g.remap(g.voronoi(g.coords, 55.0), 0.12, 0.42, 1.0, 0.0)
    fine = g.noise(g.coords, 180.0, detail=2.0)
    alpha = g.math("MAXIMUM", g.math("MULTIPLY", inner, 0.96), band, clamp=True)
    patch = g.mix((0.045, 0.045, 0.048, 1), (0.17, 0.162, 0.15, 1), g.math("ADD", g.math("MULTIPLY", stones, 0.6),
                                                                          g.math("MULTIPLY", fine, 0.12)))
    color = g.mix(patch, (0.018, 0.018, 0.02, 1), band)
    rough = g.lerp(g.math("SUBTRACT", 0.8, g.math("MULTIPLY", stones, 0.12)), 0.3, band)
    height = g.math("ADD", g.math("ADD", g.math("MULTIPLY", stones, 0.5), g.math("MULTIPLY", fine, 0.15)),
                    g.math("MULTIPLY", band, 0.45))
    return color, alpha, rough, height


def tire_skid_marks(g, w, h):
    # Two locked-wheel skid trails 1.56 m apart (car track), 0.21 m wide, heavy at the start and fading out.
    tracks = None
    ribs = None
    for side, phase in ((1.0, 0.0), (-1.0, 1.7)):
        drift = g.math("MULTIPLY", g.math("SINE", g.math("ADD", g.math("MULTIPLY", g.x, 0.9), phase)), 0.05)
        centre = g.math("ADD", drift, 0.78 * side)
        offset = g.math("SUBTRACT", g.y, centre)
        dy = g.math("ABSOLUTE", offset)
        core = g.remap(dy, 0.092, 0.106, 1.0, 0.0)
        # Tread ribs: rubber is laid by the ribs, the four circumferential grooves stay lighter (35 mm pitch).
        rib = g.remap(g.math("SINE", g.math("MULTIPLY", offset, math.tau / 0.035)), -0.7, 0.3, 0.62, 1.0)
        tracks = core if tracks is None else g.math("MAXIMUM", tracks, core)
        ribs = g.math("MULTIPLY", rib, core) if ribs is None else g.math("MAXIMUM", ribs, g.math("MULTIPLY", rib, core))
    strength = g.math("MULTIPLY", g.remap(g.x, -w * 0.5, w * 0.5, 1.0, 0.35, smooth=False),
                      g.math("MULTIPLY", g.remap(g.x, -w * 0.5, -w * 0.5 + 0.12, 0.0, 1.0),
                             g.remap(g.x, w * 0.5 - 0.8, w * 0.5, 1.0, 0.0)))
    streak = g.noise(g.vec(g.math("MULTIPLY", g.x, 2.0), g.math("MULTIPLY", g.y, 420.0)), 1.0, detail=6.0)
    breakup = g.remap(g.noise(g.vec(g.math("MULTIPLY", g.x, 1.6), g.math("MULTIPLY", g.y, 4.0)), 1.0), 0.36, 0.56)
    alpha = g.math("MULTIPLY", g.math("MULTIPLY", ribs, strength),
                   g.math("MULTIPLY", g.lerp(0.55, 1.0, streak), g.lerp(0.45, 1.0, breakup)))
    alpha = g.math("MULTIPLY", alpha, 1.05, clamp=True)
    color = g.mix((0.032, 0.031, 0.033, 1), (0.015, 0.015, 0.016, 1), streak)
    rough = g.lerp(0.66, 0.4, ribs)
    height = g.math("MULTIPLY", g.math("MULTIPLY", streak, ribs), 0.08)
    return color, alpha, rough, height


def oil_drip_stain(g, w, h):
    # A parked-car drip: one soaked blot with a darker drying ring and scattered satellite drops.
    warp = g.vec(g.math("MULTIPLY", g.math("SUBTRACT", g.noise(g.coords, 2.5), 0.5), 0.22),
                 g.math("MULTIPLY", g.math("SUBTRACT", g.noise(g.vec(g.y, g.x, 4.1), 2.5), 0.5), 0.22))
    add = g.tree.nodes.new("ShaderNodeVectorMath")
    add.operation = "ADD"
    g.set(add.inputs[0], g.coords)
    g.set(add.inputs[1], warp)
    length = g.tree.nodes.new("ShaderNodeVectorMath")
    length.operation = "LENGTH"
    g.set(length.inputs[0], add.outputs["Vector"])
    r = length.outputs["Value"]
    blot = g.remap(r, 0.27, 0.36, 1.0, 0.0)
    drops = g.math("MULTIPLY", g.remap(g.voronoi(g.coords, 7.0), 0.025, 0.07, 1.0, 0.0),
                   g.remap(r, 0.33, 0.52, 1.0, 0.0))
    ring = g.remap(g.math("ABSOLUTE", g.math("SUBTRACT", r, 0.335)), 0.0, 0.03, 1.0, 0.0)
    tone = g.noise(g.coords, 11.0)
    spread = g.math("MAXIMUM", blot, drops)
    alpha = g.math("MULTIPLY", g.math("ADD", g.math("MULTIPLY", spread, 0.72), g.math("MULTIPLY", ring, 0.22)),
                   g.lerp(0.8, 1.0, tone), clamp=True)
    color = g.mix((0.034, 0.03, 0.025, 1), (0.015, 0.014, 0.013, 1), g.math("MAXIMUM", ring, tone))
    rough = g.lerp(0.62, 0.16, g.math("MULTIPLY", spread, g.lerp(0.6, 1.0, tone)))
    height = g.math("MULTIPLY", spread, 0.08)
    return color, alpha, rough, height


def foundation_damp_band(g, w, h):
    # Rising damp at a wall foot: wet darkening up to a wandering tide line crusted with salt. Tiles along X.
    radius = w / math.tau
    theta = g.math("MULTIPLY", g.math("ADD", g.x, w * 0.5), math.tau / w)
    ring = g.vec(g.math("MULTIPLY", g.math("COSINE", theta), radius),
                 g.math("MULTIPLY", g.math("SINE", theta), radius), g.y)
    ground = -h * 0.5
    tide = g.math("ADD", ground + 0.42, g.math("MULTIPLY", g.math("SUBTRACT", g.noise(ring, 2.2), 0.5), 0.36))
    above = g.math("SUBTRACT", g.y, tide)
    wet = g.remap(above, -0.14, 0.0, 1.0, 0.0)
    salt = g.math("MULTIPLY", g.remap(g.math("ABSOLUTE", above), 0.0, 0.018, 1.0, 0.0),
                  g.remap(g.noise(ring, 25.0), 0.47, 0.64))
    stretched = g.vec(g.math("MULTIPLY", g.math("COSINE", theta), radius * 30.0),
                      g.math("MULTIPLY", g.math("SINE", theta), radius * 30.0), g.math("MULTIPLY", g.y, 3.0))
    streak = g.noise(stretched, 1.0, detail=3.0)
    splash = g.remap(g.y, ground, ground + 0.22, 1.0, 0.0)
    damp = g.math("MULTIPLY", wet, g.math("ADD", g.math("ADD", 0.5, g.math("MULTIPLY", streak, 0.22)),
                                          g.math("MULTIPLY", splash, 0.2)))
    alpha = g.math("MAXIMUM", damp, g.math("MULTIPLY", salt, 0.85), clamp=True)
    color = g.mix((0.09, 0.085, 0.074, 1), (0.62, 0.6, 0.55, 1), salt)
    rough = g.lerp(g.lerp(0.9, 0.42, wet), 0.95, salt)
    height = g.math("ADD", g.math("MULTIPLY", salt, 0.6), g.math("MULTIPLY", streak, 0.05))
    return color, alpha, rough, height


def gully_drain_grate(g, w, h):
    # Cast-iron kerbside gully grate: frame, 22 mm slots at 40 mm pitch, a centre bar, worn ridges and rust bloom.
    ax, ay = g.math("ABSOLUTE", g.x), g.math("ABSOLUTE", g.y)
    outer = g.math("MULTIPLY", g.remap(ax, w * 0.5 - 0.012, w * 0.5, 1.0, 0.0),
                   g.remap(ay, h * 0.5 - 0.012, h * 0.5, 1.0, 0.0))
    gx, gy = w * 0.5 - 0.05, h * 0.5 - 0.05
    gap = g.math("MAXIMUM", g.remap(g.math("ABSOLUTE", g.math("SUBTRACT", ax, gx)), 0.0, 0.004, 1.0, 0.0),
                 g.math("MULTIPLY", g.remap(g.math("ABSOLUTE", g.math("SUBTRACT", ay, gy)), 0.0, 0.004, 1.0, 0.0),
                        g.remap(ax, gx, gx + 0.004, 1.0, 0.0)))
    gap = g.math("MULTIPLY", gap, g.remap(ay, gy, gy + 0.004, 1.0, 0.0))
    phase = g.math("FRACT", g.math("DIVIDE", g.math("ADD", g.x, gx), 0.04))
    slot = g.remap(g.math("ABSOLUTE", g.math("SUBTRACT", phase, 0.5)), 0.265, 0.285, 1.0, 0.0)
    inside = g.math("MULTIPLY", g.remap(ax, gx - 0.02, gx - 0.012, 1.0, 0.0),
                    g.remap(ay, gy - 0.02, gy - 0.012, 1.0, 0.0))
    bar = g.remap(ay, 0.009, 0.013, 0.0, 1.0)
    void = g.math("MAXIMUM", g.math("MULTIPLY", g.math("MULTIPLY", slot, inside), bar), gap)
    rust = g.remap(g.noise(g.coords, 22.0, detail=8.0), 0.5, 0.74)
    wear = g.remap(g.noise(g.coords, 90.0, detail=4.0), 0.56, 0.8)
    grime = g.noise(g.coords, 30.0, detail=6.0)
    iron = g.mix(g.mix((0.05, 0.048, 0.046, 1), (0.17, 0.092, 0.05, 1), rust), (0.13, 0.125, 0.12, 1), wear)
    debris = g.mix((0.016, 0.015, 0.014, 1), (0.045, 0.036, 0.026, 1), g.remap(grime, 0.45, 0.7))
    color = g.mix(iron, debris, void)
    alpha = g.math("MULTIPLY", outer, 0.98)
    rough = g.lerp(g.lerp(g.lerp(0.55, 0.85, rust), 0.32, wear), 1.0, void)
    height = g.math("MULTIPLY", g.math("SUBTRACT", 1.0, void), g.lerp(0.85, 1.0, rust))
    return color, alpha, rough, height


BUILDERS = {
    "asphalt_sealed_patch": asphalt_sealed_patch,
    "tire_skid_marks": tire_skid_marks,
    "oil_drip_stain": oil_drip_stain,
    "foundation_damp_band": foundation_damp_band,
    "gully_drain_grate": gully_drain_grate,
}


def bake(plane, material, socket, kind, px, out_png, srgb=False):
    g_nodes = material.node_tree.nodes
    links = material.node_tree.links
    output = next(n for n in g_nodes if n.type == "OUTPUT_MATERIAL")
    image = bpy.data.images.new(out_png.stem, width=px[0], height=px[1], alpha=False, float_buffer=False)
    image.colorspace_settings.name = "sRGB" if srgb else "Non-Color"
    target = g_nodes.new("ShaderNodeTexImage")
    target.image = image
    g_nodes.active = target
    if kind == "NORMAL":
        bump = g_nodes.new("ShaderNodeBump")
        bump.inputs["Distance"].default_value = 0.004
        links.new(socket, bump.inputs["Height"])
        bsdf = g_nodes.new("ShaderNodeBsdfPrincipled")
        links.new(bump.outputs["Normal"], bsdf.inputs["Normal"])
        links.new(bsdf.outputs["BSDF"], output.inputs["Surface"])
    else:
        emit = g_nodes.new("ShaderNodeEmission")
        links.new(socket, emit.inputs["Color"])
        links.new(emit.outputs["Emission"], output.inputs["Surface"])
    bake_settings = bpy.context.scene.render.bake
    bake_settings.use_selected_to_active = False
    bake_settings.normal_space = "TANGENT"
    bake_settings.margin = 0
    bake_settings.target = "IMAGE_TEXTURES"
    bpy.ops.object.bake(type=kind)
    image.filepath_raw = str(out_png)
    image.file_format = "PNG"
    image.save()
    print("KIT baked", out_png.name, flush=True)


def main():
    jobs = json.loads(Path(sys.argv[sys.argv.index("--") + 1]).read_text(encoding="utf-8"))
    for job in jobs:
        bpy.ops.wm.read_factory_settings(use_empty=True)
        scene = bpy.context.scene
        scene.render.engine = "CYCLES"
        scene.cycles.samples = 8
        scene.cycles.device = "CPU"
        w, h = job["size"]
        bpy.ops.mesh.primitive_plane_add(size=1.0)
        plane = bpy.context.active_object
        plane.scale = (w, h, 1.0)
        bpy.ops.object.transform_apply(scale=True)
        work = Path(job["work"])
        work.mkdir(parents=True, exist_ok=True)
        material = bpy.data.materials.new(job["name"])
        material.use_nodes = True
        plane.data.materials.append(material)
        g = Graph(material)
        output = g.node("ShaderNodeOutputMaterial")
        output.is_active_output = True
        color, alpha, rough, height = BUILDERS[job["name"]](g, w, h)
        px = job["px"]
        bake(plane, material, color, "EMIT", px, work / f"{job['name']}__color.png", srgb=True)
        bake(plane, material, alpha, "EMIT", px, work / f"{job['name']}__alpha.png")
        bake(plane, material, rough, "EMIT", px, work / f"{job['name']}__rough.png")
        bake(plane, material, height, "EMIT", px, work / f"{job['name']}__height.png")
        bake(plane, material, height, "NORMAL", px, work / f"{job['name']}__normal.png")


if __name__ == "__main__":
    main()
