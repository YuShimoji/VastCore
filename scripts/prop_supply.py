"""Suggest supply routes for DS-011 worldMatrix rows. Never fetch asset files."""
from __future__ import annotations

import argparse
import hashlib
import json
import re
import sys
import tempfile
import urllib.request
from datetime import datetime, timezone
from http.client import HTTPException
from pathlib import Path
from urllib.error import HTTPError
from urllib.parse import urlencode, urlsplit

if __package__:
    from . import asset_kit_batch as kit
else:
    import asset_kit_batch as kit


CATALOG = kit.REPO / "docs/02_design/environment-props-catalog.json"
RECIPES = kit.REPO / "Assets/Art/PropRecipes"
CARDS = kit.REPO / "board/cards"
CACHE = kit.DEFAULT_CACHE / "api-cache"
PH = "https://api.polyhaven.com"
ACG = "https://ambientcg.com/api"
# Neither API reports a license per asset. Both sites publish everything as CC0,
# so an asset without its own license field is backed by the site-wide page.
SITE_LICENSE = {PH: "https://polyhaven.com/license", ACG: "https://docs.ambientcg.com/license/"}
IDENTIFIER = re.compile(r"[A-Za-z0-9_-]+")


def read_json(path):
    return json.loads(path.read_text(encoding="utf-8-sig"))


def select_rows(rows, biome=None, priority=None, limit=None):
    matches = (r for r in rows if r["supply"] != "have"
               and (not biome or biome.lower() in {b.lower() for b in r["biomes"]})
               and (not priority or r["priority"] == priority))
    return sorted(matches, key=lambda r: (int(r["priority"][1:]), r["id"]))[:limit]


# Roles whose form the tree, shrub and grass generators cannot grow.
NO_GENERATOR = re.compile(r"(?i)cactus|succulent|palm|fern|moss|forb|clover|litter|thatch")
CONIFER = re.compile(r"(?i)conifer|spruce|picea|pinus|(?:^|[_ (])(?:pine|fir|abies)(?:$|[_ )])")


def reuse(row, props, matrix):
    # ecologyRole is the catalog key. Infer a layer only for unambiguous roles.
    layers = {r["layer"] for r in matrix if r["role"] == row["role"]}
    biomes = {b.lower() for b in row["biomes"]}
    lo, hi = row["sizeM"]
    eligible, excluded = [], []
    for p in props:
        if p.get("lifecycle") not in ("candidate", "accepted"):
            continue
        if p.get("ecologyRole") != row["role"] or not (
                p["layer"] == row["layer"] if p.get("layer") else layers == {row["layer"]}):
            continue
        if not biomes.intersection(b.lower() for b in p["biomeTags"]):
            continue
        if p.get("landUse", row["landUse"]) != row["landUse"]:
            continue
        sizes = p.get("variantDimensionsM") or {p["id"]: p["dimensionsM"]}
        for variant, dimensions in sizes.items():
            height = dimensions.get("y")
            item = dict(id=p["id"], variant=variant, heightM=height, lifecycle=p["lifecycle"])
            if bool(CONIFER.search(p["id"])) != bool(CONIFER.search(row["example"])):
                item["reason"] = "針葉樹と広葉樹の違い"
                excluded.append(item)
            elif height is None or not lo <= height <= hi:
                item["reason"] = f"高さ {height} m は実物の範囲 {lo}–{hi} m 外または不明"
                excluded.append(item)
            else:
                eligible.append(item)
    eligible.sort(key=lambda i: (i["lifecycle"] != "accepted", i["id"], i["variant"]))
    return eligible, excluded


def recipe_for(row, recipes):
    family = row["deformClass"]
    if family not in ("grass", "tree", "shrub") or NO_GENERATOR.search(row["role"]):
        return None
    lo, hi = row["sizeM"]

    def distance(recipe):
        height = recipe["params"]["heightM"]
        a, b = height if isinstance(height, list) else (height, height)
        return abs(a - lo) + abs(b - hi), recipe["id"]

    near = min((r for r in recipes if r["family"] == family), key=distance, default=None)
    return dict(family=family, id=near["id"] if near else None,
                heightM=near["params"]["heightM"] if near else None)


# Common names improve matching against English model titles. Keep generic
# layer words separate from evidence for a particular plant or object.
COMMON = {
    "quercus robur": "oak", "prunus spinosa": "blackthorn", "ulex europaeus": "gorse",
    "rubus fruticosus": "blackberry", "taraxacum officinale": "dandelion",
    "achillea millefolium": "yarrow", "urtica dioica": "nettle",
    "trifolium repens": "clover", "juncus effusus": "rush", "carex stricta": "sedge",
    "festuca rubra": "fescue", "betula pendula": "birch",
    "fagus sylvatica": "beech", "corylus avellana": "hazel", "alnus glutinosa": "alder",
    "cornus sericea": "dogwood", "viburnum acerifolium": "viburnum", "quercus rubra": "oak",
    "dryopteris filix-mas": "fern", "matteuccia struthiopteris": "fern",
    "polytrichum commune": "moss", "asarum canadense": "asarum",
    "prosopis glandulosa": "mesquite", "carnegiea gigantea": "cactus",
    "opuntia basilaris": "cactus", "washingtonia filifera": "palm",
    "chilopsis linearis": "willow", "larrea tridentata": "creosote",
    "encelia farinosa": "brittlebush",
}


def terms_for(row):
    example = row["example"].lower()
    terms = [name for latin, name in COMMON.items() if latin in example]
    terms.extend(latin.split()[0] for latin in COMMON if latin in example)
    if not terms:
        special = {"hayBale": "hay bale", "dryStoneWall": "stone wall", "litter": "thatch"}
        if row["role"] in special:
            terms.append(special[row["role"]])
        else:
            terms.extend(t for t in re.findall("[a-z]{3,}", example)
                         if t not in {"and", "the", "class", "worldcover", "layer"})
    if not terms:
        terms.append(re.sub(r"([a-z])([A-Z])", r"\1 \2", row["layer"]).lower())
    return list(dict.fromkeys(terms))


class NoRedirect(urllib.request.HTTPRedirectHandler):
    def redirect_request(self, *args, **kwargs):
        return None


def open_json(url, opener=None):
    # kit.fetch_json follows redirects. Restrict both host and endpoint here.
    parts = urlsplit(url)
    allowed = ((parts.netloc == "api.polyhaven.com" and
                re.fullmatch(r"/assets|/files/[A-Za-z0-9_-]+", parts.path))
               or (parts.netloc == "ambientcg.com" and parts.path == "/api/v2/full_json"))
    if parts.scheme != "https" or not allowed or parts.fragment:
        raise ValueError("API 外の URL を拒否")
    request = urllib.request.Request(url, headers={"User-Agent": kit.PLANT_USER_AGENT,
                                                   "Accept": "application/json"})
    opener = opener or urllib.request.build_opener(NoRedirect())
    with opener.open(request, timeout=15) as response:
        if response.headers.get_content_type() != "application/json":
            raise ValueError("JSON 以外の応答")
        return json.load(response)


class Api:
    def __init__(self, offline, cache=CACHE, opener=None):
        self.offline, self.cache, self.opener = offline, cache, opener
        self.results = {}
        self.log = {}
        self.stopped = {}

    def get(self, url):
        if url in self.results:
            return self.results[url]
        host = urlsplit(url).netloc
        path = self.cache / (hashlib.sha256(url.encode()).hexdigest() + ".json")
        record = self.log[url] = {}
        data = {}
        try:
            if path.is_file():
                data = read_json(path)
            elif self.offline or host in self.stopped:
                record["error"] = self.stopped.get(host, "offline 保存なし")
            else:
                data = open_json(url, self.opener)
                if not isinstance(data, dict):
                    raise ValueError("JSON オブジェクトが必要")
                self.cache.mkdir(parents=True, exist_ok=True)
                with tempfile.NamedTemporaryFile(dir=self.cache, delete=False, mode="w",
                                                 encoding="utf-8") as tmp:
                    json.dump(data, tmp, ensure_ascii=False)
                Path(tmp.name).replace(path)
            if "error" not in record:
                record["savedAt"] = datetime.fromtimestamp(path.stat().st_mtime, timezone.utc).isoformat()
                record["sha256"] = kit.sha256(path)
        except (OSError, HTTPException, ValueError) as exc:
            record["error"] = f"{type(exc).__name__}: {exc}"
            if isinstance(exc, HTTPError):
                exc.close()
            if ((isinstance(exc, OSError) and not isinstance(exc, HTTPError))
                    or getattr(exc, "code", 0) in (403, 429)):
                self.stopped[host] = record["error"]
            data = {}
        self.results[url] = data if isinstance(data, dict) else {}
        return self.results[url]


def cc0(value):
    if isinstance(value, dict):
        value = next((value[k] for k in ("licenseId", "license", "name", "licenseUrl", "url")
                      if value.get(k)), None)
    return isinstance(value, str) and value.strip().lower().rstrip("/") in {
        "cc0", "cc0-1.0", "cc0 1.0", "cc0 1.0 universal",
        "https://creativecommons.org/publicdomain/zero/1.0",
    }


def match(terms, asset_id, title):
    words = re.sub(r"([a-z])([A-Z])", r"\1 \2", asset_id + " " + title)
    normalized = " ".join(re.findall("[a-z]+", words.lower()))
    return next((t for t in terms if f" {t} " in f" {normalized} "), None)


def candidate(asset_id, page, term, evidence, formats):
    return dict(id=asset_id, page=page, matched=term, license="CC0-1.0",
                licenseEvidence=evidence, formats2K=formats)


def polyhaven(api, terms, root=kit.DEFAULT_CACHE):
    url = PH + "/assets?type=models"
    assets = api.get(url).copy()
    # VPR-008 records can also supply offline evidence without a search cache.
    for key in kit.PLANTS:
        assets.setdefault(key, {})
    for key, info in sorted(assets.items()):
        if not IDENTIFIER.fullmatch(key) or not isinstance(info, dict):
            continue
        term = match(terms, key, str(info.get("name", "")))
        if not term:
            continue
        page = "https://polyhaven.com/a/" + key
        path = kit.rock_source_dir(root, {"id": key}) / "model-source.json"
        ledger = {}
        if key in kit.PLANTS and path.is_file():
            try:
                ledger = read_json(path)
            except (ValueError, OSError):
                pass
        license_value = info.get("license", info.get("licenseInformation"))
        if license_value is not None and not cc0(license_value):
            continue
        if ledger.get("source") == page and cc0(ledger.get("license")):
            yield candidate(key, page, term, str(path), {"gltf": ledger.get("bytes")})
            continue
        evidence = url if license_value is not None else SITE_LICENSE[PH]
        files = api.get(PH + "/files/" + key)
        formats = {}
        for fmt in ("gltf", "fbx", "blend", "usd"):
            for ext, package in files.get(fmt, {}).get("2k", {}).items():
                sizes = [part.get("size") for part in [package, *package.get("include", {}).values()]]
                formats[f"{fmt}/{ext}"] = sum(sizes) if all(type(n) is int and n > 0 for n in sizes) else None
        yield candidate(key, page, term, evidence, formats)


def ambientcg(api, terms, kind="3DModel"):
    # The API ignores an unknown type and returns every kind; filter on dataType below.
    url = ACG + "/v2/full_json?" + urlencode(dict(q=terms[0],
                                                include="downloadData,licenseInfo", limit=100))
    for info in api.get(url).get("foundAssets", []):
        key = info.get("assetId", "")
        if not IDENTIFIER.fullmatch(key) or info.get("dataType") != kind:
            continue
        # Leaf atlases are titled "Leaf Set 016"; the species is only in the tags.
        tags = info.get("tags") or []
        title = str(info.get("displayName", info.get("name", "")))
        term = match(terms, key, " ".join([title, *tags] if isinstance(tags, list) else [title, str(tags)]))
        value = info.get("license", info.get("licenseInformation", info.get("licenseInfo")))
        if not term or (value is not None and not cc0(value)):
            continue
        formats = {}
        folders = info.get("downloadFolders", {}).get("default", {})
        for group in folders.get("downloadFiletypeCategories", {}).values():
            for item in group.get("downloads", []):
                name = item.get("fileName") or item.get("attribute", "")
                if re.search(r"(?i)(?:^|[-_])2k(?:[-_.]|$)", name):
                    formats[name] = item.get("size", item.get("fileSize"))
        yield candidate(key, "https://ambientcg.com/view?id=" + key, term,
                        url if value is not None else SITE_LICENSE[ACG], formats)


def propose(row, catalog, recipes, api, root=kit.DEFAULT_CACHE):
    existing, excluded = reuse(row, catalog["props"], catalog["worldMatrix"]["rows"])
    terms = terms_for(row)
    assets = []
    checks = ["種・外観・配置適性と採否", "土地は biomeTags で照合。個別の土地利用条件は要確認"]
    for source, results in (("Poly Haven", polyhaven(api, terms, root)),
                            ("ambientCG", ambientcg(api, terms))):
        try:
            assets.extend(results)
        except (AttributeError, KeyError, TypeError, ValueError) as exc:
            checks.append(f"{source} 応答形式を確認できず ({exc})")
    if assets:
        checks.append("CC0 素材の実寸。formats2K は形式別バイト数で、空欄・null は不明")
    else:
        checks.append("検索語と CC0 の両方を確認できた素材なし。API の結果・失敗は api 欄を参照")
    recipe = recipe_for(row, recipes)
    if recipe:
        try:
            recipe["leafAtlases"] = list(ambientcg(api, terms, "Atlas"))
        except (AttributeError, KeyError, TypeError, ValueError) as exc:
            checks.append(f"葉の素材の応答形式を確認できず ({exc})")
    if existing:
        route, key = "reuse", existing[0]["variant"]
        reason = "層・役割・土地・実寸が一致。採択済みのものを優先"
    elif assets:
        route, key = "cc0", assets[0]["id"]
        reason = f"再利用候補なし。{assets[0]['matched']} と CC0 を確認"
    elif recipe:
        route, key = "recipe", recipe["id"]
        reason = ("再利用・CC0 の確証なし。同じ family で高さ範囲の両端が最も近いものを編集"
                  if key else "再利用・CC0・同じ family の既存レシピなし。新規レシピを検討")
        checks.append("既存レシピで必要な形と寸法を再現できるか")
    else:
        route, key = "research", None
        reason = "再利用・CC0 の確証なし。今の生成器（木・低木・草）では作れない形のため追加調査"
    return dict(id=row["id"], priority=row["priority"], nameJa=row["nameJa"],
                supply=row["supply"], sizeM=row["sizeM"], terms=terms,
                reuse=existing, excluded=excluded, cc0=assets, recipe=recipe,
                recommendation=dict(route=route, id=key, reason=reason), unverified=checks)


def draft_folder(folder):
    path = Path(folder).resolve()
    if path.is_relative_to(CARDS.resolve()) or any(
            p.name.casefold() == "cards" and p.parent.name.casefold() == "board"
            for p in (path, *path.parents)):
        raise ValueError("board/cards 以下への下書きは禁止")
    return path


def write_draft(folder, result):
    folder = draft_folder(folder)
    if not IDENTIFIER.fullmatch(result["id"]):
        raise ValueError("行 ID が不正")
    folder.mkdir(parents=True, exist_ok=True)
    proposal = result["recommendation"]
    leaves = proposal["route"] == "recipe" and (result["recipe"] or {}).get("leafAtlases")
    fetch = proposal["route"] == "cc0" or bool(leaves)
    draft_id = "DRAFT-" + result["id"]
    target = folder / (draft_id + ".md")
    # Exclusive creation also refuses pre-existing symlinks and hard links.
    with target.open("x", encoding="utf-8") as out:
        out.write(f"""---
id: {draft_id}
title: {result['nameJa']} の補給候補を確認する
status: blocked
device: any
agent: codex,antigravity
review: upper
depends: VPR-009
done_when: 寸法・出所・使用条件を確認し、候補の適合性を報告する
lease_hours: 2
owner:
claimed_at:
result:
blocked_reason: 下書き・採番前
question:
prefer: antigravity
source: plan:props-system
kind: {"fetch" if fetch else "research"}
---
{result['id']} {proposal['route']} {proposal['id'] or ''}
{proposal['reason']}
""")
        if fetch:
            out.write("取得は本人の承認後。scripts/asset_kit_batch.py を使う。\n")
        out.write(json.dumps(result, ensure_ascii=False, indent=2) + "\n")
    return str(target)


def self_test():
    from io import BytesIO
    from email.message import Message

    row = dict(id="b", priority="P0", supply="legacy", nameJa="試験", biomes=["Grassland"],
               layer="shrub", role="shrub", deformClass="shrub", landUse="natural",
               sizeM=[1, 2], example="Ulex europaeus")
    rows = [dict(row, priority="P1", id="z"), row, dict(row, id="a", supply="missing"),
            dict(row, id="skip", supply="have")]
    prop = dict(id="fit", ecologyRole="shrub", lifecycle="candidate", biomeTags=["grassland"],
                dimensionsM={"y": 1.5})
    catalog = dict(worldMatrix=dict(rows=rows), props=[
        prop, dict(prop, id="old", lifecycle="legacy"), dict(prop, id="retired", lifecycle="retired"),
        dict(prop, id="large", dimensionsM={"y": 3}), dict(prop, id="wrong", layer="herb")])

    def check(condition, label):
        if not condition:
            raise AssertionError(label)

    check([r["id"] for r in select_rows(rows)] == ["a", "b", "z"], "priority/id")
    check(select_rows(rows, "grassland", "P0", 1) == [rows[2]], "filters")
    check(recipe_for(dict(row, role="riparianFern"), []) is None, "no fern generator")
    tree = dict(row, example="Fagus sylvatica")
    fir = [dict(prop, id="nat_riparian_fir")]
    check(not reuse(tree, fir, rows)[0] and reuse(dict(tree, example="Picea abies"), fir, rows)[0], "conifer")
    fixed = [dict(id="one", family="shrub", params={"heightM": 1.5}),
             dict(id="far", family="shrub", params={"heightM": [5, 9]})]
    check(recipe_for(row, fixed)["id"] == "one", "scalar recipe height")
    good, bad = reuse(row, catalog["props"], rows)
    check([p["id"] for p in good] == ["fit"], "legacy/layer")
    check([p["id"] for p in bad] == ["large"] and bad[0]["reason"], "size")
    for folder in (CARDS, CARDS / "child", CARDS.parent / "x/../cards"):
        try:
            draft_folder(folder)
        except ValueError:
            continue
        raise AssertionError("board/cards")

    body = "https://dl.polyhaven.org/model.gltf"

    class Fixture:
        def __init__(self, failure=None):
            self.failure = failure
            self.calls = []

        def open(self, request, timeout):
            url = request.full_url
            self.calls.append(url)
            if url == PH + "/assets?type=models":
                if self.failure:
                    raise self.failure
                data = {"gorse": {"license": "CC0"}, "gorse_nc": {"license": "CC-BY"},
                        "gorse_unknown": {}, "other": {"license": "CC0"}}
            elif url in (PH + "/files/gorse", PH + "/files/gorse_unknown"):
                package = dict(size=4, url=body, include={"leaf": dict(size=5, url=body)})
                data = {"gltf": {"2k": {"gltf": package}}}
            elif url.startswith(ACG + "/v2/full_json?"):
                download = dict(fileName="Gorse01_2K.zip", size=11, downloadLink=body)
                folder = dict(downloadFiletypeCategories={"zip": dict(downloads=[download])})
                data = dict(foundAssets=[dict(assetId="Gorse01", dataType="3DModel",
                                              licenseInformation={"license": "CC0"},
                                              downloadFolders={"default": folder}),
                                         dict(assetId="Gorse02", dataType="3DModel", license="CC-BY"),
                                         dict(assetId="LeafSet01", dataType="Atlas", tags=["gorse"])])
            else:
                raise AssertionError(url)
            response = BytesIO(json.dumps(data).encode())
            response.headers = Message()
            response.headers["Content-Type"] = "application/json"
            return response

    with tempfile.TemporaryDirectory() as tmp:
        root = Path(tmp)
        fixture = Fixture()
        api = Api(False, root / "cache", fixture)
        result = propose(row, catalog, [], api, root)
        check([a["id"] for a in result["cc0"]] == ["gorse", "gorse_unknown", "Gorse01"], "CC0 and terms")
        check(result["cc0"][1]["licenseEvidence"] == SITE_LICENSE[PH], "site license")
        check(result["cc0"][0]["formats2K"] == {"gltf/gltf": 9}, "2K includes")
        check(result["cc0"][2]["formats2K"] == {"Gorse01_2K.zip": 11}, "2K archive")
        check([a["id"] for a in result["recipe"]["leafAtlases"]] == ["LeafSet01"], "leaf atlas")
        check(result["recommendation"]["route"] == "reuse", "route order")
        offline = Fixture()
        cached = Api(True, api.cache, offline)
        check(propose(row, catalog, [], cached, root) == result and not offline.calls, "offline")
        supply = propose(row, dict(catalog, props=[]), [], cached, root)
        draft = Path(write_draft(root / "draft", supply)).read_text(encoding="utf-8")
        check("取得は本人の承認後" in draft and "kind: fetch" in draft, "approval")
        for code in (403, 429, None):
            error = HTTPError(PH, code, "denied", {}, None) if code else TimeoutError("timeout")
            failed = Api(False, root / str(code), Fixture(error))
            after = propose(row, catalog, [], failed, root)
            check([a["id"] for a in after["cc0"]] == ["Gorse01"] and PH[8:] in failed.stopped,
                  "continue after failure")
        for forbidden in (body, PH + "/files/test.gltf", ACG + "/get?file=test.zip"):
            try:
                open_json(forbidden, fixture)
            except ValueError:
                continue
            raise AssertionError("non-API URL")
        check(len(fixture.calls) == 4 and body not in fixture.calls, "metadata only")
    print("OK: order, filters, dimensions, lifecycle, CC0, offline, failures, drafts, API only")


def main():
    # Japanese Windows consoles default to cp932, which has no en dash.
    sys.stdout.reconfigure(encoding="utf-8")
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--biome")
    parser.add_argument("--priority")
    parser.add_argument("--limit", type=int)
    parser.add_argument("--offline", action="store_true")
    parser.add_argument("--draft", type=Path)
    parser.add_argument("--json", action="store_true")
    parser.add_argument("--self-test", action="store_true")
    args = parser.parse_args()
    if args.self_test:
        self_test()
        return
    if args.limit is not None and args.limit < 0:
        parser.error("--limit は 0 以上")
    try:
        folder = draft_folder(args.draft) if args.draft else None
        catalog = read_json(CATALOG)
        recipes = [read_json(p) for p in sorted(RECIPES.glob("*.json"))]
        rows = select_rows(catalog["worldMatrix"]["rows"], args.biome, args.priority, args.limit)
        api = Api(args.offline)
        results = [propose(row, catalog, recipes, api) for row in rows]
        if folder:
            for result in results:
                result["draft"] = write_draft(folder, result)
    except (OSError, ValueError) as exc:
        parser.error(str(exc))
    if args.json:
        print(json.dumps(dict(rows=results, api=api.log), ensure_ascii=False, indent=2))
        return
    for result in results:
        print(f"\n{result['priority']} {result['id']} {result['nameJa']} {result['sizeM']} m")
        for field in ("terms", "reuse", "excluded", "cc0", "recipe", "recommendation", "unverified", "draft"):
            if field in result:
                print(" ", field, json.dumps(result[field], ensure_ascii=False))
    for url, record in api.log.items():
        print("api", url, record.get("savedAt") or record.get("error"))


if __name__ == "__main__":
    main()
