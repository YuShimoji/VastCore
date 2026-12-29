"""Plate generation adapter: text + reference images -> one image file, with provenance.

Backend is Antigravity CLI (`agy`, Nano Banana under the flat-rate plan). No paid API is called.
Each plate writes <name>.jpg and one entry in plates.json (prompt, references with SHA-256,
conversation id, attempts), so any plate can be traced or regenerated. When the plan's image quota runs
out nothing is retried: finished plates stay, and the same command later makes only the missing ones.

    python plates.py --dir <out> --jobs jobs.json [--parallel 3]

jobs.json: [{"name": "...", "prompt": "...", "refs": ["a.png"], "aspect": "3:2"}]
"""
from __future__ import annotations

import argparse
import concurrent.futures as cf
import datetime as dt
import hashlib
import json
import re
import shutil
import subprocess
import threading
from pathlib import Path

ASPECTS = ("1:1", "2:3", "3:2", "3:4", "4:3", "9:16", "16:9")
_LOCK = threading.Lock()
_EXHAUSTED = threading.Event()  # set once the plan's image quota is gone: every waiting job stops at once


class QuotaExhausted(RuntimeError):
    pass


def sha256(path: Path) -> str:
    return hashlib.sha256(Path(path).read_bytes()).hexdigest()


def _ask(name: str, prompt: str, refs: list[Path], aspect: str, model: str, timeout: int) -> tuple[Path | None, dict]:
    ref_text = "; ".join(str(r).replace("\\", "/") for r in refs) or "(none)"
    text = (
        "Use the image-generator subagent exactly once. Pass these files in ImagePaths, in this order: "
        f"{ref_text}\nAspectRatio: {aspect}. ImageName: {name}.\n"
        f'Prompt for the image tool (pass verbatim):\n"{prompt}"\n'
        "After it finishes, answer with only the absolute path of the generated file. "
        "If the tool fails, answer with FAILED and the error text."
    )
    cmd = [shutil.which("agy") or "agy", "-p", text, "--model", model, "--output-format", "json"]
    for folder in sorted({str(r.parent) for r in refs}):
        cmd += ["--add-dir", folder]
    try:
        run = subprocess.run(cmd, capture_output=True, text=True, encoding="utf-8", timeout=timeout, stdin=subprocess.DEVNULL)
        reply = json.loads(run.stdout)
    except (subprocess.TimeoutExpired, json.JSONDecodeError) as error:
        return None, {"error": type(error).__name__}
    found = re.findall(r"[A-Za-z]:[^\n\"`]+?\.(?:jpg|jpeg|png|webp)", reply.get("response", ""))
    path = Path(found[-1]) if found else None
    info = {"conversation": reply.get("conversation_id"), "seconds": reply.get("duration_seconds")}
    if path is None or not path.exists():
        info["error"] = reply.get("response", "")[-300:]
        return None, info
    return path, info


def generate(out_dir: Path, name: str, prompt: str, refs=(), aspect: str = "3:2",
             model: str = "gemini-4-neon-low", attempts: int = 3, timeout: int = 170, force: bool = False) -> Path:
    """Generate one plate. An existing plate with the same prompt and references is reused."""
    if aspect not in ASPECTS:
        raise ValueError(f"aspect must be one of {ASPECTS}")
    out_dir = Path(out_dir)
    out_dir.mkdir(parents=True, exist_ok=True)
    refs = [Path(r).resolve() for r in refs]
    ledger = out_dir / "plates.json"
    ref_info = [{"file": str(r), "sha256": sha256(r)} for r in refs]
    key = hashlib.sha256(json.dumps([prompt, aspect, [r["sha256"] for r in ref_info]]).encode()).hexdigest()
    target = out_dir / f"{name}.jpg"
    with _LOCK:
        book = json.loads(ledger.read_text("utf-8")) if ledger.exists() else {}
    if not force and target.exists() and book.get(name, {}).get("key") == key:
        return target
    log = []
    for _ in range(attempts):
        if _EXHAUSTED.is_set():
            raise QuotaExhausted(f"{name}: skipped, image quota is exhausted")
        path, info = _ask(name, prompt, refs, aspect, model, timeout)
        log.append(info)
        if path is not None:
            shutil.copyfile(path, target)
            with _LOCK:
                book = json.loads(ledger.read_text("utf-8")) if ledger.exists() else {}
                book[name] = {
                    "key": key, "file": target.name, "sha256": sha256(target), "generator": "Nano Banana via agy",
                    "agent": model, "created": dt.datetime.now().astimezone().isoformat(timespec="seconds"),
                    "aspect": aspect, "references": ref_info, "prompt": prompt, "attempts": log,
                }
                ledger.write_text(json.dumps(book, ensure_ascii=False, indent=1), "utf-8")
            return target
        if re.search(r"RESOURCE_EXHAUSTED|quota", info.get("error", ""), re.I):
            _EXHAUSTED.set()
            wait = re.search(r"reset after (\S+?)\.?(?:[:\s]|$)", info["error"])
            raise QuotaExhausted(f"{name}: image quota exhausted, resets after {wait.group(1) if wait else 'unknown'}")
    raise RuntimeError(f"{name}: no image after {attempts} attempts: {log[-1]}")


def generate_many(out_dir: Path, jobs: list[dict], parallel: int = 3) -> dict[str, Path | str]:
    results: dict[str, Path | str] = {}
    with cf.ThreadPoolExecutor(parallel) as pool:
        futures = {pool.submit(generate, out_dir, **job): job["name"] for job in jobs}
        for future in cf.as_completed(futures):
            name = futures[future]
            try:
                results[name] = future.result()
            except Exception as error:  # one failed plate must not lose the others
                results[name] = f"FAILED {error}"
            print(name, "->", results[name], flush=True)
    return results


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--dir", type=Path, required=True)
    parser.add_argument("--jobs", type=Path, required=True)
    parser.add_argument("--parallel", type=int, default=3)
    args = parser.parse_args()
    done = generate_many(args.dir, json.loads(args.jobs.read_text("utf-8")), args.parallel)
    raise SystemExit(any(isinstance(v, str) for v in done.values()))
