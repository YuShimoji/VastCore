"""DS-018: 実際の測定・判定経路に小さな登録表と材質を渡す。"""
import csv
import json
import os
import tempfile
import unittest
from contextlib import nullcontext
from pathlib import Path
from unittest.mock import patch

import prop_gate as gate
import probe_assets


def put(path, text):
    path = Path(path)
    path.parent.mkdir(parents=True, exist_ok=True)
    path.write_text(text, encoding="utf8")


def asset(path, guid, meta=""):
    put(path, "fixture")
    put(str(path) + ".meta", f"guid: {guid}\n{meta}")


class GateTests(unittest.TestCase):
    def setUp(self):
        temp = tempfile.TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        self.addCleanup(os.chdir, os.getcwd())
        os.chdir(temp.name)
        self.surfaces = gate.baked_surfaces(gate.SURFACES.read_text(encoding="utf8"))
        self.fbx = Path("Assets/Art/Models/NAT/sample__a_lod0.fbx")
        self.mat = Path("Assets/fern.mat")
        self.slot = "DS011_Baked_fern_02"
        self.registry = Path("registry.asset")
        self.source = self.fbx.parent / "model-source.json"
        self.catalog = {"props": [{"id": "sample", "meshVariants": ["a", "absent"], "dimensionsM": {"x": 1}}]}
        put("catalog.json", json.dumps(self.catalog))
        asset(self.fbx, "a"*32, f"type: UnityEngine:Material\n  name: {self.slot}\n  second: {{fileID: 1, guid: {'b'*32}}}")
        asset(self.mat, "b"*32)
        self.set_base("c")
        registry = f"    CatalogId: sample\n    - Variant: sample__a\n      Lod0: {{fileID: 1, guid: {'a'*32}}}\n"
        self.images, cutout = self.surfaces["fern_02"]
        self.assertTrue(cutout)
        for path, guid in zip(self.images, "cde"):
            asset(path, guid*32)
            registry += f"  - AssetPath: {path}\n    Texture: {{fileID: 1, guid: {guid*32}}}\n"
        put(self.registry, registry)
        for manifest, files in [(self.source, [self.fbx.name]),
                                (Path(self.images[0]).parent / "texture-source.json", [Path(p).name for p in self.images])]:
            put(manifest, json.dumps({"sets": [{"files": files, "source": "fixture", "license": "CC0",
                                                 "sha256": {name: "1"*64 for name in files}}]}))

    def set_base(self, guid):
        put(self.mat, f"  m_Name: {self.slot}\n  - _ALPHATEST_ON\n  - _BaseMap:\n    m_Texture: {{fileID: 1, guid: {guid*32}}}")

    def rows(self, extent=1, usage=None, bottom=0):
        # FBXのバイナリ解読だけを代替する。寸法比・比較群・登録と材質の参照は本番と共通。
        sample = dict(lo=[0, bottom, 0], dims=[extent, 1, 1], tris=42, textures=[], material_slots=[self.slot], has_uv=True)
        with (patch.object(probe_assets, "measure_fbx", return_value=sample) if extent else nullcontext()):
            probe_assets.main(["--catalog", "catalog.json", "--registry", str(self.registry), "--out", "probe"])
        with open("probe/assets.csv", encoding="utf8", newline="") as f:
            assets = {r["path"]: r for r in csv.DictReader(f)}
        run = gate.judge.load_json(Path("probe/measurements.json"))
        index = probe_assets.build_guid_index(Path("Assets"))
        return gate.build_rows(self.catalog, probe_assets.read_registry(self.registry), assets,
                               run["measurements"], index, self.surfaces, gate.registry_textures(self.registry, index),
                               usage or {}, gate.gate_criteria(), set())

    def assert_failure(self, criterion, **kwargs):
        row = self.rows(**kwargs)[0]
        self.assertEqual(row["verdict"], "不合格")
        self.assertEqual([k for k, v in row["checks"].items() if v == "不合格"], [criterion])

    def test_good_and_unregistered(self):
        row, absent = self.rows()
        self.assertEqual(row["variant"], "a")
        self.assertEqual(row["registeredVariant"], "sample__a")
        self.assertEqual(row["verdict"], "警告")
        self.assertEqual(row["checks"]["asset.density_consistency"], "比較なし")
        self.assertEqual(row["checks"]["asset.lod_size"], "検査なし")
        for key in ("prop.source", "prop.material", "asset.catalog_size", "asset.uv"):
            self.assertEqual(row["checks"][key], "合格")
        self.assertEqual(absent["verdict"], "未判定")

    def test_pivot_and_small_color_group(self):
        self.catalog["props"][0].update(pivotRule="stackable_upright", deformClass="shrub")
        put("catalog.json", json.dumps(self.catalog))
        with patch.object(probe_assets, "image_sv", return_value=(100, 100)):
            row = self.rows()[0]
            self.assertEqual(row["checks"]["asset.pivot"], "合格")
            if probe_assets.PIL_AVAILABLE:
                self.assertEqual(row["checks"]["asset.color_consistency"], "比較なし")
            self.assert_failure("asset.pivot", bottom=.2)

    def test_wrong_base_map(self):
        rock = self.surfaces["rock_moss_set_01"][0][0]
        asset(rock, "f"*32)
        put(Path(rock).parent / "texture-source.json", json.dumps(
            {"files": [Path(rock).name], "source": "fixture", "license": "CC0", "sha256": "2"*64}))
        self.set_base("f")
        self.assert_failure("prop.material")

    def test_missing_baked_mapping_before_fallback(self):
        del self.surfaces["fern_02"]
        self.assert_failure("prop.material")

    def test_registry_points_at_wrong_image(self):
        put(self.registry, self.registry.read_text().replace("c"*32, "d"*32))
        self.assert_failure("prop.material")

    def test_double_size(self):
        self.assert_failure("asset.catalog_size", extent=2)

    def test_real_fern_at_double_catalog_size(self):
        fern = gate.ROOT / "Assets/Art/Models/NAT/nat_forest_fern/nat_forest_fern__fern_02_a_lod0.fbx"
        if not fern.is_file() or probe_assets.is_lfs_pointer(fern):
            self.skipTest("実物のシダが未取得")
        self.fbx.write_bytes(fern.read_bytes())
        measured = probe_assets.measure_fbx(self.fbx)
        self.assertIn(self.slot, measured["material_slots"])
        self.catalog["props"][0]["dimensionsM"]["x"] = max(measured["dims"]) / 2
        put("catalog.json", json.dumps(self.catalog))
        self.assert_failure("asset.catalog_size", extent=None)

    def test_missing_source(self):
        self.source.unlink()
        self.assert_failure("prop.source")

    def test_missing_texture_hash(self):
        path = Path(self.images[0]).parent / "texture-source.json"
        doc = gate.judge.load_json(path)
        del doc["sets"][0]["sha256"][Path(self.images[0]).name]
        put(path, json.dumps(doc))
        self.assert_failure("prop.source")

    def test_usage_error(self):
        self.assert_failure("prop.usage", usage={"sample": ["sample: invalid lifecycle"]})

    def test_csv_matches_json(self):
        gate.write_table(Path("out"), self.rows(), {})
        rows = gate.judge.load_json(Path("out/prop-gate.json"))["rows"]
        with open("out/prop-gate.csv", encoding="utf-8-sig", newline="") as f:
            csv_rows = list(csv.DictReader(f))
        self.assertEqual(len(rows), len(csv_rows))
        for row, flat in zip(rows, csv_rows):
            for key in ("id", "variant", "verdict"):
                self.assertEqual(row[key], flat[key])
            self.assertEqual(row["checks"], {k: flat[k] for k in row["checks"]})

    def test_pointer_and_missing_file(self):
        put(self.fbx, "version https://git-lfs.github.com/spec/v1")
        self.assertEqual(self.rows()[0]["verdict"], "未判定")
        self.fbx.unlink()
        self.assertEqual(self.rows()[0]["verdict"], "未判定")

    def test_catalog_and_registry_covered_once(self):
        catalog = gate.judge.load_json(gate.CATALOG)
        registry = probe_assets.read_registry(gate.REGISTRY)
        rows = list(gate.variants(catalog, registry))
        self.assertCountEqual([(cid, name) for cid, name, declared, _ in rows if declared],
                              [(p["id"], name) for p in catalog["props"] for name in p["meshVariants"]])
        self.assertCountEqual([entry for *_, entry in rows if entry], registry)
        self.assertEqual(len(rows), len({(cid, name) for cid, name, *_ in rows}))


if __name__ == "__main__":
    unittest.main()
