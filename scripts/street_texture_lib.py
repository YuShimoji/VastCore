"""Shared helpers for the stage 9 street surfaces and street prop bakes (numpy + Pillow only).

Periodic noise is made by filtering white noise in the frequency domain, so every field tiles without a seam.
Sizes are in pixels; the callers keep 512 px per metre unless they say otherwise.
Also writes Unity TextureImporter .meta files (texture-rules.json `art` zone: sRGB by kind, Normal map type,
mipmaps, compression) with a GUID derived from the asset path, so a rebuild keeps the same GUID.
"""

import hashlib
import json
from pathlib import Path

import numpy as np
from PIL import Image

# ---------------------------------------------------------------- noise


def _freq(shape, aniso=(1.0, 1.0)):
    """Frequency radius. aniso = relative frequency scale per axis (x, y): a small value makes features
    longer along that axis, e.g. (0.06, 1) gives streaks about 16x longer along x than along y."""
    h, w = shape
    fy = np.fft.fftfreq(h)[:, None] / aniso[1]
    fx = np.fft.fftfreq(w)[None, :] / aniso[0]
    return np.sqrt(fx * fx + fy * fy)


def _norm(a):
    a = a - a.mean()
    s = a.std()
    return (a / s if s > 1e-9 else a).astype(np.float32)


def blobs(shape, rng, feature_px, aniso=(1.0, 1.0)):
    """Periodic gaussian-filtered noise with features about feature_px across; zero mean, unit std."""
    f = _freq(shape, aniso)
    spec = np.fft.fft2(rng.standard_normal(shape)) * np.exp(-(f * feature_px) ** 2 * 4.0)
    return _norm(np.real(np.fft.ifft2(spec)))


def fbm(shape, rng, largest_px, smallest_px=2.0, beta=1.0, aniso=(1.0, 1.0)):
    """Periodic 1/f^beta noise between the two feature sizes."""
    f = _freq(shape, aniso)
    f[0, 0] = 1.0
    amp = f ** (-beta)
    amp *= 1.0 - np.exp(-(f * largest_px) ** 2)  # cut the very low frequencies
    amp *= np.exp(-(f * smallest_px / 2.0) ** 2)
    amp[0, 0] = 0.0
    return _norm(np.real(np.fft.ifft2(np.fft.fft2(rng.standard_normal(shape)) * amp)))


def blur(a, px):
    """Periodic gaussian blur (px = sigma)."""
    f = _freq(a.shape)
    return np.real(np.fft.ifft2(np.fft.fft2(a) * np.exp(-2.0 * (np.pi * f * px) ** 2))).astype(np.float32)


def voronoi(shape, rng, cell_px):
    """Periodic jittered-grid Voronoi. Returns (F1 distance px, F2 - F1 px, cell id random 0..1)."""
    h, w = shape
    ny, nx = max(1, int(round(h / cell_px))), max(1, int(round(w / cell_px)))
    cy, cx = h / ny, w / nx
    jit = rng.random((ny, nx, 2)).astype(np.float32)
    ids = rng.random((ny, nx)).astype(np.float32)
    yy, xx = np.mgrid[0:h, 0:w].astype(np.float32)
    gy, gx = (yy // cy).astype(np.int32), (xx // cx).astype(np.int32)
    d1 = np.full(shape, 1e9, np.float32)
    d2 = np.full(shape, 1e9, np.float32)
    cid = np.zeros(shape, np.float32)
    for dy in (-1, 0, 1):
        for dx in (-1, 0, 1):
            ny_ = (gy + dy) % ny
            nx_ = (gx + dx) % nx
            py = (gy + dy + jit[ny_, nx_, 0]) * cy
            px = (gx + dx + jit[ny_, nx_, 1]) * cx
            d = np.sqrt((yy - py) ** 2 + (xx - px) ** 2)
            closer = d < d1
            d2 = np.where(closer, d1, np.minimum(d2, d))
            cid = np.where(closer, ids[ny_, nx_], cid)
            d1 = np.where(closer, d, d1)
    return d1, d2 - d1, cid


def smooth(e0, e1, x):
    t = np.clip((x - e0) / (e1 - e0), 0.0, 1.0)
    return t * t * (3.0 - 2.0 * t)


def pct(a, q):
    return float(np.percentile(a, q))


def lerp(a, b, t):
    t = np.asarray(t, np.float32)
    if np.ndim(a) and np.asarray(a).shape[-1:] == (3,) and t.ndim == 2:
        t = t[..., None]
    return a + (np.asarray(b, np.float32) - a) * t


def srgb(rgb255):
    """sRGB 0..255 triple -> float array 0..1 (kept in sRGB; albedo images are stored as sRGB)."""
    return np.asarray(rgb255, np.float32) / 255.0


def colour_field(shape, base, var):
    """Constant colour image (h, w, 3) from an sRGB triple, multiplied by a per-pixel factor var (h, w)."""
    return np.clip(srgb(base)[None, None, :] * var[..., None], 0, 1).astype(np.float32)


def normal_from_height(h_m, px_per_m, strength=1.0, periodic=True):
    """Height in metres -> OpenGL (Y up) tangent normal, RGB 0..1."""
    if periodic:
        dx = (np.roll(h_m, -1, 1) - np.roll(h_m, 1, 1)) * 0.5 * px_per_m
        drow = (np.roll(h_m, -1, 0) - np.roll(h_m, 1, 0)) * 0.5 * px_per_m
    else:
        dx = np.gradient(h_m, axis=1) * px_per_m
        drow = np.gradient(h_m, axis=0) * px_per_m
    nx, ny = -dx * strength, drow * strength  # image rows run down, V runs up: dh/dv = -dh/drow
    nz = np.ones_like(nx)
    inv = 1.0 / np.sqrt(nx * nx + ny * ny + nz * nz)
    return np.stack([nx * inv, ny * inv, nz * inv], -1) * 0.5 + 0.5


def cavity_ao(h_m, px, depth_m, floor=0.55):
    """Ambient occlusion from how far a pixel sits below its blurred neighbourhood."""
    d = blur(h_m, px) - h_m
    return np.clip(1.0 - np.maximum(d, 0) / depth_m, floor, 1.0).astype(np.float32)


# ---------------------------------------------------------------- images


def to8(a):
    return (np.clip(a, 0, 1) * 255.0 + 0.5).astype(np.uint8)


def save(path, a, quality=92):
    path = Path(path)
    path.parent.mkdir(parents=True, exist_ok=True)
    arr = to8(a)
    im = Image.fromarray(arr) if arr.ndim == 2 else Image.fromarray(arr, "RGBA" if arr.shape[2] == 4 else "RGB")
    if path.suffix.lower() in (".jpg", ".jpeg"):
        im.convert("L" if arr.ndim == 2 else "RGB").save(path, quality=quality, subsampling=0)
    else:
        im.save(path, optimize=True)
    return path


def resize(a, size_wh, normal=False):
    """Resample a float image to (w, h); normals are renormalised."""
    arr = to8(a)
    im = Image.fromarray(arr)
    out = np.asarray(im.resize(size_wh, Image.Resampling.LANCZOS), np.float32) / 255.0
    if normal:
        v = out * 2.0 - 1.0
        v /= np.maximum(np.linalg.norm(v, axis=-1, keepdims=True), 1e-6)
        out = v * 0.5 + 0.5
    return out


def pot(n):
    p = 1
    while p < n:
        p *= 2
    return p


# ---------------------------------------------------------------- Unity meta

KIND_SUFFIX = {
    "Color": ("color", True, False), "NormalGL": ("normal", False, True), "Roughness": ("roughness", False, False),
    "AmbientOcclusion": ("occlusion", False, False), "Opacity": ("mask", False, False),
    "Metallic": ("metallic", False, False), "MetallicSmoothness": ("metallic", False, False),
}


def guid_for(rel_path):
    return hashlib.md5(("vastcore-asset:" + rel_path.replace("\\", "/")).encode("utf-8")).hexdigest()


def texture_meta(guid, srgb_on, normal, clamp, alpha_transparent, max_size):
    return f"""fileFormatVersion: 2
guid: {guid}
TextureImporter:
  internalIDToNameTable: []
  externalObjects: {{}}
  serializedVersion: 13
  mipmaps:
    mipMapMode: 0
    enableMipMap: 1
    sRGBTexture: {1 if srgb_on else 0}
    linearTexture: 0
    fadeOut: 0
    borderMipMap: 0
    mipMapsPreserveCoverage: 0
    alphaTestReferenceValue: 0.5
    mipMapFadeDistanceStart: 1
    mipMapFadeDistanceEnd: 3
  bumpmap:
    convertToNormalMap: 0
    externalNormalMap: 0
    heightScale: 0.25
    normalMapFilter: 0
    flipGreenChannel: 0
  isReadable: 0
  streamingMipmaps: 0
  streamingMipmapsPriority: 0
  vTOnly: 0
  ignoreMipmapLimit: 0
  grayScaleToAlpha: 0
  generateCubemap: 6
  cubemapConvolution: 0
  seamlessCubemap: 0
  textureFormat: 1
  maxTextureSize: 2048
  textureSettings:
    serializedVersion: 2
    filterMode: 1
    aniso: 4
    mipBias: 0
    wrapU: {1 if clamp else 0}
    wrapV: {1 if clamp else 0}
    wrapW: 0
  nPOTScale: 1
  lightmap: 0
  compressionQuality: 50
  spriteMode: 0
  spriteExtrude: 1
  spriteMeshType: 1
  alignment: 0
  spritePivot: {{x: 0.5, y: 0.5}}
  spritePixelsToUnits: 100
  spriteBorder: {{x: 0, y: 0, z: 0, w: 0}}
  spriteGenerateFallbackPhysicsShape: 1
  alphaUsage: {1 if alpha_transparent else 0}
  alphaIsTransparency: {1 if alpha_transparent else 0}
  spriteTessellationDetail: -1
  textureType: {1 if normal else 0}
  textureShape: 1
  singleChannelComponent: 0
  flipbookRows: 1
  flipbookColumns: 1
  maxTextureSizeSet: 0
  compressionQualitySet: 0
  textureFormatSet: 0
  ignorePngGamma: 0
  applyGammaDecoding: 0
  swizzle: 50462976
  cookieLightType: 0
  platformSettings:
  - serializedVersion: 4
    buildTarget: DefaultTexturePlatform
    maxTextureSize: {max_size}
    resizeAlgorithm: 0
    textureFormat: -1
    textureCompression: 1
    compressionQuality: 50
    crunchedCompression: 0
    allowsAlphaSplitting: 0
    overridden: 0
    ignorePlatformSupport: 0
    androidETC2FallbackOverride: 0
    forceMaximumCompressionQuality_BC6H_BC7: 0
  spriteSheet:
    serializedVersion: 2
    sprites: []
    outline: []
    customData:
    physicsShape: []
    bones: []
    spriteID:
    internalID: 0
    vertices: []
    indices:
    edges: []
    weights: []
    secondaryTextures: []
    spriteCustomMetadata:
      entries: []
    nameFileIdTable: {{}}
  mipmapLimitGroupName:
  pSDRemoveMatte: 0
  userData:
  assetBundleName:
  assetBundleVariant:
"""


def default_meta(guid, folder=False):
    if folder:
        return f"fileFormatVersion: 2\nguid: {guid}\nfolderAsset: yes\nDefaultImporter:\n  externalObjects: {{}}\n  userData: \n  assetBundleName: \n  assetBundleVariant: \n"
    return f"fileFormatVersion: 2\nguid: {guid}\nTextScriptImporter:\n  externalObjects: {{}}\n  userData: \n  assetBundleName: \n  assetBundleVariant: \n"


def write_meta(repo, path, clamp=False, overwrite=False):
    """Write a .meta beside an asset under repo/Assets (textures by name suffix, json as text, folders)."""
    repo, path = Path(repo), Path(path)
    rel = path.resolve().relative_to(repo.resolve()).as_posix()
    meta = Path(str(path) + ".meta")
    if meta.exists() and not overwrite:
        return meta
    g = guid_for(rel)
    if path.is_dir():
        text = default_meta(g, folder=True)
    elif path.suffix.lower() in (".png", ".jpg", ".jpeg", ".tga"):
        stem = path.stem
        kind = next((k for k in KIND_SUFFIX if stem.endswith("_" + k)), "Color")
        _, srgb_on, normal = KIND_SUFFIX[kind]
        with Image.open(path) as im:
            size = max(im.size)
            has_alpha = im.mode == "RGBA"
        text = texture_meta(g, srgb_on, normal, clamp, has_alpha and kind == "Color", min(2048, pot(size)))
    else:
        text = default_meta(g)
    meta.write_text(text, encoding="utf-8", newline="\n")
    return meta


def ensure_folder_metas(repo, path):
    """Write folder .meta files from path up to (not including) Assets."""
    repo, p = Path(repo).resolve(), Path(path).resolve()
    while p != repo / "Assets" and repo in p.parents:
        if not Path(str(p) + ".meta").exists():
            write_meta(repo, p)
        p = p.parent


def write_json(path, data):
    path = Path(path)
    path.parent.mkdir(parents=True, exist_ok=True)
    path.write_text(json.dumps(data, indent=2, ensure_ascii=False) + "\n", encoding="utf-8", newline="\n")
    return path
