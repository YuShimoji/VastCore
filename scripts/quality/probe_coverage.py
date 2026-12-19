#!/usr/bin/env python3
"""品質の自動検査の適用範囲の測定（docs/quality/README.md、quality-kit/1）。

「作り込みが一部の場所にしか効いていない」を数で出す。地形の測定（tools/QualityProbe）が出した
陸のバイオームの面積の割合と、環境パッケージの台帳（docs/02_design/environment-readiness.json）の
探索の世界への組み込み（diveIntegrationStatus）を、対応表 docs/quality/coverage-map.json でつなぎ、
陸の面積のうち作り込んだ見た目が効く割合を出す。

使い方:
  python scripts/quality/probe_coverage.py --terrain <run>/terrain/measurements.json --out <run>/coverage
"""

from __future__ import annotations

import argparse
import json
import sys
from datetime import datetime, timezone
from pathlib import Path


def main(argv=None) -> int:
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("--terrain", type=Path, required=True)
    ap.add_argument("--readiness", type=Path, default=Path("docs/02_design/environment-readiness.json"))
    ap.add_argument("--map", type=Path, default=Path("docs/quality/coverage-map.json"))
    ap.add_argument("--out", type=Path, required=True)
    a = ap.parse_args(argv)

    terrain = json.loads(a.terrain.read_text(encoding="utf-8"))
    readiness = json.loads(a.readiness.read_text(encoding="utf-8"))
    cmap = json.loads(a.map.read_text(encoding="utf-8"))
    status = {b["id"]: b.get("diveIntegrationStatus") for b in readiness.get("biomes", [])}
    weight = cmap["statusWeight"]
    seed = terrain.get("run", {}).get("seed", "")
    subject_root = f"seed{seed}"

    shares = {}
    for m in terrain.get("measurements", []):
        if m["metric"].startswith("coverage.biome_share."):
            shares[m["metric"].split(".")[-1]] = float(m["value"])

    ms = []
    covered = 0.0
    for biome, share in sorted(shares.items(), key=lambda kv: -kv[1]):
        packages = cmap["biomes"].get(biome, [])
        best, best_pkg = 0.0, None
        for pkg in packages:
            w = float(weight.get(status.get(pkg) or "", 0.0))
            if w > best:
                best, best_pkg = w, pkg
        covered += share * best
        where = (f"biome={biome};land_share={share:.3f};packages={'/'.join(packages) or 'なし'};"
                 f"status={'/'.join(str(status.get(p)) for p in packages) or '-'}")
        ms.append({"metric": "coverage.biome_dive_weight", "subject": f"{subject_root}/{biome}",
                   "value": round(best, 3), "unit": "weight", "where": where})
    ms.append({"metric": "coverage.dive_package_share", "subject": subject_root, "value": round(covered, 4),
               "unit": "share", "where": "陸の面積のうち、作り込んだ環境パッケージが探索の世界に入っている割合（部分は半分で数える）"})

    a.out.mkdir(parents=True, exist_ok=True)
    doc = {
        "kit": "quality-kit/1",
        "probe": "vastcore.coverage",
        "probe_version": "1",
        "measured_at": datetime.now(timezone.utc).strftime("%Y-%m-%dT%H:%M:%SZ"),
        "run": {"seed": seed, "terrain": str(a.terrain), "readiness_updated": str(readiness.get("updated", ""))},
        "measurements": ms,
    }
    (a.out / "measurements.json").write_text(json.dumps(doc, ensure_ascii=False, indent=1), encoding="utf-8")
    print(f"作り込みの効く陸の割合 {covered:.1%} → {a.out / 'measurements.json'}")
    return 0


if __name__ == "__main__":
    sys.exit(main())
