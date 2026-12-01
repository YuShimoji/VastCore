"""Mature fir LOD pairs and far-stand clusters from a dense CC0 fir model, as baked branch-spray cards plus real wood.

    blender -b --factory-startup --python scripts/blender/build_conifer_cards.py -- <job.json>

Called by scripts/asset_kit_batch.py (step "conifers"). Source: Poly Haven fir_tree_01 (three firs, 7.0M triangles of
modelled needles). Rules: isotropic scale 1.0 unless the job names a uniform target height, the trunk and branch wood
keep their own UVs (glTF KHR_texture_transform baked into the UVs so Unity needs no per-material transform), and the
foliage becomes cards cut from orthographic renders of the real twig geometry.

1. Split each tree into trunk / bark wood / twigs; trunk base to the origin.
2. Cut the crown into height x azimuth sectors: each sector is one branch run from near the trunk to its tip, with
   its own droop fitted from the twig positions.
3. Render 16 real sectors of the atlas tree twice into an 8 x 4 atlas of 1 x 2 tiles: from above the branch plane
   and edge-on from the side. Image up = branch axis; each view is clipped to a depth slab so only that branch is
   drawn, and deeper needles are darkened (self-shadow inside the spray).
4. Per sector and LOD: 2-3 cards sharing the branch axis, rolled evenly around it (a star, so no view sees every
   card edge-on), bent down towards the tip, textured by the tile of the nearest branch length (isotropic texel scale), with
   crown-shaped vertex normals so the cards light like a cone.
5. Decimate trunk and wood to the LOD budget, join, export one FBX mesh per LOD. Clusters reuse the coarse cards.
"""

import json
import math
import random
import sys
import zlib
from pathlib import Path

import bmesh
import bpy
import numpy as np
from mathutils import Matrix, Vector

sys.dont_write_bytecode = True
sys.path.insert(0, str(Path(__file__).resolve().parent))
from build_asset_kit_rocks import export_fbx, log, triangles  # noqa: E402

def import_trees(job):
    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.ops.import_scene.gltf(filepath=job["gltf"])
    for obj in [o for o in bpy.context.scene.objects if o.type != "MESH"]:
        bpy.data.objects.remove(obj, do_unlink=True)
    trees = {}
    for obj in [o for o in bpy.context.scene.objects if o.type == "MESH"]:
        obj.data.transform(obj.matrix_world)
        obj.matrix_world = Matrix.Identity(4)
        bake_texture_transforms(obj, job["uvTransforms"])
        trees[obj.name] = obj
    return trees


def bake_texture_transforms(obj, transforms):
    """glTF uv' = offset + scale * uv (V down); Blender stores V up, so v' = 1 - off_v - s_v + s_v * v."""
    mesh = obj.data
    uv = mesh.uv_layers.active.data
    names = [m.name.split(".")[0] for m in mesh.materials]
    for poly in mesh.polygons:
        t = transforms.get(names[poly.material_index])
        if not t:
            continue
        (ou, ov), (su, sv) = t["offset"], t["scale"]
        for li in poly.loop_indices:
            u, v = uv[li].uv
            uv[li].uv = (ou + su * u, 1.0 - ov - sv + sv * v)


def split_parts(obj, slots):
    """Return {part: object} with part in trunk/wood/twig, each a new object of this tree's faces."""
    mesh = obj.data
    names = [m.name.split(".")[0] for m in mesh.materials]
    parts = {}
    for part in ("trunk", "wood", "twig"):
        keep = {i for i, n in enumerate(names) if slots[n][0] == part}
        bm = bmesh.new()
        bm.from_mesh(mesh)
        bmesh.ops.delete(bm, geom=[f for f in bm.faces if f.material_index not in keep], context="FACES")
        new = bpy.data.meshes.new(f"{obj.name}_{part}")
        bm.to_mesh(new)
        bm.free()
        new.materials.clear()
        for m in mesh.materials:
            new.materials.append(m)
        part_obj = bpy.data.objects.new(new.name, new)
        bpy.context.collection.objects.link(part_obj)
        parts[part] = part_obj
    return parts


def ground(parts, height_m=None):
    """Trunk base centre to the origin; the lowest trunk point at z 0. Optional uniform scale to a target height."""
    pts = np.array([v.co for v in parts["trunk"].data.vertices])
    zmin = pts[:, 2].min()
    base = pts[pts[:, 2] < zmin + 1.0]
    origin = Vector((base[:, 0].mean(), base[:, 1].mean(), zmin))
    top = max(max(v.co.z for v in p.data.vertices) for p in parts.values() if p.data.vertices)
    scale = 1.0 if not height_m else height_m / (top - zmin)
    for p in parts.values():
        p.data.transform(Matrix.Scale(scale, 4) @ Matrix.Translation(-origin))
        p.data.update()
    return float(scale), float((top - zmin) * scale)


def face_centres(obj):
    mesh = obj.data
    centres = np.empty(len(mesh.polygons) * 3, dtype=np.float32)
    mesh.polygons.foreach_get("center", centres)
    return centres.reshape(-1, 3)


def crown_profile(centres, step=0.5):
    """95th-percentile twig radius per 0.5 m height band, smoothed and never zero."""
    z = centres[:, 2]
    r = np.hypot(centres[:, 0], centres[:, 1])
    bands = int(z.max() / step) + 2
    radius = np.zeros(bands)
    for b in range(bands):
        sel = r[(z >= b * step) & (z < (b + 1) * step)]
        radius[b] = np.percentile(sel, 95) if len(sel) > 20 else 0.0
    filled = radius.copy()
    for b in range(bands):
        if filled[b] == 0:
            near = [filled[k] for k in range(max(0, b - 3), min(bands, b + 4)) if filled[k] > 0]
            filled[b] = max(near) if near else 0.3
    return lambda zz: max(0.3, float(np.interp(zz / step, np.arange(bands), filled)))


# ---- Branch sectors ------------------------------------------------------------------------------------------------

def sectors(centres, profile, dz, arc, seed, min_count=40):
    """Cut the crown into height x azimuth sectors; each is one branch run from near the trunk to its tip.

    Returns base point, unit axis (outward and drooping), length and the sector's own width in metres."""
    rng = np.random.default_rng(seed)
    x, y, z = centres[:, 0], centres[:, 1], centres[:, 2]
    r = np.hypot(x, y)
    theta = np.arctan2(y, x)
    out = []
    for z0 in np.arange(max(0.0, float(z.min())), float(z.max()), dz):
        ring = (z >= z0) & (z < z0 + dz)
        if ring.sum() < min_count:
            continue
        radius = profile(z0 + dz * 0.5)
        count = max(3, int(round(2 * math.pi * radius / arc)))
        offset = rng.uniform(0, 2 * math.pi)
        rel = np.mod(theta[ring] - offset, 2 * math.pi)
        slot = np.floor(rel / (2 * math.pi / count)).astype(int)
        zr, rr = z[ring], r[ring]
        for k in range(count):
            sel = slot == k
            if sel.sum() < min_count:
                continue
            rk, zk = rr[sel], zr[sel]
            r_in, r_out = float(np.percentile(rk, 4)), float(np.percentile(rk, 97))
            if r_out - r_in < 0.25:
                continue
            slope = float(np.polyfit(rk, zk, 1)[0]) if np.ptp(rk) > 0.2 else 0.0
            droop = float(np.clip(-math.atan(slope), -0.15, 0.75))
            az = offset + (k + 0.5) * 2 * math.pi / count
            radial = Vector((math.cos(az), math.sin(az), 0.0))
            axis = (radial * math.cos(droop) - Vector((0, 0, 1)) * math.sin(droop)).normalized()
            z_in = float(np.median(zk)) + math.tan(droop) * (float(np.median(rk)) - r_in)
            length = (r_out - r_in) / math.cos(droop)
            out.append({"base": radial * r_in + Vector((0, 0, z_in)), "axis": axis, "radial": radial,
                        "length": length, "count": int(sel.sum()),
                        "width": 2 * math.pi * float(np.median(rk)) / count})
    return out


def frame(sector):
    """Branch-plane basis: axis (base -> tip), across (horizontal), normal (up out of the branch plane)."""
    axis = sector["axis"]
    across = axis.cross(Vector((0, 0, 1))).normalized()
    normal = across.cross(axis).normalized()
    return axis, across, normal


# ---- Atlas tiles ---------------------------------------------------------------------------------------------------

def tile_material(name, diff, alpha, slab):
    mat = bpy.data.materials.new(name)
    mat.use_nodes = True
    nt = mat.node_tree
    nt.nodes.clear()
    new, link = nt.nodes.new, nt.links.new
    tex = new("ShaderNodeTexImage")
    tex.image = bpy.data.images.load(diff, check_existing=True)
    cam = new("ShaderNodeCameraData")
    depth = new("ShaderNodeMapRange")
    depth.inputs["From Min"].default_value = slab[0]
    depth.inputs["From Max"].default_value = slab[1]
    depth.inputs["To Min"].default_value = 1.0
    depth.inputs["To Max"].default_value = 0.5
    link(cam.outputs["View Z Depth"], depth.inputs["Value"])
    shade = new("ShaderNodeVectorMath")
    shade.operation = "SCALE"
    link(tex.outputs["Color"], shade.inputs[0])
    link(depth.outputs["Result"], shade.inputs["Scale"])
    emit = new("ShaderNodeEmission")
    link(shade.outputs[0], emit.inputs["Color"])
    clear = new("ShaderNodeBsdfTransparent")
    mix = new("ShaderNodeMixShader")
    if alpha:
        cut = new("ShaderNodeTexImage")
        cut.image = bpy.data.images.load(alpha, check_existing=True)
        cut.image.colorspace_settings.name = "Non-Color"
        clip = new("ShaderNodeMath")
        clip.operation = "GREATER_THAN"
        clip.inputs[1].default_value = 0.5
        link(cut.outputs["Color"], clip.inputs[0])
        link(clip.outputs[0], mix.inputs["Fac"])
    else:
        mix.inputs["Fac"].default_value = 1.0
    link(clear.outputs[0], mix.inputs[1])
    link(emit.outputs[0], mix.inputs[2])
    out = new("ShaderNodeOutputMaterial")
    link(mix.outputs[0], out.inputs["Surface"])
    return mat


def pick_representatives(secs, count):
    """One sector per length quantile, from the well-filled half of the crown."""
    middle = np.median([s["count"] for s in secs])
    full = sorted((s for s in secs if s["count"] >= middle), key=lambda s: s["length"])
    return [full[min(len(full) - 1, int((i + 0.5) / count * len(full)))] for i in range(count)]


def render_tiles(job, parts, profile, work):
    """16 top views (branch plane from above) and 16 side views (branch edge-on) of real sectors of one tree.

    Every tile is 1 x 2 (across x along) with image up = branch axis: base at the bottom edge, tip at the top."""
    scene = bpy.context.scene
    engines = {e.identifier for e in scene.render.bl_rna.properties["engine"].enum_items}
    scene.render.engine = next(e for e in ("BLENDER_EEVEE_NEXT", "BLENDER_EEVEE") if e in engines)
    scene.eevee.taa_render_samples = 32
    scene.render.film_transparent = True
    scene.view_settings.view_transform = "Standard"
    scene.view_settings.look = "None"
    px = job["tilePx"] * 2
    scene.render.resolution_x, scene.render.resolution_y = px, px * 2
    scene.render.image_settings.file_format = "PNG"
    scene.render.image_settings.color_mode = "RGBA"
    scene.world = bpy.data.worlds.new("Tiles")
    cam_data = bpy.data.cameras.new("TileCam")
    cam_data.type = "ORTHO"
    cam = bpy.data.objects.new("TileCam", cam_data)
    scene.collection.objects.link(cam)
    scene.camera = cam
    for obj in scene.objects:
        if obj.type == "MESH":
            obj.hide_render = obj not in (parts["twig"], parts["wood"])

    lod0 = job["lods"][0]
    secs = sectors(face_centres(parts["twig"]), profile, lod0["dz"], lod0["arc"], seed=5)
    reps = pick_representatives(secs, 16)
    tex = job["textures"]
    originals = {part: list(parts[part].data.materials) for part in ("twig", "wood")}
    distance = 8.0
    lengths = []
    for group, first in (("top", 0), ("side", 16)):
        for k, sec in enumerate(reps):
            axis, across, normal = frame(sec)
            centre = sec["base"] + axis * (sec["length"] * 0.5)
            look = -normal if group == "top" else -across
            # Top: the branch's own layer of sprays. Side: the sector's width, so neighbours stay out.
            half = 0.42 if group == "top" else max(0.3, sec["width"] * 0.5)
            slab = (distance - half, distance + half)
            mats = {"twig": tile_material(f"{group}{k}_twig", tex["twigDiff"],
                                          tex["twigAlpha"] if job["twigAlpha"] else None, slab),
                    "wood": tile_material(f"{group}{k}_wood", tex["barkDiff"], None, slab)}
            for part in ("twig", "wood"):
                mesh = parts[part].data
                mesh.materials.clear()
                for _ in originals[part]:
                    mesh.materials.append(mats[part])
            cam.location = centre - look * distance
            # Camera axes: X = image right, Y = image up (branch axis), Z = towards the viewer (-look).
            right = axis.cross(-look).normalized()
            cam.rotation_euler = Matrix((right, axis, -look)).transposed().to_euler()
            # A 1 x 2 frame: ortho_scale covers the long (vertical) side.
            cam_data.ortho_scale = sec["length"]
            cam_data.clip_start, cam_data.clip_end = slab
            scene.render.filepath = str(work / "tiles" / f"tile_{first + k:02d}.png")
            bpy.ops.render.render(write_still=True)
            if group == "top":
                lengths.append(round(sec["length"], 3))
    for part, saved in originals.items():
        parts[part].data.materials.clear()
        for mat in saved:
            parts[part].data.materials.append(mat)
    (work / "tiles" / "tile-lengths.json").write_text(json.dumps(lengths), encoding="utf-8")
    log("rendered 32 branch tiles", f"lengths {min(lengths):.2f}-{max(lengths):.2f} m")
    return lengths


# ---- Cards ---------------------------------------------------------------------------------------------------------

def tile_uv(index):
    cols, rows = 8, 4
    col, row = index % cols, index // cols
    pad = 1.5 / 2048
    u0, u1 = col / cols + pad, (col + 1) / cols - pad
    v1, v0 = 1 - row / rows - pad, 1 - (row + 1) / rows + pad
    return u0, u1, v0, v1


def nearest_tiles(length, lengths, rng):
    order = sorted(range(len(lengths)), key=lambda i: abs(lengths[i] - length))
    return order[rng.randrange(2)], order[2 + rng.randrange(2)]


def strip(verts, uvs, faces, base, axis, side, width, length, uv, bend, segments):
    """A card from base along axis in `segments` steps, its tip bending down by `bend` radians."""
    u0, u1, v0, v1 = uv
    start = len(verts)
    point, direction = base.copy(), axis.copy()
    step = length / segments
    pivot = axis.cross(Vector((0, 0, 1)))
    pivot = pivot.normalized() if pivot.length > 1e-4 else side.normalized()
    for i in range(segments + 1):
        t = i / segments
        verts.extend([point - side * (width * 0.5), point + side * (width * 0.5)])
        uvs.extend([(u0, v0 + (v1 - v0) * t), (u1, v0 + (v1 - v0) * t)])
        point = point + direction * step
        direction = Matrix.Rotation(-bend / segments, 3, pivot) @ direction
    for i in range(segments):
        a = start + 2 * i
        faces.append((a, a + 1, a + 3, a + 2))


def cards(name, centres, profile, cfg, lengths, seed):
    """Per sector: `planes` cards sharing the branch axis, rolled evenly around it (a star), so no view sees them all
    edge-on. Cards near the branch plane use the top-view tile, steeper ones the edge-on tile."""
    rng = random.Random(seed)
    secs = sectors(centres, profile, cfg["dz"], cfg["arc"], seed)
    verts, uvs, faces = [], [], []
    planes = cfg["planes"]
    for sec in secs:
        axis, across, _ = frame(sec)
        length = sec["length"] * rng.uniform(0.97, 1.08)
        width = length * 0.5
        bend = math.radians(rng.uniform(4, 14))
        first, second = nearest_tiles(sec["length"], lengths, rng)
        start = rng.uniform(-0.35, 0.35)
        for k in range(planes):
            roll = start + k * math.pi / planes
            side = Matrix.Rotation(roll, 3, axis) @ across
            flat = abs(math.sin(roll)) < 0.5
            tile = (first if k % 2 == 0 else second) + (0 if flat else 16)
            strip(verts, uvs, faces, sec["base"], axis, side, width, length, tile_uv(tile), bend, cfg["segments"])
    mesh = bpy.data.meshes.new(name)
    mesh.from_pydata([tuple(v) for v in verts], [], faces)
    layer = mesh.uv_layers.new(name="UVMap")
    for poly in mesh.polygons:
        for li in poly.loop_indices:
            layer.data[li].uv = uvs[mesh.loops[li].vertex_index]
    normals = []
    for v in verts:
        rz = profile(max(0.0, v.z))
        normals.append(Vector((v.x / rz, v.y / rz, 0.6)).normalized())
    mesh.normals_split_custom_set_from_vertices([tuple(n) for n in normals])
    obj = bpy.data.objects.new(name, mesh)
    bpy.context.collection.objects.link(obj)
    return obj, len(secs)


def reduced(obj, name, budget, keep_parts=None):
    """Copy of trunk or wood decimated to budget; keep_parts keeps only the largest loose parts first."""
    copy = obj.copy()
    copy.data = obj.data.copy()
    copy.name = name
    bpy.context.collection.objects.link(copy)
    if budget <= 0:
        bpy.data.objects.remove(copy, do_unlink=True)
        return None
    if keep_parts:
        bm = bmesh.new()
        bm.from_mesh(copy.data)
        islands, seen = [], set()
        for f in bm.faces:
            if f.index in seen:
                continue
            stack, island = [f], []
            seen.add(f.index)
            while stack:
                g = stack.pop()
                island.append(g)
                for e in g.edges:
                    for h in e.link_faces:
                        if h.index not in seen:
                            seen.add(h.index)
                            stack.append(h)
            islands.append(island)
        islands.sort(key=lambda isl: -sum(f.calc_area() for f in isl))
        drop = [f for isl in islands[keep_parts:] for f in isl]
        bmesh.ops.delete(bm, geom=drop, context="FACES")
        bm.to_mesh(copy.data)
        bm.free()
    count = triangles(copy)
    if count > budget:
        mod = copy.modifiers.new("budget", "DECIMATE")
        mod.ratio = budget / count
        mod.use_collapse_triangulate = True
        bpy.context.view_layer.objects.active = copy
        bpy.ops.object.select_all(action="DESELECT")
        copy.select_set(True)
        bpy.ops.object.modifier_apply(modifier=mod.name)
    for poly in copy.data.polygons:
        poly.use_smooth = True
    return copy


def assign_slots(obj, slot_of_material, card_slot=None):
    """Rename material slots to the FBX/Unity slot names; merge sources that share one texture set."""
    mesh = obj.data
    names = [m.name.split(".")[0] if m else card_slot for m in mesh.materials] or [card_slot]
    targets = [slot_of_material.get(n, card_slot) for n in names]
    order = sorted(set(targets))
    index = [order.index(t) for t in targets]
    face_slot = [index[p.material_index] if names else 0 for p in mesh.polygons]
    mesh.materials.clear()
    for slot in order:
        mesh.materials.append(bpy.data.materials.get(slot) or bpy.data.materials.new(slot))
    for poly, i in zip(mesh.polygons, face_slot):
        poly.material_index = i


def join(objs, name):
    objs = [o for o in objs if o is not None]
    bpy.ops.object.select_all(action="DESELECT")
    for o in objs:
        o.select_set(True)
    bpy.context.view_layer.objects.active = objs[0]
    bpy.ops.object.join()
    out = bpy.context.view_layer.objects.active
    out.name = name
    out.data.name = name
    return out


def build_tree_lods(job, key, spec, parts, profile, slot_of, lengths):
    lods = []
    centres = face_centres(parts["twig"])
    for lod, cfg in enumerate(job["lods"]):
        stem = f"{job['catalog']}__{spec['variant']}_lod{lod}"
        card, cells = cards(stem + "_cards", centres, profile, cfg, lengths, seed=zlib.crc32(f"{key}:{lod}".encode()))
        assign_slots(card, {}, job["cardSlot"])
        trunk = reduced(parts["trunk"], stem + "_trunk", cfg["trunk"])
        wood = reduced(parts["wood"], stem + "_wood", cfg["wood"], keep_parts=cfg.get("woodParts"))
        for obj in (trunk, wood):
            if obj:
                assign_slots(obj, slot_of)
        merged = join([trunk, wood, card], stem)
        tri = triangles(merged)
        if lods and tri >= lods[0]["triangles"]:
            raise ValueError(f"{stem}: LOD1 {tri} not below LOD0")
        export_fbx(merged, Path(job["modelDir"]) / f"{stem}.fbx", export_tangents=False)
        lods.append({"file": f"{stem}.fbx", "triangles": tri, "branchSectors": cells})
        log(stem, f"{tri:,} tris", f"{cells} branch sectors")
        bpy.data.objects.remove(merged, do_unlink=True)
    return lods


def build_cluster(job, cluster, tree_parts, profiles, slot_of, lengths):
    stem = f"{job['catalog']}__{cluster['variant']}"
    lods = []
    for lod, cfg in enumerate(job["cluster"]):
        pieces = []
        for i, (key, x, y, yaw) in enumerate(cluster["members"]):
            parts = tree_parts[key]
            card, _ = cards(f"{stem}_{lod}_{i}_cards", face_centres(parts["twig"]), profiles[key], cfg, lengths,
                            seed=1000 * (lod + 1) + i)
            assign_slots(card, {}, job["cardSlot"])
            trunk = reduced(parts["trunk"], f"{stem}_{lod}_{i}_trunk", cfg["trunk"])
            if trunk:
                assign_slots(trunk, slot_of)
            tree = join([trunk, card], f"{stem}_{lod}_{i}")
            tree.data.transform(Matrix.Translation((x, y, 0)) @ Matrix.Rotation(math.radians(yaw), 4, "Z"))
            pieces.append(tree)
        merged = join(pieces, f"{stem}_lod{lod}")
        tri = triangles(merged)
        if lods and tri >= lods[0]["triangles"]:
            raise ValueError(f"{stem}: LOD1 {tri} not below LOD0")
        export_fbx(merged, Path(job["modelDir"]) / f"{stem}_lod{lod}.fbx", export_tangents=False)
        lods.append({"file": f"{stem}_lod{lod}.fbx", "triangles": tri})
        log(f"{stem}_lod{lod}", f"{tri:,} tris", f"{len(cluster['members'])} trees")
        bpy.data.objects.remove(merged, do_unlink=True)
    return {"lods": lods, "trees": len(cluster["members"])}


def main():
    job = json.loads(Path(sys.argv[sys.argv.index("--") + 1]).read_text(encoding="utf-8"))
    work = Path(job["work"])
    (work / "tiles").mkdir(parents=True, exist_ok=True)
    trees = import_trees(job)
    slots = {name: tuple(v) for name, v in job["materials"].items()}  # source material -> (part, slot)
    slot_of = {name: v[1] for name, v in slots.items()}
    tree_parts, profiles, report = {}, {}, {"trees": {}, "clusters": {}}
    for key, spec in job["trees"].items():
        parts = split_parts(trees[spec["object"]], slots)
        scale, height = ground(parts, spec.get("heightM"))
        tree_parts[key] = parts
        profiles[key] = crown_profile(face_centres(parts["twig"]))
        report["trees"][key] = {"variant": spec["variant"], "object": spec["object"], "heightM": round(height, 2),
                                "isotropicScale": round(scale, 4),
                                "sourceTriangles": sum(triangles(p) for p in parts.values()),
                                "crownRadiusM": round(float(max(profiles[key](z) for z in np.arange(0, height, 0.5))), 2)}
        bpy.data.objects.remove(trees[spec["object"]], do_unlink=True)
        log(key, f"height {height:.2f} m", f"scale {scale:.3f}", f"{report['trees'][key]['sourceTriangles']:,} source tris")
    if job.get("renderTiles", True):
        atlas_key = job["atlasTree"]
        lengths = render_tiles(job, tree_parts[atlas_key], profiles[atlas_key], work)
    else:
        lengths = json.loads((work / "tiles" / "tile-lengths.json").read_text(encoding="utf-8"))
    if job.get("tilesOnly"):
        return
    for key, spec in job["trees"].items():
        report["trees"][key]["lods"] = build_tree_lods(job, key, spec, tree_parts[key], profiles[key], slot_of, lengths)
    for cluster in job["clusters"]:
        report["clusters"][cluster["variant"]] = build_cluster(job, cluster, tree_parts, profiles, slot_of, lengths)
    (work / "build-report.json").write_text(json.dumps(report, indent=2), encoding="utf-8")


if __name__ == "__main__":
    main()
