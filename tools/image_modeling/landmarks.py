"""Ask a vision model for named landmark pixels on a plate (the operator's clicks in Facade).

Only a rough start (about 1 % of the image width) is needed: solve.py snaps to image edges afterwards
and reports every landmark that disagrees. Output: {"plate": {"name": [x_px, y_px]}}.
"""
from __future__ import annotations

import concurrent.futures as cf
import json
import re
import shutil
import subprocess
from pathlib import Path

import cv2


def ask(image: Path, descriptions: dict[str, str], model: str = "gemini-4-neon-low", timeout: int = 170) -> dict:
    listing = "\n".join(f"- {key}: {text}" for key, text in descriptions.items())
    prompt = (
        f"Open and look at this image yourself: {str(image).replace(chr(92), '/')}\n"
        "Locate these points on the building. Do not write or run code, do not create files.\n"
        f"{listing}\n"
        "Answer with one JSON object only. Keys are the names above, values are [x, y] normalised to 0-1000 "
        "(x from the left edge, y from the top edge). Use null for a point that is hidden or not in the picture."
    )
    cmd = [shutil.which("agy") or "agy", "-p", prompt, "--model", model, "--add-dir", str(image.parent), "--output-format", "json"]
    run = subprocess.run(cmd, capture_output=True, text=True, encoding="utf-8", timeout=timeout, stdin=subprocess.DEVNULL)
    text = json.loads(run.stdout)["response"]
    found = json.loads(re.search(r"\{.*\}", text, re.S).group(0))
    height, width = cv2.imread(str(image)).shape[:2]
    return {k: [round(v[0] * width / 1000, 1), round(v[1] * height / 1000, 1)]
            for k, v in found.items() if k in descriptions and isinstance(v, list) and len(v) == 2}


def ask_many(jobs: dict[Path, dict[str, str]], parallel: int = 4, **kw) -> dict[str, dict]:
    with cf.ThreadPoolExecutor(parallel) as pool:
        futures = {p: pool.submit(ask, p, d, **kw) for p, d in jobs.items()}
        out = {}
        for p, f in futures.items():
            try:
                out[p.stem] = f.result()
            except Exception as error:
                print(p.stem, "FAILED", type(error).__name__, error)
        return out
