"""Blender authoring source for the Interactive Office package.

From the checkout, run Blender with -b --python Assets/Art/EnvironmentPackages/InteractiveOffice/build.py.
In Unity, select layout.json and run Environment Packages > Rebuild Selected Package Prefab.
"""

import hashlib
import importlib.util
import math
import os
from pathlib import Path
import re
import sys

sys.dont_write_bytecode = True
SOURCE_DIR = Path(__file__).resolve().parent
ROOT = Path(os.environ.get("VASTCORE_OFFICE_CHECKOUT", SOURCE_DIR.parents[3]))
PACKAGE = ROOT / "Assets/Art/EnvironmentPackages/InteractiveOffice"
OUTPUT = Path(os.environ.get("VASTCORE_OFFICE_OUTPUT", PACKAGE))
MODERN = ROOT / "Assets/Art/ModernCity"
YARD = PACKAGE.parent / "UrbanIndustrialYard"

sys.path.insert(0, str(SOURCE_DIR))
import office_models

spec = importlib.util.spec_from_file_location("office_geometry", ROOT / "scripts/build-urban-industrial-yard.py")
geometry = importlib.util.module_from_spec(spec)
spec.loader.exec_module(geometry)
Mesh, block = geometry.Mesh, geometry.block
part, surface, view = geometry.part, geometry.surface, geometry.view
SOURCE = "VastCore original; InteractiveOffice/build.py"

# Unity axes and metres, with finished floor at zero and the entry to the west.
# Room tags carry their centre, wall offset and opening direction.
DOORS = [
    ("Changing room door", "更衣室", -7.2, 1.25, -92),
    ("Kitchenette door", "給湯室", -0.55, 1.25, -92),
    ("Storage room door", "倉庫", 6.5, 1.25, -92),
    ("Workroom door", "執務室", -4.8, -1.25, 92),
    ("Conference room door", "会議室", 6.5, -1.25, 92),
]
OPENING = 0.57
WALL_TOP = 3.02
DOOR_TOP = 2.20
TRIM = "InkAluminium"
CEILING_LIGHTS = [(-8.4, 0), (-3.4, 0), (1.8, 0), (7.4, 0),
                  (-7.1, -4.6), (-2.2, -4.8), (0.1, -4.6), (6.7, -4.45),
                  (-7.5, 4.8), (-0.9, 4.8), (6.4, 4.9)]


def box(mesh, center, dimensions, material):
    x, y, z = center
    a, b, c = (v * 0.5 for v in dimensions)
    block(mesh, x-a, x+a, y-b, y+b, z-c, z+c, material)


def shell():
    floor = Mesh()
    block(floor, -17.5, -11, -0.20, 0, -3.35, 3.35, "EntryPaving")
    block(floor, -120, 120, -0.26, -0.16, -120, 120, "SiteGround")
    block(floor, -11, 11, -0.21, 0, -1.25, 1.25, "CorridorStone")
    for x0, x1, z0, z1, material in [
        (-11, 3, -7, -1.25, "WorkroomFloor"), (3, 11, -7, -1.25, "MeetingFloor"),
        (-11, -4, 1.25, 7, "ServiceTile"), (-4, 2.5, 1.25, 7, "KitchenTile"),
        (2.5, 11, 1.25, 7, "StorageFloor"),
    ]:
        block(floor, x0, x1, -0.21, 0, z0, z1, material)
    floor.export(OUTPUT, "OfficeFloor")

    walls = Mesh()
    for z, finish in [(1.25, "WarmPlaster"), (-1.25, "CoolPlaster")]:
        left = -11
        for _, _, x, wall_z, _ in (door for door in DOORS if door[3] == z):
            block(walls, left, x-OPENING, 0, WALL_TOP, z-0.08, z+0.08, finish)
            block(walls, x-OPENING, x+OPENING, DOOR_TOP, WALL_TOP, z-0.08, z+0.08, finish)
            for edge in (x-OPENING, x+OPENING):
                box(walls, (edge, DOOR_TOP / 2, z), (0.045, DOOR_TOP, 0.21), TRIM)
            box(walls, (x, DOOR_TOP, z), (2*OPENING, 0.046, 0.21), TRIM)
            left = x + OPENING
        block(walls, left, 11, 0, WALL_TOP, z-0.08, z+0.08, finish)

    for x, z0, z1 in [(-4, 1.25, 7), (2.5, 1.25, 7), (3, -7, -1.25)]:
        block(walls, x-0.08, x+0.08, 0, WALL_TOP, z0, z1, "WarmPlaster")
    block(walls, 10.88, 11.11, 0, WALL_TOP, -7, 7, "ExteriorCladding")
    for z0, z1, y0 in [(-7, -0.69, 0), (0.69, 7, 0), (-0.69, 0.69, 2.28)]:
        block(walls, -11.11, -10.89, y0, WALL_TOP, z0, z1, "ExteriorCladding")
    for z in (-0.69, 0.69):
        box(walls, (-11.01, 1.14, z), (0.26, 2.28, 0.06), TRIM)
    box(walls, (-11.01, 2.28, 0), (0.26, 0.06, 1.44), TRIM)
    for z in (-7, 7):
        block(walls, -11, 11, 0, 0.96, z-0.12, z+0.12, "ExteriorCladding")
        block(walls, -11, 11, 2.52, WALL_TOP, z-0.12, z+0.12, "ExteriorCladding")
        for x in (-10.93, -8.75, -6.55, -4.04, -1.85, 0.35, 2.55, 4.73, 6.93, 9.13, 10.93):
            box(walls, (x, 1.73, z), (0.10, 1.56, 0.20), TRIM)
        box(walls, (0, 0.97, z), (22, 0.045, 0.27), TRIM)
        box(walls, (0, 2.51, z), (22, 0.045, 0.27), TRIM)
    block(walls, -11.25, 11.25, 2.9, 3.15, -7.25, 7.25, "Ceiling")
    block(walls, -12.65, -10.88, 2.53, 2.72, -1.8, 1.8, TRIM)
    walls.export(OUTPUT, "OfficeShell")

    export_glazing()

    trim = Mesh()
    office_models.fit_out(geometry, box, Mesh(), trim, DOORS, CEILING_LIGHTS, OUTPUT)
    trim.export(OUTPUT, "OfficeTrimAndPantry")


def export_glazing():
    glazing = Mesh()
    box(glazing, (0, 1.74, 7), (21.86, 1.54, 0.02), "Glazing")
    box(glazing, (-3.965, 1.74, -7), (13.93, 1.54, 0.02), "WorkroomGlazing")
    box(glazing, (6.965, 1.74, -7), (7.93, 1.54, 0.02), "Glazing")
    glazing.export(OUTPUT, "OfficeGlazing")


def guid(path):
    return re.search(r"^guid: ([0-9a-f]+)$", path.read_text(), re.M)[1]


def unity_vector(values):
    return "{" + ", ".join(f"{axis}: {value:.7g}" for axis, value in zip("xyzw", values)) + "}"


def ref(file_id):
    return "{fileID: " + str(file_id) + "}"


def asset_ref(id_, meta):
    return f"{{fileID: {id_}, guid: {guid(meta)}, type: 2}}"


def material(name):
    return asset_ref(2100000, MODERN / "Materials" / (name + ".mat.meta"))


def stable_guid(filename):
    qualified = (PACKAGE / filename).relative_to(ROOT)
    return hashlib.sha256(qualified.as_posix().encode()).hexdigest()[:32]


class Prefab:
    """Serialize authored transforms and components using the same native Unity records as ModernCity."""

    def __init__(self):
        self.records = []
        self.id = 1000
        self.root = self.node("Operable office fixtures")

    def record(self, class_id, kind, body):
        self.id += 1
        self.records.append((class_id, self.id, kind, body))
        return self.id

    def node(self, name, parent=None, at=(0, 0, 0), yaw=0, scale=(1, 1, 1)):
        go = {"game": {"name": name, "components": []}, "transform": {"children": []}}
        go['gid'] = self.record(1, "GameObject", go["game"])
        half_angle = math.radians(yaw) / 2
        go["transform"].update(go=go["gid"], parent=parent["tid"] if parent else 0, at=at,
                               rotation=(0, math.sin(half_angle), 0, math.cos(half_angle)), scale=scale)
        go["tid"] = self.record(4, "Transform", go["transform"])
        go["game"]["components"].append(go["tid"])
        if parent:
            parent["transform"]["children"].append(go["tid"])
        return go

    def add(self, go, class_id, kind, body):
        header = f"  m_GameObject: {ref(go['gid'])}\n"
        go["game"]["components"].append(self.record(class_id, kind, header + body))

    def collide(self, go, size, center=(0, 0, 0), trigger=False):
        self.add(go, 65, "BoxCollider", f"""  m_Material: {{fileID: 0}}
  m_IsTrigger: {int(trigger)}
  m_Enabled: 1
  serializedVersion: 3
  m_Size: {unity_vector(size)}
  m_Center: {unity_vector(center)}
""")

    def render(self, go, mesh, materials):
        self.add(go, 33, "MeshFilter", f"  m_Mesh: {mesh}\n")
        lines = "".join(f"  - {item}\n" for item in materials)
        self.add(go, 23, "MeshRenderer", f"""  m_Enabled: 1
  m_CastShadows: 1
  m_ReceiveShadows: 1
  m_DynamicOccludee: 1
  m_MotionVectors: 1
  m_LightProbeUsage: 1
  m_ReflectionProbeUsage: 1
  m_RenderingLayerMask: 1
  m_Materials:
{lines}  m_StaticBatchInfo:
    firstSubMesh: 0
    subMeshCount: 0
  m_ScaleInLightmap: 1
  m_ReceiveGI: 1
""")

    def cube(self, name, parent, at, size, mat, physical=False, *, visible=True):
        go = self.node(name, parent, at, scale=size)
        if visible:
            self.render(go, "{fileID: 10202, guid: 0000000000000000e000000000000000, type: 0}", [material(mat)])
        if physical:
            self.collide(go, (1, 1, 1))
        return go

    def model(self, name, parent):
        # The ModelImporter root and main asset IDs are shared by the single-mesh FBXs.
        # Keep the model instance's imported transform, units and remapped materials.
        guid = stable_guid(f"{name}.fbx")
        source_transform = f"{{fileID: -8679921383154817045, guid: {guid}, type: 3}}"
        instance = self.record(1001, "PrefabInstance", f"""  m_ObjectHideFlags: 0
  serializedVersion: 2
  m_Modification:
    serializedVersion: 3
    m_TransformParent: {ref(parent['tid'])}
    m_Modifications: []
    m_RemovedComponents: []
    m_RemovedGameObjects: []
    m_AddedGameObjects: []
    m_AddedComponents: []
  m_SourcePrefab: {{fileID: 100100000, guid: {guid}, type: 3}}
""")
        child = self.record(4, "Transform stripped", f"""  m_CorrespondingSourceObject: {source_transform}
  m_PrefabInstance: {ref(instance)}
  m_PrefabAsset: {{fileID: 0}}
""")
        parent["transform"]["children"].append(child)

    def prop(self, name, parent, at, prop_name, yaw=0):
        go = self.node(name, parent, at, yaw)
        source = (MODERN / "Prefabs/Props" / (prop_name + ".prefab")).read_text()
        mesh = re.search(r"m_Mesh: (\{[^\n]+\})", source)[1]
        materials = re.findall(r"^  - (\{fileID: 2100000, [^\n]+\})", source, re.M)
        self.render(go, mesh, materials)
        return go

    def action(self, go, label, use=0, anchor=None, offset=(0, 0, 0), rotation=(0, 0, 0)):
        self.add(go, 114, "MonoBehaviour", f"""  m_Enabled: 1
  m_EditorHideFlags: 0
  m_Script: {{fileID: 11500000, guid: 1d92baae4bc74516a5d3eb7f71542f5a, type: 3}}
  m_Name:
  m_EditorClassIdentifier:
  use: {use}
  label: '{label}'
  anchor: {ref(anchor['tid'] if anchor else 0)}
  openOffset: {unity_vector(offset)}
  openRotation: {unity_vector(rotation)}
""")

    def light(self, name, at, color, intensity, radius, angle):
        go = self.node(name, self.root, at)
        go["transform"]["rotation"] = (math.sqrt(0.5), 0, 0, math.sqrt(0.5))
        self.add(go, 108, "Light", f"""  m_Enabled: 1
  serializedVersion: 12
  m_Type: 0
  m_Color: {{r: {color[0]}, g: {color[1]}, b: {color[2]}, a: 1}}
  m_Intensity: {intensity}
  m_Range: {radius}
  m_SpotAngle: {angle}
  m_InnerSpotAngle: {angle * 0.65:.2f}
  m_Shadows:
    m_Type: 0
  m_CullingMask:
    serializedVersion: 2
    m_Bits: 4294967295
  m_RenderingLayerMask: 1
  m_Lightmapping: 4
  m_BounceIntensity: 1
  m_UseColorTemperature: 0
  m_LightUnit: 1
  m_LuxAtDistance: 1
""")

    def save(self):
        def encode_game(game):
            components = "".join(f"  - component: {ref(value)}\n" for value in game["components"])
            return f"  serializedVersion: 6\n  m_Component:\n{components}  m_Layer: 0\n  m_Name: '{game['name']}'\n  m_TagString: Untagged\n  m_IsActive: 1\n"

        def encode_transform(t):
            children = "\n" + "".join(f"  - {ref(value)}\n" for value in t["children"]) if t["children"] else " []\n"
            return (f"  m_GameObject: {ref(t['go'])}\n  serializedVersion: 2\n"
                    f"  m_LocalRotation: {unity_vector(t['rotation'])}\n  m_LocalPosition: {unity_vector(t['at'])}\n"
                    f"  m_LocalScale: {unity_vector(t['scale'])}\n  m_Children:{children}  m_Father: {ref(t['parent'])}\n")

        with (OUTPUT / "OfficeFixtures.prefab").open("w", encoding="utf-8", newline="\n") as stream:
            stream.write("%YAML 1.1\n%TAG !u! tag:unity3d.com,2011:\n")
            for class_id, id_, name, body in self.records:
                if name == "PrefabInstance":
                    stream.write(f"--- !u!{class_id} &{id_}\nPrefabInstance:\n{body}")
                    continue
                if name == "Transform stripped":
                    stream.write(f"--- !u!{class_id} &{id_} stripped\nTransform:\n{body}")
                    continue
                stream.write(f"--- !u!{class_id} &{id_}\n{name}:\n  m_ObjectHideFlags: 0\n"
                             "  m_CorrespondingSourceObject: {fileID: 0}\n  m_PrefabInstance: {fileID: 0}\n"
                             "  m_PrefabAsset: {fileID: 0}\n")
                stream.write(encode_game(body) if name == "GameObject" else
                             encode_transform(body) if name == "Transform" else body)


def fixtures():
    f = Prefab()

    def door(name, label, at, yaw, swing, width, height, material_name):
        pivot = f.node(name, f.root, at, yaw)
        f.action(pivot, label, rotation=(0, swing, 0))
        f.cube("Door leaf", pivot, (width / 2, height / 2, 0), (width, height, 0.060), material_name, True)
        for sign in (-1, 1):
            f.cube("Lever", pivot, (width-0.15, 1.04, sign*0.058), (0.15, 0.036, 0.068), "Brushed brass")
            f.cube("Kick plate", pivot, (width/2, 0.128, sign*0.035), (width-0.06, 0.18, 0.014), "Galvanized metal")
        for y in (0.30, 1.78):
            f.cube("Hinge", pivot, (0.022, y, -0.04), (0.05, 0.16, 0.026), "Charcoal")

    door("Entrance door", "正面入口", (-11.02, 0.018, 0.65), 90, -92, 1.30, 2.219, "Timber")
    for name, label, x, z, angle in DOORS:
        door(name, label, (x-OPENING+0.032, 0.018, z), 0, angle, 2*OPENING-0.064, 2.139,
             "Timber" if z < 0 else "Slate blue")

    locker = f.node("Changing room lockers", f.root, (-8.15, 0, 5.85), 180)
    for index in range(3):
        x = 0.67 * (index-1)
        f.cube("Back", locker, (x, 0.98, -0.305), (0.67, 1.96, 0.044), "Slate blue", True)
        for edge in (x-0.326, x+0.326):
            f.cube("Side", locker, (edge, 0.98, 0), (0.026, 1.96, 0.63), "Slate blue", True)
        for y in (0.09, 0.87, 1.94):
            f.cube("Compartment shelf", locker, (x, y, 0.0), (0.65, 0.038, 0.62), "Galvanized metal", True)
        pivot = f.node(f"Locker {index+1}", locker, (x-0.308, 0.112, 0.326))
        f.cube("Vented locker leaf", pivot, (0.308, 0.906, 0), (0.616, 1.812, 0.042), "Slate blue", True,
               visible=False)
        f.model("OfficeLockerLeaf", pivot)
        f.action(pivot, f"ロッカー {index+1}", rotation=(0, -95, 0))

    cabinet = f.node("Filing cabinet carcass", f.root, (-8.25, 0, -3.48))
    for x in (-0.283, 0.283):
        f.cube("Pedestal side", cabinet, (x, 0.41, 0), (0.035, 0.82, 0.59), "Slate blue", True)
    f.cube("Pedestal top", cabinet, (0, 0.813, 0), (0.59, 0.034, 0.60), "Slate blue", True, visible=False)
    f.cube("Pedestal back", cabinet, (0, 0.41, -0.275), (0.55, 0.82, 0.055), "Slate blue", True)
    for y in (0.17, 0.415):
        f.cube("Fixed lower drawer", cabinet, (0, y, 0.276), (0.52, 0.24, 0.048), "Slate blue", True,
               visible=False)
    drawer = f.node("File drawer", cabinet, (0, 0.645, 0))
    f.action(drawer, "書類棚の引き出し", offset=(0, 0, 0.385))
    f.cube("Drawer front", drawer, (0, 0.009, 0.284), (0.52, 0.22, 0.045), "Slate blue", True, visible=False)
    f.cube("Drawer tray", drawer, (0, -0.087, 0.06), (0.51, 0.03, 0.48), "Galvanized metal", True, visible=False)
    for x in (-0.248, 0.248):
        f.cube("Drawer tray side", drawer, (x, -0.036, 0.06), (0.025, 0.1, 0.48), "Galvanized metal", True,
               visible=False)
    f.model("OfficeFileDrawer", drawer)
    item = f.node("Stationery case", drawer, (-0.064, -0.071, 0.14))
    f.cube("Pencil case body", item, (0, 0.028, 0), (0.20, 0.056, 0.104), "Safety amber", True, visible=False)
    f.model("OfficeStationeryCase", item)
    f.action(item, "ペンケース", use=1)

    def tray(name, label, at):
        target = f.node(name, f.root, at)
        f.cube("Place mat", target, (0, 0.006, 0), (0.26, 0.012, 0.20), "Rubber")
        for x in (-0.126, 0.126):
            f.cube("Tray edge", target, (x, 0.016, 0), (0.008, 0.020, 0.20), "Brushed brass")
        f.collide(target, (0.27, 0.055, 0.215), (0, 0.032, 0), True)
        anchor = f.node("Object base", target, (0, 0.013, 0))
        f.action(target, label, use=2, anchor=anchor)

    tray("Desk tray", "机のトレイ", (-7.52, 0.74, -4.81))
    shelf = f.node("Storage placement shelf", f.root, (7.7, 0, 5.95))
    f.cube("Shelf top", shelf, (0, 0.90, 0), (1.38, 0.036, 0.55), "Timber", True)
    f.cube("Shelf lower board", shelf, (0, 0.22, 0), (1.38, 0.035, 0.55), "Timber", True)
    for x in (-0.655, 0.655):
        f.cube("Shelf side", shelf, (x, 0.455, 0), (0.042, 0.91, 0.55), "Charcoal", True)
    f.prop("Shelf stock", shelf, (-0.36, 0.918, 0), "Document binders")
    tray("Shelf tray", "倉庫の棚", (7.94, 0.918, 5.82))

    for index, x in enumerate((-7.1, -3.4, 0.3), start=1):
        seat = f.prop(f"Desk chair {index}", f.root, (x, 0, -4.05), "Office chair", 180)
        f.collide(seat, (0.61, 0.93, 0.53), (0, 0.465, 0))
        eye = f.node("Seated eye", seat, (0, 1.20, 0.06))
        f.action(seat, f"執務椅子 {index}", use=3, anchor=eye)

    for index, (x, z) in enumerate(CEILING_LIGHTS, start=1):
        if (x, z) == office_models.WORKROOM_LUMINAIRE:
            # Two weaker, overlapping lobes follow the length of the diffuser.
            for side, offset in (("west", -0.42), ("east", 0.42)):
                f.light(f"Workroom luminaire {side}", (x + offset, 2.765, z),
                        (1, 0.965, 0.923), 1.7, 3.55, 104)
        else:
            f.light(f"Ceiling fill {index}", (x, 2.76, z), (1, 0.965, 0.923), 3.4, 3.55, 104)
    f.light("Kitchen counter fill", (-0.62, 2.48, 5.94), (1, 0.972, 0.925), 1.4, 2.15, 84)
    f.save()


def layout():
    plaster_source = "Assets/Art/Houses/Textures/Plaster001_1K-JPG"
    concrete_source = "Assets/Art/ModernCity/Textures/Storefront/Concrete034_1K-JPG"
    asphalt_source = "Assets/Resources/MapGenerator/Textures/Asphalt010_1K-JPG/Asphalt010_1K-JPG"

    def textured(slot, tint, source, tile=0.65, smoothness=0.2, strength=0.72):
        return surface(slot, tint, source + "_Color.jpg", source + "_NormalGL.jpg",
                       tile=tile, smoothness=smoothness, strength=strength)

    def authored(name, role, asset, materials=(), collidable=False):
        entry = part(name, role, asset, materials=materials, source=SOURCE)
        if collidable:
            entry["collidable"] = True
        return entry

    parts = [
        authored("Walkable office floors and forecourt", "terrain", "OfficeFloor.fbx", [
            textured("SiteGround", "#8E9798", asphalt_source, 0.40),
            textured("EntryPaving", "#C0BCA8", concrete_source),
            textured("CorridorStone", "#D5CEBB", concrete_source, 0.75, 0.38),
            textured("WorkroomFloor", "#788886", plaster_source, 1.4, 0.14, 0.28),
            textured("MeetingFloor", "#9F836E", concrete_source, 1.8),
            textured("ServiceTile", "#9EA8A2", concrete_source, 1.7),
            textured("KitchenTile", "#C4CECC", concrete_source, 1.7, 0.35),
            textured("StorageFloor", "#A19683", concrete_source, 1.5),
        ]),
        authored("Walls and roof with door openings", "landmark", "OfficeShell.fbx", [
            textured("WarmPlaster", "#EEE6D9", plaster_source, 0.8, 0.19, 0.19),
            textured("CoolPlaster", "#E4E9E6", plaster_source, 0.8, 0.19, 0.19),
            textured("ExteriorCladding", "#C5BDB0", concrete_source),
            surface("Ceiling", "#B1B2A6", smoothness=0.16),
            surface(TRIM, "#303D44", metallic=0.22, smoothness=0.41),
        ], True),
        dict(authored("North and south glazing", "landmark", "OfficeGlazing.fbx", [
            surface("Glazing", "#A8C3CF", smoothness=0.7, opacity=0.17),
            surface("WorkroomGlazing", "#D5DFDA", smoothness=0.7, opacity=0.065),
        ], True), surfaceLighting=[dict(slot="WorkroomGlazing", reflection=0.24)]),
        authored("Blinds, trim and pantry fixtures", "landmark", "OfficeTrimAndPantry.fbx", [
            surface(TRIM, "#2C363A", metallic=0.22, smoothness=0.38),
            surface("BlindSlats", "#CEC8B4", smoothness=0.34),
            surface("BlindTape", "#AAA79E", smoothness=0.13),
            surface("SignEnamel", "#2F6669", smoothness=0.49),
            surface("CabinetEnamel", "#6D9994", smoothness=0.43),
            surface("FridgeWhite", "#D7DED8", metallic=0.04, smoothness=0.46),
            surface("SinkSteel", "#B4BDBC", metallic=0.68, smoothness=0.56),
            textured("CounterLaminate", "#BAB49F", concrete_source, 0.39, 0.49, 0.16),
        ], True),
        authored("Stationery, ceiling tiles, storage stock and wayfinding", "landmark", "OfficeInteriorDetails.fbx", [
            surface(TRIM, "#2C363A", metallic=0.22, smoothness=0.38),
            surface("SignEnamel", "#286969", smoothness=0.42),
            surface("SignLettering", "#F6E9D3", smoothness=0.22),
            surface("TowelIvory", "#DAD2B5", smoothness=0.12),
            surface("TowelMuted", "#687969", smoothness=0.13),
            surface("OakLaminate", "#9B7651", smoothness=0.31),
            surface("LockerEnamel", "#48677A", smoothness=0.46),
            surface("AcousticTile", "#E0E0D5", smoothness=0.13),
            surface("LightDiffuser", "#F4F1E1", smoothness=0.27),
            surface("SinkSteel", "#B4BDBC", metallic=0.68, smoothness=0.56),
            surface("DeskRubber", "#536A69", smoothness=0.15),
            surface("Galvanized metal", "#9BA4A0", metallic=0.62, smoothness=0.42),
            surface("Safety amber", "#BA7831", smoothness=0.34),
            surface("Porcelain", "#EBE6D2", smoothness=0.19),
            surface("Brushed brass", "#AF8956", metallic=0.54, smoothness=0.45),
            surface("Charcoal", "#282D2D", smoothness=0.28),
        ]),
        authored("Operable furniture and interior light rig", "landmark", "OfficeFixtures.prefab"),
    ]
    for entry in parts[:2]:
        entry["surfaceLighting"] = [dict(slot=s["slot"], localLights=True) for s in entry["materials"]
                                    if s["slot"] not in ("SiteGround", "EntryPaving", "ExteriorCladding", "Ceiling", TRIM)]
    parts[4]["surfaceLighting"] = [dict(slot="LightDiffuser", emission=2.3)]
    x, z = office_models.WORKROOM_LUMINAIRE
    luminaire = part("Workroom linear luminaire", "landmark", "OfficeLinearLuminaire_lod0.fbx",
                     lod1="OfficeLinearLuminaire_lod1.fbx", position=(x, 2.864, z), source=SOURCE,
                     materials=[s for s in parts[4]["materials"]
                                if s["slot"] in (TRIM, "LightDiffuser", "SinkSteel")])
    luminaire["surfaceLighting"] = parts[4]["surfaceLighting"]
    parts.append(luminaire)

    def prop(name, x, y, z, yaw=0):
        parts.append(part(name, "cluster", f"Assets/Art/ModernCity/Prefabs/Props/{name}.prefab",
                          position=(x, y, z), yaw=yaw, source="VastCore ModernCity prop kit"))

    prop("Office sign", -11.18, 1.84, -1.1, -90)
    prop("Floor mat", -10.25, 0.0, 0, 90)
    prop("Lobby directory", -9.7, 0, 1.03, 180)
    prop("Desk plant", -9.8, 0.0, -0.92)
    for x in (-7.1, -3.4, 0.3):
        prop("Office desk", x, 0, -5.0)
        prop("Monitor", x+0.07, 0.74, -5.16)
        prop("Keyboard", x+0.1, 0.74, -4.91)
        prop("Computer tower", x+0.43, 0, -4.77)
        prop("Desk lamp", x-0.47, 0.74, -5.18)
    prop("Document binders", -3.85, 0.74, -4.93)
    prop("Desk plant", 0.77, 0.74, -5.11)
    prop("Stocked timber cabinet", 1.77, 0, -1.55, 180)
    prop("Sideboard", -9.8, 0, -6.65)
    prop("Laser printer", -9.8, 0.81, -6.65)
    prop("Meeting table", 6.55, 0, -4.45)
    for x in (5.72, 6.55, 7.38):
        prop("Visitor chair", x, 0, -5.48)
        prop("Visitor chair", x, 0, -3.47, 180)
    prop("Whiteboard", 10.80, 0.95, -4.51, -90)
    prop("Wall clock", 10.81, 2.28, -4.51, -90)
    prop("Sideboard", 9.8, 0, -4.46, -90)
    prop("Document binders", 9.8, 0.815, -4.46, -90)
    prop("Street bench", -9.65, 0, 4.1, 90)
    prop("Wall clock", -10.79, 2.13, 4.2, 90)
    prop("Espresso machine", -2.03, 0.95, 6.43, 180)
    prop("Cup stack", -1.54, 0.95, 6.38, 180)
    prop("Water cooler", 1.86, 0, 3.06, -90)
    prop("Litter bin", 1.88, 0, 4.13, -90)
    prop("Beveled cafe table", -2.25, 0, 3.14)
    prop("Bentwood cafe chair", -3.05, 0, 3.14, 90)
    prop("Bentwood cafe chair", -2.23, 0, 3.95, 180)
    prop("Spare storage rack", 3.18, 0, 5.48, 90)
    prop("Spare storage rack", 9.92, 0, 5.03, -90)
    prop("Shipping carton", 3.75, 0, 6.26)
    prop("Shipping carton", 9.93, 0, 6.4, 22)
    prop("Hand truck", 9.7, 0, 2.0, 180)
    views = [
        view("ground", (-13.7, 1.64, 0), (-11.02, 1.54, 0), 53),
        view("overview", (-29, 14.5, -19), (0, 1.2, 0), 44),
        view("corridor", (-9.45, 1.64, 0.0), (1, 1.44, 0.08), 61),
        view("workroom", (-4.81, 1.64, -2.14), (-7.10, 1.22, -4.76), 60),
        view("ceiling-fixture", (-5.81, 1.64, -3.4), (-7.10, 2.81, -4.60), 52),
        view("conference", (6.5, 1.64, -2.3), (6.55, 1.15, -4.55), 58),
        view("changing", (-7.25, 1.64, 3.52), (-8.15, 1.06, 5.65), 54),
        view("kitchenette", (-0.66, 1.64, 2.12), (-0.32, 1.16, 6.4), 56),
        view("kitchen-sink", (0.67, 1.62, 5.22), (0.12, 1.04, 6.49), 48),
        view("storage", (6.5, 1.64, 2.25), (7.6, 1.15, 5.8), 56),
        view("drawer", (-8.25, 1.64, -2.45), (-8.25, 0.65, -3.17), 54),
        view("seat", (-7.1, 1.64, -3.11), (-7.1, 0.56, -4.05), 54),
    ]
    geometry.write_json(OUTPUT / "layout.json", {
        "label": "Interactive Office — ARC-P04", "reference": "VastCore ARC-P04 original office floor plan",
        "authoredWalk": True, "freeWalk": True, "saveFixtures": True, "farClip": 140,
        "atmosphere": {"ambientIntensity": 1.25, "sunIntensity": 1.2, "fogDensity": 0.0018,
                       "cloudCover": 0.10, "vignetteIntensity": 0.09},
        "views": views,
        "walk": [{"values": [x, 0.025, z]} for x, z in [(-13.7, 0), (-11.9, 0), (-9.5, 0),
                                                         (-4.9, 0), (0, 0), (5.6, 0), (8.9, 0)]],
        "parts": parts,
    })


def metadata():
    template = (YARD / "SiteOffice_lod0.fbx.meta").read_text()

    def write_meta(path, contents=None):
        # Stable deterministic GUIDs allow rebuilding without replacing Unity references.
        stable_id = stable_guid("." if path == OUTPUT else path.name)
        if contents is None:
            contents = re.sub(r"^guid: .+$", "guid: " + stable_id, template, count=1, flags=re.M)
            if path.stem in office_models.MOVING_MATERIALS:
                remaps = "".join(f"  - first:\n      type: UnityEngine:Material\n"
                                 f"      assembly: UnityEngine.CoreModule\n      name: {name}\n"
                                 f"    second: {material(name)}\n"
                                 for name in office_models.MOVING_MATERIALS[path.stem])
                contents = contents.replace("  externalObjects: {}\n", "  externalObjects:\n" + remaps)
        else:
            contents = "fileFormatVersion: 2\nguid: " + stable_id + "\n" + contents
        path.with_name(path.name + ".meta").write_text(contents, encoding="utf-8", newline="\n")

    if OUTPUT == PACKAGE:
        write_meta(OUTPUT, "folderAsset: yes\nDefaultImporter:\n  externalObjects: {}\n")
    for filename in ("build.py", "office_models.py"):
        write_meta(OUTPUT / filename, "DefaultImporter:\n  externalObjects: {}\n")
    write_meta(OUTPUT / "layout.json", "TextScriptImporter:\n  externalObjects: {}\n")
    write_meta(OUTPUT / "OfficeFixtures.prefab", "PrefabImporter:\n  externalObjects: {}\n")
    for name in ("OfficeFloor", "OfficeShell", "OfficeGlazing", "OfficeTrimAndPantry",
                 "OfficeInteriorDetails", "OfficeLinearLuminaire_lod0", "OfficeLinearLuminaire_lod1",
                 *office_models.MOVING_MATERIALS):
        write_meta(OUTPUT / f"{name}.fbx")


if __name__ == "__main__":
    OUTPUT.mkdir(parents=True, exist_ok=True)
    args = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    if "--glazing-only" in args:
        export_glazing()
    else:
        shell()
        fixtures()
        layout()
        metadata()
