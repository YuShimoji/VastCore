#!/usr/bin/env python3
"""品質の自動検査を1コマンドで回す（docs/quality/README.md）。Unity は使わない。

  python scripts/quality/run.py                 # 測定 → 判定 → 盤（docs/quality/BOARD.md）の更新
  python scripts/quality/run.py --no-assets     # モデルの測定を飛ばす（git LFS の実体が無い端末）
  python scripts/quality/run.py --seed 9 --grid 6 --out D:/AI-Runs/VastCore/quality/<名前>

出力先の既定は D:/AI-Runs/VastCore/quality/<日時>（D: が無い端末は artifacts/quality/<日時>）。
前回の判定（同じ親フォルダの一番新しい judgment.json）と比べ、新しく落ちた・直った基準を出す。
終了コード: 0 = fail なし、1 = fail あり、2 = 測定か入力の失敗。
"""

from __future__ import annotations

import argparse
from copy import copy
import re
import subprocess
import sys
from datetime import datetime
from pathlib import Path

import evidence

REPO = Path(__file__).resolve().parents[2]


def run(cmd, **kw):
    print("$", " ".join(str(c) for c in cmd), flush=True)
    return subprocess.run([str(c) for c in cmd], cwd=REPO, **kw)


def dotnet_tfm_args():
    try:
        out = subprocess.run(["dotnet", "--list-sdks"], capture_output=True, text=True, check=True).stdout
    except (OSError, subprocess.CalledProcessError):
        print("dotnet SDK が見つからない（.NET 9 か 8 を入れる）", file=sys.stderr)
        return None
    majors = [int(m.group(1)) for m in re.finditer(r"^(\d+)\.", out, re.M)]
    if not majors:
        return None
    return [] if max(majors) >= 9 else [f"-p:QpTfm=net{max(majors)}.0"]


def main(argv=None) -> int:
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    seeds = ap.add_mutually_exclusive_group()
    seeds.add_argument("--seed", type=int, default=9)
    seeds.add_argument("--seeds", type=int, nargs="+", help="例: --seeds 9 38 39 49（seed 別に保存、盤は更新しない）")
    ap.add_argument("--grid", type=int, default=6, help="地域を grid×grid に分けて各升から1地点")
    ap.add_argument("--plain", action="store_true", help="現代の街・水路・道路・探索版の起伏を入れない（既定は探索版と同じく入れる）")
    ap.add_argument("--no-assets", action="store_true")
    ap.add_argument("--out", type=Path)
    ap.add_argument("--set", action="append", default=[], help="地形の式の調整（例 --set GullyM=14）。盤は書き換えない時に使う")
    ap.add_argument("--no-board", action="store_true", help="docs/quality/BOARD.md を書き換えない")
    ap.add_argument("--only", help="地形の被覆（DS-017）の組だけ測る（surface,sharp,cover,scatter のカンマ区切り）。盤・素材・被覆の集計は回さない")
    ap.add_argument("--mid", action="store_true", help="中間層の試作（DS-017 6 節）を入れて測る。盤は書き換えない")
    ap.add_argument("--surface-state", action="store_true", help="地表の状態（DS-017 7.2、VGS-006）を有効にして測る。盤は書き換えない")
    evidence.options(ap)
    action = ap.add_mutually_exclusive_group()
    action.add_argument("--inspect", action="store_true", help="Check evidence under --out without running probes")
    action.add_argument("--reference", type=Path, help="Index an existing capture, quality directory or failure log")
    a = ap.parse_args(argv)
    evidence.configure(ap, a)
    if a.inspect or a.reference:
        if not a.out:
            ap.error("Specify --out")
        if a.inspect:
            return evidence.inspect(a.out)
        if not a.card:
            ap.error("Specify --card and --candidate")
        return evidence.reference(a, a.reference.resolve(), a.out)
    if a.resume and not a.out:
        ap.error("--resume requires a stable --out")

    stamp = datetime.now().strftime("%Y%m%d-%H%M%S")
    base = Path("D:/AI-Runs/VastCore/quality") if Path("D:/").exists() else REPO / "artifacts" / "quality"
    commit = subprocess.run(["git", "rev-parse", "--short", "HEAD"], cwd=REPO, capture_output=True, text=True).stdout.strip()

    tfm = dotnet_tfm_args()
    if tfm is None:
        return 2
    if run(["dotnet", "build", "tools/QualityProbe", "-c", "Release", "-v", "q", "-nologo", *tfm]).returncode != 0:
        return 2
    target = tfm[0].split("=")[1] if tfm else "net9.0"
    dll = REPO / "artifacts/quality-probe/bin/Release" / target / "QualityProbe.dll"
    if not dll.is_file():
        print("QualityProbe.dll が見つからない", file=sys.stderr)
        return 2
    if a.seeds:
        root = a.out or base / stamp
        codes = []
        counts = {}
        for seed in a.seeds:
            counts[seed] = counts.get(seed, 0) + 1
            repeat = counts[seed]
            run_args = copy(a)
            if a.seeds.count(seed) > 1:
                run_args.independent = True
            suffix = "" if repeat == 1 else f"-repeat{repeat}"
            codes.append(measure(run_args, dll, commit, seed, root / f"seed{seed}{suffix}"))
        return max(codes)
    return measure(a, dll, commit, a.seed, a.out or base / f"{stamp}-seed{a.seed}")


def probe_inputs(name, cmd, out):
    # Commit labels and output locations are provenance, not probe inputs.
    if name == "terrain":
        # Source Link changes the binary even on a card-only commit. Match the
        # compilation inputs of QualityProbe.csproj and record the DLL separately.
        project = REPO / "tools/QualityProbe"
        sources = [*project.glob("*.cs"), project / "QualityProbe.csproj", project / "Directory.Build.props",
                   REPO / "tools/RegionMapPreview/PngWriter.cs",
                   *(REPO / "Assets/Scripts/RegionMap/Core").rglob("*.cs")]
        return dict(code=evidence.files(sources), target=cmd[1].parent.name,
                    settings=cmd[2:cmd.index("--out")] + cmd[cmd.index("--commit") + 2:],
                    seed=cmd[3], sdk=subprocess.check_output(["dotnet", "--version"], cwd=REPO, text=True).strip(),
                    runtime=subprocess.check_output(["dotnet", "--list-runtimes"], text=True))
    if name == "coverage":
        return dict(code=evidence.digest(REPO / cmd[1]), terrain=evidence.digest(out / "terrain/measurements.json"),
                    recipe=evidence.files([REPO / "docs/quality/coverage-map.json",
                                           REPO / "docs/quality/complaints.json",
                                           REPO / "docs/02_design/environment-readiness.json"]))
    if name == "grass":
        from probe_grass import SOURCES
        return dict(code=evidence.digest(REPO / cmd[1]), recipe=evidence.files([REPO / p for p in SOURCES]))
    from probe_assets import IMAGE_EXT
    extensions = IMAGE_EXT | {".mat", ".fbx", ".meta"}
    return dict(code=evidence.digest(REPO / cmd[1]),
                recipe=evidence.files([REPO / "docs/02_design/environment-props-catalog.json",
                                       REPO / "docs/quality/criteria.json",
                                       REPO / "Assets/Resources/RegionMap3D/RegionPropAssetRegistry.asset"]),
                assets=evidence.files(p for p in (REPO / "Assets").rglob("*")
                                      if p.suffix.lower() in extensions and p.is_file()))


def run_probe(a, out, name, cmd):
    if not a.card:
        return run(cmd).returncode == 0
    folder = out / name
    outputs = [folder / "measurements.json"]
    if name == "assets":
        outputs.append(folder / "assets.csv")
    stage = evidence.Stage(a, folder, name, probe_inputs(name, cmd, out), outputs, "continue quality run")
    if name == "coverage":
        terrain = out / "terrain/measurements.json"
        stage.data["upstream"] = {str(terrain): stage.data["inputs"]["terrain"]}
    if not stage.begin():
        return True
    code = run(cmd).returncode
    return stage.finish(code == 0, f"exit {code}" if code else "",
                        binary_sha256=evidence.digest(cmd[1]) if name == "terrain" else None)


def measure(a, dll, commit, seed, destination):
    out = destination.resolve()
    out.mkdir(parents=True, exist_ok=True)
    probe = ["dotnet", dll, "--seed", seed, "--grid", a.grid, "--out", out / "terrain", "--commit", commit]
    if not a.plain:
        probe += ["--modern", "--water", "--streets", "--relief", "1"]
    if a.mid:
        probe += ["--mid"]
        a.no_board = True
    if a.surface_state:
        probe += ["--surface-state"]
        a.no_board = True
    for kv in a.set:
        probe += ["--set", kv]
    if a.only:
        probe += ["--only", a.only]
        a.no_board = True
        a.no_assets = True
    if not run_probe(a, out, "terrain", probe):
        return 2
    measurements = [out / "terrain/measurements.json"]
    if not a.only and not run_probe(a, out, "coverage", [sys.executable, "scripts/quality/probe_coverage.py",
            "--terrain", out / "terrain/measurements.json", "--out", out / "coverage"]):
        return 2
    if not a.only:
        measurements.append(out / "coverage/measurements.json")
    if not a.only:
        if not run_probe(a, out, "grass", [sys.executable, "scripts/quality/probe_grass.py",
                "--out", out / "grass", "--commit", commit]):
            return 2
        measurements.append(out / "grass/measurements.json")
    if not a.no_assets:
        if not run_probe(a, out, "assets", [sys.executable, "scripts/quality/probe_assets.py",
                "--out", out / "assets", "--commit", commit]):
            return 2
        measurements.append(out / "assets/measurements.json")

    previous = None
    previous_runs = [] if a.seeds else out.parent.glob("*/judgment/judgment.json")
    for p in sorted(previous_runs, key=lambda p: p.stat().st_mtime, reverse=True):
        if out not in p.parents:
            previous = p
            break
    cmd = [sys.executable, "scripts/quality/judge.py", "--criteria", "docs/quality/criteria.json",
           "--complaints", "docs/quality/complaints.json", "--out", out / "judgment"]
    for m in measurements:
        cmd += ["--measurements", m]
    if previous:
        cmd += ["--previous", previous]
    if not a.no_board and not a.seeds:
        cmd += ["--board", "docs/quality/BOARD.md"]
    if a.card:
        # Always re-judge. The previous run, board and criteria may have changed.
        inputs = dict(seed=seed, measurements=evidence.files(measurements),
                      code=evidence.digest(REPO / cmd[1]), recipe=evidence.files([REPO / cmd[3], REPO / cmd[5]]),
                      previous=evidence.digest(previous) if previous else None)
        stage = evidence.Stage(a, out / "judgment", "judgment", inputs,
                               [out / "judgment/judgment.json", out / "judgment/report.md"], "review results")
        stage.data["upstream"] = {str(p): evidence.digest(p) for p in measurements}
        stage.resume = False
        stage.begin()
    code = run(cmd).returncode
    if a.card:
        if not stage.finish(code == 0, f"judge exit {code}" if code else "") and not code:
            return 2
    print(f"結果: {out / 'judgment/report.md'}（直しの票は {out / 'judgment/fix-cards'}）")
    if not a.no_board and not a.seeds:
        run([sys.executable, "scripts/quality/unfinished.py"])  # 盤が変わったので、担当のいない不合格を出す（合否には入れない）
    return code


if __name__ == "__main__":
    sys.exit(main())
