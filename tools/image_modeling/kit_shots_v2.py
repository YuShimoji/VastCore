"""Writes shots.txt, light.txt for PlateKitCheckV2.cs (identical cameras/lighting to baseline kit + added corner bevel close-up)."""
import json
import sys
from pathlib import Path

import numpy as np

spec = json.loads(Path(sys.argv[1]).read_text("utf-8"))
kit = Path(sys.argv[2])
to = Path(sys.argv[3])
to.mkdir(parents=True, exist_ok=True)

pose = json.loads((kit / "pose.json").read_text("utf-8"))["design"]["plates"]


def solved(c):
    R = np.array(c["R"])
    return [*c["size"], c["focalPx"], *c["eye"], *R[2], *(-R[1])]


def aimed(v):
    e = np.array(v["eye"], float)
    f = np.array(v["target"], float) - e
    f /= np.linalg.norm(f)
    r = np.cross(f, [0, 0, 1])
    r /= np.linalg.norm(r)
    return [1248, 832, v["lens"] / 36 * 1248, *e, *f, *np.cross(r, f)]


def far(m):
    v = P["hero"]
    c = np.array([36, 12, 12.0])
    e = c + (np.array(v[3:6]) - c) * m
    e[2] = 3.0
    return aimed({"eye": e, "target": c, "lens": 36.5})


V = {k: aimed(x) for k, x in spec["views"].items()}
V["corner"] = aimed({"eye": [-1.8, -2.1, 2.2], "target": [0.2, 0.2, 2.0], "lens": 42})
P = {k: solved(pose[k]["camera"]) for k in pose}

# Exact same cameras & lighting as baseline kit_shots.py, plus corner bevel close-up & near LOD0/1/2 continuity check
S = [
    ("hero", "day", 0, "kitv2", P["hero"]),
    ("check", "day", 0, "kitv2", P["check"]),
    ("aerial", "day", 0, "kitv2", P["aerial"]),
    ("close", "day", 0, "kitv2", V["close"]),
    ("near", "day", 0, "kitv2", V["near"]),
    ("near", "day", 1, "kitv2", V["near"]),
    ("near", "day", 2, "kitv2", V["near"]),
    ("wall", "day", 0, "kitv2", V["wall"]),
    ("corner", "day", 0, "kitv2", V["corner"]),
    ("roof", "day", 0, "kitv2", V["roof"]),
    ("rear", "day", 0, "kitv2", V["rear"]),
    ("hero", "day", 1, "kitv2", P["hero"]),
    ("hero", "day", 2, "kitv2", P["hero"]),
    ("far2", "day", 0, "kitv2", far(2)),
    ("far2", "day", 1, "kitv2", far(2)),
    ("far5", "day", 0, "kitv2", far(5)),
    ("far5", "day", 2, "kitv2", far(5)),
    ("hero", "dusk", 0, "kitv2", P["hero"]),
    ("near", "dusk", 0, "kitv2", V["near"]),
    ("close", "dusk", 0, "kitv2", V["close"]),
    ("corner", "dusk", 0, "kitv2", V["corner"]),
]
(to / "shots.txt").write_text("\n".join(" ".join(map(str, (*s[:4], *(f"{x:.6g}" for x in s[4])))) for s in S) + "\n", encoding="utf-8")

L = spec["light"]
amb = {"day": [0.72, 0.76, 0.82, 0.66, 0.68, 0.71, 0.30, 0.29, 0.28], "dusk": [0.17, 0.18, 0.26, 0.36, 0.25, 0.22, 0.12, 0.09, 0.08]}
(to / "light.txt").write_text("".join(" ".join(map(str, (k, *L[k]["to"], L[k]["sun"], *L[k]["colour"], *amb[k]))) + "\n" for k in L), encoding="utf-8")
