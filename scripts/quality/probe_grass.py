#!/usr/bin/env python3
"""通常ダイブの草の葉が、画面で短冊（バラン）に見えないかの測定（C-20261230-1、quality-kit/1）。

葉を間引いて幅を広げると被覆率は保てるが、広げすぎた葉は平たい帯に見える。そこで、各メッシュを
描き始める距離での葉の幅を、1080p・縦の視野62度の画素数で出す。Unity は使わず、寸法を C# から読む。
書式が変わって読めない時は、合格にせず失敗で終える。Unity 側の実メッシュは
RegionOrchardGrassRecipeTests.MiddleAndFarBladesStayThinOnScreen が同じ線で確かめる。

  python scripts/quality/probe_grass.py --out <run>/grass [--commit <sha>]
"""

from __future__ import annotations

import argparse
import json
import math
import re
import sys
from datetime import datetime, timezone
from pathlib import Path

REPO = Path(__file__).resolve().parents[2]
VIEW = Path("Assets/Scripts/RegionMap/View")
SOURCES = [VIEW / "RegionOrchardGrass.Recipe.cs", VIEW / "RegionOrchardGrass.Cereals.cs"]
# 描き始めて全寸になる距離と、置く時の横の倍率の最大（RegionHarvestView.Meadow.cs の TryPose・TryTurf）
BANDS = {"turf": (19.0, 1.4), "panicle": (18.0, 1.26), "clump": (60.0, 1.46)}


def number(pattern: str, text: str, what: str) -> float:
    found = re.findall(pattern, text)
    if len(found) != 1:
        raise ValueError(f"{what} を C# から読めない（{len(found)} 件）")
    return float(found[0])


def widths(recipe: str, cereals: str) -> dict[str, float]:
    """葉の全幅（m）。Clump と Flat の引数は半幅。"""
    half = r"BuildMeadow%s\(uint seed\) =>\s*Clump\(seed,(?:\d+,)?([\d.]+)f,"
    return {
        "turf": 2 * number(half % "Turf", recipe, "BuildMeadowTurf の葉幅"),
        "clump": 2 * number(half % "Clump", recipe, "BuildMeadowClump の葉幅"),
        "panicle": 2 * number(r"float width=\(low\?[\d.]+f:([\d.]+)f\)", cereals, "Understory の葉幅")
        * number(r"new GrassLod\([\d.]+f, ([\d.]+)f\)", recipe, "BuildMeadowPanicleLod の倍率"),
    }


def pixels(width: float, metres: float, scale: float) -> float:
    return width * scale / (2 * metres * math.tan(math.radians(31)) / 1080)


def main(argv=None) -> int:
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("--out", type=Path, required=True)
    ap.add_argument("--commit", default="")
    a = ap.parse_args(argv)
    try:
        found = widths(*((REPO / p).read_text(encoding="utf-8-sig") for p in SOURCES))
    except (OSError, ValueError) as error:
        print(error, file=sys.stderr)
        return 2
    ms = [{"metric": "vegetation.blade_width_px", "subject": f"dive/{name}",
           "value": round(pixels(width, *BANDS[name]), 2), "unit": "px",
           "where": f"mesh={name};width_mm={width * 1000:.1f};from_m={BANDS[name][0]:g}"}
          for name, width in found.items()]
    a.out.mkdir(parents=True, exist_ok=True)
    (a.out / "measurements.json").write_text(json.dumps({
        "kit": "quality-kit/1", "probe": "vastcore.grass", "probe_version": "1",
        "measured_at": datetime.now(timezone.utc).strftime("%Y-%m-%dT%H:%M:%SZ"),
        "run": {"commit": a.commit}, "measurements": ms}, ensure_ascii=False, indent=1), encoding="utf-8")
    print("葉の幅（画素）", " ".join(f"{m['subject']}={m['value']}" for m in ms))
    return 0


if __name__ == "__main__":
    sys.exit(main())
