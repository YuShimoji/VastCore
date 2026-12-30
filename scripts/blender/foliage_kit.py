"""Foliage kit: leaf shapes -> baked spray atlas -> plants of several growth forms, from one JSON per species.

blender -b --factory-startup --python-exit-code 1 -P scripts/blender/foliage_kit.py -- \
    --kit Assets/Art/FoliageKits --out Assets/Resources/RegionMap3D/FoliageKit [--only id,id] [--no-bake] [--report file.json]

A new species: copy the kit_*.json nearest in habit, change id, seed, shape, leafCm, color, spray and plant, run the
command with --only, then add one "kits" row and one "binds" row to FoliageKit/foliage-kit.json. No code, no Inspector.
Unity import settings come from RegionFoliageKitImporter, the material from RegionFoliageKit.

Everything is self-made: no photo leaves, no downloaded atlas. Metres, Y-up in the exported FBX.
Vertex colour (linear): R crown occlusion (0 deep inside, 1 on the hull), G sway weight, B random per spray, A 1 = leaf.
The card orientation follows the branch; the shading normal follows the crown hull. They are separate on purpose.
"""
import argparse
import json
import math
from pathlib import Path
import sys

import numpy as np

UP = np.array([0.0, 1.0, 0.0])
GOLDEN = math.pi*(3-math.sqrt(5))


def unit(v):
    return v/np.maximum(np.linalg.norm(v, axis=-1, keepdims=True), 1e-9)


def rot(v, axis, angle):
    axis = unit(axis)
    return v*math.cos(angle)+np.cross(axis, v)*math.sin(angle)+axis*(axis@v)*(1-math.cos(angle))


# ---------------------------------------------------------------- leaves and sprays (tile space, x right, y up, z to camera)
def outline(shape, t):
    """Half width of the leaf over its length, as a fraction of the length."""
    if shape == "ovate":
        return 0.31*np.sin(np.pi*t**0.82)**0.85
    if shape == "lobed":
        return (0.10+0.22*np.sin(np.pi*t**1.25)**0.7)*(1+0.38*np.cos(t*2*np.pi*4.2+0.4))*(t < 0.995)
    if shape == "lance":
        return 0.13*np.sin(np.pi*t**0.9)**0.8
    if shape == "needle":
        return 0.035*(1-t**6)
    raise ValueError(shape)


class Tris:
    def __init__(self):
        self.v, self.f, self.c = [], [], []

    def add(self, v, f, c):
        base = sum(len(a) for a in self.v)
        self.v.append(np.asarray(v, float)); self.f.append(np.asarray(f, int)+base); self.c.append(np.asarray(c, float))

    def arrays(self):
        return np.vstack(self.v), np.vstack(self.f), np.vstack(self.c)


def leaf(out, rng, k, base, direction, length, z):
    """One leaf as a folded, drooping sheet with paler veins; k is the kit's leaf block."""
    needle = k["shape"] == "needle"
    rows, cols = (2, 1) if needle else (15, 4)
    t = np.linspace(0, 1, rows+1)
    s = np.linspace(-1, 1, cols+1)
    half = outline(k["shape"], t)*length*k.get("widthScale", 1)
    side = np.array([-direction[1], direction[0], 0.0])
    lift = rng.normal(0, k.get("tilt", 0.32))
    roll = rng.normal(0, k.get("tilt", 0.32))
    fold, droop = k.get("fold", 0.35), k.get("droop", 0.25)
    axis = np.array([direction[0], direction[1], 0.0])
    p = (base+axis*(t[:, None, None]*length)+side*(s[None, :, None]*half[:, None, None]))
    zz = z+lift*t[:, None]*length+(np.abs(s)[None]*fold+s[None]*roll)*half[:, None]-droop*length*t[:, None]**2
    p = p+np.array([0, 0, 1.0])*zz[..., None]
    tint = np.array(k["color"])*(1+rng.normal(0, k.get("valueJitter", 0.13)))
    tint = tint*(1+np.array([1.0, 0.15, -0.4])*rng.normal(0, k.get("hueJitter", 0.12)))
    if rng.random() < k.get("dryRatio", 0.0):
        tint = np.array(k.get("dryColor", [0.34, 0.26, 0.10]))*(1+rng.normal(0, 0.12))
    vein = np.zeros((rows+1, cols+1))
    if not needle:
        vein = 0.22*np.exp(-(s[None]/0.16)**2)+0.10*(np.cos((t[:, None]-0.35*np.abs(s)[None])*2*np.pi*7) > 0.72)
    shade = (0.86+0.22*t[:, None]+0*s[None])*(1+vein)
    c = np.clip(tint*shade[..., None], 0, 1)
    i = np.arange(rows)[:, None]*(cols+1)+np.arange(cols)
    q = np.stack((i, i+1, i+cols+2, i+cols+1), -1).reshape(-1, 4)
    out.add(p.reshape(-1, 3), q, c.reshape(-1, 3))


def twig(out, a, b, ra, rb, color, z):
    d = unit(b-a)
    side = np.array([-d[1], d[0], 0.0])
    p = [a-side*ra, a+side*ra, b+side*rb, b-side*rb]
    out.add(np.array(p)+[0, 0, z], [[0, 1, 2, 3]], np.array([color]*4)*np.array([[0.8], [1.1], [1.1], [0.8]]))


def frond(out, rng, k):
    """A pinnate frond: a rachis, tapering pinnae in pairs, and pinnules that shrink toward every tip."""
    s = k["spray"]
    wood = k.get("twigColor", [0.16, 0.17, 0.06])
    bend, n = rng.normal(0, 0.05), s["side"]
    spine = lambda u: np.array([0.5+bend*math.sin(math.pi*u*0.9), 0.97*u, 0.0])
    for a, b in zip(np.linspace(0, 0.98, 14), np.linspace(0, 0.98, 14)[1:]):
        twig(out, spine(a), spine(b), 0.007*(1-0.85*a), 0.007*(1-0.85*b), wood, 0.03)
    for i in range(n):
        u = s.get("bare", 0.14)+(0.985-s.get("bare", 0.14))*(i/(n-1))**0.92
        # Longest at a third of the way up, narrow at both ends.
        w = (u-s.get("bare", 0.14))/(1-s.get("bare", 0.14))
        reach = s["reach"]*min(1.0, 0.55+1.5*w)*(1-w)**0.72+0.012
        for sign in (-1, 1):
            a = math.radians(s["angle"]*(1-0.35*w)+rng.normal(0, 4))*sign
            d = np.array([math.sin(a), math.cos(a), 0.0])
            length = reach*rng.uniform(0.86, 1.08)
            z = rng.normal(0, 0.012)
            p = lambda t: spine(u)+d*length*t+np.array([0, 0.10*length*t*t, 0])
            twig(out, p(0), p(0.95), 0.0024, 0.0010, wood, z)
            m = max(3, int(length/(s["gap"]*k["leafCm"]/100/k["tileM"])))
            for j in range(m):
                t = (j+0.5)/m
                size = k["leafCm"]/100/k["tileM"]*(1-0.78*t)*(0.55+0.45*min(1, reach/s["reach"]*1.4))
                for side in (-1, 1):
                    q = math.radians(s["leafAngle"]+rng.normal(0, 6))*side
                    dd = np.array([d[0]*math.cos(q)-d[1]*math.sin(q), d[0]*math.sin(q)+d[1]*math.cos(q), 0])
                    leaf(out, rng, k, p(t), dd, size, z+rng.normal(0.004, 0.004))
            leaf(out, rng, k, p(0.93), d, k["leafCm"]/100/k["tileM"]*0.4, z)


def needles(out, rng, k):
    """A conifer spray: uneven side twigs that fork again, every twig a brush of needles. No two sides alike."""
    s = k["spray"]
    unit_leaf = k["leafCm"]/100/k["tileM"]
    wood = k.get("twigColor", [0.10, 0.075, 0.045])

    def brush(line, z, first):
        line = np.array(line)
        length = np.linalg.norm(np.diff(line, axis=0), axis=1).sum()
        for a, b in zip(line, line[1:]):
            twig(out, a, b, first, first*0.8, wood, z)
        for j in range(max(4, int(length/(unit_leaf*s["gap"])))):
            u = rng.random()
            x = u*(len(line)-1); i = min(int(x), len(line)-2)
            d = unit(line[i+1]-line[i])
            a = math.radians(rng.normal(s["leafAngle"]*(1-0.35*u), 14))*rng.choice((-1, 1))
            dd = np.array([d[0]*math.cos(a)-d[1]*math.sin(a), d[0]*math.sin(a)+d[1]*math.cos(a), 0])
            leaf(out, rng, k, line[i]+(line[i+1]-line[i])*(x-i), dd, unit_leaf*rng.uniform(0.7, 1.15)*(1-0.3*u), z+rng.normal(0.01, 0.012))
        leaf(out, rng, k, line[-1], unit(line[-1]-line[-2]), unit_leaf*0.8, z)

    def shoot(at, angle, length, z, order):
        d = np.array([math.sin(angle), math.cos(angle), 0.0])
        curl = rng.normal(0, 0.12)
        side = np.array([d[1], -d[0], 0.0])
        line = [at+d*length*t+side*curl*length*t*t+np.array([0, 0.08*length*t*t, 0]) for t in np.linspace(0, 1, 5)]
        brush(line, z, 0.0045/order)
        if order < 3:
            n = max(1, round(length/s.get("forkGap", 0.10)))
            for i in range(n):
                t = min(0.9, (i+rng.uniform(0.4, 1.1))/(n+0.4))
                turn = math.radians(rng.normal(s["angle"], 9))*(1 if (i+order) % 2 else -1)
                shoot(at+d*length*t+side*curl*length*t*t, angle+turn, length*(1-0.55*t)*rng.uniform(0.28, 0.52), z+rng.normal(0, 0.02), order+1)

    n, lean = s["side"], rng.normal(0, 0.08)
    spine = lambda u: np.array([0.5+lean*math.sin(math.pi*u*0.8), 0.93*u, 0.0])
    brush([spine(u) for u in np.linspace(0, 1, 9)], 0.02, 0.006)
    for i in range(n):
        u = 0.06+0.86*(i+rng.uniform(0.1, 0.9))/n
        reach = s["reach"]*(1-u)**0.55*(0.55+0.45*min(1, u/0.25))*rng.uniform(0.62, 1.12)
        shoot(spine(u), math.radians(rng.normal(s["angle"], 8))*(1 if i % 2 else -1), reach, rng.normal(0, 0.03), 2)


def spray(out, rng, k):
    """One spray filling a unit tile, root at (0.5, 0.01). Leaf length is real: leafCm / tile size.

    spray.arrange: "along" sets leaves evenly on the twigs, "tips" crowds them at the twig ends, "frond" is pinnate,
    "needles" is a forked conifer spray.
    """
    s = k["spray"]
    if s.get("arrange") in ("frond", "needles"):
        return (frond if s["arrange"] == "frond" else needles)(out, rng, k)
    unit_leaf = k["leafCm"]/100/k["tileM"]
    wood = k.get("twigColor", [0.16, 0.11, 0.07])
    root, tip = np.array([0.5, 0.0, 0.0]), np.array([0.5+rng.normal(0, 0.05), 0.90, 0.0])
    bend = rng.normal(0, 0.06)
    main = [root+(tip-root)*u+np.array([bend*math.sin(math.pi*u), 0, 0]) for u in np.linspace(0, 1, 9)]
    for a, b, u in zip(main, main[1:], np.linspace(0, 1, 8)):
        twig(out, a, b, 0.0075*(1-0.7*u), 0.0075*(1-0.7*u-0.08), wood, 0.0)
    axes = [(main, 1.0)]
    n = s["side"]
    for i in range(n):
        u = 0.10+0.80*(i+rng.random()*0.6)/n
        at = root+(tip-root)*u+np.array([bend*math.sin(math.pi*u), 0, 0])
        sign = 1 if i % 2 else -1
        ang = math.radians(s["angle"]+rng.normal(0, s.get("ragged", 0.5)*24))*sign
        d = np.array([math.sin(ang), math.cos(ang), 0.0])
        reach = s["reach"]*(math.sin(math.pi*min(1, (u*0.85+0.18)))**0.45)*rng.uniform(1.15-1.3*s.get("ragged", 0.5), 1.15)
        line = [at+d*reach*w+np.array([0, 0.10*reach*w*w, 0]) for w in np.linspace(0, 1, 5)]
        zz = rng.normal(0, 0.02)
        for a, b in zip(line, line[1:]):
            twig(out, a, b, 0.0035, 0.0028, wood, zz)
        axes.append((line, 0.92))
    for line, scale in axes:
        line = np.array(line)
        length = np.linalg.norm(np.diff(line, axis=0), axis=1).sum()
        count = max(3, int(length/(unit_leaf*s["gap"])))
        if s.get("arrange") == "tips":
            for j in range(count):
                u = 1-0.88*rng.random()**1.5
                x = u*(len(line)-1)
                i = min(int(x), len(line)-2)
                d = unit(line[i+1]-line[i])
                a = (-1 if j % 2 else 1)*math.radians(rng.uniform(8, 30+s["leafAngle"]*(1.35-0.5*u)))
                dd = np.array([d[0]*math.cos(a)-d[1]*math.sin(a), d[0]*math.sin(a)+d[1]*math.cos(a), 0])
                leaf(out, rng, k, line[i]+(line[i+1]-line[i])*(x-i), dd, unit_leaf*rng.uniform(0.62, 1.15), rng.normal(0.012, 0.03))
            continue
        for j in range(count):
            u = (j+0.6)/count*(1.0 if scale < 1 else 0.98)
            if scale == 1.0 and u < s.get("bare", 0.12):
                continue
            x = u*(len(line)-1)
            i = min(int(x), len(line)-2)
            p = line[i]+(line[i+1]-line[i])*(x-i)
            d = unit(line[i+1]-line[i])
            for sign in ((-1, 1) if s.get("pairs", False) else ((-1,) if j % 2 else (1,))):
                a = math.radians(s["leafAngle"]*(1-0.45*u)+rng.normal(0, 9+12*s.get("ragged", 0.5)))*sign
                dd = np.array([d[0]*math.cos(a)-d[1]*math.sin(a), d[0]*math.sin(a)+d[1]*math.cos(a), 0])
                leaf(out, rng, k, p, dd, unit_leaf*scale*rng.uniform(0.75, 1.12)*(1-0.25*u), rng.normal(0.012, 0.022))
        d = unit(line[-1]-line[-2])
        leaf(out, rng, k, line[-1], d, unit_leaf*0.85, 0.02)


def bake(k, folder, size):
    """2x2 sprays in one orthographic render per map. Cycles on the CPU; the GPU stays free for others."""
    import bpy
    scene = bpy.context.scene
    out = Tris()
    for tile in range(4):
        part = Tris()
        spray(part, np.random.default_rng([k["seed"], tile]), k)
        v, f, c = part.arrays()
        # Fit into the tile with a margin, so that mips of neighbours don't bleed; keep the root on the lower edge.
        v = v.copy()
        fit = min(1.0, 0.47/max(np.abs(v[:, 0]-0.5).max(), 1e-6), 0.96/max(v[:, 1].max(), 1e-6))
        v = (v-[0.5, 0, 0])*fit+[0.5, 0.012, 0]
        out.add(v+[tile % 2, tile//2, 0], f, c)
    v, f, c = out.arrays()
    mesh = bpy.data.meshes.new("spray")
    mesh.from_pydata(v.tolist(), [], f.tolist())
    mesh.polygons.foreach_set("use_smooth", [True]*len(f))
    col = mesh.color_attributes.new("c", "FLOAT_COLOR", "POINT")
    col.data.foreach_set("color", np.column_stack((c, np.ones(len(c)))).astype(np.float32).ravel())
    ob = bpy.data.objects.new("spray", mesh)
    scene.collection.objects.link(ob)
    cam = bpy.data.objects.new("cam", bpy.data.cameras.new("cam"))
    cam.data.type, cam.data.ortho_scale = "ORTHO", 2.0
    cam.location = (1, 1, 5)
    scene.collection.objects.link(cam)
    scene.camera = cam
    scene.render.engine = "CYCLES"
    scene.cycles.device = "CPU"
    scene.cycles.use_denoising = False
    scene.render.film_transparent = True
    scene.render.resolution_x = scene.render.resolution_y = size
    scene.render.image_settings.file_format = "PNG"
    scene.render.image_settings.color_mode = "RGBA"
    mat = bpy.data.materials.new("bake")
    mat.use_nodes = True
    nodes, links = mat.node_tree.nodes, mat.node_tree.links
    nodes.clear()
    emit, final = nodes.new("ShaderNodeEmission"), nodes.new("ShaderNodeOutputMaterial")
    links.new(emit.outputs[0], final.inputs["Surface"])
    attr = nodes.new("ShaderNodeAttribute"); attr.attribute_name = "c"
    geo = nodes.new("ShaderNodeNewGeometry")
    # Cycles already turns the shading normal toward the camera on back faces.
    half = nodes.new("ShaderNodeVectorMath"); half.operation = "MULTIPLY_ADD"
    half.inputs[1].default_value = half.inputs[2].default_value = (0.5, 0.5, 0.5)
    links.new(geo.outputs["Normal"], half.inputs[0])
    ao = nodes.new("ShaderNodeAmbientOcclusion"); ao.samples = 12; ao.inputs["Distance"].default_value = 0.10
    mesh.materials.append(mat)
    images = {}
    for name, socket, transform, spp in (("albedo", attr.outputs["Color"], "Standard", 12),
                                         ("normal", half.outputs[0], "Raw", 12), ("ao", ao.outputs["AO"], "Raw", 6)):
        links.new(socket, emit.inputs["Color"])
        scene.view_settings.view_transform = transform
        scene.cycles.samples = spp
        scene.render.filepath = str(folder/f"_{name}.png")
        bpy.ops.render.render(write_still=True)
        image = bpy.data.images.load(scene.render.filepath)
        image.colorspace_settings.name = "Non-Color"
        images[name] = np.array(image.pixels[:], np.float32).reshape(size, size, 4)
        bpy.data.images.remove(image)
        Path(scene.render.filepath).unlink()
    bpy.data.objects.remove(ob); bpy.data.objects.remove(cam)
    alpha = images["albedo"][..., 3]
    rgb = np.where(alpha[..., None] > 0.02, images["albedo"][..., :3], 0)
    solid = alpha > 0.5
    # Transparent texels take the colour of the blurred neighbourhood: no pale or dark rims in the mips.
    fill, weight = rgb*solid[..., None], solid.astype(np.float32)
    mean = (fill.sum((0, 1))/max(weight.sum(), 1))
    done, colour = solid.copy(), fill.copy()
    step = 1
    while step < size:
        w = sum(np.roll(weight, s, a) for a in (0, 1) for s in (-step, step))+weight
        f2 = sum(np.roll(fill, s, a) for a in (0, 1) for s in (-step, step))+fill
        new = (~done) & (w > 0)
        colour[new] = f2[new]/w[new][:, None]
        done |= new
        fill, weight, step = f2/5, w/5, step*2
    colour[~done] = mean
    normal = np.where(solid[..., None], images["normal"][..., :3], [0.5, 0.5, 1.0])
    occ = np.where(solid, images["ao"][..., 0], 1.0)
    # RG normal, B occlusion inside the spray. One RGBA colour map and one RGB surface map per species.
    save(folder/f"{k['id']}_spray_rgba.png", np.dstack((colour, alpha)))
    save(folder/f"{k['id']}_spray_nao.png", np.dstack((normal[..., :2], occ, np.ones_like(occ))))
    return float(solid.mean())


def save(path, pixels):
    import bpy
    h, w = pixels.shape[:2]
    image = bpy.data.images.new(path.stem, w, h, alpha=True, float_buffer=False)
    image.colorspace_settings.name = "Non-Color"
    image.alpha_mode = "CHANNEL_PACKED"
    image.pixels.foreach_set(np.clip(pixels, 0, 1).astype(np.float32).ravel())
    image.filepath_raw, image.file_format = str(path), "PNG"
    image.save()
    bpy.data.images.remove(image)


# ---------------------------------------------------------------- plants
class Plant:
    """Wood tubes and spray cards of one plant at one LOD."""
    def __init__(self):
        self.v, self.n, self.uv, self.col, self.f, self.leaf = [], [], [], [], [], []
        self.count = 0

    def push(self, v, n, uv, col, f, is_leaf):
        self.v.append(v); self.n.append(n); self.uv.append(uv); self.col.append(col)
        self.f.append(np.asarray(f)+self.count); self.leaf.append(np.full(len(f), is_leaf))
        self.count += len(v)

    def tube(self, pts, rad, sides, bark_m, sway):
        pts, rad = np.asarray(pts), np.asarray(rad)
        tan = unit(np.gradient(pts, axis=0))
        ref = np.array([1.0, 0, 0]) if abs(tan[0][0]) < 0.8 else np.array([0, 0, 1.0])
        a = np.arange(sides+1)*math.tau/sides
        rings, normals = [], []
        for p, t, r in zip(pts, tan, rad):
            ref = unit(ref-t*(ref@t))
            n = np.outer(np.cos(a), ref)+np.outer(np.sin(a), np.cross(t, ref))
            rings.append(p+n*r); normals.append(n)
        dist = np.r_[0, np.cumsum(np.linalg.norm(np.diff(pts, axis=0), axis=1))]
        around = max(1, round(math.tau*rad[0]/bark_m))
        uv = np.stack(np.meshgrid(np.linspace(0, around, sides+1), dist/bark_m), -1).reshape(-1, 2)
        m = sides+1
        i = np.arange(len(pts)-1)[:, None]*m+np.arange(sides)
        q = np.stack((i, i+1, i+m+1, i+m), -1).reshape(-1, 4)
        v = np.vstack(rings)
        col = np.column_stack((np.full(len(v), 0.8), np.repeat(sway, m), np.full(len(v), 0.5), np.zeros(len(v))))
        self.push(v, np.vstack(normals), uv, col, q, False)

    def card(self, base, along, across, w, h, tile, droop, fold, hull, ao, sway, tint, grid):
        """A spray card bent along its twig and folded across it, so that it has a profile from every side."""
        rows, cols = grid
        t, s = np.linspace(0, 1, rows+1), np.linspace(-1, 1, cols+1)
        face = unit(np.cross(across, along))
        if face[1] < 0:
            face, across = -face, -across
        p = (base+along*(t[:, None, None]*h)+across*(s[None, :, None]*w*0.5)
             - UP*(droop*h*t[:, None, None]**2)-face*(fold*w*0.5*np.abs(s)[None, :, None]))
        n = unit(0.38*face+0.75*hull+0.22*across*s[None, :, None]*np.ones((rows+1, 1, 1))+0.10*UP)
        uv = np.stack(np.meshgrid((s+1)/2, t), -1)
        uv = (uv*[1, 1]*0.994+0.003+[tile % 2, tile//2])/2
        i = np.arange(rows)[:, None]*(cols+1)+np.arange(cols)
        q = np.stack((i, i+1, i+cols+2, i+cols+1), -1).reshape(-1, 4)
        col = np.ones((rows+1, cols+1, 4))
        col[..., 0], col[..., 1], col[..., 2] = ao, sway*(0.7+0.3*t[:, None]), tint
        self.push(p.reshape(-1, 3), n.reshape(-1, 3), uv.reshape(-1, 2), col.reshape(-1, 4), q, True)

    @property
    def triangles(self):
        return 2*sum(len(f) for f in self.f)


def line(rng, start, d, length, seg, lift, wobble):
    """A limb: heading drifts by `lift` toward up (negative droops) and wanders by `wobble`."""
    pts, d = [np.asarray(start, float)], unit(np.asarray(d, float))
    for _ in range(seg):
        d = unit(d+UP*lift/seg+rng.normal(0, wobble/math.sqrt(seg), 3))
        pts.append(pts[-1]+d*length/seg)
    return np.array(pts)


def at(pts, u):
    x = min(max(u, 0), 0.9999)*(len(pts)-1)
    i = int(x)
    return pts[i]+(pts[i+1]-pts[i])*(x-i), unit(pts[i+1]-pts[i])


def crown_profile(form, u):
    if form == "conifer":
        return (1-u)**0.85*(0.55+0.45*min(1, u/0.10))+0.04
    if form == "broad":
        return math.sin(math.pi*min(1, 0.16+0.80*u)**0.9)**0.62
    if form == "oval":
        return math.sin(math.pi*(0.10+0.84*u))**0.75
    return 1.0


def grow(g, seed, k):
    """Limbs [(points, radii, order)] and sprays [(base, along, across, scale, order key)] in metres, Y-up."""
    rng = np.random.default_rng(seed)
    r = lambda key: rng.uniform(*g[key]) if isinstance(g[key], list) else g[key]
    limbs, sprays = [], []
    form, H = g["form"], r("heightM")
    size = k["tileM"]

    def leafy(pts, u0, spacing, order, flat):
        length = np.linalg.norm(np.diff(pts, axis=0), axis=1).sum()
        n = max(1, int(length*(1-u0)/spacing))
        for j in range(n):
            u = u0+(1-u0)*(j+0.5+rng.uniform(-0.3, 0.3))/n
            p, d = at(pts, u)
            sideways = unit(np.cross(d, UP)+1e-6)
            sign = 1 if j % 2 else -1
            along = unit(d*0.75+sideways*sign*g.get("splay", 0.75)+rng.normal(0, 0.22, 3))
            across = unit(np.cross(along, UP*flat+rng.normal(0, 1-flat+0.05, 3)))
            sprays.append((p, along, across, rng.uniform(0.8, 1.2), order))
        p, d = at(pts, 0.999)
        sprays.append((p-d*size*0.35, d, unit(np.cross(d, UP*flat+rng.normal(0, 0.4, 3))), 1.1, 0))

    def side_branches(limb, reach, r0):
        m = max(1, round(reach*g["subPerM"]))
        for j in range(m):
            uu = g.get("subFrom", 0.25)+(0.98-g.get("subFrom", 0.25))*(j+rng.uniform(0.1, 0.9))/m
            p, dd = at(limb, uu)
            sign = 1 if j % 2 else -1
            sideways = unit(np.cross(dd, UP))*sign
            sd = unit(dd*0.75+sideways*0.85+UP*rng.normal(g.get("subUp", 0.12), 0.22))
            sl = reach*g["subReach"]*(1-0.62*uu)*rng.uniform(0.7, 1.25)
            sub = line(rng, p, sd, max(sl, size*0.5), 4, g["limbLift"]*0.6, 0.30)
            limbs.append((sub, np.linspace(max(0.006, r0*0.4), 0.005, len(sub)), 2))
            leafy(sub, 0.12, size*g["sprayGap"], 2, g.get("flat", 0.75))
        leafy(limb, max(0.35, g.get("subFrom", 0.25)), size*g["sprayGap"]*1.2, 1, g.get("flat", 0.75))

    if form in ("broad", "oval", "conifer"):
        R, base, W = r("trunkRadiusM"), r("crownBaseM"), r("crownWidthM")/2
        lean = rng.normal(0, g.get("lean", 0.03), 3)*[1, 0, 1]
        top = H*(1.0 if form == "conifer" else 0.93)
        trunk = line(rng, [0, -0.25, 0], UP+lean, top+0.25, 18, 0.25, 0.02 if form == "conifer" else 0.10)
        u = np.linspace(0, 1, len(trunk))
        rad = R*((1-u)**(0.9 if form == "conifer" else 1.15)*0.93+0.03)+R*0.75*np.exp(-u*H/0.55)
        limbs.append((trunk, rad, 0))
        n = round(r("limbs"))
        for i in range(n if form != "conifer" else 0):
            # The tip sits on the crown hull and the limb is drawn back to the trunk, so crownWidthM is the real width.
            f = (i+rng.uniform(0.2, 0.8))/n
            az = i*GOLDEN+rng.normal(0, 0.30)
            flat_d = np.array([math.cos(az), 0, math.sin(az)])
            radius = max(size*0.6, W*crown_profile(form, f)*rng.uniform(*g.get("reachJitter", [0.72, 1.08])))
            tip = at(trunk, min(1, (base+(H-base)*f)/top))[0]*[1, 0, 1]+flat_d*radius+UP*(base+(H-base)*f)
            low, high = g["limbAngle"]
            fork = np.clip(tip[1]-radius/math.tan(math.radians(low+(high-low)*f)), base*0.75, H*0.90)
            start, _ = at(trunk, fork/top*0.985)
            t = np.linspace(0, 1, 9)[:, None]
            knee = start+flat_d*radius*0.60+UP*(tip[1]-start[1])*0.28
            limb = (1-t)**2*start+2*t*(1-t)*knee+t**2*tip
            drift = np.cumsum(rng.normal(0, g.get("wobble", 0.35)*radius*0.075, (9, 3)), axis=0)
            limb = limb+(drift-drift[0]-(drift[-1]-drift[0])*t)
            reach = np.linalg.norm(np.diff(limb, axis=0), axis=1).sum()
            limbs.append((limb, np.linspace(min(R*0.55, 0.012+0.026*reach), 0.008, 9), 1))
            side_branches(limb, reach, min(R*0.55, 0.012+0.026*reach))
        if form != "conifer":
            leafy(trunk[-5:], 0.2, size*g["sprayGap"], 1, 0.3)
        for i in range(n if form == "conifer" else 0):
            f = (i+rng.uniform(0.1, 0.9))/n
            h = base+(H*0.97-base)*f**g.get("limbBias", 1.0)
            start, _ = at(trunk, h/top*0.985)
            az = i*GOLDEN+rng.normal(0, 0.35)
            low, high = g["limbAngle"]
            a = math.radians(low+(high-low)*f+rng.normal(0, 6))
            d = np.array([math.cos(az)*math.sin(a), math.cos(a), math.sin(az)*math.sin(a)])
            reach = max(size*0.7, W*crown_profile(form, f)*rng.uniform(*g.get("reachJitter", [0.72, 1.08])))
            limb = line(rng, start, d, reach, 8, g["limbLift"], g.get("wobble", 0.35))
            r0 = min(R*0.55, 0.012+0.020*reach*(1.5 if form != "conifer" else 0.7))
            limbs.append((limb, np.linspace(r0, 0.008, len(limb)), 1))
            side_branches(limb, reach, r0)
    elif form == "shrub":
        W, n = r("spreadM")/2, round(r("limbs"))
        for i in range(n):
            f = (i+0.5)/n
            az, out = i*GOLDEN+rng.normal(0, 0.3), math.sqrt(f)
            a = math.radians(12+58*out+rng.normal(0, 6))
            d = np.array([math.cos(az)*math.sin(a), math.cos(a), math.sin(az)*math.sin(a)])
            reach = math.hypot(H*(1-0.45*out**2), W*out)*rng.uniform(0.85, 1.05)
            limb = line(rng, [math.cos(az)*0.12*W*out, -0.05, math.sin(az)*0.12*W*out], d, reach, 6, g["limbLift"], 0.45)
            limbs.append((limb, np.linspace(0.010+0.007*reach, 0.004, len(limb)), 1))
            leafy(limb, g.get("subFrom", 0.18), size*g["sprayGap"], 1, g.get("flat", 0.35))
    elif form == "rosette":
        n = round(r("limbs"))
        for i in range(n):
            f = i/max(1, n-1)
            az, a = i*GOLDEN+rng.normal(0, 0.25), math.radians(18+48*f+rng.normal(0, 6))
            d = np.array([math.cos(az)*math.sin(a), math.cos(a), math.sin(az)*math.sin(a)])
            sprays.append((d*0.02, d, unit(np.cross(d, UP+rng.normal(0, 0.12, 3))), H/size*rng.uniform(0.8, 1.1)/math.cos(0.5), i))
    else:
        raise ValueError(form)
    return limbs, sprays, H


def spread_order(pos, weight, count, rng):
    """Farthest-point order for the first `count` sprays: every prefix covers the whole crown, the outline first."""
    chosen = [int(np.argmax(pos[:, 1]))]
    gap = np.linalg.norm(pos-pos[chosen[0]], axis=1)
    for _ in range(min(count, len(pos))-1):
        i = int(np.argmax(gap*weight))
        chosen.append(i)
        gap = np.minimum(gap, np.linalg.norm(pos-pos[i], axis=1))
    rest = np.setdiff1d(np.arange(len(pos)), chosen)
    return np.r_[chosen, rng.permutation(rest)].astype(int)


def build(k, variant):
    """All LODs from the same limbs and the same spray order: later LODs keep a prefix and enlarge it."""
    g = k["plant"]
    limbs, sprays, H = grow(g, [k["seed"], 100+variant], k)
    rng = np.random.default_rng([k["seed"], 200+variant])
    pos = np.array([s[0] for s in sprays])
    centre, span = (pos.max(0)+pos.min(0))/2, np.maximum((pos.max(0)-pos.min(0))/2, 0.15)
    if g["form"] in ("shrub", "rosette"):
        centre = centre*[1, 0.35, 1]
    rel = (pos-centre)/span
    depth = np.clip(np.linalg.norm(rel, axis=1), 0, 1.15)
    if g["form"] == "conifer":
        # A cone: outside means far from the trunk compared with the other sprays at the same height.
        radial = np.linalg.norm(pos[:, [0, 2]]-centre[[0, 2]], axis=1)
        near = np.abs(pos[:, 1][:, None]-pos[:, 1][None]) < 0.07*H
        depth = np.clip(radial/np.maximum(np.where(near, radial[None], 0).max(1), 0.2), 0, 1)
    order = np.arange(len(sprays)) if g["form"] == "rosette" else spread_order(
        pos, 0.45+0.55*np.clip(depth, 0, 1), round(len(sprays)*max([l["keep"] for l in k["lods"] if l["keep"] < 1] or [0])), rng)
    tiles, tints = rng.integers(0, 4, len(sprays)), rng.random(len(sprays))
    result = []
    for level, lod in enumerate(k["lods"]):
        plant = Plant()
        for pts, rad, o in limbs:
            if o > lod["wood"]:
                continue
            step = lod["woodStep"] if o else max(1, lod["woodStep"]//2)
            keep = np.unique(np.r_[np.arange(0, len(pts), step), len(pts)-1])
            sway = np.clip(pts[keep][:, 1]/H, 0, 1)**2*(0.25 if o == 0 else 0.5)
            plant.tube(pts[keep], rad[keep], max(3, lod["sides"]-2*o), k.get("barkM", 0.9), sway)
        n = max(3, round(len(sprays)*lod["keep"]))
        scale = lod.get("scale", 1/math.sqrt(lod["keep"]))
        for i in order[:n]:
            p, along, across, s, _ = sprays[i]
            if g["form"] == "rosette":
                hull, ao = unit(along*0.4+UP), 0.75
            else:
                hull = unit(rel[i]/span*span.mean()+[0, 0.25, 0])
                ao = float(np.clip(0.30+0.70*(depth[i]/0.95)**1.6, 0.25, 1))
                ao *= 0.80+0.20*float(np.clip((rel[i][1]+1)/1.4, 0, 1))
            w = h = k["tileM"]*s*scale
            base = p-along*h*0.10
            sway = float(np.clip(p[1]/H, 0, 1)**1.5*0.6+0.4*min(1, depth[i]))
            plant.card(base, along, across, w*g.get("cardWidth", 1), h, tiles[i], g.get("droop", 0.18), g.get("fold", 0.25),
                       hull, ao, sway, tints[i], tuple(lod["grid"]))
        result.append(plant)
    return result, H


def export(plant, path, mats):
    import bpy
    v, n = np.vstack(plant.v), unit(np.vstack(plant.n))
    f, leaf_face = np.vstack(plant.f), np.concatenate(plant.leaf)
    z = lambda a: np.column_stack((a[:, 0], -a[:, 2], a[:, 1]))
    mesh = bpy.data.meshes.new(path.stem)
    mesh.from_pydata(z(v).tolist(), [], f.tolist())
    for m in mats:
        mesh.materials.append(m)
    mesh.polygons.foreach_set("material_index", leaf_face.astype(int))
    mesh.polygons.foreach_set("use_smooth", [True]*len(f))
    mesh.uv_layers.new(name="UVMap").data.foreach_set("uv", np.vstack(plant.uv)[f.ravel()].astype(np.float32).ravel())
    col = mesh.color_attributes.new("Col", "BYTE_COLOR", "CORNER")
    col.data.foreach_set("color", np.vstack(plant.col)[f.ravel()].astype(np.float32).ravel())
    mesh.normals_split_custom_set_from_vertices(z(n).tolist())
    ob = bpy.data.objects.new(path.stem, mesh)
    bpy.context.scene.collection.objects.link(ob)
    bpy.ops.object.select_all(action="DESELECT")
    ob.select_set(True)
    bpy.context.view_layer.objects.active = ob
    bpy.ops.export_scene.fbx(filepath=str(path), use_selection=True, bake_anim=False, apply_unit_scale=True,
                             apply_scale_options="FBX_SCALE_UNITS", bake_space_transform=True, axis_forward="-Z",
                             axis_up="Y", mesh_smooth_type="OFF", colors_type="LINEAR", use_triangles=True)
    return ob


def main(argv):
    parser = argparse.ArgumentParser()
    parser.add_argument("--kit", type=Path, required=True)
    parser.add_argument("--out", type=Path, required=True)
    parser.add_argument("--only", default="")
    parser.add_argument("--atlas-size", type=int, default=1024)
    parser.add_argument("--no-bake", action="store_true")
    parser.add_argument("--report", type=Path)
    args = parser.parse_args(argv)
    import bpy
    import time
    files = sorted(args.kit.glob("*.json")) if args.kit.is_dir() else [args.kit]
    only = set(filter(None, args.only.split(",")))
    report = []
    for file in files:
        k = json.loads(file.read_text(encoding="utf-8"))
        if only and k["id"] not in only:
            continue
        started = time.time()
        bpy.ops.wm.read_factory_settings(use_empty=True)
        folder = args.out.resolve()/k["id"]
        folder.mkdir(parents=True, exist_ok=True)
        coverage = None if args.no_bake or k.get("atlasOf") else bake(k, folder, args.atlas_size)
        baked = time.time()
        mats = [bpy.data.materials.new(k["barkMaterial"]), bpy.data.materials.new(f"kit_{k.get('atlasOf', k['id'])}_spray")]
        rows = []
        for variant in range(k["variants"]):
            plants, height = build(k, variant)
            for level, plant in enumerate(plants):
                export(plant, folder/f"{k['id']}__{variant}_lod{level}.fbx", mats)
            rows.append(dict(variant=variant, heightM=round(height, 2), tris=[p.triangles for p in plants],
                             cards=[int(sum(l.sum() for l in p.leaf)/np.prod(k["lods"][i]["grid"])) for i, p in enumerate(plants)]))
        report.append(dict(id=k["id"], atlasCoverage=coverage, bakeS=round(baked-started, 1), meshS=round(time.time()-baked, 1), plants=rows))
        print("KIT", json.dumps(report[-1]))
    if args.report:
        args.report.write_text(json.dumps(report, indent=1), encoding="utf-8")


if __name__ == "__main__":
    main(sys.argv[sys.argv.index("--")+1:])
