"""End-to-end Nano Banana -> PBR maps -> DS-012 audit -> Unity visual-loop report runner.

Examples:
  # Offline test from an existing image
  python tools/texture_cycle/run.py --name loose-rock-test --prefix loose_rock_sandstone \\
      --profile rock --input path/to/source.jpg --out D:/AI-Runs/VastCore/texture-cycle/loose-rock-test

  # Full Nano Banana generation -> install to Assets -> static audit -> visual-loop -> HTML report
  python tools/texture_cycle/run.py --name loose-rock --prefix loose_rock_sandstone \\
      --profile rock --tile-metres 2.0 \\
      --prompt "weathered red-tan desert sandstone loose rock surface, rough fractured grain and small pits" \\
      --install-dir Assets/Resources/RegionMap3D/Surfaces/LooseRock --terrain-surface-source \\
      --visual-loop --place slope49
"""
from __future__ import annotations

import argparse
import json
import shutil
import subprocess
import sys
from pathlib import Path

REPO = Path(__file__).resolve().parents[2]
SCRIPT_DIR = Path(__file__).resolve().parent
IMAGE_MODELING_DIR = REPO / "tools" / "image_modeling"

for p in (SCRIPT_DIR, IMAGE_MODELING_DIR):
    if str(p) not in sys.path:
        sys.path.insert(0, str(p))

import build_report
import make_pbr

TEXTURE_PROMPT_PREFIX = (
    "Seamless tileable PBR albedo material texture, top-down 90-degree orthographic macro view, "
    "perfectly flat diffuse overcast lighting, zero directional shadows, zero specular highlights, "
    "uniform scale across entire square frame, photorealistic surface scan: "
)
TEXTURE_PROMPT_SUFFIX = (
    ". No horizon, no sky, no perspective distortion, no vignette, no cast shadows, edge-to-edge uniform detail."
)


def build_texture_prompt(user_prompt: str) -> str:
    return f"{TEXTURE_PROMPT_PREFIX}{user_prompt.strip()}{TEXTURE_PROMPT_SUFFIX}"


def run_static_audit(repo_root: Path) -> dict:
    script = repo_root / "scripts" / "check_textures_lite.py"
    if not script.exists():
        return {"exit_code": -1, "summary": "check_textures_lite.py not found"}
    proc = subprocess.run(
        [sys.executable, str(script), "--root", str(repo_root)],
        capture_output=True,
        text=True,
        encoding="utf-8",
        errors="replace",
    )
    out = (proc.stdout or "") + ("\n" + proc.stderr if proc.stderr else "")
    return {"exit_code": proc.returncode, "summary": out.strip()[-2000:]}


def run_visual_loop(repo_root: Path, name: str, place: str, after_only: bool = False) -> tuple[int, Path]:
    script = repo_root / "scripts" / "visual-loop.ps1"
    cmd = ["pwsh", "-NoProfile", "-File", str(script), "-Name", name, "-Place", place]
    if after_only:
        cmd.append("-AfterOnly")
    proc = subprocess.run(cmd, cwd=str(repo_root))
    vl_dir = Path(f"D:/AI-Runs/VastCore/visual-loop/{name}/{place}")
    return proc.returncode, vl_dir


def main(argv: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--name", required=True, help="Run name (used for report & visual-loop output)")
    parser.add_argument("--prefix", required=True, help="Output file prefix (e.g. loose_rock_sandstone)")
    parser.add_argument("--profile", default="rock", choices=sorted(make_pbr.PROFILES))
    parser.add_argument("--size", type=int, default=1024)
    parser.add_argument("--tile-metres", type=float, default=2.0)
    parser.add_argument("--no-tiling", action="store_true")
    parser.add_argument("--emit-metallic", action="store_true")
    parser.add_argument("--pack-maskmap", action="store_true")
    parser.add_argument("--input", type=Path, default=None, help="Existing source image (skips Nano Banana)")
    parser.add_argument("--prompt", default="", help="Material description for Nano Banana 1:1 generation")
    parser.add_argument("--refs", type=Path, nargs="*", default=[], help="Optional reference images for Nano Banana")
    parser.add_argument("--out", type=Path, default=None, help="Work/report dir (default D:/AI-Runs/VastCore/texture-cycle/<name>)")
    parser.add_argument("--install-dir", type=Path, default=None, help="Install generated PBR files into this repo dir")
    parser.add_argument("--terrain-surface-source", action="store_true", help="Write 32px source .meta for RegionSurfaceImport")
    parser.add_argument("--skip-static-audit", action="store_true")
    parser.add_argument("--visual-loop", action="store_true", help="Run scripts/visual-loop.ps1 after install")
    parser.add_argument("--place", default="slope49")
    parser.add_argument("--after-only", action="store_true")
    args = parser.parse_args(argv)

    out_dir = args.out or Path(f"D:/AI-Runs/VastCore/texture-cycle/{args.name}")
    out_dir.mkdir(parents=True, exist_ok=True)
    stage_dir = out_dir / "pbr"

    # 1. Source image (existing or Nano Banana via plates.py)
    if args.input is not None:
        source_path = args.input.resolve()
        if not source_path.exists():
            raise FileNotFoundError(f"Input image not found: {source_path}")
    else:
        if not args.prompt.strip():
            raise ValueError("Either --input or --prompt must be provided.")
        import plates

        full_prompt = build_texture_prompt(args.prompt)
        source_path = plates.generate(
            out_dir / "plates",
            name=args.prefix,
            prompt=full_prompt,
            refs=args.refs,
            aspect="1:1",
        )

    # 2. Generate PBR set + offline TQ101-TQ105 gate
    pbr_res = make_pbr.build_pbr_set(
        input_path=source_path,
        out_dir=stage_dir,
        prefix=args.prefix,
        profile_name=args.profile,
        size=args.size,
        tiling=not args.no_tiling,
        emit_metallic=args.emit_metallic,
        pack_maskmap=args.pack_maskmap,
        write_meta=False,
        write_manifest=False,
        tile_metres=args.tile_metres,
        notes=f"Generated via texture_cycle ({args.name})",
    )
    (out_dir / "pbr-result.json").write_text(json.dumps(pbr_res, ensure_ascii=False, indent=2), encoding="utf-8")

    # 3. Optional install into Assets/... with DS-012 .meta and texture-source.json
    if args.install_dir is not None:
        install_dir = args.install_dir if args.install_dir.is_absolute() else (REPO / args.install_dir)
        install_dir.mkdir(parents=True, exist_ok=True)
        installed_files = {}
        for kind, src_str in pbr_res["files"].items():
            src = Path(src_str)
            dst = install_dir / src.name
            shutil.copyfile(src, dst)
            make_pbr.write_meta_if_missing(
                dst,
                kind=kind,
                clamp=args.no_tiling,
                terrain_surface_source=args.terrain_surface_source,
            )
            installed_files[kind] = str(dst).replace("\\", "/")
        make_pbr.upsert_texture_source_manifest(
            install_dir,
            prefix=args.prefix,
            tile_metres=args.tile_metres,
            notes=f"Generated via tools/texture_cycle/run.py ({args.name})",
        )
        pbr_res["installed_files"] = installed_files

    # 4. Optional DS-012 static audit
    static_audit = None
    if not args.skip_static_audit and args.install_dir is not None:
        static_audit = run_static_audit(REPO)

    # 5. Optional Unity visual-loop
    vl_dir = None
    vl_code = 0
    if args.visual_loop:
        vl_code, vl_dir = run_visual_loop(REPO, name=f"tex-{args.name}", place=args.place, after_only=args.after_only)

    # 6. Build HTML confirmation report
    report_path = build_report.render_report(
        out_html=out_dir / "index.html",
        title=f"Texture Cycle Report: {args.name} ({args.prefix})",
        source_image=source_path,
        pbr_result=pbr_res,
        static_audit=static_audit,
        visual_loop_dir=vl_dir,
    )
    summary = {
        "name": args.name,
        "source": str(source_path).replace("\\", "/"),
        "pbr_passed": pbr_res["passed"],
        "findings": len(pbr_res["findings"]),
        "static_audit_exit": None if static_audit is None else static_audit["exit_code"],
        "visual_loop_exit": vl_code if args.visual_loop else None,
        "report": str(report_path).replace("\\", "/"),
    }
    print(json.dumps(summary, ensure_ascii=False, indent=2))
    ok = pbr_res["passed"] and (static_audit is None or static_audit["exit_code"] == 0) and (vl_code == 0)
    return 0 if ok else 1


if __name__ == "__main__":
    raise SystemExit(main())
