"""W06 渡し場の斜路塔。作り方: 高さを角度の関数にした一枚の床を巻き上げる。階も廊下も分けず、床の幅の変化が部屋になる。"""
import math, sys; from pathlib import Path; sys.path.insert(0, str(Path(__file__).resolve().parents[1])); from bl import *
w = Work("W06", "渡し場の斜路塔", dict(operator="角度の関数で床を巻く", unit="10度ぶんの床の切片", interior="床の幅の変化", plan="一筆書きの斜路", structure="中央の芯からの片持ち"))
w.mat("white", "concrete", (1, .98, .94), 2.4, .6); w.mat("floor", "concrete", (.55, .52, .5), 2.0, .7); w.mat("coral", None, (.85, .2, .12), rough=.6); w.mat("yellow", None, (.9, .6, .08), rough=.6); w.mat("teal", None, (.04, .35, .38), rough=.6); w.mat("glass", None, (.5, .7, .72), glass=True); w.mat("steel", None, (.5, .52, .54), rough=.3, metal=.9); w.mat("lamp", None, (1, .9, .75), glow=8)
TURN, PER = 3.25, 36; N = int(TURN * PER); P = 3.35         # 巻き数、一周の刻み、一周で上がる高さ
RI = 2.6
def ro(t): return 7.4 + 1.9 * math.sin(t * .5 + .6) + 1.5 * max(0, math.sin(t * 1.5)) ** 3 - .06 * t   # 外周の半径。ふくらむ所が部屋になる
z = lambda t: .06 + P * t / (2 * math.pi) * (1 if t < 6.283 * (TURN - .25) else 1) if t < 6.283 * 3 else .06 + P * 3
A = [2 * math.pi * TURN * i / N for i in range(N + 1)]
pt = lambda t, r, h: (r * math.cos(t), r * math.sin(t), h)
def ribbon(sec, i0, i1, m):                               # 断面 sec(t)→[(r,z)] を角度に沿ってつなぐ
    vs = [pt(t, r, h) for t in A[i0:i1 + 1] for r, h in sec(t)]; k = len(sec(0)); n = i1 - i0
    return vs, [(i * k + j, i * k + (j + 1) % k, (i + 1) * k + (j + 1) % k, (i + 1) * k + j) for i in range(n) for j in range(k)] + [tuple(range(k)), tuple(range(n * k, n * k + k))], m
E = .1
w.piece("floor", ribbon(lambda t: [(RI - .1, z(t) - .42), (RI - .1, z(t)), (ro(t), z(t)), (ro(t), z(t) - .16)], 0, N, "floor")); w.put("floor")
w.piece("parapet", ribbon(lambda t: [(ro(t) - .02, z(t) - .3), (ro(t) - .02, z(t) + .98), (ro(t) + .2, z(t) + 1.02), (ro(t) + .2, z(t) - .34)], 2, N, "white")); w.put("parapet")
w.piece("inner", ribbon(lambda t: [(RI - .02, z(t)), (RI - .02, z(t) + .95), (RI + .12, z(t) + .95), (RI + .12, z(t))], 3, N - 3, "white")); w.put("inner")
# 芯: 三枚の薄い壁が床を貫く。色で階の代わりに向きを知らせる
for k, c in enumerate(("coral", "yellow", "teal")):
    a = k * 2.0944 + .5; w.piece("fin" + c, ([(math.cos(a) * r - math.sin(a) * s, math.sin(a) * r + math.cos(a) * s, h) for h in (0, P * 3 + 5.2 - k * .8) for r, s in ((.5, -.13), (RI + .02, -.13), (RI + .02, .13), (.5, .13))], [(0, 1, 2, 3), (4, 5, 6, 7), (0, 1, 5, 4), (1, 2, 6, 5), (2, 3, 7, 6), (3, 0, 4, 7)], c)); w.put("fin" + c)
# ふくらみの所だけガラスで囲って待合にする。壁を立てる場所は床の幅が決める
cir = lambda x, y, r, n=10: [(x + r * math.cos(6.2832 * i / n), y + r * math.sin(6.2832 * i / n)) for i in range(n)]
w.piece("seat", solid(cir(0, 0, .55, 12), 0, .1, "steel"), solid(cir(0, 0, .3, 12), .1, .36, "white"), solid(cir(0, 0, .8, 16), .36, .46, "coral")); w.piece("mullion", block(-.04, -.04, 0, .04, .04, 1, "steel"))
wide = [i for i in range(N + 1) if ro(A[i]) > 9.0 and A[i] < 6.283 * 2.9]; runs = []
for i in wide:
    if runs and i == runs[-1][-1] + 1: runs[-1].append(i)
    else: runs.append([i])
HH = 2.62
for q, r in enumerate(runs):
    if len(r) < 4: continue
    w.piece(f"pane{q}", ribbon(lambda t: [(ro(t) + .06, z(t) + 1.0), (ro(t) + .06, z(t) + HH), (ro(t) + .1, z(t) + HH), (ro(t) + .1, z(t) + 1.0)], r[0], r[-1], "glass")); w.put(f"pane{q}")
    w.piece(f"eave{q}", ribbon(lambda t: [(max(RI + 3.4, ro(t) - 3.2), z(t) + HH + .1), (ro(t) + .7, z(t) + HH + .0), (ro(t) + .7, z(t) + HH + .1), (max(RI + 3.4, ro(t) - 3.2), z(t) + HH + .24)], r[0], r[-1], "white")); w.put(f"eave{q}")
    for i in r: w.put("mullion", pt(A[i], ro(A[i]) + .08, z(A[i]) + .98), A[i], scale=(1, 1, HH - .95))
    m = A[r[len(r) // 2]]; w.room(f"待合{q + 1}", pt(m - .12, ro(m) - 2.6, z(m)))
    for d in (-.1, .13): w.put("seat", pt(m + d, ro(m + d) - 1.25, z(m + d) - .03), m)
# 支え: 床の外寄りを細い柱で受ける。上へ行くほど減る
w.piece("strut", solid(cir(0, 0, .09, 8), 0, 1, "steel"))
for i in range(6, N, 9):
    t = A[i]; r = ro(t) - .9; below = [A[j] for j in range(N + 1) if A[j] < t - 5 and abs((t - A[j]) % 6.2832) < .09 or A[j] < t - 5 and abs((t - A[j]) % 6.2832 - 6.2832) < .09]
    zb = max([z(b) for b in below if ro(b) > r], default=0); w.put("strut", pt(t, r, zb), scale=(1, 1, z(t) - .1 - zb))
w.piece("lamp", solid(cir(0, 0, .14), 0, .06, "lamp"))
for i in range(4, N - 36, 6): t = A[i + 36]; w.put("lamp", pt(t, RI + 1.7, z(t) - .47))
T = A[N]; w.piece("crow", solid(cir(0, 0, 3.6, 28), P * 3 + 3.1, P * 3 + 3.28, "white"), solid(cir(0, 0, 3.75, 28), P * 3 + 3.28, P * 3 + 3.34, "yellow")); w.put("crow")
w.piece("mural", ribbon(lambda t: [(ro(t) - .035, z(t) + .12), (ro(t) - .035, z(t) + .2 + .55 * abs(math.sin(t * 5)) ), (ro(t) - .02, z(t) + .2 + .55 * abs(math.sin(t * 5))), (ro(t) - .02, z(t) + .12)], 8, N - 8, "teal")); w.put("mural")
w.piece("pier", block(ro(0) - .3, -3.4, -.0, ro(0) + 9, -1.2, .06, "floor")); w.put("pier")
w.piece("water", block(ro(0) + 3, -14, -.01, ro(0) + 20, 12, .015, "teal")); w.put("water")
w.room("入口の広間", pt(.5, 5.5, z(.5))); w.room("展望の床", pt(6.283 * 3.12, 5, z(6.283 * 3.12)))
w.view("hero", (25, -21, 8.5), (0, 0, 5.6), 32); w.view("section", (0, -50, 7.2), (0, 0, 7.2), cut=50, ortho=29, expo=.7); w.view("inside", pt(6.283 + .15, 5.2, P + 1.7), pt(6.283 + 1.55, 6.6, P + 2.2), 17, expo=1.0); w.view("inside2", (0.4, 0.0, .6), (.1, .3, 9), 14, expo=1.4); w.view("plan", (0, 0, 60), (0, .001, 0), cut=60 - P * 2 - 1.2, ortho=28)
w.finish((ro(0) + 1.2, -2.2, .06), sun=(40, 110), ground=(.36, .34, .3))
