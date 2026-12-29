#!/usr/bin/env python3
"""品質の自動検査の適用範囲の測定（docs/quality/README.md、quality-kit/1）。

「作り込みが一部の場所にしか効いていない」を数で出す。地形の測定（tools/QualityProbe）が出した
陸のバイオームの面積の割合と、環境パッケージの台帳（docs/02_design/environment-readiness.json）の
探索の世界への組み込み（diveIntegrationStatus）を、対応表 docs/quality/coverage-map.json でつなぎ、
陸の面積のうち作り込んだ見た目が効く割合を出す。

組み込んだだけでは数えない。受け持ちの部品（objects・textures・shaders）が全部 meets_target で、
未解決の指摘（complaints.json の assets）に当たる部品を使っていない時だけ数える
（台帳の qualityRule、本人の指摘 C-20261230-2）。組み込みだけの割合は dive_integrated_share に分けて出す。

使い方:
  python scripts/quality/probe_coverage.py --terrain <run>/terrain/measurements.json --out <run>/coverage
"""

from __future__ import annotations

import argparse
import json
import sys
from datetime import datetime, timezone
from pathlib import Path


def held_back(biome: dict, complaints: list[dict]) -> str:
    """数えない理由。数えてよければ空文字。"""
    for name, part in (biome.get("parts") or {}).items():
        used = " ".join(part.get("existing") or [])
        for c in complaints:
            if c.get("status") == "open" and any(asset in used for asset in c.get("assets", [])):
                return f"{name} が指摘 {c['id']} の素材を使う"
        state = (part.get("quality") or {}).get("status") or "unassessed"
        if state != "meets_target":
            return f"{name} が {state}"
    return "" if biome.get("parts") else "部品の記録が無い"


def main(argv=None) -> int:
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("--terrain", type=Path, required=True)
    ap.add_argument("--readiness", type=Path, default=Path("docs/02_design/environment-readiness.json"))
    ap.add_argument("--map", type=Path, default=Path("docs/quality/coverage-map.json"))
    ap.add_argument("--complaints", type=Path, default=Path("docs/quality/complaints.json"))
    ap.add_argument("--out", type=Path, required=True)
    a = ap.parse_args(argv)

    terrain = json.loads(a.terrain.read_text(encoding="utf-8"))
    readiness = json.loads(a.readiness.read_text(encoding="utf-8"))
    cmap = json.loads(a.map.read_text(encoding="utf-8"))
    status = {b["id"]: b.get("diveIntegrationStatus") for b in readiness.get("biomes", [])}
    complaints = json.loads(a.complaints.read_text(encoding="utf-8"))["complaints"]
    held = {b["id"]: held_back(b, complaints) for b in readiness.get("biomes", [])}
    weight = cmap["statusWeight"]
    seed = terrain.get("run", {}).get("seed", "")
    subject_root = f"seed{seed}"

    shares = {}
    for m in terrain.get("measurements", []):
        if m["metric"].startswith("coverage.biome_share."):
            shares[m["metric"].split(".")[-1]] = float(m["value"])

    ms = []
    covered = integrated = 0.0
    for biome, share in sorted(shares.items(), key=lambda kv: -kv[1]):
        packages = cmap["biomes"].get(biome, [])
        put_in = {pkg: float(weight.get(status.get(pkg) or "", 0.0)) for pkg in packages}
        best = max((w for pkg, w in put_in.items() if not held.get(pkg, "台帳に無い")), default=0.0)
        covered += share * best
        integrated += share * max(put_in.values(), default=0.0)
        why = "/".join(f"{pkg}:{held.get(pkg, '台帳に無い')}" for pkg, w in put_in.items() if w and held.get(pkg, "台帳に無い"))
        where = (f"biome={biome};land_share={share:.3f};packages={'/'.join(packages) or 'なし'};"
                 f"status={'/'.join(str(status.get(p)) for p in packages) or '-'}" + (f";数えない理由={why}" if why else ""))
        ms.append({"metric": "coverage.biome_dive_weight", "subject": f"{subject_root}/{biome}",
                   "value": round(best, 3), "unit": "weight", "where": where})
    ms.append({"metric": "coverage.dive_package_share", "subject": subject_root, "value": round(covered, 4),
               "unit": "share", "where": "陸の面積のうち、品質の判定を通った環境パッケージが探索の世界に入っている割合（部分は半分で数える）"})
    ms.append({"metric": "coverage.dive_integrated_share", "subject": subject_root, "value": round(integrated, 4),
               "unit": "share", "where": "組み込んだだけの割合。品質は問わないので、完成度として報告しない"})

    a.out.mkdir(parents=True, exist_ok=True)
    doc = {
        "kit": "quality-kit/1",
        "probe": "vastcore.coverage",
        "probe_version": "2",
        "measured_at": datetime.now(timezone.utc).strftime("%Y-%m-%dT%H:%M:%SZ"),
        "run": {"seed": seed, "terrain": str(a.terrain), "readiness_updated": str(readiness.get("updated", ""))},
        "measurements": ms,
    }
    (a.out / "measurements.json").write_text(json.dumps(doc, ensure_ascii=False, indent=1), encoding="utf-8")
    print(f"作り込みの効く陸の割合 {covered:.1%}（組み込んだだけなら {integrated:.1%}）→ {a.out / 'measurements.json'}")
    return 0


if __name__ == "__main__":
    sys.exit(main())
