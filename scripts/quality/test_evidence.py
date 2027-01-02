"""Receipt checks, including real QuarterRooms inputs; no Player is launched."""
import json
import subprocess
import sys
import tempfile
import unittest
from pathlib import Path
from types import SimpleNamespace
from unittest.mock import patch

import evidence as ev
import run


class EvidenceTests(unittest.TestCase):
    def setUp(self):
        temp = tempfile.TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        self.root = Path(temp.name)
        self.args = SimpleNamespace(card="VC-012", candidate="52555fa9", device="J",
                                    resume=True, independent=False)
        self.file = self.root / "layout.json"

    def stage(self, **inputs):
        return ev.Stage(self.args, self.root, "layout", inputs, [self.file], "capture")

    def test_detail_rejects_changed_inputs_missing_evidence_and_boundary_leaks(self):
        inputs = dict(seed=49, views=[dict(id="foot")])
        with self.assertRaises(ValueError):
            ev.check_detail_pair(inputs, inputs, self.file)
        rows = [dict(layer=k, inside=k!="tree", normal=1, detail=int(k=="tree"), restored=1)
                for k in ("tussock", "outcrop", "tree")]
        def save():
            self.file.write_text(json.dumps([dict(view="foot", rows=rows)]))
        save()
        ev.check_detail_pair(inputs, inputs, self.file)
        with self.assertRaises(ValueError):
            ev.check_detail_pair(inputs, dict(inputs, seed=50), self.file)
        rows[-1]["detail"] = 0
        save()
        with self.assertRaises(ValueError):
            ev.check_detail_pair(inputs, inputs, self.file)

    def test_probe_ignores_build_revision_but_tracks_terrain_settings(self):
        dll = self.root / "QualityProbe.dll"
        cmd = ["dotnet", dll, "--seed", 9, "--grid", 1, "--out", self.root, "--commit", "abc1234"]
        with patch.object(subprocess, "check_output", return_value="fixture"):
            dll.write_bytes(b"first build")
            first = run.probe_inputs("terrain", cmd, self.root)
            cmd[-1] = "def5678"
            dll.write_bytes(b"second build")
            self.assertEqual(first, run.probe_inputs("terrain", cmd, self.root))
            self.assertNotEqual(first, run.probe_inputs("terrain", cmd + ["--surface-state"], self.root))

    def test_partial_failed_changed_and_missing_are_not_reused(self):
        stage = self.stage()
        self.assertTrue(stage.begin())
        self.file.write_text("old")
        self.assertTrue(self.stage().begin())  # interrupted with old output
        stage.finish(False, "failed")
        self.assertTrue(self.stage().begin())
        stage.finish(True)
        self.assertFalse(self.stage().begin())
        self.file.write_text("new")
        self.assertTrue(self.stage().begin())
        stage.finish(True)
        self.file.unlink()
        self.assertTrue(self.stage().begin())
        self.assertFalse(stage.finish(True))

    def test_only_matching_inputs_can_resume(self):
        stage = self.stage(seed=9)
        stage.begin()
        self.file.write_text("generated")
        stage.finish(True)
        self.assertFalse(self.stage(seed=9).begin())
        for key, value in (("device", "other"), ("candidate", "aaaabbbb"), ("independent", True)):
            before = getattr(self.args, key)
            setattr(self.args, key, value)
            self.assertTrue(self.stage(seed=9).begin())
            setattr(self.args, key, before)
            stage.write()
        self.assertTrue(self.stage(seed=49).begin())

    def test_real_comparisons_resume_only_unchanged_cases(self):
        table = self.root / "table.json"
        recipe = ev.load(ev.ROOT / "scripts/quarter_rooms.json")
        out = self.root / "quarter"

        def generate():
            table.write_text(json.dumps(recipe), encoding="utf-8")
            subprocess.run([sys.executable, "scripts/quarter_rooms.py", "--table", table,
                            "--output", out, "--comparisons", "--card", self.args.card,
                            "--candidate", self.args.candidate, "--device", self.args.device, "--resume"],
                           check=True, cwd=ev.ROOT)
            return {p.parent.name: ev.load(p)["run_id"] for p in out.glob("*/evidence.json")}

        first = generate()
        self.assertEqual(len(first), 3)
        self.assertEqual(first, generate())
        recipe["comparisons"]["wider-aisle"]["dining.aisle"] = 2.8
        changed = generate()
        self.assertEqual([k for k in first if first[k] != changed[k]], ["wider-aisle"])
        (out / "baseline/layout.json").unlink()
        restored = generate()
        self.assertEqual([k for k in first if changed[k] != restored[k]], ["baseline"])
        self.assertEqual(len(ev.load(out / "baseline/evidence.json")["views"]), 15)

    def test_smoke_refuses_old_screen_and_null_device(self):
        folder = self.root / "run"
        folder.mkdir()
        args = self.args
        args.out = folder
        args.player = self.root / "Player.exe"
        args.player.write_bytes(b"fixture")
        (self.root / "Player_Data").mkdir()
        args.launch = "-regionSeed 9 -explorationRounds 1 -explorationSurvey 0"
        shot = folder / "r1-ground.png"
        shot.write_bytes(b"old")
        self.assertEqual(ev.smoke(args), 2)
        shot.unlink()
        self.assertEqual(ev.smoke(args), 0)
        args.player = None
        args.exit_code = 0
        shot.write_bytes(b"fixture")
        (folder / "results.md").write_text(args.launch)
        (folder / "results.json").write_text('{"status":0}')
        (folder / "player.log").write_text("Version: Direct3D 12\n-nographics")
        self.assertEqual(ev.smoke(args), 1)
        self.assertEqual(ev.load(folder / "evidence.json")["reason"], "no rendering")

    def test_unbound_images_are_references_even_with_metrics(self):
        source = self.root / "old"
        source.mkdir()
        (source / "shot.png").write_bytes(b"fixture")
        (source / "metrics.json").write_text('{"seed":9,"camFov":62}')
        (source / "player.log").write_text("Version: Direct3D 12")
        (self.root / "results.md").write_text("old")
        self.assertEqual(ev.reference(self.args, source, self.root), 0)
        record = ev.load(self.root / "evidence.json")
        self.assertEqual(record["status"], "reference_only")
        self.assertEqual(record["inputs"]["camFov"], 62)
        self.assertTrue(ev.invalid(record))


if __name__ == "__main__":
    unittest.main()
