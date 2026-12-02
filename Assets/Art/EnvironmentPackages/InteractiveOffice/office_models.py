"""Model the fittings at their installed dimensions in Unity metres."""

import math

import bpy


INK = "InkAluminium"
STEEL = "SinkSteel"
DOOR = "CabinetEnamel"
WHITE = "FridgeWhite"
WORKTOP = "CounterLaminate"
LOCKER = "Slate blue"
DARK = "Charcoal"
PULL = "Brushed brass"
METAL = "Galvanized metal"
PAPER = "Porcelain"
CASE = "Safety amber"
WORKROOM_LUMINAIRE = (-7.1, -4.6)

# Imported model variants each render in the existing hinged/sliding item's local frame.
MOVING_MATERIALS = {
    "OfficeLockerLeaf": (LOCKER, DARK, PULL, METAL, PAPER),
    "OfficeFileDrawer": (LOCKER, DARK, PULL, METAL, PAPER, "Textile olive"),
    "OfficeStationeryCase": (CASE, "Rubber", DARK, METAL),
}


def rounded_rectangle(width, height, radius):
    """Make a counterclockwise rounded profile in two dimensions."""
    points = []
    for sx, sy, start in ((1, 1, 0), (-1, 1, 90), (-1, -1, 180), (1, -1, 270)):
        for step in range(5):
            a = math.radians(start + step * 22.5)
            points.append((sx * (width / 2 - radius) + radius * math.cos(a),
                           sy * (height / 2 - radius) + radius * math.sin(a)))
    return points


def loft(mesh, rings, material, *, caps=(False, False), smooth=False):
    """Join profiles in winding order, leaving only requested ends open."""
    indices = [[mesh.vertex(point) for point in ring] for ring in rings]
    for lower, upper in zip(indices, indices[1:]):
        for i, j in zip(range(len(lower)), list(range(1, len(lower))) + [0]):
            mesh.face((lower[i], lower[j], upper[j], upper[i]), material, shaded=smooth)
    if caps[0]:
        mesh.face(tuple(reversed(indices[0])), material)
    if caps[1]:
        mesh.face(tuple(indices[-1]), material)


def panel(mesh, center, size, radius, material, *, facing="up", rim=0.003):
    """A rounded panel with chamfered edges, formed in XZ or XY."""
    x, y, z = center
    width, height, depth = size
    rim = min(rim, depth / 3, radius / 2)
    rings = []
    for h, inset in ((-depth / 2, rim), (-depth / 2 + rim, 0),
                     (depth / 2 - rim, 0), (depth / 2, rim)):
        outline = rounded_rectangle(width - inset * 2, height - inset * 2, radius - inset)
        if facing == "up":
            rings.append([(x + u, y + h, z - v) for u, v in outline])
        else:
            rings.append([(x + u, y + v, z + h) for u, v in outline])
    loft(mesh, rings, material, caps=(True, True))


def bar(box, mesh, x, y, z, w, h, d, material):
    box(mesh, (x, y, z), (w, h, d), material)


def metal_pull(g, mesh, x, y, z, span, material, *, direction=1, vertical=False):
    """Form the air gap behind a stand-off pull, with rounded bends."""
    profile = [(-span / 2, 0), (-span / 2, 0.017), (-span / 2 + 0.009, 0.026),
               (span / 2 - 0.009, 0.026), (span / 2, 0.017), (span / 2, 0)]
    points = [(x, y + u, z + direction * v) if vertical else (x + u, y, z + direction * v)
              for u, v in profile]
    g.tube(mesh, points, 0.008, 10, material, (True, True))


def paper_stack(box, mesh, x, y, z, width, depth, cover, *, closed=True):
    bar(box, mesh, x, y + 0.003, z, width, 0.006, depth, cover)
    bar(box, mesh, x, y + 0.011, z, width - 0.010, 0.012, depth - 0.009, PAPER)
    if closed:
        bar(box, mesh, x, y + 0.020, z, width, 0.006, depth, cover)
        bar(box, mesh, x - width / 2 + 0.008, y + 0.012, z, 0.016, 0.023, depth, cover)


def locker_leaf(g, box):
    leaf = g.Mesh()
    # Folded opening flange and a steel skin with genuine gaps behind the vent eyebrows.
    for x in (0.011, 0.605):
        bar(box, leaf, x, 0.906, -0.005, 0.022, 1.806, 0.034, LOCKER)
    for y in (0.012, 1.800):
        bar(box, leaf, 0.308, y, -0.005, 0.590, 0.024, 0.034, LOCKER)
    for center, height in ((0.719, 1.396), (1.544, 0.046), (1.730, 0.126)):
        panel(leaf, (0.308, center, 0.010), (0.600, height, 0.021), 0.010, LOCKER, facing="front")
    for center in (1.470, 1.618):
        # The centre slots run above the louvre, with backing only at panel edges.
        for x in (0.095, 0.521):
            bar(box, leaf, x, center + 0.001, 0.012, 0.172, 0.104, 0.021, LOCKER)
        for i in range(3):
            y = center + (i - 1) * 0.032
            section = [(y - 0.012, 0.009), (y - 0.004, 0.028), (y + 0.007, 0.027),
                       (y + 0.014, 0.018), (y + 0.010, 0.003)]
            loft(leaf, [[(x, py, pz) for py, pz in section] for x in (0.181, 0.435)],
                 LOCKER, caps=(True, True))
    for y in (0.32, 1.38):
        g.tube(leaf, [(0.025, y - 0.042, -0.023), (0.025, y + 0.042, -0.023)],
               0.009, 10, METAL, (True, True))
    panel(leaf, (0.5, 0.923, 0.026), (0.067, 0.192, 0.013), 0.012, DARK, facing="front")
    metal_pull(g, leaf, 0.500, 0.947, 0.035, 0.109, PULL, vertical=True)
    g.tube(leaf, [(0.500, 0.854, 0.034), (0.500, 0.854, 0.043)], 0.013, 12, METAL, (True, True))
    panel(leaf, (0.308, 1.728, 0.025), (0.130, 0.034, 0.009), 0.004, DARK, facing="front")
    bar(box, leaf, 0.308, 1.728, 0.030, 0.111, 0.022, 0.004, PAPER)
    return leaf


def drawer_pull(g, box, mesh, x, y, z):
    panel(mesh, (x, y, z), (0.185, 0.057, 0.009), 0.012, DARK, facing="front")
    metal_pull(g, mesh, x, y, z + 0.006, 0.145, PULL)
    bar(box, mesh, x + 0.16, y + 0.006, z, 0.052, 0.025, 0.008, DARK)
    bar(box, mesh, x + 0.16, y + 0.006, z + 0.005, 0.042, 0.014, 0.004, PAPER)


def file_drawer(g, box):
    mesh = g.Mesh()
    panel(mesh, (0, 0.009, 0.284), (0.520, 0.220, 0.041), 0.008, LOCKER, facing="front")
    drawer_pull(g, box, mesh, 0, 0.026, 0.308)
    panel(mesh, (0, -0.087, 0.06), (0.51, 0.48, 0.030), 0.011, METAL)
    for x in (-0.247, 0.247):
        bar(box, mesh, x, -0.036, 0.06, 0.022, 0.105, 0.469, METAL)
        bar(box, mesh, x, -0.003, 0.06, 0.025, 0.016, 0.440, DARK)
    bar(box, mesh, 0, -0.035, -0.169, 0.47, 0.105, 0.022, METAL)
    bar(box, mesh, 0.057, -0.046, 0.07, 0.013, 0.054, 0.384, METAL)
    paper_stack(box, mesh, 0.147, -0.070, 0.093, 0.138, 0.228, "Textile olive")
    return mesh


def stationery_case(g, box):
    mesh = g.Mesh()
    panel(mesh, (0, 0.025, 0), (0.200, 0.104, 0.050), 0.024, CASE, rim=0.008)
    panel(mesh, (0, 0.033, 0), (0.200, 0.104, 0.014), 0.024, "Rubber")
    g.tube(mesh, [(-0.083, 0.043, 0.035), (-0.069, 0.051, 0.044),
                  (0.070, 0.051, 0.044), (0.086, 0.041, 0.034)],
           0.0028, 8, DARK, (True, True))
    panel(mesh, (0.063, 0.053, 0.040), (0.025, 0.008, 0.004), 0.003, METAL)
    return mesh


def moving_models(g, box, output):
    for model, make in (("OfficeLockerLeaf", locker_leaf), ("OfficeFileDrawer", file_drawer),
                        ("OfficeStationeryCase", stationery_case)):
        mesh = make(g, box)
        assert set(mesh.surfaces) == set(MOVING_MATERIALS[model]), model
        mesh.export(output, model)


def locker_stock(g, box, mesh):
    """Set dressing stays on the carcass and cannot be selected or carried."""
    for x in (-0.67, 0, 0.67):
        g.tube(mesh, [(x - 0.30, 1.745, -0.105), (x + 0.30, 1.745, -0.105)],
               0.013, 12, METAL, (True, True))
    for color, y, size in [("TowelIvory", 0.909, (0.32, 0.25, 0.057)),
                           ("TowelMuted", 0.961, (0.30, 0.23, 0.047))]:
        panel(mesh, (0.031, y, 0.055), size, 0.023, color, rim=0.009)
        bar(box, mesh, 0.091, y + size[2] / 2 + 0.0005, 0.055, 0.022, 0.003, size[1] - 0.026, "TowelIvory")
    # The centre locker carries a soft zip bag below the shelf.
    panel(mesh, (-0.031, 0.21, 0.014), (0.435, 0.31, 0.208), 0.071, "TowelMuted", rim=0.018)
    g.tube(mesh, [(-0.17, 0.305, 0.048), (0.15, 0.305, 0.048)], 0.004, 8, INK, (True, True))
    for x in (-0.15, 0.10):
        g.tube(mesh, [(x, 0.30, -0.045), (x, 0.35, -0.025), (x, 0.35, 0.055), (x, 0.30, 0.081)],
               0.009, 8, INK, (True, True))
    # Hanging metal hook and triangular coat hanger.
    g.tube(mesh, [(0.005, 1.728, -0.105), (0.005, 1.763, -0.103),
                  (0.005, 1.779, -0.080), (0.005, 1.750, -0.058),
                  (0.005, 1.686, -0.058)],
           0.005, 8, METAL, (True, True))
    g.tube(mesh, [(0.005, 1.686, -0.058), (-0.204, 1.602, -0.058),
                  (-0.197, 1.584, -0.058), (0.209, 1.584, -0.058),
                  (0.214, 1.603, -0.058), (0.005, 1.686, -0.058)],
           0.007, 8, "OakLaminate", (True, True))
    for x in (-0.86, -0.63):
        panel(mesh, (x, 0.148, 0.075), (0.143, 0.255, 0.077), 0.047, INK, rim=0.011)
        panel(mesh, (x, 0.112, 0.075), (0.152, 0.267, 0.028), 0.047, "TowelMuted")
    panel(mesh, (0.67, 1.012, -0.046), (0.28, 0.24, 0.174), 0.026, CASE, rim=0.013)
    bar(box, mesh, 0.67, 1.036, 0.074, 0.248, 0.009, 0.010, INK)
    for x in (0.59, 0.75):
        bar(box, mesh, x, 1.03, 0.08, 0.026, 0.044, 0.014, STEEL)


def fixed_storage(g, box, mesh):
    stock = g.Mesh()
    locker_stock(g, box, stock)
    start = len(mesh.points)
    mesh.points.extend((-x - 8.15, y, 5.85 - z) for x, y, z in stock.points)
    for face, material, uv, smooth in zip(stock.faces, stock.surfaces, stock.texcoords, stock.shaded):
        mesh.face(tuple(start + i for i in face), material, uv, smooth)
    for x in (-8.807, -7.493):
        panel(mesh, (x, 0.050, 5.850), (0.059, 0.584, 0.090), 0.013, INK)
    for x in (-8.82, -8.15, -7.48):
        bar(box, mesh, x, 1.960, 5.85, 0.656, 0.024, 0.638, "LockerEnamel")
    panel(mesh, (-8.25, 0.812, -3.48), (0.60, 0.61, 0.035), 0.011, "LockerEnamel")
    for y in (0.17, 0.415):
        panel(mesh, (-8.25, y, -3.204), (0.520, 0.232, 0.045), 0.009, "LockerEnamel", facing="front")
        drawer_pull(g, box, mesh, -8.25, y + 0.008, -3.180)
    for x in (-8.45, -8.05):
        for z in (-3.68, -3.29):
            panel(mesh, (x, 0.026, z), (0.069, 0.081, 0.050), 0.011, INK)


def sink_counter(g, box, mesh):
    cx, cz, top = 0.11, 6.455, 0.950
    # Both the stone and steel surface have an opening. The bowl slopes to a distinct drain.
    rim_outer, rim_inner = (0.571, 0.498), (0.500, 0.424)
    cutout = rounded_rectangle(*rim_outer, 0.041)
    outer_counter = [(-1.00 + x, top, 6.40 - z) for x, z in rounded_rectangle(3.22, 0.96, 0.016)]
    opening = [(cx + x, top, cz - z) for x, z in cutout]
    # Split the counter around the opening so a wide, offset hole cannot overlap the slab.
    for i in range(len(opening)):
        j = (i + 1) % len(opening)
        g.quad(mesh, (opening[i], opening[j], outer_counter[j], outer_counter[i]), WORKTOP, (0, 1, 0))
    loft(mesh, [[(x, top - 0.049, z) for x, _, z in outer_counter], outer_counter], WORKTOP)

    def ring(y, width, length, radius):
        return [(cx + x, y, cz - z) for x, z in rounded_rectangle(width, length, radius)]

    loft(mesh, [ring(top + 0.001, *rim_outer, 0.041),
                ring(top + 0.008, 0.557, 0.487, 0.040),
                ring(top + 0.008, *rim_inner, 0.038),
                ring(top - 0.018, 0.481, 0.409, 0.043),
                ring(top - 0.134, 0.405, 0.332, 0.058),
                ring(top - 0.146, 0.367, 0.299, 0.064)],
         STEEL, caps=(False, True), smooth=True)
    g.tube(mesh, [(cx, top - 0.145, cz), (cx, top - 0.141, cz)], 0.038, 28, STEEL, (True, True))
    for i in range(6):
        th = i * math.tau / 6
        x, z = cx + 0.023 * math.cos(th), cz + 0.023 * math.sin(th)
        g.tube(mesh, [(x, top - 0.141, z), (x, top - 0.140, z)], 0.004, 10, INK, (True, True))
    fx, fz = cx, 6.763
    g.tube(mesh, [(fx, top, fz), (fx, top + 0.034, fz)], 0.037, 24, STEEL, (True, True))
    neck = [(fx, top + 0.024, fz), (fx, top + 0.211, fz)]
    for step in range(1, 13):
        th = math.pi * step / 12
        neck.append((fx, top + 0.211 + 0.102 * math.sin(th), fz - 0.102 * (1 - math.cos(th))))
    neck.append((fx, top + 0.177, fz - 0.204))
    g.tube(mesh, neck, 0.013, 16, STEEL, (True, True))
    g.tube(mesh, [(fx + 0.017, top + 0.076, fz), (fx + 0.083, top + 0.077, fz),
                  (fx + 0.106, top + 0.096, fz)], 0.009, 14, STEEL, (True, True))
    for x in (-0.47, -0.435, -0.40, -0.365):
        panel(mesh, (x, top + 0.001, 6.455), (0.006, 0.292, 0.004), 0.0028, STEEL, rim=0.0008)
    # Soap dispenser; fixture only.
    g.tube(mesh, [(0.461, top, 6.752), (0.461, top + 0.113, 6.752)], [0.039, 0.033],
           20, "SignEnamel", (True, True))
    g.tube(mesh, [(0.461, top + 0.109, 6.752), (0.461, top + 0.147, 6.752),
                  (0.434, top + 0.147, 6.752)], 0.009, 12, STEEL, (True, True))


def pantry(g, box, mesh):
    # Cabinet supports sit behind the toe recess. The five doors have independent reveals.
    bar(box, mesh, -1, 0.081, 6.49, 3.05, 0.162, 0.68, INK)
    bar(box, mesh, -1, 0.530, 6.825, 3.12, 0.734, 0.092, DOOR)
    for x in (-2.565, -1.94, -1.315, -0.69, -0.065, 0.565):
        # The sink module's interior divider stops below the low point of the bowl.
        top = 0.775 if x == -0.065 else 0.905
        bar(box, mesh, x, (top + 0.155) / 2, 6.474, 0.035, top - 0.155, 0.813, DOOR)
    for x in (-2.25, -1.625, -1.0, -0.375, 0.25):
        panel(mesh, (x, 0.527, 6.037), (0.614, 0.748, 0.036), 0.009, DOOR, facing="front")
        metal_pull(g, mesh, x, 0.772, 6.017, 0.163, INK, direction=-1)
    sink_counter(g, box, mesh)
    bar(box, mesh, -1, 0.994, 6.868, 3.19, 0.091, 0.022, WORKTOP)

    # Separate fridge casing, insulation-gasket seam, doors, pulls and feet.
    panel(mesh, (1.55, 0.920, 6.444), (0.700, 0.704, 1.70), 0.051, WHITE, rim=0.011)
    for y, h in ((1.441, 0.582), (0.619, 1.048)):
        panel(mesh, (1.55, y, 6.090), (0.674, h + 0.012, 0.030), 0.038, INK, facing="front")
        panel(mesh, (1.55, y, 6.040), (0.681, h, 0.093), 0.035, WHITE, facing="front", rim=0.013)
    for y in (0.936, 1.304):
        metal_pull(g, mesh, 1.322, y, 5.985, 0.192, STEEL, vertical=True, direction=-1)
    bar(box, mesh, 1.55, 0.086, 6.072, 0.532, 0.074, 0.037, INK)
    for x in (1.342, 1.758):
        for z in (6.182, 6.692):
            panel(mesh, (x, 0.035, z), (0.079, 0.079, 0.069), 0.016, INK)
    bar(box, mesh, 1.699, 1.626, 5.988, 0.148, 0.038, 0.008, INK)
    bar(box, mesh, 1.678, 1.626, 5.982, 0.083, 0.017, 0.006, "SignEnamel")


def blinds(g, box, mesh):
    # Each cassette and ladder line belongs to a bay. Drop lengths vary by room use.
    bays = [(-9.81, 2.057), (-7.65, 2.075), (-5.33, 2.365), (-2.99, 2.065),
            (-0.75, 2.091), (1.45, 2.071), (3.64, 2.050), (5.83, 2.061),
            (8.03, 2.063), (10.03, 1.693)]
    for side, drops in ((-1, (9, 11, 10, 6, 5, 7, 7, 11, 14, 12)),
                        (1, (22, 22, 19, 6, 10, 11, 8, 7, 5, 5))):
        z = side * 6.864
        for (x, width), count in zip(bays, drops):
            bar(box, mesh, x, 2.480, z, width, 0.070, 0.107, INK)
            for i in range(count):
                y = 2.423 - 0.044 * i
                section = [(y - 0.018, z + side * 0.028), (y + 0.002, z + side * 0.001),
                           (y + 0.011, z - side * 0.037), (y + 0.005, z - side * 0.038),
                           (y - 0.005, z - side * 0.010), (y - 0.025, z + side * 0.027)]
                # Top and bottom convex folds remain readable at oblique angles.
                if side == -1:
                    section.reverse()
                loft(mesh, [[(end, y, v) for y, v in section]
                            for end in (x - width / 2, x + width / 2)], "BlindSlats", caps=(True, True))
            rail_y = 2.417 - 0.044 * count
            bar(box, mesh, x, rail_y, z, width, 0.021, 0.078, "BlindSlats")
            for offset in (-0.35, 0.35):
                g.tube(mesh, [(x + offset * width, rail_y, z - side * 0.036),
                              (x + offset * width, 2.455, z - side * 0.036)],
                       0.0028, 5, "BlindTape")


def sign_text(g, mesh, text, center, facing):
    """Convert the bundled Blender vector font to a small physical sign face."""
    curve = bpy.data.curves.new(text, "FONT")
    curve.body = text
    curve.align_x = "CENTER"
    curve.align_y = "CENTER"
    obj = bpy.data.objects.new(text, curve)
    bpy.context.collection.objects.link(obj)
    deps = bpy.context.evaluated_depsgraph_get()
    evaluated = obj.evaluated_get(deps)
    data = evaluated.to_mesh()
    data.calc_loop_triangles()
    cx, cy, cz = center
    width = max(v.co.x for v in data.vertices) - min(v.co.x for v in data.vertices)
    scale = min(0.048, 0.286 / width)
    for triangle in data.loop_triangles:
        xyz = [(cx + facing * data.vertices[i].co.x * scale, cy + data.vertices[i].co.y * scale, cz)
               for i in triangle.vertices]
        g.quad(mesh, xyz, "SignLettering", (0, 0, -facing))
    evaluated.to_mesh_clear()
    bpy.data.objects.remove(obj, do_unlink=True)
    bpy.data.curves.remove(curve)


def corridor_finish(g, box, mesh, doors):
    names = ("CHANGING", "KITCHEN", "STORAGE", "WORKROOM", "MEETING")
    for (_, _, x, z, _), name in zip(doors, names):
        side = 1 if z > 0 else -1
        cx = x - 0.82
        panel(mesh, (cx, 1.638, side * 1.155), (0.424, 0.151, 0.024), 0.013,
              "SignEnamel", facing="front")
        sign_text(g, mesh, name, (cx, 1.649, side * 1.141), side)
        bar(box, mesh, cx, 1.602, side * 1.141, 0.165, 0.006, 0.003, "SignLettering")
    for z in (-1.15, 1.15):
        cuts = [-10.89] + [edge for _, _, x, do, _ in doors if z * do > 0
                           for edge in (x - 0.608, x + 0.608)] + [10.88]
        for lo, hi in zip(cuts[::2], cuts[1::2]):
            bar(box, mesh, (hi + lo) / 2, 0.055, z, hi - lo, 0.107, 0.040, INK)


def ceiling(g, box, mesh, light_centers):
    # Mains-scale acoustic tile panels sit below the structural slab with a shallow shadow gap.
    for xa, xb, za, zb in [(-10.90, 10.88, -1.16, 1.16),
                            (-10.90, 2.90, -6.87, -1.34), (3.10, 10.88, -6.87, -1.34),
                            (-10.90, -4.09, 1.34, 6.87), (-3.91, 2.41, 1.34, 6.87),
                            (2.59, 10.88, 1.34, 6.87)]:
        nx, nz = math.ceil((xb - xa) / 1.2), math.ceil((zb - za) / 0.60)
        w, d = (xb - xa) / nx, (zb - za) / nz
        for i in range(nx):
            for j in range(nz):
                x, z = xa + (i + 0.5) * w, za + (j + 0.5) * d
                g.quad(mesh, [(x + a * (w - 0.010), 2.864, z + b * (d - 0.010))
                              for a, b in ((-0.5, -0.5), (0.5, -0.5), (0.5, 0.5), (-0.5, 0.5))],
                       "AcousticTile", (0, -1, 0))
    for x, z in light_centers:
        if (x, z) == WORKROOM_LUMINAIRE:
            continue
        long_x = abs(z) > 2
        width, length = (1.48, 0.114) if long_x else (0.115, 0.934)
        panel(mesh, (x, 2.84, z), (width + 0.045, length + 0.041, 0.048), 0.018, INK)
        panel(mesh, (x, 2.804, z), (width, length, 0.023), 0.015, "LightDiffuser")
        for offset in (-0.30, 0.30):
            if long_x:
                bar(box, mesh, x + offset, 2.819, z, 0.011, 0.012, length + 0.010, STEEL)
            else:
                bar(box, mesh, x, 2.819, z + offset, width + 0.010, 0.012, 0.011, STEEL)


def linear_luminaire(g, box, output):
    """Local origin is the centre of the ceiling mount, metres below it are negative Y."""
    for near in (True, False):
        mesh = g.Mesh()
        if near:
            for x in (-0.49, 0.49):
                panel(mesh, (x, -0.009, 0), (0.106, 0.104, 0.018), 0.009, STEEL)
        panel(mesh, (0, -0.029, 0), (1.48, 0.120, 0.029), 0.017, INK, rim=0.006)
        # The lens sits between the visible end caps and drops below the dark sidewall.
        panel(mesh, (0, -0.052, 0), (1.396, 0.092, 0.028), 0.019, "LightDiffuser", rim=0.008)
        if near:
            for x in (-0.714, 0.714):
                panel(mesh, (x, -0.049, 0), (0.041, 0.112, 0.019), 0.012, INK)
                for z in (-0.046, 0.046):
                    g.tube(mesh, [(x, -0.059, z), (x, -0.061, z)], 0.003, 8,
                           STEEL, (True, True))
        mesh.export(output, "OfficeLinearLuminaire_lod0" if near else "OfficeLinearLuminaire_lod1")


def workroom(g, box, mesh):
    # Route data/power off the back of the keyboard work area into an under-desk cable basket.
    for i, x in enumerate((-7.1, -3.4, 0.3)):
        panel(mesh, (x + 0.359, 0.749, -4.921), (0.175, 0.183, 0.014), 0.014, "DeskRubber")
        panel(mesh, (x + 0.356, 0.770, -4.925), (0.068, 0.113, 0.030), 0.030, INK, rim=0.007)
        g.tube(mesh, [(x + 0.356, 0.769, -4.979), (x + 0.366, 0.746, -5.018),
                      (x + 0.294, 0.743, -5.095), (x + 0.223, 0.742, -5.146)], 0.0027, 8, INK)
        g.tube(mesh, [(x + 0.069, 0.811, -5.214), (x + 0.078, 0.751, -5.262),
                      (x + 0.112, 0.748, -5.353), (x + 0.115, 0.691, -5.377),
                      (x + 0.17, 0.653, -5.343), (x + 0.423, 0.654, -5.324),
                      (x + 0.486, 0.510, -5.253), (x + 0.479, 0.377, -5.167),
                      (x + 0.448, 0.340, -4.905)], 0.0059, 8, INK)
        bar(box, mesh, x + 0.16, 0.654, -5.329, 0.727, 0.027, 0.077, INK)
        for shift in (-0.15, 0.44):
            bar(box, mesh, x + shift, 0.683, -5.33, 0.018, 0.055, 0.066, STEEL)
        if i == 1:
            paper_stack(box, mesh, x - 0.335, 0.741, -4.811, 0.230, 0.169, "SignEnamel")
        if i == 2:
            paper_stack(box, mesh, x - 0.311, 0.741, -4.791, 0.228, 0.153, "TowelMuted", closed=False)


def fit_out(g, box, details, trim, doors, light_centers, output):
    blinds(g, box, trim)
    pantry(g, box, trim)
    fixed_storage(g, box, details)
    corridor_finish(g, box, details, doors)
    ceiling(g, box, details, light_centers)
    workroom(g, box, details)
    details.export(output, "OfficeInteriorDetails")
    linear_luminaire(g, box, output)
    moving_models(g, box, output)
