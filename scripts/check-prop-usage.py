"""Check DS-011 prop metadata and the per-file legacy reference ledger."""

import argparse
import hashlib
import json
import re
from pathlib import Path
from tempfile import TemporaryDirectory


# The runtime registry embeds a copy of the catalog, and with it the ledger's own
# match words. Only that field is skipped; model and texture references still count.
REGISTRY = "Assets/Resources/RegionMap3D/RegionPropAssetRegistry.asset"
CATALOG_COPY = re.compile(rb"^  PlacementCatalogJson:.*?(?=^  \w|\Z)", re.M | re.S)


def scan_files(root, scan):
    extensions = set(scan["extensions"])
    for name in scan["roots"]:
        directory = root / name
        if not directory.is_dir():
            raise FileNotFoundError(directory)
        for path in directory.rglob("*"):
            if path.suffix.lower() not in extensions or not path.is_file():
                continue
            relative = path.relative_to(root).as_posix()
            if any(relative.startswith(ex) if ex.endswith("/") else relative == ex
                   for ex in scan["exclude"]):
                continue
            content = path.read_bytes()
            if relative == REGISTRY:
                content = CATALOG_COPY.sub(b"", content)
            yield relative, content


def check(root, catalog):
    errors = []
    classes = catalog["deformStandard"]["maxAmount"]
    for prop in catalog["props"]:
        name = prop["id"]
        state = prop.get("lifecycle")
        if state not in ("accepted", "candidate", "legacy", "retired"):
            errors.append(f"{name}: invalid lifecycle {state!r}")
        if state == "accepted" and not prop.get("acceptance"):
            errors.append(f"{name}: missing acceptance")
        if state == "legacy" and not prop.get("replacedBy"):
            errors.append(f"{name}: missing replacedBy")
        if prop.get("deformClass") not in classes:
            errors.append(f"{name}: invalid deformClass {prop.get('deformClass')!r}")

    ledger = catalog["legacyLedger"]
    assets = ledger["assets"]
    patterns = {a["id"]: [s.encode("utf-8") for s in a["match"]] for a in assets}
    counts = {a["id"]: {} for a in assets}
    for path, content in scan_files(root, ledger["scan"]):
        for name, words in patterns.items():
            count = sum(content.count(word) for word in words)
            if count:
                counts[name][path] = count

    for asset in assets:
        name = asset["id"]
        actual, uses = counts[name], asset["uses"]
        for path in sorted(actual.keys() | uses.keys()):
            found, allowed = actual.get(path, 0), uses.get(path, 0)
            if found > allowed:
                reason = "unregistered" if path not in uses else "increased"
                action = "remove new references"
            elif found < allowed:
                reason = "stale"
                action = f"set uses to {found}" if found else "remove uses entry"
            else:
                continue
            errors.append(f"{name}: {path}: {reason} (uses={allowed}, actual={found}), {action}")
    return errors


def check_matrix(catalog):
    """Rows of the needed-props table; returns errors and the biomes covered in every layer."""
    matrix, errors, seen, covered = catalog["worldMatrix"], [], set(), set()
    props = {p["id"] for p in catalog["props"]}
    for row in matrix["rows"]:
        name, size = row["id"], row.get("sizeM")
        if name in seen:
            errors.append(f"{name}: duplicate id")
        seen.add(name)
        for key, allowed in (("landUse", "landUses"), ("layer", "layers"),
                             ("supply", "supply"), ("route", "routes")):
            if row.get(key) not in matrix[allowed]:
                errors.append(f"{name}: invalid {key} {row.get(key)!r}")
        if not row.get("biomes") or set(row["biomes"]) - set(matrix["biomes"]):
            errors.append(f"{name}: invalid biomes {row.get('biomes')!r}")
        if not row.get("sources") or not all(s.startswith("https://") for s in row["sources"]):
            errors.append(f"{name}: missing source URL")
        if not (isinstance(size, list) and len(size) == 2
                and all(isinstance(v, (int, float)) for v in size) and 0 < size[0] <= size[1]):
            errors.append(f"{name}: invalid sizeM {size!r}")
        if row.get("deformClass") not in catalog["deformStandard"]["maxAmount"]:
            errors.append(f"{name}: invalid deformClass {row.get('deformClass')!r}")
        if (row.get("supply") == "have") != (row.get("catalogId") in props):
            errors.append(f"{name}: supply and catalogId disagree")
        covered |= {(b, row.get("layer")) for b in row.get("biomes") or []}
    for item in matrix["notNeeded"]:
        if not item.get("reason"):
            errors.append(f"notNeeded {item.get('biome')}/{item.get('layer')}: missing reason")
        covered.add((item.get("biome"), item.get("layer")))
    done = [b for b in matrix["biomes"] if all((b, layer) in covered for layer in matrix["layers"])]
    return errors, done


def self_test():
    uses = {"Assets/A.cs": 2}
    catalog = {
        "props": [], "deformStandard": {"maxAmount": {}},
        "legacyLedger": {
            "scan": {"roots": ["Assets"], "extensions": [".cs"], "exclude": []},
            "assets": [{"id": "old", "match": ["Board", "guid"], "uses": uses}],
        },
    }
    with TemporaryDirectory() as tmp:
        root = Path(tmp)
        (root / "Assets").mkdir()
        original = root / "Assets/A.cs"
        original.write_bytes(b"Board guid")
        if check(root, catalog):
            raise AssertionError("matching ledger rejected")
        for reason, content, extra in [
            ("increased", b"Board guid Board", b""),
            ("unregistered", b"Board guid", b"Board"),
            ("stale", b"guid", b""),
        ]:
            original.write_bytes(content)
            (root / "Assets/B.cs").write_bytes(extra)
            errors = check(root, catalog)
            if len(errors) != 1 or f": {reason} (" not in errors[0]:
                raise AssertionError(f"expected {reason}, got {errors}")
            print("PASS: rejected", errors[0])

        original.write_bytes(b"Board guid")
        (root / "Assets/B.cs").write_bytes(b"")
        catalog["legacyLedger"]["scan"]["extensions"].append(".asset")
        registry = root / REGISTRY
        registry.parent.mkdir(parents=True)
        copy = b'  PlacementCatalogJson: "Board\n    guid"\n'
        registry.write_bytes(b"  Catalogs: []\n" + copy + b"  Textures: []\n")
        if check(root, catalog):
            raise AssertionError("embedded catalog copy counted as a use")
        registry.write_bytes(copy + b"  Textures: guid\n")
        if len(check(root, catalog)) != 1:
            raise AssertionError("registry reference missed")
        print("PASS: registry catalog copy skipped, registry references kept")

    row = {"id": "a", "biomes": ["B"], "landUse": "u", "layer": "l", "supply": "have", "route": "r",
           "sources": ["https://x"], "sizeM": [1, 2], "deformClass": "c", "catalogId": "p"}
    matrix = {"biomes": ["B"], "landUses": ["u"], "layers": ["l"], "supply": ["have"],
              "routes": ["r"], "rows": [row], "notNeeded": []}
    catalog = {"props": [{"id": "p"}], "deformStandard": {"maxAmount": {"c": {}}}, "worldMatrix": matrix}
    if check_matrix(catalog) != ([], ["B"]):
        raise AssertionError("valid matrix rejected")
    for bad in ({"sources": []}, {"sizeM": None}, {"sizeM": [2, 1]}, {"catalogId": None}, {"layer": "x"}):
        matrix["rows"] = [{**row, **bad}]
        if len(check_matrix(catalog)[0]) != 1:
            raise AssertionError(f"matrix accepted {bad}")
    matrix["rows"] = [row, dict(row)]
    if len(check_matrix(catalog)[0]) != 1:
        raise AssertionError("matrix accepted a duplicate id")
    print("PASS: rejected 6 bad matrix rows")


def main():
    from quality import evidence

    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--self-test", action="store_true")
    parser.add_argument("--out", type=Path)
    evidence.options(parser)
    args = parser.parse_args()
    evidence.configure(parser, args)
    if args.self_test:
        self_test()
        return 0
    root = Path(__file__).resolve().parents[1]
    path = root / "docs/02_design/environment-props-catalog.json"
    catalog = json.loads(path.read_text(encoding="utf-8-sig"))
    if args.card:
        if not args.out:
            parser.error("--card requires --out")
        scan = catalog["legacyLedger"]["scan"]
        inputs = dict(code=evidence.digest(Path(__file__)), recipe=evidence.digest(path),
                      assets=evidence.fingerprint({name: hashlib.sha256(data).hexdigest()
                                                   for name, data in scan_files(root, scan)}))
        report = args.out / "prop-usage.json"
        stage = evidence.Stage(args, args.out, "prop-usage", inputs, [report],
                               "check VC-013 strict rendered smoke for all 11 landings, K4 minimum and K5 delta"
                               if args.card == "VC-011" and args.candidate.startswith("aadcc1f0")
                               else "review prop usage")
        if not stage.begin():
            return 0
    matrix_errors, done = check_matrix(catalog)
    errors = check(root, catalog) + matrix_errors
    if args.card:
        report.write_text(json.dumps(dict(props=len(catalog["props"]), complete=done, errors=errors),
                                     ensure_ascii=False, indent=2), encoding="utf-8")
        stage.finish(not errors, "; ".join(errors))
    if errors:
        for error in errors:
            print("FAIL:", error)
        return 1
    assets = catalog["legacyLedger"]["assets"]
    total = sum(sum(a["uses"].values()) for a in assets)
    print(f"PASS: {len(catalog['props'])} props, {len(assets)} legacy assets, {total} references")
    print(f"worldMatrix: {len(catalog['worldMatrix']['rows'])} rows, "
          f"{len(done)}/{len(catalog['worldMatrix']['biomes'])} biomes complete {done}")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
