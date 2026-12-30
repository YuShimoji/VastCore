"""Local ComfyUI adapter for the character pipeline: model fetch, headless server, workflow graphs.

Everything runs on this PC. The shared portable ComfyUI supplies code and models; output, user and
temp folders stay in the pipeline's own run folder, so other jobs on the same install are untouched.
"""
from __future__ import annotations

import concurrent.futures as futures
import hashlib
import json
import os
import re
import shutil
import socket
import subprocess
import time
import urllib.error
import urllib.parse
import urllib.request
import uuid
from pathlib import Path

COMFY_ROOT = Path(os.environ.get("CHARACTER_COMFY_ROOT", "D:/ComfyUI_windows_portable"))
GPU_LOCK = Path(os.environ.get("GPU_LOCK_DIR", "D:/AI-Runs/AnimationResearch/gpu-lock"))
# Settings already proven on this 8 GB card (AnimationResearch AR-017). Without them the text encoder load hung for minutes.
SAFE_8GB = ("--reserve-vram", "2.6", "--lowvram", "--disable-dynamic-vram", "--disable-async-offload", "--disable-pinned-memory")
MODELS_JSON = Path(__file__).with_name("models.json")


# ---------------------------------------------------------------- models
def load_models() -> dict:
    return json.loads(MODELS_JSON.read_text(encoding="utf-8"))


def model_roots() -> list[Path]:
    """modelRoot (SSD, where new files go) first, then read-only roots of other installs."""
    models = load_models()
    return [Path(models["modelRoot"]), *map(Path, models.get("extraModelRoots", []))]


def model_path(entry: dict) -> Path | None:
    for root in model_roots():
        candidate = root / entry["folder"] / entry["file"]
        if candidate.is_file():
            return candidate
    return None


def sha256(path: Path) -> str:
    digest = hashlib.sha256()
    with open(path, "rb") as handle:
        for block in iter(lambda: handle.read(1 << 22), b""):
            digest.update(block)
    return digest.hexdigest()


def _download(url: str, target: Path, parallel: int = 12) -> None:
    """Fetch the rest of `target` in parallel byte ranges (the host limits speed per connection). Keeps what is already there."""
    head = subprocess.run(["curl", "-sIL", "--fail", "--retry", "5", url], capture_output=True, text=True, check=True).stdout
    size = int(re.findall(r"(?im)^content-length:\s*(\d+)", head)[-1])
    have = target.stat().st_size if target.exists() else 0
    if have > size:
        target.unlink()
        have = 0
    step = max(1 << 24, -(-(size - have) // parallel))
    spans = [(start, min(start + step, size) - 1) for start in range(have, size, step)]

    def one(span: tuple[int, int]) -> Path:
        piece = target.with_name(f"{target.name}.{span[0]}-{span[1]}")
        if not (piece.exists() and piece.stat().st_size == span[1] - span[0] + 1):
            subprocess.run(["curl", "-sL", "--fail", "--retry", "8", "--retry-delay", "3", "--retry-all-errors",
                            "-r", f"{span[0]}-{span[1]}", "-o", str(piece), url], check=True)
        if piece.stat().st_size != span[1] - span[0] + 1:
            raise SystemExit(f"short read: {piece}")
        return piece

    with futures.ThreadPoolExecutor(parallel) as pool:
        pieces = list(pool.map(one, spans))
    with open(target, "ab") as whole:
        for piece in pieces:
            with open(piece, "rb") as handle:
                shutil.copyfileobj(handle, whole, 1 << 22)
            piece.unlink()


def fetch(names: list[str]) -> None:
    """Download the missing files (by name or group) and accept them only when the pinned SHA-256 matches."""
    for name, entry in load_models()["files"].items():
        if name not in names and entry["group"] not in names:
            continue
        # Copies on the other roots do not count: they sit on a shared hard disk that is too slow to load from.
        target = model_roots()[0] / entry["folder"] / entry["file"]
        if target.is_file():
            print(f"ok       {name}: {target}")
            continue
        target.parent.mkdir(parents=True, exist_ok=True)
        part = target.with_name(target.name + ".part")
        url = f"https://huggingface.co/{entry['repo']}/resolve/main/{entry['path']}"
        started = time.time()
        print(f"download {name}: {url} ({entry['gb']} GB)", flush=True)
        _download(url, part)
        got = sha256(part)
        if got != entry["sha256"]:
            raise SystemExit(f"SHA-256 mismatch for {name}: expected {entry['sha256']}, got {got}")
        part.replace(target)
        print(f"ok       {name}: {target} ({time.time() - started:.0f}s)", flush=True)


# ---------------------------------------------------------------- server
def free_vram_mib() -> int:
    out = subprocess.run(["nvidia-smi", "--query-gpu=memory.free", "--format=csv,noheader,nounits"],
                         capture_output=True, text=True, check=True).stdout
    return int(out.split()[0])


def wait_for_vram(need_mib: int, minutes: float, settle: int = 4) -> None:
    """Return once enough VRAM stayed free for `settle` checks in a row (another job swaps models in between)."""
    deadline, streak, shown = time.time() + minutes * 60, 0, 0.0
    while True:
        free = free_vram_mib()
        streak = streak + 1 if free >= need_mib else 0
        if streak >= settle:
            return
        if time.time() > deadline:
            raise SystemExit(f"GPU busy: {free} MiB free, {need_mib} MiB needed after waiting {minutes:g} min")
        if time.time() - shown > 60:
            print(f"waiting for VRAM: {free} / {need_mib} MiB free", flush=True)
            shown = time.time()
        time.sleep(3)


def _alive(pid: int) -> bool:
    found = subprocess.run(["tasklist", "/FI", f"PID eq {pid}", "/NH", "/FO", "CSV"], capture_output=True, text=True, errors="replace").stdout
    return f'"{pid}"' in found


class GpuLock:
    """One GPU job at a time on this PC. Same folder and owner.json as AnimationResearch studio/gpu_lock.py, so both sides respect it."""

    def __init__(self, purpose: str, wait_minutes: float):
        self.purpose, self.wait_minutes = purpose, wait_minutes

    def __enter__(self) -> "GpuLock":
        deadline, shown, unowned = time.time() + self.wait_minutes * 60, None, 0
        while True:
            try:
                GPU_LOCK.mkdir(parents=True)
                stamp = time.strftime("%Y-%m-%dT%H:%M:%SZ", time.gmtime())
                (GPU_LOCK / "owner.json").write_text(json.dumps(
                    {"card": self.purpose, "agent": "vastcore", "pid": os.getpid(), "since": stamp}), encoding="utf-8")
                return self
            except FileExistsError:
                try:
                    owner = json.loads((GPU_LOCK / "owner.json").read_text(encoding="utf-8"))
                    unowned = 0
                except (OSError, ValueError):
                    owner, unowned = None, unowned + 1
                if unowned > 3 or (owner and not _alive(int(owner.get("pid", 0)))):
                    self._remove()
                    continue
                if owner != shown:
                    print("GPU in use by", owner, flush=True)
                    shown = owner
            if time.time() > deadline:
                raise SystemExit(f"GPU still in use after {self.wait_minutes:g} min: {shown}")
            time.sleep(5)

    @staticmethod
    def _remove() -> None:
        (GPU_LOCK / "owner.json").unlink(missing_ok=True)
        try:
            GPU_LOCK.rmdir()
        except OSError:
            pass

    def __exit__(self, *_exc) -> None:
        self._remove()


class Comfy:
    """Context manager around one private headless server. Stops only the process it started."""

    def __init__(self, run_dir: Path, need_mib: int = 5200, wait_minutes: float = 90, extra_args: tuple[str, ...] = SAFE_8GB):
        self.run_dir, self.need_mib, self.wait_minutes, self.extra_args = Path(run_dir), need_mib, wait_minutes, extra_args
        self.client = uuid.uuid4().hex

    def __enter__(self) -> "Comfy":
        self.lock = GpuLock("character-pipeline", self.wait_minutes)
        self.lock.__enter__()
        try:
            return self._start()
        except BaseException:
            self.lock.__exit__()
            raise

    def _start(self) -> "Comfy":
        wait_for_vram(self.need_mib, self.wait_minutes)
        work = self.run_dir / "comfy"
        for sub in ("input", "output", "user", "temp"):
            (work / sub).mkdir(parents=True, exist_ok=True)
        extra = work / "extra_model_paths.yaml"
        lines = []
        folders = sorted({entry["folder"] for entry in load_models()["files"].values()} | {"checkpoints"})
        for i, root in enumerate(model_roots()):
            lines += [f"extra{i}:", f"  base_path: {root.as_posix()}", f"  is_default: {str(i == 0).lower()}"]
            lines += [f"  {folder}: {folder}" for folder in folders]
        extra.write_text("\n".join(lines) + "\n", encoding="utf-8")
        with socket.socket() as probe:
            probe.bind(("127.0.0.1", 0))
            self.port = probe.getsockname()[1]
        self.log = open(work / "server.log", "w", encoding="utf-8")
        self.input_dir, self.output_dir = work / "input", work / "output"
        self.process = subprocess.Popen(
            [str(COMFY_ROOT / "python_embeded" / "python.exe"), "-s", "-u", "-X", "utf8", str(COMFY_ROOT / "ComfyUI" / "main.py"),
             "--listen", "127.0.0.1", "--port", str(self.port), "--disable-auto-launch", "--disable-all-custom-nodes", "--offline",
             "--input-directory", str(self.input_dir), "--output-directory", str(self.output_dir),
             "--user-directory", str(work / "user"), "--temp-directory", str(work / "temp"),
             "--database-url", "sqlite:///:memory:",
             "--extra-model-paths-config", str(extra), "--preview-method", "none", *self.extra_args],
            stdout=self.log, stderr=subprocess.STDOUT, creationflags=getattr(subprocess, "CREATE_NO_WINDOW", 0))
        for _ in range(180):
            if self.process.poll() is not None:
                raise SystemExit(f"ComfyUI stopped at start; see {work / 'server.log'}")
            try:
                self._get("/system_stats")
                return self
            except (urllib.error.URLError, ConnectionError, TimeoutError):
                time.sleep(1)
        self._stop()
        raise SystemExit(f"ComfyUI did not answer; see {work / 'server.log'}")

    def __exit__(self, *_exc) -> None:
        try:
            self._stop()
        finally:
            self.lock.__exit__()

    def _stop(self) -> None:
        if self.process.poll() is None:
            self.process.terminate()
            try:
                self.process.wait(20)
            except subprocess.TimeoutExpired:
                self.process.kill()
        self.log.close()

    def _get(self, path: str) -> dict:
        with urllib.request.urlopen(f"http://127.0.0.1:{self.port}{path}", timeout=30) as reply:
            return json.loads(reply.read())

    def put_input(self, path: Path) -> str:
        name = f"{sha256(Path(path))[:12]}{Path(path).suffix}"
        shutil.copyfile(path, self.input_dir / name)
        return name

    def run(self, graph: dict, timeout: float = 1200) -> tuple[list[Path], float]:
        """Queue one graph, wait for it, return its output files and the seconds it took."""
        body = json.dumps({"prompt": graph, "client_id": self.client}).encode()
        request = urllib.request.Request(f"http://127.0.0.1:{self.port}/prompt", body, {"Content-Type": "application/json"})
        try:
            with urllib.request.urlopen(request, timeout=60) as reply:
                prompt_id = json.loads(reply.read())["prompt_id"]
        except urllib.error.HTTPError as error:
            raise RuntimeError(f"graph refused: {error.read().decode('utf-8', 'replace')[:2000]}") from error
        started = time.time()
        while time.time() - started < timeout:
            history = self._get(f"/history/{prompt_id}").get(prompt_id)
            if history:
                status = history.get("status", {})
                if status.get("status_str") == "error":
                    detail = [m[1] for m in status.get("messages", []) if m[0] == "execution_error"]
                    raise RuntimeError("graph failed: " + "; ".join(
                        f"{d.get('node_type')}: {d.get('exception_message')}" for d in detail)[:2000])
                files = [self.output_dir / item.get("subfolder", "") / item["filename"]
                         for node in history.get("outputs", {}).values()
                         for items in node.values() if isinstance(items, list)
                         for item in items if isinstance(item, dict) and item.get("type") == "output"]
                return files, time.time() - started
            if self.process.poll() is not None:
                raise RuntimeError("ComfyUI stopped while running a graph; see server.log")
            time.sleep(0.5)
        raise RuntimeError(f"graph timed out after {timeout:g} s")


# ---------------------------------------------------------------- graphs
def anima(prompt: str, seed: int, width: int, height: int, model: str = "anima-turbo", negative: str = "") -> dict:
    """Anima text to image. Settings per model come from models.json (from the official model card)."""
    entry = load_models()["files"][model]
    s = entry["sampling"]
    return {
        "1": {"class_type": "UNETLoader", "inputs": {"unet_name": entry["file"], "weight_dtype": "default"}},
        "2": {"class_type": "CLIPLoader", "inputs": {"clip_name": "qwen_3_06b_base.safetensors", "type": "stable_diffusion", "device": "default"}},
        "3": {"class_type": "VAELoader", "inputs": {"vae_name": "qwen_image_vae.safetensors"}},
        "4": {"class_type": "CLIPTextEncode", "inputs": {"clip": ["2", 0], "text": prompt}},
        "5": {"class_type": "CLIPTextEncode", "inputs": {"clip": ["2", 0], "text": negative}},
        "6": {"class_type": "EmptyLatentImage", "inputs": {"width": width, "height": height, "batch_size": 1}},
        "7": {"class_type": "KSampler", "inputs": {"model": ["1", 0], "positive": ["4", 0], "negative": ["5", 0], "latent_image": ["6", 0],
              "seed": seed, "steps": s["steps"], "cfg": s["cfg"], "sampler_name": s["sampler"], "scheduler": s["scheduler"], "denoise": 1.0}},
        "8": {"class_type": "VAEDecode", "inputs": {"samples": ["7", 0], "vae": ["3", 0]}},
        "9": {"class_type": "SaveImage", "inputs": {"images": ["8", 0], "filename_prefix": "anima"}},
    }


def sdxl(prompt: str, seed: int, width: int, height: int, model: str, negative: str = "") -> dict:
    """SDXL-family checkpoint (Illustrious and relatives), kept as the comparison route."""
    entry = load_models()["files"][model]
    s = entry["sampling"]
    return {
        "1": {"class_type": "CheckpointLoaderSimple", "inputs": {"ckpt_name": entry["file"]}},
        "4": {"class_type": "CLIPTextEncode", "inputs": {"clip": ["1", 1], "text": prompt}},
        "5": {"class_type": "CLIPTextEncode", "inputs": {"clip": ["1", 1], "text": negative}},
        "6": {"class_type": "EmptyLatentImage", "inputs": {"width": width, "height": height, "batch_size": 1}},
        "7": {"class_type": "KSampler", "inputs": {"model": ["1", 0], "positive": ["4", 0], "negative": ["5", 0], "latent_image": ["6", 0],
              "seed": seed, "steps": s["steps"], "cfg": s["cfg"], "sampler_name": s["sampler"], "scheduler": s["scheduler"], "denoise": 1.0}},
        "8": {"class_type": "VAEDecode", "inputs": {"samples": ["7", 0], "vae": ["1", 2]}},
        "9": {"class_type": "SaveImage", "inputs": {"images": ["8", 0], "filename_prefix": "sdxl"}},
    }


def klein_edit(prompt: str, seed: int, image: str, width: int, height: int) -> dict:
    """FLUX.2 klein 4B (distilled, 4 steps): redraw a reference character in another pose or view."""
    return {
        "1": {"class_type": "UNETLoader", "inputs": {"unet_name": "flux-2-klein-4b-fp8.safetensors", "weight_dtype": "default"}},
        "2": {"class_type": "CLIPLoader", "inputs": {"clip_name": "qwen_3_4b_fp4_flux2.safetensors", "type": "flux2", "device": "default"}},
        "3": {"class_type": "VAELoader", "inputs": {"vae_name": "flux2-vae.safetensors"}},
        "4": {"class_type": "LoadImage", "inputs": {"image": image}},
        "5": {"class_type": "ImageScaleToTotalPixels", "inputs": {"image": ["4", 0], "upscale_method": "lanczos", "megapixels": 1.0, "resolution_steps": 16}},
        "6": {"class_type": "VAEEncode", "inputs": {"pixels": ["5", 0], "vae": ["3", 0]}},
        "7": {"class_type": "CLIPTextEncode", "inputs": {"clip": ["2", 0], "text": prompt}},
        "8": {"class_type": "ConditioningZeroOut", "inputs": {"conditioning": ["7", 0]}},
        "9": {"class_type": "ReferenceLatent", "inputs": {"conditioning": ["7", 0], "latent": ["6", 0]}},
        "10": {"class_type": "ReferenceLatent", "inputs": {"conditioning": ["8", 0], "latent": ["6", 0]}},
        "11": {"class_type": "CFGGuider", "inputs": {"model": ["1", 0], "positive": ["9", 0], "negative": ["10", 0], "cfg": 1.0}},
        "12": {"class_type": "KSamplerSelect", "inputs": {"sampler_name": "euler"}},
        "13": {"class_type": "Flux2Scheduler", "inputs": {"steps": 4, "width": width, "height": height}},
        "14": {"class_type": "RandomNoise", "inputs": {"noise_seed": seed}},
        "15": {"class_type": "EmptyFlux2LatentImage", "inputs": {"width": width, "height": height, "batch_size": 1}},
        "16": {"class_type": "SamplerCustomAdvanced", "inputs": {"noise": ["14", 0], "guider": ["11", 0], "sampler": ["12", 0], "sigmas": ["13", 0], "latent_image": ["15", 0]}},
        "17": {"class_type": "VAEDecode", "inputs": {"samples": ["16", 0], "vae": ["3", 0]}},
        "18": {"class_type": "SaveImage", "inputs": {"images": ["17", 0], "filename_prefix": "klein"}},
    }


def cutout(image: str) -> dict:
    """Transparent PNG through BiRefNet."""
    return {
        "1": {"class_type": "LoadImage", "inputs": {"image": image}},
        "2": {"class_type": "LoadBackgroundRemovalModel", "inputs": {"bg_removal_name": "birefnet.safetensors"}},
        "3": {"class_type": "RemoveBackground", "inputs": {"image": ["1", 0], "bg_removal_model": ["2", 0]}},
        "4": {"class_type": "InvertMask", "inputs": {"mask": ["3", 0]}},
        "5": {"class_type": "JoinImageWithAlpha", "inputs": {"image": ["1", 0], "alpha": ["4", 0]}},
        "6": {"class_type": "SaveImage", "inputs": {"images": ["5", 0], "filename_prefix": "cutout"}},
    }
