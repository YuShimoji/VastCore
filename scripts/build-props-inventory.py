"""Generate the interactive VastCore Props Inventory HTML grouped by biome and package.

Usage:
    python scripts/build-props-inventory.py [--output docs/props-inventory.html]

Sources (auto-scanned from repository):
    - docs/02_design/environment-props-catalog.json (DS-011 canonical 38 archetypes)
    - Assets/Art/Models/model-source.json + Assets/Art/Models/** (real FBX models)
    - Assets/Prefabs/CoastalVerge/ (reusable coastal/verge prefabs)
    - Assets/Art/WoodlandDryCreek/ (dry creek CC0 FBX models)
    - Assets/Art/ModernCity/Prefabs/ (modern city modular kit prefabs)
    - Assets/Resources/RegionMap3D/ (shared CC0 cutout atlases & relit impostors)
"""

import argparse
import html
import json
from collections import Counter, defaultdict
from datetime import datetime
from pathlib import Path


REPO_ROOT = Path(__file__).resolve().parent.parent

BIOME_GROUPS = [
    ("desert_mesa", "砂漠・メサ・峡谷", {"desert", "mesa", "canyon", "arid", "badlands"}),
    ("grassland", "草原・平野", {"grassland", "meadow", "plains", "savanna", "steppe"}),
    ("woodland", "森林・密林・自然公園", {"forest", "woodland", "rainforest", "jungle", "park", "taiga"}),
    ("coast_water", "海岸・水辺", {"coast", "coastal", "beach", "shore", "water", "river", "wetland"}),
    ("cave_mountain", "洞窟・山岳・寒冷", {"cave", "mountain", "tundra", "alpine", "snow", "cliff", "quarry"}),
    ("urban_road", "現代都市・道路・施設", {"urban", "city", "modern", "road", "industrial", "facility", "base", "airport", "settlement", "village", "medieval", "future"}),
    ("exploration", "探索・遺構・全環境共通", {"any", "all", "ruins", "ancient", "monument", "camp", "exploration"}),
]


def map_biome_groups(biome_tags: list[str], domain: str) -> list[str]:
    tags = {t.lower() for t in biome_tags}
    matched = []
    for gid, _, keys in BIOME_GROUPS:
        if tags & keys:
            matched.append(gid)
    if not matched:
        if domain in ("MAC", "CNT", "STR"):
            matched.append("urban_road")
        elif domain in ("EXP", "SET"):
            matched.append("exploration")
        else:
            matched.append("desert_mesa")
    return matched


def scan_model_files(repo: Path) -> dict[str, list[dict]]:
    by_prop: dict[str, list[dict]] = defaultdict(list)
    ms_path = repo / "Assets/Art/Models/model-source.json"
    tris_map: dict[str, int] = {}
    if ms_path.exists():
        ms = json.loads(ms_path.read_text(encoding="utf-8-sig"))
        for f in ms.get("files", []):
            fbx = f.get("fbx", "").replace("\\", "/")
            if fbx:
                tris_map[fbx] = int(f.get("triangles", 0))

    models_root = repo / "Assets/Art/Models"
    if models_root.exists():
        for fbx_path in sorted(models_root.rglob("*.fbx")):
            rel = fbx_path.relative_to(models_root).as_posix()
            parts = rel.split("/")
            if len(parts) >= 3:
                domain, prop_id, fname = parts[0], parts[1], parts[-1]
                by_prop[prop_id].append({
                    "domain": domain,
                    "file": fname,
                    "rel": f"Assets/Art/Models/{rel}",
                    "tris": tris_map.get(rel, 0),
                })
    return by_prop


def collect_items(repo: Path) -> list[dict]:
    catalog_path = repo / "docs/02_design/environment-props-catalog.json"
    catalog = json.loads(catalog_path.read_text(encoding="utf-8-sig"))
    fbx_by_prop = scan_model_files(repo)

    items: list[dict] = []
    seen_ids: set[str] = set()

    # 1. DS-011 Catalog Props (38 archetypes)
    for p in catalog.get("props", []):
        pid = p["id"]
        seen_ids.add(pid)
        fbxs = fbx_by_prop.get(pid, [])
        status = "fbx" if fbxs else "catalog_only"
        lod0_tris = [f["tris"] for f in fbxs if "lod1" not in f["file"].lower() and f["tris"] > 0]
        tri_summary = f"{min(lod0_tris):,}–{max(lod0_tris):,}" if lod0_tris else "—"
        btags = p.get("biomeTags", [])
        biomes = map_biome_groups(btags, p.get("domain", ""))
        packages = ["ds011_props"]
        if "desert_mesa" in biomes:
            packages.append("sp021_mesa_grassland")
        if "grassland" in biomes:
            packages.append("sp021_mesa_grassland")
        if "woodland" in biomes:
            packages.append("ds014_woodland")
        if "coast_water" in biomes or "cave_mountain" in biomes:
            packages.append("ds014_coast_cave")
        if "urban_road" in biomes:
            packages.append("modern_city_road")

        dims = p.get("dimensionsM", {})
        dim_str = f"{dims.get('x', '?')}×{dims.get('y', '?')}×{dims.get('z', '?')}m" if dims else "—"
        items.append({
            "id": pid,
            "nameJa": p.get("nameJa", pid),
            "domain": p.get("domain", "NAT"),
            "priority": p.get("priority", "—"),
            "tier": p.get("tier", "—"),
            "status": status,
            "statusLabel": f"実FBX済 ({len(fbxs)}件)" if fbxs else "未制作 (カタログ定義)",
            "biomes": biomes,
            "biomeTags": btags,
            "packages": sorted(set(packages)),
            "assetPaths": [f["rel"] for f in fbxs[:4]] + ([f"ほか{len(fbxs)-4}件"] if len(fbxs) > 4 else []),
            "fbxCount": len(fbxs),
            "triangles": tri_summary,
            "dimensions": dim_str,
            "source": "DS-011 environment-props-catalog.json",
        })

    # 2. Extra real FBX props in Assets/Art/Models not yet listed in catalog JSON
    extra_meta = {
        "nat_grassland_outcrop": ("草原・森林の露岩", ["grassland", "woodland"], ["ds011_props", "sp021_mesa_grassland", "ds014_woodland"]),
        "nat_grass_tussock": ("草原の草株モデル", ["grassland", "woodland"], ["ds011_props", "sp021_mesa_grassland"]),
        "nat_meadow_shrub": ("草地・林縁の低木", ["grassland", "woodland"], ["ds011_props", "sp021_mesa_grassland", "ds014_woodland"]),
        "nat_meadow_turf_skirt": ("露岩・柵の足元草スカート", ["grassland", "woodland"], ["ds011_props", "sp021_mesa_grassland"]),
    }
    for pid, fbxs in sorted(fbx_by_prop.items()):
        if pid in seen_ids:
            continue
        name_ja, biomes, pkgs = extra_meta.get(pid, (pid, ["grassland"], ["ds011_props"]))
        lod0_tris = [f["tris"] for f in fbxs if "lod1" not in f["file"].lower() and f["tris"] > 0]
        tri_summary = f"{min(lod0_tris):,}–{max(lod0_tris):,}" if lod0_tris else "—"
        items.append({
            "id": pid,
            "nameJa": name_ja,
            "domain": fbxs[0]["domain"],
            "priority": "P0+",
            "tier": "M",
            "status": "fbx",
            "statusLabel": f"実FBX済 ({len(fbxs)}件・追加)",
            "biomes": biomes,
            "biomeTags": biomes,
            "packages": pkgs,
            "assetPaths": [f["rel"] for f in fbxs[:4]],
            "fbxCount": len(fbxs),
            "triangles": tri_summary,
            "dimensions": "実寸",
            "source": "Assets/Art/Models/ (カタログ外追加実モデル)",
        })

    # 3. Package-specific real Prefabs & CC0 FBX & Shared Cutout Atlases / Impostors
    special_assets = [
        {
            "id": "nat_coastal_verge",
            "nameJa": "海岸・路肩 角礫＋短草プレハブ (2段LOD)",
            "domain": "NAT",
            "priority": "P0",
            "tier": "M",
            "status": "prefab",
            "statusLabel": "Prefab済 (2段LOD)",
            "biomes": ["coast_water", "urban_road"],
            "biomeTags": ["coast", "road_verge"],
            "packages": ["ds014_coast_cave", "modern_city_road"],
            "assetPaths": ["Assets/Prefabs/CoastalVerge/nat_coastal_verge.prefab"],
            "fbxCount": 1,
            "triangles": "LOD0/LOD1",
            "dimensions": "1.1m路肩対応",
            "source": "DS-011 / 07e476f (Ground007 + 角礫 + 短草)",
        },
        {
            "id": "creek_fern_02",
            "nameJa": "枯れ沢シダ実モデル (Poly Haven fern_02)",
            "domain": "NAT",
            "priority": "P0",
            "tier": "S",
            "status": "fbx",
            "statusLabel": "実FBX済 (CC0)",
            "biomes": ["woodland", "coast_water"],
            "biomeTags": ["forest", "creek"],
            "packages": ["ds014_woodland"],
            "assetPaths": ["Assets/Art/WoodlandDryCreek/fern_02_1k.fbx"],
            "fbxCount": 1,
            "triangles": "1K CC0",
            "dimensions": "実寸",
            "source": "Poly Haven fern_02 (CC0-1.0, 21125b7)",
        },
        {
            "id": "creek_tree_small_02",
            "nameJa": "枯れ沢広葉樹実モデル (Poly Haven tree_small_02)",
            "domain": "NAT",
            "priority": "P0",
            "tier": "L",
            "status": "fbx",
            "statusLabel": "実FBX済 (CC0)",
            "biomes": ["woodland"],
            "biomeTags": ["forest", "creek"],
            "packages": ["ds014_woodland"],
            "assetPaths": ["Assets/Art/WoodlandDryCreek/tree_small_02.fbx"],
            "fbxCount": 1,
            "triangles": "1K CC0",
            "dimensions": "約4.5m",
            "source": "Poly Haven tree_small_02 (CC0-1.0, 21125b7)",
        },
        {
            "id": "atlas_woodland_foliage",
            "nameJa": "森林・低木・林床 2×2 アルファ抜き枝葉アトラス",
            "domain": "NAT",
            "priority": "P0",
            "tier": "M",
            "status": "atlas",
            "statusLabel": "CC0アトラス済 (実影対応)",
            "biomes": ["woodland"],
            "biomeTags": ["forest", "rainforest", "park"],
            "packages": ["ds014_woodland", "shared_atlas_lod"],
            "assetPaths": ["Assets/Resources/RegionMap3D/WoodlandFoliage.png", "scripts/bake-woodland-foliage.py"],
            "fbxCount": 0,
            "triangles": "2 tris/card",
            "dimensions": "1024×1024",
            "source": "Poly Haven tree_small_02 + fir_sapling_medium (CC0-1.0)",
        },
        {
            "id": "atlas_meadow_tussocks",
            "nameJa": "草原・公園 草株多方向投影アトラス",
            "domain": "NAT",
            "priority": "P0",
            "tier": "S",
            "status": "atlas",
            "statusLabel": "CC0アトラス済 (多方向)",
            "biomes": ["grassland", "woodland", "coast_water"],
            "biomeTags": ["grassland", "meadow", "park", "dune"],
            "packages": ["sp021_mesa_grassland", "ds014_woodland", "shared_atlas_lod"],
            "assetPaths": ["Assets/Resources/RegionMap3D/MeadowTussocks.png", "scripts/bake-meadow-tussocks.py"],
            "fbxCount": 0,
            "triangles": "2–4 tris/clump",
            "dimensions": "1024×1024",
            "source": "Poly Haven grass_medium_01 + 02 (CC0-1.0)",
        },
        {
            "id": "impostor_fractured_rock",
            "nameJa": "遠景砂岩 割れ岩 再照明インポスター LOD",
            "domain": "NAT",
            "priority": "P0",
            "tier": "L",
            "status": "atlas",
            "statusLabel": "インポスターLOD済",
            "biomes": ["desert_mesa", "cave_mountain"],
            "biomeTags": ["desert", "mesa", "canyon"],
            "packages": ["sp021_mesa_grassland", "shared_atlas_lod"],
            "assetPaths": ["Assets/Resources/RegionMap3D/FracturedRock.asset", "Assets/Resources/RegionMap3D/RegionFracturedRockImpostor.shader"],
            "fbxCount": 0,
            "triangles": "LOD1 + Impostor",
            "dimensions": "遠景切替",
            "source": "RegionFracturedRockBake.cs (5513993)",
        },
    ]
    items.extend(special_assets)

    # 4. ModernCity Prefab Kit grouped by category
    mc_root = repo / "Assets/Art/ModernCity/Prefabs"
    if mc_root.exists():
        mc_groups = [
            ("Assembled", "現代都市 組立済み建物・区画プレハブ", "STR"),
            ("Buildings", "現代都市 モジュラー建築外装・階段・屋根パーツ", "STR"),
            ("Props", "現代都市 街路・カフェ・オフィス・設備小道具群", "SET"),
            ("Street", "現代都市 道路・歩道・交差点・駐車場モジュール", "STR"),
        ]
        for sub, label, dom in mc_groups:
            sub_dir = mc_root / sub
            prefabs = sorted(sub_dir.glob("*.prefab")) if sub_dir.exists() else []
            if not prefabs:
                continue
            sample_names = [p.stem for p in prefabs[:6]]
            if len(prefabs) > 6:
                sample_names.append(f"ほか{len(prefabs)-6}種")
            items.append({
                "id": f"modern_city_{sub.lower()}",
                "nameJa": f"{label} ({len(prefabs)}種)",
                "domain": dom,
                "priority": "P2",
                "tier": "M–XL",
                "status": "prefab",
                "statusLabel": f"Prefab済 ({len(prefabs)}種)",
                "biomes": ["urban_road"],
                "biomeTags": ["urban", "city", "modern", "road"],
                "packages": ["modern_city_road"],
                "assetPaths": [f"Assets/Art/ModernCity/Prefabs/{sub}/ ({', '.join(sample_names)})"],
                "fbxCount": len(prefabs),
                "triangles": "キット一式",
                "dimensions": "モジュラー",
                "source": "Assets/Art/ModernCity/ (手続きキット生成)",
            })

    return items


def render_html(items: list[dict]) -> str:
    pkg_labels = {
        "ds011_props": "DS-011 共通Props",
        "sp021_mesa_grassland": "SP-021 砂岩・草原",
        "ds014_woodland": "DS-014 森林・密林・公園・枯れ沢",
        "ds014_coast_cave": "DS-014 海岸・洞窟",
        "modern_city_road": "現代都市・道路",
        "shared_atlas_lod": "共有アトラス・インポスターLOD",
    }
    biome_labels = {gid: label for gid, label, _ in BIOME_GROUPS}

    status_counts = Counter(it["status"] for it in items)
    # Biome x Package matrix
    matrix_rows = []
    for gid, blabel, _ in BIOME_GROUPS:
        b_items = [it for it in items if gid in it["biomes"]]
        ready = sum(1 for it in b_items if it["status"] in ("fbx", "prefab", "atlas"))
        todo = sum(1 for it in b_items if it["status"] == "catalog_only")
        pkgs_here = Counter(p for it in b_items for p in it["packages"])
        pkg_summary = " / ".join(f"{pkg_labels.get(k, k)}:{v}" for k, v in pkgs_here.most_common(4))
        matrix_rows.append(
            f"<tr><td><strong>{html.escape(blabel)}</strong></td>"
            f"<td>{len(b_items)}</td><td><span class='badge ok'>{ready}</span></td>"
            f"<td><span class='badge todo'>{todo}</span></td><td class='muted'>{html.escape(pkg_summary)}</td></tr>"
        )

    biome_buttons = ['<button type="button" data-biome="all" aria-pressed="true">全バイオーム</button>'] + [
        f'<button type="button" data-biome="{gid}" aria-pressed="false">{html.escape(label)}</button>'
        for gid, label, _ in BIOME_GROUPS
    ]
    pkg_buttons = ['<button type="button" data-pkg="all" aria-pressed="true">全パッケージ</button>'] + [
        f'<button type="button" data-pkg="{pid}" aria-pressed="false">{html.escape(label)}</button>'
        for pid, label in pkg_labels.items()
    ]

    data_json = json.dumps(items, ensure_ascii=False)
    biome_json = json.dumps(biome_labels, ensure_ascii=False)
    pkg_json = json.dumps(pkg_labels, ensure_ascii=False)
    now_str = datetime.now().strftime("%Y-%m-%d %H:%M")

    return f"""<!doctype html>
<html lang="ja">
<head>
<meta charset="utf-8">
<meta name="viewport" content="width=device-width, initial-scale=1">
<title>全Props バイオーム・パッケージ別一覧 | VastCore</title>
<style>
  :root {{
    color-scheme: light;
    --paper: #f7f6f0;
    --ink: #202820;
    --muted: #50594d;
    --accent: #315238;
    --line: #c0c4b5;
    --tint: #e8ecdf;
    --card: #ffffff;
    --heading: Georgia, "Yu Mincho", "Hiragino Mincho ProN", serif;
    font: 15px/1.6 "Segoe UI", "Yu Gothic", Meiryo, sans-serif;
    background: var(--paper);
    color: var(--ink);
  }}
  * {{ box-sizing: border-box; }}
  body {{ margin: 0; }}
  .wrap {{ width: min(1240px, calc(100% - 48px)); margin-inline: auto; padding-block: 28px 56px; }}
  header {{ border-bottom: 1px solid var(--accent); padding-bottom: 14px; margin-bottom: 22px; display: flex; flex-wrap: wrap; justify-content: space-between; align-items: baseline; gap: 12px; }}
  h1, h2 {{ font-family: var(--heading); margin: 0; }}
  h1 {{ font-size: clamp(1.7rem, 3.5vw, 2.4rem); }}
  h2 {{ font-size: 1.35rem; margin: 26px 0 10px; }}
  .muted {{ color: var(--muted); font-size: .9rem; }}
  .stats {{ display: grid; grid-template-columns: repeat(auto-fit, minmax(170px, 1fr)); gap: 12px; margin-bottom: 22px; }}
  .stat {{ background: var(--card); border: 1px solid var(--line); border-radius: 6px; padding: 12px 16px; }}
  .stat .num {{ font-size: 1.65rem; font-weight: 700; color: var(--accent); line-height: 1.2; }}
  .filters {{ display: flex; flex-wrap: wrap; gap: 6px; margin: 10px 0; }}
  .filters button {{ padding: 6px 12px; border: 1px solid var(--line); border-radius: 4px; background: var(--card); color: var(--ink); cursor: pointer; font: inherit; font-size: .9rem; }}
  .filters button[aria-pressed="true"] {{ background: var(--accent); color: #fff; border-color: var(--accent); }}
  .toolbar {{ display: flex; flex-wrap: wrap; gap: 12px; align-items: center; margin: 14px 0; }}
  .toolbar input, .toolbar select {{ padding: 7px 10px; border: 1px solid var(--line); border-radius: 4px; font: inherit; background: var(--card); }}
  table {{ width: 100%; border-collapse: collapse; background: var(--card); border: 1px solid var(--line); font-size: .9rem; }}
  th, td {{ padding: 9px 10px; border-bottom: 1px solid var(--line); text-align: left; vertical-align: top; }}
  th {{ background: var(--tint); font-weight: 650; position: sticky; top: 0; }}
  .badge {{ display: inline-block; padding: 2px 8px; border-radius: 999px; font-size: .78rem; font-weight: 650; white-space: nowrap; }}
  .badge.ok {{ background: #d6ead9; color: #194d26; }}
  .badge.prefab {{ background: #dce8f7; color: #1a4375; }}
  .badge.atlas {{ background: #efe3c8; color: #6b470c; }}
  .badge.todo {{ background: #ebeae4; color: #5b5e54; }}
  .tag {{ display: inline-block; background: var(--tint); padding: 1px 6px; border-radius: 3px; font-size: .78rem; margin: 1px 3px 1px 0; }}
  code {{ font-size: .82rem; background: #f0f1ec; padding: 1px 4px; border-radius: 3px; word-break: break-all; }}
</style>
</head>
<body>
<div class="wrap">
  <header>
    <div>
      <h1>VastCore 全Props バイオーム・パッケージ別一覧</h1>
      <div class="muted">正本 <code>environment-props-catalog.json</code>・<code>Assets/Art/Models/</code>・各環境パッケージから自動生成（更新: {now_str} ／ 再生成: <code>python scripts/build-props-inventory.py</code>）</div>
    </div>
    <div><a href="project-gallery.html">← スクリーンショットと進捗へ</a></div>
  </header>

  <section class="stats">
    <div class="stat"><div class="muted">登録エントリ総数</div><div class="num">{len(items)}</div></div>
    <div class="stat"><div class="muted">実FBXモデル済</div><div class="num">{status_counts['fbx']}</div></div>
    <div class="stat"><div class="muted">Prefabキット済</div><div class="num">{status_counts['prefab']}</div></div>
    <div class="stat"><div class="muted">CC0アトラス / LOD済</div><div class="num">{status_counts['atlas']}</div></div>
    <div class="stat"><div class="muted">未制作（カタログ定義）</div><div class="num">{status_counts['catalog_only']}</div></div>
  </section>

  <h2>1. バイオーム別サマリー（実装済 vs 未制作）</h2>
  <table>
    <thead><tr><th>バイオーム区分</th><th>該当数</th><th>実資産済</th><th>未制作</th><th>主な所属パッケージ</th></tr></thead>
    <tbody>{''.join(matrix_rows)}</tbody>
  </table>

  <h2>2. バイオーム・パッケージ別 全Props フィルタ一覧</h2>
  <div class="muted">バイオーム絞り込み:</div>
  <div class="filters" id="biomeFilters">{''.join(biome_buttons)}</div>
  <div class="muted">パッケージ絞り込み:</div>
  <div class="filters" id="pkgFilters">{''.join(pkg_buttons)}</div>
  <div class="toolbar">
    <input id="search" type="search" placeholder="ID・日本語名・パス・出典で検索..." style="min-width:260px;">
    <select id="statusFilter">
      <option value="all">全状態</option>
      <option value="ready">実資産済（FBX / Prefab / アトラス）</option>
      <option value="fbx">実FBXのみ</option>
      <option value="prefab">Prefabのみ</option>
      <option value="atlas">CC0アトラス・LODのみ</option>
      <option value="catalog_only">未制作のみ</option>
    </select>
    <span id="countLabel" class="muted"></span>
  </div>

  <table>
    <thead>
      <tr>
        <th>ID / 名称</th>
        <th>ドメイン / 優先</th>
        <th>実装状態</th>
        <th>バイオーム</th>
        <th>所属パッケージ</th>
        <th>実ファイル・規模</th>
      </tr>
    </thead>
    <tbody id="tbody"></tbody>
  </table>
</div>
<script>
const ITEMS = {data_json};
const BIOMES = {biome_json};
const PKGS = {pkg_json};
let activeBiome = 'all', activePkg = 'all';

function badgeClass(s) {{
  if (s === 'fbx') return 'ok';
  if (s === 'prefab') return 'prefab';
  if (s === 'atlas') return 'atlas';
  return 'todo';
}}

function esc(s) {{
  return String(s).replace(/[&<>"']/g, c => ({{'&':'&amp;','<':'&lt;','>':'&gt;','"':'&quot;',"'":'&#39;'}}[c]));
}}

function render() {{
  const q = document.getElementById('search').value.trim().toLowerCase();
  const st = document.getElementById('statusFilter').value;
  const rows = ITEMS.filter(it => {{
    if (activeBiome !== 'all' && !it.biomes.includes(activeBiome)) return false;
    if (activePkg !== 'all' && !it.packages.includes(activePkg)) return false;
    if (st === 'ready' && it.status === 'catalog_only') return false;
    if (st !== 'all' && st !== 'ready' && it.status !== st) return false;
    if (q) {{
      const hay = (it.id + ' ' + it.nameJa + ' ' + it.domain + ' ' + it.source + ' ' + it.assetPaths.join(' ') + ' ' + it.biomeTags.join(' ')).toLowerCase();
      if (!hay.includes(q)) return false;
    }}
    return true;
  }});
  document.getElementById('countLabel').textContent = `表示: ${{rows.length}} / ${{ITEMS.length}} 件`;
  document.getElementById('tbody').innerHTML = rows.map(it => `
    <tr>
      <td><strong>${{esc(it.nameJa)}}</strong><br><code>${{esc(it.id)}}</code><div class="muted">${{esc(it.source)}}</div></td>
      <td><span class="tag">${{esc(it.domain)}}</span><span class="tag">${{esc(it.priority)}}</span><span class="tag">Tier ${{esc(it.tier)}}</span></td>
      <td><span class="badge ${{badgeClass(it.status)}}">${{esc(it.statusLabel)}}</span></td>
      <td>${{it.biomes.map(b => `<span class="tag">${{esc(BIOMES[b] || b)}}</span>`).join('')}}</td>
      <td>${{it.packages.map(p => `<span class="tag">${{esc(PKGS[p] || p)}}</span>`).join('')}}</td>
      <td>${{it.assetPaths.length ? it.assetPaths.map(p => `<code>${{esc(p)}}</code>`).join('<br>') : '<span class="muted">未配置</span>'}}<div class="muted">規模: ${{esc(it.dimensions)}} ／ 三角: ${{esc(it.triangles)}}</div></td>
    </tr>
  `).join('');
}}

document.querySelectorAll('#biomeFilters button').forEach(btn => btn.addEventListener('click', () => {{
  activeBiome = btn.dataset.biome;
  document.querySelectorAll('#biomeFilters button').forEach(b => b.setAttribute('aria-pressed', String(b === btn)));
  render();
}}));
document.querySelectorAll('#pkgFilters button').forEach(btn => btn.addEventListener('click', () => {{
  activePkg = btn.dataset.pkg;
  document.querySelectorAll('#pkgFilters button').forEach(b => b.setAttribute('aria-pressed', String(b === btn)));
  render();
}}));
document.getElementById('search').addEventListener('input', render);
document.getElementById('statusFilter').addEventListener('change', render);
render();
</script>
</body>
</html>
"""


def main() -> None:
    parser = argparse.ArgumentParser(description="Build interactive VastCore Props Inventory HTML.")
    parser.add_argument("--output", type=Path, default=REPO_ROOT / "docs/props-inventory.html")
    args = parser.parse_args()
    items = collect_items(REPO_ROOT)
    out = args.output if args.output.is_absolute() else REPO_ROOT / args.output
    out.parent.mkdir(parents=True, exist_ok=True)
    out.write_text(render_html(items), encoding="utf-8")
    print(f"Wrote {out} ({len(items)} items, {out.stat().st_size} bytes)")


if __name__ == "__main__":
    main()
