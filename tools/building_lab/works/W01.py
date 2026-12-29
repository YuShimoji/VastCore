"""W01 環状窯の煉瓦工場。作り方: 断面を閉じた道に沿って押し出し、同じ「一室ぶん」を道に並べる。"""
import math, sys; from pathlib import Path; sys.path.insert(0, str(Path(__file__).resolve().parents[1])); from bl import *
w = Work("W01", "環状窯の煉瓦工場", dict(operator="断面の掃引", unit="焼成室ひとつ（道の一区間）", interior="掃引した断面の空洞", plan="端の無い環", structure="ヴォールトと控え壁"))
w.mat("brick", "brick", (0.95, 0.72, 0.6), 1.3); w.mat("soot", "brick2", (0.55, 0.42, 0.36), 1.2); w.mat("earth", "rock", (0.75, 0.6, 0.48), 3); w.mat("board", "plank", (0.75, 0.66, 0.56), 2.2); w.mat("tile", "tile", (0.9, 0.75, 0.68), 1.6); w.mat("iron", None, (0.09, 0.08, 0.08), rough=0.5, metal=0.7)
L, R, N = 18.0, 6.2, 5                                     # 直線部の長さ、中心線の半径、半円の分割室数
IN, OUTR, TOP = 1.55, 2.75, 3.5                            # 空洞の半幅、外法、焚き床の高さ
SPR = 1.15                                                # 迫元の高さ
def at(s):                                                # 道のり→位置と接線（競技場形、反時計回り）
    a = math.pi * R; P = 2 * L + 2 * a; s %= P
    if s < L: return Vector((-L / 2 + s, -R, 0)), 0.0
    if s < L + a: t = (s - L) / R - math.pi / 2; return Vector((L / 2 + R * math.cos(t), R * math.sin(t), 0)), t + math.pi / 2
    if s < 2 * L + a: return Vector((L / 2 - (s - L - a), R, 0)), math.pi
    t = (s - 2 * L - a) / R + math.pi / 2; return Vector((-L / 2 + R * math.cos(t), R * math.sin(t), 0)), t + math.pi / 2
arch = lambda n, hw, spr: [(-hw, 0)] + [(-hw * math.cos(math.pi * i / n), spr + hw * math.sin(math.pi * i / n)) for i in range(n + 1)] + [(hw, 0)]
def ring(section, s0, s1, n, m, close=True, flip=1):       # 断面（道の左が正）を掃引した閉じた立体
    vs, fs, k = [], [], len(section)
    for i in range(n + 1):
        p, h = at(s0 + (s1 - s0) * i / n); nrm = Vector((-math.sin(h), math.cos(h), 0))
        vs += [p + nrm * a + Vector((0, 0, z)) for a, z in section]
    for i in range(n):
        for j in range(k): fs.append((i * k + j, i * k + (j + 1) % k, (i + 1) * k + (j + 1) % k, (i + 1) * k + j))
    fs += [tuple(range(k)), tuple(range(n * k, n * k + k))]; return vs, fs, m
P = 2 * L + 2 * math.pi * R; ROOMS = 14; seg = P / ROOMS; DOOR = 0.62
a = arch(10, IN, SPR); mid = [(-IN, 0)] + a[1:-1] + [(IN, 0)]
left = [p for p in a if p[0] >= -1e-6]; right = [p for p in a if p[0] <= 1e-6]
# 外側（道の右が外周）: 戸口の区間だけ外壁を抜き、戸口の上は低い迫りで受ける
inner = left[::-1] + [(0, TOP), (OUTR, TOP), (OUTR, 0)]; outer = [(-OUTR, 0), (-OUTR - 0.0, TOP), (0, TOP)] + right[::-1]
over = [(-OUTR, 2.02), (-OUTR, TOP), (0, TOP)] + [p for p in right[::-1] if p[1] >= 2.0] + [(-IN * 0.985, 2.02)]
for r in range(ROOMS):                                    # 一室ぶん: 内周壁＋外周壁2枚＋戸口まぐさ＋床
    s0 = r * seg; m = s0 + seg / 2; n = f"chamber{r}" if at(s0)[1] != at(s0 + seg)[1] or r in (0,) else "chamber%d" % r
    w.piece(n, ring(inner, s0, s0 + seg, 6, "soot"), ring(outer, s0, m - DOOR, 3, "brick"), ring(outer, m + DOOR, s0 + seg, 3, "brick"), ring(over, m - DOOR, m + DOOR, 2, "brick"), ring([(-OUTR - .3, -0.3), (-OUTR - .3, 0.02), (OUTR, 0.02), (OUTR, -0.3)], s0, s0 + seg, 6, "earth")); w.put(n)
    p, h = at(s0); o = Vector((math.sin(h), -math.cos(h), 0))   # 控え壁は同じ部品を室の境に置く
    if "but" not in w.meshes: w.piece("but", ([(-.35, 0, 0), (.35, 0, 0), (.35, -1.25, 0), (-.35, -1.25, 0), (-.35, 0, 3.1), (.35, 0, 3.1)], [(0, 1, 2, 3), (0, 4, 5, 1), (3, 2, 5, 4), (0, 3, 4), (1, 5, 2)], "brick"))
    w.put("but", p + o * (OUTR - 0.02), h)
    if r % 2 == 0: w.room(f"焼成室{r + 1}", at(m)[0])
# 中庭側を煙道の塊で埋め、上を焚き床にする
def slab(pts, z0, z1, m): n = len(pts); return [(x, y, z0) for x, y in pts] + [(x, y, z1) for x, y in pts], [tuple(range(n)), tuple(range(n, 2 * n))] + [(i, (i + 1) % n, n + (i + 1) % n, n + i) for i in range(n)], m
core = [(at(P * i / 56)[0] + Vector((-math.sin(at(P * i / 56)[1]), math.cos(at(P * i / 56)[1]), 0)) * (OUTR - 0.02)).to_2d() for i in range(56)]
w.piece("core", slab(core, 0, TOP, "brick")); w.put("core")
oct_ = lambda r, k=8: [(r * math.cos(2 * math.pi * (i + .5) / k), r * math.sin(2 * math.pi * (i + .5) / k)) for i in range(k)]
def taper(r0, r1, z0, z1, m, k=8): vs, fs, mm = slab(oct_(1, k), z0, z1, m); return [(x * (r0 if z == z0 else r1), y * (r0 if z == z0 else r1), z) for x, y, z in vs], fs, mm
w.piece("stack", taper(1.5, 1.45, TOP, TOP + 2.4, "brick"), taper(1.15, .82, TOP + 2.4, 24, "brick"), taper(1.0, 1.12, 23.2, 24.2, "soot"), taper(.95, .95, 24.2, 24.6, "brick"), taper(1.24, 1.24, 14.6, 15.0, "soot")); w.put("stack")
cap = slab([(.16 * math.cos(i * math.pi / 4), .16 * math.sin(i * math.pi / 4)) for i in range(8)], 0, .12, "iron"); w.piece("feed", cap)   # 投炭口の蓋
for r in range(ROOMS * 3): p, h = at((r + .5) * seg / 3); w.put("feed", p + Vector((0, 0, TOP - .01)))
# 焚き床の上屋: 柱と梁の架構を道に沿って放射に置く
def bar(a, b, t, m):                                      # 二点を結ぶ角材
    a, b = Vector(a), Vector(b); d = (b - a).normalized(); s = d.cross(Vector((0, 0, 1))); s = s.normalized() if s.length > .1 else Vector((1, 0, 0)); u = s.cross(d); c = [s * x * t / 2 + u * y * t / 2 for x, y in ((-1, -1), (1, -1), (1, 1), (-1, 1))]
    return [a + k for k in c] + [b + k for k in c], [(0, 1, 2, 3), (4, 5, 6, 7), (0, 1, 5, 4), (1, 2, 6, 5), (2, 3, 7, 6), (3, 0, 4, 7)], m
EO, EH, RH = -4.1, 2.3, 4.7                                # 軒の出、軒高、棟側の高さ
w.piece("frame", bar((0, -2.5, 0), (0, -2.5, EH + .35), .2, "board"), bar((0, 2.6, 0), (0, 2.6, 4.1), .2, "board"), bar((0, EO, EH - .35), (0, 4.6, RH), .2, "board"), bar((0, -2.5, EH - .3), (0, 2.6, EH - .3), .16, "board"), bar((0, -2.5, 1.2), (0, -1.1, EH - .3), .1, "board"))
for r in range(ROOMS): p, h = at(r * seg); w.put("frame", p + Vector((0, 0, TOP)), h)
rs = lambda d: [(EO - d, TOP + EH - .35 + .12), (EO - d, TOP + EH - .35 + .2), (4.75, TOP + RH + .2), (4.75, TOP + RH + .12)]
w.piece("roof", ring([(a, z) for a, z in rs(0)], 0, P, 72, "tile")); w.put("roof")
w.piece("lid", slab([tuple(x) for x in [(at(P * i / 56)[0] + Vector((-math.sin(at(P * i / 56)[1]), math.cos(at(P * i / 56)[1]), 0)) * 4.6).to_2d() for i in range(56)]], TOP + RH + .1, TOP + RH + .22, "board")); w.put("lid")
for r in range(ROOMS):                                    # 風よけの板壁は一室おき。間は開けて熱を逃がす
    if r % 2: w.piece(f"wind{r}", ring([(-2.62, TOP), (-2.62, TOP + 1.9), (-2.56, TOP + 1.9), (-2.56, TOP)], r * seg + .1, (r + 1) * seg - .1, 4, "board")); w.put(f"wind{r}")
# 斜路: 土を盛った一本の坂で焚き床へ上がる（荷車のため階段にしない）
p, h = at(L * .5 - 0); x0 = -L / 2 + seg * 1.0 + .5; ln = 14.5
w.piece("ramp", ([(0, 0, 0), (0, -1.9, 0), (ln, -1.9, 0), (ln, 0, 0), (ln, 0, TOP), (ln, -1.9, TOP), (ln + 1.9, 0, TOP), (ln + 1.9, -1.9, TOP), (ln + 1.9, 0, 0), (ln + 1.9, -1.9, 0)], [(0, 1, 5, 4), (4, 5, 7, 6), (0, 4, 6, 8), (1, 9, 7, 5), (6, 7, 9, 8), (0, 8, 9, 1)], "earth"))
w.put("ramp", (x0 - 17.3, -R - OUTR - 1.6, 0)); w.piece("bridge", slab([(0, 0), (1.9, 0), (1.9, 1.75), (0, 1.75)], TOP - .22, TOP, "board")); w.put("bridge", (x0 - 17.3 + ln, -R - OUTR - 1.7, 0))
w.room("焚き床", at(L * .5)[0] + Vector((0, .6, TOP))); w.room("焚き床の奥", at(1.6 * L + math.pi * R)[0] + Vector((0, 0, TOP)))
w.view("hero", (-25, -31, 9), (0, 0, 6.6), 30); w.view("section", (0, -60, 9.0), (0, 0, 9.0), cut=60, ortho=36, expo=1.6); w.view("inside", tuple(at(1.2)[0] + Vector((0, .3, 1.6))), tuple(at(9)[0] + Vector((0, 0, 1.5))), 20, expo=4.6)
w.view("inside2", (6.5, -7.4, TOP + 1.6), (13.5, 1.5, TOP + 1.5), 20, expo=2.0); w.view("plan", (0, 0, 60), (0, .001, 0), cut=58.6, ortho=34, expo=.2)
w.finish((x0 - 18.5, -R - OUTR - 2.5, 0))
