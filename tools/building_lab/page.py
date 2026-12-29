"""生成ページ。報告値と台帳から組み立てる。文を直す時はここ、数は report.json と drift.json が正本。"""
import html, json
e = html.escape
CSS = """:root{--ink:#23201f;--paper:#f4f2ee;--cut:#565050;--line:#cfc9c0;--mark:#a8412a}*{box-sizing:border-box}body{margin:0;background:var(--paper);color:var(--ink);font:16px/1.75 "Yu Gothic","Hiragino Sans",Meiryo,sans-serif}
main,header{width:min(1240px,100% - 48px);margin:auto}header{padding:44px 0 20px}h1{font-size:2.1rem;line-height:1.3;margin:0 0 8px}h2{font-size:1.45rem;margin:64px 0 12px;padding-top:14px;border-top:3px solid var(--ink)}h3{font-size:1.25rem;margin:0}p{max-width:46em;margin:.5em 0}
.work{display:grid;grid-template-columns:repeat(12,1fr);gap:8px;margin:28px 0 52px}.work figure{margin:0}.work img{width:100%;display:block;background:#c8d0d8}.a{grid-column:span 7}.b{grid-column:span 5;display:grid;gap:8px;align-content:start}.c{grid-column:span 6}.t{grid-column:span 12;display:grid;grid-template-columns:1fr 1fr;gap:8px 36px;padding-top:6px}
figcaption{font-size:.82rem;color:#5b5552}dl{display:grid;grid-template-columns:auto 1fr;gap:2px 14px;margin:8px 0;font-size:.92rem}dt{color:#6b645f}dd{margin:0}ul{margin:8px 0;padding-left:1.2em;font-size:.92rem}a{color:var(--mark)}
.scroll{overflow-x:auto}table{border-collapse:collapse;font-size:.92rem;font-variant-numeric:tabular-nums;min-width:760px}th,td{border-bottom:1px solid var(--line);padding:7px 12px;text-align:left;vertical-align:top}th{font-weight:700}td.n{text-align:right}.bad{color:var(--mark);font-weight:700}
@media(max-width:760px){.a,.b,.c{grid-column:span 12}.t{grid-template-columns:1fr}h1{font-size:1.6rem}}"""


def write(loops, rep, out, world):
    obs = world.rows(); drift = json.loads((out / "drift.json").read_text(encoding="utf-8")); near = {w["work"]: w for w in drift["works"]}; bad, _ = world.health()
    H = [f'<!doctype html><html lang="ja"><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1"><title>建物の制作ループ</title><style>{CSS}</style><header><h1>内部まで歩ける建物、7棟</h1><p>周ごとに作り方を総入れ替えし、寸法と検査の要領だけを次へ渡した。宣言した部屋すべてに、入口から人の体格で歩いて着けることを確かめてある。見た目の採否は未判定。</p></header><main>']
    for l in loops:
        H.append(f'<h2>{e(l["name"])}</h2><p>前から持ち込んだもの: {e(l["carry"])}</p>')
        for w in l["works"]:
            r = rep(w); m = r["method"]; k = near[w]; pic = lambda v, c: f'<figure><a href="{w}/{v}.jpg"><img loading="lazy" src="{w}/{v}.jpg" alt="{e(r["title"])} {c}"></a><figcaption>{c}</figcaption></figure>'
            refs = "".join(f'<li><a href="{e(o["page"])}">{e(o["place"])}</a>（{e(o["by"] or "作者不詳")}、{e(o["license"])}）{e(o["saw"])}<br>→ {e(u["how"])}</li>' for o in obs for u in o["used"] if u["work"] == w)
            H.append(f'<section class="work"><div class="a">{pic("hero", "外観")}</div><div class="b">{pic("section", "断面（切り口を墨で塗る）")}{pic("plan", "平面")}</div><div class="c">{pic("inside", "内部")}</div><div class="c">{pic("inside2", "内部の別の場所")}</div><div class="t"><div><h3>{e(r["title"])}</h3><dl><dt>形の出し方</dt><dd>{e(m["operator"])}</dd><dt>繰り返す単位</dt><dd>{e(m["unit"])}</dd><dt>内部の出し方</dt><dd>{e(m["interior"])}</dd><dt>動線</dt><dd>{e(m["plan"])}</dd><dt>支え方</dt><dd>{e(m["structure"])}</dd><dt>歩ける床</dt><dd>{r["walk"]["area"]:.0f} m²、部屋 {k["rooms"]}</dd><dt>ファイル</dt><dd><a href="{w}/{w}.glb">GLB</a>　<a href="{w}/{w}.fbx">FBX</a></dd></dl></div><div><strong>世界から取った理由と、変えた所</strong><ul>{refs}</ul></div></div></section>')
    H.append('<h2>量産の費用</h2><p>「実データ」は保存する三角形の数で、同じ部品を何度置いても増えない。床1 m² あたりで比べると、面の部品と材の組立が安く、掘る方式は一棟ごとに新しい形を持つので高い。</p><div class="scroll"><table><tr><th>作品</th><th>部品の種類</th><th>置いた数</th><th>実データ</th><th>表示</th><th>実データ／床 m²</th><th>作る時間（描画を除く）</th></tr>')
    for w in near: r = rep(w); H.append(f'<tr><td>{e(r["title"])}</td><td class="n">{r["pieces"]}</td><td class="n">{r["placed"]:,}</td><td class="n">{r["tris_unique"]:,}</td><td class="n">{r["tris"]:,}</td><td class="n">{r["tris_unique"] / r["walk"]["area"]:.1f}</td><td class="n">{r["build_seconds"]} 秒</td></tr>')
    H.append(f'</table></div><h2>形式は固まっていないか</h2><p>物差しの確認として、集合住宅と高床の小屋を「同じ作り方のまま、色と規模だけ変えた」対照を作った。その距離は {drift["same_method_control"]} 以下。前の周の作品との距離がこれ以下なら固定化とみなす。</p><div class="scroll"><table><tr><th>作品</th><th>前の周で最も近い作品</th><th>距離</th><th>作り方の重なり</th></tr>')
    for w, k in near.items():
        if k["nearest"]: H.append(f'<tr><td>{e(rep(w)["title"])}</td><td>{e(rep(k["nearest"])["title"])}</td><td class="n">{k["distance"]}</td><td>{"、".join(k["same_method"]) or "無し"}</td></tr>')
    H.append('</table></div><p>別の AI に名前と周を伏せた9棟の画像（7棟と対照2棟）だけを渡した。同じ仕組みと答えたのは対照の2組だけで、どちらも確信は「高」。同時に、塗り分けの腰壁が集合住宅から丘の住まいへ移っていること、白い発光体がどの室内にもあること、居室が空であることを指摘した。腰壁と空室はその後に直した。直した後の版は、同じ判定をまだ受けていない。</p><h2>残っている欠点</h2><ul>')
    H += [f'<li class="bad">{e(b)}</li>' for b in bad + drift["violations"]]
    H.append('<li>汚れ・摩耗・材の取り合いの見切りが無い。家具は箱の組合せの段階。</li><li>Unity への読み込みと負荷は未確認。</li></ul></main></html>'); (out / "index.html").write_text("".join(H), encoding="utf-8"); print(out / "index.html")
