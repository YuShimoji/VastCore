"""Convert the pinned tevy hatchback GLBs into three static VastCore LODs.

blender -b --factory-startup --python-exit-code 1 -P scripts/blender/convert_parked_hatchback.py -- SOURCE_DIR REPO_ROOT
"""

import hashlib
import json
import math
from pathlib import Path
import struct
import sys
from tempfile import TemporaryDirectory
import time
import zlib

import bpy
from mathutils import Matrix, Vector


SOURCE_HASHES = {
    1: "51816627382232b5d7f0582e2aaff6c5f63c482bd6c859e05022fa129ebdfce0",
    2: "a313acc6600f7b0085875695ee477c39bbf8fa78c9c2d5127759a5ffc3252600",
}
PAINT_COLORS = ((0.42, 0.018, 0.016), (0.61, 0.62, 0.60), (0.10, 0.16, 0.22), (0.12, 0.13, 0.14))
COLUMNS, ROWS, TILE = 8, 4, 16
MODEL = "parked_hatchback"


def importable_glb(path, digest, output):
    data = path.read_bytes()
    if hashlib.sha256(data).hexdigest() != digest:
        raise ValueError(f"Unexpected SHA-256 for {path.name}")
    json_end = 20 + struct.unpack_from("<I", data, 12)[0]
    document = json.loads(data[20:json_end])
    # The source KTX2 maps contain body AO and tire tread normals. The static game
    # LODs instead share a material palette; keep the compressed mesh buffers intact.
    document.pop("images", None)
    document.pop("textures", None)
    document.pop("samplers", None)
    for key in ("extensionsUsed", "extensionsRequired"):
        if "KHR_texture_basisu" in document.get(key, []):
            document[key].remove("KHR_texture_basisu")
    for material in document["materials"]:
        material.pop("normalTexture", None)
        material.pop("occlusionTexture", None)
    encoded = json.dumps(document, separators=(",", ":")).encode()
    encoded += b" " * (-len(encoded) % 4)
    binary = data[json_end:]
    output.write_bytes(struct.pack("<4sIIII", b"glTF", 2, 20 + len(encoded) + len(binary), len(encoded), 0x4E4F534A)
                       + encoded + binary)
    return document["materials"]


def slot_name(name):
    return name.split(".")[0].removesuffix("_body")


def srgb(linear):
    return 12.92 * linear if linear <= 0.0031308 else 1.055 * linear ** (1 / 2.4) - 0.055


def write_png(path, width, height, pixel):
    def chunk(kind, data):
        return struct.pack(">I", len(data)) + kind + data + struct.pack(">I", zlib.crc32(kind + data))

    scanlines = b"".join(b"\0" + b"".join(pixel(x // TILE, y // TILE) for x in range(width))
                         for y in reversed(range(height)))
    path.write_bytes(b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", struct.pack(">IIBBBBB", width, height, 8, 6, 0, 0, 0))
                     + chunk(b"IDAT", zlib.compress(scanlines)) + chunk(b"IEND", b""))


def palette_textures(materials, folder):
    names = list(materials)

    def swatch(x, y):
        index = x + COLUMNS * (y % ROWS)
        return names[index] if index < len(names) else ""

    def color(x, y):
        name = swatch(x, y)
        rgba = materials.get(name, {}).get("baseColorFactor", (0, 0, 0, 1))
        rgb = PAINT_COLORS[y // ROWS] if name == "paint" else rgba[:3]
        return bytes(round(255 * c) for c in (*map(srgb, rgb), 1))

    def metallic(x, y):
        material = materials.get(swatch(x, y), {})
        return bytes((round(255 * material.get("metallicFactor", 0)), 0, 0,
                      round(255 * (1 - material.get("roughnessFactor", 1)))))

    size = COLUMNS * TILE, ROWS * TILE * len(PAINT_COLORS)
    write_png(folder / f"{MODEL}_Color.png", *size, color)
    write_png(folder / f"{MODEL}_Metallic.png", *size, metallic)


def build_lod(path, index, slots, origin, output):
    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.context.scene.unit_settings.system = "METRIC"
    bpy.ops.import_scene.gltf(filepath=str(path))
    parts = [obj for obj in bpy.context.scene.objects if obj.type == "MESH"
             and not obj.name.startswith(("interior", "steering_wheel", "caliper"))]
    if not parts:
        raise ValueError(f"No exterior geometry in {path.name}")
    bpy.ops.object.select_all(action="DESELECT")
    for part in parts:
        world = part.matrix_world.copy()
        part.parent = None
        part.matrix_world = world
        part.data = part.data.copy()
        part.select_set(True)
        bpy.context.view_layer.objects.active = part
        if (index == 0 and part.name.startswith("wheel_")) or (index == 2 and len(part.data.polygons) >= 100):
            decimate = part.modifiers.new("Simplification", "DECIMATE")
            decimate.ratio = 0.9 if index == 0 else 0.33
            bpy.ops.object.modifier_apply(modifier=decimate.name)
        mesh = part.data
        uv = mesh.uv_layers.new(name="Palette", do_init=False)
        mesh.uv_layers.active = uv
        for layer in list(mesh.uv_layers):
            if layer != uv:
                mesh.uv_layers.remove(layer)
        for face in mesh.polygons:
            name = slot_name(mesh.materials[face.material_index].name)
            slot = slots[name]
            u = (slot % COLUMNS + 0.5) / COLUMNS
            v = (slot // COLUMNS + 0.5) / (ROWS * len(PAINT_COLORS))
            for loop in face.loop_indices:
                uv.uv[loop].vector = (u, v)
    bpy.ops.object.transform_apply(location=True, rotation=True, scale=True)
    bpy.ops.object.join()
    joined = bpy.context.object
    joined.name = f"{MODEL}_lod{index}"
    joined.data.name = joined.name
    points = [vert.co for vert in joined.data.vertices]
    lo = Vector(tuple(min(p[i] for p in points) for i in range(3)))
    hi = Vector(tuple(max(p[i] for p in points) for i in range(3)))
    if origin is None:
        origin = Vector(((lo.x + hi.x) * 0.5, (lo.y + hi.y) * 0.5, lo.z))
    for vert in joined.data.vertices:
        vert.co -= origin
    # Unity imports the FBX with one handedness flip. Turn the car so that +Z
    # in Unity points towards the headlights and matches the placement axis.
    joined.data.transform(Matrix.Rotation(math.pi, 4, "Z"))
    joined.data.materials.clear()
    joined.data.materials.append(bpy.data.materials.new("hatchback_palette"))
    for face in joined.data.polygons:
        face.material_index = 0
    joined.data.calc_loop_triangles()
    stats = {"lod": index, "triangles": len(joined.data.loop_triangles), "sizeXYZ": list(hi - lo),
             "originToMinimumZ": round(lo.z - origin.z, 5)}
    bpy.ops.export_scene.fbx(filepath=str(output / f"{joined.name}.fbx"), use_selection=True,
                             apply_scale_options="FBX_SCALE_UNITS", axis_forward="-Z", axis_up="Y",
                             bake_space_transform=True, object_types={"MESH"}, mesh_smooth_type="FACE", path_mode="STRIP")
    return origin, stats


def main():
    started = time.perf_counter()
    source, repo = map(Path, sys.argv[sys.argv.index("--") + 1:])
    models = repo / "Assets/Art/Models/SET" / "set_parked_hatchback"
    textures = repo / "Assets/Art/Textures/SET" / MODEL
    models.mkdir(parents=True, exist_ok=True)
    textures.mkdir(parents=True, exist_ok=True)
    with TemporaryDirectory(prefix="hatchback-import-", dir=source) as work:
        inputs = {}
        materials = {}
        for index, digest in SOURCE_HASHES.items():
            path = Path(work) / f"hatchback-lod{index}.glb"
            for material in importable_glb(source / f"tevy-hatchback-v1-lod{index}.glb", digest, path):
                materials.setdefault(slot_name(material["name"]), material.get("pbrMetallicRoughness", {}))
            inputs[index] = path
        materials["glass"] = {"baseColorFactor": (0.026, 0.040, 0.053, 1), "metallicFactor": 0.12,
                              "roughnessFactor": 0.16}
        if len(materials) > COLUMNS * ROWS:
            raise ValueError("Material palette is full")
        palette_textures(materials, textures)
        slots = {name: index for index, name in enumerate(materials)}
        origin = None
        for index, source_lod in enumerate((1, 2, 2)):
            origin, stats = build_lod(inputs[source_lod], index, slots, origin, models)
            print("HATCHBACK_LOD", json.dumps(stats), flush=True)
    print(f"HATCHBACK_CONVERSION_SECONDS {time.perf_counter() - started:.3f}", flush=True)


if __name__ == "__main__":
    main()
