"""Sky 06, isolated m43 lighting comparison. Use a fresh output folder per run.
Hold the VastCore 空06 visual lease before run/restore. Successful runs self-restore.
Analysis requires numpy, Pillow and ffmpeg. The 8 fps sweep is a parameter test.
python scripts/ridge-light.py run D:/AI-Runs/VastCore/ridge-light06
python scripts/ridge-light.py analyze D:/AI-Runs/VastCore/ridge-light06
"""
import json
import subprocess
import sys
from pathlib import Path

COPY = Path("D:/vcv/VastCore")
MENU = Path("Assets/Scripts/RegionMap/Editor/RegionTerrainViewMenu.cs")
ASSEMBLY = MENU.with_name("Vastcore.RegionMap.Editor.asmdef")
UNITY = Path("C:/Program Files/Unity/Hub/Editor/6000.3.6f1/Editor/Unity.exe")
LEASE = Path("D:/AI-Runs/VastCore/slots/visual.lease.json")
ROOT = Path(__file__).resolve().parents[1]

# Inject into the copied editor only. Keep the normal setup, warmup, views and readback.
PROBE = """
                    if (!emptySky) steps.Add(() =>
                    {
                        const string shadow = "_RegionCloudShadowParams", fog = "_RegionFogParams";
                        Vector4 s = Shader.GetGlobalVector(shadow), f = Shader.GetGlobalVector(fog);
                        var air = Array.Find(UnityEngine.Object.FindObjectsByType<Volume>(FindObjectsSortMode.None),
                            v => v.sharedProfile != null && v.sharedProfile.name.StartsWith("Region Atmosphere "));
                        if (air == null || !air.sharedProfile.TryGet<UnityEngine.Rendering.Universal.ColorAdjustments>(out var color))
                            throw new InvalidOperationException("Missing ridge exposure");
                        float ev = color.postExposure.value;
                        if (QualitySettings.activeColorSpace != ColorSpace.Linear || RegionWeatherMaker.CoverMax != 0.8f || s.x != 0)
                            throw new InvalidOperationException("Unexpected ridge defaults");
                        Debug.Log($"[Ridge] {folder} {view.Name} Linear coverMax={RegionWeatherMaker.CoverMax} EV={ev} fog={f.ToString("F6")} shadow={s.ToString("F6")} shape={Shader.GetGlobalVector("_RegionCloudShadowShape")}");
                        void Shot(string tag) => Capture(camera, folder, view.Name + "-" + tag + ".png");
                        try
                        {
                            var test = s;
                            test.x = 0.3f;
                            Shader.SetGlobalVector(shadow, test);
                            Shot("shadow");
                            if (view.Name == "mid")
                            {
                                // A deterministic offset sweep, not elapsed game time or the m43 wind speed.
                                for (int i = 0; i < 25; i++)
                                {
                                    test.z = s.z + 4 * i;
                                    Shader.SetGlobalVector(shadow, test);
                                    Shot("sweep-" + i.ToString("D2"));
                                }
                            }
                            Shader.SetGlobalVector(shadow, s);
                            Shader.SetGlobalVector(fog, Vector4.zero);
                            Shot("no-haze");
                            Shader.SetGlobalVector(fog, f);
                            color.postExposure.value = 0;
                            Shot("zero-ev");
                        }
                        finally
                        {
                            color.postExposure.value = ev;
                            Shader.SetGlobalVector(fog, f);
                            Shader.SetGlobalVector(shadow, s);
                        }
                        Shot("restored");
                    });
"""


def instrument(source):
    def edit(old, new):
        nonlocal source
        if source.count(old) != 1:
            raise ValueError(old)
        source = source.replace(old, new)
    loop = "foreach (string presetName in presets)"
    edit(loop, "foreach (bool emptySky in new[] { false, true })\n            " + loop)
    edit("RegionLookSky.Use(camera, look, atmosphere, cloudTime);",
         "RegionLookSky.Use(camera, look, atmosphere, cloudTime, emptySky ? (float?)0f : null);")
    head, body = source.split(loop)
    source = body
    edit("Path.Combine(output, atmosphere.Name)", 'Path.Combine(output, atmosphere.Name + (emptySky ? "-empty" : ""))')
    shot = 'steps.Add(() => Capture(camera, folder, "look-" + view.Name + ".png"));'
    edit(shot, shot + PROBE)
    return head + loop + source


def check_idle():
    if json.loads(LEASE.read_text(encoding="utf-8-sig"))["holder"] != "VastCore 空06":
        raise RuntimeError("Acquire visual first")
    lock = COPY / "Temp/UnityLockfile"
    if lock.exists():
        subprocess.run(["pwsh", "-NoProfile", "-Command",
                        f"$ErrorActionPreference='Stop'; [IO.File]::Open('{lock}','Open','Read','None').Dispose()"],
                       check=True)


def restore(out):
    check_idle()
    backup = out / "before"
    if not (backup / MENU).is_file():
        raise RuntimeError("No backup for this run")
    for original in backup.rglob("*"):
        if original.is_file():
            target = COPY / original.relative_to(backup)
            data = original.read_bytes()
            if target.read_bytes() != data:
                target.write_bytes(data)
            if target.read_bytes() != data:
                raise RuntimeError(target)
    print("Verified", len([p for p in backup.rglob("*") if p.is_file()]), "files")


def run(out):
    check_idle()
    backup = out / "before"
    source = (ROOT / MENU).read_text(encoding="utf-8-sig")
    if source != (COPY / MENU).read_text(encoding="utf-8-sig"):
        raise RuntimeError("Editor source differs")
    patched = instrument(source)
    backup.mkdir(parents=True)
    for path in [COPY / MENU, COPY / ASSEMBLY, COPY / "Packages/packages-lock.json", *(COPY / "ProjectSettings").rglob("*")]:
        if path.is_file():
            save = backup / path.relative_to(COPY)
            save.parent.mkdir(parents=True, exist_ok=True)
            save.write_bytes(path.read_bytes())
    try:
        assembly = json.loads((COPY / ASSEMBLY).read_text(encoding="utf-8-sig"))
        for ref in ("Unity.RenderPipelines.Core.Runtime", "Unity.RenderPipelines.Universal.Runtime"):
            if ref not in assembly["references"]:
                assembly["references"].append(ref)
        (COPY / ASSEMBLY).write_text(json.dumps(assembly), encoding="utf-8")
        (COPY / MENU).write_text(patched, encoding="utf-8")
        subprocess.run([UNITY, "-batchmode", "-projectPath", COPY, "-executeMethod",
                        "Vastcore.RegionMap.Editor.RegionTerrainViewMenu.CaptureFromCommandLine",
                        "-regionOut", out, "-lookPreset", "clear,golden", "-lookSky", "weathermaker",
                        "-cloudTime", "260", "-sunView", "true", "-logFile", out / "unity.log"],
                       creationflags=subprocess.CREATE_NO_WINDOW, check=True)
    finally:
        restore(out)


def analyze(out):
    """Compare display luma in fixed m43 mid-view windows. No inferred HDR values."""
    import numpy as np
    from PIL import Image

    boxes = dict(sky=(590, 25, 960, 190), cliff=(663, 339, 890, 460),
                 sunlit=(1210, 325, 1440, 450),
                 shade=(70, 514, 430, 596), floor=(510, 696, 945, 770))

    def read(path):
        with Image.open(path) as image:
            if image.size != (1600, 900):
                raise ValueError(path)
            return np.asarray(image.convert("RGB"), dtype=np.float32) @ np.array(
                [0.2126, 0.7152, 0.0722], dtype=np.float32)

    rows = {}
    for preset in ("clear", "golden"):
        folder = out / preset
        base = read(folder / "look-mid.png")
        cases = {"base": base, "empty": read(out / (preset + "-empty") / "look-mid.png")}
        for tag in ("shadow", "no-haze", "zero-ev", "restored"):
            cases[tag] = read(folder / ("mid-" + tag + ".png"))
        result = {}
        for tag, pixels in cases.items():
            result[tag] = {key: round(float(pixels[y:b, x:r].mean()), 3)
                           for key, (x, y, r, b) in boxes.items()}
            result[tag]["below_ridge_mae"] = round(float(abs(pixels[620:] - base[620:]).mean()), 4)
        steps, cliff_delta = [], []
        x, y, r, b = boxes["sunlit"]
        prev = cases["shadow"]
        for i in range(25):
            frame = read(folder / f"mid-sweep-{i:02}.png")
            steps.append(round(float(abs(frame[620:] - prev[620:]).mean()), 4))
            cliff_delta.append(round(float((frame[y:b, x:r] - base[y:b, x:r]).mean()), 4))
            prev = frame
        result["sweep_mae"] = steps
        result["sweep_sunlit_delta"] = cliff_delta
        for view in ("near", "mid", "far"):
            original = read(folder / f"look-{view}.png")
            for tag in ("restored", "shadow"):
                delta = read(folder / f"{view}-{tag}.png") - original
                result[f"{view}_{tag}_p01_p50_p99"] = np.round(np.percentile(delta, [1, 50, 99]), 3).tolist()
        rows[preset] = result
        movie = out / (preset + ".mp4")
        if not movie.exists():
            subprocess.run(["ffmpeg", "-loglevel", "error", "-framerate", "8", "-i",
                            folder / "mid-sweep-%02d.png", "-c:v", "libx264", "-crf", "14",
                            "-pix_fmt", "yuv420p", "-movflags", "+faststart", movie], check=True)
    (out / "response.json").write_text(json.dumps(dict(boxes=boxes, measurements=rows), indent=2))


if __name__ == "__main__":
    {"run": run, "restore": restore, "analyze": analyze}[sys.argv[1]](Path(sys.argv[2]).resolve())
