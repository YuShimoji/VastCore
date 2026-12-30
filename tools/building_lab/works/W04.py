"""W04 円環の列柱と天窓の堂。作り方: 半径方向の断面を回して作り、角度の刻みで部品を配る。直線の壁を持たない。"""
import math, sys; from pathlib import Path; sys.path.insert(0, str(Path(__file__).resolve().parents[1])); from bl import *
w = Work("W04", "円環の堂", dict(operator="断面の回転", unit="6度ぶんの壁龕", interior="同心円の層", plan="回廊を一周して中庭へ、弧の段で屋根へ", structure="持ち送りの石積み"))
w.mat("sand", "limestone", (0.86, 0.62, 0.44), 2.2); w.mat("dark", "rock", (0.6, 0.47, 0.38), 2.0); w.mat("pave", "paving", (0.85, 0.72, 0.6), 2.0); w.mat("gold", None, (.8, .5, .12), rough=.3, metal=1); w.mat("flame", None, (1, .55, .2), glow=9); w.mat("basalt", "concrete", (.2, .19, .2), 1.5, .5)
TAU = 2 * math.pi
def spin(prof, m, a0=0, a1=TAU, n=72):                    # 断面 (半径, 高さ) を回した閉じた立体
    full = abs(a1 - a0 - TAU) < 1e-6; k = len(prof); q = n if full else n + 1
    vs = [(r * math.cos(a0 + (a1 - a0) * i / n), r * math.sin(a0 + (a1 - a0) * i / n), z) for i in range(q) for r, z in prof]
    fs = [(i * k + j, i * k + (j + 1) % k, ((i + 1) % q) * k + (j + 1) % k, ((i + 1) % q) * k + j) for i in range(n) for j in range(k)]
    return vs, fs + ([] if full else [tuple(range(k)), tuple(range(n * k, n * k + k))]), m
N = 60; st = TAU / N; R = 15.0; GATE = 3                    # 60 の刻みのうち3つを入口に空ける
g = GATE * st / 2; Z = .72                                 # 基壇の高さ
w.piece("terrace", spin([(4.2, 0), (4.2, Z), (R + 2.6, Z), (R + 2.6, Z - .16), (R + 2.9, Z - .2), (R + 2.9, .22), (R + 3.2, .14), (R + 3.2, 0)], "pave")); w.put("terrace")
outer = [(R, Z), (R + 1.0, Z), (R + .82, 2.2), (R + .95, 2.5), (R + .78, 3.55), (R + 1.35, 3.9), (R + 1.05, 4.15), (R, 4.15)]
w.piece("ringwall", spin(outer, "sand", g, TAU - g, 114)); w.put("ringwall")
w.piece("roofring", spin([(R - 3.35, 3.42), (R - 3.35, 3.62), (R - 2.9, 3.86), (R + .1, 4.1), (R + .1, 3.84), (R - 2.7, 3.55), (R - 2.7, 3.42)], "sand", g * .2, TAU - g * .2, 116)); w.put("roofring")
# 壁龕ひとつ: 両袖・台座・持ち送りの庇・灯
hw = (R - .32) * math.tan(st / 2)
w.piece("niche", block(R - .42, -hw, Z, R + .02, -hw + .2, 3.0, "sand"), block(R - .42, hw - .2, Z, R + .02, hw, 3.0, "sand"), block(R - .55, -hw, Z, R + .02, hw, Z + .42, "dark"), block(R - .3, -hw, 2.75, R + .02, hw, 3.0, "sand"), block(R - .46, -hw, 3.0, R + .02, hw, 3.18, "sand"), block(R - .66, -hw, 3.18, R + .02, hw, 3.42, "dark"), block(R - .7, -hw, 3.42, R + .02, hw, 3.86, "sand"),
        *[(lambda v: ([(R - .24 + x, y, z) for x, y, z in v[0]], v[1], v[2]))(spin(p, m, 0, TAU, 8)) for p, m in (([(0, Z + .42), (.2, Z + .42), (.16, 1.5), (.21, 1.75), (.09, 2.0), (.13, 2.15), (0, 2.38)], "basalt"),)], block(R - .5, -.04, Z + .42, R - .42, .04, Z + .5, "flame"))
w.piece("pillar", block(R - 3.2, -.24, Z, R - 2.72, .24, Z + .5, "sand"), solid([(R - 2.96 + .2 * math.cos(i * TAU / 8 + .39), .2 * math.sin(i * TAU / 8 + .39)) for i in range(8)], Z + .5, 2.9, "sand"), block(R - 3.24, -.32, 2.9, R - 2.68, .32, 3.16, "dark"), block(R - 3.24, -.58, 3.16, R - 2.68, .58, 3.44, "sand"))
for i in range(N):
    a = i * st
    if min(i, N - i) > 1: w.put("niche", rot=a)
    if i % 2 == 1 and min(i, N - i) > 0: w.put("pillar", rot=a)
# 門: 段と太い門柱。環の切れ目は環の厚みを見せる
for k in range(3): w.piece(f"step{k}", spin([(R + 3.0, 0), (R + 3.0, .24 * (3 - k)), (R + 3.25 + .34 * k, .24 * (3 - k)), (R + 3.25 + .34 * k, 0)], "dark", -g * .9, g * .9, 8)); w.put(f"step{k}")
for s in (-1, 1): w.piece("jamb%d" % s, spin([(R - .5, Z), (R - .5, 4.6), (R + 1.7, 4.6), (R + 1.7, Z)], "sand", s * g - .035, s * g + .035, 2), spin([(R - .7, 4.6), (R - .4, 5.3), (R + 1.4, 5.3), (R + 1.9, 4.6)], "dark", s * g - .05, s * g + .05, 2)); w.put("jamb%d" % s)
# 中央: 塔（上へ細る輪の積層）を柱で持ち上げ、下に円い地下堂を開ける
prof = [(2.3, 3.9)]
for k in range(12): r = 3.5 * math.cos(k / 12 * 1.36) ** .8; z = 3.6 + k * .62; prof += [(r, z), (r + .16, z + .12), (r + .1, z + .34), (r - .1, z + .5)]
top = [(.3, 11.4), (.62, 11.6), (.62, 11.85), (.12, 12.2), (.06, 13.2), (0, 13.4), (0, 10.9)] 
inside = [(2.25 * math.cos(t / 8 * math.pi / 2), 3.9 + 5.4 * math.sin(t / 8 * math.pi / 2)) for t in range(8, 0, -1)]
w.piece("tower", spin(prof + top[:5] + [(.02, 13.4), (.02, 9.4)] + inside, "sand", n=48)); w.put("tower")
w.piece("col", solid([(2.95 + .26 * math.cos(i * TAU / 8), .26 * math.sin(i * TAU / 8)) for i in range(8)], Z - .02, 3.1, "sand"), block(2.5, -.42, 3.1, 3.4, .42, 3.62, "dark"), block(2.62, -.34, Z - .02, 3.28, .34, Z + .3, "dark"))
for i in range(12): w.put("col", rot=(i + .5) * TAU / 12)
w.piece("deck", spin([(1.5, Z - .3), (1.5, Z), (4.3, Z), (4.3, Z - .3)], "pave")); w.put("deck")
w.piece("curb", spin([(1.5, Z), (1.5, Z + .5), (1.75, Z + .5), (1.75, Z)], "dark")); w.put("curb")
# 回廊の屋根へ上る、壁に沿った弧の段
S0 = 14 * st; n = 14; rise = (4.1 - Z) / n
for k in range(n): w.piece(f"arc{k}", spin([(R + .95, Z), (R + .95, Z + (k + 1) * rise), (R + 2.35, Z + (k + 1) * rise), (R + 2.35, Z)], "dark", S0 + k * .021, S0 + (k + 1) * .021 + .001, 1)); w.put(f"arc{k}")
w.piece("arcland", spin([(R - .05, 4.0), (R - .05, 4.12), (R + 2.35, 4.12), (R + 2.35, 3.7), (R + 1.3, 3.6)], "dark", S0 + n * .021, S0 + n * .021 + .14, 3), spin([(R + 1.6, Z), (R + 1.6, 3.8), (R + 2.35, 3.8), (R + 2.35, Z)], "sand", S0 + n * .021, S0 + n * .021 + .14, 3)); w.put("arcland")
for i in (8, 22, 38, 52): w.room(f"回廊の{i * 6}度", ((R - 1.6) * math.cos(i * st), (R - 1.6) * math.sin(i * st), Z))
w.room("塔の下の円堂", (2.1, 0.0, Z)); w.room("中庭", (-8, 0, Z)); w.room("回廊の屋根", ((R - 1.5) * math.cos(30 * st), (R - 1.5) * math.sin(30 * st), 3.98))
w.view("hero", (34, -19, 11), (0, 0, 3.4), 30); w.view("section", (0, -60, 6), (0, 0, 6), cut=60, ortho=39, expo=.6); w.view("inside", ((R - 1.6) * math.cos(-1.2), (R - 1.6) * math.sin(-1.2), Z + 1.6), ((R - 2.0) * math.cos(-.5), (R - 2.0) * math.sin(-.5), Z + 1.5), 19, expo=1.2)
w.view("inside2", (3.4, -2.2, Z + .75), (-.5, .4, 5.6), 16, expo=2.6); w.view("plan", (0, 0, 60), (0, .001, 0), cut=57.6, ortho=39)
w.finish((R + 5.2, 0, 0), sun=(36, 60), ground=(.42, .34, .24))
