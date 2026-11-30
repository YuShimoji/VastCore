"""Prepare the editor-only Alpine River review's matte and shared-gravel meshes.

    python scripts/blender/prepare_alpine_river.py matte <rendered PNG> <pack folder>
    blender -b --python scripts/blender/prepare_alpine_river.py -- pebbles <NAT cluster folder> <pack folder>
"""
import argparse
from pathlib import Path
import sys


def prepare_matte(source, output):
    from PIL import Image

    with Image.open(source) as matte:
        # The scene maps the complete matte to a 16:9 plane; this is texel storage only.
        matte.convert("RGB").resize((2048, 1024), Image.Resampling.LANCZOS).save(
            output / "AlpineDistantValley_Color.png", optimize=True
        )


def prepare_pebbles(source, output):
    import bpy

    variants = {
        "trail_gravel_patch": "TrailGravel",
        "sparse_angular_gravel": "AngularGravel",
        "wash_sorted_cobbles": "RiverCobble",
    }
    for variant, label in variants.items():
        bpy.ops.wm.read_factory_settings(use_empty=True)
        path = source / f"nat_pebble_cluster__{variant}_lod0.fbx"
        bpy.ops.import_scene.fbx(filepath=str(path))
        bpy.ops.object.select_all(action="DESELECT")
        stones = [obj for obj in bpy.context.scene.objects if obj.type == "MESH"]
        if not stones:
            raise ValueError(f"No gravel geometry in {path}")
        for stone in stones:
            world = stone.matrix_world.copy()
            stone.parent = None
            stone.matrix_world = world
            stone.select_set(True)
        bpy.context.view_layer.objects.active = stones[0]
        bpy.ops.object.transform_apply(location=True, rotation=True, scale=True)
        bpy.ops.object.join()
        joined = bpy.context.object
        joined.name = label
        joined.data.materials.clear()
        bpy.ops.export_scene.fbx(
            filepath=str(output / (label + ".fbx")),
            use_selection=True, object_types={"MESH"}, add_leaf_bones=False,
            axis_forward="-Z", axis_up="Y", bake_space_transform=True, path_mode="STRIP",
        )


def main(argv):
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("part", choices=("matte", "pebbles"))
    parser.add_argument("source", type=Path)
    parser.add_argument("output", type=Path)
    args = parser.parse_args(argv)
    args.output.mkdir(parents=True, exist_ok=True)
    if args.part == "matte":
        prepare_matte(args.source, args.output)
    else:
        prepare_pebbles(args.source, args.output)


if __name__ == "__main__":
    raw = sys.argv
    main(raw[raw.index("--") + 1:] if "--" in raw else raw[1:])
