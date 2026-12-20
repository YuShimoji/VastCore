"""Isolated synthetic review. No external notifications or production manifests."""
import json
import subprocess
import sys
import tempfile
import unittest
from concurrent.futures import ThreadPoolExecutor
from pathlib import Path

from PIL import Image

import hashlib
from review_gate import evaluate, present


class GateTests(unittest.TestCase):
    def setUp(self):
        d = tempfile.TemporaryDirectory()
        self.addCleanup(d.cleanup)
        self.root = Path(d.name)
        self.path = self.root / "package-review.json"
        self.case = dict(project="fixture", target="Cave", entry="Walk", branch="test", base="0",
                         candidate="v1", maker="artist", conditions="same", change="new vault",
                         limits="single chamber", evidence={}, issues=[], events=[], distinct=[["a", "b", "c"]],
                         technical={"frame": {"candidate": "v1", "pass": True, "role": "frames"}},
                         independent={"role": "audit", "images": ["a", "b", "c"]})
        self.doc = dict(packageId="Cave", entryMenu="Walk", reviewCase=self.case,
                        iterations=[dict(kept=True), dict(kept=True, structuralPivot=True)])
        for role, color in zip("abc", ("red", "green", "blue")):
            Image.new("RGB", (32, 32), color).save(self.root / (role + ".png"))
            self.add(role, role + ".png")
        (self.root / "frames.csv").write_text("test data only")
        self.add("frames", "frames.csv")
        self.audit("reviewer")
        for key in ("ground", "overview"):
            self.case["issues"].append(dict(id=key, quote="broken silhouette", reproduce="Walk",
                preserve="stone volume", observe="depth", roles=list("abc"), required=True, counter="oblique",
                history=[dict(actor="reviewer", candidate="v1", conditions="same", state="解消確認",
                              comparable=True, reason="observed", refs=list("abc"))]))

    def add(self, role, file):
        sha = hashlib.sha256((self.root / file).read_bytes()).hexdigest()
        self.case["evidence"][role] = dict(file=file, sha256=sha, source=sha, conditions="same", candidate="v1",
                                          run="fixture", phase="abc".find(role))

    def audit(self, actor):
        record = dict(actor=actor, candidate="v1", verdict="pass", issues=dict(ground="解消確認", overview="解消確認"),
                      comparison={k: self.case["evidence"][k]["sha256"] for k in "abc"})
        (self.root / "audit.json").write_text(json.dumps(record))
        self.add("audit", "audit.json")

    def check(self, route):
        self.path.write_text(json.dumps(self.doc))
        r = evaluate(self.path)
        self.assertEqual(route, r["route"], r.get("reasons"))
        return r

    def test_kept_and_unrelated_pivot(self):
        h = self.case["issues"][1]["history"]
        h[0]["state"] = "部分改善"
        h.insert(0, dict(h[0], candidate="v0", state="未解消"))
        self.check("pivot")
        out = subprocess.run([sys.executable, str(Path(__file__).with_name("review_gate.py")), str(self.path)],
                             capture_output=True)
        self.assertEqual(out.returncode, 3)
        self.assertIn("broken silhouette", out.stdout.decode())
        self.assertFalse(present(self.path)["eligible"])

    def test_missing_normal_or_volume(self):
        self.case["issues"][0]["history"][0]["state"] = "再発"
        self.check("repair")
        self.case["issues"][0]["history"][0]["comparable"] = False
        self.check("evidence")
        del self.case["evidence"]["a"]
        self.check("evidence")

    def test_reuse_and_stale(self):
        self.case["technical"]["frame"]["candidate"] = "old"
        self.check("evidence")
        self.case["technical"]["frame"]["candidate"] = "v1"
        self.case["evidence"]["b"] = self.case["evidence"]["a"]
        self.check("evidence")

    def test_self_review(self):
        self.audit(" Artist ")
        self.check("independent")
        self.audit("reviewer")
        self.case["independent"]["images"] = ["a"]
        self.check("independent")

    def test_atomic_and_recompression(self):
        self.check("eligible")
        with ThreadPoolExecutor(max_workers=6) as pool:
            results = list(pool.map(present, [self.path] * 8))
        self.assertEqual(sum(r["route"] == "presented" for r in results), 1)
        self.assertEqual(evaluate(self.path)["route"], "history")
        self.doc = json.loads(self.path.read_text())
        self.case = self.doc["reviewCase"]
        Image.new("RGB", (32, 32), "red").save(self.root / "renamed.jpg")
        self.add("a", "renamed.jpg")
        self.audit("reviewer")
        self.check("history")

    def test_choice_cancel_version_branch(self):
        basis = self.check("eligible")["basis"]
        events = self.case["events"]
        events.append(dict(kind="direction", action="select", candidate="v1", basis=basis))
        self.assertFalse(self.check("eligible")["adopted"])
        events.append(dict(kind="art", action="adopt", candidate="v1", basis=basis, actor="user", quote="fixture"))
        self.check("adopted")
        self.case["candidate"] = "v2"
        self.assertFalse(self.check("evidence")["adopted"])
        self.case["candidate"] = "v1"
        events.append(dict(kind="art", action="cancel", candidate="v1", basis=basis))
        self.assertFalse(self.check("history")["adopted"])
        self.case["branch"] = "unrelated"
        self.check("eligible")

    def test_missing_and_stale_submissions(self):
        from review_gate import timing
        spec = dict(mode="land", seconds=2, ready="delay", longest="peak")
        header = "seconds,mode,frame_ms,grass_missing,chunks_pending,blade_patches,frame,blade_frame,blade_ready"
        for count, drawn in [(0, 4), (200, 1)]:
            data = [header] + [f"{i},land,22,0,0,{count},{i+4},{drawn},True" for i in range(3)]
            (self.root / "frames.csv").write_text("\n".join(data))
            with self.assertRaises(ValueError):
                timing(self.root, self.case["evidence"]["frames"], spec)

    def test_reviewer_must_confirm_each_issue(self):
        self.case["issues"][0]["history"][0]["actor"] = "artist"
        self.check("independent")

    def test_registered_target_cannot_be_promoted_by_legacy_ledger(self):
        import runpy
        hub = runpy.run_path(str(Path(__file__).with_name("build-work-hub.py")))
        event = dict(status="waiting-user", decision="stale request", next="inspect source")
        target = dict(id="landing-meadow", history=[event])
        legacy = dict(id="grass-hybrid", history=[dict(status="hold")])
        data = dict(workHub=dict(tracks=[dict(targets=[target, legacy])]))
        results = hub["bind_issue_reviews"](data, self.root)
        self.assertEqual(len(results), 1)
        self.assertEqual(event["status"], "in-progress")
        self.assertNotIn("decision", event)
        self.assertEqual(legacy["history"], [dict(status="hold")])

    def test_legacy(self):
        del self.doc["reviewCase"]
        self.path.write_text(json.dumps(self.doc))
        self.assertIsNone(evaluate(self.path))
        self.assertFalse(evaluate(self.path, True)["eligible"])


if __name__ == "__main__":
    unittest.main()
