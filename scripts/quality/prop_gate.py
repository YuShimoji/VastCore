#!/usr/bin/env python3
"""DS-018 変種別の判定。リポジトリ直下で python scripts/quality/prop_gate.py
[--ids id,id または id/variant ...] [--assets probe_assets.py の出力先]。
絞り込みは比較群の測定後。表の生成成功は終了値0、素材の合否は各行を参照。
"""
from __future__ import annotations

import argparse
import csv
import json
import re
import runpy
import subprocess
from collections import Counter, defaultdict
from datetime import datetime
from pathlib import Path

import judge
import probe_assets

ROOT = Path(__file__).resolve().parents[2]
CATALOG = ROOT / "docs/02_design/environment-props-catalog.json"
REGISTRY = ROOT / "Assets/Resources/RegionMap3D/RegionPropAssetRegistry.asset"
SURFACES = ROOT / "Assets/Scripts/RegionMap/View/RegionPropAssets.cs"
CRITERIA = ROOT / "docs/quality/criteria.json"
OUTPUT = Path("D:/AI-Runs/VastCore/prop-gate")
LABEL = {"pass": "合格", "warn": "警告", "fail": "不合格", "n/a": "検査なし"}


def baked_surfaces(code):
    """SurfaceFor の表を読む。書式変更で表を読めない時は空のまま判定しない。"""
    def body(name):
        match = re.search(rf"\b{name}\s*=\s*new [^{{]+{{(.*?)}};", code, re.S)
        if not match:
            raise ValueError(f"RegionPropAssets.{name} を読めません")
        return match[1]

    constants = dict(re.findall(r'const string (\w+) = "([^"]+)";', code))
    cutouts = set(re.findall(r'"(\w+)"', body("BakedCutoutNat")))
    domains = re.findall(r'{\s*"(\w+)",\s*"(\w+)"\s*}', body("BakedDomains"))
    resolution = re.search(r'resolution\s*=\s*asset\s*==\s*"(\w+)"\s*\?\s*"(\w+)"\s*:\s*"(\w+)"', code)
    if not resolution:
        raise ValueError("BakedSurface の解像度を読めません")
    maps = {}
    for asset, domain in domains:
        base = f"Assets/Art/Textures/{domain}/{asset}/{asset}"
        cutout = asset in cutouts
        if domain == "NAT":
            suffix = ("_Color.png" if cutout else "_Color.jpg", "_NormalGL.jpg", "_arm.png")
        else:
            res = resolution[2] if asset == resolution[1] else resolution[3]
            suffix = tuple(f"_{kind}_{res}.jpg" for kind in ("diff", "nor_gl", "arm"))
        maps[asset] = ([base + s for s in suffix], cutout)
    nature = re.findall(r'{\s*"(\w+)",\s*\((.*?)\s*,\s*(true|false)\)\s*}', body("BakedNature"), re.S)
    for asset, expr, flag in nature:
        paths = [constants[k] + tail for k, tail in re.findall(r'(\w+)\s*\+\s*"([^"]+)"', expr)]
        if len(paths) != 3:
            raise ValueError(f"BakedNature: {asset}")
        maps[asset] = (paths, flag == "true")
    if (not domains or not nature or not cutouts or len(domains) != body("BakedDomains").count("{")
            or len(nature) != body("BakedNature").count("{")):
        raise ValueError("RegionPropAssets の材質表を読めません")
    return maps


def registry_textures(path, index):
    if not path.exists() or probe_assets.is_lfs_pointer(path):
        return {}
    pattern = r"- AssetPath: (.+)\n\s*Texture: {fileID: -?\d+, guid: ([a-f0-9]{32})"
    return {key: index.get(guid) for key, guid in re.findall(pattern, path.read_text(encoding="utf8"))}


def valid_hash(value):
    return isinstance(value, str) and bool(re.fullmatch(r"[0-9a-fA-F]{64}", value))


def source_problem(path):
    """ファイルを明記した組だけを使う。出力または変換元のハッシュ記録を調べる。"""
    filename = "model-source.json" if path.suffix.lower() == ".fbx" else "texture-source.json"
    for parent in path.parents:
        if parent == Path("."):
            break
        manifest = parent / filename
        if not manifest.is_file():
            continue
        try:
            doc = json.loads(manifest.read_text(encoding="utf-8-sig"))
        except (OSError, ValueError):
            return f"{manifest.name} 読取不能"
        relative = path.relative_to(parent).as_posix()
        for group in doc.get("sets", [doc]):
            files = {f if isinstance(f, str) else f.get("fbx"): f for f in group.get("files", [])}
            if relative not in files:
                continue
            entry = files[relative]
            hashes = [entry.get("fbxSha256")] if isinstance(entry, dict) else []
            hashes += [lod.get("fbxSha256") for lod in group.get("lods", []) if lod.get("file") == relative]
            sha = group.get("sha256")
            hashes.append(sha.get(relative) if isinstance(sha, dict) else sha)
            # 出力ごとの台帳がある時は、別ファイルや原料のハッシュで穴を埋めない。
            if sha is None and not group.get("lods") and not isinstance(entry, dict):
                hashes.append(group.get("recipeSha256"))
                inputs = [i.get("sha256") for i in group.get("inputs", [])]
                source = group.get("sourceSha256")
                if source:
                    inputs.extend(source.values() if isinstance(source, dict) else [source])
                if inputs and all(map(valid_hash, inputs)):
                    hashes.append(inputs[0])
            missing = [k for k in ("source", "license") if not str(group.get(k) or "").strip()]
            if not any(map(valid_hash, hashes)):
                missing.append("SHA-256")
            return ", ".join(missing)
    return f"{filename} に記録なし"


def inspect_materials(fbx, slots, index, surfaces, textures):
    """ScatteredModels_KeepTheirOwnBakedTexture と同様に全LODの焼き込み材質を照合。"""
    assigned = {name: (mat, tex) for name, mat, tex in probe_assets.unity_materials(fbx, index)}
    errors, images = [], set()
    checked = 0
    for slot in set(slots) | assigned.keys():
        mat, tex = assigned.get(slot, (None, None))
        if tex:
            images.add(tex)
        text = mat.read_text(encoding="utf8", errors="replace") if mat and mat.is_file() else ""
        name = re.search(r"^  m_Name: (.+)$", text, re.M)
        actual = name[1] if name else slot
        if not any(n.lower().startswith("ds011_baked_") for n in (slot, actual)):
            continue
        checked += 1
        if slot in assigned and (not text or probe_assets.is_lfs_pointer(mat)):
            errors.append(f"{slot}: 割当材質を読めない")
            continue
        if actual != slot:
            errors.append(f"{slot} → {actual}")
        key = actual.lower().removeprefix("ds011_baked_")
        if key not in surfaces:
            errors.append(f"{actual}: 材質表にない")
            continue
        paths, cutout = surfaces[key]
        # 基本色の無い材質は PackedSurface の登録だけを確認する。
        base = next((guid for kind, fid, guid in probe_assets.TEXENV_RE.findall(text)
                     if kind == "_BaseMap" and fid != "0"), None)
        if not base:
            images.update(Path(path) for path in paths)
            continue
        own = index.get(base)
        if not own or own.as_posix() != paths[0]:
            errors.append(f"{actual}: _BaseMap {own} ≠ {paths[0]}")
        for path in paths:
            target = textures.get(path)
            if not target or target.as_posix() != path or not target.is_file() or probe_assets.is_lfs_pointer(target):
                errors.append(f"{actual}: 登録画像 {path} → {target}")
            else:
                images.add(target)
        if re.search(r"^\s*- _ALPHATEST_ON\s*$", text, re.M) and not cutout:
            errors.append(f"{actual}: 切り抜きなし")
    return checked, errors, images


def variants(catalog, registry):
    """目録の名前を優先。別名は同じ品目の中で一意の時だけ対応させる。"""
    by_id = defaultdict(dict)
    for entry in registry:
        group = by_id[entry["catalog"]]
        if entry["variant"] in group:
            raise ValueError(f"登録が重複: {entry}")
        group[entry["variant"]] = entry
    for prop in catalog["props"]:
        cid = prop["id"]
        group = by_id[cid]
        names = prop["meshVariants"]
        for name in names:
            entry = group.pop(name, None)
            if entry is None:
                candidates = [key for key in group if key not in names and key.endswith("__" + name)]
                if len(candidates) == 1:
                    entry = group.pop(candidates[0])
            yield cid, name, True, entry
        for name, entry in group.items():
            yield cid, name, False, entry


def usage_errors(catalog):
    checker = runpy.run_path(str(ROOT / "scripts/check-prop-usage.py"))
    errors = checker["check"](ROOT, catalog) + checker["check_matrix"](catalog)[0]
    owners = {p["id"]: p["id"] for p in catalog["props"]}
    owners.update({r["id"]: r.get("catalogId") for r in catalog["worldMatrix"]["rows"]})
    grouped = defaultdict(list)
    for error in errors:
        grouped[owners.get(error.partition(":")[0])].append(error)
    return grouped


def build_rows(catalog, registry, assets, measures, index, surfaces, textures, usage, criteria, ids):
    by_subject = defaultdict(list)
    for m in measures:
        by_subject[m["subject"]].append(m)
    rows = []
    for cid, name, declared, entry in variants(catalog, registry):
        subject = f"{cid}/{name}"
        registered = entry["variant"] if entry else None
        key = f"{cid}/{registered}"
        if ids and not ids.intersection((cid, subject, key)):
            continue
        lods = {}
        missing = []
        for level in ("lod0", "lod1", "lod2"):
            guid = entry and entry[level]
            if not guid and level != "lod0":
                continue
            path = index.get(guid)
            if not path or path.as_posix() not in assets or not path.is_file() or probe_assets.is_lfs_pointer(path):
                missing.append(f"{level}: {path or guid or '未登録'}")
            else:
                lods[level] = path.as_posix()

        values = list(by_subject[key]) if entry else []
        details = {"usage": usage.get(None, []) + usage.get(cid, [])}
        files = set()
        checked = 0
        mismatches = []
        density = ""
        for level, path in lods.items():
            data = assets[path]
            if level == "lod0":
                density = data["density_status"]
            values.extend(m for m in by_subject[path] if m["metric"] != "asset.catalog_extent_ratio_log10")
            files.add(Path(path))
            count, errors, images = inspect_materials(
                Path(path), json.loads(data["material_slots"]), index, surfaces, textures)
            checked += count
            mismatches.extend(errors)
            files.update(images)
        if checked:
            details["material"] = sorted(set(mismatches))
        if files:
            details["source"] = [f"{p.as_posix()}: {problem}" for p in sorted(files)
                                 if (problem := source_problem(p))]
        for label, errors in details.items():
            values.append({"subject": subject, "metric": f"prop.{label}_errors", "value": len(errors)})
        results = judge.judge(criteria, [{"measurements": values}])
        checks = {r["id"]: LABEL[r["verdict"]] for r in results}
        if "lod0" in lods and assets[lods["lod0"]].get("color_status") == "unassessed:group<6":
            checks["asset.color_consistency"] = "比較なし"
        if density == "unassessed:group<6":
            checks["asset.density_consistency"] = "比較なし"
        if density == "unassessed:unknown-role":
            checks["asset.density_consistency"] = "未判定"
        if "lod0" not in lods or checks["asset.catalog_size"] == "検査なし":
            checks["asset.catalog_size"] = "未判定"
        if entry and entry["lod1"] and checks["asset.lod_size"] == "検査なし":
            checks["asset.lod_size"] = "未判定"
        if missing:
            details["missing"] = missing
            verdict = "未判定"
        elif "不合格" in checks.values():
            verdict = "不合格"
        elif "未判定" in checks.values():
            verdict = "未判定"
        elif any(v != "合格" for v in checks.values()):
            verdict = "警告"
        else:
            verdict = "合格"
        rows.append(dict(id=cid, variant=name, catalogVariant=declared, registeredVariant=registered,
                         verdict=verdict, lods=lods, checks=checks, details=details,
                         measurements=[m for r in results for m in r["worst"]]))
    return rows


def write_table(out, rows, run):
    out.mkdir(parents=True, exist_ok=True)
    doc = {"run": run, "counts": Counter(row["verdict"] for row in rows), "rows": rows}
    (out / "prop-gate.json").write_text(json.dumps(doc, ensure_ascii=False, indent=2), encoding="utf8")
    fields = ["id", "variant", "catalogVariant", "registeredVariant", "verdict", "lod0", "lod1", "lod2"]
    with (out / "prop-gate.csv").open("w", encoding="utf-8-sig", newline="") as f:
        writer = csv.DictWriter(f, fieldnames=fields + list(rows[0]["checks"]) + ["details"])
        writer.writeheader()
        for row in rows:
            writer.writerow({**{k: row.get(k) for k in fields}, **row["lods"], **row["checks"],
                             "details": json.dumps(row["details"], ensure_ascii=False)})
    print(out, len(rows), dict(doc["counts"]))


def gate_criteria():
    criteria = judge.load_json(CRITERIA)
    criteria["criteria"] = [c for c in criteria["criteria"] if c.get("probe") in
                            ("vastcore.assets", "vastcore.prop_gate") and not c.get("disabled")]
    return criteria


def main(argv=None):
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--ids", nargs="+", default=[])
    parser.add_argument("--assets", type=Path, help="同じチェックアウトの measurements.json と assets.csv のある場所")
    args = parser.parse_args(argv)
    if Path.cwd() != ROOT:
        parser.error("リポジトリ直下で実行してください")
    ids = {key.strip() for arg in args.ids for key in arg.split(",") if key.strip()}
    catalog = judge.load_json(CATALOG)
    registry = probe_assets.read_registry(REGISTRY)
    valid = set()
    for cid, name, _, entry in variants(catalog, registry):
        valid.add(cid)
        valid.add(f"{cid}/{name}")
        if entry:
            valid.add(f"{cid}/{entry['variant']}")
    if ids - valid or (args.ids and not ids):
        parser.error(f"不明な id: {sorted(ids - valid)}")
    out = OUTPUT / datetime.now().strftime("%Y%m%d-%H%M%S-%f")
    folder = args.assets or out / "assets"
    commit = subprocess.run(["git", "rev-parse", "HEAD"], capture_output=True, text=True).stdout.strip()
    if not args.assets:
        probe_assets.main(["--out", str(folder), "--commit", commit])
    run = judge.load_json(folder / "measurements.json")
    measured = run["run"].get("commit")
    if measured and commit and not commit.startswith(measured):
        parser.error("測定時とコミットが違います。--assets を外して再測定してください")
    with (folder / "assets.csv").open(encoding="utf8", newline="") as f:
        reader = csv.DictReader(f)
        if "material_slots" not in reader.fieldnames:
            parser.error("材質名のない旧測定です。--assets を外して再測定してください")
        assets = {r["path"]: r for r in reader}
    index = probe_assets.build_guid_index(Path("Assets"))
    rows = build_rows(catalog, registry, assets, run["measurements"], index,
                      baked_surfaces(SURFACES.read_text(encoding="utf8")),
                      registry_textures(REGISTRY, index), usage_errors(catalog), gate_criteria(), ids)
    write_table(out, rows, {**run["run"], "measured_at": run["measured_at"],
                            "assets": str(folder), "ids": sorted(ids)})


if __name__ == "__main__":
    main()
