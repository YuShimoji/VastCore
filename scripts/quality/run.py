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
import re
import subprocess
import sys
from datetime import datetime
from pathlib import Path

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
    a = ap.parse_args(argv)

    stamp = datetime.now().strftime("%Y%m%d-%H%M%S")
    base = Path("D:/AI-Runs/VastCore/quality") if Path("D:/").exists() else REPO / "artifacts" / "quality"
    commit = subprocess.run(["git", "rev-parse", "--short", "HEAD"], cwd=REPO, capture_output=True, text=True).stdout.strip()

    tfm = dotnet_tfm_args()
    if tfm is None:
        return 2
    if run(["dotnet", "build", "tools/QualityProbe", "-c", "Release", "-v", "q", "-nologo", *tfm]).returncode != 0:
        return 2
    dlls = sorted((REPO / "artifacts/quality-probe/bin/Release").glob("net*/QualityProbe.dll"), key=lambda p: p.stat().st_mtime)
    if not dlls:
        print("QualityProbe.dll が見つからない", file=sys.stderr)
        return 2
    if a.seeds:
        root = a.out or base / stamp
        codes = [measure(a, dlls[-1], commit, seed, root / f"seed{seed}") for seed in dict.fromkeys(a.seeds)]
        return max(codes)
    return measure(a, dlls[-1], commit, a.seed, a.out or base / f"{stamp}-seed{a.seed}")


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
    if run(probe).returncode != 0:
        return 2
    measurements = [out / "terrain/measurements.json"]
    if not a.only and run([sys.executable, "scripts/quality/probe_coverage.py", "--terrain", out / "terrain/measurements.json",
            "--out", out / "coverage"]).returncode != 0:
        return 2
    if not a.only:
        measurements.append(out / "coverage/measurements.json")
    if not a.no_assets:
        if run([sys.executable, "scripts/quality/probe_assets.py", "--out", out / "assets", "--commit", commit]).returncode != 0:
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
    code = run(cmd).returncode
    print(f"結果: {out / 'judgment/report.md'}（直しの票は {out / 'judgment/fix-cards'}）")
    return code


if __name__ == "__main__":
    sys.exit(main())
