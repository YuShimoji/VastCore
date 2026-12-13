"""Offline component coupon. python scripts/animal_tracks.py OUT, then
blender -b -t 4 -P scripts/animal_tracks.py -- OUT. Units in metres.
Walk reference: NPS Carnivore Tracking p.5. Depth and substrate response
are hypotheses. Source sets as in RiverGravelBar/texture-source.json.
"""
from pathlib import Path
import sys
import numpy as np

root = Path(sys.argv[-1])
root.mkdir(parents=True, exist_ok=True)
N, M = 2048, 3072


def fields():
    from PIL import Image, ImageFilter

    def sample(code, channel):
        stem = f"Ground{code}_1K-JPG"
        src = Path("Assets/Resources/MapGenerator/Textures") / stem / f"{stem}_{channel}.jpg"
        data = np.array(Image.open(src).convert("RGB"), np.float32) / 255
        return np.tile(data, (3, 2, 1))

    def save(name, data):
        Image.fromarray(np.uint8(np.clip(data * 255 + .5, 0, 255))).save(root / (name + ".png"))

    def noise(w, h):
        return np.asarray(Image.fromarray(rng.random((h, w), dtype=np.float32)).resize(
            (N, M), Image.Resampling.BICUBIC)) - .5

    rng = np.random.default_rng(11)
    z, x = np.ogrid[:M, :N]
    z, x = (M/2-z.astype('f'))/640, (x.astype('f')-N/2)/640
    grit = noise(630, 920)
    gravel = np.clip((z-.54)*1.16 + noise(14, 22)*.76 + grit*.24, 0, 1)
    gravel = gravel*gravel*(3-2*gravel)

    def blend(channel):
        a, b = (sample(code, channel) for code in ("054", "007"))
        return a + (b-a)*gravel[..., None]

    colour = blend("Color") * (.64 + .29*gravel + .09*noise(22, 33))[..., None]
    rough = blend("Roughness")[..., 0]*.68 + .13 + .10*gravel
    ao = blend("AmbientOcclusion")[..., 0]
    save("normal", blend("NormalGL"))
    base = (blend("Displacement")[..., 0]-.5)*(.002+.021*gravel) + noise(9, 15)*.009
    pressure = np.zeros_like(base)
    steps = [-1.51, -.94, -.35, .215, .812, 1.39]
    assert all(1.115 <= b-a <= 1.235 for a,b in zip(steps,steps[2:]))
    for i, centre in enumerate(steps):
        side = (-1)**i
        cx = .053*side + .025*np.sin(centre*2)
        sl = np.s_[int(M/2-centre*640)-64:int(M/2-centre*640)+64, N//2-116:N//2+116]
        dx = x[:, sl[1]]-cx
        dy = z[sl[0]]-centre
        yaw = .095*np.cos(centre*2)+.06*side
        u = (dx-dy*yaw)*side + grit[sl]*.0036
        v = dy+dx*yaw + grit[sl]*.0036

        def pad(a, b, w, h, angle, depth):
            X, Y = u-a, v-b
            d = np.hypot((X-Y*angle)/w, (Y+X*angle)/h)
            load = depth * (1-.07*(i%3)) * np.exp(-1.1*d**3)
            np.maximum(pressure[sl], load, out=pressure[sl])

        # Lobed metacarpal pad, offset leading toes, tapered claw punctures.
        for j in (-1, 0, 1):
            pad(j*.011, -.029-.006*abs(j), .013, .018-.005*abs(j), -.25*j, .66)
        for a,b,t in [(-.031,.006,.29),(-.011,.028,.09),(.011,.026,-.08),(.032,.003,-.32)]:
            pad(a,b,.0105,.016,t,1)
            pad(a+t*.019,b+.021,.0026,.006,t,.76)
        print(i, side, round(cx,4), centre)

    def diffuse(values, radius_mm):
        layer = Image.fromarray(np.uint8(values * 255 + .5))
        blurred = layer.filter(ImageFilter.GaussianBlur(radius_mm * .64))
        return np.asarray(blurred, dtype=np.float32) / 255

    # Distributed load: local contact plus a shared basin. Residual soil
    # rises outside that basin. Hard grains resist both colour and displacement.
    grains = sample("007", "Displacement")[..., 0]
    hardness = np.clip((grains-.36)*3 + noise(136, 204), 0, 1)
    drying = np.clip((z+.08)/1.31, 0, 1)
    resistance = np.clip(.8*drying + gravel*(.54 + hardness*2.6), 0, 1)
    contact = diffuse(pressure, 2.9)
    basin = diffuse(pressure, 10)
    yield_fraction = diffuse(1-resistance, 1.8)
    compression = (.64*contact + .58*basin)*yield_fraction
    spill = np.maximum(0, diffuse(compression, 9) - compression)
    relief = -.0058*compression + .003*spill*yield_fraction
    pressure = np.clip(1.18*compression + .15*pressure*yield_fraction, 0, 1)
    depth = [float(-relief[np.abs(z[:,0]-c)<.08].min()*1000) for c in steps]
    print("peak compression (mm)", depth)
    assert 3 < depth[0] < 6 and depth[2] > depth[3] > depth[4] > depth[5] == 0
    assert relief.max() > 0 and not pressure[:390].any()
    for name, p in [('blank',np.zeros_like(pressure)), ('print',pressure)]:
        save(name, colour*(1-.48*p)[...,None])
        save(name+'Mask', np.stack((np.zeros_like(ao),ao*(1-.18*p),np.zeros_like(ao),
                                   np.clip(1-rough+.025*p,0,.72)),axis=2))
    # Same topology and UV for all controls. Sample densely only around the trail.
    columns = np.unique(np.r_[0:N:6, N//2-116:N//2+116, N-1])
    rows = np.unique(np.concatenate([np.r_[0:M:3, M-1]] + [np.arange(int(M/2-c*640)-51, int(M/2-c*640)+51) for c in steps]))
    pick = np.ix_(rows,columns)
    np.savez(root/'field.npz', x=x[0,columns], z=z[rows,0], blank=base[pick], relief=(base+relief)[pick])


def export():
    import bpy
    bpy.ops.wm.read_factory_settings(use_empty=True)
    f = np.load(root/'field.npz')
    x,z = np.meshgrid(f['x'],f['z'])
    h,w = x.shape
    k = np.arange(x.size).reshape(h,w)[:-1,:-1].ravel()
    corners = np.stack([k,k+w,k+w+1,k+1],axis=1).astype('i').ravel()
    uv = np.stack([x/3.2+.5,.5+z/4.8],axis=2).reshape(-1,2)
    for name in ('relief','blank'):
        mesh = bpy.data.meshes.new(name)
        mesh.vertices.add(x.size)
        mesh.vertices.foreach_set("co",np.stack([x,z,f[name]],axis=2).astype('f').ravel())
        mesh.loops.add(corners.size)
        mesh.loops.foreach_set("vertex_index",corners)
        mesh.polygons.add(k.size)
        mesh.polygons.foreach_set("loop_start",np.arange(k.size,dtype='i')*4)
        mesh.polygons.foreach_set("use_smooth",np.ones(k.size,dtype=bool))
        mesh.update()
        mesh.uv_layers.new().data.foreach_set("uv",uv[corners].astype('f').ravel())
        obj = bpy.data.objects.new(name,mesh)
        bpy.context.collection.objects.link(obj)
        obj.select_set(True)
        bpy.ops.export_scene.fbx(filepath=str(root/(name+'.fbx')),use_selection=True,
                                 bake_space_transform=True, bake_anim=False)
        obj.select_set(False)


if __name__ == '__main__':
    export() if '--' in sys.argv else fields()
