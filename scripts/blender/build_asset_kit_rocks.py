"""Normalize a CC0 photogrammetry rock scan into DS-011 LOD0/LOD1 FBX.

    blender -b --factory-startup --python scripts/blender/build_asset_kit_rocks.py -- <job.json>

Called by scripts/asset_kit_batch.py (step "rocks"). The job names the glTF, the output folders and the targets.
Rules (DS-011 3.1 / 3.3): the scan keeps its real size (isotropic scale 1.0, never stretched), the pivot sits at the
XY centre and `pivot` x height above the lowest point, LOD0 is decimated to the triangle target and LOD1 to a share of
LOD0. Keep the scan's loop UVs for its published PBR maps. Bake only ambient occlusion when the supplier has no ARM.
"""

import json
import sys
from pathlib import Path

import bpy
import numpy as np
from mathutils import Matrix, Vector
from mathutils.bvhtree import BVHTree


def log(*parts):
    print("KIT", *parts, flush=True)


def triangles(obj):
    mesh = obj.data
    mesh.calc_loop_triangles()
    return len(mesh.loop_triangles)


def import_scan(path, object_name=None):
    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.ops.import_scene.gltf(filepath=str(path))
    meshes = [o for o in bpy.context.scene.objects if o.type == "MESH"]
    if object_name is not None:
        for obj in meshes:
            if obj.name != object_name:
                bpy.data.objects.remove(obj, do_unlink=True)
        meshes = [obj for obj in bpy.context.scene.objects if obj.type == "MESH"]
    if not meshes:
        raise ValueError(f"no mesh {object_name or ''} in {path}")
    for obj in meshes:
        world = obj.matrix_world.copy()
        obj.parent = None
        obj.matrix_world = world
    bpy.ops.object.select_all(action="DESELECT")
    for obj in meshes:
        obj.select_set(True)
    bpy.context.view_layer.objects.active = meshes[0]
    bpy.ops.object.transform_apply(location=True, rotation=True, scale=True)
    if len(meshes) > 1:
        bpy.ops.object.join()
    high = bpy.context.view_layer.objects.active
    high.name = "Scan_High"
    for empty in [o for o in bpy.context.scene.objects if o.type != "MESH"]:
        bpy.data.objects.remove(empty, do_unlink=True)
    # glTF splits vertices at every UV/normal seam; collapse decimation cannot shrink such open fans. UVs live on
    # loops in Blender, so welding coincident positions keeps the layout and lets the budget be reached.
    bpy.ops.object.mode_set(mode="EDIT")
    bpy.ops.mesh.select_all(action="SELECT")
    bpy.ops.mesh.remove_doubles(threshold=0.00005)
    bpy.ops.object.mode_set(mode="OBJECT")
    return high


def normalize_pivot(high, pivot_share):
    points = [v.co for v in high.data.vertices]
    lower = Vector(tuple(min(p[i] for p in points) for i in range(3)))
    upper = Vector(tuple(max(p[i] for p in points) for i in range(3)))
    size = upper - lower
    if max(size) < 0.05 or max(size) > 200:
        raise ValueError(f"scan size {tuple(round(s, 3) for s in size)} m is not a real-world rock; refusing to rescale")
    base = Vector(((lower.x + upper.x) * 0.5, (lower.y + upper.y) * 0.5, lower.z + size.z * pivot_share))
    # Translation only: the scan's metric size is kept (isotropic scale 1.0).
    high.data.transform(Matrix.Translation(-base))
    high.data.update()
    return size


def decimated_copy(source, name, target_tris):
    obj = source.copy()
    obj.data = source.data.copy()
    obj.name = name
    bpy.context.collection.objects.link(obj)
    count = triangles(obj)
    if count > target_tris:
        mod = obj.modifiers.new("LOD triangle budget", "DECIMATE")
        mod.decimate_type = "COLLAPSE"
        mod.ratio = target_tris / count
        mod.use_collapse_triangulate = True
        bpy.context.view_layer.objects.active = obj
        bpy.ops.object.select_all(action="DESELECT")
        obj.select_set(True)
        bpy.ops.object.modifier_apply(modifier=mod.name)
    mesh = obj.data
    if mesh.has_custom_normals:
        bpy.context.view_layer.objects.active = obj
        bpy.ops.mesh.customdata_custom_splitnormals_clear()
    for poly in mesh.polygons:
        poly.use_smooth = True
    mesh.update()
    return obj


def cage_distance(high, low):
    """99th-percentile gap between the scan and the decimated mesh: how far the bake rays must reach."""
    depsgraph = bpy.context.evaluated_depsgraph_get()
    tree = BVHTree.FromObject(low, depsgraph)
    verts = high.data.vertices
    step = max(1, len(verts) // 20000)
    gaps = []
    for i in range(0, len(verts), step):
        hit = tree.find_nearest(verts[i].co)
        if hit[0] is not None:
            gaps.append(hit[3])
    gaps.sort()
    return gaps[int(len(gaps) * 0.99)] if gaps else 0.01


def bake_ao(high, low, material, res, out_png):
    scene = bpy.context.scene
    scene.render.engine = "CYCLES"
    scene.cycles.samples = 64
    scene.cycles.device = "CPU"
    image = bpy.data.images.new("BakedAO", width=res, height=res, alpha=False, float_buffer=False)
    image.colorspace_settings.name = "Non-Color"

    material.use_nodes = True
    nodes = material.node_tree.nodes
    target = nodes.new("ShaderNodeTexImage")
    target.image = image
    nodes.active = target

    # The low mesh overlaps the scan and must not block its occlusion rays.
    for flag in ("visible_diffuse", "visible_glossy", "visible_shadow", "visible_transmission"):
        setattr(low, flag, False)
    gap = cage_distance(high, low)
    bake = scene.render.bake
    bake.use_selected_to_active = True
    bake.use_cage = False
    bake.cage_extrusion = gap * 1.25 + 0.002
    bake.max_ray_distance = gap * 2.5 + 0.01
    bake.margin = 16
    bake.margin_type = "EXTEND"
    bake.target = "IMAGE_TEXTURES"

    for obj in scene.objects:
        obj.hide_render = obj not in (high, low)
        obj.select_set(False)
    high.select_set(True)
    low.select_set(True)
    bpy.context.view_layer.objects.active = low
    bpy.ops.object.bake(type="AO")
    image.filepath_raw = str(out_png)
    image.file_format = "PNG"
    image.save()
    nodes.remove(target)
    log("baked AO", out_png.name, f"cage={bake.cage_extrusion:.3f} m", f"rays={bake.max_ray_distance:.3f} m")


def export_fbx(obj, path, *, export_tangents=True):
    bpy.ops.object.select_all(action="DESELECT")
    obj.select_set(True)
    bpy.context.view_layer.objects.active = obj
    path.parent.mkdir(parents=True, exist_ok=True)
    bpy.ops.export_scene.fbx(
        filepath=str(path), use_selection=True, object_types={"MESH"}, apply_unit_scale=True,
        apply_scale_options="FBX_SCALE_UNITS", bake_space_transform=True, axis_forward="-Z", axis_up="Y",
        mesh_smooth_type="FACE", use_mesh_modifiers=True, use_tspace=export_tangents, add_leaf_bones=False, bake_anim=False,
        path_mode="STRIP", embed_textures=False,
    )


def wall_relief(source, window):
    """Sample the exposed face of a scan in Blender's X/Z plane, looking along +Y."""
    tree = BVHTree.FromPolygons([v.co for v in source.vertices], [p.vertices[:] for p in source.polygons])
    xyz = np.array([v.co[:] for v in source.vertices])
    x, y, z = xyz.min(axis=0)
    width, _, height = np.ptp(xyz, axis=0)
    left, bottom, right, top = window
    cols = x + width * np.linspace(left, right, 121)
    rows = z + height * np.linspace(bottom, top, 81)
    depth = np.full((len(rows), len(cols)), np.nan)
    for j, level in enumerate(rows):
        for i, across in enumerate(cols):
            hit = tree.ray_cast((across, y - 1, level), (0, 1, 0))[0]
            if hit is not None:
                depth[j, i] = hit.y
    coverage = np.isfinite(depth).mean()
    log(source.name, "wall scan coverage", round(coverage, 3))
    if coverage < 0.65:
        raise ValueError(f"Too little scan coverage: {source.name}")
    # Bridge holes in open scans before resampling both LODs from the same surface.
    for rows in (depth, depth.T):
        for row in rows:
            valid = np.flatnonzero(np.isfinite(row))
            if valid.size:
                row[:] = np.interp(np.arange(len(row)), valid, row[valid])
    near, far = np.percentile(depth, [1, 99])
    return np.clip((far - depth) / (far - near), 0, 1)


def wall_mesh(relief, spec, bottom, lod):
    """Closed socket with a common seam on both ends and recessed lip, toe and back."""
    nx, nz = (120, 80) if lod == 0 else (72, 48)
    width, height = spec["widthM"], spec["heightM"]
    vertices, faces = [], []
    for j in range(nz + 1):
        # Include both lip breakpoints at either resolution to join mixed LODs.
        z = float(np.interp(j / nz, [0, .125, .875, 1], [0, bottom, height - spec["topEmbedM"], height]))
        lip = min(1, z / bottom, (height - z) / spec["topEmbedM"])
        for i in range(nx + 1):
            x = width * (i / nx - 0.5)
            blend = min(1, (width / 2 - abs(x)) / 0.85)
            sample = relief[round(j * 80 / nz), round(i * 120 / nx)]
            projection = 0.45 + blend * (1.45 * sample - 0.25)
            vertices.append((x, 0.35 * (1 - lip) - projection * lip, z - bottom))
            if i and j:
                a = j * (nx + 1) + i
                faces.extend([(a - nx - 2, a - nx - 1, a), (a - nx - 2, a, a - 1)])
    last = len(vertices) - 1
    ring = (list(range(nx)) + [nx + j * (nx + 1) for j in range(nz)]
            + [last - i for i in range(nx)] + [last - nx - j * (nx + 1) for j in range(nz)])
    back = len(vertices)
    vertices.extend((vertices[k][0], spec["backEmbedM"], vertices[k][2]) for k in ring)
    center = len(vertices)
    vertices.append((0, spec["backEmbedM"], height / 2 - bottom))
    for i, a in enumerate(ring):
        k = (i + 1) % len(ring)
        faces.extend([(ring[k], a, back + i), (ring[k], back + i, back + k), (center, back + k, back + i)])
    mesh = bpy.data.meshes.new("Socket")
    mesh.from_pydata(vertices, [], faces)
    mesh.update()
    uv = mesh.uv_layers.new()
    for face in mesh.polygons:
        front = face.index < 2 * nx * nz
        face.use_smooth = front
        for loop in face.loop_indices:
            x, y, z = vertices[mesh.loops[loop].vertex_index]
            # Metric tile UVs on the new topology, never the scan's atlas.
            u, v = (x, z) if front or abs(face.normal.y) > 0.9 else (
                (y, z) if abs(face.normal.x) > 0.9 else (x, y))
            uv.data[loop].uv = (u / 2, v / 2)
    mesh.materials.append(bpy.data.materials.get("Rock1") or bpy.data.materials.new("Rock1"))
    obj = bpy.data.objects.new("Wall", mesh)
    bpy.context.collection.objects.link(obj)
    return obj


def measure_ground_fbx(path, part, wall, lod):
    """Check the exported Y-up geometry, including the contact plane and seam profiles."""
    from io_scene_fbx import parse_fbx

    root, _ = parse_fbx.parse(str(path))
    objects = next(e for e in root.elems if e.id == b"Objects")
    geometry, = [e for e in objects.elems if e.id == b"Geometry"]
    fields = {e.id: e for e in geometry.elems}
    xyz = np.array(fields[b"Vertices"].props[0]).reshape(-1, 3)
    indices = np.array(fields[b"PolygonVertexIndex"].props[0])
    count = len(indices) - 2 * np.count_nonzero(indices < 0)
    w, h, _ = size = np.ptp(xyz, axis=0)
    x, y, z = xyz.T
    if (not np.isfinite(xyz).all() or min(size) <= 0 or b"LayerElementUV" not in fields
            or not y.min() < 0 < y.max() or count <= 0):
        raise ValueError(f"Invalid geometry or ground contact: {path}")
    # FBX stores the last vertex of each polygon complemented. Require actual
    # edges through the ground, not just a bounding box straddling the pivot.
    starts = np.r_[0, np.flatnonzero(indices < 0)[:-1] + 1]
    heights = y[np.where(indices < 0, ~indices, indices)]
    contacts = np.count_nonzero((np.minimum.reduceat(heights, starts) <= 0)
                                & (np.maximum.reduceat(heights, starts) > 0))
    if contacts < 3:
        raise ValueError(f"No ground intersection: {path}")
    if part["role"] == "wall":
        if (not 8 <= w <= 16 or not 4 <= h <= 12
                or not np.allclose([w, h, -y.min(), -z.min()],
                                   [wall["joinPitchM"], wall["heightM"], part["embedM"], wall["backEmbedM"]])
                or z[np.isclose(y, y.min()) | np.isclose(y, y.max())].max() >= 0):
            raise ValueError(f"Wall does not fit socket: {path}")
        for edge in (-w / 2, w / 2):
            seam = np.isclose(x, edge) & (z > -wall["backEmbedM"] + 0.001)
            levels = y[seam] - y.min()
            lip = np.minimum(1, np.minimum(levels / part["embedM"], (h - levels) / wall["topEmbedM"]))
            if (len(levels) != (81, 49)[lod] or not np.allclose(z[seam], 0.8 * lip - 0.35, atol=1e-5)):
                raise ValueError(f"Broken wall seam: {path}")
    else:
        if not np.isclose(-y.min() / h, part["embedRatio"], atol=0.001):
            raise ValueError(f"Wrong burial: {path}")
        if part["role"] == "outcrop" and not (0.3 <= part["embedRatio"] <= 0.5 and 0.8 <= max(size) <= 8):
            raise ValueError(f"Outcrop bounds: {path}")
        if part["role"] == "debris" and (not np.isclose(max(size), part["spanM"]) or min(size) / max(size) < 0.30):
            raise ValueError(f"Flat or incorrectly sized debris: {path}")
    return {"file": path.name, "triangles": int(count), "groundFaces": int(contacts),
            "dimensionsM": size.round(4).tolist(),
            "buriedM": round(float(-y.min()), 4), "exposedM": round(float(y.max()), 4)}


def build_ground_rocks(job):
    kit = json.loads(job.read_text(encoding="utf-8"))
    bpy.ops.wm.read_factory_settings(use_empty=True)
    sources, previews, reports = {}, [], []
    for part in kit["parts"]:
        name, role, path = part["id"], part["role"], part["input"]
        if path not in sources:
            bpy.ops.import_scene.fbx(filepath=path)
            obj, = [o for o in bpy.context.selected_objects if o.type == "MESH"]
            obj.data.transform(obj.matrix_world)
            obj.matrix_world = Matrix.Identity(4)
            obj.data.update()
            obj.hide_render = True
            sources[path] = obj
        source = sources[path]
        if role == "wall":
            relief = wall_relief(source.data, part["window"])
        else:
            budget = 9500 if role == "outcrop" else (2800 if part["spanM"] > 0.8 else 1150)
        lods = []
        for lod in range(2):
            stem = f"{name}_lod{lod}"
            if role == "wall":
                obj = wall_mesh(relief, kit["wall"], part["embedM"], lod)
            else:
                obj = decimated_copy(source, stem, budget if not lod else int(lods[0]["triangles"] * 0.45))
                size = normalize_pivot(obj, part["embedRatio"])
                if role == "debris":
                    obj.data.transform(Matrix.Scale(part["spanM"] / max(size), 4))
            obj.name = stem
            fbx = job.parent / (stem + ".fbx")
            export_fbx(obj, fbx, export_tangents=False)
            lods.append(measure_ground_fbx(fbx, part, kit["wall"], lod))
            obj.hide_render = lod != 0
            if not lod:
                previews.append((obj, part, lods[0]))
        a, b = lods
        if (b["triangles"] > 0.55 * a["triangles"]
                or not np.allclose(a["dimensionsM"], b["dimensionsM"], rtol=0.05, atol=0.001)):
            raise ValueError(f"LOD mismatch: {lods}")
        reports.append({"id": name, "source": part["source"], "lods": lods})
        log(name, a["dimensionsM"], a["triangles"], b["triangles"])
    (job.parent / "measurements.json").write_text(json.dumps(reports, indent=2), encoding="utf-8")
    ground_sheet(previews, job.parent / "ground-rocks.png")


def ground_sheet(previews, output):
    """CPU-only orthographic clay inspection. Fit each part separately and print metric bounds."""
    scene = bpy.context.scene
    scene.render.engine = "CYCLES"
    scene.cycles.device = "CPU"
    scene.cycles.samples = 12
    scene.cycles.max_bounces = 2
    scene.cycles.use_denoising = True
    scene.render.resolution_x, scene.render.resolution_y = 2400, 990
    scene.render.resolution_percentage = 100
    scene.world = bpy.data.worlds.new("Slate")
    scene.world.use_nodes = True
    scene.world.node_tree.nodes.get("Background").inputs["Color"].default_value = (.065, .085, .12, 1)
    scene.view_settings.view_transform = "Standard"
    bpy.ops.object.camera_add(location=(0, -40, 0), rotation=(1.57079633, 0, 0))
    scene.camera = bpy.context.object
    scene.camera.data.type = "ORTHO"
    scene.camera.data.ortho_scale = 24
    bpy.ops.object.light_add(type="SUN")
    sun = bpy.context.object
    sun.rotation_euler = Vector((.65, .7, -1)).to_track_quat("-Z", "Y").to_euler()
    sun.data.energy = 2.7
    ink = bpy.data.materials.new("Labels")
    ink.use_nodes = True
    nodes = ink.node_tree.nodes
    emission = nodes.new("ShaderNodeEmission")
    ink.node_tree.links.new(emission.outputs[0], nodes.get("Material Output").inputs["Surface"])
    for i, (obj, part, measurement) in enumerate(previews):
        x, z = (i % 8 - 3.5) * 3, (1 - i // 8) * 3.25
        obj.data.materials.clear()
        clay = bpy.data.materials.new("Clay")
        clay.use_nodes = True
        shader = clay.node_tree.nodes.get("Principled BSDF")
        shader.inputs["Base Color"].default_value = {
            "Massive": (.51, .54, .57, 1), "Layered": (.64, .49, .35, 1),
            "Friable": (.52, .41, .33, 1)}[part["lithology"]]
        shader.inputs["Roughness"].default_value = .85
        obj.data.materials.append(clay)
        obj.rotation_euler = (.28, 0, -.23)
        rotation = obj.rotation_euler.to_matrix()
        points = np.array([(rotation @ v.co)[:] for v in obj.data.vertices])
        extent = np.ptp(points, axis=0)
        scale = min(2.65 / extent[0], 2.22 / extent[2])
        obj.scale = (scale,) * 3
        obj.location = Vector((x, 0, z + .32)) - Vector(points.min(axis=0) + extent / 2) * scale
        for line, label in enumerate((part["id"], " x ".join(f"{s:.2f}" for s in measurement["dimensionsM"]) + " m")):
            bpy.ops.object.text_add(location=(x, -4, z - 1.01 - line * .24), rotation=(1.57079633, 0, 0))
            text = bpy.context.object.data
            text.body, text.align_x, text.size = label, "CENTER", .205 if not line else .16
            text.materials.append(ink)
    scene.render.filepath = str(output)
    bpy.ops.render.render(write_still=True)
    log("Rendered", output)


def main():
    args = sys.argv[sys.argv.index("--") + 1:]
    if args[0] == "ground-rocks":
        build_ground_rocks(Path(args[1]))
        return
    job = json.loads(Path(sys.argv[sys.argv.index("--") + 1]).read_text(encoding="utf-8"))
    work = Path(job["work"])
    work.mkdir(parents=True, exist_ok=True)
    high = import_scan(job["gltf"], job.get("object"))
    source_tris = triangles(high)
    size = normalize_pivot(high, job["pivot"])
    log(job["id"], f"scan {source_tris:,} tris", "size m", tuple(round(s, 3) for s in size))

    low0 = decimated_copy(high, "LOD0", job["lod0"])
    # This slot name is used by the Unity layout bindings and the Blender contact sheet.
    material_name = job.get("material") or "DS011_Baked_" + job["id"]
    mat = bpy.data.materials.new(material_name)
    low0.data.materials.clear()
    low0.data.materials.append(mat)
    if job.get("bakeAO"):
        res = {"1k": 1024, "2k": 2048, "4k": 4096}[job["res"]]
        bake_ao(high, low0, mat, res, work / "ao.png")
    low1 = decimated_copy(low0, "LOD1", max(300, int(triangles(low0) * job["lod1"])))
    bpy.data.objects.remove(high, do_unlink=True)

    model_dir = Path(job["modelDir"])
    lods = []
    for index, obj in enumerate((low0, low1)):
        obj.name = f"{job['catalog']}__{job['variant']}_lod{index}"
        name = obj.name + ".fbx"
        export_fbx(obj, model_dir / name)
        lods.append({"file": name, "triangles": triangles(obj)})
        log("exported", name, f"{lods[-1]['triangles']:,} tris")

    report = {"id": job["id"], "sourceTriangles": source_tris, "sizeM": [round(s, 3) for s in size],
              "isotropicScale": 1.0, "pivotShare": job["pivot"], "lods": lods,
              "material": material_name}
    (work / "build-report.json").write_text(json.dumps(report, indent=2), encoding="utf-8")


if __name__ == "__main__":
    main()
