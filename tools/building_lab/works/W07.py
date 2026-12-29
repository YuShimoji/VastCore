"""W07 網目屋根の穀物取引所。作り方: 一枚の曲面を決め、その格子の辺に棒、面に板を割り付ける。棒はすべて同じ部品の伸縮。"""
import math, sys; from pathlib import Path; sys.path.insert(0, str(Path(__file__).resolve().parents[1])); from bl import *
w = Work("W07", "網目屋根の穀物取引所", dict(operator="曲面の格子割り", unit="格子の辺と面", interior="大屋根の下の自立した棚", plan="広場のような一室と空中の環", structure="格子シェル"))
w.mat("iron", None, (.05, .2, .16), rough=.45, metal=.3); w.mat("glass", None, (.75, .85, .82), glass=True); w.mat("oak", "plank", (.75, .5, .3), 1.6, .6); w.mat("brick", "brick2", (.85, .5, .4), 1.6); w.mat("stone", "limestone", (.9, .88, .8), 2); w.mat("pave", "paving", (.8, .76, .7), 2.4); w.mat("grain", None, (.78, .55, .2)); w.mat("cream", None, (.85, .8, .66), rough=.5); w.mat("lamp", None, (1, .85, .6), glow=7)
LX, LY, NU, NV = 17.0, 11.0, 22, 16                        # 半長、半幅、格子の数
def S(u, v):                                              # 曲面: 四隅で地に着き、辺が口を開ける
    x, y = LX * u, LY * v; h = 9.2 * (1 - u * u) ** .55 * (1 - v * v) ** .55; lip = 4.2 * (abs(u) ** 6 * (1 - v * v) ** .8 + abs(v) ** 6 * (1 - u * u) ** .8)
    return Vector((x * (1 + .05 * v * v), y * (1 + .08 * u * u), h + lip + 2.0 * math.exp(-((u * 1.6) ** 2 + (v * 1.6) ** 2) * 3)))
g = [[S(-1 + 2 * i / NU, -1 + 2 * j / NV) for j in range(NV + 1)] for i in range(NU + 1)]
w.piece("rod", ([(0, y, z) for y, z in ((-.5, -.5), (.5, -.5), (.5, .5), (-.5, .5))] + [(1, y, z) for y, z in ((-.5, -.5), (.5, -.5), (.5, .5), (-.5, .5))], [(0, 1, 2, 3), (4, 5, 6, 7), (0, 1, 5, 4), (1, 2, 6, 5), (2, 3, 7, 6), (3, 0, 4, 7)], "iron"))
def rod(a, b, t=.09, d=None):
    t *= 1.35 - min(a.z, b.z) / 14                          # 荷の軽い上ほど細く
    v = b - a; o = w.put("rod"); q = v.to_track_quat("X", "Z").to_matrix().to_4x4(); o.matrix_world = Matrix.Translation(a) @ q @ Matrix.Diagonal((v.length, t, d or t * 1.6, 1))
for i in range(NU + 1):
    for j in range(NV + 1):
        e = i in (0, NU) or j in (0, NV)
        if i < NU: rod(g[i][j], g[i + 1][j], .2 if j in (0, NV) else .09)
        if j < NV: rod(g[i][j], g[i][j + 1], .2 if i in (0, NU) else .09)
        if i < NU and j < NV and (i + j) % 2 == 0: rod(g[i][j], g[i + 1][j + 1], .045)
        elif i < NU and j < NV: rod(g[i + 1][j], g[i][j + 1], .045)
clear, solid_ = ([], []), ([], [])
for i in range(NU):
    for j in range(NV):                                   # 面の割付: 頂部と縁は板、間はガラス
        c = [g[i][j], g[i + 1][j], g[i + 1][j + 1], g[i][j + 1]]; n = (c[2] - c[0]).cross(c[3] - c[1]).normalized() * .09; r = max(abs(-1 + (2 * i + 1) / NU), abs(-1 + (2 * j + 1) / NV)); tgt = solid_ if r > .82 or (i % 4 == 0) else clear
        for a, b, d in ((0, 1, 2), (0, 2, 3)): k = len(tgt[0]); tgt[0].extend([c[a] + n, c[b] + n, c[d] + n, c[a] + n * 1.4, c[b] + n * 1.4, c[d] + n * 1.4]); tgt[1].extend([(k, k + 1, k + 2), (k + 3, k + 4, k + 5), (k, k + 1, k + 4, k + 3), (k + 1, k + 2, k + 5, k + 4), (k + 2, k, k + 3, k + 5)])
w.piece("skin", (*clear, "glass"), (*solid_, "oak")); w.put("skin")
w.piece("foot", ([(-1.5, -1.5, 0), (1.5, -1.5, 0), (1.5, 1.5, 0), (-1.5, 1.5, 0), (-.5, -.5, .7), (.5, -.5, .7), (.5, .5, .7), (-.5, .5, .7)], [(0, 1, 2, 3), (4, 5, 6, 7), (0, 1, 5, 4), (1, 2, 6, 5), (2, 3, 7, 6), (3, 0, 4, 7)], "stone"))
for i in (0, NU):
    for j in (0, NV): w.put("foot", (g[i][j].x, g[i][j].y, 0))
w.piece("floor", block(-LX - 2, -LY - 2, 0, LX + 2, LY + 2, .14, "pave")); w.put("floor")
# 屋根に触れない自立した環: 楕円の回廊を8組の柱で持ち上げる
el = lambda t, r=0: ((9.6 + r) * math.cos(t), (5.2 + r) * math.sin(t)); M, Z = 48, 3.7; ang = [6.28318 * i / M for i in range(M)]
def loop(sec, m, sk=()):
    k = len(sec); vs = [(*el(t, r), h) for t in ang for r, h in sec]; run = [i for i in range(M) if i not in sk]
    fs = [(i * k + j, i * k + (j + 1) % k, (i + 1) % M * k + (j + 1) % k, (i + 1) % M * k + j) for i in run for j in range(k)]
    for i in run:
        if (i - 1) % M not in run: fs.append(tuple(i * k + j for j in range(k)))
        if (i + 1) % M not in run: fs.append(tuple((i + 1) % M * k + j for j in range(k)))
    return vs, fs, m
w.piece("ring", loop([(-1.1, Z - .3), (-1.1, Z), (1.1, Z), (1.1, Z - .3)], "oak")); w.put("ring")
w.piece("rails", *[loop([(r, Z + h), (r, Z + h + .06), (r + .06, Z + h + .06), (r + .06, Z + h)], "iron", sk) for r, sk in ((-1.08, ()), (1.0, (0, 47, 23, 24))) for h in (.35, .65, .95)]); w.put("rails")
w.piece("post", solid([(.13 * math.cos(i * .785), .13 * math.sin(i * .785)) for i in range(8)], .14, Z - .3, "iron"), *[bar((0, 0, 2.5), (.85 * math.cos(a), .85 * math.sin(a), Z - .32), .07, "iron") for a in (0, 1.571, 3.142, 4.712)], block(-.3, -.3, .14, .3, .3, .4, "stone"))
w.piece("stick", block(-.025, -.025, 0, .025, .025, .95, "iron"))
for i, t in enumerate(ang):
    if i % 4 == 2: w.put("post", (*el(t), 0), t)
    w.put("stick", (*el(t, -1.05), Z))
    if i not in (0, 24): w.put("stick", (*el(t, 1.03), Z))
n = 21; rs, rn = (Z - .14) / n, .27                         # 長い一本の段。踊り場を挟まず、広場から環へ
w.piece("stair", *[block(-.8, i * rn, max(.0, i * rs - .1), .8, (i + 1) * rn + .02, (i + 1) * rs, "oak") for i in range(n)], *[bar((s, 0, .95), (s, n * rn, n * rs + .95), .06, "iron") for s in (-.8, .8)], *[bar((s, rn * k * 2.5, rs * k * 2.5), (s, rn * k * 2.5, rs * k * 2.5 + .95), .03, "iron") for s in (-.8, .8) for k in range(9)])
w.put("stair", (10.55 + n * rn, 0, .14), math.pi / 2); w.put("stair", (-10.55 - n * rn, 0, .14), -math.pi / 2)
# 取引台と穀物の見本、中央の量り
w.piece("booth", block(-1.0, -.35, .14, 1.0, .35, 1.0, "oak"), block(-1.1, -.45, 1.0, 1.1, .45, 1.06, "stone"), bar((-.95, .35, 1.0), (-.95, .35, 2.4), .06, "iron"), bar((.95, .35, 1.0), (.95, .35, 2.4), .06, "iron"), block(-1.05, .3, 2.2, 1.05, .4, 2.55, "cream"), *[([(x + .26 * math.cos(a), .26 * math.sin(a), 1.06) for a in [i * .785 for i in range(8)]] + [(x, 0, 1.3)], [tuple(range(8))] + [(i, (i + 1) % 8, 8) for i in range(8)], "grain") for x in (-.6, 0, .6)])
for i in range(12):
    t = i * 6.28318 / 12 + .26; x, y = el(t, -2.7) if i % 2 else el(t, 2.9)
    if abs(y) < 9 and not (abs(x) > 9 and abs(y) < 2.5): w.put("booth", (x, y, 0), t + (math.pi / 2 if i % 2 else -math.pi / 2))
w.piece("scale", solid([(1.2 * math.cos(i * .524), 1.2 * math.sin(i * .524)) for i in range(12)], .14, .5, "stone"), solid([(.5 * math.cos(i * .785), .5 * math.sin(i * .785)) for i in range(8)], .5, 1.5, "brick"), bar((0, 0, 1.5), (0, 0, 4.4), .14, "iron"), bar((-1.4, 0, 4.2), (1.4, 0, 4.2), .1, "iron"), solid([(.42 * math.cos(i * .785), .42 * math.sin(i * .785)) for i in range(8)], 4.4, 5.1, "lamp")); w.put("scale")
w.room("取引の広場", (0, -2.6, .14)); w.room("環の西", (*el(3.14159), Z)); w.room("環の北", (*el(1.2), Z)); w.room("屋根の口の下", (0, -10.5, .14))
w.view("hero", (-27, -24, 8.5), (0, 0, 4.2), 32); w.view("section", (0, -50, 5.2), (0, 0, 5.2), cut=50, ortho=40, expo=.8); w.view("inside", (-9.4, -1.6, Z + 1.6), (6, 1.2, 4.4), 17, expo=1.2); w.view("inside2", (6.0, -7.6, 1.7), (-3, 1.5, 4.0), 17, expo=1.3); w.view("plan", (0, 0, 60), (0, .001, 0), cut=55.2, ortho=39, expo=.3)
w.finish((0, -LY - 4, 0), sun=(44, -60), ground=(.38, .37, .34))
