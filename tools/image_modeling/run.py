"""One command from plates to a checked model.

    python run.py --asset <dir> --blender <blender.exe> [--from <stage>] [--to <stage>] [--dry]

building: plates consistency solve masters heights tiles sheets fuse verify export
terrain:  plates solve tiles sheets build export          (recipe.json has "terrain")
Generated pictures are reused as long as prompt and references are unchanged, so a rerun costs quota only for what is
missing. After solve look at solution.jpg (terrain) or solution.json: residuals tell whether a plate fits at all.
 - jobs.json (optional): plates to generate, see plates.py; "refs" may name plates of the same asset ("hero.jpg").
 - recipe.json "fuse": {"voxel": 0.09} for large objects. views.json: free cameras for export.
"""
from __future__ import annotations

import argparse
import json
import subprocess
import sys
import time
from pathlib import Path

HERE = Path(__file__).resolve().parent
BUILDING = ["plates", "consistency", "solve", "masters", "heights", "tiles", "sheets", "fuse", "verify", "export"]
TERRAIN = ["plates", "solve", "tiles", "sheets", "build", "export"]


def plates(folder: Path):
    from plates import generate_many
    if not (folder / "jobs.json").exists():
        return
    out = folder / "plates"
    jobs = json.loads((folder / "jobs.json").read_text("utf-8"))
    for job in jobs:
        job["refs"] = [str(out / r) if not Path(r).is_absolute() else r for r in job.get("refs", [])]
    while jobs:  # a plate that uses another plate as reference waits for it
        ready = [j for j in jobs if all(Path(r).exists() for r in j["refs"])]
        if not ready:
            raise SystemExit("missing references: " + ", ".join(j["name"] for j in jobs))
        generate_many(out, ready)
        failed = [j["name"] for j in ready if not (out / f"{j['name']}.jpg").exists()]
        if failed:
            raise SystemExit("not generated: " + ", ".join(failed))
        jobs = [j for j in jobs if j not in ready]


def command(stage: str, folder: Path, recipe: dict, blender: str) -> list[str]:
    asset, terrain = ["--asset", str(folder)], "terrain" in recipe
    script = lambda name, *more: [sys.executable, str(HERE / f"{name}.py"), *asset, *more]
    if stage == "consistency":
        return [sys.executable, str(HERE / "consistency.py"), "--images", str(folder / "plates"), "--out", str(folder / "consistency.json")]
    if stage == "solve":
        return script("terrain", "--stage", "solve") if terrain else script("solve")
    if stage in ("masters", "heights", "tiles", "sheets"):
        return script("surface", "--stage", stage)
    if stage == "fuse":
        return script("fuse", *[str(x) for k, v in recipe.get("fuse", {}).items() for x in (f"--{k}", v)])
    if stage == "build":
        return script("terrain", "--stage", "build")
    if stage == "verify":
        return script("verify", "--blender", blender)
    views = ["--views", str(folder / "views.json")] if (folder / "views.json").exists() else []
    first = next(iter(recipe["terrain"]["plates"] if terrain else recipe["plates"]))
    return [blender, "-b", "--factory-startup", "-P", str(HERE / "export.py"), "--", *asset, "--plates", first, *views]


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--asset", type=Path, required=True)
    parser.add_argument("--blender", default="blender")
    parser.add_argument("--from", dest="first")
    parser.add_argument("--to", dest="last")
    parser.add_argument("--dry", action="store_true", help="print the commands only")
    args = parser.parse_args()
    folder = args.asset.resolve()
    recipe = json.loads((folder / "recipe.json").read_text("utf-8"))
    stages = TERRAIN if "terrain" in recipe else BUILDING
    for name in (args.first, args.last):
        if name and name not in stages:
            parser.error(f"unknown stage {name}; this asset has {' '.join(stages)}")
    for stage in stages[stages.index(args.first) if args.first else 0: stages.index(args.last) + 1 if args.last else None]:
        if stage == "plates":
            print("== plates", flush=True)
            args.dry or plates(folder)
            continue
        line = command(stage, folder, json.loads((folder / "recipe.json").read_text("utf-8")), args.blender)
        print(f"== {stage}" + ("  " + subprocess.list2cmdline(line) if args.dry else ""), flush=True)
        if args.dry:
            continue
        start = time.time()
        done = subprocess.run(line, capture_output=True, text=True, encoding="utf-8", errors="replace")
        failed = done.returncode or "Traceback" in done.stderr or "FAILED" in done.stdout  # Blender returns 0 after a script error
        print("\n".join(l[:400] for l in ((done.stdout + done.stderr) if failed else done.stdout).splitlines()[-14:]))
        print(f"   {time.time() - start:.0f} s", flush=True)
        if failed:
            raise SystemExit(f"{stage} failed; fix it and continue with --from {stage}")
