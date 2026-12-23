import unittest

from probe_assets import measure_density


def model(name, extent=2, tris=100, category="Models/CNT"):
    return dict(path=name + ".fbx", category=category, extent_m=extent, area_m2=extent**2, tris=tris)


class DensityTests(unittest.TestCase):
    def test_limit_before_regression_and_lod_filter(self):
        rows = [model(str(i), i, i**2) for i in (1, 2, 3, 4, 5, 50)]
        rows += [model("large", 50.001, 1), model("small_lod1"), model("tree_far")]
        measure_density(rows, 50)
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
        self.assertGreater(rows[-2]["density_vs_category"], 1)
        self.assertTrue(0.7 < rows[-1]["density_vs_category"] < 1)


if __name__ == "__main__":
    unittest.main()
