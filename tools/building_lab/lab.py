"""建物制作の外側（描画後の並べ・比較・一覧ページ）。uv run --offline --no-project --with pillow --with numpy python tools/building_lab/lab.py <命令>
  show W01 --stage 階段 --ask "stair landing"   自分の絵の横に、まだ見ていない世界の写真を並べる。作業中の確認はこれで行う
  drift                                        周をまたいで形式が固まっていないかを測る（固まっていれば終了コード1）
  blind                                        独立判定に渡す、名前と周を伏せた一覧画像を作る
  page                                         生成ページ（index.html）を作る"""
import argparse, html, itertools, json, random, re, sys
from pathlib import Path

import numpy as np
from PIL import Image, ImageDraw

HERE = Path(__file__).resolve().parent; sys.path.insert(0, str(HERE.parent / "world_refs"))
import world
OUT = Path("D:/AI-Runs/VastCore/building-lab"); LOOPS = json.loads((HERE / "loops.json").read_text(encoding="utf-8"))
WORKS = [w for l in LOOPS for w in l["works"]]; LOOP = {w: i for i, l in enumerate(LOOPS) for w in l["works"]}
CONTROL = {"W03と、5階建て・青・一列追加": 0.134, "W02と、8構面・別色": 0.101}   # 2026-12-30 に実測。features か描画条件を変えたら測り直す
rep = lambda w: json.loads((OUT / w / "report.json").read_text(encoding="utf-8"))


def show(w, stage, ask):
    refs, notes = world.glance(ask, stage, w, 3); r = rep(w); mine = [OUT / w / f"{v}.jpg" for v in r["views"][:4]]
    im = Image.new("RGB", (1200, 840), "white"); d = ImageDraw.Draw(im)
    for i, f in enumerate(mine): t = Image.open(f); t.thumbnail((400, 270)); im.paste(t, ((i % 2) * 400, (i // 2) * 275))
    for i, x in enumerate(refs): t = Image.open(world.STORE / "img" / (x["id"] + ".jpg")); t.thumbnail((395, 262)); im.paste(t, (803, 16 + i * 280)); d.text((805, 2 + i * 280), x["id"], fill="black")
    out = OUT / w / "beside-world.jpg"; im.save(out, quality=86); print(out, *[f'{x["id"]} {x["title"]}' for x in refs], *notes, sep="\n  ")


def features(w):
    """見た目と形の特徴。色は外観の色の分布、輪郭は外観の濃淡の向き、形は寸法比・斜め面・向きの散らばり。"""
    r = rep(w); f = []
    im = Image.open(OUT / w / "hero.jpg").convert("RGB").resize((180, 120)); a = np.asarray(im, float) / 255; sky = np.abs(a - a[4, 4]).sum(2) > .16
    h = np.histogramdd(a[sky], bins=(4, 4, 4), range=((0, 1),) * 3)[0].ravel(); col = np.sqrt(h / h.sum())
    g = a.mean(2); gy, gx = np.gradient(g); m = np.hypot(gx, gy); e = np.histogram(np.arctan2(gy, gx) % np.pi, bins=12, range=(0, np.pi), weights=m)[0]; edge = np.sqrt(e / e.sum())
    x, y, z = r["size"]; form = np.array([z / max(x, y), min(x, y) / max(x, y), r["slant"], r["direction_entropy"] / 3.5, min(1, np.log10(r["placed"]) / 3.5), r["tris_unique"] / r["tris"]])
    return col, edge, form


def distance(a, b):
    hel = lambda p, q: float(np.sqrt(max(0, 1 - (p * q).sum()))); return dict(色=hel(a[0], b[0]), 輪郭=hel(a[1], b[1]) * 3, 形=float(np.sqrt(((a[2] - b[2]) ** 2).mean())) * 2)


def drift():
    F = {w: features(w) for w in WORKS}; bad, rows = [], []; D = {(a, b): distance(F[a], F[b]) for a, b in itertools.combinations(WORKS, 2)}
    tot = {k: sum(v.values()) / 3 for k, v in D.items()}; near = lambda w, pool: min((tot[tuple(sorted((w, o)))], o) for o in pool if o != w)
    base = max(CONTROL.values())                           # 同じ作り方で色と規模だけ変えた対照の距離。これ以下なら固定化
    for w in WORKS:
        r = rep(w); prev = [o for o in WORKS if LOOP[o] < LOOP[w]]; same = [o for o in prev if sum(rep(o)["method"][k] == r["method"][k] for k in r["method"])]
        n = near(w, prev) if prev else (None, None); src = (HERE / "works" / f"{w}.py").read_text(encoding="utf-8")
        copied = [o for o in prev if len(set(lines(src)) & set(lines((HERE / "works" / f"{o}.py").read_text(encoding="utf-8")))) > 0.08 * len(lines(src))]
        rows.append(dict(work=w, loop=LOOP[w] + 1, nearest=n[1], distance=n[0] and round(n[0], 3), same_method=same, copied_code=copied, rooms=f'{len(r["walk"]["reached"])}/{len(r["walk"]["reached"]) + len(r["walk"]["missed"])}', floating=len(r["floating"])))
        if n[0] is not None and n[0] <= base: bad.append(f"{w} が {n[1]} に近すぎる（{n[0]:.3f}、色違いの対照 {base:.3f}）")
        if same: bad.append(f"{w} の作り方の札が {same} と重なる")
        if copied: bad.append(f"{w} のコードが {copied} の写し")
        if r["walk"]["missed"]: bad.append(f'{w} に着けない部屋 {r["walk"]["missed"]}')
        if r["floating"]: bad.append(f'{w} に宙に浮いた部品 {r["floating"]}')
    code = (HERE / "bl.py").read_text(encoding="utf-8"); style = re.findall(r"def (\w*(?:wall|roof|window|door|stair|column|facade)\w*)", code)
    if style: bad.append(f"共通部に建物の部位が入った {style}")
    res = dict(same_method_control=round(base, 3), works=rows, violations=bad); (OUT / "drift.json").write_text(json.dumps(res, ensure_ascii=False, indent=1), encoding="utf-8")
    for r in rows: print(r)
    for b in bad: print("×", b)
    return bad


def lines(s): return [l.strip() for l in s.splitlines() if len(l.strip()) > 40 and not l.startswith(("import", '"""'))]


def blind():
    order = WORKS[:]; random.Random(7).shuffle(order); im = Image.new("RGB", (1200, 230 * len(order)), "white"); d = ImageDraw.Draw(im)
    for i, w in enumerate(order):
        for j, v in enumerate(("hero", "section", "inside", "inside2")): t = Image.open(OUT / w / f"{v}.jpg").resize((292, 195)); im.paste(t, (30 + j * 293, i * 230 + 16))
        d.text((8, i * 230 + 100), "ABCDEFGHIJKL"[i], fill="black")
    im.save(OUT / "blind.jpg", quality=84); (OUT / "blind-key.json").write_text(json.dumps(dict(zip("ABCDEFGHIJKL", order)))); print(OUT / "blind.jpg")


if __name__ == "__main__":
    sys.stdout.reconfigure(encoding="utf-8"); p = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter); p.add_argument("c", choices=["show", "drift", "blind", "page"]); p.add_argument("work", nargs="?"); p.add_argument("--stage", default=""); p.add_argument("--ask", default="")
    a = p.parse_args()
    if a.c == "show": show(a.work, a.stage, a.ask)
    elif a.c == "drift": sys.exit(1 if drift() else 0)
    elif a.c == "blind": blind()
    else: import page; page.write(LOOPS, rep, OUT, world)
