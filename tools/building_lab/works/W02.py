"""W02 高床の寄り合い小屋。作り方: 一種類の材を継手で組む。壁を作らず、床の段差だけで部屋を分ける。"""
import math, random, sys; from pathlib import Path; sys.path.insert(0, str(Path(__file__).resolve().parents[1])); from bl import *
w = Work("W02", "高床の寄り合い小屋", dict(operator="材の組立", unit="一構面（柱4本と小屋組）", interior="床の高さの差", plan="中央の低い床を囲む", structure="柱・梁・縛り"))
w.mat("post", "wood", (0.42, 0.3, 0.24), 1.1); w.mat("deck", "plank", (0.8, 0.66, 0.5), 2.0); w.mat("stone", "rock", (0.86, 0.78, 0.68), 2.4); w.mat("thatch", "plank", (0.62, 0.55, 0.43), 0.9, .95); w.mat("red", None, (0.5, 0.06, 0.04), rough=.55); w.mat("rope", None, (0.5, 0.4, 0.24)); w.mat("brass", None, (0.85, 0.6, 0.2), rough=.35, metal=.9)
B, NB, Y = 3.2, 6, (-4.6, -2.0, 2.0, 4.6)                    # 構面の間隔・数、柱の通り
G, D, S, A = 0.84, 1.12, 1.56, 4.1                          # 基壇、中央の床、ぐるりの座、屋根裏の宝物棚
X = [(i - (NB - 1) / 2) * B for i in range(NB)]; XE = X[-1]; RZ, SL = 8.6, 1.02   # 棟高と勾配
top = lambda y: RZ - SL * abs(y)
def batter(x, y, z, k, m): return [(-x - k, -y - k, 0), (x + k, -y - k, 0), (x + k, y + k, 0), (-x - k, y + k, 0), (-x, -y, z), (x, -y, z), (x, y, z), (-x, y, z)], [(0, 1, 2, 3), (4, 5, 6, 7), (0, 1, 5, 4), (1, 2, 6, 5), (2, 3, 7, 6), (3, 0, 4, 7)], m
w.piece("plinth", batter(XE + 1.1, 5.4, G, .3, "stone")); w.put("plinth")
# 一構面: 柱・貫・小屋組をひとまとめにして並べる
r_ = lambda y: top(y) - .22
w.piece("bent", *[bar((0, y, G), (0, y, r_(y)), .22, "post") for y in Y], bar((0, -5.0, 3.86), (0, 5.0, 3.86), .24, "post", .14), bar((0, -4.8, D - .16), (0, 4.8, D - .16), .2, "post", .12),
        bar((0, -6.1, top(6.1) - .1), (0, 0, RZ - .1), .16, "post"), bar((0, 6.1, top(6.1) - .1), (0, 0, RZ - .1), .16, "post"), bar((0, -1.75, 6.75), (0, 1.75, 6.75), .14, "post"), bar((0, 0, 6.75), (0, 0, RZ - .1), .16, "post"),
        *[bar((0, s * 2.0, 2.95), (0, s * 1.05, 3.8), .12, "post") for s in (-1, 1)])
for x in X: w.put("bent", (x, 0, 0))
ln = 2 * XE + 1.6
w.piece("rail_beam", bar((-ln / 2, 0, 0), (ln / 2, 0, 0), .16, "post"))
for y in (-4.6, 4.6, -2.0, 2.0): w.put("rail_beam", (0, y, 3.66))
for y in (-5.4, -3.3, -1.2, 0, 1.2, 3.3, 5.4): w.put("rail_beam", (0, y, top(y) - .02), scale=(1.05 + (6 - abs(y)) * .022, .7, .7))
w.piece("pad", solid([(.27 * math.cos(i * 1.047), .27 * math.sin(i * 1.047)) for i in range(6)], 0, .16, "stone"))
for x in X:
    for y in Y: w.put("pad", (x, y, G - .02), x + y)
lash = [(math.cos(a) * r, math.sin(a) * r, z) for z, r in ((-.1, .17), (0, .2), (.1, .17)) for a in [i * math.pi / 4 for i in range(8)]]
w.piece("lash", (lash, [(k * 8 + i, k * 8 + (i + 1) % 8, k * 8 + 8 + (i + 1) % 8, k * 8 + 8 + i) for k in (0, 1) for i in range(8)] + [tuple(range(8)), tuple(range(16, 24))], "rope"))
for x in X:
    for y in Y: w.put("lash", (x, y, 3.68))
# 床: 板は一種類。中央は低く、ぐるりは一段高い座、奥は長老の段
w.piece("board", block(-B / 2 + .005, -.145, -.05, B / 2 - .005, .145, 0, "deck"))
nx = NB - 1; cx = lambda i: X[i] + B / 2
for i in range(nx):
    for k in range(32):
        y = -4.65 + .3 * k; seat = abs(y) > 2.02 or i == nx - 1
        if i == 0 and abs(y) < .95: seat = False
        w.put("board", (cx(i), y, S if seat else D))
w.piece("riser", block(-B / 2, -.03, D - .3, B / 2, .03, S - .05, "red")); w.piece("skirt", block(-B / 2, -.04, G - .02, B / 2, .04, S - .05, "deck"))
for i in range(nx - 1): w.put("riser", (cx(i), -2.02, 0)); w.put("riser", (cx(i), 2.02, 0))
w.put("riser", (X[-2], .0, 0), math.pi / 2, scale=(1.26, 1, 1))
for i in range(nx): w.put("skirt", (cx(i), -4.8, 0)); w.put("skirt", (cx(i), 4.8, 0))
for y in (-3.2, 0, 3.2): w.put("skirt", (XE, y, 0), math.pi / 2)
for y in (-3.05, 3.05): w.put("skirt", (-XE, y, 0), math.pi / 2, scale=(1.13, 1, 1))
def steps(n, rise, run, wd, m): return [block(-wd / 2, i * run, max(0, (i - 1) * rise), wd / 2, (i + 1) * run + .02, (i + 1) * rise, m) for i in range(n)]
w.piece("stone_steps", *steps(3, .28, .36, 2.0, "stone")); w.put("stone_steps", (-XE - 1.1 - 1.12, 0, 0), -math.pi / 2)
w.piece("seat_step", block(-.5, -.3, 0, .5, .25, .22, "red"));
for i in (1, 3): w.put("seat_step", (cx(i), -1.74, D)); w.put("seat_step", (cx(i), 1.74, D), math.pi)
w.put("seat_step", (X[-2] - .2, 0, D), math.pi / 2)
# 手すり（一間ぶんを繰り返す）
w.piece("guard", bar((-B / 2, 0, .85), (B / 2, 0, .85), .07, "red"), bar((-B / 2, 0, .18), (B / 2, 0, .18), .07, "red"), *[bar((-B / 2 + .2 + .4 * k, 0, .2), (-B / 2 + .2 + .4 * k, 0, .83), .05, "red") for k in range(8)])
for i in range(nx): w.put("guard", (cx(i), -4.72, S)); w.put("guard", (cx(i), 4.72, S))
for y in (-3.1, 0, 3.1): w.put("guard", (XE - .1, y, S), math.pi / 2)
for y in (-2.9, 2.9): w.put("guard", (-XE + .1, y, S), math.pi / 2)
# 宝物の屋根裏: 奥2間に板を張り、急な段で上がる
for i in (3, 4):
    for k in range(13): w.put("board", (cx(i), -1.8 + .3 * k, A + .05))
rise = (A + .05 - D) / 12
w.piece("ladder", *[block(-.42, -.02 + i * .2, i * rise + rise - .05, .42, .24 + i * .2, (i + 1) * rise, "deck") for i in range(12)], bar((-.45, 0, .05), (-.45, 2.4, rise * 12), .1, "post"), bar((.45, 0, .05), (.45, 2.4, rise * 12), .1, "post"))
w.put("ladder", (X[3] - 2.62, 1.2, D), -math.pi / 2)
for k in range(5): w.put("board", (X[3] - .1, .6 + .3 * k, A + .05), scale=(.1, 1, 1))
w.piece("chest", block(-.55, -.3, 0, .55, .3, .45, "red"), solid([(-.57, -.32), (.57, -.32), (.57, .32), (-.57, .32)], .45, .53, "brass"))
for x, y, a in ((cx(4) + .5, -.9, .1), (cx(4) + .3, .7, 1.5), (cx(3) + .8, -1.1, .05)): w.put("chest", (x, y, A + .05), a)
gong = [(math.cos(a) * r, z, math.sin(a) * r) for r, z in ((.1, .1), (.18, .04), (.5, .03), (.55, -.06)) for a in [i * math.pi / 8 for i in range(16)]]
w.piece("gong", (gong + [(0, .12, 0), (0, -.08, 0)], [(k * 16 + i, k * 16 + (i + 1) % 16, k * 16 + 16 + (i + 1) % 16, k * 16 + 16 + i) for k in range(3) for i in range(16)] + [(64, i, (i + 1) % 16) for i in range(16)] + [(65, 48 + (i + 1) % 16, 48 + i) for i in range(16)], "brass"), bar((-.4, 0, .45), (-.4, 0, 1.5), .03, "rope"), bar((.4, 0, .45), (.4, 0, 1.5), .03, "rope")); w.put("gong", (X[-2] + .1, 0, 2.35), math.pi / 2)
# 茅は一束だけ作り、重ねて葺く。妻は棟ほど外へ出す
w.piece("sheaf", ([(-.36, 0, .02), (.36, 0, .02), (.33, 0, .2), (-.33, 0, .2), (-.3, 1.15, 0), (.3, 1.15, 0), (.3, 1.15, .06), (-.3, 1.15, .06)], [(0, 1, 2, 3), (4, 5, 6, 7), (0, 1, 5, 4), (1, 2, 6, 5), (2, 3, 7, 6), (3, 0, 4, 7)], "thatch"))
rng = random.Random(2); a = math.atan(SL); rows = 19
for s in (-1, 1):
    for r in range(rows):
        y = 6.55 - r * .355; half = XE + .9 + (6.55 - y) * .3; n = round(2 * half / .62)
        for c in range(n):
            if y < -.1: break
            w.put("sheaf", (-half + (c + .5) * 2 * half / n, s * y, top(y) + .02 + rng.uniform(0, .05)), math.pi if s > 0 else 0, tilt=(a + rng.uniform(-.03, .03), rng.uniform(-.05, .05)), scale=(1.0, rng.uniform(.9, 1.12), rng.uniform(.8, 1.3)))
w.piece("ridge", solid([(-.5, -.42), (.5, -.42), (.5, .42), (-.5, .42)], 0, .1, "thatch"), bar((0, -.75, -.45), (0, .1, .4), .08, "post"), bar((0, .75, -.45), (0, -.1, .4), .08, "post"))
k = round(2 * (XE + 2.6) / .98)
for i in range(k): w.put("ridge", (-(XE + 2.6) + (i + .5) * .98, 0, RZ + .14))
w.room("広間の低い床", (cx(1), 0, D)); w.room("南の座", (cx(2), -3.4, S)); w.room("北の座", (cx(2) - 1, 3.6, S)); w.room("長老の段", (cx(4), -2.5, S)); w.room("屋根裏の宝物棚", (cx(3), 0, A + .05))
w.view("hero", (-17, -17, 3.6), (.4, 0, 3.9), 30); w.view("section", (0, -40, 4.6), (0, 0, 4.6), cut=40.9, ortho=24, expo=.9); w.view("inside", (-XE + .6, -1.2, D + 1.6), (XE, .6, 2.6), 20, expo=2.8); w.view("inside2", (X[3] + .35, .9, A + 1.35), (XE + 1, -.6, A + .7), 20, expo=2.6); w.view("plan", (0, 0, 40), (0, .001, 0), cut=37.2, ortho=24, expo=.4)
w.finish((-XE - 2.9, 0, 0), sun=(42, 215))
