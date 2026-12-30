"""Writes what PlateKitCheck.cs reads (shots.txt, light.txt, detail.txt). python kit_shots.py <spec.json> <kit dir> <modern_hall dir> <target folder>"""
import json
import sys
from pathlib import Path

import numpy as np

spec, kit, now, to = json.loads(Path(sys.argv[1]).read_text("utf-8")), Path(sys.argv[2]), Path(sys.argv[3]), Path(sys.argv[4])
pose = json.loads((kit / "pose.json").read_text("utf-8"))["design"]["plates"]; old = json.loads((now / "solution.json").read_text("utf-8"))["plates"]
def solved(c): R = np.array(c["R"]); return [*c["size"], c["focalPx"], *c["eye"], *R[2], *(-R[1])]
def aimed(v):
    e, f = np.array(v["eye"], float), np.array(v["target"], float) - v["eye"]; f /= np.linalg.norm(f); r = np.cross(f, [0, 0, 1]); r /= np.linalg.norm(r); return [1248, 832, v["lens"] / 36 * 1248, *e, *f, *np.cross(r, f)]
def far(m):
    v = P["hero"]; c = np.array([36, 12, 12.]); e = c + (np.array(v[3:6]) - c) * m; e[2] = 3; return aimed({"eye": e, "target": c, "lens": 36.5})
V = {k: aimed(x) for k, x in spec["views"].items()}; P = {k: solved(pose[k]["camera"]) for k in pose}; both = "kit,now"
S = [("hero", "day", 0, both, P["hero"]), ("heroNowCam", "day", 0, "now", solved(old["hero"])), ("check", "day", 0, both, P["check"]), ("aerial", "day", 0, both, P["aerial"]), ("close", "day", 0, both, V["close"]), ("near", "day", 0, both, V["near"]),
     ("wall", "day", 0, both, V["wall"]), ("roof", "day", 0, "kit", V["roof"]), ("hero", "dusk", 0, both, P["hero"]), ("near", "dusk", 0, both, V["near"]), ("close", "dusk", 0, both, V["close"]), ("rear", "day", 0, both, V["rear"]),
     ("hero", "day", 1, both, P["hero"]), ("hero", "day", 2, both, P["hero"]), *[("far2", "day", i, "kit", far(2)) for i in (0, 1)], *[("far5", "day", i, "kit", far(5)) for i in (0, 2)]]
(to / "shots.txt").write_text("\n".join(" ".join(map(str, (*s[:4], *(f"{x:.6g}" for x in s[4])))) for s in S) + "\n")
L = spec["light"]; amb = {"day": [.72, .76, .82, .66, .68, .71, .30, .29, .28], "dusk": [.17, .18, .26, .36, .25, .22, .12, .09, .08]}
(to / "light.txt").write_text("".join(" ".join(map(str, (k, *L[k]["to"], L[k]["sun"], *L[k]["colour"], *amb[k]))) + "\n" for k in L))
(to / "detail.txt").write_text(" ".join(map(str, json.loads((kit / "model/stats.json").read_text("utf-8"))["detailRepeat"])))
