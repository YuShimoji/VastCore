"""Blender 5.2: blender -b -t 4 --python scripts/build-hex-salt-mirror-flat.py"""
import importlib.util
import math
from pathlib import Path
import sys
import uuid

import numpy as np

sys.path.insert(0, str(Path(__file__).parent))
from asset_kit_batch import texture_meta

spec = importlib.util.spec_from_file_location("coast", Path(__file__).with_name("build-rural-coastal.py"))
rc = importlib.util.module_from_spec(spec)
spec.loader.exec_module(rc)
folder = rc.ROOT / "Assets/Art/EnvironmentPackages/HexSaltMirrorFlat"
source = "VastCore original; Blender 5.2 -b -t 4 --python scripts/build-hex-salt-mirror-flat.py"


def crystals():
    """Periodic grain, grown in several bands. Derive normals at the physical tile scale."""
    size = 512
    rng = np.random.default_rng(72)
    h = np.zeros((size, size))
    for cells in (8, 16, 32, 64, 128, 256, 512):
        index = np.arange(size) * cells / size
        i = index.astype(int)
        f = index - i
        values = rng.normal(size=(cells, cells))
        for axis in range(2):
            values = (values[:, i] * (1-f) + values[:, (i+1) % cells] * f).T
        h += values * (32/cells)**0.22
    h = np.clip(0.5 + h * 0.085, 0, 1)
    gradients = [(np.roll(h, 1, axis) - np.roll(h, -1, axis)) * 1.65 for axis in (1, 0)]
    n = np.stack([*gradients, np.ones_like(h)], axis=-1)
    n /= np.linalg.norm(n, axis=-1, keepdims=True)
    maps = {"Color": (0.38 + h[..., None]*0.62) * [1, 0.965, 0.92],
            "NormalGL": n*0.5+0.5, "Displacement": h, "AmbientOcclusion": 0.68+h*0.32,
            "Roughness": 0.52+h*0.36}
    textures = []
    for key, data in maps.items():
        path = folder / f"Halite_{key}.png"
        if data.ndim == 2:
            data = np.repeat(data[..., None], 3, axis=2)
        pixels = (data*255).round().astype(np.uint8)
        rc.write_rgba(path, size, lambda u, v: (*pixels[round(v*511), round(u*511)], 255))
        guid = uuid.uuid5(uuid.NAMESPACE_URL, "VastCore/Halite/"+key).hex
        meta = Path(str(path)+".meta")
        if not meta.exists():
            meta.write_text(texture_meta(guid, {"Color":"color","NormalGL":"normal"}.get(key,"data"), False))
        textures.append((path.name, source, 1.6, "Periodic halite grain, seed 72; "+key))
    return textures


def profile(x, z):
    # Distance to the nearest edge of a warped triangular lattice's hexagonal cells.
    sin, cos, exp = math.sin, math.cos, math.exp
    u = x + .087*sin(2.7*z+x) + .023*sin(12*z-4*x) + .012*cos(31*x+18*z)
    v = z + .079*sin(2.1*x-z) + .024*cos(9*x+3*z) + .009*sin(28*z-17*x)
    row = round(v/.91)
    edge = 1
    for j in (row-1, row, row+1):
        dx = abs((u+0.525*(j+1)) % 1.05 - .525)
        dz = abs(v-j*.91)
        if dx*dx+dz*dz < .38:
            edge = .525-max(dx, .5*dx+.866*dz)
            if edge >= 0:
                break
    ridge = exp(-(edge/.052)**2)
    r = math.hypot(u-6, v-21) + .35*sin(x+z*.4) + .18*cos(3*u-v)
    grain = rc.grain(x, z)
    # A broad, eccentric evaporation front. Suppress sub-grid ridges in the distance.
    basin_edge = math.hypot((u-6)*.75, v-33)
    shore = rc.smooth(24, 29, basin_edge) + 1-rc.smooth(4.3, 6, r)
    island = 1-rc.smooth(1.6, 5.2, r)
    fine = 1-rc.smooth(5, 9, math.hypot(x,z-3))
    ridge *= fine
    y = -.095 + .18*shore + .024*grain + ridge*(.063+.042*grain)
    y += island*(1.78+.44*grain) + .2*exp(-((r-4)/2)**2)*grain
    far = rc.smooth(205, 300, r)
    y += far*(9+6*sin(x*.039+z*.025)+7*rc.noise_at(x,z,.071,4.2))
    white = max(ridge, island*.7)
    wet = (1-shore)*(1-white)
    return y, ((1-white-wet)*(1-far), white*(1-far), wet*(1-far)+far, .9+.1*grain)


def axis(stops):
    result = []
    for (a, _), (b, step) in zip(stops, stops[1:]):
        result.extend(rc.span(a,b,step)[:-1])
    return result+[stops[-1][0]]


def basin():
    xs = axis([(-330,0),(-205,6),(-36,12),(-14,2),(-5,.45),(5,.033),(13,.16),(49,2),(205,12),(330,6)])
    zs = axis([(-330,0),(-205,6),(-3,12),(1,.4),(8,.033),(14,.45),(28,.16),(66,2),(205,12),(330,6)])
    mesh = rc.Mesh()
    for z in zs:
        for x in xs:
            y, weights = profile(x,z)
            mesh.vertex((x,y,z))
            mesh.paint.append(weights)
    w = len(xs)
    for j in range(len(zs)-1):
        for i in range(w-1):
            a = j*w+i
            mesh.face((a,a+w,a+w+1,a+1),"Ground",shaded=True)
    mesh.export(folder,"SaltPan")
    layers = [rc.surface(name,tint,"Halite_Color.png","Halite_NormalGL.png","Halite_Roughness.png",
                         tile,.24,strength) for name,tint,tile,strength in
              [("Crust","#C8BFB8",2.1,1.48),("Bloom","#FAF5F0",1.28,1.55),("Brine","#8C8583",2.3,.45)]]
    return rc.part("Salt pan and central shoal","terrain","SaltPan.fbx",ground_layers=layers,source=source)


def build():
    folder.mkdir(parents=True,exist_ok=True)
    textures = crystals()
    parts = [basin()]
    water = rc.Mesh()
    for x,z in [(-37,-4),(-37,68),(49,68),(49,-4)]:
        water.vertex((x,0,z))
    water.face((0,1,2,3),"Water",uv=[(.5,0)]*4)
    water.export(folder,"Film")
    parts.append(dict(rc.part("Shallow mirror","water","Film.fbx",source=source),
                      riverWater=dict(enabled=True,clearShallows=False,stillWater=True,reflectionStrength=1)))
    rock = "Assets/Art/Models/NAT/nat_scan_coast_rock/nat_scan_coast_rock__wave_cut_shore_rock"
    mat = rc.polyhaven("DS011_Baked_coast_rocks_05","Assets/Art/Textures/NAT/coast_rocks_05/coast_rocks_05","2k")
    for i,(x,z,scale,yaw) in enumerate([(3,19,.72,23),(8,18,.56,155),(9.6,19,.44,82),
                                        (1.4,20,.39,290),(10.8,20,.27,11),(5.6,21,.61,78)]):
        parts.append(rc.part(f"Windward reef {i+1}","landmark",rock+"_lod0.fbx",lod1=rock+"_lod1.fbx",
                             position=(x,profile(x,z)[0]-.94*scale,z),yaw=yaw,scale=scale,
                             materials=[mat],source="Poly Haven coast_rocks_05 CC0",lod0_height=.045))
    layout = dict(label="鏡面の塩原と六角塩殻",reference="board/locations/loc/LOC-002.jpg",
                  views=[rc.view("ground",(0,1.7,0),(0,-1.6,44),50),
                         rc.view("walk30m",(-4,1.6,30),(6,1,21),54),
                         rc.view("overview",(-19,28,-16),(6,0,21),53)],
                  walk=[dict(values=[-4,0,z]) for z in range(0,34,3)], parts=parts, farClip=650,
                  atmosphere=dict(sunIntensity=2.75,sunAzimuth=-123,ambientIntensity=.93,
                                  skyIntensity=1.1,horizonSharpness=6,cloudBase=2100,cloudTop=3000,
                                  cloudCover=.32,cloudBrightness=1.4,cloudRelief=1.5,cloudSeed=41,
                                  cloudShadow=.03,fogDensity=.0017,fogFalloffMeters=340,
                                  zenith=[.09,.46,.78],fog=[.78,.84,.93]))
    rc.write_json(folder/"layout.json",layout)
    rc.source_manifests(folder,parts,textures)


if __name__ == "__main__":
    build()
