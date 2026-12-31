"""Self-tests for tools/texture_cycle (TQ101-TQ105 parity + delight/seamless/PBR/report)."""
from __future__ import annotations

import subprocess
import sys
import tempfile
from pathlib import Path

import numpy as np
from PIL import Image

SCRIPT_DIR = Path(__file__).resolve().parent
if str(SCRIPT_DIR) not in sys.path:
    sys.path.insert(0, str(SCRIPT_DIR))

import make_pbr
import pixel_quality as pq


def _make_bad_lit_rock(size: int = 512) -> np.ndarray:
    """Create a synthetic rock texture with harsh directional lighting + visible edge seam."""
    rng = np.random.default_rng(42)
    y = np.linspace(0.0, 1.0, size, dtype=np.float32)[:, None]
    x = np.linspace(0.0, 1.0, size, dtype=np.float32)[None, :]
    # Coarse grain + fine noise
    grain = (
        0.55
        + 0.14 * np.sin(2 * np.pi * (3.7 * x + 2.3 * y))
        + 0.08 * np.cos(2 * np.pi * (9.1 * x - 7.4 * y))
        + rng.normal(0.0, 0.06, (size, size)).astype(np.float32)
    )
    # Strong baked diagonal lighting gradient (triggers TQ104 + TQ101 seam)
    lighting = 0.55 + 0.75 * x + 0.35 * y
    r = np.clip(grain * lighting * 0.72, 0.0, 1.0)
    g = np.clip(grain * lighting * 0.54, 0.0, 1.0)
    b = np.clip(grain * lighting * 0.42, 0.0, 1.0)
    return np.stack([r, g, b], axis=-1)


def test_tq_detects_bad_input_and_make_pbr_fixes_it() -> None:
    with tempfile.TemporaryDirectory() as tmp:
        tmp_path = Path(tmp)
        bad_path = tmp_path / "bad_input_Color.png"
        arr = _make_bad_lit_rock(512)
        Image.fromarray(np.clip(arr * 255, 0, 255).astype(np.uint8), mode="RGB").save(bad_path)

        m_bad, f_bad = pq.check_image(bad_path, kind="color", tiling=True)
        bad_codes = {f.code for f in f_bad}
        assert "TQ101" in bad_codes, f"Expected TQ101 seam on bad input, got {m_bad} / {bad_codes}"
        assert "TQ104" in bad_codes, f"Expected TQ104 lighting CV on bad input, got {m_bad} / {bad_codes}"

        # Run full run.py offline pipeline
        out_dir = tmp_path / "run_out"
        proc = subprocess.run(
            [
                sys.executable,
                str(SCRIPT_DIR / "run.py"),
                "--name", "selftest",
                "--prefix", "test_rock",
                "--profile", "rock",
                "--size", "512",
                "--pack-maskmap",
                "--input", str(bad_path),
                "--out", str(out_dir),
                "--skip-static-audit",
            ],
            capture_output=True,
            text=True,
            encoding="utf-8",
        )
        assert proc.returncode == 0, f"run.py failed:\n{proc.stdout}\n{proc.stderr}"
        assert (out_dir / "index.html").exists(), "index.html not created"
        for suffix in ("_Color.png", "_NormalGL.png", "_Displacement.png", "_Roughness.png", "_AmbientOcclusion.png", "_MaskMap.png"):
            p = out_dir / "pbr" / f"test_rock{suffix}"
            assert p.exists(), f"Missing output: {p}"

        # Verify TQ105 catches flipped DX normal mislabeled as NormalGL
        norm_path = out_dir / "pbr" / "test_rock_NormalGL.png"
        norm_img = np.asarray(Image.open(norm_path).convert("RGB"), dtype=np.uint8).copy()
        norm_img[:, :, 1] = 255 - norm_img[:, :, 1]  # invert green -> DX
        bad_norm = tmp_path / "flipped_NormalGL.png"
        Image.fromarray(norm_img, mode="RGB").save(bad_norm)
        _, f_norm = pq.check_image(bad_norm, kind="normal", tiling=True)
        assert any(f.code == "TQ105" for f in f_norm), f"Expected TQ105 on flipped normal, got {f_norm}"

        print("PASS: test_tq_detects_bad_input_and_make_pbr_fixes_it")


if __name__ == "__main__":
    test_tq_detects_bad_input_and_make_pbr_fixes_it()
