"""Stage receipts shared by the quality runner and candidate CPU entry points.

Only the producer can reuse a receipt, after rebuilding its inputs. Reading old
captures is deliberately conservative: legacy files have no pre-launch binding.
"""
import hashlib
import json
import os
import platform
import re
import subprocess
import sys
import uuid
from datetime import datetime, timezone
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
SCHEMA = "vastcore-evidence/1"


def utc():
    return datetime.now(timezone.utc).isoformat()


def digest(path):
    h = hashlib.sha256()
    with path.open("rb") as stream:
        for chunk in iter(lambda: stream.read(1024 * 1024), b""):
            h.update(chunk)
    return h.hexdigest()


def fingerprint(values):
    return hashlib.sha256(json.dumps(values, sort_keys=True, ensure_ascii=False).encode()).hexdigest()


def files(paths):
    return fingerprint({str(p.resolve()): digest(p) for p in paths})


def options(parser):
    parser.add_argument("--card", help="Original card ID. Enables stage receipts.")
    parser.add_argument("--candidate", help="Stable source revision, not the board tip")
    parser.add_argument("--device", default=platform.node())
    parser.add_argument("--resume", action="store_true", help="Reuse verified CPU outputs in the same directory")
    parser.add_argument("--independent", action="store_true", help="Always rerun, even with --resume")


def configure(parser, args):
    if not args.card:
        if args.resume or args.independent or args.candidate:
            parser.error("Specify --card and --candidate for evidence")
        return
    if not re.fullmatch(r"[A-Z]+-[0-9]+", args.card) or not card_path(args.card).is_file():
        parser.error("Unknown card")
    if not args.candidate or not re.fullmatch(r"[0-9a-fA-F]{7,40}", args.candidate):
        parser.error("Supply a candidate commit hash")
    rev = subprocess.run(["git", "rev-parse", "--verify", args.candidate + "^{commit}"],
                         cwd=ROOT, capture_output=True, text=True)
    if rev.returncode:
        parser.error("Unknown candidate revision")
    args.candidate = rev.stdout.strip()


def card_path(card):
    return ROOT / "board/cards" / (card + ".md")


def invalid(record):
    if not isinstance(record, dict) or record.get("schema") != SCHEMA:
        return "unknown schema"
    if not all(record.get(key) for key in ("run_id", "stage", "next", "card", "candidate", "started_utc")):
        return "incomplete receipt"
    if record.get("status") == "pending":
        return "interrupted or not finished"
    if not record.get("finished_utc"):
        return "no completion time"
    refs = record.get("evidence")
    if not isinstance(refs, dict) or not refs:
        return record.get("reason") or "missing evidence"
    upstream = record.get("upstream", {})
    if not isinstance(upstream, dict):
        return "invalid upstream references"
    for path, expected in {**refs, **upstream}.items():
        p = Path(path)
        try:
            if not p.is_file() or not p.stat().st_size:
                return f"missing evidence: {p}"
            if digest(p) != expected:
                return f"changed evidence: {p}"
        except OSError:
            return f"unreadable evidence: {p}"
    if record.get("status") != "technical_pass":
        return record.get("reason") or "not a technical pass"
    if record.get("renderer") in ("none", "pending", "unknown"):
        return "no rendering"
    return None


def load(path):
    try:
        return json.loads(path.read_text(encoding="utf-8-sig"))
    except (OSError, ValueError):
        return None


class Stage:
    def __init__(self, args, directory, stage, inputs, outputs, next_step, renderer="cpu"):
        self.path = directory.resolve() / "evidence.json"
        self.outputs = [p.resolve() for p in outputs]
        self.resume = args.resume and not args.independent
        self.data = dict(schema=SCHEMA, card=args.card, candidate=args.candidate,
                         device=args.device, host=platform.node(), renderer=renderer,
                         runtime=[platform.platform(), sys.version], stage=stage, inputs=inputs,
                         visual_improvement=None, owner_accepted=None, product_applied=None)
        self.next_step = next_step

    def write(self):
        self.path.parent.mkdir(parents=True, exist_ok=True)
        tmp = self.path.with_suffix("." + self.data["run_id"] + ".tmp")
        tmp.write_text(json.dumps(self.data, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
        os.replace(tmp, self.path)

    def begin(self):
        old = load(self.path)
        reason = "fresh run"
        if self.resume:
            reason = "no readable receipt"
            if isinstance(old, dict):
                changed = [key for key, value in self.data.items() if old.get(key) != value]
                if "inputs" in changed and isinstance(old.get("inputs"), dict):
                    changed.remove("inputs")
                    missing = object()
                    changed.extend("inputs." + key for key in sorted(old["inputs"].keys() | self.data["inputs"].keys())
                                   if old["inputs"].get(key, missing) != self.data["inputs"].get(key, missing))
                if changed:
                    reason = "changed " + ", ".join(changed)
                else:
                    reason = invalid(old)
                    if not reason and set(old["evidence"]) != set(map(str, self.outputs)):
                        reason = "evidence list mismatch"
                    if not reason:
                        print(f"reuse {self.path} {old['run_id']} -> {old['next']}")
                        return False
        print(f"run {self.path}: {reason}", flush=True)
        if isinstance(old, dict) and re.fullmatch("[0-9a-f]{32}", str(old.get("run_id"))):
            # Preserve the run ID referenced by earlier cards, even after a retry.
            archive = self.path.parent / "history" / (old["run_id"] + ".json")
            archive.parent.mkdir(exist_ok=True)
            if not archive.exists():
                archive.write_bytes(self.path.read_bytes())
        history = card_path(self.data["card"])
        if history.exists():
            self.data["origin"] = str(history)
            self.data["prior_result"] = next((line for line in reversed(history.read_text(encoding="utf-8-sig").splitlines())
                                              if self.data["candidate"][:8] in line and
                                              (" release " in line or line.startswith("result:"))), None)
        self.data.update(run_id=uuid.uuid4().hex, started_utc=utc(), status="pending",
                         resume_reason=reason,
                         reason="interrupted or not finished", evidence={}, next=self.data["stage"])
        self.write()
        return True

    def finish(self, passed, reason="", **details):
        refs = {str(p): digest(p) for p in self.outputs if p.is_file() and p.stat().st_size}
        if len(refs) != len(self.outputs):
            passed = False
            reason = (reason + " missing evidence").strip()
        self.data.update(details, finished_utc=utc(), evidence=refs,
                         status="technical_pass" if passed else "failed", reason=reason,
                         next=self.next_step if passed else self.data["stage"])
        self.write()
        print(f"{self.data['card']} {self.data['run_id']} {self.data['status']} -> {self.data['next']}")
        return passed


def check_detail_pair(left, right, path):
    """Reject changed control inputs, missing evidence or a no-op detail run."""
    if not left or not right or fingerprint(left) != fingerprint(right) or not path.is_file():
        raise ValueError("incompatible local detail evidence")
    views = json.loads(path.read_text(encoding="utf-8"))
    if [v["view"] for v in views] != [v["id"] for v in left["views"]]:
        raise ValueError("wrong camera set")
    rows = [row for view in views for row in view["rows"]]
    changed = {r["layer"] for r in rows if r["normal"] != r["detail"]}
    if not changed.intersection({"tussock", "forb", "shrub"}) or not changed.intersection({"outcrop", "pebbles"}):
        raise ValueError("no plant/rock contrast")
    if not any(not r["inside"] for r in rows) or any(
            r["normal"] != r["restored"] or r["detail"] != (0 if r["inside"] else r["normal"]) for r in rows):
        raise ValueError("invalid local detail request")


def inspect(directory):
    """JSON lines for milestone and handoff consumers. Never authorizes reuse."""
    paths = sorted(directory.rglob("evidence.json"))
    if not paths:
        print("No evidence.json", file=sys.stderr)
        return 2
    code = 0
    for path in paths:
        record = load(path)
        if not isinstance(record, dict):
            record = {}
        problem = invalid(record)
        if problem:
            code = 1
        print(json.dumps(dict(record, receipt=str(path.resolve()), problem=problem), ensure_ascii=False))
    return code


def reference(args, source, out):
    """Preserve old observations without retroactively certifying their inputs."""
    import csv

    if not source.exists():
        print(f"Missing source: {source}", file=sys.stderr)
        return 2
    existing = load(out / "evidence.json")
    if existing and (not isinstance(existing, dict) or existing.get("stage") != "reference"):
        print("Use a separate directory for historical evidence", file=sys.stderr)
        return 2
    refs = []
    inputs = {"source": str(source)}
    renderer = "unknown"
    next_step = "repeat with recorded inputs"
    reason = "legacy evidence without a matching launch receipt"
    observed = None
    failed = False
    if source.is_file():
        refs.append(source)
        text = source.read_text(encoding="utf-8-sig", errors="replace")
        if source == card_path(args.card):
            lines = [line for line in text.splitlines() if args.candidate[:8] in line
                     and (" release " in line or line.startswith("result:"))]
            if not lines:
                print("No matching result or release", file=sys.stderr)
                return 2
            text = lines[-1]
            inputs["history"] = text
            if text.startswith("- "):
                observed = text.split()[1]
    elif (source / "terrain/measurements.json").is_file():
        terrain = source / "terrain/measurements.json"
        doc = load(terrain) or {}
        inputs["settings"] = doc.get("run", {})
        observed = doc.get("measured_at")
        renderer = "cpu"
        refs = sorted(source.glob("*/measurements.json")) + [source / "judgment/judgment.json",
                                                             source / "judgment/report.md"]
        text = ""
        if not args.candidate.startswith(inputs["settings"].get("commit") or "unknown"):
            reason = "different measured revision"
    else:
        log = source / "player.log"
        refs.append(log)
        text = log.read_text(encoding="utf-8-sig", errors="replace") if log.exists() else ""
        api = re.search(r"Version:\s*(Direct3D [0-9]+|Vulkan|OpenGL)", text)
        if api:
            renderer = api.group(1)
        next_step = "capture again with matching candidate and conditions"
        if (source / "metrics.json").exists():
            metrics = load(source / "metrics.json") or {}
            refs.extend([source / "metrics.json", source / "shot.png", source.parent / "results.md"])
            inputs.update({k: metrics.get(k) for k in (
                "seed", "mapX", "mapY", "camWorldEastM", "camWorldSouthM", "camY",
                "camYaw", "camPitch", "camFov", "sun", "mode", "args", "resolution", "quality")})
            text += "\n" + str(metrics.get("args"))
            if metrics.get("capturedAtLocal"):
                observed = datetime.fromisoformat(metrics["capturedAtLocal"]).astimezone(timezone.utc).isoformat()
        elif (source / "route.csv").exists():
            with (source / "route.csv").open(encoding="utf-8-sig", newline="") as stream:
                inputs["route"] = list(csv.DictReader(stream))
            refs.extend([source / "route.csv", source / "walk.mp4"])
            for row in inputs["route"]:
                if not re.fullmatch(r"[\w-]+", row.get("shot") or ""):
                    print("Invalid route shot name", file=sys.stderr)
                    return 2
                refs.append(source / (row["shot"] + ".png"))
        else:
            refs.extend([source / "results.md", source / "results.json"])
            shots = sorted(source.glob("*.png"))
            refs.extend(shots)
            result = load(source / "results.json") or {}
            inputs["exit"] = result.get("status")
            if (source / "results.md").exists():
                summary = (source / "results.md").read_text(encoding="utf-8-sig")
                text += "\n" + summary
                inputs["launch"] = next((line for line in summary.splitlines() if "引数" in line), None)
            if inputs["exit"] != 0:
                failed = True
                reason = f"smoke exit {inputs['exit']}"
            if not shots:
                failed = True
                reason += "; missing images"
    if re.search(r"-nographics|NullGfxDevice|Null Graphics Device|描画なし", text, re.I):
        renderer, failed, reason = "none", True, "no rendering"
        next_step = "rendered verification by original card owner"
    missing = [str(p) for p in refs if not p.is_file() or not p.stat().st_size]
    if missing:
        failed = True
        reason += "; missing evidence: " + ", ".join(missing)
    stage = Stage(args, out, "reference", inputs, refs, next_step, renderer)
    stage.resume = False
    stage.begin()
    stage.data.update(status="failed" if failed else "reference_only", reason=reason,
                      observed_utc=observed, next=next_step, finished_utc=utc(),
                      evidence={str(p): digest(p) for p in refs if p.is_file() and p.stat().st_size})
    stage.write()
    print(f"{args.card} {stage.data['run_id']} {stage.data['status']}: {reason} -> {next_step}")
    return int(failed)


def smoke(args):
    """Called around a full smoke run. A receipt never skips Player execution."""
    folder = args.out.resolve()
    data_file = folder / "evidence.json"
    if args.player:
        if any(folder.iterdir()):
            print("Refusing old screens: use an empty output directory", file=sys.stderr)
            return 2
        player = args.player.resolve()
        data = player.with_name(player.stem + "_Data")
        if not data.is_dir() or not args.launch:
            return 2
        settings = dict(re.findall(r"-(regionSeed|explorationRounds|explorationSurvey) (\d+)", args.launch))
        if len(settings) != 3:
            return 2
        inputs = dict(settings=settings, launch=args.launch, player=digest(player),
                      build=files(p for p in data.rglob("*") if p.is_file()),
                      code=files([ROOT / "scripts" / name for name in
                                  ("exploration-player.ps1", "ExplorationDesktop.cs", "ExplorationAudioMeter.cs")]))
        stage = Stage(args, folder, "smoke", inputs, [], "review results", "pending")
        stage.begin()
        return 0
    old = load(data_file)
    if not isinstance(old, dict) or any(old.get(k) != v for k, v in dict(card=args.card, candidate=args.candidate,
            device=args.device, host=platform.node(), stage="smoke", status="pending").items()):
        print("No matching smoke launch", file=sys.stderr)
        return 2
    inputs = old["inputs"]
    required = [folder / name for name in ("player.log", "results.md", "results.json")]
    for prefix, key in (("r", "explorationRounds"), ("s", "explorationSurvey")):
        for index in range(1, int(inputs["settings"][key]) + 1):
            required.append(folder / f"{prefix}{index}-ground.png")
    shots = sorted(folder.glob("*.png"))
    stage = Stage(args, folder, "smoke", inputs, sorted(set(required + shots)),
                  "verify strict GPU, audio and foreground measurements against original card")
    stage.data = old
    log, report, result = required[:3]
    text = "\n".join(p.read_text(encoding="utf-8-sig", errors="replace") for p in (log, report) if p.is_file())
    api = re.search(r"Version:\s*(Direct3D [0-9]+|Vulkan|OpenGL)", text)
    reason = ""
    if not api or re.search(r"-nographics|NullGfxDevice|Null Graphics Device", text, re.I):
        reason = "no rendering"
    elif args.exit_code != 0 or (load(result) or {}).get("status") != 0:
        reason = f"smoke did not pass (exit {args.exit_code})"
    elif not shots or inputs["launch"].replace('"', '') not in text:
        reason = "missing images or different launch settings"
    elif any(p.stat().st_mtime < datetime.fromisoformat(old["started_utc"]).timestamp()
             for p in stage.outputs if p.exists()):
        reason = "stale evidence"
    else:
        for shot in shots:
            with shot.open("rb") as stream:
                if stream.read(8) != b"\x89PNG\r\n\x1a\n":
                    reason = f"invalid screenshot: {shot.name}"
                    break
    passed = stage.finish(not reason, reason, renderer=api.group(1) if api and reason != "no rendering" else "none",
                          exit_code=args.exit_code)
    return 0 if passed else 1


if __name__ == "__main__":
    import argparse
    parser = argparse.ArgumentParser(description="Exploration smoke receipt")
    options(parser)
    parser.add_argument("--out", type=Path, required=True)
    parser.add_argument("--launch")
    mode = parser.add_mutually_exclusive_group(required=True)
    mode.add_argument("--player", type=Path)
    mode.add_argument("--exit-code", type=int)
    args = parser.parse_args()
    configure(parser, args)
    if not args.card:
        parser.error("--card required")
    sys.exit(smoke(args))
