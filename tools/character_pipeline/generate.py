"""Generate anime character pictures on this PC. No cloud service is called after the models are fetched.

    uv run --no-project --with pillow python tools/character_pipeline/generate.py fetch image [mesh | <model name> ...]
    uv run --no-project --with pillow python tools/character_pipeline/generate.py draw --out <dir> --shots key sheet --seeds 4 [--only surveyor] [--model anima-turbo]
    uv run --no-project --with pillow python tools/character_pipeline/generate.py edit --out <dir> --image front.png --name surveyor-back --prompt "..." [--size 832x1216]
    uv run --no-project --with pillow python tools/character_pipeline/generate.py cutout --out <dir> <image> [<image> ...]
    uv run --no-project --with pillow python tools/character_pipeline/generate.py contact --out <dir>          # overview picture per shot, for choosing

Characters and prompts live in characters.json, model files and sampler settings in models.json.
Every picture gets a line in <dir>/ledger.jsonl (prompt, seed, model SHA-256, seconds). Finished pictures are skipped.
"""
from __future__ import annotations

import argparse
import datetime as dt
import json
import shutil
from pathlib import Path

import local_comfy as comfy

CAST = json.loads(Path(__file__).with_name("characters.json").read_text(encoding="utf-8"))


def record(out: Path, **entry) -> None:
    entry["at"] = dt.datetime.now().astimezone().isoformat(timespec="seconds")
    with open(out / "ledger.jsonl", "a", encoding="utf-8") as ledger:
        ledger.write(json.dumps(entry, ensure_ascii=False) + "\n")


def draw(args) -> None:
    out = Path(args.out)
    model = comfy.load_models()["files"][args.model]
    jobs = []
    for character in CAST["characters"]:
        if args.only and character["id"] not in args.only:
            continue
        for shot in args.shots:
            spec = CAST["shots"][shot]
            prompt = spec["template"].format(quality=CAST["quality"], **character)
            for i in range(args.seeds):
                target = out / shot / f"{character['id']}-{args.model}-{args.first_seed + i}.png"
                if not target.exists():
                    jobs.append((target, prompt, spec, args.first_seed + i))
    if not jobs:
        print("nothing to draw")
        return
    build = comfy.sdxl if model["folder"] == "checkpoints" else comfy.anima
    with comfy.Comfy(out, need_mib=args.need_vram, wait_minutes=args.wait) as server:
        for n, (target, prompt, spec, seed) in enumerate(jobs, 1):
            files, seconds = server.run(build(prompt, seed, spec["width"], spec["height"], args.model, CAST["negative"]))
            target.parent.mkdir(parents=True, exist_ok=True)
            shutil.move(files[0], target)
            record(out, file=str(target.relative_to(out)), kind="draw", model=args.model, modelSha256=model.get("sha256"),
                   sampling=model["sampling"], seed=seed, width=spec["width"], height=spec["height"], prompt=prompt,
                   negative=CAST["negative"], seconds=round(seconds, 1))
            print(f"{n}/{len(jobs)} {target.name} {seconds:.1f}s", flush=True)


def edit(args) -> None:
    out = Path(args.out)
    width, height = map(int, args.size.split("x"))
    with comfy.Comfy(out, need_mib=args.need_vram, wait_minutes=args.wait) as server:
        source = server.put_input(Path(args.image))
        for i in range(args.seeds):
            seed = args.first_seed + i
            target = out / "edit" / f"{args.name}-{seed}.png"
            files, seconds = server.run(comfy.klein_edit(args.prompt, seed, source, width, height))
            target.parent.mkdir(parents=True, exist_ok=True)
            shutil.move(files[0], target)
            record(out, file=str(target.relative_to(out)), kind="edit", model="flux-2-klein-4b", source=str(args.image),
                   sourceSha256=comfy.sha256(Path(args.image)), seed=seed, prompt=args.prompt, seconds=round(seconds, 1))
            print(f"{target.name} {seconds:.1f}s", flush=True)


def cutout(args) -> None:
    out = Path(args.out)
    with comfy.Comfy(out, need_mib=args.need_vram, wait_minutes=args.wait) as server:
        for image in map(Path, args.images):
            target = out / "cutout" / f"{image.stem}.png"
            files, seconds = server.run(comfy.cutout(server.put_input(image)))
            target.parent.mkdir(parents=True, exist_ok=True)
            shutil.move(files[0], target)
            record(out, file=str(target.relative_to(out)), kind="cutout", model="birefnet", source=str(image), seconds=round(seconds, 1))
            print(f"{target.name} {seconds:.1f}s", flush=True)


def contact(args) -> None:
    from PIL import Image, ImageDraw
    out = Path(args.out)
    for shot in args.shots:
        rows: dict[str, list[Path]] = {}
        for path in sorted((out / shot).glob("*.png")):
            rows.setdefault(path.name.split("-")[0], []).append(path)
        if not rows:
            continue
        spec = CAST["shots"][shot]
        h = args.height
        w = round(h * spec["width"] / spec["height"])
        cols = max(map(len, rows.values()))
        board = Image.new("RGB", (cols * (w + 6), len(rows) * (h + 22)), "#202226")
        pen = ImageDraw.Draw(board)
        for y, paths in enumerate(rows.values()):
            for x, path in enumerate(paths):
                board.paste(Image.open(path).convert("RGB").resize((w, h), Image.LANCZOS), (x * (w + 6), y * (h + 22) + 18))
                pen.text((x * (w + 6) + 4, y * (h + 22) + 3), path.stem, fill="#e8e8e8")
        target = out / f"contact-{shot}.jpg"
        board.save(target, quality=88)
        print(target, board.size)


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    sub = parser.add_subparsers(dest="command", required=True)
    p = sub.add_parser("fetch")
    p.add_argument("names", nargs="*", default=["image"])
    for name in ("draw", "edit", "cutout", "contact"):
        p = sub.add_parser(name)
        p.add_argument("--out", required=True)
        p.add_argument("--need-vram", type=int, default=5200, help="MiB that must stay free before the server starts")
        p.add_argument("--wait", type=float, default=90, help="minutes to wait for that VRAM")
        p.add_argument("--seeds", type=int, default=4)
        p.add_argument("--first-seed", type=int, default=101)
        if name in ("draw", "contact"):
            p.add_argument("--shots", nargs="+", default=list(CAST["shots"]), choices=list(CAST["shots"]))
        if name == "draw":
            p.add_argument("--only", nargs="*")
            p.add_argument("--model", default="anima-turbo")
        if name == "edit":
            p.add_argument("--image", required=True)
            p.add_argument("--name", required=True)
            p.add_argument("--prompt", required=True)
            p.add_argument("--size", default="832x1216")
        if name == "cutout":
            p.add_argument("images", nargs="+")
        if name == "contact":
            p.add_argument("--height", type=int, default=420)
    args = parser.parse_args()
    if args.command == "fetch":
        comfy.fetch(args.names)
        return
    Path(args.out).mkdir(parents=True, exist_ok=True)
    {"draw": draw, "edit": edit, "cutout": cutout, "contact": contact}[args.command](args)


if __name__ == "__main__":
    main()
