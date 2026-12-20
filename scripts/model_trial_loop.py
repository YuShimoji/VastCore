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

Exit codes of run: 0 = all steps done and the technical goal established, 3 = all steps done but the technical
problem is still open (before 2026-12-07 this was 0), 2 = a step is held or blocked (see status), 1 = input error
or a failed step. status, ledger and guide only display; selftest returns 0 / 1, or 2 without numpy / Pillow.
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
# "diagnostic" views (straight-down shots, offline renders) explain causes; they never replace the art check from
# the normal play view, which only "acceptance" views and the person can give
VIEW_USES = ("acceptance", "diagnostic")
MODEL_EXTS = (".fbx", ".glb", ".gltf", ".obj", ".blend")
INVENTORY_SOURCES = ("model-source.json", "texture-source.json")

GUIDE = """
モデル試行ループ（model_trial_loop.py）の手順

1. 課題を比較可能な条件にする（case.json の issue / views / factors / metrics）
   issue: package（対象パッケージ）, baseline（基準版: commit・候補ID）, use（用途）, look（改善したい見え方）,
          entry（通常入口）, keep（維持する品質・性能条件）, keywords（在庫検索語）, ledger（RES / workHubTarget）。
   views: 代表距離・視角の一覧（id, distanceM, pitchDeg, note, use）。対象ごとに決める。
          use は acceptance（通常プレイ視点の検収用）か diagnostic（真上・オフライン描画など原因診断用）。
          diagnostic だけの試行には「美術検収・実機性能検収の代わりにならない」と注記が付く。
   evidenceRoles: 証跡の種類ごとの目的（id, purpose, diagnoses[要因], notFor）。俯瞰・地表のみ・配置固定・
          固定LOD・通常視点などが何を切り分け、何の代わりにならないかを書く（任意）。
   factors: 説明候補（shape / material / placement / lod / connection のうち使うもの）。
            各要因に hypothesis（何がその見え方を生むか）と isolation（その要因だけを変える対照の作り方）を書く。
            fixedUpstream: true の要因（別工程の生成器・部品で作るもの）は、効果が出た時点で upstreamSpec を担当へ返す。
   metrics: 評価指標。type は region_stats / profile_step / pixel_diff / mask_area / csv_value / json_value。
            goal（合格線）, noise（動かなかったとみなす幅）, explains（説明しうる要因）を持つ。
            noiseBasis{plan: id} または {plans: [id...]}（再現性 plan）で noise の根拠となる再撮影を結ぶ（無ければ declared）。
            mask_area の measure は binary（閾値で 0/1）と alpha_weighted（alpha/255 の合計、軟 IoU）。
            定義が違えば値も違うので別の指標にする。参照は before 側だけから読み、同一内容・寸法違い・空のマスクは
            エラー（合格にしない）。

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
     の組が基準版と異なる候補で満たす。variation が leafCount / color / lod の派生、重複候補、すでに数えた
     候補と同じモデルファイル（ラベルだけ違う）は数えない。状態は filled（preflight で実ファイル検証済みの形態で
     足りる）/ filled_unverified（未検証を含めれば足りる）/ only_unusable / missing。充足は filled だけ。
     候補ごとに 取得 / 実ファイル検証 / 試験可能 / 美術採択（adoption、本人のみ）を別々に表示する。

3. 見え方を予測し、比較を設計する（predictions / plans）
   predictions: 候補ごとに feature（どの特徴が）, condition（どの条件で）, expected（どう見え）,
     falsifiedIf[]（何を観測したら外れか: metric, on=delta|after|ratio, op, value）。
     比較の結果より前に記録する。結果の後に書き換えた予測は post_hoc として一致判定から外す。
   plans: id, subject, baseline, change{factor, candidate}, fixed[], match{}, metrics[], views[], kind。
     1つの要因だけを変える。kind=reproducibility は同じ版の再撮影（巡に数えない）。
     複数要因の組合せ（change が配列）は、同じ subject・baseline・fixed の単独比較で各要因が確定してから判定する。
     比較条件のうち、候補の一致・視点の存在・match{} と trial.conditions の一致・前後画像の寸法は機械で確認する。
     fixed[] の記述（カメラ・配置・照明など）は記述のみで未検証として表示する。

4. 実行し、結果から次の試行を決める（trials / measure / judge / diagnose）
   trials: id, plan, version, candidate, conditions{}, source（replayed=保存済み証跡の再生 / measured=今回の実測）,
     repeats[{key: path}, ...]（再現性 plan のみ。同じ版・同じ条件の撮影を2回以上。各指標の値の幅 spread が
     その指標の noise 以下なら、その指標の noise は実測で裏付けられる。同じ内容のファイルは繰り返しと認めない）,
     capturePath（player / editor など。plan か trial に書く。noise は同じ経路の繰り返しだけを根拠にする）,
     remeasureOf（同じ候補・版の変更を別の撮影経路で測り直した試行。巡に数えない）,
     evidence{before{key: path}, after{key: path}}, retryReason（同じ候補・版・条件の再試行のみ:
     reproducibility / missing_evidence）。
   judge の技術状態: confirmed（証跡と指標が揃い判定できた）, estimated（一部の指標のみ）,
     unverified（証跡不足・条件不一致・画像だけ）, blocked（取得不可の候補・重複試行）。計測エラーが1つでも
     あれば confirmed にしない。confirmed 以外は合格にしない。
   diagnose: 合格線に届かない指標ごとに、要因の証拠を 効果あり / 効果未検出 / 判定不能（再現性試験が不合格）/
     原因から除外 に分ける。除外は再現性が測れていて、別々の候補 ruleOutMinCandidates（既定2）件以上で効果が
     出なかったときだけ。1件の小さい差は別の試行で出た効果を打ち消さない。除外されない要因の isolation を次の
     比較にする。判定不能があれば、まず撮影条件を固定した再現性の取り直し（stabilize）を次手に出す。
     同じ要因の試行が roundCap（既定2）に達したら、その場の微調整を止め upstream（不足部品仕様・担当工程）へ返す。
     形態の候補が不足する（coverage insufficient）ときは、shape の次手を調達・部品仕様の確定にする。

5. 中断と再開
   各工程は入力のハッシュを持ち、入力が変わった工程とその後だけを再計算する。失敗・保留した工程は理由を残し、
   依存しない工程は続ける。status が再開地点と次の操作を表示する。ledger は RES / Work Hub の参照先を照合する。
   入力の内容（画像・CSV・JSON・FBX・出所記録）もハッシュに入るので、同じパスの上書き・削除でも必要な工程だけが
   やり直される。preflight のキャッシュは モデルの内容・preflight の版・Blender ごとに分ける。
   verdict は execution（工程の実行）・technical（established / in_progress / not_started）・adoption（本人のみ）
   の3つ。in_progress は未解決であり成功ではない。run の終了コードは 0=成立, 3=工程完了だが未解決, 2=保留, 1=失敗。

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


_SHA_MEMO: dict = {}


def file_sha(path: Path) -> str:
    """Content hash. Memoised for one process by (path, size, mtime), so a step and its input check share the work."""
    st = path.stat()
    memo_key = (str(path), st.st_size, st.st_mtime_ns)
    if memo_key in _SHA_MEMO:
        return _SHA_MEMO[memo_key]
    h = hashlib.sha256()
    with open(path, "rb") as f:
        for block in iter(lambda: f.read(1 << 20), b""):
            h.update(block)
    _SHA_MEMO[memo_key] = h.hexdigest()
    return _SHA_MEMO[memo_key]


def file_fp(path: Path) -> str:
    """Fingerprint of an input file for step input hashes: its content hash, or "missing"."""
    return file_sha(path) if path.is_file() else "missing"


def source_record_fp(case_dir: Path, ref: str) -> str:
    if ref.startswith("git:"):
        _, rev, rel = ref.split(":", 2)
        proc = subprocess.run(["git", "-C", str(REPO), "rev-parse", f"{rev}:{rel}"], capture_output=True, text=True)
        return "git-blob:" + proc.stdout.strip() if proc.returncode == 0 else "unreadable"
    return file_fp(resolve(case_dir, ref))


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


def metric_pixel_diff(a: Path, b: Path, threshold: int = 8, rect=None):
    """Share of pixels that differ by more than threshold; rect limits it to one region (e.g. the grass, not the
    animated water)."""
    import numpy as np
    x, y = _load_rgb(a), _load_rgb(b)
    if x.shape != y.shape:
        raise CaseError(f"pixel_diff size mismatch: {a} {x.shape} vs {b} {y.shape}")
    if rect:
        x, y = _rect(x, rect), _rect(y, rect)
    peak = np.abs(x - y).max(axis=2)
    return float((peak > threshold).mean())


MASK_MEASURES = ("binary", "alpha_weighted")


def metric_mask_area(spec, img: Path, reference: Path | None):
    """Projected area of a cut-out render, and its ratio and overlap against a reference (the baseline render).

    measure "binary": pixels above alphaCut (or away from a background colour) count 1; iou is the set overlap.
    measure "alpha_weighted": coverage is alpha/255 per pixel, the definition of stage9-tree-lod/compare-assets.py
    (alpha_area_px, area_over_lod0); iou is the soft overlap sum(min)/sum(max). The two give different numbers
    for the same image pair and are separate metrics. An empty mask, a size mismatch or a reference that is the
    image itself raise, so they can never pass a goal."""
    import numpy as np
    from PIL import Image
    measure = spec.get("measure", "binary")
    if measure not in MASK_MEASURES:
        raise CaseError(f"mask_area measure must be one of {MASK_MEASURES}")

    def cover(path):
        with Image.open(path) as im:
            if spec.get("background", "alpha") == "alpha":
                alpha = np.asarray(im.convert("RGBA"), dtype=np.float64)[..., 3]
                if measure == "alpha_weighted":
                    return alpha / 255.0
                return (alpha > int(spec.get("alphaCut", 8))).astype(np.float64)
            if measure == "alpha_weighted":
                raise CaseError("alpha_weighted needs background 'alpha'")
            bg = np.array(spec["background"], dtype=np.float64)
            arr = np.asarray(im.convert("RGB"), dtype=np.float64)
            return (np.abs(arr - bg).max(axis=2) > float(spec.get("tolerance", 10))).astype(np.float64)

    m = cover(img)
    if m.sum() <= 0:
        raise CaseError(f"empty mask: {img}")
    out = {"value": round(float(m.sum()), 2)}
    if reference is not None:
        if file_sha(reference) == file_sha(img):
            raise CaseError(f"self-reference: {img} is compared with identical content {reference}")
        r = cover(reference)
        if r.shape != m.shape:
            raise CaseError(f"mask size mismatch: {img} {m.shape} vs reference {reference} {r.shape}")
        if r.sum() <= 0:
            raise CaseError(f"empty reference mask: {reference}")
        out["ratio"] = round(float(m.sum()) / float(r.sum()), 4)
        out["iou"] = round(float(np.minimum(m, r).sum()) / float(np.maximum(m, r).sum()), 4)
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


def compute_metric(spec, side: dict, case_dir: Path, reference_side: dict | None, conditions: dict | None = None,
                   side_name: str = "after"):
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
        return {"value": round(metric_pixel_diff(ev(spec["image"]), ev(spec["against"]), int(spec.get("threshold", 8)),
                                                 spec.get("rect")), 6)}
    if kind == "mask_area":
        ref = None
        if spec.get("reference"):
            # the reference is read from the before side (the baseline) only, never from the side under test:
            # falling back to the tested side once compared an image with itself and reported ratio 1.0
            if not reference_side or spec["reference"] not in reference_side:
                raise CaseError(f"reference '{spec['reference']}' missing on the before side")
            ref = resolve(case_dir, reference_side[spec["reference"]])
            if not ref.is_file():
                raise CaseError(f"reference file missing: {ref}")
        img = ev(spec["image"])
        if side_name == "before" and ref is not None and ref.resolve() == img.resolve():
            return metric_mask_area(spec, img, None) | {"ratio": 1.0, "iou": 1.0}  # the baseline against itself
        return metric_mask_area(spec, img, ref)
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
    for v in c.get("views", []):
        if v.get("use", "acceptance") not in VIEW_USES:
            raise CaseError(f"view {v['id']} use must be one of {VIEW_USES}")
    for r in c.get("evidenceRoles", []):
        for key in ("id", "purpose", "diagnoses"):
            if not r.get(key):
                raise CaseError(f"evidenceRoles {r.get('id')} is missing {key}")
        if set(r["diagnoses"]) - set(factors) - {"acceptance"}:
            raise CaseError(f"evidenceRoles {r['id']} names undeclared factors {set(r['diagnoses']) - set(factors)}")
    for m in metrics:
        for key in ("id", "type", "goal", "explains"):
            if key not in m:
                raise CaseError(f"metric {m.get('id')} is missing {key}")
        nb = m.get("noiseBasis") or {}
        if set(nb.get("plans") or ([nb["plan"]] if nb.get("plan") else [])) - {p["id"] for p in c.get("plans", [])}:
            raise CaseError(f"metric {m['id']} noiseBasis names an unknown plan")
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


PREFLIGHT_EXTS = (".fbx", ".glb", ".gltf", ".obj")
PREFLIGHT_TOOL = REPO / "scripts/env_asset_kit_preflight.py"


def preflight_tool_fp(blender: Path) -> str:
    """What a preflight measurement depends on besides the model: the preflight script (its Blender worker is
    embedded in it) and the Blender executable. A change to either measures the models again."""
    exe = f"{blender}|{blender.stat().st_size}|{blender.stat().st_mtime_ns}" if blender.is_file() else f"{blender}|missing"
    return digest([file_fp(PREFLIGHT_TOOL), exe])


def preflight_key(sha: str, tool_fp: str) -> str:
    return f"{sha}|{tool_fp}"


def step_preflight(ctx: Ctx):
    """Measure the candidate models with the Track A preflight (Blender). Cached per file content and tool."""
    table = ctx.step_out("candidates").get("candidates", [])
    blender = Path(getattr(ctx.args, "blender", None) or DEFAULT_BLENDER)
    tool_fp = preflight_tool_fp(blender)
    for old in [k for k in ctx.state["preflightCache"] if "|" not in k]:
        del ctx.state["preflightCache"][old]  # schema 1 keys had no tool fingerprint
    todo, results = [], {}
    for c in table:
        for f, sha in c["files"].items():
            if Path(f).suffix.lower() not in PREFLIGHT_EXTS:
                continue
            cached = ctx.state["preflightCache"].get(preflight_key(sha, tool_fp))
            if cached:
                results.setdefault(c["id"], {})[f] = cached
            else:
                todo.append((c["id"], f, sha))
    held = None
    if todo:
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
                                "warnings": item.get("warnings", []), "measuredAt": now(), "sha256": sha,
                                "tool": tool_fp}
                    ctx.state["preflightCache"][preflight_key(sha, tool_fp)] = measured
                    results.setdefault(cid, {})[f] = measured
    outputs = {"measured": results,
               "pending": [f for _, f, s in todo if preflight_key(s, tool_fp) not in ctx.state["preflightCache"]]}
    if held:
        raise Held(held, outputs)
    return outputs


def candidate_tiers(case: dict, cand: dict, preflight: dict) -> dict:
    """Separate stages of a candidate, so none is read as another:
    acquired (files on disk as declared), fileVerified (sha matches the record and the preflight measured every model
    file without issues; "not_applicable" when it has no model file the preflight reads), testable (both), and
    adoption (the art decision, only ever set by the person)."""
    models = [f for f in cand["files"] if Path(f).suffix.lower() in PREFLIGHT_EXTS]
    measured = preflight.get(cand["id"], {})
    if not cand["usable"]:
        verified = False
    elif not models:
        verified = "not_applicable"
    else:
        verified = all(f in measured and not measured[f].get("issues") for f in models)
    src = next((x for x in case.get("candidates", []) if x["id"] == cand["id"]), {})
    return {"acquired": cand["acquisition"] in USABLE_ACQUISITION and not cand["missing"],
            "fileVerified": verified, "testable": cand["usable"] and verified is True,
            "adoption": src.get("adoption", "not_requested")}


def step_coverage(ctx: Ctx):
    table = {x["id"]: x for x in ctx.step_out("candidates").get("candidates", [])}
    dupes = {d["id"]: d for d in ctx.step_out("candidates").get("duplicates", [])}
    preflight = ctx.step_out("preflight").get("measured", {})
    tiers = {cid: candidate_tiers(ctx.case, x, preflight) for cid, x in table.items()}
    result = coverage_of(ctx.case, table, tiers=tiers, dupes=dupes)
    result["tiers"] = tiers
    sets = {}
    for name, ids in (ctx.case.get("coverageSets") or {}).items():
        unknown = set(ids) - set(table)
        if unknown:
            raise CaseError(f"coverageSets.{name} names unknown candidates {sorted(unknown)}")
        sub = coverage_of(ctx.case, {k: v for k, v in table.items() if k in ids}, table, tiers=tiers, dupes=dupes)
        sets[name] = {"candidates": ids, "sufficient": sub["sufficient"],
                      "roles": [{k: r[k] for k in ("role", "status", "distinctUsable", "distinctVerified", "required", "rejected")}
                                for r in sub["roles"]]}
    if sets:
        result["sets"] = sets
    return result


def coverage_of(c: dict, table: dict, full: dict | None = None, tiers: dict | None = None,
                dupes: dict | None = None) -> dict:
    """A role is filled by distinct (morphology, render mode) pairs of usable candidates.

    Not counted: leaf-count / colour / LOD variants, the baseline's own pair, candidates flagged as duplicates, and a
    candidate whose model file content is already counted (same model with only its labels changed).
    status: filled (enough pairs whose files the preflight verified), filled_unverified (enough only when the
    unverified ones count), only_unusable, missing. Only "filled" makes the set sufficient."""
    full = full or table
    tiers = tiers or {}
    dupes = dupes or {}
    base_id = c["issue"]["baseline"].get("candidate")
    base = full.get(base_id)

    def model_shas(x):
        return {s for f, s in x["files"].items() if Path(f).suffix.lower() in MODEL_EXTS}

    trivial = set(c.get("trivialVariations", TRIVIAL_VARIATIONS))
    roles_out, sufficient = [], True
    for role in c.get("roles", []):
        fills, rejected = [], []
        pairs, verified_pairs = set(), set()
        counted_shas = {s: base_id for s in model_shas(base)} if base else {}
        for cand in table.values():
            if role["id"] not in cand["roles"]:
                continue
            reason = None
            shared = [counted_shas[s] for s in model_shas(cand) if s in counted_shas and counted_shas[s] != cand["id"]]
            if cand["variantOf"] and cand.get("variation") in trivial:
                reason = f"{cand['variation']} variant of {cand['variantOf']}"
            elif cand["id"] in dupes:
                reason = f"duplicate of {dupes[cand['id']]['duplicateOf']} ({dupes[cand['id']]['reason']})"
            elif shared:
                reason = f"same model file as {shared[0]}; only its labels differ"
            elif base and (cand["morphology"], cand["renderMode"]) == (base["morphology"], base["renderMode"]) \
                    and cand["id"] != base_id:
                reason = "same morphology and render mode as the baseline"
            elif role.get("morphologies") and cand["morphology"] not in role["morphologies"]:
                reason = f"morphology {cand['morphology']} is not one of {role['morphologies']}"
            if reason:
                rejected.append({"id": cand["id"], "reason": reason})
                continue
            t = tiers.get(cand["id"], {})
            fills.append({"id": cand["id"], "usable": cand["usable"], "acquisition": cand["acquisition"],
                          "fileVerified": t.get("fileVerified")})
            if cand["usable"]:
                for s in model_shas(cand):
                    counted_shas.setdefault(s, cand["id"])
                pairs.add((cand["morphology"], cand["renderMode"]))
                if t.get("fileVerified") is True:
                    verified_pairs.add((cand["morphology"], cand["renderMode"]))
        need = int(role.get("minDistinct", 1))
        if len(verified_pairs) >= need:
            status = "filled"
        elif len(pairs) >= need:
            status = "filled_unverified"
        else:
            status = "only_unusable" if fills else "missing"
        sufficient &= status == "filled"
        roles_out.append({"role": role["id"], "need": role.get("need"), "status": status,
                          "distinctUsable": len(pairs), "distinctVerified": len(verified_pairs), "required": need,
                          "fills": fills, "rejected": rejected})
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
        repeats = t.get("repeats") or []
        if repeats and plan.get("kind") != "reproducibility":
            raise CaseError(f"trial {t['id']}: repeats belong to a reproducibility plan")
        if repeats and len(repeats) < 2:
            raise CaseError(f"trial {t['id']}: repeats needs at least two captures")
        files, missing = {}, []
        sides = [(side, ev.get(side) or {}) for side in ("before", "after")] + \
                [(f"repeat{i + 1}", r) for i, r in enumerate(repeats)]
        for side, side_ev in sides:
            for key, rel in side_ev.items():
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
        if repeats:
            # several captures of one version under one condition: each metric's spread is its measured noise
            seen_content = {}
            for f_key, sha in files.items():
                key_name = f_key.split(".", 1)[1]
                if (key_name, sha) in seen_content:
                    errors.append(f"{key_name}: {f_key} has the same content as {seen_content[(key_name, sha)]}; "
                                  "a copied file is not a repeat capture")
                seen_content.setdefault((key_name, sha), f_key)
            for mid in plan.get("metrics", []):
                vals = []
                for i, r in enumerate(repeats):
                    try:
                        vals.append(compute_metric(metric_specs[mid], r, ctx.dir, None, t.get("conditions"))["value"])
                    except (CaseError, OSError, KeyError, ValueError) as e:
                        errors.append(f"{mid}/repeat{i + 1}: {e}")
                if len(vals) == len(repeats):
                    results[mid] = {"values": vals, "spread": round(max(vals) - min(vals), 6),
                                    "after": round(max(vals) - min(vals), 6)}
        # the same content on both sides of a comparison means nothing was compared
        if plan.get("kind", "comparison") == "comparison":
            for k, sha in files.items():
                if k.startswith("before.") and files.get("after." + k[7:]) == sha:
                    errors.append(f"{k[7:]}: before and after are the same file content")
        for mid in ([] if repeats else plan.get("metrics", [])):
            spec = metric_specs[mid]
            row = {}
            for side in ("before", "after"):
                side_ev = ev.get(side) or {}
                if not side_ev or (side == "before" and spec.get("image") not in side_ev):
                    continue
                try:
                    row[side] = compute_metric(spec, side_ev, ctx.dir, ev.get("before"), t.get("conditions"), side)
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
                    for extra in ("ratio", "iou"):
                        if extra in row["before"] and extra in r:
                            r["before_" + extra] = row["before"][extra]
                results[mid] = r
        complete = not missing and not errors
        # an incomplete entry carries no time stamp, so re-checking an unchanged gap changes nothing downstream
        entry = {"metrics": results, "errors": errors, "missing": missing, "files": files,
                 "measuredAt": now() if complete else None}
        if complete:
            cache[key] = entry
        out[t["id"]] = entry
        side_map = dict(sides)
        for f_key, sha in files.items():
            reg = ctx.state["evidence"].setdefault(sha, {"paths": [], "firstSeen": now(), "kind": "trial-evidence"})
            reg.setdefault("trials", [])
            path = side_map[f_key.split(".", 1)[0]][f_key.split(".", 1)[1]]
            if path not in reg["paths"]:
                reg["paths"].append(path)
            if t["id"] not in reg["trials"]:
                reg["trials"].append(t["id"])
        if entry["measuredAt"] or results:
            trials_state.setdefault(t["id"], {})["measuredAt"] = entry["measuredAt"] or "partial"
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
    # factors measured alone, per comparison frame (subject, baseline, fixed conditions): a combination may only
    # build on single-factor results of the same frame, never on another species, baseline or condition set
    single_confirmed: dict = {}
    default_subject = c["issue"]["package"]

    def frame_of(plan):
        return digest([plan.get("subject", default_subject), plan.get("baseline"), plan.get("fixed")])
    # singles before combinations; otherwise the order of case.json, so the first registered trial is the original
    ordered = [t for _, t in sorted(enumerate(c.get("trials", [])),
                                    key=lambda it: (isinstance(plans[it[1]["plan"]]["change"], list), it[0]))]
    for t in ordered:
        plan = plans[t["plan"]]
        changes = plan["change"] if isinstance(plan["change"], list) else [plan["change"]]
        m = measured.get(t["id"], {})
        res = m.get("metrics", {})
        v = {"trial": t["id"], "plan": t["plan"], "kind": plan.get("kind", "comparison"),
             "subject": plan.get("subject", default_subject), "candidate": t.get("candidate"), "version": t.get("version"),
             "source": t["source"], "factors": [ch["factor"] for ch in changes], "metrics": res, "notes": []}
        v["conditions"] = check_conditions(ctx, t, plan, changes, m)
        v["capturePath"] = t.get("capturePath") or plan.get("capturePath")
        if t.get("remeasureOf"):
            orig = next((x for x in c.get("trials", []) if x["id"] == t["remeasureOf"]), None)
            if not orig or (orig.get("candidate"), orig.get("version")) != (t.get("candidate"), t.get("version")):
                v["conditions"]["failed"].append(f"remeasureOf {t['remeasureOf']} is not the same candidate and version")
            else:
                v["remeasureOf"] = t["remeasureOf"]
        view_use ={x["id"]: x.get("use", "acceptance") for x in c.get("views", [])}
        used_views = {vw for mid in plan.get("metrics", []) for vw in metric_specs[mid].get("views", [])}
        v["evidenceUse"] = ("diagnostic" if used_views and all(view_use.get(vw) == "diagnostic" for vw in used_views)
                            else "mixed" if any(view_use.get(vw) == "diagnostic" for vw in used_views) else "acceptance")
        if v["evidenceUse"] != "acceptance":
            v["notes"].append("診断用の視点を含む。通常プレイ視点の美術検収・実機性能検収の代わりにはならない")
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
            known = single_confirmed.get(frame_of(plan), set())
            if not need <= known:
                v.update(technical="blocked", result="not_counted",
                         notes=v["notes"] + [f"combination before single-factor results in the same subject, baseline and "
                                             f"fixed conditions for {sorted(need - known)}"])
                verdicts.append(v)
                continue
        wanted = plan.get("metrics", [])
        if t.get("repeats"):
            have = [k for k in wanted if "spread" in (res.get(k) or {})]
        else:
            have = [k for k in wanted
                    if k in res and pick(res, k, metric_specs[k]["goal"].get("on", "delta")) is not None]
        mismatch = v["conditions"]["failed"]
        if m.get("missing") or not res:
            tech = "unverified"
            v["notes"] += [f"missing evidence: {x}" for x in m.get("missing", [])] or ["no metric could be computed"]
        elif mismatch:
            tech = "unverified"
            v["notes"] += [f"condition not met: {x}" for x in mismatch]
        elif m.get("errors") or len(have) < len(wanted):
            # a measurement error or a metric without value never lets the rest of the numbers confirm the trial
            tech = "estimated"
            if len(have) < len(wanted):
                v["notes"].append(f"metrics without a value: {sorted(set(wanted) - set(have))}")
        else:
            tech = "confirmed"
        v["notes"] += m.get("errors", [])
        goals = {}
        for mid in wanted:
            if t.get("repeats"):
                # a repeat set passes a metric when its spread stays within the noise the metric declares
                spread = (res.get(mid) or {}).get("spread")
                goals[mid] = None if spread is None else spread <= float(metric_specs[mid].get("noise", 0))
                if spread is not None:
                    v.setdefault("repeatSpread", {})[mid] = {"spread": spread, "noise": metric_specs[mid].get("noise", 0),
                                                             "pass": goals[mid]}
                continue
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
            single_confirmed.setdefault(frame_of(plan), set()).add(changes[0]["factor"])
        verdicts.append(v)
    return {"verdicts": verdicts}


def check_conditions(ctx: Ctx, t: dict, plan: dict, changes: list, measured: dict) -> dict:
    """Split a trial's comparison conditions into what the tool checked and what only the author's text states.

    Checked: the trial's candidate is the one the plan changes to, the candidate exists, the plan's views exist,
    plan.match values equal the trial's conditions (e.g. species), and before/after images of one key have the same
    size. Stated only: plan.fixed (camera, layout, light...). Those stay "unverified" in the verdict."""
    checked, failed = [], []
    cands = {x["id"] for x in ctx.case.get("candidates", [])}
    plan_cands = [ch.get("candidate") for ch in changes if ch.get("candidate")]
    if t.get("candidate") not in cands:
        failed.append(f"candidate {t.get('candidate')} is not in candidates")
    elif plan_cands and t.get("candidate") not in plan_cands:
        failed.append(f"candidate {t.get('candidate')} is not the plan's candidate {plan_cands}")
    else:
        checked.append("candidate")
    views = {v["id"] for v in ctx.case.get("views", [])}
    if set(plan.get("views", [])) - views:
        failed.append(f"plan views not declared: {sorted(set(plan.get('views', [])) - views)}")
    elif plan.get("views"):
        checked.append("views")
    for k, want in (plan.get("match") or {}).items():
        got = (t.get("conditions") or {}).get(k)
        (checked.append(f"match.{k}") if str(got) == str(want) else failed.append(f"conditions.{k}={got!r}, plan needs {want!r}"))
    ev = t.get("evidence", {})
    if plan.get("kind", "comparison") == "comparison":
        for key in set(ev.get("before") or {}) & set(ev.get("after") or {}):
            a, b = resolve(ctx.dir, ev["before"][key]), resolve(ctx.dir, ev["after"][key])
            if a.suffix.lower() in (".png", ".jpg", ".jpeg") and a.is_file() and b.is_file():
                from PIL import Image
                with Image.open(a) as ia, Image.open(b) as ib:
                    (checked.append(f"size.{key}") if ia.size == ib.size else
                     failed.append(f"{key}: before {ia.size} and after {ib.size} differ in size"))
    return {"checked": checked, "failed": failed, "statedOnly": list(plan.get("fixed") or [])}


EVIDENCE_CLASSES = ("effect", "not_detected", "inconclusive", "ruled_out")


def noise_basis(spec: dict, v: dict, repro: list, plans: dict, cands: dict) -> tuple[str, list]:
    """How well the run-to-run noise of a metric is known for one comparison.

    metric.noiseBasis {"plan": <id>} or {"plans": [<id>, ...]} (reproducibility plans) links the metric to the repeat captures that justify its
    "noise" value. The repeat captures that count are those of the comparison's baseline or candidate (or the
    model the candidate varies). Returns ("measured" | "insufficient" | "declared", the repeat trials used)."""
    basis = spec.get("noiseBasis") or {}
    basis_plans = basis.get("plans") or ([basis["plan"]] if basis.get("plan") else [])
    if not basis_plans:
        return "declared", []
    plan = plans.get(v["plan"], {})
    related = {plan.get("baseline"), v.get("candidate"), (cands.get(v.get("candidate")) or {}).get("variantOf")} - {None}
    # noise measured on one capture path (Player, Editor) says nothing about another
    path = v.get("capturePath")
    used = [r for r in repro if r["plan"] in basis_plans and r.get("candidate") in related
            and (not path or not r.get("capturePath") or r["capturePath"] == path)]
    if not used:
        return "declared", []

    def passed(r):
        # a repeat set that measured this metric itself is judged on this metric's spread alone
        own = (r.get("repeatSpread") or {}).get(spec["id"])
        return own["pass"] if own else r["result"] == "pass"
    if any(not passed(r) for r in used):
        return "insufficient", [r["trial"] for r in used]
    return "measured", [r["trial"] for r in used]


def classify_evidence(spec: dict, trials: list, min_rule_out: int) -> dict:
    """Combine the single-factor comparisons of one factor on one metric.

    Per trial: |delta| above the metric's noise is an effect; at or below it is "not detected" when the noise is
    measured or only declared, and "inconclusive" when the repeat captures failed (the change cannot be told from
    run-to-run variation). Across trials: one effect is kept even if another trial moved less; the factor is ruled out
    only when the noise is measured and at least min_rule_out different candidates showed no effect."""
    noise = float(spec.get("noise", 0))
    on = (spec.get("goal") or {}).get("on", "delta")
    per = []
    for v, basis, used in trials:
        row = v["metrics"].get(spec["id"], {})
        # the change is read on the quantity the goal judges: a ratio or overlap against the baseline, else the delta
        if on in ("ratio", "iou"):
            d = round(row[on] - row["before_" + on], 6) if on in row and "before_" + on in row else None
        else:
            d = row.get("delta")
        if d is None:
            continue
        if basis == "insufficient":
            cls = "inconclusive"
        elif abs(d) > noise:
            cls = "effect"
        else:
            cls = "not_detected"
        per.append({"trial": v["trial"], "candidate": v.get("candidate"), "delta": d, "noise": noise,
                    "basis": basis, "repeats": used, "class": cls})
    if not per:
        return {"class": None, "trials": []}
    classes = {p["class"] for p in per}
    if "effect" in classes:
        cls = "effect"
    elif classes == {"inconclusive"}:
        cls = "inconclusive"
    else:
        quiet = [p for p in per if p["class"] == "not_detected"]
        enough = len({p["candidate"] for p in quiet}) >= min_rule_out and all(p["basis"] == "measured" for p in quiet)
        cls = "ruled_out" if enough and "inconclusive" not in classes else "not_detected"
    return {"class": cls, "trials": per}


def step_diagnose(ctx: Ctx):
    """Per subject (plan.subject, default the case package): classify what each factor did to each unmet metric
    (effect, not detected, inconclusive, ruled out), keep every factor that is not ruled out on sufficient evidence,
    send it to its isolation, stop a factor at roundCap and return it upstream. When repeat captures failed, the
    first next step is to make the capture repeatable."""
    c = ctx.case
    metric_specs = {m["id"]: m for m in c.get("metrics", [])}
    factor_specs = {f["id"]: f for f in c.get("factors", [])}
    order = [f["id"] for f in c.get("factors", [])]
    cap = int(c.get("roundCap", 2))
    min_rule_out = int(c.get("ruleOutMinCandidates", 2))
    plans = {p["id"]: p for p in c.get("plans", [])}
    cands = {x["id"]: x for x in ctx.step_out("candidates").get("candidates", [])}
    default_subject = c["issue"]["package"]
    all_verdicts = ctx.step_out("judge").get("verdicts", [])
    repro = [{"trial": v["trial"], "plan": v["plan"], "candidate": v.get("candidate"), "result": v["result"],
              "technical": v.get("technical"), "metrics": v["metrics"], "repeatSpread": v.get("repeatSpread"),
              "capturePath": v.get("capturePath")}
             for v in all_verdicts if v.get("kind") == "reproducibility"]
    verdicts = [v for v in all_verdicts if v.get("technical") == "confirmed" and v.get("kind", "comparison") == "comparison"]
    coverage = ctx.step_out("coverage")
    subjects = {}
    for v in verdicts:
        subjects.setdefault(plans[v["plan"]].get("subject", default_subject), []).append(v)
    rounds, branches_out, resolved, nxt = {}, [], [], []
    for subject, group in subjects.items():
        r = {}
        for v in group:
            if len(v["factors"]) == 1 and not v.get("retryOf") and not v.get("remeasureOf"):
                r[v["factors"][0]] = r.get(v["factors"][0], 0) + 1
        rounds[subject] = r
        branches, unstable = {}, {}
        for mid, spec in metric_specs.items():
            spec = {**spec, "id": mid}
            relevant = [v for v in group if mid in v.get("goals", {})]
            if not relevant:
                continue
            if any(v["goals"].get(mid) for v in relevant):
                resolved.append({"subject": subject, "metric": mid})
                continue
            by_factor = {}
            for v in relevant:
                if len(v["factors"]) == 1:
                    basis, used = noise_basis(spec, v, repro, plans, cands)
                    by_factor.setdefault(v["factors"][0], []).append((v, basis, used))
            for f in [f for f in order if f in spec["explains"]]:
                ev = classify_evidence(spec, by_factor.get(f, []), min_rule_out)
                b = branches.setdefault(f, {"subject": subject, "factor": f, "metrics": [], "evidence": {},
                                            **{k + "For": [] for k in EVIDENCE_CLASSES}})
                if ev["class"]:
                    b["evidence"][mid] = ev
                    b[ev["class"] + "For"].append(mid)
                if ev["class"] == "inconclusive":
                    for p in ev["trials"]:
                        unstable.setdefault(mid, set()).update(p["repeats"])
                if ev["class"] != "ruled_out":
                    b["metrics"].append(mid)
        branches_out += list(branches.values())
        failed_repeats = {r["trial"] for r in repro if r["result"] != "pass"
                          or any(not x["pass"] for x in (r.get("repeatSpread") or {}).values())}
        if unstable:
            nxt.append({"subject": subject, "factor": "reproducibility", "action": "stabilize",
                        "owner": c.get("captureOwner", "撮影の担当"),
                        "what": "再現性試験 " + ", ".join(sorted({x for s in unstable.values() for x in s} & failed_repeats)) +
                                " が不合格。差が撮影ごとの揺れと区別できないので、撮影条件（LOD の選択・時刻・乱数・解像度）を"
                                "固定して再試験し、その後に同じ比較を判断する",
                        "metrics": sorted(unstable), "rounds": 0,
                        "hypothesis": "同じ版・同じ条件でも画が変わる"})
        for f in order:
            b = branches.get(f)
            if not b or not b["metrics"]:
                continue
            spec = factor_specs[f]
            n = r.get(f, 0)
            if n >= cap or (spec.get("fixedUpstream") and b["effectFor"]):
                # fixedUpstream: the factor is built by another stage (a generator, a kit), so once a comparison shows
                # its effect on an unmet metric there is nothing to adjust here; the spec goes back to its owner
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
    # established only when every comparison metric met its goal and nothing is left to try; "in_progress" is
    # an open technical problem, never a success
    technical = "established" if verdicts and not nxt and not pending else ("in_progress" if verdicts else "not_started")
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
        "next": ctx.step_out("diagnose").get("next", []),
        "branches": ctx.step_out("diagnose").get("branches", []),
    }
    # three separate states: whether the steps ran, whether the technical problem is solved, the art decision
    summary["verdict"] = {"execution": execution_state(ctx.state, STEP_NAMES[:-1]),
                          **(ctx.step_out("diagnose").get("verdict") or {})}
    write_json(ctx.out / "summary.json", summary)
    (ctx.out / "index.html").write_text(render_page(ctx, summary), encoding="utf-8")
    return {"summary": "out/summary.json", "page": "out/index.html"}


def ext_inventory(ctx: Ctx):
    """Inputs of the inventory outside case.json: the source records (content), model file names, past reviews."""
    out = {}
    for name in INVENTORY_SOURCES:
        for src in sorted((REPO / "Assets").rglob(name)):
            out[str(src.relative_to(REPO))] = file_fp(src)
    out["models"] = digest(sorted(str(p.relative_to(REPO)) for p in (REPO / "Assets/Art").rglob("*")
                                  if p.suffix.lower() in MODEL_EXTS))
    if RUNS.is_dir():
        out["reviews"] = digest(sorted((str(p), file_fp(p)) for p in RUNS.glob("**/package-review.json")
                                       if "model-trials" not in p.parts))
    return out


def ext_candidates(ctx: Ctx):
    """Candidate files and source records by content: an FBX or record rewritten at the same path re-runs the step."""
    out = {}
    for c in ctx.case.get("candidates", []):
        acq = c.get("acquisition") or {}
        for f in acq.get("files", []):
            out[f] = file_fp(resolve(ctx.dir, f))
        if acq.get("sourceRecord"):
            out["record:" + acq["sourceRecord"]] = source_record_fp(ctx.dir, acq["sourceRecord"])
    return out


def ext_preflight(ctx: Ctx):
    return preflight_tool_fp(Path(getattr(ctx.args, "blender", None) or DEFAULT_BLENDER))


def ext_measure(ctx: Ctx):
    """Every evidence file by content (images, CSV, JSON): an overwritten or deleted file re-runs the measurement."""
    out = {}
    for t in ctx.case.get("trials", []):
        for side_ev in [(t.get("evidence") or {}).get(s) or {} for s in ("before", "after")] + list(t.get("repeats") or []):
            for key, rel in side_ev.items():
                out[rel] = file_fp(resolve(ctx.dir, rel))
    return out


STEPS = [
    # name, function, hard dependencies, soft dependencies (run even if held), case keys hashed as input,
    # inputs outside case.json (fingerprinted by content on every run)
    ("frame", step_frame, [], [], ["issue", "views", "factors", "metrics", "evidenceRoles", "plans"], None),
    ("inventory", step_inventory, ["frame"], [], ["issue"], ext_inventory),
    ("research", step_research, ["frame"], [], ["research"], None),
    ("candidates", step_candidates, ["frame", "research"], [], ["candidates", "roles"], ext_candidates),
    ("preflight", step_preflight, ["candidates"], [], [], ext_preflight),
    ("coverage", step_coverage, ["candidates"], ["preflight"], ["roles", "trivialVariations", "issue", "coverageSets", "candidates"], None),
    ("predictions", step_predictions, ["candidates"], [], ["predictions", "plans", "trials"], None),
    ("plans", step_plans, ["frame", "candidates"], [], ["plans"], None),
    ("measure", step_measure, ["plans"], [], ["trials", "metrics"], ext_measure),
    ("judge", step_judge, ["measure", "predictions", "candidates"], [], ["metrics", "plans", "trials", "views"], None),
    ("diagnose", step_diagnose, ["judge", "coverage"], [], ["factors", "metrics", "roundCap", "adoption",
                                                            "ruleOutMinCandidates", "captureOwner"], None),
    ("report", step_report, [], ["diagnose"], [], None),
]
STEP_NAMES = [s[0] for s in STEPS]

# run exit codes. 0 changed meaning on 2026-12-07: before, 0 meant "every step finished" even with an open technical
# problem; now that case returns 3, so automation never reads an unmet technical goal as success.
EXIT_ESTABLISHED, EXIT_FAILED, EXIT_HELD, EXIT_OPEN = 0, 1, 2, 3


def run_steps(ctx: Ctx, only: str | None = None, force: str | None = None) -> int:
    """Run the steps whose inputs changed. Exit: 0 every step done and the technical goal established; 3 every step
    done but the technical problem is still open; 2 a step held or blocked; 1 a step failed."""
    if force and force not in STEP_NAMES:
        raise CaseError(f"unknown step {force}")
    forced = set(STEP_NAMES[STEP_NAMES.index(force):]) if force else set()
    worst, failed = 0, False
    ctx.state["runs"] = run_no = ctx.state.get("runs", 0) + 1  # each step records the run that last executed it
    for name, fn, hard, soft, keys, external in STEPS:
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
        ext = external(ctx) if external else None
        input_hash = digest([{k: ctx.case.get(k) for k in keys}, upstream, ext, TOOL_HASH])
        if st.get("status") == "done" and st.get("inputHash") == input_hash and name not in forced and name != "report":
            continue
        try:
            outputs = fn(ctx)
            ctx.state["steps"][name] = {"status": "done", "inputHash": input_hash, "outputHash": digest(outputs),
                                        "outputs": outputs, "at": now(), "ranIn": run_no}
        except Held as h:
            ctx.state["steps"][name] = {"status": "held", "inputHash": input_hash, "outputHash": digest(h.outputs),
                                        "outputs": h.outputs, "reason": h.reason, "at": now(), "ranIn": run_no}
            worst = max(worst, 2)
        except CaseError as e:
            ctx.state["steps"][name] = {"status": "failed", "inputHash": input_hash, "reason": str(e), "at": now(),
                                        "outputs": st.get("outputs", {}), "ranIn": run_no}
            failed = True
        ctx.save()
    if failed:
        return EXIT_FAILED
    if worst:
        return EXIT_HELD
    if only:
        return 0
    tech = (ctx.state["steps"].get("diagnose", {}).get("outputs", {}).get("verdict") or {}).get("technical")
    return EXIT_ESTABLISHED if tech == "established" else EXIT_OPEN


def execution_state(state: dict, names: list | None = None) -> str:
    """Whether the steps ran (complete / held / failed / not_run). Says nothing about the technical result."""
    sts = [state["steps"].get(n, {}).get("status") for n in (names or STEP_NAMES)]
    if "failed" in sts:
        return "failed"
    if any(s in ("held", "blocked") for s in sts):
        return "held"
    return "complete" if all(s == "done" for s in sts) else "not_run"


# ---------------------------------------------------------------- status / ledger / page

def issue_review(case_dir, case):
    from review_gate import evaluate
    manifest = case_dir / case.get("reviewDir", ".") / "package-review.json"
    if manifest.exists() or case.get("reviewRequired") or case.get("reviewDir"):
        return evaluate(manifest, bool(case.get("reviewRequired") or case.get("reviewDir")))
    return None


def status_lines(case_dir: Path, *, result=None) -> list[str]:
    case = read_json(case_dir / "case.json")
    sp = case_dir / "trial-loop.json"
    lines = [f"# {case.get('caseId')} — {case.get('title', '')}", f"  case: {case_dir}"]
    review = result if result is not None else issue_review(case_dir, case)
    if review:
        from review_gate import describe
        lines.append(describe(review))
    if not sp.is_file() and review:
        return lines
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
    tech = verdict.get("technical")
    lines.append(f"  execution: {execution_state(state)}  |  technical: {tech}"
                 f"{' (problem still open, not a success)' if tech == 'in_progress' else ''}"
                 f"  |  adoption: {verdict.get('adoption')} (the person decides)")
    for b in diag.get("branches", []):
        ev = ", ".join(f"{k}={b.get(k + 'For')}" for k in EVIDENCE_CLASSES if b.get(k + "For"))
        if ev:
            lines.append(f"  evidence {b.get('subject', '')}/{b['factor']}: {ev}")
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
    words = [w.lower() for w in case["issue"].get("keywords", []) + [case["issue"].get("package", "")]]

    def residual_row(ledger: dict):
        rows = [r for r in ledger.get("residualBacklog", []) if r.get("id") == rid]
        if not rows:
            return None, []
        return rows[0], [w for w in words if w and w in canon(rows[0]).lower()]

    if link.get("taskId"):
        out.append(f"  task {link['taskId']}")
    if rid:
        here, hit = residual_row(data)
        out.append(f"  residual {rid} on this checkout: " + (f"area='{here.get('area', '')}' matched={hit}" if here else "absent"))
        branch = link.get("branch")
        current = subprocess.run(["git", "-C", str(REPO), "rev-parse", "--abbrev-ref", "HEAD"],
                                 capture_output=True, text=True).stdout.strip()
        if branch and branch != current:
            proc = subprocess.run(["git", "-C", str(REPO), "show", f"{branch}:docs/02_design/environment-readiness.json"],
                                  capture_output=True)
            there, there_hit = residual_row(json.loads(proc.stdout.decode("utf-8-sig"))) if proc.returncode == 0 else (None, [])
            out.append(f"  residual {rid} on {branch}: " +
                       (f"area='{there.get('area', '')}' matched={there_hit}" if there else "absent or unreadable"))
            if here and not hit and there_hit:
                out.append(f"  ID COLLISION: {rid} means '{here.get('area', '')}' on {current} and '{there.get('area', '')}' "
                           f"on {branch}. This case is the {branch} item; renumbering belongs to the ledger owners")
                code = 2
            elif not there_hit:
                code = 2
        elif not here or not hit:
            out.append(f"  WARNING: {rid} on this checkout does not mention the case package or keywords")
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

    review = issue_review(ctx.dir, case)
    if review:
        from review_gate import describe
        rows.append("<p>" + e(describe(review)) + "</p>")
    issue = case["issue"]
    rows.append(f"<h1>{e(case.get('title', ''))}</h1><p class=m>{e(case.get('caseId', ''))} · 更新 {e(summary['updated'])}</p>")
    v = summary.get("verdict") or {}
    exec_ja = {"complete": "全工程を実行済み", "held": "保留・待ちあり", "failed": "失敗した工程あり", "not_run": "未実行あり"}
    tech_ja = {"established": "成立", "in_progress": "未解決（成立していない）", "not_started": "比較なし"}
    rows.append(f"<p><b>工程の実行</b>: {e(exec_ja.get(v.get('execution'), str(v.get('execution'))))} ／ "
                f"<b>技術課題</b>: {e(tech_ja.get(v.get('technical'), str(v.get('technical'))))} ／ "
                f"<b>美術採択</b>: {e(str(v.get('adoption')))}（本人のみ）</p>"
                "<p class=m>工程を最後まで実行したことは、技術課題が解けたことを意味しない。</p>")
    rows.append("<h2>視点と証跡の役割</h2>" + table(["視点", "用途", "距離 m", "ピッチ", "メモ"], [
        [e(x["id"]), e({"diagnostic": "診断用", "acceptance": "検収用"}.get(x.get("use", "acceptance"))),
         e(str(x.get("distanceM", ""))), e(str(x.get("pitchDeg", ""))), e(x.get("note", ""))] for x in case.get("views", [])]))
    if case.get("evidenceRoles"):
        rows.append(table(["証跡", "目的", "切り分ける要因", "代わりにならないもの"], [
            [e(r["id"]), e(r["purpose"]), e(", ".join(r["diagnoses"])), e(r.get("notFor", ""))] for r in case["evidenceRoles"]]))
    rows.append("<h2>課題と条件</h2>" + table(["項目", "内容"], [[e(k), e(canon(issue.get(k)) if isinstance(issue.get(k), (dict, list)) else str(issue.get(k)))]
                                                         for k in ("package", "baseline", "use", "look", "entry", "keep", "ledger")]))
    rows.append("<h2>指標</h2>" + table(["指標", "内容", "種類", "合格線", "noise", "noise の根拠", "合格線の根拠"], [
        [e(m["id"]), e(m.get("label", "")), e(m["type"] + (f" / {m.get('measure', 'binary')}" if m["type"] == "mask_area" else "")),
         e(f"{m['goal'].get('on', 'delta')} {m['goal']['op']} {m['goal']['value']}"), e(str(m.get("noise", 0))),
         e("再現性 " + ", ".join((m.get("noiseBasis") or {}).get("plans") or [m["noiseBasis"]["plan"]])
           if (m.get("noiseBasis") or {}).get("plans") or (m.get("noiseBasis") or {}).get("plan") else "記述のみ（未測定）"),
         e(m.get("goalBasis", "未記載"))] for m in case.get("metrics", [])]))
    rows.append("<h2>工程</h2>" + table(["工程", "状態", "理由"], [[e(k), e(s["status"]), e(s.get("reason") or "")]
                                                         for k, s in summary["steps"].items()]))
    cov = summary.get("coverage") or {}
    rows.append(f"<h2>候補の充足: {'充足' if cov.get('sufficient') else '不足'}</h2>" + table(
        ["役割", "必要", "状態", "形態数（実ファイル検証済み／使える）", "数える候補", "数えない候補"],
        [[e(r["role"]), e(r.get("need") or ""), e(r["status"]),
          f"{r.get('distinctVerified', 0)} / {r['distinctUsable']}（必要 {r['required']}）",
          e(", ".join(f"{x['id']}({x['acquisition']}, 検証 {x.get('fileVerified')})" for x in r["fills"])),
          e("; ".join(f"{x['id']}: {x['reason']}" for x in r["rejected"]))] for r in cov.get("roles", [])]))
    cands = ctx.step_out("candidates").get("candidates", [])
    meas = ctx.step_out("preflight").get("measured", {})
    tiers = cov.get("tiers", {})
    rows.append("<h2>候補</h2><p class=m>取得・実ファイル検証・試験可能・美術採択は別の段階。</p>" + table(
        ["ID", "役割", "形態", "描画", "派生", "取得", "実ファイル検証", "試験可能", "美術採択", "許諾", "資料上の値", "実測"],
        [[e(c["id"]), e(", ".join(c["roles"])), e(c["morphology"]), e(c["renderMode"]),
          e(f"{c['variantOf']}:{c['variation']}" if c["variantOf"] else ""),
          e(c["acquisition"] + ("" if c["usable"] else " (比較不可)") +
            (f" 出所記録と sha256 不一致: {', '.join(Path(x).name for x in c['shaMismatch'])}" if c.get("shaMismatch") else "")),
          e(str(tiers.get(c["id"], {}).get("fileVerified"))), e(str(tiers.get(c["id"], {}).get("testable"))),
          e(str(tiers.get(c["id"], {}).get("adoption"))),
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
        cond = x.get("conditions") or {}
        cond_txt = (f"確認済み: {', '.join(cond.get('checked', [])) or 'なし'}"
                    + (f" ／ 不一致: {'; '.join(cond['failed'])}" if cond.get("failed") else "")
                    + (f" ／ 記述のみ（未検証）: {'; '.join(cond.get('statedOnly', []))}" if cond.get("statedOnly") else ""))
        vt.append([e(x["trial"]), e(x.get("subject") or ""), e(x.get("candidate") or ""), e(x.get("version") or ""),
                   e(x["source"]), e(x["technical"]), e(x["result"]), e(mets), e(pr), e(cond_txt),
                   e(" / ".join(x.get("notes", [])))])
    rows.append("<h2>試行</h2>" + table(["試行", "対象", "候補", "版", "証跡", "技術状態", "判定", "指標（前→後）", "予測",
                                         "比較条件", "注記"], vt))
    cls_ja = {"effect": "効果あり", "not_detected": "効果未検出", "inconclusive": "判定不能（再現性不足）",
              "ruled_out": "原因から除外"}
    et = []
    for b in summary.get("branches", []):
        for mid, ev in (b.get("evidence") or {}).items():
            et.append([e(b.get("subject", "")), e(b["factor"]), e(mid), e(cls_ja.get(ev["class"], str(ev["class"]))),
                       e("; ".join(f"{p['trial']} Δ{p['delta']} (noise {p['noise']}, {p['basis']}"
                                   + (f", 再現性 {','.join(p['repeats'])}" if p.get("repeats") else "") + ")"
                                   for p in ev["trials"]))])
    rows.append("<h2>要因ごとの証拠</h2><p class=m>除外は、再現性が測れていて、別々の候補 2 件以上で効果が出なかったときだけ。</p>"
                + table(["対象", "要因", "指標", "判定", "根拠"], et))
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
    global RUNS
    saved_runs, RUNS = RUNS, tmp / "no-runs"  # the self-test never reads the real run folders (CI has none)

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
        check(all(st2["steps"][k]["ranIn"] == st["steps"][k]["ranIn"] for k in ("frame", "candidates", "measure")),
              "rerun reuses finished steps")
        case["trials"][1]["retryReason"] = "reproducibility"
        write_json(tmp / "case.json", case)
        run_steps(Ctx(tmp, args))
        st3 = read_json(tmp / "trial-loop.json")
        v3 = {x["trial"]: x for x in st3["steps"]["judge"]["outputs"]["verdicts"]}
        check(v3["T2"]["technical"] == "confirmed", "retry with a reason is accepted")
        check(st3["steps"]["frame"]["ranIn"] == st["steps"]["frame"]["ranIn"], "changing trials leaves earlier steps untouched")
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
        regression_checks(tmp, case, args, check, np, Image)
    finally:
        RUNS = saved_runs
        shutil.rmtree(tmp, ignore_errors=True)
    print("selftest " + ("passed" if ok else "FAILED"))
    return 0 if ok else 1


def regression_checks(tmp: Path, case: dict, args, check, np, Image) -> None:
    """Checks added 2026-12-07 for the defects found in review: content-based re-runs, the evidence classes of the
    diagnosis, combinations across subjects, errors that must not confirm, duplicate candidates in coverage,
    the exit code of an open technical problem, the mask-area definitions and the preflight cache key."""
    def at(st, k):
        return st["steps"][k]["ranIn"]

    def run(c=None):
        if c is not None:
            write_json(tmp / "case.json", c)
        code = run_steps(Ctx(tmp, args))
        return code, read_json(tmp / "trial-loop.json")

    # --- inputs changed in place (same path, new content) ---
    _, s0 = run(case)
    Image.fromarray(np.full((40, 40, 3), (40, 200, 40), np.uint8)).save(tmp / "leaf.png")
    _, s1 = run()
    v1 = {x["trial"]: x for x in s1["steps"]["judge"]["outputs"]["verdicts"]}
    check(at(s1, "measure") != at(s0, "measure") and at(s1, "candidates") == at(s0, "candidates")
          and at(s1, "frame") == at(s0, "frame"), "overwritten evidence image re-runs measure only")
    check(v1["T1"]["metrics"]["top"]["after"] != s0["steps"]["measure"]["outputs"]["trials"]["T1"]["metrics"]["top"]["after"],
          "the new image content is measured")
    (tmp / "model.fbx").write_bytes(b"fake-model-rebuilt")
    _, s2 = run()
    check(at(s2, "candidates") != at(s1, "candidates") and at(s2, "frame") == at(s1, "frame")
          and at(s2, "measure") == at(s1, "measure"), "rewritten FBX re-runs candidates, not the measurement")
    rec = tmp / "record.json"
    write_json(rec, {"files": [{"fbx": "copy.fbx", "fbxSha256": file_sha(tmp / "copy.fbx"), "triangles": 10}]})
    c_rec = json.loads(json.dumps(case))
    next(x for x in c_rec["candidates"] if x["id"] == "copy")["acquisition"]["sourceRecord"] = "record.json"
    _, s3 = run(c_rec)
    write_json(rec, {"files": [{"fbx": "copy.fbx", "fbxSha256": "0" * 64, "triangles": 10}]})
    _, s4 = run()
    copy4 = next(x for x in s4["steps"]["candidates"]["outputs"]["candidates"] if x["id"] == "copy")
    check(at(s4, "candidates") != at(s3, "candidates") and copy4["shaMismatch"] and not copy4["usable"],
          "rewritten source record re-runs candidates and the mismatch makes the candidate unusable")
    (tmp / "leaf.png").unlink()
    code5, s5 = run()
    v5 = {x["trial"]: x for x in s5["steps"]["judge"]["outputs"]["verdicts"]}
    check(v5["T1"]["technical"] == "unverified" and v5["T1"]["result"] == "not_counted",
          "deleted evidence makes the trial unverified, not counted")
    _, s6 = run()
    check(at(s6, "measure") == at(s5, "measure") and at(s6, "judge") == at(s5, "judge"),
          "an unchanged gap does not re-run measure or judge")
    c_rect = json.loads(json.dumps(c_rec))
    c_rect["metrics"][1]["rect"] = [0, 0.6, 1, 1]
    Image.fromarray(np.full((40, 40, 3), (40, 200, 40), np.uint8)).save(tmp / "leaf.png")
    _, s7a = run(c_rec)
    _, s7 = run(c_rect)
    check(at(s7, "measure") != at(s7a, "measure") and at(s7, "candidates") == at(s7a, "candidates")
          and at(s7, "research") == at(s7a, "research"), "a metric-only change re-runs measure, not the candidates")

    # --- coverage: duplicates and relabelled copies are not counted ---
    c_dup = json.loads(json.dumps(c_rect))
    (tmp / "copy.fbx").write_bytes((tmp / "model.fbx").read_bytes())
    c_dup["candidates"].append({"id": "relabel", "roles": ["groundcover"], "morphology": "mat", "renderMode": "cards",
                                "source": {"url": "local3"}, "acquisition": {"state": "local", "files": ["model.fbx"]}})
    _, s8 = run(c_dup)
    rej = {x["id"]: x["reason"] for x in s8["steps"]["coverage"]["outputs"]["roles"][0]["rejected"]}
    check("relabel" in rej and "copy" in rej and s8["steps"]["coverage"]["outputs"]["roles"][0]["distinctUsable"] == 0,
          "a duplicate file or a relabelled copy does not fill a role")
    tiers = s8["steps"]["coverage"]["outputs"]["tiers"]
    check(tiers["relabel"]["acquired"] and tiers["relabel"]["fileVerified"] is False and not tiers["relabel"]["testable"]
          and tiers["relabel"]["adoption"] == "not_requested", "acquired, file-verified, testable and adoption stay apart")

    # --- a second case: noise basis, evidence classes, combinations, errors, exit code ---
    t2 = tmp / "c2"
    t2.mkdir()

    def shot(name, g, alpha=None):
        a = np.zeros((40, 40, 4 if alpha is not None else 3), np.uint8)
        a[..., 1] = g
        if alpha is not None:
            a[..., 3] = 0
            a[10:30, 10:30, 3] = alpha
        Image.fromarray(a).save(t2 / name)
    shot("b.png", 100), shot("b2.png", 130), shot("a1.png", 101), shot("a2.png", 140)
    shot("ma.png", 0, 255), shot("mb.png", 0, 128)
    for x in ("base", "k1", "k2", "k3"):
        (t2 / f"{x}.dat").write_text(x, encoding="utf-8")
    c2 = json.loads(json.dumps(TEMPLATE))
    c2.update({
        "caseId": "c2", "title": "c2", "views": [{"id": "v", "use": "diagnostic"}],
        "factors": [{"id": "shape", "hypothesis": "h", "isolation": "i"}, {"id": "placement", "hypothesis": "h", "isolation": "i"}],
        "metrics": [{"id": "g", "type": "region_stats", "image": "s", "rect": [0, 0, 1, 1], "stat": "green_excess",
                     "goal": {"on": "delta", "op": ">=", "value": 500}, "noise": 5, "noiseBasis": {"plan": "PR"},
                     "explains": ["shape", "placement"], "views": ["v"]},
                    {"id": "area", "type": "mask_area", "image": "m", "reference": "m", "goal": {"on": "ratio", "op": ">=", "value": 0},
                     "noise": 0, "explains": ["shape"], "views": ["v"]},
                    {"id": "same", "type": "pixel_diff", "image": "s", "against": "s2", "goal": {"on": "after", "op": "<=", "value": 0.01},
                     "noise": 0, "explains": [], "views": ["v"]}],
        "roles": [], "issue": {**TEMPLATE["issue"], "baseline": {"version": "v0", "candidate": "base"}, "keywords": ["zz-no-hit-zz"]},
        "candidates": [{"id": x, "roles": [], "morphology": x, "renderMode": "r", "source": {"url": "local"},
                        "acquisition": {"state": "local", "files": [f"{x}.dat"]}} for x in ("base", "k1", "k2", "k3")],
        "plans": [{"id": "PR", "kind": "reproducibility", "baseline": "base", "change": {"factor": "shape", "candidate": "base"},
                   "fixed": ["same build"], "metrics": ["same"]},
                  {"id": "P1", "subject": "a", "baseline": "base", "change": {"factor": "shape", "candidate": "k1"},
                   "fixed": ["cam"], "metrics": ["g"], "match": {"species": "a"}},
                  {"id": "P2", "subject": "a", "baseline": "base", "change": {"factor": "shape", "candidate": "k2"},
                   "fixed": ["cam"], "metrics": ["g"]},
                  {"id": "P3", "subject": "b", "baseline": "base", "change": {"factor": "placement", "candidate": "k3"},
                   "fixed": ["cam"], "metrics": ["g"]},
                  {"id": "PC", "subject": "a", "baseline": "base", "fixed": ["cam"], "metrics": ["g"],
                   "change": [{"factor": "shape", "candidate": "k1"}, {"factor": "placement", "candidate": "k3"}]},
                  {"id": "PM", "subject": "c", "baseline": "base", "change": {"factor": "shape", "candidate": "k2"},
                   "fixed": ["cam"], "metrics": ["g", "area"]}],
        "trials": [
            {"id": "R1", "plan": "PR", "version": "v0", "candidate": "base", "source": "measured", "retryReason": "reproducibility",
             "evidence": {"after": {"s": "b.png", "s2": "b2.png"}}},
            {"id": "X1", "plan": "P1", "version": "v1", "candidate": "k1", "source": "measured", "conditions": {"species": "a"},
             "evidence": {"before": {"s": "b.png"}, "after": {"s": "a1.png"}}},
            {"id": "X3", "plan": "P3", "version": "v1", "candidate": "k3", "source": "measured",
             "evidence": {"before": {"s": "b.png"}, "after": {"s": "a1.png"}}},
            {"id": "XC", "plan": "PC", "version": "v1", "candidate": "k1", "source": "measured",
             "evidence": {"before": {"s": "b.png"}, "after": {"s": "a1.png"}}},
            {"id": "XM", "plan": "PM", "version": "v1", "candidate": "k2", "source": "measured",
             "evidence": {"before": {"s": "b.png"}, "after": {"s": "a2.png", "m": "ma.png"}}}],
    })
    write_json(t2 / "case.json", c2)
    code, st = run_steps(Ctx(t2, args)), read_json(t2 / "trial-loop.json")
    d = st["steps"]["diagnose"]["outputs"]
    br = {(b["subject"], b["factor"]): b for b in d["branches"]}
    vv = {x["trial"]: x for x in st["steps"]["judge"]["outputs"]["verdicts"]}
    check(br[("a", "shape")]["evidence"]["g"]["class"] == "inconclusive" and "g" in br[("a", "shape")]["metrics"],
          "a failed repeat capture makes a small change inconclusive, not a ruled-out cause")
    check(any(n["action"] == "stabilize" for n in d["next"]), "an inconclusive comparison asks for a repeatable capture first")
    check(vv["XC"]["technical"] == "blocked", "a single-factor result of another subject does not unlock a combination")
    check(vv["XM"]["technical"] == "estimated" and vv["XM"]["result"] == "not_counted",
          "a measurement error keeps the other metric values from confirming the trial")
    check(vv["X1"]["conditions"]["checked"] and "match.species" in vv["X1"]["conditions"]["checked"]
          and vv["X1"]["conditions"]["statedOnly"] == ["cam"], "checked and stated-only conditions are listed apart")
    check(any("診断用" in n for n in vv["X1"]["notes"]), "a diagnostic-only view is marked as no art acceptance")
    check(code == EXIT_OPEN, "steps done with an open technical problem exits 3, not 0")
    c2b = json.loads(json.dumps(c2))
    c2b["trials"][1]["conditions"] = {"species": "b"}
    write_json(t2 / "case.json", c2b)
    run_steps(Ctx(t2, args))
    vb = {x["trial"]: x for x in read_json(t2 / "trial-loop.json")["steps"]["judge"]["outputs"]["verdicts"]}
    check(vb["X1"]["technical"] == "unverified", "a trial whose conditions contradict plan.match is not confirmed")

    spec = {"id": "g", "noise": 5}

    def vt(trial, cand, delta):
        return {"trial": trial, "candidate": cand, "metrics": {"g": {"delta": delta}}}
    one = classify_evidence(spec, [(vt("a", "k1", 1), "measured", ["R"])], 2)
    two = classify_evidence(spec, [(vt("a", "k1", 1), "measured", ["R"]), (vt("b", "k2", -2), "measured", ["R"])], 2)
    declared = classify_evidence(spec, [(vt("a", "k1", 1), "declared", []), (vt("b", "k2", 0), "declared", [])], 2)
    mixed = classify_evidence(spec, [(vt("a", "k1", 30), "measured", ["R"]), (vt("b", "k2", 0), "measured", ["R"])], 2)
    check(one["class"] == "not_detected" and two["class"] == "ruled_out" and declared["class"] == "not_detected",
          "a cause is ruled out only with measured noise and two different candidates")
    check(mixed["class"] == "effect", "a small change in one trial does not cancel an effect seen in another")
    rspec = {"id": "r", "noise": 0.05, "goal": {"on": "ratio"}}
    small = classify_evidence(rspec, [({"trial": "a", "candidate": "k1", "metrics": {"r": {"delta": 900.0, "ratio": 1.02,
                                                                                       "before_ratio": 1.0}}}, "declared", [])], 2)
    check(small["class"] == "not_detected", "a ratio goal reads the change on the ratio, not on the raw pixel area")

    # --- mask area: definitions and the cases that must never pass ---
    shot("mc.png", 0, 255)
    shot("small.png", 0, 255)
    Image.fromarray(np.zeros((20, 20, 4), np.uint8)).save(t2 / "tiny.png")
    Image.fromarray(np.zeros((40, 40, 4), np.uint8)).save(t2 / "empty.png")
    binary = metric_mask_area({"measure": "binary"}, t2 / "mb.png", t2 / "ma.png")
    weighted = metric_mask_area({"measure": "alpha_weighted"}, t2 / "mb.png", t2 / "ma.png")
    check(binary["ratio"] == 1.0 and abs(weighted["ratio"] - 128 / 255) < 1e-3,
          "binary and alpha-weighted area are different measures of the same pair")

    def raises(fn):
        try:
            fn()
        except CaseError:
            return True
        return False
    check(raises(lambda: metric_mask_area({}, t2 / "ma.png", t2 / "mc.png")), "a reference identical to the image is refused")
    check(raises(lambda: metric_mask_area({}, t2 / "ma.png", t2 / "tiny.png")), "a reference of another size is refused")
    check(raises(lambda: metric_mask_area({}, t2 / "empty.png", t2 / "ma.png")), "an empty mask is refused")
    check(raises(lambda: compute_metric({"type": "mask_area", "image": "m", "reference": "m"}, {"m": "mb.png"}, t2, {}, None)),
          "a missing baseline reference is an error, never the tested image itself")
    # --- repeat captures: each metric's own spread is its noise basis ---
    t3 = tmp / "c3"
    t3.mkdir()

    def pic(name, top, bottom):
        a = np.zeros((40, 40, 3), np.uint8)
        a[:20, :, 1] = top
        a[20:, :, 1] = bottom
        Image.fromarray(a).save(t3 / name)
    pic("r1.png", 100, 50), pic("r2.png", 160, 51), pic("r3.png", 100, 52), pic("cmp.png", 100, 53)
    (t3 / "k.dat").write_text("k", encoding="utf-8")
    (t3 / "b.dat").write_text("b", encoding="utf-8")
    c3 = json.loads(json.dumps(TEMPLATE))
    c3.update({
        "caseId": "c3", "title": "c3", "views": [{"id": "v"}],
        "factors": [{"id": "shape", "hypothesis": "h", "isolation": "i"}],
        "metrics": [{"id": "low", "type": "region_stats", "image": "s", "rect": [0, 0.5, 1, 1], "stat": "green_excess",
                     "goal": {"on": "delta", "op": ">=", "value": 100}, "noise": 5, "noiseBasis": {"plan": "PR"},
                     "explains": ["shape"], "views": ["v"]},
                    {"id": "high", "type": "region_stats", "image": "s", "rect": [0, 0, 1, 0.5], "stat": "green_excess",
                     "goal": {"on": "delta", "op": ">=", "value": 500}, "noise": 5, "noiseBasis": {"plan": "PR"},
                     "explains": ["shape"], "views": ["v"]},
                    {"id": "diff_low", "type": "pixel_diff", "image": "s", "against": "s2", "rect": [0, 0.5, 1, 1],
                     "goal": {"on": "after", "op": "<=", "value": 0.0}, "noise": 0, "explains": [], "views": ["v"]}],
        "roles": [], "issue": {**TEMPLATE["issue"], "baseline": {"version": "v0", "candidate": "b"}, "keywords": ["zz-no-hit-zz"]},
        "candidates": [{"id": x, "roles": [], "morphology": x, "renderMode": "r", "source": {"url": "local"},
                        "acquisition": {"state": "local", "files": [f"{x}.dat"]}} for x in ("b", "k")],
        "plans": [{"id": "PR", "kind": "reproducibility", "baseline": "b", "change": {"factor": "shape", "candidate": "b"},
                   "fixed": ["same build"], "metrics": ["low", "high"]},
                  {"id": "PD", "kind": "reproducibility", "baseline": "b", "change": {"factor": "shape", "candidate": "b"},
                   "fixed": ["same build"], "metrics": ["diff_low"]},
                  {"id": "P1", "baseline": "b", "change": {"factor": "shape", "candidate": "k"}, "fixed": ["cam"],
                   "metrics": ["low", "high"]}],
        "trials": [{"id": "R", "plan": "PR", "version": "v0", "candidate": "b", "source": "measured",
                    "repeats": [{"s": "r1.png"}, {"s": "r2.png"}, {"s": "r3.png"}]},
                   {"id": "D", "plan": "PD", "version": "v0", "candidate": "b", "source": "measured",
                    "evidence": {"after": {"s": "r1.png", "s2": "r2.png"}}},
                   {"id": "X", "plan": "P1", "version": "v1", "candidate": "k", "source": "measured",
                    "evidence": {"before": {"s": "r1.png"}, "after": {"s": "cmp.png"}}}],
    })
    write_json(t3 / "case.json", c3)
    run_steps(Ctx(t3, args))
    s3 = read_json(t3 / "trial-loop.json")
    v3 = {x["trial"]: x for x in s3["steps"]["judge"]["outputs"]["verdicts"]}
    b3 = {(b["subject"], b["factor"]): b for b in s3["steps"]["diagnose"]["outputs"]["branches"]}[
        (c3["issue"]["package"], "shape")]
    check(v3["R"]["repeatSpread"]["low"]["pass"] and not v3["R"]["repeatSpread"]["high"]["pass"],
          "repeat captures give each metric its own spread")
    check(b3["evidence"]["low"]["trials"][0]["basis"] == "measured" and b3["evidence"]["high"]["class"] == "inconclusive",
          "a metric with a steady repeat spread is measured even when another metric of the same captures varies")
    check(v3["D"]["result"] == "pass" and v3["D"]["metrics"]["diff_low"]["after"] == 0.0,
          "pixel_diff limited to a region ignores changes outside it (e.g. animated water)")
    check(metric_pixel_diff(t3 / "r1.png", t3 / "r2.png") == 0.5, "the same pair differs outside that region")
    c3b = json.loads(json.dumps(c3))
    c3b["trials"][0]["repeats"][1] = {"s": "r1.png"}
    write_json(t3 / "case.json", c3b)
    run_steps(Ctx(t3, args))
    v3b = {x["trial"]: x for x in read_json(t3 / "trial-loop.json")["steps"]["judge"]["outputs"]["verdicts"]}
    check(v3b["R"]["technical"] != "confirmed", "the same file listed twice is not a repeat capture")
    c3c = json.loads(json.dumps(c3))
    c3c["plans"][0]["capturePath"] = "player"
    c3c["plans"].append({**c3c["plans"][2], "id": "P1p", "capturePath": "player"})
    c3c["trials"][2]["capturePath"] = "editor"
    c3c["trials"] += [{**c3c["trials"][2], "id": "Xp", "plan": "P1p", "capturePath": "player", "remeasureOf": "X"},
                      {**c3c["trials"][2], "id": "Xq", "plan": "P1p", "candidate": "b", "capturePath": "player",
                       "remeasureOf": "X"}]
    write_json(t3 / "case.json", c3c)
    run_steps(Ctx(t3, args))
    s3c = read_json(t3 / "trial-loop.json")
    v3c = {x["trial"]: x for x in s3c["steps"]["judge"]["outputs"]["verdicts"]}
    b3c = {(b["subject"], b["factor"]): b for b in s3c["steps"]["diagnose"]["outputs"]["branches"]}[
        (c3["issue"]["package"], "shape")]
    check({p["trial"]: p["basis"] for p in b3c["evidence"]["low"]["trials"]} == {"X": "declared", "Xp": "measured"},
          "repeat captures of one capture path do not measure the noise of another path")
    check(s3c["steps"]["diagnose"]["outputs"]["rounds"][c3["issue"]["package"]].get("shape") == 1,
          "a remeasure of the same candidate on another capture path is not another round")
    check(v3c["Xq"]["technical"] != "confirmed", "a remeasure must keep the candidate and version of the original trial")
    check(preflight_key("a" * 64, preflight_tool_fp(t2 / "blender-a.exe")) !=
          preflight_key("a" * 64, preflight_tool_fp(t2 / "blender-b.exe")), "the preflight cache is keyed by tool")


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
            review = issue_review(a.case_dir, read_json(a.case_dir / "case.json"))
            print("\n".join(status_lines(a.case_dir, result=review)))
            if code == EXIT_ESTABLISHED and review and not review.get("technical"):
                return EXIT_OPEN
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
