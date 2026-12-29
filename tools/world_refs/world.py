"""世界の参照を、取る→言葉にする→使う→捨てる で回す（どの制作作業からも呼べる）。
実行: uv run --offline --no-project --with pillow python tools/world_refs/world.py <命令>

  seed [-n 6]                                      次に調べる建物・構造の種類を、まだ引いていない所から引く
  ask "granary raised floor" --stage 床 --for W01  問いで取りに行き、一覧画像を作る（-k 件数）
  eat <id> --saw "何が・なぜ効くか" --place 土地    見た特徴を自分の言葉にする（これが無い参照は使えない）
  use <id> --work W01 --as "どこにどう変えて使ったか"
  pin <url> --saw "..." --place ...                Pinterest・Instagram など保存できない場所で人が見たもの（URLと言葉だけ）
  now <tag>                                        写真SNSの今の流れへのリンク（画像は保存しない）
  health [--work W01]                              偏り・溜め込み・使い回しを調べる（違反があれば終了コード1）
  purge                                            期限の切れた画像と、使い切った参照を捨てる

守ること
- 保存する画像は、許諾が機械で読めるもの（CC0・PD・CC BY・CC BY-SA）の縮小版だけ。14日で消す。リポジトリには入れない。
- Pinterest は規約で自動抽出と取得情報の保存を禁じている（2026-12-30 確認、policy.pinterest.com/en/developer-guidelines）。自動で触らない。
- 一つの参照は2作品まで。一作品の中で一つの参照が占める割合は4割まで。写しではなく、理由を取り出す。
"""
import argparse, collections, datetime as dt, hashlib, html, io, json, random, re, sys, threading, time, urllib.error, urllib.parse, urllib.request
from concurrent.futures import ThreadPoolExecutor
from pathlib import Path

HERE = Path(__file__).resolve().parent
OBS = HERE / "observations.jsonl"                       # 言葉だけ。リポジトリで共有する
STORE = Path("D:/AI-Runs/VastCore/world-refs")          # 画像と一時の記録。端末ごと
SHELF, SEEN, KINDS = STORE / "shelf.json", STORE / "seen.txt", STORE / "kinds.json"
TTL_DAYS, MAX_WORKS, MAX_SHARE, MIN_PLACES, MAX_OBS = 14, 2, 0.4, 3, 240
UA = {"User-Agent": "world-refs/0.1 (non-commercial research client)"}
OPEN = ("cc0", "pdm", "by", "by-sa")


def now():
    return dt.datetime.now().replace(microsecond=0)


REST = STORE / "rest.json"                              # 呼びすぎと言われた相手を休ませる
_gate, _last = collections.defaultdict(threading.Lock), {}


def get(url, raw=False, timeout=25):
    host = ".".join(urllib.parse.urlsplit(url).netloc.split(".")[-2:])
    with _gate[host]:                                   # 同じ相手には一本ずつ、間を空けて
        until = load(REST, {}).get(host, 0)
        if 0 < until - time.time() < 20: time.sleep(until - time.time())
        if time.time() < until: raise RuntimeError(f"{host} は休止中（あと {int(until - time.time())} 秒）")
        time.sleep(max(0, _last.get(host, 0) + (1.5 if "wiki" in host else 0.7) - time.time()))
        try:
            with urllib.request.urlopen(urllib.request.Request(url, headers=UA), timeout=timeout) as r:
                body = r.read()
        except urllib.error.HTTPError as e:
            if e.code in (429, 503):
                wait = e.headers.get("Retry-After", ""); save(REST, {**load(REST, {}), host: time.time() + max(60, int(wait) if wait.isdigit() else 120)})
            raise
        finally:
            _last[host] = time.time()
    return body if raw else json.loads(body.decode("utf-8", "replace"))


def q(**kw):
    return urllib.parse.urlencode(kw)


def load(p, default):
    return json.loads(p.read_text(encoding="utf-8")) if p.exists() else default


def save(p, v):
    p.parent.mkdir(parents=True, exist_ok=True)
    p.write_text(json.dumps(v, ensure_ascii=False, indent=1), encoding="utf-8")


def rows():
    return [json.loads(l) for l in OBS.read_text(encoding="utf-8").splitlines() if l.strip()] if OBS.exists() else []


def write_rows(rs):
    # 台帳も太らせない。使い切った古い行から落とす
    if len(rs) > MAX_OBS:
        spent = [r for r in rs if len({u["work"] for u in r["used"]}) >= MAX_WORKS]
        drop = {id(r) for r in (spent + rs)[:len(rs) - MAX_OBS]}
        rs = [r for r in rs if id(r) not in drop]
    OBS.write_text("".join(json.dumps(r, ensure_ascii=False) + "\n" for r in rs), encoding="utf-8")


# ---- 供給元。返す形はどれも {id,title,by,license,page,thumb,source,hint}
def openverse(text, rng):
    words = text.split()
    for n in range(len(words), 0, -1):                                     # 一致が少ない問いは、後ろの語から緩める
        url = "https://api.openverse.org/v1/images/?" + q(q=" ".join(words[:n]), license=",".join(OPEN), page_size=20)
        first = get(url)
        if first.get("result_count", 0) >= 12 or n == 1: break
    page = rng.randint(1, max(1, min(first.get("page_count", 1), 6)))      # 上位の定番だけを見続けない
    res = first if page == 1 else get(url + "&page=%d" % page)
    return [dict(id="ov-" + r["id"][:8], title=r["title"] or "", by=r.get("creator") or "", license=f'{r["license"]} {r.get("license_version") or ""}'.strip(),
                 page=r["foreign_landing_url"], thumb=r["thumbnail"], source="openverse/" + r["source"],
                 hint=", ".join(t["name"] for t in (r.get("tags") or [])[:6])) for r in res.get("results", [])]


def europeana(text, rng):
    base = "https://api.europeana.eu/record/v2/search.json?" + q(wskey="api2demo", query=text, rows=20, reusability="open", media="true", qf="TYPE:IMAGE")
    res = get(base); n = res["totalResults"]
    if n > 20: res = get(base + "&start=%d" % rng.randint(1, min(n - 19, 200)))
    return [dict(id="eu-" + hashlib.md5(i["id"].encode()).hexdigest()[:8], title=(i.get("title") or [""])[0], by=(i.get("dcCreator") or [""])[0],
                 license=i["rights"][0].rstrip("/").split("/", 4)[-1], page=i["guid"].split("?")[0], thumb=i["edmPreview"][0],
                 source="europeana", hint=", ".join(i.get("country") or [])) for i in res.get("items", []) if i.get("edmPreview")]


COMMONS = "https://commons.wikimedia.org/w/api.php?"
INFO = dict(prop="imageinfo", iiprop="url|extmetadata", iiurlwidth=500, format="json")


def _files(d, source, hints={}):
    out = []
    for p in d.get("query", {}).get("pages", {}).values():
        if not p.get("imageinfo") or not re.search(r"\.(jpe?g|png|tiff?)$", p["title"], re.I): continue
        i = p["imageinfo"][0]; m = i["extmetadata"]; lic = m.get("LicenseShortName", {}).get("value", "")
        if re.match(r"(CC0|Public domain|CC BY(-SA)? )", lic):
            out.append(dict(id="wc-%s" % p["pageid"], title=p["title"][5:], by=re.sub("<[^>]+>", "", m.get("Artist", {}).get("value", "")).strip()[:60], license=lic,
                            page=i["descriptionurl"], thumb=i["thumburl"], source=source, hint=hints.get(p["title"], "")))
    return out


def commons(text, rng):
    """検索ではなく分類をたどる。全文検索は混むと落ち、分類は人が並べた物なので外れが少ない。"""
    words = text.split(); cats = []
    for n in range(len(words), 0, -1):
        d = get(COMMONS + q(action="query", list="allcategories", acprefix=" ".join(words[:n]).capitalize(), aclimit=60, acmin=3, format="json"))
        cats = [c["*"] for c in d["query"]["allcategories"]]
        if cats: break
    out = []
    for c in rng.sample(cats, min(3, len(cats))):
        out += _files(get(COMMONS + q(action="query", generator="categorymembers", gcmtitle="Category:" + c, gcmtype="file", gcmlimit=30, **INFO)), "commons", {})
    return out


def wikidata(text, rng):
    """名前の付いた種類の実例を、国を散らして引く。種類の名前と一致しない問いでは何も返さない。"""
    out = {}
    for n in range(len(text.split()), 0, -1):
        name = " ".join(text.split()[:n])
        hit = [h for h in get("https://www.wikidata.org/w/api.php?" + q(action="wbsearchentities", search=name, language="en", limit=3, format="json"))["search"] if h.get("label", "").lower() == name.lower()]
        if not hit: continue
        sp = 'SELECT ?p ?c WHERE{?x wdt:P31/wdt:P279* wd:%s; wdt:P18 ?p. OPTIONAL{?x wdt:P17/rdfs:label ?c. FILTER(LANG(?c)="en")}} LIMIT 400' % hit[0]["id"]
        b = get("https://query.wikidata.org/sparql?" + q(format="json", query=sp))["results"]["bindings"]
        rng.shuffle(b); seen = set()
        for x in b:
            c = x.get("c", {}).get("value", "?")
            if c not in seen or len(b) < 12: seen.add(c); out["File:" + urllib.parse.unquote(x["p"]["value"].split("/")[-1]).replace("_", " ")] = c
        break
    names = list(out)[:20]
    return _files(get(COMMONS + q(action="query", titles="|".join(names), **INFO)), "wikidata", out) if names else []


SOURCES = {"openverse": openverse, "commons": commons, "europeana": europeana, "wikidata": wikidata}


def fetch(text, k, stage, work, rng=None):
    """まだ誰にも見せていない参照を k 件。供給元は最近使っていない順。落ちた元は理由を返して次へ進む。"""
    from PIL import Image
    rng = rng or random.Random()
    shelf = load(SHELF, []); seen = set(SEEN.read_text().split()) if SEEN.exists() else set()
    recent = [s["source"].split("/")[0] for s in shelf[-30:]]
    order = sorted(SOURCES, key=lambda s: recent.count(s) + rng.random() * 4)
    notes, pools, line = [], {}, []
    with ThreadPoolExecutor(8) as ex:
        jobs = {name: ex.submit(SOURCES[name], text, random.Random(rng.random())) for name in order}
        for name, j in jobs.items():
            try:
                pools[name] = [c for c in j.result() if c["id"] not in seen]; rng.shuffle(pools[name])
            except Exception as e:
                notes.append(f"{name}: {type(e).__name__} {str(e)[:80]}")
        while any(pools.values()):                         # 供給元を順番に一件ずつ。一つの元で埋めない
            line += [pools[n].pop() for n in list(pools) if pools[n]]

        def take(c):
            try:
                im = Image.open(io.BytesIO(get(c["thumb"], raw=True))).convert("RGB")
            except Exception:
                return None
            g = im.convert("L").resize((32, 32)); px = g.tobytes()
            if sum(p > 200 for p in px) > 0.72 * len(px): return None      # 書類や台帳の写しは形の参照にならない
            im.thumbnail((640, 640)); f = STORE / "img" / (c["id"] + ".jpg"); f.parent.mkdir(parents=True, exist_ok=True); im.save(f, quality=86)
            return c
        got = [c for c in ex.map(take, line[: k + 3]) if c][:k]
    for c in got:
        c.update(ask=text, stage=stage, work=work, at=now().isoformat(), title=html.unescape(c["title"])[:90]); seen.add(c["id"])
    save(SHELF, shelf + got); SEEN.write_text("\n".join(sorted(seen)))
    return got, notes


def sheet(refs, out, cell=(420, 300), cols=3):
    from PIL import Image, ImageDraw, ImageFont
    font = ImageFont.truetype("C:/Windows/Fonts/meiryo.ttc", 15)
    n = max(1, -(-len(refs) // cols)); im = Image.new("RGB", (cell[0] * cols, (cell[1] + 24) * n), "white"); d = ImageDraw.Draw(im)
    for i, r in enumerate(refs):
        x, y = (i % cols) * cell[0], (i // cols) * (cell[1] + 24)
        t = Image.open(STORE / "img" / (r["id"] + ".jpg")); t.thumbnail((cell[0] - 6, cell[1] - 2)); im.paste(t, (x + 3, y + 22))
        d.text((x + 4, y + 1), f'{r["id"]}  {r["title"]}'[:50], fill="black", font=font)
    im.save(out, quality=86); return out


def glance(text, stage, work, k=3):
    """制作側の表示関数が呼ぶ入口。通信できない時は、棚の未使用品を返す。"""
    got, notes = fetch(text, k, stage, work)
    if len(got) < k:
        eaten = {r["id"] for r in rows()} | {g["id"] for g in got}
        got += [s for s in reversed(load(SHELF, [])) if s["id"] not in eaten and (STORE / "img" / (s["id"] + ".jpg")).exists()][: k - len(got)]
    return got, notes


def seed(n):
    """建物・構造の種類（Wikidata の下位分類）から、まだ触れていないものを引く。種類は30日ごとに取り直す。"""
    c = load(KINDS, {})
    if not c or (now() - dt.datetime.fromisoformat(c["at"])).days > 30:
        sp = 'SELECT ?i ?l WHERE{?i wdt:P279+ wd:Q41176; wdt:P18 ?p; rdfs:label ?l. FILTER(LANG(?l)="en")}'
        b = get("https://query.wikidata.org/sparql?" + q(format="json", query=sp), timeout=70)["results"]["bindings"]
        c = dict(at=now().isoformat(), kinds=sorted({x["l"]["value"] for x in b}), drawn=c.get("drawn", []))
    pool = sorted(set(c["kinds"]) - set(c["drawn"]))
    pick = random.sample(pool, min(n, len(pool))); c["drawn"] += pick; save(KINDS, c)
    return pick, len(c["kinds"]), len(pool)


def health(work=None):
    rs, shelf, bad, info = rows(), load(SHELF, []), [], {}
    uses = [(r, u) for r in rs for u in r["used"]]
    for r in rs:
        w = {u["work"] for u in r["used"]}
        if len(w) > MAX_WORKS: bad.append(f'{r["id"]} を {len(w)} 作品で使っている（{MAX_WORKS} まで）')
    for w in [work] if work else sorted({u["work"] for _, u in uses}):
        mine = [r for r, u in uses if u["work"] == w]; cnt = collections.Counter(r["id"] for r in mine)
        places = {r["place"] for r in mine if not r["place"].startswith("不明")}; asks = {s["ask"] for s in shelf if s["work"] == w}
        info[w] = dict(applied=len(mine), refs=len(cnt), places=len(places), asks=len(asks))
        if not mine: bad.append(f"{w}: 参照が一つも適用されていない"); continue
        if max(cnt.values()) / len(mine) > MAX_SHARE: bad.append(f"{w}: 一つの参照が {max(cnt.values())}/{len(mine)} を占める")
        if len(places) < MIN_PLACES: bad.append(f"{w}: 土地が {len(places)} か所だけ（{MIN_PLACES} 以上）")
    last = [r["source"].split("/")[0] for r in rs[-40:]]
    if len(last) >= 12:
        s, c = collections.Counter(last).most_common(1)[0]
        if c / len(last) > 0.8: bad.append(f"直近の参照が {s} に {c}/{len(last)} 偏っている")
    old = [s for s in shelf if (now() - dt.datetime.fromisoformat(s["at"])).days > TTL_DAYS]
    if old: bad.append(f"期限切れの画像が {len(old)} 件残っている（purge）")
    info["全体"] = dict(見た=len(shelf), 言葉にした=len(rs), 使った=len({r["id"] for r, _ in uses}), 供給元=dict(collections.Counter(s["source"].split("/")[0] for s in shelf)))
    return bad, info


def purge():
    shelf = load(SHELF, []); spent = {r["id"] for r in rows() if len({u["work"] for u in r["used"]}) >= MAX_WORKS}
    keep = [s for s in shelf if s["id"] not in spent and (now() - dt.datetime.fromisoformat(s["at"])).days <= TTL_DAYS]
    ids = {s["id"] for s in keep}; gone = [f for f in (STORE / "img").glob("*.jpg") if f.stem not in ids]
    for f in gone: f.unlink()
    save(SHELF, keep); return len(gone)


def main():
    a = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter); s = a.add_subparsers(dest="c", required=True)
    p = s.add_parser("seed"); p.add_argument("-n", type=int, default=6)
    p = s.add_parser("ask"); p.add_argument("text"); p.add_argument("--stage", required=True); p.add_argument("--for", dest="work", required=True); p.add_argument("-k", type=int, default=6); p.add_argument("--out")
    for name in ("eat", "pin"):
        p = s.add_parser(name); p.add_argument("id"); p.add_argument("--saw", required=True); p.add_argument("--place", required=True)
    p = s.add_parser("use"); p.add_argument("id"); p.add_argument("--work", required=True); p.add_argument("--as", dest="how", required=True)
    p = s.add_parser("now"); p.add_argument("tag")
    p = s.add_parser("health"); p.add_argument("--work"); s.add_parser("purge")
    a = a.parse_args(); rs = rows()
    if a.c == "seed":
        pick, total, left = seed(a.n); print(f"種類 {total}、まだ引いていない {left}:", " / ".join(pick))
    elif a.c == "ask":
        got, notes = fetch(a.text, a.k, a.stage, a.work); out = a.out or str(STORE / f'ask-{a.work}-{now():%H%M%S}.jpg')
        for n in notes: print("  取れなかった元", n)
        for r in got: print(f'  {r["id"]} [{r["source"]} {r["license"]}] {r["title"][:60]} | {r["hint"][:70]}')
        if got: print(sheet(got, out))
    elif a.c in ("eat", "pin"):
        if len(a.saw) < 12: sys.exit("見た特徴と、それがなぜ効くかを書く")
        if a.c == "eat":
            r = next((x for x in load(SHELF, []) if x["id"] == a.id), None) or sys.exit("棚に無い id")
            r = {k: r[k] for k in ("id", "title", "by", "license", "page", "source", "stage", "ask")}
        else:
            r = dict(id="pin-" + hashlib.md5(a.id.encode()).hexdigest()[:8], title="", by="", license="リンクのみ", page=a.id, source="human", stage="", ask="")
        r.update(saw=a.saw, place=a.place, at=now().date().isoformat(), used=[]); write_rows([x for x in rs if x["id"] != r["id"]] + [r]); print(r["id"])
    elif a.c == "use":
        r = next((x for x in rs if x["id"] == a.id), None) or sys.exit("まだ言葉にしていない参照は使えない（eat が先）")
        if len({u["work"] for u in r["used"]} | {a.work}) > MAX_WORKS: sys.exit(f"この参照は {MAX_WORKS} 作品で使い切った。新しく見に行く")
        r["used"].append(dict(work=a.work, how=a.how)); write_rows(rs)
    elif a.c == "now":
        for m in get("https://mastodon.social/api/v1/timelines/tag/%s?limit=12&only_media=true" % urllib.parse.quote(a.tag)):
            print(" ", m["url"], html.unescape(re.sub("<[^>]+>", "", m["content"]))[:90].replace("\n", " "))
        for i in get("https://www.flickr.com/services/feeds/photos_public.gne?tags=%s&format=json&nojsoncallback=1" % urllib.parse.quote(a.tag))["items"][:8]: print(" ", i["link"], i["title"][:70])
    elif a.c == "health":
        bad, info = health(a.work); print(json.dumps(info, ensure_ascii=False, indent=1)); [print("×", b) for b in bad]; sys.exit(1 if bad else 0)
    elif a.c == "purge": print("捨てた画像", purge())


if __name__ == "__main__":
    sys.stdout.reconfigure(encoding="utf-8"); main()
