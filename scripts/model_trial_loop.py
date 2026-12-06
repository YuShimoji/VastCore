"""Model trial loop: procure, compare and diagnose environment 3D models from one case file.

A case is a folder (normally D:/AI-Runs/VastCore/model-trials/<case>/) holding:
  case.json        the inputs written by the worker (issue, metrics, roles, research, candidates,
                   predictions, plans, trials). Edit this file; the tool never rewrites it.
  trial-loop.json  the tool's state: per-step status, input hashes, reusable outputs, evidence registry,
                   prediction locks, trial verdicts and the next operations. Do not edit by hand.
  out/             inventory.json, preflight/, summary.json and index.html written by the steps.

Commands (PowerShell, from the repo root):
  python scripts/model_trial_loop.py guide                     # the procedure, input fields and how to read results
  python scripts/model_trial_loop.py init <case_dir>           # write a case.json template (refuses to overwrite)
  python scripts/model_trial_loop.py run <case_dir>            # run every stale step; finished steps are reused
  python scripts/model_trial_loop.py run <case_dir> --only preflight     # one step (its inputs must be ready)
  python scripts/model_trial_loop.py run <case_dir> --force measure      # recompute a step and everything after it
  python scripts/model_trial_loop.py status <case_dir>          # resume point, held steps and the next operation
  python scripts/model_trial_loop.py status --all               # every case under D:/AI-Runs/VastCore/model-trials
  python scripts/model_trial_loop.py ledger <case_dir>          # check the case's ledger links (RES / Work Hub target)
  python scripts/model_trial_loop.py selftest                   # synthetic checks: rerun, retry, failure gating, resume

Exit codes: 0 = all steps done, 2 = a step is held or blocked (see status), 1 = input error or a failed step.
Nothing in this file knows about grass or trees: distances, views, rectangles, roles and factor wording are inputs.
"""
from __future__ import annotations

import argparse
import csv
import hashlib
import html
import json
import os
import re
import shutil
import subprocess
import sys
import tempfile
from datetime import datetime, timezone
from pathlib import Path

REPO = Path(__file__).resolve().parents[1]
RUNS = Path(os.environ.get("VASTCORE_RUNS", "D:/AI-Runs/VastCore"))
CASES_ROOT = RUNS / "model-trials"
DEFAULT_BLENDER = Path(r"C:\Program Files\Blender Foundation\Blender 5.2\blender.exe")
SCHEMA = 1
TOOL_HASH = hashlib.sha256(Path(__file__).read_bytes()).hexdigest()[:12]  # a tool change re-runs the steps

FACTORS = ("shape", "material", "placement", "lod", "connection")
ACQUISITION = ("local", "acquired", "pending", "unreachable", "not_attempted")
USABLE_ACQUISITION = ("local", "acquired")
TRIVIAL_VARIATIONS = ("leafCount", "color", "lod")
RETRY_REASONS = ("reproducibility", "missing_evidence")
TRIAL_SOURCES = ("replayed", "measured")
MODEL_EXTS = (".fbx", ".glb", ".gltf", ".obj", ".blend")
INVENTORY_SOURCES = ("model-source.json", "texture-source.json")

GUIDE = """
モデル試行ループ（model_trial_loop.py）の手順

1. 課題を比較可能な条件にする（case.json の issue / views / factors / metrics）
   issue: package（対象パッケージ）, baseline（基準版: commit・候補ID）, use（用途）, look（改善したい見え方）,
          entry（通常入口）, keep（維持する品質・性能条件）, keywords（在庫検索語）, ledger（RES / workHubTarget）。
   views: 代表距離・視角の一覧（id, distanceM, pitchDeg, note）。対象ごとに決める。
   factors: 説明候補（shape / material / placement / lod / connection のうち使うもの）。
            各要因に hypothesis（何がその見え方を生むか）と isolation（その要因だけを変える対照の作り方）を書く。
   metrics: 評価指標。type は region_stats / profile_step / pixel_diff / mask_area / csv_value / json_value。
            goal（合格線）, noise（動かなかったとみなす幅）, explains（説明しうる要因）を持つ。

2. モデルを揃える（inventory / research / candidates / preflight / coverage）
   inventory は repo の model-source.json・texture-source.json・Assets/Art の模型と D:/AI-Runs の
   package-review.json を keywords で検索し out/inventory.json に書く。
   research: 出典と知見（id, url, title, accessed, reachable, findings[]）。同じ URL は1件にまとめる。
   candidates: id, title, roles[], morphology, renderMode, variantOf, variation, source{url, publisher, version,
     license, retrieved, researchId}, acquisition{state, files[], sha256{}}, attributes{declared{}, measured{}}。
     acquisition.state は local / acquired / pending / unreachable / not_attempted。取得できない候補は
     unreachable で残し、比較には使わない。資料上の値は declared、実ファイルで測った値は measured に入る
     （preflight が Blender で寸法・底面・三角形・UV・LOD を書く）。同じ sha256 や同じ出典URL+版は重複と判定する。
   roles: 必要な役割（id, need, morphologies[], minDistinct）。役割は形態（morphology）と描画方式（renderMode）
     の組が基準版と異なる候補で満たす。variation が leafCount / color / lod の派生は数えない。

3. 見え方を予測し、比較を設計する（predictions / plans）
   predictions: 候補ごとに feature（どの特徴が）, condition（どの条件で）, expected（どう見え）,
     falsifiedIf[]（何を観測したら外れか: metric, on=delta|after|ratio, op, value）。
     比較の結果より前に記録する。結果の後に書き換えた予測は post_hoc として一致判定から外す。
   plans: id, baseline, change{factor, candidate}, fixed[], metrics[], views[]。1つの要因だけを変える。
     複数要因の組合せ（change が配列）は、含まれる各要因の単独比較が確定してから判定する。

4. 実行し、結果から次の試行を決める（trials / measure / judge / diagnose）
   trials: id, plan, version, candidate, conditions{}, source（replayed=保存済み証跡の再生 / measured=今回の実測）,
     evidence{before{key: path}, after{key: path}}, retryReason（同じ候補・版・条件の再試行のみ:
     reproducibility / missing_evidence）。
   judge の技術状態: confirmed（証跡と指標が揃い判定できた）, estimated（一部の指標のみ）,
     unverified（証跡不足・画像だけ）, blocked（取得不可の候補・重複試行）。confirmed 以外は合格にしない。
   diagnose: 合格線に届かない指標ごとに、動かなかった要因を除き、残る要因の isolation を次の比較にする。
     同じ要因の試行が roundCap（既定2）に達したら、その場の微調整を止め upstream（不足部品仕様・担当工程）へ返す。
     形態の候補が不足する（coverage insufficient）ときは、shape の次手を調達・部品仕様の確定にする。

5. 中断と再開
   各工程は入力のハッシュを持ち、入力が変わった工程とその後だけを再計算する。失敗・保留した工程は理由を残し、
   依存しない工程は続ける。status が再開地点と次の操作を表示する。ledger は RES / Work Hub の参照先を照合する。
   技術検証の完了（verdict.technical）と美術採択（verdict.adoption、本人のみ）は別に記録する。

出力の読み方: status の各行は 工程・状態・理由。out/summary.json の next[] が次の操作（誰が・何を・なぜ）。
out/index.html は候補・予測・試行・分岐を1枚にまとめた確認ページ。
"""

TEMPLATE = {
    "caseId": "example-case",
    "title": "対象と課題を1行で",
    "issue": {
        "package": "PackageId",
        "baseline": {"version": "commit", "candidate": "baseline-candidate-id"},
        "use": "用途",
        "look": "改善したい見え方",
        "entry": "通常入口（メニュー・コマンド）",
        "keep": ["維持する品質・性能条件"],
        "keywords": ["在庫検索語"],
        "ledger": {"residual": "RES-000", "workHubTarget": "target-id", "branch": "branch"},
    },
    "roundCap": 2,
    "views": [{"id": "near", "distanceM": 2.0, "pitchDeg": -20, "note": ""}],
    "factors": [{"id": "shape", "hypothesis": "", "isolation": ""}],
    "metrics": [{
        "id": "example-metric", "label": "", "type": "region_stats", "image": "near",
        "rect": [0.0, 0.5, 1.0, 1.0], "stat": "mean_luma",
        "goal": {"on": "delta", "op": "<=", "value": -5}, "noise": 1.0, "explains": ["shape"], "views": ["near"],
    }],
    "roles": [{"id": "role", "need": "", "morphologies": ["form"], "minDistinct": 1}],
    "research": [],
    "candidates": [],
    "predictions": [],
    "plans": [],
    "trials": [],
}


# ---------------------------------------------------------------- utilities

def now() -> str:
    return datetime.now(timezone.utc).astimezone().isoformat(timespec="seconds")


def canon(obj) -> str:
    return json.dumps(obj, ensure_ascii=False, sort_keys=True, separators=(",", ":"))


def digest(obj) -> str:
    return hashlib.sha256(canon(obj).encode("utf-8")).hexdigest()[:16]


def file_sha(path: Path) -> str:
    h = hashlib.sha256()
    with open(path, "rb") as f:
        for block in iter(lambda: f.read(1 << 20), b""):
            h.update(block)
    return h.hexdigest()


def read_json(path: Path):
    return json.loads(path.read_text(encoding="utf-8-sig"))


def write_json(path: Path, data) -> None:
    """Atomic write so an interrupted run never leaves a half-written state file."""
    path.parent.mkdir(parents=True, exist_ok=True)
    tmp = path.with_suffix(path.suffix + ".tmp")
    tmp.write_text(json.dumps(data, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
    os.replace(tmp, path)


def resolve(case_dir: Path, value: str) -> Path:
    p = Path(value)
    if p.is_absolute():
        return p
    if value.startswith(("Assets/", "scripts/", "docs/", "Packages/")):
        return REPO / p
    return case_dir / p


def norm_url(url: str) -> str:
    u = url.strip().lower().rstrip("/")
    return re.sub(r"^https?://(www\.)?", "", u)


class CaseError(Exception):
    pass


class Held(Exception):
    """A step that could not finish for an external reason; its partial outputs are kept."""

    def __init__(self, reason: str, outputs: dict | None = None):
        super().__init__(reason)
        self.reason = reason
        self.outputs = outputs or {}


# ---------------------------------------------------------------- image / data metrics

def _load_rgb(path: Path):
    import numpy as np
    from PIL import Image
    with Image.open(path) as im:
        return np.asarray(im.convert("RGB"), dtype=np.float64)


def _rect(arr, rect):
    h, w = arr.shape[:2]
    x0, y0, x1, y1 = rect
    xs, xe = int(round(x0 * w)), max(int(round(x1 * w)), int(round(x0 * w)) + 1)
    ys, ye = int(round(y0 * h)), max(int(round(y1 * h)), int(round(y0 * h)) + 1)
    return arr[ys:ye, xs:xe]


def _stat(block, stat: str) -> float:
    import numpy as np
    r, g, b = block[..., 0], block[..., 1], block[..., 2]
    luma = 0.2126 * r + 0.7152 * g + 0.0722 * b
    if stat == "mean_luma":
        return float(luma.mean())
    if stat == "std_luma":
        return float(luma.std())
    if stat == "green_excess":
        return float((2 * g - r - b).mean())
    if stat == "dark_fraction":
        return float((luma < 45).mean())
    if stat == "hue_spread":
        return float(np.std(g - r))
    raise CaseError(f"unknown stat: {stat}")


def metric_region_stats(spec, img: Path):
    return _stat(_rect(_load_rgb(img), spec["rect"]), spec.get("stat", "mean_luma"))


def metric_profile_step(spec, img: Path):
    """Largest jump of a statistic between neighbouring bands along one axis inside a rectangle.

    Finds a boundary (a seam or a section edge) without knowing where it is; returns the jump and
    its relative position."""
    block = _rect(_load_rgb(img), spec["rect"])
    axis = spec.get("axis", "y")
    window = int(spec.get("window", 6))
    n = block.shape[0] if axis == "y" else block.shape[1]
    values = []
    for start in range(0, n - window + 1, window):
        band = block[start:start + window] if axis == "y" else block[:, start:start + window]
        values.append(_stat(band, spec.get("stat", "green_excess")))
    if len(values) < 2:
        raise CaseError(f"profile_step rect too small for window {window}")
    jumps = [abs(values[i + 1] - values[i]) for i in range(len(values) - 1)]
    k = max(range(len(jumps)), key=lambda i: jumps[i])
    r0, r1 = (spec["rect"][1], spec["rect"][3]) if axis == "y" else (spec["rect"][0], spec["rect"][2])
    return {"value": round(jumps[k], 4), "at": round(r0 + (r1 - r0) * (k + 1) * window / n, 4)}


def metric_pixel_diff(a: Path, b: Path, threshold: int = 8):
    import numpy as np
    x, y = _load_rgb(a), _load_rgb(b)
    if x.shape != y.shape:
        raise CaseError(f"pixel_diff size mismatch: {a} {x.shape} vs {b} {y.shape}")
    peak = np.abs(x - y).max(axis=2)
    return float((peak > threshold).mean())


def metric_mask_area(spec, img: Path, reference: Path | None):
    import numpy as np
    from PIL import Image

    def mask(path):
        with Image.open(path) as im:
            if spec.get("background", "alpha") == "alpha":
                return np.asarray(im.convert("RGBA"))[..., 3] > int(spec.get("alphaCut", 8))
            bg = np.array(spec["background"], dtype=np.float64)
            arr = np.asarray(im.convert("RGB"), dtype=np.float64)
            return np.abs(arr - bg).max(axis=2) > float(spec.get("tolerance", 10))

    m = mask(img)
    out = {"value": int(m.sum())}
    if reference is not None:
        r = mask(reference)
        out["ratio"] = round(float(m.sum()) / max(float(r.sum()), 1.0), 4)
        out["iou"] = round(float((m & r).sum()) / max(float((m | r).sum()), 1.0), 4)
    return out


def metric_csv_value(spec, path: Path):
    with open(path, encoding="utf-8-sig", newline="") as f:
        rows = [r for r in csv.DictReader(f) if all(str(r.get(k)) == str(v) for k, v in spec["where"].items())]
    if len(rows) != 1:
        raise CaseError(f"csv_value expected one row for {spec['where']} in {path}, found {len(rows)}")
    return float(rows[0][spec["column"]])


def metric_json_value(spec, path: Path):
    node = read_json(path)
    for part in spec["path"].split("."):
        node = node[int(part)] if isinstance(node, list) else node[part]
    return float(node)


def compute_metric(spec, side: dict, case_dir: Path, reference_side: dict | None, conditions: dict | None = None):
    """Return {"value": float, ...} for one side (before or after) of a trial, or raise.

    String values "{name}" inside the spec are filled from the trial's conditions, so one metric can read
    the row of the candidate under test (csv_value where, json_value path)."""
    if conditions:
        def fill(v):
            if isinstance(v, str):
                return re.sub(r"\{(\w+)\}", lambda m: str(conditions.get(m.group(1), m.group(0))), v)
            if isinstance(v, dict):
                return {k: fill(x) for k, x in v.items()}
            return v
        spec = fill(spec)
    kind = spec["type"]

    def ev(key):
        if key not in side:
            raise CaseError(f"evidence key '{key}' missing")
        p = resolve(case_dir, side[key])
        if not p.is_file():
            raise CaseError(f"evidence file missing: {p}")
        return p

    if kind == "region_stats":
        return {"value": round(metric_region_stats(spec, ev(spec["image"])), 4)}
    if kind == "profile_step":
        return metric_profile_step(spec, ev(spec["image"]))
    if kind == "pixel_diff":
        return {"value": round(metric_pixel_diff(ev(spec["image"]), ev(spec["against"]), int(spec.get("threshold", 8))), 6)}
    if kind == "mask_area":
        ref = None
        if spec.get("reference"):
            # the reference is read from the before side (the baseline), never from the side under test
            if reference_side and spec["reference"] in reference_side:
                ref = resolve(case_dir, reference_side[spec["reference"]])
            elif spec["reference"] in side:
                ref = ev(spec["reference"])
        return metric_mask_area(spec, ev(spec["image"]), ref)
    if kind == "csv_value":
        return {"value": metric_csv_value(spec, ev(spec["image"]))}
    if kind == "json_value":
        return {"value": metric_json_value(spec, ev(spec["image"]))}
    raise CaseError(f"unknown metric type: {kind}")


def compare_value(x: float, op: str, value) -> bool:
    if op == "within":
        return value[0] <= x <= value[1]
    if op.startswith("abs"):
        x, op = abs(x), op[3:]
    return {"<": x < value, "<=": x <= value, ">": x > value, ">=": x >= value, "==": x == value}[op]


def pick(result: dict, metric: str, on: str):
    m = result.get(metric)
    if not m:
        return None
    return m.get(on)


# ---------------------------------------------------------------- steps

class Ctx:
    def __init__(self, case_dir: Path, args):
        self.dir = case_dir
        self.args = args
        self.case = read_json(case_dir / "case.json")
        self.state_path = case_dir / "trial-loop.json"
        self.state = read_json(self.state_path) if self.state_path.is_file() else {
            "schema": SCHEMA, "caseId": self.case.get("caseId"), "steps": {}, "evidence": {},
            "predictionLocks": {}, "preflightCache": {}, "measureCache": {}}
        self.out = case_dir / "out"

    def save(self):
        self.state["updated"] = now()
        write_json(self.state_path, self.state)

    def step_out(self, name):
        s = self.state["steps"].get(name)
        return s.get("outputs", {}) if s else {}


def step_frame(ctx: Ctx):
    c = ctx.case
    issue = c.get("issue") or {}
    missing = [k for k in ("package", "baseline", "use", "look", "entry", "keep") if not issue.get(k)]
    if missing:
        raise CaseError(f"issue is missing {missing}")
    views = {v["id"] for v in c.get("views", [])}
    if not views:
        raise CaseError("views is empty: give the representative distances and view angles")
    factors = [f["id"] for f in c.get("factors", [])]
    bad = [f for f in factors if f not in FACTORS]
    if bad:
        raise CaseError(f"unknown factors {bad}; use {FACTORS}")
    for f in c.get("factors", []):
        if not f.get("hypothesis") or not f.get("isolation"):
            raise CaseError(f"factor {f['id']} needs hypothesis and isolation")
    metrics = c.get("metrics", [])
    if not metrics:
        raise CaseError("metrics is empty")
    for m in metrics:
        for key in ("id", "type", "goal", "explains"):
            if key not in m:
                raise CaseError(f"metric {m.get('id')} is missing {key}")
        if set(m["explains"]) - set(factors):
            raise CaseError(f"metric {m['id']} explains factors not declared: {set(m['explains']) - set(factors)}")
        if set(m.get("views", [])) - views:
            raise CaseError(f"metric {m['id']} names unknown views {set(m.get('views', [])) - views}")
    return {"package": issue["package"], "baseline": issue["baseline"], "views": sorted(views),
            "factors": factors, "metrics": [m["id"] for m in metrics]}


def step_inventory(ctx: Ctx):
    words = [w.lower() for w in ctx.case["issue"].get("keywords", [])]
    if not words:
        raise CaseError("issue.keywords is empty: the inventory needs search words")
    hits = []

    def match(text: str):
        t = text.lower()
        return [w for w in words if w in t]

    for name in INVENTORY_SOURCES:
        for src in sorted((REPO / "Assets").rglob(name)):
            try:
                data = read_json(src)
            except (OSError, ValueError):
                continue
            rows = data.get("models") or data.get("files") or data.get("textures") or []
            for row in rows if isinstance(rows, list) else []:
                text = canon(row)
                found = match(text)
                if found:
                    hits.append({"kind": "source-record", "path": str(src.relative_to(REPO)).replace("\\", "/"),
                                 "entry": row.get("files") or row.get("asset") or row.get("id") or row.get("name"),
                                 "license": row.get("license"), "origin": row.get("origin") or row.get("source"),
                                 "matched": found})
    for p in sorted((REPO / "Assets/Art").rglob("*")):
        if p.suffix.lower() in MODEL_EXTS:
            rel = str(p.relative_to(REPO)).replace("\\", "/")
            found = match(rel)
            if found:
                hits.append({"kind": "model-file", "path": rel, "matched": found})
    if RUNS.is_dir():
        for pr in sorted(RUNS.glob("**/package-review.json")):
            if "model-trials" in pr.parts:
                continue
            try:
                data = read_json(pr)
            except (OSError, ValueError):
                continue
            for model in data.get("sceneModels", []) or []:
                found = match(canon(model))
                if found:
                    hits.append({"kind": "past-candidate", "path": str(pr).replace("\\", "/"),
                                 "entry": model.get("id") or model.get("nameJa"), "matched": found})
    out = ctx.out / "inventory.json"
    write_json(out, {"keywords": words, "hits": hits})
    by_kind = {}
    for h in hits:
        by_kind[h["kind"]] = by_kind.get(h["kind"], 0) + 1
    return {"file": "out/inventory.json", "hits": len(hits), "byKind": by_kind}


def step_research(ctx: Ctx):
    seen, sources, dupes = {}, [], []
    for r in ctx.case.get("research", []):
        for key in ("id", "url", "title", "accessed", "findings"):
            if key not in r:
                raise CaseError(f"research {r.get('id')} is missing {key}")
        u = norm_url(r["url"])
        if u in seen:
            dupes.append({"id": r["id"], "duplicateOf": seen[u]})
            continue
        seen[u] = r["id"]
        sources.append({"id": r["id"], "url": r["url"], "reachable": r.get("reachable", True),
                        "findings": len(r["findings"])})
    return {"sources": sources, "duplicates": dupes,
            "unreachable": [s["id"] for s in sources if not s["reachable"]]}


def step_candidates(ctx: Ctx):
    research_ids = {r["id"] for r in ctx.case.get("research", [])}
    roles = {r["id"] for r in ctx.case.get("roles", [])}
    table, dupes, problems = [], [], []
    by_sha, by_source, ids = {}, {}, set()
    for c in ctx.case.get("candidates", []):
        cid = c.get("id")
        if not cid or cid in ids:
            raise CaseError(f"candidate id missing or repeated: {cid}")
        ids.add(cid)
        for key in ("roles", "morphology", "renderMode", "source", "acquisition"):
            if key not in c:
                raise CaseError(f"candidate {cid} is missing {key}")
        if set(c["roles"]) - roles:
            raise CaseError(f"candidate {cid} names unknown roles {set(c['roles']) - roles}")
        acq = c["acquisition"]
        state = acq.get("state")
        if state not in ACQUISITION:
            raise CaseError(f"candidate {cid} acquisition.state must be one of {ACQUISITION}")
        rid = c["source"].get("researchId")
        if rid and rid not in research_ids:
            problems.append(f"{cid}: researchId {rid} is not in research")
        files, shas, missing, mismatch = [], {}, [], []
        record = lookup_source_record(ctx.dir, acq)
        declared_sha = dict(acq.get("sha256") or {})
        for f, row in record.items():
            if row.get("fbxSha256") and f not in declared_sha:
                declared_sha[f] = row["fbxSha256"]
        for f in acq.get("files", []):
            p = resolve(ctx.dir, f)
            if not p.is_file():
                missing.append(f)
                continue
            sha = file_sha(p)
            shas[f] = sha
            declared = declared_sha.get(f)
            if declared and declared.lower() != sha:
                mismatch.append(f)
            files.append(f)
            other = by_sha.get(sha)
            related = other and (c.get("variantOf") == other or
                                 any(x.get("id") == other and x.get("variantOf") == cid for x in ctx.case["candidates"]))
            if p.suffix.lower() in MODEL_EXTS and other and other != cid and not related:
                dupes.append({"id": cid, "duplicateOf": by_sha[sha], "reason": f"same file content {f}"})
            by_sha.setdefault(sha, cid)
        src_key = (norm_url(c["source"].get("url", "")), str(c["source"].get("version", "")), c.get("variation") or "")
        if re.match(r"https?://", c["source"].get("url", "")) and not c.get("variantOf"):
            if src_key in by_source:
                dupes.append({"id": cid, "duplicateOf": by_source[src_key], "reason": "same source url and version"})
            by_source.setdefault(src_key, cid)
        usable = state in USABLE_ACQUISITION and not missing and not mismatch and bool(acq.get("files"))
        if state in USABLE_ACQUISITION and missing:
            problems.append(f"{cid}: acquisition says {state} but files are missing: {missing}")
        declared_attrs = dict((c.get("attributes") or {}).get("declared", {}))
        for f, row in record.items():
            declared_attrs.setdefault("sourceRecord", {})[Path(f).name] = {
                k: row.get(k) for k in ("triangles", "origin", "source", "license", "retrieved", "notes", "fbxSha256")
                if row.get(k)}
        table.append({"id": cid, "roles": c["roles"], "morphology": c["morphology"], "renderMode": c["renderMode"],
                      "variantOf": c.get("variantOf"), "variation": c.get("variation"), "acquisition": state,
                      "usable": usable, "files": shas, "missing": missing, "shaMismatch": mismatch,
                      "license": c["source"].get("license"), "declared": declared_attrs})
        for f, sha in shas.items():
            entry = ctx.state["evidence"].setdefault(sha, {"paths": [], "firstSeen": now(), "kind": "candidate-file"})
            if f not in entry["paths"]:
                entry["paths"].append(f)
    return {"candidates": table, "duplicates": dupes, "problems": problems}


def lookup_source_record(case_dir: Path, acq: dict) -> dict:
    """Rows of an existing model-source.json that name the candidate's files (matched by path suffix).

    acquisition.sourceRecord is the record path (repo-relative or absolute), or "git:<rev>:<path>" for a
    record on another branch that is not checked out here."""
    ref = acq.get("sourceRecord")
    if not ref:
        return {}
    if ref.startswith("git:"):
        _, rev, rel = ref.split(":", 2)
        proc = subprocess.run(["git", "-C", str(REPO), "show", f"{rev}:{rel}"], capture_output=True)
        if proc.returncode != 0:
            raise CaseError(f"source record {ref} cannot be read: {proc.stderr.decode('utf-8', 'replace').strip()}")
        data = json.loads(proc.stdout.decode("utf-8-sig"))
    else:
        path = resolve(case_dir, ref)
        if not path.is_file():
            raise CaseError(f"source record missing: {path}")
        data = read_json(path)
    import fnmatch
    rows = data.get("files") or data.get("models") or data.get("sets") or []
    found = {}
    for f in acq.get("files", []):
        name = f.replace("\\", "/")
        for row in rows:
            ref_path = (row.get("fbx") or row.get("path") or "").replace("\\", "/")
            globs = row.get("files") if isinstance(row.get("files"), list) else []
            if (ref_path and name.endswith(ref_path)) or any(fnmatch.fnmatch(Path(name).name, g) for g in globs):
                found[f] = {**{k: data.get(k) for k in ("origin", "source", "license") if data.get(k)}, **row}
    return found


def step_preflight(ctx: Ctx):
    """Measure the candidate models with the Track A preflight (Blender). Cached per file content."""
    table = ctx.step_out("candidates").get("candidates", [])
    todo, results = [], {}
    for c in table:
        for f, sha in c["files"].items():
            if Path(f).suffix.lower() not in (".fbx", ".glb", ".gltf", ".obj"):
                continue
            cached = ctx.state["preflightCache"].get(sha)
            if cached:
                results.setdefault(c["id"], {})[f] = cached
            else:
                todo.append((c["id"], f, sha))
    held = None
    if todo:
        blender = Path(getattr(ctx.args, "blender", None) or DEFAULT_BLENDER)
        if not blender.is_file():
            held = f"Blender not found at {blender}; {len(todo)} file(s) not measured"
        else:
            out = ctx.out / "preflight"
            out.mkdir(parents=True, exist_ok=True)
            paths = [str(resolve(ctx.dir, f)) for _, f, _ in todo]
            cmd = [sys.executable, str(REPO / "scripts/env_asset_kit_preflight.py"), *paths, "--out", str(out),
                   "--blender", str(blender)]
            if getattr(ctx.args, "render", False):
                cmd.append("--render")
            proc = subprocess.run(cmd, capture_output=True, text=True, encoding="utf-8", errors="replace")
            (out / "preflight.log").write_text(proc.stdout + proc.stderr, encoding="utf-8")
            report = out / "kit-preflight-report.json"
            if not report.is_file():
                held = f"preflight wrote no report (exit {proc.returncode}); see out/preflight/preflight.log"
            else:
                items = {Path(i["path"]).resolve(): i for i in read_json(report).get("items", [])}
                for cid, f, sha in todo:
                    item = items.get(resolve(ctx.dir, f).resolve())
                    if not item or not item.get("valid"):
                        held = held or f"preflight could not read {f}"
                        continue
                    measured = {"dimensionsM": item.get("dimensionsM"), "minZM": item.get("minZM"),
                                "triangles": item.get("triangles"), "hasUV": item.get("hasUV"),
                                "materials": item.get("materials"), "issues": item.get("issues", []),
                                "warnings": item.get("warnings", []), "measuredAt": now(), "sha256": sha}
                    ctx.state["preflightCache"][sha] = measured
                    results.setdefault(cid, {})[f] = measured
    outputs = {"measured": results, "pending": [f for _, f, s in todo if s not in ctx.state["preflightCache"]]}
    if held:
        raise Held(held, outputs)
    return outputs


def step_coverage(ctx: Ctx):
    table = {x["id"]: x for x in ctx.step_out("candidates").get("candidates", [])}
    result = coverage_of(ctx.case, table)
    sets = {}
    for name, ids in (ctx.case.get("coverageSets") or {}).items():
        unknown = set(ids) - set(table)
        if unknown:
            raise CaseError(f"coverageSets.{name} names unknown candidates {sorted(unknown)}")
        sub = coverage_of(ctx.case, {k: v for k, v in table.items() if k in ids}, table)
        sets[name] = {"candidates": ids, "sufficient": sub["sufficient"],
                      "roles": [{k: r[k] for k in ("role", "status", "distinctUsable", "required", "rejected")} for r in sub["roles"]]}
    if sets:
        result["sets"] = sets
    return result


def coverage_of(c: dict, table: dict, full: dict | None = None) -> dict:
    base_id = c["issue"]["baseline"].get("candidate")
    base = (full or table).get(base_id)
    trivial = set(c.get("trivialVariations", TRIVIAL_VARIATIONS))
    roles_out, sufficient = [], True
    for role in c.get("roles", []):
        fills, rejected = [], []
        pairs = set()
        for cand in table.values():
            if role["id"] not in cand["roles"]:
                continue
            reason = None
            if cand["variantOf"] and cand.get("variation") in trivial:
                reason = f"{cand['variation']} variant of {cand['variantOf']}"
            elif base and (cand["morphology"], cand["renderMode"]) == (base["morphology"], base["renderMode"]) \
                    and cand["id"] != base_id:
                reason = "same morphology and render mode as the baseline"
            elif role.get("morphologies") and cand["morphology"] not in role["morphologies"]:
                reason = f"morphology {cand['morphology']} is not one of {role['morphologies']}"
            if reason:
                rejected.append({"id": cand["id"], "reason": reason})
                continue
            fills.append({"id": cand["id"], "usable": cand["usable"], "acquisition": cand["acquisition"]})
            if cand["usable"]:
                pairs.add((cand["morphology"], cand["renderMode"]))
        need = int(role.get("minDistinct", 1))
        status = "filled" if len(pairs) >= need else ("only_unusable" if fills else "missing")
        sufficient &= status == "filled"
        roles_out.append({"role": role["id"], "need": role.get("need"), "status": status,
                          "distinctUsable": len(pairs), "required": need, "fills": fills, "rejected": rejected})
    return {"sufficient": sufficient, "roles": roles_out}


def step_predictions(ctx: Ctx):
    c = ctx.case
    metrics = {m["id"] for m in c.get("metrics", [])}
    cands = {x["id"] for x in c.get("candidates", [])}
    plan_cands = set()
    for p in c.get("plans", []):
        for ch in p["change"] if isinstance(p["change"], list) else [p["change"]]:
            if ch.get("candidate"):
                plan_cands.add(ch["candidate"])
    by_cand = {}
    for pr in c.get("predictions", []):
        cid = pr.get("candidate")
        if cid not in cands:
            raise CaseError(f"prediction for unknown candidate {cid}")
        for key in ("feature", "condition", "expected", "falsifiedIf"):
            if not pr.get(key):
                raise CaseError(f"prediction for {cid} is missing {key}")
        for f in pr["falsifiedIf"]:
            if f["metric"] not in metrics:
                raise CaseError(f"prediction for {cid} uses unknown metric {f['metric']}")
        by_cand.setdefault(cid, []).append(pr)
    measured = {t["candidate"] for t in c.get("trials", []) if ctx.state.get("trials", {}).get(t["id"], {}).get("measuredAt")}
    locks, post_hoc = ctx.state["predictionLocks"], []
    for cid, prs in by_cand.items():
        h = digest(prs)
        lock = locks.get(cid)
        if lock is None:
            locks[cid] = {"hash": h, "at": now(), "beforeResult": cid not in measured}
        elif lock["hash"] != h:
            if cid in measured:
                lock["editedAfterResult"] = True
            lock.update({"hash": h, "at": now()})
        if locks[cid].get("editedAfterResult"):
            post_hoc.append(cid)
    missing = sorted(plan_cands - set(by_cand))
    after = sorted({p["candidate"] for p in c.get("predictions", []) if p.get("recordedAfterResult")})
    return {"predicted": sorted(by_cand), "missingForPlans": missing, "postHoc": sorted(post_hoc),
            "recordedAfterResult": after}


def step_plans(ctx: Ctx):
    c = ctx.case
    factors = {f["id"] for f in c.get("factors", [])}
    metrics = {m["id"] for m in c.get("metrics", [])}
    cands = {x["id"] for x in c.get("candidates", [])}
    out = []
    for p in c.get("plans", []):
        changes = p["change"] if isinstance(p["change"], list) else [p["change"]]
        for ch in changes:
            if ch["factor"] not in factors:
                raise CaseError(f"plan {p['id']} changes undeclared factor {ch['factor']}")
            if ch.get("candidate") and ch["candidate"] not in cands:
                raise CaseError(f"plan {p['id']} uses unknown candidate {ch['candidate']}")
        if set(p.get("metrics", [])) - metrics:
            raise CaseError(f"plan {p['id']} uses unknown metrics")
        if not p.get("fixed"):
            raise CaseError(f"plan {p['id']} must list the fixed conditions")
        if p.get("kind", "comparison") not in ("comparison", "reproducibility"):
            raise CaseError(f"plan {p['id']} kind must be comparison or reproducibility")
        out.append({"id": p["id"], "subject": p.get("subject"), "factors": [ch["factor"] for ch in changes], "combination": len(changes) > 1,
                    "candidates": [ch.get("candidate") for ch in changes]})
    return {"plans": out}


def trial_key(t: dict) -> str:
    return digest([t.get("candidate"), t.get("version"), t.get("conditions", {}), t.get("plan")])


def step_measure(ctx: Ctx):
    c = ctx.case
    metric_specs = {m["id"]: m for m in c.get("metrics", [])}
    plans = {p["id"]: p for p in c.get("plans", [])}
    cache = ctx.state["measureCache"]
    trials_state = ctx.state.setdefault("trials", {})
    out = {}
    for t in c.get("trials", []):
        plan = plans.get(t.get("plan"))
        if not plan:
            raise CaseError(f"trial {t.get('id')} names unknown plan {t.get('plan')}")
        if t.get("source") not in TRIAL_SOURCES:
            raise CaseError(f"trial {t['id']} source must be one of {TRIAL_SOURCES}")
        ev = t.get("evidence", {})
        files, missing = {}, []
        for side in ("before", "after"):
            for key, rel in (ev.get(side) or {}).items():
                p = resolve(ctx.dir, rel)
                if p.is_file():
                    files[f"{side}.{key}"] = file_sha(p)
                else:
                    missing.append(f"{side}.{key}: {rel}")
        key = digest([t, files, [metric_specs.get(m) for m in plan.get("metrics", [])], TOOL_HASH])
        if key in cache and not missing:
            out[t["id"]] = cache[key]
            continue
        results, errors = {}, []
        for mid in plan.get("metrics", []):
            spec = metric_specs[mid]
            row = {}
            for side in ("before", "after"):
                side_ev = ev.get(side) or {}
                if not side_ev or (side == "before" and spec.get("image") not in side_ev):
                    continue
                try:
                    row[side] = compute_metric(spec, side_ev, ctx.dir, ev.get("before"), t.get("conditions"))
                except (CaseError, OSError, KeyError, ValueError) as e:
                    errors.append(f"{mid}/{side}: {e}")
            if "after" in row:
                r = {"after": row["after"]["value"]}
                for extra in ("ratio", "iou", "at"):
                    if extra in row["after"]:
                        r[extra] = row["after"][extra]
                if "before" in row:
                    r["before"] = row["before"]["value"]
                    r["delta"] = round(r["after"] - r["before"], 6)
                results[mid] = r
        entry = {"metrics": results, "errors": errors, "missing": missing, "files": files, "measuredAt": now()}
        if not missing and not errors:
            cache[key] = entry
        out[t["id"]] = entry
        for sha in files.values():
            reg = ctx.state["evidence"].setdefault(sha, {"paths": [], "firstSeen": now(), "kind": "trial-evidence"})
            reg.setdefault("trials", [])
            if t["id"] not in reg["trials"]:
                reg["trials"].append(t["id"])
        trials_state.setdefault(t["id"], {})["measuredAt"] = entry["measuredAt"]
    return {"trials": out}


def step_judge(ctx: Ctx):
    c = ctx.case
    metric_specs = {m["id"]: m for m in c.get("metrics", [])}
    plans = {p["id"]: p for p in c.get("plans", [])}
    cands = {x["id"]: x for x in ctx.step_out("candidates").get("candidates", [])}
    preds = {}
    for pr in c.get("predictions", []):
        preds.setdefault(pr["candidate"], []).append(pr)
    post_hoc = set(ctx.step_out("predictions").get("postHoc", []))
    measured = ctx.step_out("measure").get("trials", {})
    seen_keys, verdicts = {}, []
    single_confirmed = set()
    # singles before combinations; otherwise the order of case.json, so the first registered trial is the original
    ordered = [t for _, t in sorted(enumerate(c.get("trials", [])),
                                    key=lambda it: (isinstance(plans[it[1]["plan"]]["change"], list), it[0]))]
    for t in ordered:
        plan = plans[t["plan"]]
        changes = plan["change"] if isinstance(plan["change"], list) else [plan["change"]]
        m = measured.get(t["id"], {})
        res = m.get("metrics", {})
        v = {"trial": t["id"], "plan": t["plan"], "kind": plan.get("kind", "comparison"),
             "candidate": t.get("candidate"), "version": t.get("version"),
             "source": t["source"], "factors": [ch["factor"] for ch in changes], "metrics": res, "notes": []}
        key = trial_key(t)
        if key in seen_keys:
            if t.get("retryReason") not in RETRY_REASONS:
                v.update(technical="blocked", result="not_counted",
                         notes=[f"same candidate, version and conditions as {seen_keys[key]} without retryReason"])
                verdicts.append(v)
                continue
            v["notes"].append(f"retry of {seen_keys[key]} for {t['retryReason']}")
            v["retryOf"] = seen_keys[key]
        else:
            seen_keys[key] = t["id"]
        cand = cands.get(t.get("candidate"))
        if cand and not cand["usable"]:
            v.update(technical="blocked", result="not_counted",
                     notes=v["notes"] + [f"candidate {cand['id']} is not usable (acquisition {cand['acquisition']})"])
            verdicts.append(v)
            continue
        if len(changes) > 1:
            need = {ch["factor"] for ch in changes}
            if not need <= single_confirmed:
                v.update(technical="blocked", result="not_counted",
                         notes=v["notes"] + [f"combination before single-factor results for {sorted(need - single_confirmed)}"])
                verdicts.append(v)
                continue
        wanted = plan.get("metrics", [])
        have = [k for k in wanted
                if k in res and pick(res, k, metric_specs[k]["goal"].get("on", "delta")) is not None]
        if m.get("missing") or not res:
            tech = "unverified"
            v["notes"] += [f"missing evidence: {x}" for x in m.get("missing", [])] or ["no metric could be computed"]
        elif len(have) < len(wanted):
            tech = "estimated"
            v["notes"].append(f"metrics without a value: {sorted(set(wanted) - set(have))}")
        else:
            tech = "confirmed"
        v["notes"] += m.get("errors", [])
        goals = {}
        for mid in wanted:
            g = metric_specs[mid]["goal"]
            x = pick(res, mid, g.get("on", "delta"))
            goals[mid] = None if x is None else compare_value(x, g["op"], g["value"])
        v["goals"] = goals
        pv = []
        for pr in preds.get(t.get("candidate"), []) if v["kind"] == "comparison" else []:
            outcome = "held"
            for f in pr["falsifiedIf"]:
                x = pick(res, f["metric"], f.get("on", "delta"))
                if x is None:
                    outcome = "unverifiable"
                    break
                if compare_value(x, f["op"], f["value"]):
                    outcome = "falsified"
                    break
            pv.append({"feature": pr["feature"], "outcome": outcome,
                       "counted": t.get("candidate") not in post_hoc and not pr.get("recordedAfterResult")})
        v["predictions"] = pv
        if tech != "confirmed":
            result = "not_counted"
        else:
            result = "pass" if goals and all(goals.values()) else "fail"
        v.update(technical=tech, result=result)
        if tech == "confirmed" and len(changes) == 1 and v["kind"] == "comparison":
            single_confirmed.add(changes[0]["factor"])
        verdicts.append(v)
    return {"verdicts": verdicts}


def step_diagnose(ctx: Ctx):
    """Per subject (plan.subject, default the case package): drop the factors that did not move an unmet metric,
    send the rest to their isolation, stop a factor at roundCap and return it upstream."""
    c = ctx.case
    metric_specs = {m["id"]: m for m in c.get("metrics", [])}
    factor_specs = {f["id"]: f for f in c.get("factors", [])}
    order = [f["id"] for f in c.get("factors", [])]
    cap = int(c.get("roundCap", 2))
    plans = {p["id"]: p for p in c.get("plans", [])}
    default_subject = c["issue"]["package"]
    all_verdicts = ctx.step_out("judge").get("verdicts", [])
    repro = [{"trial": v["trial"], "result": v["result"], "metrics": v["metrics"]} for v in all_verdicts
             if v.get("kind") == "reproducibility"]
    verdicts = [v for v in all_verdicts if v.get("technical") == "confirmed" and v.get("kind", "comparison") == "comparison"]
    coverage = ctx.step_out("coverage")
    subjects = {}
    for v in verdicts:
        subjects.setdefault(plans[v["plan"]].get("subject", default_subject), []).append(v)
    rounds, branches_out, resolved, nxt = {}, [], [], []
    for subject, group in subjects.items():
        r = {}
        for v in group:
            if len(v["factors"]) == 1 and not v.get("retryOf"):
                r[v["factors"][0]] = r.get(v["factors"][0], 0) + 1
        rounds[subject] = r
        branches = {}
        for mid, spec in metric_specs.items():
            relevant = [v for v in group if mid in v.get("goals", {})]
            if not relevant:
                continue
            if any(v["goals"].get(mid) for v in relevant):
                resolved.append({"subject": subject, "metric": mid})
                continue
            ruled_out, moved = [], []
            for v in relevant:
                if len(v["factors"]) != 1:
                    continue
                d = v["metrics"].get(mid, {}).get("delta")
                if d is None:
                    continue
                (ruled_out if abs(d) <= float(spec.get("noise", 0)) else moved).append(v["factors"][0])
            for f in [f for f in order if f in spec["explains"] and f not in ruled_out]:
                b = branches.setdefault(f, {"subject": subject, "factor": f, "metrics": [], "movedBy": [], "ruledOutFor": []})
                b["metrics"].append(mid)
                if f in moved:
                    b["movedBy"].append(mid)
            for f in set(ruled_out):
                branches.setdefault(f, {"subject": subject, "factor": f, "metrics": [], "movedBy": [],
                                        "ruledOutFor": []})["ruledOutFor"].append(mid)
        branches_out += list(branches.values())
        for f in order:
            b = branches.get(f)
            if not b or not b["metrics"]:
                continue
            spec = factor_specs[f]
            n = r.get(f, 0)
            if n >= cap:
                action, who = "return_upstream", spec.get("upstream", "Track A / 部品仕様の担当")
                what = spec.get("upstreamSpec") or f"{f} の調整は {n} 巡で合格線に届かない。不足部品の仕様として返す"
            elif f == "shape" and not coverage.get("sufficient", False):
                action, who = "procure", spec.get("owner", "Track A")
                missing = [x["role"] for x in coverage.get("roles", []) if x["status"] != "filled"]
                what = f"形態の候補が不足（{', '.join(missing)}）。調達・派生・部品仕様の確定を先に行い、その後に同じ配置で置換比較"
            else:
                action, who = "isolate", spec.get("owner", "担当")
                what = spec["isolation"]
            nxt.append({"subject": subject, "factor": f, "action": action, "owner": who, "what": what,
                        "metrics": b["metrics"], "rounds": n, "hypothesis": spec["hypothesis"]})
    tried = {t["plan"] for t in c.get("trials", [])}
    usable = {x["id"]: x["usable"] for x in ctx.step_out("candidates").get("candidates", [])}
    pending = []
    for p in c.get("plans", []):
        if p["id"] in tried:
            continue
        changes = p["change"] if isinstance(p["change"], list) else [p["change"]]
        blocked = [ch["candidate"] for ch in changes if ch.get("candidate") and not usable.get(ch["candidate"])]
        pending.append({"plan": p["id"], "factors": [ch["factor"] for ch in changes],
                        "candidates": [ch.get("candidate") for ch in changes],
                        "state": ("blocked: " + ", ".join(blocked) + " not usable" if blocked else
                                  "waiting: " + p["waitingFor"] if p.get("waitingFor") else "ready")})
    technical = "complete" if verdicts and not nxt and not pending else ("in_progress" if verdicts else "not_started")
    return {"resolved": resolved, "branches": branches_out, "next": nxt, "rounds": rounds,
            "reproducibility": repro, "pendingPlans": pending,
            "verdict": {"technical": technical, "adoption": c.get("adoption", "not_requested")}}


def step_report(ctx: Ctx):
    s = ctx.state["steps"]
    summary = {
        "caseId": ctx.case.get("caseId"), "title": ctx.case.get("title"), "updated": now(),
        "ledger": ctx.case["issue"].get("ledger"),
        "steps": {k: {"status": v["status"], "reason": v.get("reason")} for k, v in s.items()},
        "coverage": ctx.step_out("coverage"), "verdicts": ctx.step_out("judge").get("verdicts", []),
        "next": ctx.step_out("diagnose").get("next", []), "verdict": ctx.step_out("diagnose").get("verdict"),
        "branches": ctx.step_out("diagnose").get("branches", []),
    }
    write_json(ctx.out / "summary.json", summary)
    (ctx.out / "index.html").write_text(render_page(ctx, summary), encoding="utf-8")
    return {"summary": "out/summary.json", "page": "out/index.html"}


STEPS = [
    # name, function, hard dependencies, soft dependencies (run even if held), case keys hashed as input
    ("frame", step_frame, [], [], ["issue", "views", "factors", "metrics"]),
    ("inventory", step_inventory, ["frame"], [], ["issue"]),
    ("research", step_research, ["frame"], [], ["research"]),
    ("candidates", step_candidates, ["frame", "research"], [], ["candidates", "roles"]),
    ("preflight", step_preflight, ["candidates"], [], []),
    ("coverage", step_coverage, ["candidates"], ["preflight"], ["roles", "trivialVariations", "issue", "coverageSets"]),
    ("predictions", step_predictions, ["candidates"], [], ["predictions", "plans", "trials"]),
    ("plans", step_plans, ["frame", "candidates"], [], ["plans"]),
    ("measure", step_measure, ["plans"], [], ["trials", "metrics"]),
    ("judge", step_judge, ["measure", "predictions", "candidates"], [], ["metrics", "plans", "trials"]),
    ("diagnose", step_diagnose, ["judge", "coverage"], [], ["factors", "metrics", "roundCap", "adoption"]),
    ("report", step_report, [], ["diagnose"], []),
]
STEP_NAMES = [s[0] for s in STEPS]


def run_steps(ctx: Ctx, only: str | None = None, force: str | None = None) -> int:
    if force and force not in STEP_NAMES:
        raise CaseError(f"unknown step {force}")
    forced = set(STEP_NAMES[STEP_NAMES.index(force):]) if force else set()
    worst, failed = 0, False
    for name, fn, hard, soft, keys in STEPS:
        if only and name != only:
            continue
        st = ctx.state["steps"].get(name, {})
        blocked = [d for d in hard if ctx.state["steps"].get(d, {}).get("status") != "done"]
        if blocked:
            ctx.state["steps"][name] = {**st, "status": "blocked", "reason": f"waiting for {blocked}", "at": now()}
            worst = max(worst, 2)
            ctx.save()
            continue
        upstream = {d: ctx.state["steps"].get(d, {}).get("outputHash") for d in hard + soft}
        if name == "preflight":
            upstream["blender"] = str(getattr(ctx.args, "blender", None) or DEFAULT_BLENDER)
        input_hash = digest([{k: ctx.case.get(k) for k in keys}, upstream, TOOL_HASH])
        if st.get("status") == "done" and st.get("inputHash") == input_hash and name not in forced and name != "report":
            continue
        try:
            outputs = fn(ctx)
            ctx.state["steps"][name] = {"status": "done", "inputHash": input_hash, "outputHash": digest(outputs),
                                        "outputs": outputs, "at": now()}
        except Held as h:
            ctx.state["steps"][name] = {"status": "held", "inputHash": input_hash, "outputHash": digest(h.outputs),
                                        "outputs": h.outputs, "reason": h.reason, "at": now()}
            worst = max(worst, 2)
        except CaseError as e:
            ctx.state["steps"][name] = {"status": "failed", "inputHash": input_hash, "reason": str(e), "at": now(),
                                        "outputs": st.get("outputs", {})}
            failed = True
        ctx.save()
    return 1 if failed else worst


# ---------------------------------------------------------------- status / ledger / page

def status_lines(case_dir: Path) -> list[str]:
    case = read_json(case_dir / "case.json")
    sp = case_dir / "trial-loop.json"
    lines = [f"# {case.get('caseId')} — {case.get('title', '')}", f"  case: {case_dir}"]
    if not sp.is_file():
        return lines + ["  not run yet. Next: python scripts/model_trial_loop.py run " + str(case_dir)]
    state = read_json(sp)
    resume = None
    for name in STEP_NAMES:
        st = state["steps"].get(name)
        if not st:
            lines.append(f"  {name:<12} not run")
            resume = resume or name
            continue
        mark = st["status"]
        lines.append(f"  {name:<12} {mark:<8} {st.get('reason') or ''}".rstrip())
        if mark != "done" and resume is None:
            resume = name
    diag = state["steps"].get("diagnose", {}).get("outputs", {})
    verdict = diag.get("verdict", {})
    lines.append(f"  verdict: technical={verdict.get('technical')} adoption={verdict.get('adoption')}")
    for n in diag.get("next", []):
        lines.append(f"  next [{n['action']}] {n.get('subject', '')}/{n['factor']} ({n['owner']}): {n['what']}  metrics={n['metrics']} rounds={n['rounds']}")
    for p in diag.get("pendingPlans", []):
        lines.append(f"  plan {p['plan']} not tried ({p['state']}): {p['factors']} {p['candidates']}")
    for r in diag.get("reproducibility", []):
        lines.append(f"  reproducibility {r['trial']}: {r['result']} {r['metrics']}")
    waiting = [p for p in diag.get("pendingPlans", []) if p["state"] != "ready"]
    ready = [p["plan"] for p in diag.get("pendingPlans", []) if p["state"] == "ready"]
    if resume:
        lines.append(f"  resume: run (from step {resume})")
    elif ready or waiting:
        lines.append("  resume: steps done; next comparisons " + ", ".join(ready + [p["plan"] + " after " + p["state"] for p in waiting])
                     + " — add their trials to case.json and run")
    else:
        lines.append("  resume: all steps done; edit case.json and run again")
    return lines


def check_ledger(case_dir: Path, ledger_path: Path) -> tuple[list[str], int]:
    case = read_json(case_dir / "case.json")
    link = case["issue"].get("ledger") or {}
    data = read_json(ledger_path)
    out, code = [], 0
    rid = link.get("residual")
    if rid:
        rows = [r for r in data.get("residualBacklog", []) if r.get("id") == rid]
        if not rows:
            out.append(f"  residual {rid}: not in {ledger_path.name} on this checkout")
            code = 2
        else:
            area = rows[0].get("area", "")
            words = [w.lower() for w in case["issue"].get("keywords", []) + [case["issue"].get("package", "")]]
            text = canon(rows[0]).lower()
            hit = [w for w in words if w and w in text]
            out.append(f"  residual {rid}: area='{area}' matched={hit}")
            if not hit:
                out.append(f"  WARNING: {rid} on this checkout does not mention the case package or keywords; "
                           f"the id may belong to another branch ({link.get('branch')})")
                code = 2
    tid = link.get("workHubTarget")
    if tid:
        targets = [t for tr in (data.get("workHub") or {}).get("tracks", []) for t in tr.get("targets", [])]
        hit = [t for t in targets if t.get("id") == tid]
        if not hit:
            out.append(f"  workHub target {tid}: not in {ledger_path.name} on this checkout")
            code = 2
        else:
            hist = hit[0].get("history", [])
            refs = [h for h in hist if str(case_dir).replace("\\", "/").lower() in canon(h).replace("\\\\", "/").lower()
                    or case.get("caseId", "") in canon(h)]
            out.append(f"  workHub target {tid}: '{hit[0].get('title')}', history {len(hist)}, entries naming this case {len(refs)}")
    return out, code


def render_page(ctx: Ctx, summary: dict) -> str:
    e = html.escape
    case = ctx.case
    rows = []

    def table(head, body):
        return ("<table><tr>" + "".join(f"<th>{e(h)}</th>" for h in head) + "</tr>" +
                "".join("<tr>" + "".join(f"<td>{c}</td>" for c in r) + "</tr>" for r in body) + "</table>")

    issue = case["issue"]
    rows.append(f"<h1>{e(case.get('title', ''))}</h1><p class=m>{e(case.get('caseId', ''))} · 更新 {e(summary['updated'])}</p>")
    v = summary.get("verdict") or {}
    rows.append(f"<p><b>技術検証</b>: {e(str(v.get('technical')))} ／ <b>美術採択</b>: {e(str(v.get('adoption')))}（本人のみ）</p>")
    rows.append("<h2>課題と条件</h2>" + table(["項目", "内容"], [[e(k), e(canon(issue.get(k)) if isinstance(issue.get(k), (dict, list)) else str(issue.get(k)))]
                                                         for k in ("package", "baseline", "use", "look", "entry", "keep", "ledger")]))
    rows.append("<h2>工程</h2>" + table(["工程", "状態", "理由"], [[e(k), e(s["status"]), e(s.get("reason") or "")]
                                                         for k, s in summary["steps"].items()]))
    cov = summary.get("coverage") or {}
    rows.append(f"<h2>候補の充足: {'充足' if cov.get('sufficient') else '不足'}</h2>" + table(
        ["役割", "必要", "状態", "使える形態数", "数える候補", "数えない候補"],
        [[e(r["role"]), e(r.get("need") or ""), e(r["status"]), f"{r['distinctUsable']}/{r['required']}",
          e(", ".join(f"{x['id']}({x['acquisition']})" for x in r["fills"])),
          e("; ".join(f"{x['id']}: {x['reason']}" for x in r["rejected"]))] for r in cov.get("roles", [])]))
    cands = ctx.step_out("candidates").get("candidates", [])
    meas = ctx.step_out("preflight").get("measured", {})
    rows.append("<h2>候補</h2>" + table(
        ["ID", "役割", "形態", "描画", "派生", "取得", "許諾", "資料上の値", "実測"],
        [[e(c["id"]), e(", ".join(c["roles"])), e(c["morphology"]), e(c["renderMode"]),
          e(f"{c['variantOf']}:{c['variation']}" if c["variantOf"] else ""),
          e(c["acquisition"] + ("" if c["usable"] else " (比較不可)") +
            (f" 出所記録と sha256 不一致: {', '.join(Path(x).name for x in c['shaMismatch'])}" if c.get("shaMismatch") else "")),
          e(str(c.get("license"))), e(canon(c.get("declared") or {})),
          e("; ".join(f"{Path(f).name}: {m.get('dimensionsM')} m, {m.get('triangles')} tris, minZ {m.get('minZM')}"
                      for f, m in meas.get(c["id"], {}).items()))] for c in cands]))
    preds = case.get("predictions", [])
    rows.append("<h2>予測（比較前に記録）</h2>" + table(
        ["候補", "特徴", "条件", "予測", "外れの判定"],
        [[e(p["candidate"]), e(p["feature"]), e(p["condition"]), e(p["expected"]),
          e("; ".join(f"{f['metric']} {f.get('on', 'delta')} {f['op']} {f['value']}" for f in p["falsifiedIf"]))
          + (" <i>(結果の後に記録)</i>" if p.get("recordedAfterResult") else "")] for p in preds]))
    vt = []
    for x in summary.get("verdicts", []):
        mets = "; ".join(f"{k}: {r.get('before')}→{r.get('after')} (Δ{r.get('delta')})" for k, r in x.get("metrics", {}).items())
        pr = "; ".join(f"{p['feature']}={p['outcome']}{'' if p['counted'] else '(参考)'}" for p in x.get("predictions", []))
        vt.append([e(x["trial"]), e(x.get("candidate") or ""), e(x.get("version") or ""), e(x["source"]),
                   e(x["technical"]), e(x["result"]), e(mets), e(pr), e(" / ".join(x.get("notes", [])))])
    rows.append("<h2>試行</h2>" + table(["試行", "候補", "版", "証跡", "技術状態", "判定", "指標（前→後）", "予測", "注記"], vt))
    rows.append("<h2>次の操作</h2>" + table(["対象", "要因", "操作", "担当", "内容", "対象指標", "巡"],
                                         [[e(n.get("subject", "")), e(n["factor"]), e(n["action"]), e(n["owner"]), e(n["what"]), e(", ".join(n["metrics"])), str(n["rounds"])]
                                          for n in summary.get("next", [])]))
    diag = ctx.step_out("diagnose")
    rows.append("<h2>未実施の比較</h2>" + table(["計画", "要因", "候補", "状態"], [[e(p["plan"]), e(", ".join(p["factors"])),
                e(", ".join(str(x) for x in p["candidates"])), e(p["state"])] for p in diag.get("pendingPlans", [])]))
    rows.append("<h2>再現性</h2>" + table(["試行", "判定", "値"], [[e(r["trial"]), e(r["result"]), e(canon(r["metrics"]))]
                                                         for r in diag.get("reproducibility", [])]))
    imgs = []
    for t in case.get("trials", []):
        for side in ("before", "after"):
            for key, rel in (t.get("evidence", {}).get(side) or {}).items():
                p = resolve(ctx.dir, rel)
                if p.suffix.lower() in (".png", ".jpg", ".jpeg") and p.is_file():
                    imgs.append(f"<figure><a href='file:///{e(p.as_posix())}'><img src='file:///{e(p.as_posix())}'></a>"
                                f"<figcaption>{e(t['id'])} {side}.{e(key)}</figcaption></figure>")
    rows.append("<h2>証跡</h2><div class=g>" + "".join(imgs) + "</div>")
    css = ("body{font-family:'Segoe UI','Yu Gothic UI',sans-serif;margin:24px;background:#15191c;color:#e6e9ea}"
           "table{border-collapse:collapse;margin:8px 0 20px;font-size:13px}td,th{border:1px solid #39424a;padding:4px 8px;"
           "vertical-align:top;max-width:420px;overflow-wrap:anywhere}th{background:#222a30}.m{color:#9aa}.g{display:flex;flex-wrap:wrap;gap:8px}"
           "figure{margin:0;width:320px}img{width:320px}figcaption{font-size:12px;color:#9aa}")
    return f"<!doctype html><meta charset=utf-8><title>{e(case.get('title', ''))}</title><style>{css}</style>" + "".join(rows)


# ---------------------------------------------------------------- self test

def selftest() -> int:
    try:
        import numpy as np
        from PIL import Image
    except ImportError as exc:  # exit 2 = cannot run, as check-foundation.ps1 reads it
        print(f"cannot run the self-test: {exc} (pip install numpy pillow)")
        return 2
    tmp = Path(tempfile.mkdtemp(prefix="model-trial-selftest-"))
    ok = True

    def check(cond, label):
        nonlocal ok
        print(("PASS " if cond else "FAIL ") + label)
        ok &= bool(cond)

    try:
        def img(name, top, bottom):
            a = np.zeros((40, 40, 3), np.uint8)
            a[:20] = top
            a[20:] = bottom
            Image.fromarray(a).save(tmp / name)
        img("base.png", (40, 120, 40), (90, 90, 60))
        img("leaf.png", (40, 140, 40), (90, 90, 60))      # top changes, bottom band unchanged
        (tmp / "model.fbx").write_bytes(b"fake-model")
        (tmp / "copy.fbx").write_bytes(b"fake-model")
        case = json.loads(json.dumps(TEMPLATE))
        case.update({
            "caseId": "selftest", "title": "selftest",
            "views": [{"id": "near", "distanceM": 2}, {"id": "far", "distanceM": 10}],
            "factors": [{"id": "shape", "hypothesis": "h", "isolation": "swap model"},
                        {"id": "placement", "hypothesis": "h", "isolation": "move plants"}],
            "metrics": [
                {"id": "top", "type": "region_stats", "image": "shot", "rect": [0, 0, 1, 0.5], "stat": "green_excess",
                 "goal": {"on": "delta", "op": ">=", "value": 60}, "noise": 1, "explains": ["shape"], "views": ["near"]},
                {"id": "bottom", "type": "region_stats", "image": "shot", "rect": [0, 0.5, 1, 1], "stat": "green_excess",
                 "goal": {"on": "delta", "op": ">=", "value": 5}, "noise": 1, "explains": ["shape", "placement"], "views": ["far"]}],
            "roles": [{"id": "groundcover", "need": "low mat", "morphologies": ["mat"], "minDistinct": 1}],
            "issue": {**TEMPLATE["issue"], "baseline": {"version": "v0", "candidate": "base"}, "keywords": ["zz-no-hit-zz"]},
            "candidates": [
                {"id": "base", "roles": ["groundcover"], "morphology": "tuft", "renderMode": "blades",
                 "source": {"url": "local"}, "acquisition": {"state": "local", "files": ["model.fbx"]}},
                {"id": "dense", "roles": ["groundcover"], "morphology": "tuft", "renderMode": "blades", "variantOf": "base",
                 "variation": "leafCount", "source": {"url": "local"}, "acquisition": {"state": "local", "files": ["model.fbx"]}},
                {"id": "web", "roles": ["groundcover"], "morphology": "mat", "renderMode": "cards",
                 "source": {"url": "https://example.org/a"}, "acquisition": {"state": "unreachable", "files": []}}],
            "predictions": [{"candidate": "dense", "feature": "leaf count", "condition": "near", "expected": "top greener",
                             "falsifiedIf": [{"metric": "top", "on": "delta", "op": "<", "value": 5}]}],
            "plans": [{"id": "P1", "baseline": "base", "change": {"factor": "shape", "candidate": "dense"},
                       "fixed": ["camera"], "metrics": ["top", "bottom"]},
                      {"id": "P2", "baseline": "base", "change": {"factor": "shape", "candidate": "web"},
                       "fixed": ["camera"], "metrics": ["top"]}],
            "trials": [
                {"id": "T1", "plan": "P1", "version": "v1", "candidate": "dense", "source": "replayed",
                 "evidence": {"before": {"shot": "base.png"}, "after": {"shot": "leaf.png"}}},
                {"id": "T2", "plan": "P1", "version": "v1", "candidate": "dense", "source": "measured",
                 "evidence": {"before": {"shot": "base.png"}, "after": {"shot": "leaf.png"}}},
                {"id": "T3", "plan": "P2", "version": "v1", "candidate": "web", "source": "measured",
                 "evidence": {"before": {"shot": "base.png"}, "after": {"shot": "missing.png"}}}],
        })
        write_json(tmp / "case.json", case)
        args = argparse.Namespace(blender=str(tmp / "no-blender.exe"), render=False)
        code = run_steps(Ctx(tmp, args))
        st = read_json(tmp / "trial-loop.json")
        check(code == 2 and st["steps"]["preflight"]["status"] == "held", "missing Blender holds preflight only")
        check(st["steps"]["coverage"]["status"] == "done", "coverage runs although preflight is held")
        cov = st["steps"]["coverage"]["outputs"]
        check(not cov["sufficient"] and cov["roles"][0]["status"] == "only_unusable",
              "leaf-count variant does not fill a role; unreachable candidate does not count")
        v = {x["trial"]: x for x in st["steps"]["judge"]["outputs"]["verdicts"]}
        check(v["T1"]["result"] == "fail" and v["T1"]["technical"] == "confirmed", "partial improvement is a fail, not a pass")
        check(v["T2"]["technical"] == "blocked", "same candidate/version/conditions without retryReason is refused")
        check(v["T3"]["technical"] == "blocked" and v["T3"]["result"] == "not_counted", "unreachable candidate is never a success")
        nxt = {n["factor"]: n for n in st["steps"]["diagnose"]["outputs"]["next"]}
        check("placement" in nxt and nxt["placement"]["metrics"] == ["bottom"], "unmoved metric branches to the remaining factor")
        check(nxt.get("shape", {}).get("action") == "procure", "shape branch asks for procurement while roles are missing")
        ev_before = len(st["evidence"])
        hashes = {k: s["inputHash"] for k, s in st["steps"].items()}
        run_steps(Ctx(tmp, args))
        st2 = read_json(tmp / "trial-loop.json")
        check(len(st2["evidence"]) == ev_before, "rerun registers no duplicate evidence")
        check(all(st2["steps"][k]["at"] == st["steps"][k]["at"] for k in ("frame", "candidates", "measure")),
              "rerun reuses finished steps")
        case["trials"][1]["retryReason"] = "reproducibility"
        write_json(tmp / "case.json", case)
        run_steps(Ctx(tmp, args))
        st3 = read_json(tmp / "trial-loop.json")
        v3 = {x["trial"]: x for x in st3["steps"]["judge"]["outputs"]["verdicts"]}
        check(v3["T2"]["technical"] == "confirmed", "retry with a reason is accepted")
        check(st3["steps"]["frame"]["at"] == st["steps"]["frame"]["at"], "changing trials leaves earlier steps untouched")
        check(st3["steps"]["measure"]["inputHash"] != hashes["measure"], "changing trials re-runs measure")
        # interruption: a failed step keeps earlier results and the next run resumes there
        bad = json.loads(json.dumps(case))
        bad["plans"][0]["change"]["factor"] = "nonsense"
        write_json(tmp / "case.json", bad)
        code = run_steps(Ctx(tmp, args))
        st4 = read_json(tmp / "trial-loop.json")
        check(code == 1 and st4["steps"]["plans"]["status"] == "failed" and st4["steps"]["measure"]["status"] == "blocked",
              "a failed step blocks only its dependants")
        check(st4["steps"]["coverage"]["status"] == "done", "independent steps keep their results")
        write_json(tmp / "case.json", case)
        run_steps(Ctx(tmp, args))
        st5 = read_json(tmp / "trial-loop.json")
        check(st5["steps"]["plans"]["status"] == "done" and st5["steps"]["judge"]["status"] == "done", "fixing the input resumes")
        # prediction edited after a result is excluded from matching
        case["predictions"][0]["expected"] = "edited later"
        write_json(tmp / "case.json", case)
        run_steps(Ctx(tmp, args))
        st6 = read_json(tmp / "trial-loop.json")
        check("dense" in st6["steps"]["predictions"]["outputs"]["postHoc"], "prediction edited after the result is post hoc")
        # duplicate file content is reported
        case["candidates"].append({"id": "copy", "roles": ["groundcover"], "morphology": "mat", "renderMode": "cards",
                                   "source": {"url": "local2"}, "acquisition": {"state": "local", "files": ["copy.fbx"]}})
        write_json(tmp / "case.json", case)
        run_steps(Ctx(tmp, args))
        st7 = read_json(tmp / "trial-loop.json")
        dup = st7["steps"]["candidates"]["outputs"]["duplicates"]
        check(any(d["id"] == "copy" for d in dup), "same file content is flagged as a duplicate candidate")
    finally:
        shutil.rmtree(tmp, ignore_errors=True)
    print("selftest " + ("passed" if ok else "FAILED"))
    return 0 if ok else 1


# ---------------------------------------------------------------- CLI

def main() -> int:
    for stream in (sys.stdout, sys.stderr):
        try:
            stream.reconfigure(encoding="utf-8")
        except (AttributeError, ValueError):
            pass
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    sub = ap.add_subparsers(dest="cmd", required=True)
    sub.add_parser("guide")
    sub.add_parser("selftest")
    p = sub.add_parser("init")
    p.add_argument("case_dir", type=Path)
    p = sub.add_parser("run")
    p.add_argument("case_dir", type=Path)
    p.add_argument("--only", choices=STEP_NAMES)
    p.add_argument("--force", choices=STEP_NAMES)
    p.add_argument("--blender", default=str(DEFAULT_BLENDER))
    p.add_argument("--render", action="store_true", help="preflight also renders the contact sheet")
    p = sub.add_parser("status")
    p.add_argument("case_dir", type=Path, nargs="?")
    p.add_argument("--all", action="store_true")
    p = sub.add_parser("ledger")
    p.add_argument("case_dir", type=Path)
    p.add_argument("--ledger", type=Path, default=REPO / "docs/02_design/environment-readiness.json")
    a = ap.parse_args()
    try:
        if a.cmd == "guide":
            print(GUIDE.strip())
            return 0
        if a.cmd == "selftest":
            return selftest()
        if a.cmd == "init":
            target = a.case_dir / "case.json"
            if target.exists():
                raise CaseError(f"{target} exists; edit it instead")
            write_json(target, TEMPLATE)
            print(f"wrote {target}")
            return 0
        if a.cmd == "run":
            code = run_steps(Ctx(a.case_dir, a), a.only, a.force)
            print("\n".join(status_lines(a.case_dir)))
            return code
        if a.cmd == "status":
            dirs = sorted(p.parent for p in CASES_ROOT.glob("*/case.json")) if a.all else [a.case_dir]
            if not dirs or dirs == [None]:
                raise CaseError("give a case_dir or --all")
            for d in dirs:
                print("\n".join(status_lines(d)))
            return 0
        if a.cmd == "ledger":
            lines, code = check_ledger(a.case_dir, a.ledger)
            print("\n".join(lines))
            return code
    except CaseError as e:
        print(f"error: {e}", file=sys.stderr)
        return 1
    return 1


if __name__ == "__main__":
    sys.exit(main())
