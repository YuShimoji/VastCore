"""W03 階段室型の集合住宅。作り方: 間取りを文字で書き、記号の変わり目に面の部品を自動で当てる。寸法は3 mの倍数。"""
import math, sys; from pathlib import Path; sys.path.insert(0, str(Path(__file__).resolve().parents[1])); from bl import *
w = Work("W03", "階段室型の集合住宅", dict(operator="面の部品の配置", unit="3 mの壁と床", interior="文字の間取りから間仕切り", plan="階段室から左右の住戸へ", structure="壁式"))
w.mat("ochre", "plaster", (0.86, 0.6, 0.24), 2.5); w.mat("salmon", "plaster", (0.72, 0.36, 0.24), 2.5); w.mat("cream", "plaster", (0.95, 0.9, 0.78), 2.5); w.mat("green", None, (0.13, 0.27, 0.2), rough=.35); w.mat("parquet", "plank", (0.95, 0.68, 0.42), 1.4, .5)
w.mat("terrazzo", "concrete", (0.9, 0.86, 0.8), 1.8, .5); w.mat("white", None, (0.8, 0.78, 0.72), rough=.5); w.mat("glass", None, (0.55, 0.65, 0.68), glass=True); w.mat("roof", "steel", (0.55, 0.32, 0.26), 2.0, .6); w.mat("iron", None, (0.05, 0.05, 0.05), rough=.4, metal=.8); w.mat("lamp", None, (1, .86, .62), glow=6)
M, H, F, T, t = 3.0, 3.3, 4, 0.36, 0.12                      # 目地、階高、階数、外壁、内壁
PLAN = ["ccjpgff",                                        # 前の通り側から奥へ。文字ひとつが 3×3 m の部屋の一部
        "ccdpeff",
        "kddseel",
        "aahsibb"]
UP = [r.replace("p", "g") for r in PLAN]                  # 2階から上は、通り抜けの上に部屋が載る
DOORS = {"sd", "se", "da", "dh", "dk", "dc", "dj", "eb", "ei", "el", "ef", "eg", "sp"}
WC, DR = len(PLAN[0]), len(PLAN)
def pane(L, th, m0, m1, hole=None, z1=H, extra=()):       # 面の部品: 長さ L、穴 (x0,x1,z0,z1)、表 -y が m0、裏が m1
    out = []; cells = [(-L / 2, L / 2, 0, z1)]
    if hole: a, b, c, d = hole; cells = [(-L / 2, a, 0, z1), (b, L / 2, 0, z1), (a, b, d, z1)] + ([(a, b, 0, c)] if c > 0 else [])
    for x0, x1, c, d in cells: out += [block(x0, -th / 2, c, x1, 0, d, m0), block(x0, 0, c, x1, th / 2, d, m1)]
    return out + list(extra)
def sash(a, b, c, d, y, n=2): 
    f = [block(a, y - .04, c, b, y + .04, c + .07, "white"), block(a, y - .04, d - .07, b, y + .04, d, "white"), block(a, y - .04, d - .62, b, y + .04, d - .56, "white")] + [block(a + (b - a - .07) * i / n, y - .04, c, a + (b - a - .07) * i / n + .07, y + .04, d, "white") for i in range(n + 1)]
    return f + [block(a, y - .008, c, b, y + .008, d, "glass")]
rad = [block(-.5 + .1 * i, .24, .15, -.44 + .1 * i, .34, .72, "white") for i in range(10)]     # 放熱器も窓の部品に含める
sill = [block(-.85, -.28, .72, .85, -.1, .8, "cream"), block(-.9, -.26, 2.62, .9, -.17, 2.78, "cream"), block(-.8, .1, .74, .8, .36, .79, "white")]
def rust(hole):                                          # 1階の目地は、段ごとの帯で出す
    o = []
    for k in range(7):
        z0, z1 = k * .47 + .02, k * .47 + .43
        for a, b in ([(-1.5, hole[0] - .02), (hole[1] + .02, 1.5)] if z0 < hole[3] and z1 > hole[2] else [(-1.5, 1.5)]): o.append(block(a, -.24, z0, b, -.17, z1, "salmon"))
    return o
WIN = (-.7, .7, .8, 2.6); SHOP = (-1.05, 1.05, .45, 2.65); GATE = (-.8, .8, 0, 2.55); IN = (-.45, .45, 0, 2.1); LOG = (-.55, .55, 0, 2.5)
w.piece("wall_win", *pane(M, T, "ochre", "cream", WIN, extra=sash(*WIN, 0) + sill + rad)); w.piece("wall_shop", *pane(M, T, "salmon", "cream", SHOP, extra=sash(*SHOP, 0, 3) + rust(SHOP)))
w.piece("wall_gate", *pane(M, T, "salmon", "cream", GATE, extra=rust(GATE) + [block(-1.1, -.95, 2.7, 1.1, -.17, 2.86, "cream")])); w.piece("wall_blank", *pane(M, T, "ochre", "cream")); w.piece("wall_stair", *pane(M, T, "ochre", "green", (-.6, .6, .9, 2.5), extra=sash(-.6, .6, .9, 2.5, 0)))
w.piece("wall_loggia", *pane(M, T, "ochre", "cream", LOG, extra=sash(-.55, .55, 2.1, 2.5, 0, 1) + [block(-1.2, -1.05, -.16, 1.2, -.18, 0, "cream"), block(-1.0, -.6, -.5, -.8, -.18, -.16, "cream"), block(.8, -.6, -.5, 1.0, -.18, -.16, "cream"), block(-1.2, -1.05, .9, 1.2, -1.0, .96, "iron")] + [block(-1.19 + .148 * i, -1.04, 0, -1.17 + .148 * i, -1.01, .9, "iron") for i in range(17)]))
w.piece("part", *pane(M, t, "cream", "cream", z1=H - .24)); w.piece("part_door", *pane(M, t, "cream", "cream", IN, H - .24, [block(-.52, -.09, 0, -.45, .09, 2.17, "white"), block(.45, -.09, 0, .52, .09, 2.17, "white"), block(-.52, -.09, 2.1, .52, .09, 2.17, "white"), block(-.44, .06, .01, -.4, .92, 2.08, "white")]))
w.piece("dado", block(-1.5, -.015, 0, 1.5, .015, 1.5, "green")); w.piece("dado_door", block(-1.5, -.015, 0, -.53, .015, 1.5, "green"), block(.53, -.015, 0, 1.5, .015, 1.5, "green"))
bulb = solid([(.13 * math.cos(i * math.pi / 5), .13 * math.sin(i * math.pi / 5)) for i in range(10)], -.42, -.26, "lamp")
w.piece("slab", block(-1.5, -1.5, -.03, 1.5, 1.5, 0, "parquet"), block(-1.5, -1.5, -.24, 1.5, 1.5, -.03, "white"), bulb); w.piece("slab_wet", block(-1.5, -1.5, -.03, 1.5, 1.5, 0, "terrazzo"), block(-1.5, -1.5, -.24, 1.5, 1.5, -.03, "white"), bulb)
# 階段一階ぶん: 主踊り場→折り返し→次の主踊り場（3×6 m に収める）
n, run, z = 11, .28, H / 22; Y0, Y1 = 2.1, 2.1 + 10 * .28
fl = lambda x0, x1, up, zb: [block(x0, (Y0 + i * run if up else Y1 - (i + 1) * run), zb + max(0, i * z - .12), x1, (Y0 + (i + 1) * run if up else Y1 - i * run), zb + (i + 1) * z, "terrazzo") for i in range(10)]
rl = lambda x, a, b: [bar((x, a[0], a[1] + .95), (x, b[0], b[1] + .95), .06, "iron")] + [bar((x, a[0] + (b[0] - a[0]) * k / 9, a[1] + (b[1] - a[1]) * k / 9), (x, a[0] + (b[0] - a[0]) * k / 9, a[1] + (b[1] - a[1]) * k / 9 + .95), .025, "iron") for k in range(10)]
w.piece("flight", *fl(.12, 1.42, True, 0), *fl(1.58, 2.88, False, H / 2), block(0, Y1, H / 2 - .18, 3, 6, H / 2, "terrazzo"), *rl(1.45, (Y0 + .1, .1), (Y1, H / 2)), *rl(1.55, (Y1, H / 2), (Y0 + .1, H)))
w.piece("landing", block(0, 0, -.2, 3, Y0, 0, "terrazzo"), solid([(1.5 + .13 * math.cos(i * math.pi / 5), 1 + .13 * math.sin(i * math.pi / 5)) for i in range(10)], -.4, -.2, "lamp")); w.piece("landing_rail", bar((.0, Y0 - .04, .95), (1.5, Y0 - .04, .95), .06, "iron"), *[bar((.1 + .15 * k, Y0 - .04, 0), (.1 + .15 * k, Y0 - .04, .95), .025, "iron") for k in range(10)])
w.piece("cornice", block(-1.5, -.42, -.18, 1.5, 0, 0, "cream"), block(-1.5, -.3, -.36, 1.5, 0, -.18, "cream")); w.piece("quoin", block(-.18, -.18, 0, .18, .18, H, "ochre")); w.piece("quoin_g", block(-.24, -.24, 0, .24, .24, H, "salmon"))
cir = lambda r: [(r * math.cos(i * math.pi / 8), r * math.sin(i * math.pi / 8)) for i in range(16)]
w.piece("order", solid(cir(.33), .3, 3 * H - .75, "cream"), block(-.45, -.45, 0, .45, .45, .3, "cream"), block(-.42, -.42, 3 * H - .75, .42, .42, 3 * H - .55, "cream"), block(-.5, -.5, 3 * H - .55, .5, .5, 3 * H - .36, "cream"))
def edge(kind, cx, cy, z, vertical, flip=False): w.put(kind, (cx, cy, z), (math.pi / 2 if vertical else 0) + (math.pi if flip else 0))
for f in range(F):
    P, z0 = (PLAN if f == 0 else UP), f * H; g = lambda c, r: P[r][c] if 0 <= c < WC and 0 <= r < DR else "."
    for r in range(DR):
        for c in range(WC):
            k = g(c, r); x, y = (c + .5) * M, (r + .5) * M
            if k != "s" or f == 0: w.put("slab_wet" if k in "hiklps" else "slab", (x, y, z0))
            for d, (dc, dr) in enumerate(((1, 0), (0, 1), (-1, 0), (0, -1))):
                o = g(c + dc, r + dr); ex, ey = x + dc * M / 2, y + dr * M / 2; v = dc != 0
                if o == ".":
                    kind = "wall_blank" if v else ("wall_gate" if k == "p" else "wall_shop") if f == 0 and r == 0 else "wall_stair" if k == "s" else "wall_loggia" if f and r == 0 and c in (1, 5) and f < 3 else "wall_win"
                    if k == "s": w.put(kind, (ex, ey, z0 + (H / 2 if f < F - 1 else 0) - (0 if f < F - 1 else 0)), math.pi) if f < F - 1 else w.put("wall_blank", (ex, ey, z0), math.pi)
                    else: w.put(kind, (ex + dc * T / 2, ey + dr * T / 2, z0), {(1, 0): math.pi / 2, (-1, 0): -math.pi / 2, (0, 1): math.pi, (0, -1): 0}[(dc, dr)])
                elif o != k and d < 2:
                    dr_ = (k + o in DOORS or o + k in DOORS); same = [(cc, rr) for rr in range(DR) for cc in range(WC) for a, b in ((1, 0), (0, 1)) if {g(cc, rr), g(cc + a, rr + b)} == {k, o} and (a, b) == (dc, dr)]
                    if dr_ and "s" in k + o: dr_ = r == 2 or "p" in k + o
                    first = (c, r) == same[0] or "s" in k + o; w.put("part_door" if dr_ and first else "part", (ex, ey, z0), math.pi / 2 if v else 0)
                    if "s" in k + o and v: s_ = -1 if o == "s" else 1; w.put("dado_door" if dr_ else "dado", (ex - s_ * (-.08) * (-1 if o == "s" else 1) * (1 if o == "s" else -1), ey, z0), math.pi / 2)
    if f: w.put("landing", (3 * M, 2 * M, z0))
    if f < F - 1: w.put("flight", (3 * M, 2 * M, z0))
    else: w.put("landing_rail", (3 * M, 2 * M, z0))
    for x, y in ((0, 0), (WC * M, 0), (0, DR * M), (WC * M, DR * M)): w.put("quoin" if f else "quoin_g", (x - .18 if x == 0 else x + .18, y - .18 if y == 0 else y + .18, z0))
w.piece("infill", *pane(M, T, "ochre", "green", z1=H / 2)); w.put("infill", (3.5 * M, DR * M, 0), math.pi)
ZT = F * H
for c in range(WC):
    for r in range(DR): w.put("slab_wet", ((c + .5) * M, (r + .5) * M, ZT))
    for z, y, a in ((H, -T, 0), (ZT + .02, -T, 0), (ZT + .02, DR * M + T, math.pi)): w.put("cornice", ((c + .5) * M, y, z + .1), a)
for r in range(DR): w.put("cornice", (-T, (r + .5) * M, ZT + .12), -math.pi / 2); w.put("cornice", (WC * M + T, (r + .5) * M, ZT + .12), math.pi / 2)
for x in (2, 3, 4, 5): w.put("order", (x * M, -.82, H))
w.piece("base", block(-5.2, -.95, -.0, 5.2, .1, .12, "cream"), block(-5.2, -1.3, 3 * H - .36, 5.2, 0, 3 * H + .1, "cream")); w.put("base", (3.5 * M, -T, H))
w.piece("pediment", ([(-5.4, -1.35, 0), (5.4, -1.35, 0), (0, -1.35, 2.0), (-5.4, 3.2, 0), (5.4, 3.2, 0), (0, 3.2, 2.0)], [(0, 1, 2), (3, 5, 4), (0, 3, 4, 1), (1, 4, 5, 2), (2, 5, 3, 0)], "cream"), solid([(cx_, cy_) for cx_, cy_ in cir(.5)], 0, .01, "ochre")); w.put("pediment", (3.5 * M, -T, ZT + .1))
a, b, c, d, z = -.75, WC * M + .75, -.75, DR * M + .75, ZT + .14
w.piece("roof", ([(a, c, z), (b, c, z), (b, d, z), (a, d, z), (a + 6, 6, z + 2.7), (b - 6, 6, z + 2.7)], [(0, 1, 5, 4), (1, 2, 5), (2, 3, 4, 5), (3, 0, 4), (0, 3, 2, 1)], "roof")); w.put("roof")
w.piece("chimney", block(-.35, -.35, 0, .35, .35, 2.6, "salmon"), block(-.45, -.45, 2.6, .45, .45, 2.75, "cream"));
for x, y in ((5, 7.5), (16, 7.5), (8, 9.2), (13, 9.2)): w.put("chimney", (x, y, ZT + .6))
w.mat("cloth", None, (.5, .14, .12)); w.mat("linen", None, (.75, .74, .68)); w.mat("walnut", "wood", (.6, .36, .22), 1.0, .5); w.mat("leafy", None, (.12, .28, .1))
legs = lambda x, y, h, a=.05: [block(sx * x - a / 2, sy * y - a / 2, 0, sx * x + a / 2, sy * y + a / 2, h, "walnut") for sx in (-1, 1) for sy in (-1, 1)]
w.piece("bed", block(-.5, -1, .18, .5, 1, .34, "walnut"), block(-.48, -.96, .34, .48, .96, .52, "linen"), block(-.5, -1.0, .52, .5, .35, .57, "cloth"), block(-.35, .5, .52, .35, .9, .64, "linen"), block(-.52, .98, 0, .52, 1.04, .95, "walnut"), *legs(.45, .95, .18))
w.piece("table", block(-.7, -.45, .71, .7, .45, .75, "walnut"), *legs(.62, .37, .71), block(-.35, -.46, .75, .35, .46, .756, "linen"), solid([(.09 * math.cos(i * .785), .09 * math.sin(i * .785)) for i in range(8)], .75, 1.0, "green"), solid([(.2 * math.cos(i * .785), .2 * math.sin(i * .785)) for i in range(8)], 1.0, 1.3, "leafy"))
w.piece("chair", block(-.2, -.2, .43, .2, .2, .47, "cloth"), *legs(.17, .17, .43, .035), block(-.2, .17, .47, .2, .2, .92, "walnut")); w.piece("press", block(-.6, -.28, .08, .6, .28, 2.0, "walnut"), block(-.64, -.31, 2.0, .64, .31, 2.08, "walnut"), block(-.015, -.3, .12, .015, -.28, 1.95, "iron"), block(-.6, -.26, 0, .6, .26, .08, "iron"))
w.piece("sofa", block(-.9, -.35, 0, .9, .35, .1, "iron"), block(-.95, -.4, .1, .95, .4, .42, "cloth"), block(-.95, .2, .42, .95, .4, .9, "cloth"), block(-1.05, -.4, .1, -.9, .4, .6, "walnut"), block(.9, -.4, .1, 1.05, .4, .6, "walnut")); w.piece("carpet", block(-1.3, -.9, 0, 1.3, .9, .012, "cloth"), block(-1.15, -.75, .012, 1.15, .75, .016, "linen"), block(-1.0, -.6, .016, 1.0, .6, .02, "cloth"))
w.piece("stove", block(-.9, -.3, 0, .9, .3, .86, "white"), block(-.92, -.32, .86, .92, .3, .9, "iron"), block(-.6, .28, 1.5, .6, .3, 2.1, "white"), block(.35, -.2, .9, .75, .2, 1.05, "white")); w.piece("bath", block(-.8, -.36, 0, .8, .36, .55, "white"), block(-.72, -.29, .55, .72, .29, .56, "glass"), block(-.95, .34, 0, .95, .36, 1.6, "green"))
for f in range(F):                                        # 左右は鏡に置き、階ごとに家具の向きと数を変える
    for side in (0, 1):
        X = lambda x: x if not side else WC * M - x; q = lambda a: a if not side else -a; z0 = f * H; v = (f * 2 + side) % 3
        w.put("carpet", (X(2.6), 3.0, z0)); w.put("table", (X(2.6 + .3 * v), 3.0, z0), .1 * v); [w.put("chair", (X(2.6 + .3 * v) + dx, 3.0 + dy, z0), a) for dx, dy, a in ((-.35, .65, 0), (.35, .65, 0), (-.3, -.68, math.pi), (1.0, 0, -math.pi / 2))[: 2 + v]]
        w.put("sofa", (X(.65 + .35), 4.9 - v * .9, z0), q(math.pi / 2)); w.put("press", (X(5.0), 5.55, z0), 0) if v else w.put("press", (X(5.5), 4.6, z0), q(-math.pi / 2)); w.put("bed", (X(.8), 10.6, z0), 0 if v != 1 else .0); w.put("press", (X(5.4), 9.6, z0), q(-math.pi / 2)); w.put("carpet", (X(2.9), 10.4, z0), 1.57)
        if v == 2: w.put("bed", (X(2.0), 10.6, z0))
        w.put("stove", (X(1.2), 6.5, z0), math.pi); w.put("bath", (X(8.0), 11.35, z0)); w.put("chair", (X(2.4), 8.0, z0), v)
for f in (0, 1, F - 1):
    for nme, x, y in (("左の居間", 3, 2), ("左の台所", 1.5, 7.5), ("左の寝室", 2, 10.5), ("左の浴室", 7.5, 11), ("右の居間", 18, 2), ("右の台所", 19.5, 7.5), ("右の寝室", 18, 10.5), ("右の浴室", 13.5, 11)): w.room(f"{f + 1}階{nme}", (x, y, f * H))
w.view("hero", (-9, -24, 5.2), (10.0, 0, 7.4), 27); w.view("section", (10.5, -40, 7.4), (10.5, 0, 7.4), cut=49.2, ortho=26, expo=1.6); w.view("inside", (10.5, 6.25, H + 1.55), (9.9, 12, H + 1.75), 17, expo=2.6); w.view("inside2", (4.6, .5, H + 1.6), (1.0, 5.2, H + .8), 18, expo=2.0); w.view("plan", (10.5, 6, 60), (10.5, 6.001, 0), cut=60 - H - 1.4, ortho=25, expo=.9)
w.finish((10.5, -1.6, 0), sun=(38, -35))
