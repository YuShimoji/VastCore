import unittest

from pathlib import Path
from tempfile import TemporaryDirectory
from importlib.util import find_spec

import judge
from probe_assets import color_scores, image_sv, measure_density, pivot_score


class PlacementColorTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        doc = judge.load_json(Path(__file__).resolve().parents[2] / "docs/quality/criteria.json")
        cls.rules = {c["id"]: c for c in doc["criteria"]}

    def test_contact_and_shift(self):
        rule = self.rules["asset.pivot"]
        for kind, bottom in [("stackable_upright", 0), ("natural_embed", -.25),
                             ("rubble_scatter", -.1), ("modular_snap", 0)]:
            self.assertEqual(judge.verdict_of(rule, pivot_score(kind, bottom, 1)), "pass")
        for offset in (-.2, .2):
            self.assertEqual(judge.verdict_of(rule, pivot_score("stackable_upright", offset, 1)), "fail")
        for height, offset in [(1, .05), (5, .2)]:
            self.assertEqual(judge.verdict_of(rule, pivot_score("stackable_upright", offset, height)), "pass")

    def test_color_outliers_and_small_group(self):
        rule = self.rules["asset.color_consistency"]
        peers = {i: (100, 100 + i) for i in range(-2, 3)}
        self.assertEqual(color_scores(peers), {})
        for pair, expected in [((100, 100), "pass"), ((100, 106), "warn"),
                               ((100, 220), "fail"), ((200, 100), "fail")]:
            scores = color_scores({**peers, "sample": pair})
            self.assertEqual(judge.verdict_of(rule, scores["sample"]), expected)

    @unittest.skipUnless(find_spec("PIL"), "Pillow required for image decoding")
    def test_transparent_pixels(self):
        from PIL import Image
        with TemporaryDirectory() as tmp:
            path = Path(tmp) / "color.png"
            image = Image.new("RGBA", (2, 1), (255, 0, 0, 0))
            image.save(path)
            self.assertIsNone(image_sv(path))
            image.putpixel((0, 0), (90, 90, 90, 255))
            image.save(path)
            self.assertEqual(image_sv(path), (0, 90))


def model(name, extent=2, tris=100, category="Models/CNT"):
    return dict(path=name + ".fbx", category=category, extent_m=extent, area_m2=extent**2, tris=tris)


class DensityTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        doc = judge.load_json(Path(__file__).resolve().parents[2] / "docs/quality/criteria.json")
        cls.rule = next(c for c in doc["criteria"] if c["id"] == "asset.density_consistency")

    def test_density_verdict_boundaries(self):
        for value, expected in ((0.7, "pass"), (0.700001, "warn"), (1.0, "warn"), (1.000001, "fail")):
            with self.subTest(value=value):
                self.assertEqual(judge.verdict_of(self.rule, value), expected)

    def test_limit_before_regression_and_lod_filter(self):
        rows = [model(str(i), i, i**2) for i in (1, 2, 3, 4, 5, 50)]
        rows += [model("large", 50.001, 1), model("small_lod1"), model("tree_far")]
        measure_density(rows, self.rule["applies_to"]["extent_m_max"])
        self.assertEqual(rows[6]["density_status"], "excluded:extent>50m")
        for row in rows[:6]:
            self.assertAlmostEqual(row["density_vs_category"], 0)
            self.assertEqual(row["density_group_size"], 6)
        for row in rows[6:]:
            self.assertIsNone(row["density_vs_category"])
        measure_density(rows, 49)
        self.assertEqual(rows[0]["density_status"], "unassessed:group<6")

    def test_package_roles_and_unknown_are_not_pooled(self):
        rows = [model(name, category="EnvironmentPackages/Test") for name in (
            "OfficeGlazing", "FloatingLeaves", "OfficeShell", "Library",
            "OfficeInteriorDetails", "OfficeFileDrawer", "NewPart")]
        measure_density(rows, 50)
        self.assertEqual(len({r["density_group"] for r in rows}), 7)
        self.assertTrue(all(r["density_vs_category"] is None for r in rows))
        self.assertEqual(rows[-1]["density_status"], "unassessed:unknown-role")

    def test_layout_context_and_cluster_keep_cross_package_peers(self):
        rows = [model(name, category="EnvironmentPackages/Test") for name in (
            "BrickBungalow_lod0", "ShopBuilding_BrickVerandah_lod0", "RainPilotCottage",
            "decayed_stump_lod0", "uprooted_nurse_log_lod0")]
        rows.append(model("nat_dry_root_log__exposed_root_stump_lod0", category="Models/NAT"))
        measure_density(rows, 50)
        groups = [r["density_group"] for r in rows]
        self.assertEqual(groups[0], groups[1])
        self.assertNotEqual(groups[0], groups[2])
        self.assertEqual(groups[3], groups[5])
        self.assertNotEqual(groups[3], groups[4])

    def test_same_role_outliers_remain_visible(self):
        rows = [model(f"ReedStandEast{i}_lod0", tris=n, category="EnvironmentPackages/Wetland")
                for i, n in enumerate([100] * 5 + [1, 600])]
        measure_density(rows, 50)
        self.assertEqual(rows[-2]["density_side"], "coarse")
        self.assertEqual(judge.verdict_of(self.rule, rows[-2]["density_vs_category"]), "fail")
        self.assertEqual(judge.verdict_of(self.rule, rows[-1]["density_vs_category"]), "warn")


if __name__ == "__main__":
    unittest.main()
