"""Build the sea cove's limestone parts in Blender: cliff modules, a cave module, two sea stacks and an arch.

Each part is a voxel-remeshed solid displaced along its normals by the same rock field: beds of uneven
thickness that step in and out, a notch along every bedding plane, vertical joints from stretched Voronoi
cells (each block protrudes by its own amount, with a cleft between blocks), and broad erosion noise.
Vertex colour R marks the joint clefts and G the bedding notches, so the cove shader can darken and dampen
them. Each part exports as one FBX; the cove bakes them into its own meshes, so the import keeps them readable.

    python scripts/blender/build_sea_cove_rocks.py [--out-dir Assets/Resources/RegionMap3D/SeaCove] [--preview-dir DIR]

Axes in Blender: +X along the coast, -Y toward the sea (the face), +Z up; z = 0 is the beach or sea level.
"""
import argparse
from pathlib import Path
import subprocess
import sys

DEFAULT_BLENDER = Path(r"C:\Program Files\Blender Foundation\Blender 5.2\blender.exe")


def _blender_worker(out_dir: Path, preview_dir: str) -> None:
    import bpy
    import math
    import numpy as np
    from mathutils import Vector, noise

    out_dir.mkdir(parents=True, exist_ok=True)

    def h(*values):
        x = 2166136261
        for a in values:
            x = ((x ^ (int(a) & 0xFFFFFFFF)) * 16777619) & 0xFFFFFFFF
        x ^= x >> 15
        x = (x * 2246822519) & 0xFFFFFFFF
        x ^= x >> 13
        return x / 4294967296.0

    def smooth(a, b, t):
        t = min(1.0, max(0.0, (t - a) / (b - a)))
        return t * t * (3.0 - 2.0 * t)

    def reset():
        bpy.ops.wm.read_factory_settings(use_empty=True)

    def active(o):
        bpy.context.view_layer.objects.active = o
        o.select_set(True)

    def apply(o, modifier):
        active(o)
        bpy.ops.object.modifier_apply(modifier=modifier.name)

    def box(size, loc):
        bpy.ops.mesh.primitive_cube_add(size=1.0, location=loc)
        o = bpy.context.active_object
        o.scale = size
        # Bake the placement in: the rock field and the face trims below work in part space.
        bpy.ops.object.transform_apply(location=True, scale=True)
        return o

    def ellipsoid(radii, loc):
        bpy.ops.mesh.primitive_uv_sphere_add(segments=64, ring_count=32, radius=1.0, location=loc)
        o = bpy.context.active_object
        o.scale = radii
        bpy.ops.object.transform_apply(location=True, scale=True)
        return o

    def cylinder(radius, z0, z1, taper, lean=0.0):
        bpy.ops.mesh.primitive_cylinder_add(vertices=72, radius=radius, depth=z1 - z0, location=(0, 0, (z0 + z1) * .5))
        o = bpy.context.active_object
        bpy.ops.object.transform_apply(location=True)
        bpy.ops.object.mode_set(mode='EDIT')
        bpy.ops.mesh.subdivide(number_cuts=12)
        bpy.ops.object.mode_set(mode='OBJECT')
        for v in o.data.vertices:
            t = (v.co.z - z0) / (z1 - z0)
            a = math.atan2(v.co.y, v.co.x)
            s = (1.0 - taper * t) * (1.0 + .22 * noise.noise(Vector((math.cos(a) * 1.4, math.sin(a) * 1.4, v.co.z * .035 + taper * 9.0))))
            v.co.x = v.co.x * s + lean * t
            v.co.y *= s
        return o

    def cut(target, cutter):
        m = target.modifiers.new("cut", 'BOOLEAN')
        m.operation = 'DIFFERENCE'
        try:
            m.solver = 'EXACT'
        except TypeError:
            pass
        m.object = cutter
        apply(target, m)
        bpy.data.objects.remove(cutter, do_unlink=True)

    def remesh(o, voxel):
        m = o.modifiers.new("remesh", 'REMESH')
        m.mode = 'VOXEL'
        m.voxel_size = voxel
        m.adaptivity = 0.0
        apply(o, m)

    class Rock:
        def __init__(self, seed, bed=2.5, bed_step=1.3, notch=.9, joint_x=.11, joint_z=.032,
                     crack=1.6, cell_step=2.4, erosion=2.2, fine=.22):
            self.seed, self.bed, self.bed_step, self.notch = seed, bed, bed_step, notch
            self.joint_x, self.joint_z, self.crack, self.cell_step = joint_x, joint_z, crack, cell_step
            self.erosion, self.fine = erosion, fine
            # Bedding planes at uneven spacing: thin flaggy beds between thick massive ones. Only some
            # planes are weathered into a notch, and neighbouring beds often share a face.
            self.planes = []
            z, k = -8.0, 0
            while z < 48.0:
                thick = bed * (.35 + 1.5 * h(k, seed, 3) ** 1.6)
                z += thick
                self.planes.append((z, notch * (h(k, seed, 5) > .45) * (.4 + .6 * h(k, seed, 6))))
                k += 1
            self.step = [(h(i // 2 if h(i, seed, 8) > .5 else i, seed, 9) - .5) * bed_step
                         for i in range(len(self.planes) + 1)]

    def field(p, r):
        s = r.seed * 17.31
        # Beds dip and warp slightly; each bed steps in or out as a whole, and some planes carry a notch.
        z = p.z + 1.6 * noise.noise(Vector((p.x * .021 + s, p.y * .021 - s, 3.1)))
        i = 0
        while i < len(r.planes) - 1 and r.planes[i][0] < z:
            i += 1
        below = r.planes[i - 1] if i > 0 else (z - 99.0, 0.0)
        above = r.planes[i]
        d = r.step[i]
        groove = max(below[1] * (1.0 - smooth(0.0, .32, z - below[0])),
                     above[1] * (1.0 - smooth(0.0, .32, above[0] - z)))
        d -= groove
        groove = min(1.0, groove / max(r.notch, 1e-3))
        # Vertical joints: Voronoi cells stretched upright. Each block protrudes by its own amount.
        q = Vector((p.x * r.joint_x + s, p.y * r.joint_x - s, p.z * r.joint_z * .5))
        dist, points = noise.voronoi(q, distance_metric='DISTANCE', exponent=2.5)
        edge = dist[1] - dist[0]
        c = points[0]
        d += (h(round(c.x * 97), round(c.y * 97), round(c.z * 97), r.seed) - .5) * r.cell_step
        cleft = (1.0 - smooth(0.0, .07, edge)) * (.3 + .7 * h(round(c.x * 31), round(c.z * 31), r.seed + 7))
        d -= r.crack * cleft
        # Broad weathering and fine roughness.
        d += r.erosion * noise.fractal(Vector((p.x * .042 + s, p.y * .042, p.z * .055)), .8, 2.0, 3)
        d += r.fine * noise.fractal(Vector((p.x * .55, p.y * .55 + s, p.z * .55)), .6, 2.0, 3)
        return d, cleft, groove

    def displace(o, r, weight, extra=None):
        me = o.data
        n = len(me.vertices)
        co = np.empty(n * 3)
        nor = np.empty(n * 3)
        me.vertices.foreach_get('co', co)
        me.vertices.foreach_get('normal', nor)
        co = co.reshape(n, 3)
        nor = nor.reshape(n, 3)
        out = co.copy()
        cleft = np.zeros(n)
        groove = np.zeros(n)
        for i in range(n):
            p = Vector(co[i])
            nv = Vector(nor[i])
            d, c, g = field(p, r)
            w = weight(p, nv)
            d *= w
            if extra:
                d += extra(p, nv)
            out[i] = co[i] + nor[i] * d
            cleft[i] = c * w
            groove[i] = g * w
        me.vertices.foreach_set('co', out.ravel())
        me.update()
        loops = np.empty(len(me.loops), dtype=np.int32)
        me.loops.foreach_get('vertex_index', loops)
        colours = np.zeros((len(me.loops), 4))
        colours[:, 0] = cleft[loops]
        colours[:, 1] = groove[loops]
        colours[:, 3] = 1.0
        attr = me.color_attributes.new('Col', 'FLOAT_COLOR', 'CORNER')
        attr.data.foreach_set('color', colours.ravel())

    def drop_faces(o, test):
        import bmesh
        bm = bmesh.new()
        bm.from_mesh(o.data)
        bm.normal_update()
        doomed = [f for f in bm.faces if test(f.calc_center_median(), f.normal)]
        bmesh.ops.delete(bm, geom=doomed, context='FACES')
        bm.to_mesh(o.data)
        bm.free()
        o.data.update()

    def export(o, name, view=(-.55, -1.6, .35)):
        bpy.ops.object.select_all(action='DESELECT')
        active(o)
        bpy.ops.object.shade_smooth()
        bpy.ops.object.transform_apply(location=True, rotation=True, scale=True)  # vertices in part space
        o.name = name
        o.data.name = name

        bpy.ops.export_scene.fbx(
            filepath=str(out_dir / f"{name}.fbx"), use_selection=True, object_types={"MESH"},
            apply_unit_scale=True, apply_scale_options="FBX_SCALE_UNITS", bake_space_transform=True,
            axis_forward="-Z", axis_up="Y", mesh_smooth_type="FACE", use_mesh_modifiers=True,
            colors_type='LINEAR', add_leaf_bones=False, bake_anim=False, path_mode="STRIP", embed_textures=False)
        print(f"[cove-rocks] {name}: {sum(len(p.vertices) - 2 for p in o.data.polygons)} triangles")
        if preview_dir:
            preview(o, name, view)

    def preview(o, name, view=(-.55, -1.6, .35)):
        scene = bpy.context.scene
        scene.render.engine = 'BLENDER_WORKBENCH'
        scene.display.shading.light = 'STUDIO'
        scene.display.shading.color_type = 'SINGLE'
        scene.display.shading.single_color = (.78, .74, .66)
        scene.display.shading.show_cavity = True
        scene.display.shading.show_shadows = True
        scene.render.resolution_x, scene.render.resolution_y = 900, 640
        lo = Vector(min(v[i] for v in o.bound_box) for i in range(3))
        hi = Vector(max(v[i] for v in o.bound_box) for i in range(3))
        centre = (lo + hi) * .5
        radius = (hi - lo).length * .5
        cam = bpy.data.objects.new("PreviewCam", bpy.data.cameras.new("PreviewCam"))
        scene.collection.objects.link(cam)
        scene.camera = cam
        cam.location = centre + Vector((-.55, -1.6, .35)).normalized() * radius * 3.3
        cam.rotation_euler = (centre - cam.location).to_track_quat('-Z', 'Y').to_euler()
        Path(preview_dir).mkdir(parents=True, exist_ok=True)
        scene.render.filepath = str(Path(preview_dir) / f"{name}.png")
        bpy.ops.render.render(write_still=True)
        bpy.data.objects.remove(cam, do_unlink=True)

    def face_weight(p, nv):
        # Full relief on the seaward face, less on the hidden sides, little on the top.
        front = smooth(.15, .8, -nv.y)
        top = smooth(.55, .9, nv.z)
        return (.35 + .65 * front) * (1.0 - .7 * top)

    def cliff_extra(p, nv):
        front = smooth(.15, .8, -nv.y)
        d = 3.4 * front * noise.noise(Vector((p.x * .045 + 4.0, 0.0, p.z * .024)))  # buttresses and bays
        d -= 1.6 * front * (1.0 - smooth(.4, 2.8, p.z))  # wave-cut notch at the foot
        d -= 1.8 * smooth(26.5, 31.0, p.z) * front  # rounded lip under the turf
        d += 2.4 * smooth(.5, .85, nv.z) * noise.noise(Vector((p.x * .05, p.y * .05, 7.7)))  # uneven clifftop
        return d

    def cliff_module(name, seed, bed):
        reset()
        o = box((26.0, 12.0, 34.0), (0.0, 6.0, 14.0))
        remesh(o, .3)
        displace(o, Rock(seed, bed=bed), face_weight, cliff_extra)
        drop_faces(o, lambda c, n: n.y > .6 or c.z < -2.7)
        export(o, name)

    def cave_module(name, seed):
        reset()
        o = box((26.0, 12.0, 34.0), (0.0, 6.0, 14.0))
        cut(o, ellipsoid((6.3, 9.0, 8.4), (0.0, 2.2, .8)))
        remesh(o, .3)
        displace(o, Rock(seed, bed=2.4), face_weight, cliff_extra)
        drop_faces(o, lambda c, n: (n.y > .6 and c.y > 10.0) or c.z < -2.7)
        export(o, name)

    def stack(name, seed, radius, height, taper, lean):
        reset()
        o = cylinder(radius, -3.0, height, taper, lean)
        remesh(o, .3)

        def weight(p, nv):
            return 1.0 - .75 * smooth(.6, .92, nv.z)

        def extra(p, nv):
            d = -1.7 * (1.0 - smooth(.3, 3.2, p.z)) * (1.0 - smooth(.3, .8, abs(nv.z)))  # notch at the waterline
            d += 1.2 * (1.0 - smooth(.6, .92, nv.z)) * noise.noise(Vector((p.x * .08, p.y * .08, p.z * .02 + seed)))
            return d

        displace(o, Rock(seed, bed=2.2, cell_step=2.0, erosion=1.6), weight, extra)
        drop_faces(o, lambda c, n: c.z < -2.7)
        export(o, name)

    def arch(name, seed):
        reset()
        o = box((10.0, 40.0, 29.0), (0.0, -18.0, 11.5))
        for v in o.data.vertices:
            t = smooth(8.0, 26.0, v.co.z)
            v.co.x *= 1.0 - .3 * t
        cut(o, ellipsoid((12.0, 12.5, 14.0), (0.0, -18.5, 1.0)))
        remesh(o, .3)

        def extra(p, nv):
            return -1.2 * (1.0 - smooth(.3, 2.6, p.z)) * (1.0 - smooth(.3, .8, abs(nv.z)))

        displace(o, Rock(seed, bed=2.3, cell_step=1.8), lambda p, nv: 1.0 - .7 * smooth(.6, .92, nv.z), extra)
        drop_faces(o, lambda c, n: c.z < -2.7 or (n.y > .6 and c.y > 1.5))
        export(o, name, view=(-1.6, -.5, .3))

    cliff_module("CoveCliffA", 11, 2.5)
    cliff_module("CoveCliffB", 23, 2.9)
    cliff_module("CoveCliffC", 37, 2.1)
    cave_module("CoveCliffCave", 41)
    stack("CoveStackBroad", 53, 12.0, 20.0, .14, 0.0)
    stack("CoveStackTall", 67, 7.2, 28.0, .5, 1.2)
    arch("CoveArch", 79)


def main():
    if "--" in sys.argv:
        args = sys.argv[sys.argv.index("--") + 1:]
        _blender_worker(Path(args[0]), args[1] if len(args) > 1 else "")
        return

    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--out-dir", type=Path, default=Path("Assets/Resources/RegionMap3D/SeaCove"))
    parser.add_argument("--preview-dir", type=Path, default=None)
    parser.add_argument("--blender", type=Path, default=DEFAULT_BLENDER)
    args = parser.parse_args()
    cmd = [
        str(args.blender), "-b", "-Y", "--factory-startup", "-t", "8",
        "--python-exit-code", "2", "--python", str(Path(__file__).resolve()),
        "--", str(args.out_dir.resolve()), str(args.preview_dir.resolve()) if args.preview_dir else "",
    ]
    subprocess.run(cmd, check=True)


if __name__ == "__main__":
    main()
