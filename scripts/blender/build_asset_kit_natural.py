"""Build metric, pre-joined Track A2 FBX pairs from scans, photo relief and foliage."""

import json
import math
import sys
from datetime import datetime
from functools import partial
from hashlib import blake2b
from pathlib import Path

import bmesh
import bpy
import numpy as np
from io_scene_fbx import export_fbx_bin, fbx_utils
from mathutils import Matrix

sys.dont_write_bytecode = True
sys.path.insert(0, str(Path(__file__).resolve().parent))
from build_asset_kit_rocks import decimated_copy, export_fbx, log, normalize_pivot, triangles


def import_source(job):
    path = job["input"]
    if path.endswith(".fbx"):
        bpy.ops.import_scene.fbx(filepath=path)
    else:
        bpy.ops.import_scene.gltf(filepath=path)
    meshes = [obj for obj in bpy.context.scene.objects if obj.type == "MESH"]
    if "object" in job:
        meshes = [obj for obj in meshes if obj.name == job["object"]]
    if not meshes:
        raise ValueError(f"Missing source mesh: {path} {job.get('object', '')}")
    bpy.ops.object.select_all(action="DESELECT")
    for obj in meshes:
        world = obj.matrix_world.copy()
        if job.get("meadow"):
            # These glTF nodes are a line-up. Keep the authored root in XY,
            # including for asymmetric crowns, and bake the node rotation.
            world.translation = (0, 0, 0)
        obj.parent = None
        obj.matrix_world = world
        obj.select_set(True)
    bpy.context.view_layer.objects.active = meshes[0]
    bpy.ops.object.transform_apply(location=True, rotation=True, scale=True)
    if len(meshes) > 1:
        bpy.ops.object.join()
    return meshes[0]


def crop_scan(obj, left, right):
    """Retain the photographed wall between two cuts, interpolating original loop UVs."""
    mesh = bmesh.new()
    try:
        mesh.from_mesh(obj.data)
        for x, side in ((left, "inner"), (right, "outer")):
            geometry = [*mesh.verts, *mesh.edges, *mesh.faces]
            bmesh.ops.bisect_plane(mesh, geom=geometry, dist=0.00001,
                                   plane_co=(x, 0, 0), plane_no=(1, 0, 0),
                                   clear_inner=side == "inner", clear_outer=side == "outer")
        mesh.to_mesh(obj.data)
    finally:
        mesh.free()


def pebble_relief(job):
    """Sample the CC0 displacement at its published metric footprint.

    A tapered perimeter meets the receiving terrain. The scanned relief supplies
    every stone height. The perimeter only controls where the patch ends.
    """
    image = bpy.data.images.load(job["input"])
    image.colorspace_settings.name = "Non-Color"
    width, height = image.size[:]
    raw = np.empty(width * height * 4, dtype=np.float32)
    image.pixels.foreach_get(raw)
    values = raw.reshape(height, width, 4)[:, :, 0]
    black, white = np.percentile(values, (1, 99))
    if white <= black:
        raise ValueError(f"Flat displacement image: {job['input']}")

    length, breadth = job["footprint"]
    steps = 132
    vertices, coordinates, faces = [], [], []
    index = {}
    for row in range(steps + 1):
        for col in range(steps + 1):
            u, v = col / steps, row / steps
            x, y = u * 2 - 1, v * 2 - 1
            azimuth = math.atan2(y, x)
            edge = 0.96 + 0.035 * math.sin(5 * azimuth) + 0.025 * math.cos(9 * azimuth)
            distance = edge - math.hypot(x, y)
            if distance < 0:
                continue
            px, py = round(u * (width - 1)), round(v * (height - 1))
            relief = float(np.clip((values[py, px] - black) / (white - black), 0.0, 1.0))
            fade = max(0.0, min(1.0, (distance - 0.025) / 0.15))
            index[row, col] = len(vertices)
            vertices.append((x * length * 0.5, y * breadth * 0.5, relief * job["reliefM"] * fade))
            coordinates.append((u, v))
    for row in range(steps):
        for col in range(steps):
            corners = [(row, col), (row, col + 1), (row + 1, col + 1), (row + 1, col)]
            if (row + col) % 2:
                corners = corners[1:] + corners[:1]
            for a, b, c in ((corners[0], corners[1], corners[2]), (corners[0], corners[2], corners[3])):
                if a in index and b in index and c in index:
                    faces.append((index[a], index[b], index[c]))
    mesh = bpy.data.meshes.new(job["id"])
    mesh.from_pydata(vertices, [], faces)
    uv = mesh.uv_layers.new(name="UVMap")
    for loop in mesh.loops:
        uv.data[loop.index].uv = coordinates[loop.vertex_index]
    obj = bpy.data.objects.new(job["id"], mesh)
    bpy.context.collection.objects.link(obj)
    return obj


def apply_slots(obj, slots):
    old_names = [mat.name for mat in obj.data.materials]
    indices = {name: index for index, name in enumerate(sorted(set(slots.values())))}
    face_slots = [indices[slots[old_names[p.material_index] if old_names else ""]] for p in obj.data.polygons]
    obj.data.materials.clear()
    for name in indices:
        # Imported material names may already exist in bpy.data. Keep FBX slot IDs exact.
        old = bpy.data.materials.get(name)
        if old:
            old.name = name + "_source"
        obj.data.materials.append(bpy.data.materials.new(name))
    for face, index in zip(obj.data.polygons, face_slots):
        face.material_index = index


def ground_plant(obj):
    mesh = obj.data
    bottom = min(v.co.z for v in mesh.vertices)
    mesh.transform(Matrix.Translation((0, 0, -bottom)))
    mesh.update()
    return max(v.co.z for v in mesh.vertices)


def meadow_lod(source, stem, budget):
    # Collapse can round past the target on disconnected leaf meshes.
    # Retry from the original, never from a previously reduced copy.
    target = budget
    for _ in range(5):
        obj = decimated_copy(source, stem, target)
        count = triangles(obj)
        if 0 < count <= budget:
            height = ground_plant(obj)
            if not .25 < height / source.dimensions.z < 4:
                raise ValueError(f"Unexpected plant height: {stem} {height:.4f} m")
            return obj
        mesh = obj.data
        bpy.data.objects.remove(obj, do_unlink=True)
        bpy.data.meshes.remove(mesh)
        target = max(1, target - max(4, count - budget + 2))
    raise ValueError(f"Cannot reduce {stem} to {budget} triangles (got {count})")


def check_meadow_fbx(path, obj, count):
    # Inspect the raw geometry, not a reimport with the root transform applied.
    from io_scene_fbx import parse_fbx

    root, _ = parse_fbx.parse(str(path))
    objects = next(e for e in root.elems if e.id == b"Objects")
    geometry, = [e for e in objects.elems if e.id == b"Geometry"]
    fields = {e.id: e for e in geometry.elems}
    points = np.asarray(fields[b"Vertices"].props[0]).reshape(-1, 3)
    indices = np.asarray(fields[b"PolygonVertexIndex"].props[0])
    expected = np.array([(v.co.x, v.co.z, -v.co.y) for v in obj.data.vertices])
    if (len(indices) - 2 * np.count_nonzero(indices < 0) != count or b"LayerElementUV" not in fields
            or abs(points[:, 1].min()) > 1e-4
            or not np.allclose(points.min(axis=0), expected.min(axis=0), atol=1e-4)
            or not np.allclose(points.max(axis=0), expected.max(axis=0), atol=1e-4)):
        raise ValueError(f"Invalid root-space geometry, UVs or triangle count: {path}")


def build(job):
    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.context.scene.unit_settings.system = "METRIC"
    source = pebble_relief(job) if job["kind"] == "pebbles" else import_source(job)
    if "cropX" in job:
        crop_scan(source, *job["cropX"])
    # glTF UV seams use duplicate vertices. Weld positions while retaining corner UVs.
    if job["input"].endswith(".gltf"):
        bpy.context.view_layer.objects.active = source
        bpy.ops.object.mode_set(mode="EDIT")
        bpy.ops.mesh.select_all(action="SELECT")
        bpy.ops.mesh.remove_doubles(threshold=0.00001)
        bpy.ops.object.mode_set(mode="OBJECT")
    if "heightM" in job:
        height = normalize_pivot(source, 0).z
        source.data.transform(Matrix.Scale(job["heightM"] / height, 4))
    if job.get("meadow"):
        ground_plant(source)
        bpy.context.view_layer.update()
        size = source.dimensions.copy()
    else:
        size = normalize_pivot(source, 0)
    if job["kind"] == "cliff" and not 6 <= size.z <= 14:
        raise ValueError(f"Wall height outside 6–14 m: {size.z:.2f} m")
    apply_slots(source, job["slots"])
    if not source.data.uv_layers:
        raise ValueError(f"Missing scan UVs: {job['input']}")

    lods = []
    for i, budget in enumerate(job["budgets"]):
        stem = f"{job['catalog']}__{job['variant']}_lod{i}"
        obj = meadow_lod(source, stem, budget) if job.get("meadow") else decimated_copy(source, stem, budget)
        # Anchor the same pivot for both LODs. Decimation can remove a few extremal vertices.
        tri_count = triangles(obj)
        if tri_count == 0 or (lods and tri_count >= lods[0]["triangles"]):
            raise ValueError(f"Invalid LOD reduction for {stem}: {tri_count}")
        # The Unity importer recalculates MikkTSpace tangents. Blender's threaded FBX tangent export can vary.
        # Shared exporter bakes Y-up + metres into root-space vertices
        # (apply_unit_scale, FBX_SCALE_UNITS, bake_space_transform).
        output = Path(job["modelDir"]) / f"{stem}.fbx"
        export_fbx(obj, output, export_tangents=False)
        if job.get("meadow"):
            check_meadow_fbx(output, obj, tri_count)
        lods.append({"file": f"{stem}.fbx", "triangles": tri_count})
        log(stem, f"{tri_count:,} tris", f"source bounds {tuple(round(s, 3) for s in size)} m")
    return lods


def stable_fbx_hash(key):
    return int.from_bytes(blake2b(repr(key).encode("utf-8"), digest_size=8).digest(), "little", signed=True)


if __name__ == "__main__":
    # Fix the Blender 5.2 export header and object IDs across runs of this worker.
    export_fbx_bin.fbx_header_elements = partial(export_fbx_bin.fbx_header_elements, time=datetime(1970, 1, 1))
    fbx_utils.hash = stable_fbx_hash
    manifest = Path(sys.argv[sys.argv.index("--") + 1])
    jobs = json.loads(manifest.read_text(encoding="utf-8"))
    report = {job["catalog"] + "__" + job["variant"]: build(job) for job in jobs}
    manifest.with_name("track-a2-build.json").write_text(json.dumps(report, indent=2), encoding="utf-8")
