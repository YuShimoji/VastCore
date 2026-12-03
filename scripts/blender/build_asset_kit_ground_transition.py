"""Build compact ground deposits by arranging whole CC0 scan meshes at metric grain sizes."""

import json
import math
import random
import sys
from datetime import datetime
from functools import partial
from pathlib import Path

import bpy
from io_scene_fbx import export_fbx_bin, fbx_utils
from mathutils import Matrix, Vector

sys.dont_write_bytecode = True
sys.path.insert(0, str(Path(__file__).resolve().parent))
from build_asset_kit_natural import stable_fbx_hash
from build_asset_kit_rocks import decimated_copy, export_fbx, normalize_pivot, triangles


def scan_chips(path, slot):
    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.context.scene.unit_settings.system = "METRIC"
    bpy.ops.import_scene.gltf(filepath=path)
    material = bpy.data.materials.new(slot)
    sources = sorted((obj for obj in bpy.context.scene.objects if obj.type == "MESH"), key=lambda obj: obj.name)
    chips = []
    for source in sources:
        source.data.transform(source.matrix_world)
        source.parent = None
        source.matrix_world = Matrix.Identity(4)
        normalize_pivot(source, 0)
        bpy.context.view_layer.objects.active = source
        bpy.ops.object.select_all(action="DESELECT")
        source.select_set(True)
        bpy.ops.object.mode_set(mode="EDIT")
        bpy.ops.mesh.select_all(action="SELECT")
        bpy.ops.mesh.remove_doubles(threshold=0.00005)
        bpy.ops.object.mode_set(mode="OBJECT")
        source.data.materials.clear()
        source.data.materials.append(material)
        for face in source.data.polygons:
            face.material_index = 0
        chips.append(tuple(decimated_copy(source, source.name + "_kit", budget) for budget in (144, 56)))
        bpy.data.objects.remove(source, do_unlink=True)
    if len(chips) < 3:
        raise ValueError(f"Source needs at least three distinct scan meshes: {path}")
    return chips


def grain(size, x, y, yaw, tilt, source):
    mesh = source.data.copy()
    width = max(max(v.co[i] for v in mesh.vertices) - min(v.co[i] for v in mesh.vertices) for i in (0, 1))
    mesh.transform(Matrix.Rotation(yaw, 4, "Z") @ Matrix.Rotation(tilt, 4, "Y") @ Matrix.Scale(size / width, 4))
    # Bury each chip by a fraction of its relief so the terrain meets the edges
    # and the common zero-height plane passes through the bottom of each grain.
    lo = min(v.co.z for v in mesh.vertices)
    hi = max(v.co.z for v in mesh.vertices)
    mesh.transform(Matrix.Translation(Vector((x, y, -lo - (hi - lo) * 0.18))))
    result = bpy.data.objects.new("scanned grain", mesh)
    bpy.context.collection.objects.link(result)
    return result


def build_variant(job, variant, chips):
    rng = random.Random(variant["seed"])
    # Deliberately irregular lobes with overlapping margins. Each tuple gives
    # a local size distribution; no continuous mesh covers the intervening soil.
    locations = []
    size_bias = variant.get("sizeBias", 0.0)
    for center_x, center_y, radius_x, radius_y, count, minimum, maximum in variant["lobes"]:
        for _ in range(count):
            angle = rng.uniform(0, math.tau)
            radius = math.sqrt(rng.random())
            size = rng.triangular(minimum, maximum, minimum + size_bias * (maximum - minimum))
            locations.append((size, center_x + math.cos(angle) * radius_x * radius,
                              center_y + math.sin(angle) * radius_y * radius, rng.uniform(0, math.tau),
                              rng.uniform(-0.26, 0.26), rng.randrange(len(chips))))
    size_range = [round(min(p[0] for p in locations), 3), round(max(p[0] for p in locations), 3)]
    report = {"grainCount": len(locations), "grainSizeRangeM": size_range,
              "grainDiametersM": sorted(round(p[0], 3) for p in locations), "lods": []}
    for lod in (0, 1):
        stones = [grain(*placement, chips[source][lod]) for *placement, source in locations]
        bpy.ops.object.select_all(action="DESELECT")
        for stone in stones:
            stone.select_set(True)
        cluster = stones[0]
        bpy.context.view_layer.objects.active = cluster
        bpy.ops.object.join()
        cluster.name = f"{job['catalog']}__{variant['name']}_lod{lod}"
        filename = cluster.name + ".fbx"
        export_fbx(cluster, Path(job["modelDir"]) / filename, export_tangents=False)
        report["lods"].append({"file": filename, "triangles": triangles(cluster)})
        bpy.data.objects.remove(cluster, do_unlink=True)
    return report


def main():
    export_fbx_bin.fbx_header_elements = partial(export_fbx_bin.fbx_header_elements, time=datetime(1970, 1, 1))
    fbx_utils.hash = stable_fbx_hash
    manifest = Path(sys.argv[sys.argv.index("--") + 1])
    job = json.loads(manifest.read_text(encoding="utf-8"))
    chips = scan_chips(job["gltf"], job["slot"])
    report = {variant["name"]: build_variant(job, variant, chips) for variant in job["variants"]}
    manifest.with_name("ground-transition-build.json").write_text(json.dumps(report, indent=2), encoding="utf-8")


if __name__ == "__main__":
    main()
