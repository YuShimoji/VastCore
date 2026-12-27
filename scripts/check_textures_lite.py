#!/usr/bin/env python3
"""Pure Python + Pillow texture audit fallback (DS-021 §7.2, VLO-001).

Rule-compatible lightweight counterpart of tools/TextureAudit (C# TextureAuditor).
Checks docs/02_design/texture-rules.json naming, format, dimensions, .meta import
settings (sRGB / Normal map / FlipGreen / maxTextureSize / compression / mipmap /
Read-Write), provenance manifests (texture-source.json), SHA-256 duplicates, and
pixels-per-metre without requiring the .NET SDK.

Usage:
    python scripts/check_textures_lite.py [--root .] [--rules docs/02_design/texture-rules.json] [--out artifacts/texture-audit] [--strict] [--self-test]

Exit codes:
    0 = no error (and no warning when --strict)
    1 = findings detected
    2 = cannot run
"""

from __future__ import annotations

import argparse
import hashlib
import json
import os
import re
import struct
import sys
import tempfile
from dataclasses import dataclass, field
from pathlib import Path
from typing import Callable, Optional

try:
    from PIL import Image
    HAS_PIL = True
except Exception:
    HAS_PIL = False

DEFAULT_RULES_REL = "docs/02_design/texture-rules.json"
TYPE_DEFAULT = 0
TYPE_NORMAL_MAP = 1
TYPE_GUI = 2
TYPE_SPRITE = 8
UNCOMPRESSED_CODE = 0
UNCOMPRESSED_FORMATS = {
    1, 3, 4, 5, 7, 9, 13, 14, 15, 16, 17, 18, 19, 20, 62, 63, 72, 73, 74
}
SEV_ERROR = "error"
SEV_WARNING = "warning"
SEV_INFO = "info"


def normalize_path(path: str) -> str:
    p = (path or "").replace("\\", "/")
    while p.startswith("./"):
        p = p[2:]
    return p


def strip_json_comments_and_trailing_commas(text: str) -> str:
    """Allow //, /* */ comments and trailing commas like System.Text.Json options."""
    out: list[str] = []
    i = 0
    n = len(text)
    in_str = False
    while i < n:
        ch = text[i]
        if in_str:
            out.append(ch)
            if ch == "\\" and i + 1 < n:
                out.append(text[i + 1])
                i += 2
                continue
            if ch == '"':
                in_str = False
            i += 1
            continue
        if ch == '"':
            in_str = True
            out.append(ch)
            i += 1
            continue
        if ch == "/" and i + 1 < n and text[i + 1] == "/":
            while i < n and text[i] != "\n":
                i += 1
            continue
        if ch == "/" and i + 1 < n and text[i + 1] == "*":
            i += 2
            while i + 1 < n and not (text[i] == "*" and text[i + 1] == "/"):
                i += 1
            i += 2
            continue
        out.append(ch)
        i += 1
    cleaned = "".join(out)
    return re.sub(r",\s*([}\]])", r"\1", cleaned)


def load_json_relaxed(path: Path) -> dict:
    raw = path.read_text(encoding="utf-8-sig")
    return json.loads(strip_json_comments_and_trailing_commas(raw))


def glob_match(pattern: str, name: str) -> bool:
    """Match using only * and ? case-insensitively (mirrors TextureManifest.Glob)."""
    p = pattern.lower()
    s = name.lower()
    pi = 0
    si = 0
    star_idx = -1
    match_idx = 0
    while si < len(s):
        if pi < len(p) and (p[pi] == "?" or p[pi] == s[si]):
            pi += 1
            si += 1
        elif pi < len(p) and p[pi] == "*":
            star_idx = pi
            match_idx = si
            pi += 1
        elif star_idx != -1:
            pi = star_idx + 1
            match_idx += 1
            si = match_idx
        else:
            return False
    while pi < len(p) and p[pi] == "*":
        pi += 1
    return pi == len(p)


def power_of_two(v: int) -> bool:
    return v > 0 and (v & (v - 1)) == 0


def mb_str(byte_count: int) -> str:
    return f"{byte_count / (1024.0 * 1024.0):.1f} MB"


def sha256_file(path: Path) -> str:
    h = hashlib.sha256()
    with path.open("rb") as f:
        while True:
            chunk = f.read(65536)
            if not chunk:
                break
            h.update(chunk)
    return h.hexdigest().upper()


def _parse_int(value: str) -> int:
    try:
        return int(value)
    except (TypeError, ValueError):
        return -1


@dataclass
class PlatformFacts:
    target: str = ""
    max_size: int = -1
    fmt: int = -1
    compression: int = -1
    overridden: bool = False


@dataclass
class TextureImportFacts:
    importer: str = ""
    texture_type: int = -1
    srgb: int = -1
    mipmaps: int = -1
    max_size: int = -1
    is_readable: int = -1
    wrap_u: int = -1
    flip_green: int = -1
    alpha_is_transparency: int = -1
    platforms: list[PlatformFacts] = field(default_factory=list)

    @property
    def is_texture_importer(self) -> bool:
        return self.importer == "TextureImporter"

    @property
    def effective_type(self) -> int:
        return TYPE_DEFAULT if self.texture_type < 0 else self.texture_type

    def platform(self, target: str) -> Optional[PlatformFacts]:
        for pf in self.platforms:
            if pf.target == target:
                return pf
        return None

    @property
    def effective_max_size(self) -> int:
        standalone = self.platform("Standalone")
        if standalone and standalone.overridden and standalone.max_size > 0:
            return standalone.max_size
        fallback = self.platform("DefaultTexturePlatform")
        if fallback and fallback.max_size > 0:
            return fallback.max_size
        return self.max_size

    @property
    def is_uncompressed(self) -> bool:
        standalone = self.platform("Standalone")
        if standalone and standalone.overridden and standalone.fmt >= 0:
            return standalone.fmt in UNCOMPRESSED_FORMATS
        if standalone and standalone.overridden and standalone.compression >= 0:
            return standalone.compression == UNCOMPRESSED_CODE
        fallback = self.platform("DefaultTexturePlatform")
        return bool(fallback and fallback.compression == UNCOMPRESSED_CODE)

    @classmethod
    def parse(cls, meta_text: str) -> "TextureImportFacts":
        facts = cls()
        in_platforms = False
        current: Optional[PlatformFacts] = None
        for raw in meta_text.replace("\r\n", "\n").split("\n"):
            if not raw:
                continue
            indent = len(raw) - len(raw.lstrip(" "))
            line = raw[indent:]
            if indent == 0 and line.endswith("Importer:"):
                facts.importer = line[:-1]
                continue
            if indent == 2 and line == "platformSettings:":
                in_platforms = True
                continue
            if in_platforms:
                if indent == 2 and line.startswith("- "):
                    current = PlatformFacts()
                    facts.platforms.append(current)
                    line = line[2:]
                    indent = 4
                elif indent <= 2:
                    in_platforms = False
                    current = None
            colon = line.find(":")
            if colon <= 0:
                continue
            key = line[:colon]
            value = line[colon + 1 :].strip()
            if in_platforms and current is not None:
                if key == "buildTarget":
                    current.target = value
                elif key == "maxTextureSize":
                    current.max_size = _parse_int(value)
                elif key == "textureFormat":
                    current.fmt = _parse_int(value)
                elif key == "textureCompression":
                    current.compression = _parse_int(value)
                elif key == "overridden":
                    current.overridden = _parse_int(value) == 1
                continue
            if key == "textureType":
                facts.texture_type = _parse_int(value)
            elif key == "sRGBTexture":
                facts.srgb = _parse_int(value)
            elif key == "enableMipMap":
                facts.mipmaps = _parse_int(value)
            elif key == "maxTextureSize" and facts.max_size < 0:
                facts.max_size = _parse_int(value)
            elif key == "isReadable":
                facts.is_readable = _parse_int(value)
            elif key == "wrapU":
                facts.wrap_u = _parse_int(value)
            elif key == "flipGreenChannel":
                facts.flip_green = _parse_int(value)
            elif key == "alphaIsTransparency":
                facts.alpha_is_transparency = _parse_int(value)
        return facts


def _read_jpeg_size(b: bytes) -> tuple[int, int]:
    i = 2
    n = len(b)
    while i + 9 < n:
        if b[i] != 0xFF:
            i += 1
            continue
        marker = b[i + 1]
        if marker == 0xFF:
            i += 1
            continue
        if marker == 0xD8 or marker == 0x01 or (0xD0 <= marker <= 0xD7):
            i += 2
            continue
        length = (b[i + 2] << 8) | b[i + 3]
        sof = 0xC0 <= marker <= 0xCF and marker not in (0xC4, 0xC8, 0xCC)
        if sof:
            h = (b[i + 5] << 8) | b[i + 6]
            w = (b[i + 7] << 8) | b[i + 8]
            return (w, h) if (w > 0 and h > 0) else (0, 0)
        if marker == 0xD9 or length < 2:
            return (0, 0)
        i += 2 + length
    return (0, 0)


def read_image_size(path: Path) -> tuple[bool, int, int]:
    ext = path.suffix.lower()
    try:
        if ext == ".tga":
            with path.open("rb") as f:
                b = f.read(18)
            if len(b) >= 18:
                w = b[12] | (b[13] << 8)
                h = b[14] | (b[15] << 8)
                if w > 0 and h > 0:
                    return True, w, h
        else:
            with path.open("rb") as f:
                b = f.read(1 << 20)
            if len(b) >= 24 and b[:4] == b"\x89PNG":
                w = struct.unpack(">I", b[16:20])[0]
                h = struct.unpack(">I", b[20:24])[0]
                if w > 0 and h > 0:
                    return True, w, h
            if len(b) >= 4 and b[0] == 0xFF and b[1] == 0xD8:
                w, h = _read_jpeg_size(b)
                if w > 0 and h > 0:
                    return True, w, h
            if len(b) >= 26 and b[:4] == b"8BPS":
                h = struct.unpack(">I", b[14:18])[0]
                w = struct.unpack(">I", b[18:22])[0]
                if w > 0 and h > 0:
                    return True, w, h
            if len(b) >= 26 and b[:2] == b"BM":
                w = abs(struct.unpack("<i", b[18:22])[0])
                h = abs(struct.unpack("<i", b[22:26])[0])
                if w > 0 and h > 0:
                    return True, w, h
    except OSError:
        return False, 0, 0

    if HAS_PIL:
        try:
            with Image.open(path) as img:
                w, h = img.size
                if w > 0 and h > 0:
                    return True, int(w), int(h)
        except Exception:
            pass
    return False, 0, 0


def validate_rules(rules: dict) -> list[str]:
    problems: list[str] = []
    if rules.get("version") != 1:
        problems.append(f"version は 1 だけを読める: {rules.get('version')}")
    if not rules.get("manifestName"):
        problems.append("manifestName が空")
    if not rules.get("extensions"):
        problems.append("extensions が空")
    if not rules.get("kinds"):
        problems.append("kinds が空")
    zones = rules.get("zones") or []
    if not zones:
        problems.append("zones が空")
    else:
        has_root = False
        for z in zones:
            zp = z.get("path") or ""
            if zp == "Assets/":
                has_root = True
            if not zp.endswith("/"):
                problems.append(f"zone {z.get('name')} の path は / で終える: {zp}")
            if z.get("status") not in ("active", "legacy", "ignored"):
                problems.append(f"zone {z.get('name')} の status が不明: {z.get('status')}")
        if not has_root:
            problems.append("Assets/ の zone（残りの全部）が無い")
    return problems


def is_excluded(rules: dict, rel: str) -> bool:
    p = normalize_path(rel).lower()
    for prefix in rules.get("exclude") or []:
        if p.startswith(prefix.lower()):
            return True
    return False


def is_texture_file(rules: dict, rel: str) -> bool:
    ext = Path(rel).suffix.lstrip(".").lower()
    return ext in {e.lower() for e in (rules.get("extensions") or [])}


def zone_for(rules: dict, rel: str) -> Optional[dict]:
    p = normalize_path(rel).lower()
    best: Optional[dict] = None
    best_len = -1
    for z in rules.get("zones") or []:
        zp = (z.get("path") or "").lower()
        if zp and p.startswith(zp) and len(zp) > best_len:
            best = z
            best_len = len(zp)
    return best


def classify_kind(rules: dict, file_name: str) -> Optional[dict]:
    stem = Path(file_name).stem.lower()
    tokens = re.split(r"[_\- .]", stem)
    for k in rules.get("kinds") or []:
        for part in k.get("contains") or []:
            if part in stem:
                return k
        token_set = set(k.get("tokens") or [])
        for tok in tokens:
            if tok in token_set:
                return k
    return None


def find_license(rules: dict, lic_id: Optional[str]) -> Optional[dict]:
    if not lic_id:
        return None
    for lic in rules.get("licenses") or []:
        if lic.get("id") == lic_id:
            return lic
    return None


def zone_allows_format(zone: dict, file_name: str) -> bool:
    fmts = zone.get("formats") or []
    if not fmts:
        return True
    ext = Path(file_name).suffix.lstrip(".").lower()
    return ext in {f.lower() for f in fmts}


def zone_is_generated(zone: dict, file_name: str) -> bool:
    gens = zone.get("generatedNames") or []
    if not gens:
        return False
    return Path(file_name).stem.lower() in {g.lower() for g in gens}


def manifest_set_for(manifest: dict, file_name: str) -> Optional[dict]:
    for s in manifest.get("sets") or []:
        patterns = s.get("files") or ["*"]
        for pat in patterns:
            if glob_match(pat, file_name):
                return s
    return None


def estimate_bytes(width: int, height: int, import_max: int, facts: TextureImportFacts) -> int:
    w = float(width)
    h = float(height)
    if import_max > 0 and max(w, h) > import_max:
        scale = import_max / max(w, h)
        w *= scale
        h *= scale
    bpp = 32.0 if facts.is_uncompressed else 8.0
    total = w * h * bpp / 8.0
    if facts.mipmaps != 0:
        total *= 4.0 / 3.0
    return int(total)


class AuditResult:
    def __init__(self, rules_path: str) -> None:
        self.rules_path = rules_path
        self.scanned = 0
        self.errors = 0
        self.warnings = 0
        self.infos = 0
        self.estimated_bytes = 0
        self.estimated_resources_bytes = 0
        self.findings: list[dict] = []
        self.records: list[dict] = []

    def add(self, code: str, severity: str, path: str, message: str) -> None:
        self.findings.append({
            "code": code,
            "severity": severity,
            "path": path,
            "message": message,
        })

    def count(self) -> None:
        self.errors = sum(1 for f in self.findings if f["severity"] == SEV_ERROR)
        self.warnings = sum(1 for f in self.findings if f["severity"] == SEV_WARNING)
        self.infos = sum(1 for f in self.findings if f["severity"] == SEV_INFO)

    def summary(self) -> str:
        self.count()
        return (
            f"texture audit (lite): {self.scanned} 枚、error {self.errors}・warning {self.warnings}・info {self.infos}"
            f"、GPU メモリの見積り {mb_str(self.estimated_bytes)}（うち Resources {mb_str(self.estimated_resources_bytes)}）"
        )

    def to_dict(self) -> dict:
        self.count()
        return {
            "rulesPath": self.rules_path,
            "scanned": self.scanned,
            "errors": self.errors,
            "warnings": self.warnings,
            "infos": self.infos,
            "estimatedBytes": self.estimated_bytes,
            "estimatedResourcesBytes": self.estimated_resources_bytes,
            "findings": self.findings,
            "records": self.records,
        }

    def to_markdown(self) -> str:
        self.count()
        rank = {SEV_ERROR: 0, SEV_WARNING: 1, SEV_INFO: 2}
        sorted_findings = sorted(
            self.findings,
            key=lambda f: (rank.get(f["severity"], 2), f["code"], f["path"]),
        )
        lines = [
            "# Texture audit (lite)",
            "",
            self.summary(),
            "",
            f"規則: `{self.rules_path}`。code の意味は `docs/02_design/TEXTURE_PIPELINE_SPEC.md` 4節。",
            "",
            "| 重さ | code | ファイル | 内容 |",
            "|---|---|---|---|",
        ]
        for f in sorted_findings:
            msg = f["message"].replace("|", "\\|")
            lines.append(f"| {f['severity']} | {f['code']} | `{f['path']}` | {msg} |")
        lines.extend([
            "",
            "| ファイル | 場所 | 種類 | 寸法 | 取り込みの最大 | sRGB | 型 | 見積り |",
            "|---|---|---|---|---|---|---|---|",
        ])
        for r in self.records:
            kind = r["kind"] if r["kind"] else "-"
            lines.append(
                f"| `{r['path']}` | {r['zone']} | {kind} | {r['width']}×{r['height']} | {r['importMax']} | {r['srgb']} | {r['textureType']} | {mb_str(r['estimatedBytes'])} |"
            )
        return "\n".join(lines) + "\n"


def _find_manifest(
    root: Path,
    rel: str,
    manifest_name: str,
    cache: dict[str, Optional[tuple[str, Optional[dict]]]],
    result: AuditResult,
) -> Optional[tuple[str, Optional[dict]]]:
    d = rel.rsplit("/", 1)[0]
    visited: list[str] = []
    found: Optional[tuple[str, Optional[dict]]] = None
    while True:
        if d in cache:
            found = cache[d]
            break
        visited.append(d)
        candidate = f"{d}/{manifest_name}"
        full = root / candidate
        if full.is_file():
            try:
                found = (candidate, load_json_relaxed(full))
            except Exception as exc:
                found = (candidate, None)
                result.add("TX003", SEV_ERROR, candidate, f"出所の記録を JSON として読めない: {exc}")
            break
        if d == "Assets" or "/" not in d:
            break
        d = d.rsplit("/", 1)[0]
    for v in visited:
        cache[v] = found
    return found


def _check_set(root: Path, rules: dict, s: dict, manifest_path: str, add: Callable[[str, str, str], None]) -> None:
    at = f"（{manifest_path}）"
    lic_id = s.get("license")
    lic = find_license(rules, lic_id)
    if lic is None:
        allowed = ", ".join(str(x.get("id")) for x in (rules.get("licenses") or []))
        add("TX003", SEV_ERROR, f"ライセンス {lic_id or '（空）'} は使えない。使える物: {allowed}{at}")
    elif lic.get("needsAuthor") and not s.get("author"):
        add("TX003", SEV_ERROR, f"{lic_id} は帰属表示が要るので author を書く{at}")

    origin = s.get("origin")
    if origin == "downloaded":
        if not s.get("source"):
            add("TX003", SEV_ERROR, f"downloaded は取得元の URL（source）を書く{at}")
    elif origin == "generated":
        gen = s.get("generator")
        if not gen:
            add("TX003", SEV_ERROR, f"generated は作った道具のパス（generator）を書く{at}")
        elif not (root / gen).is_file():
            add("TX003", SEV_WARNING, f"generator のファイルが無い: {gen}{at}")
    elif origin == "original":
        pass
    else:
        add("TX003", SEV_ERROR, f"origin は downloaded・generated・original のどれか（今は {origin or '空'}）{at}")


def _check_import(
    zone: dict,
    kind: Optional[dict],
    facts: TextureImportFacts,
    width: int,
    height: int,
    sized: bool,
    add: Callable[[str, str, str], None],
) -> None:
    if not facts.is_texture_importer:
        add("TX020", SEV_WARNING, f"TextureImporter 以外で取り込まれている（{facts.importer}）。設定を検査できない")
        return
    t = facts.effective_type
    ui = t in (TYPE_SPRITE, TYPE_GUI)
    if kind is not None and facts.srgb >= 0 and (facts.srgb == 1) != bool(kind.get("srgb")):
        want = "入" if kind.get("srgb") else "切"
        now = "入" if facts.srgb == 1 else "切"
        mean = "色の値" if kind.get("srgb") else "データ（法線・粗さ・高さなど）"
        add("TX004", SEV_ERROR, f"{kind['name']} の画像は sRGB を {want}にする（今は {now}）。{mean}として読まれる")
    if kind is not None and kind.get("normalMap") and t != TYPE_NORMAL_MAP:
        add("TX005", SEV_ERROR, f"法線の画像は Texture Type を Normal map にする（今は {t}）")
    if (kind is None or not kind.get("normalMap")) and t == TYPE_NORMAL_MAP:
        add("TX005", SEV_ERROR, "名前が法線でない画像が Normal map 型。名前を直すか型を戻す")
    if kind is not None and kind.get("name") == "normaldx" and facts.flip_green != 1:
        add("TX006", SEV_ERROR, "DirectX 向きの法線（緑が下）。Unity は OpenGL 向きなので、GL 版を置くか Flip Green Channel を入にする")
    if sized and not zone.get("allowNpot") and not ui and (not power_of_two(width) or not power_of_two(height)):
        add("TX007", SEV_WARNING, f"寸法 {width}×{height} が 2 の冪でない。mip と圧縮が崩れるので 2 の冪に直す")
    max_imp = int(zone.get("maxImport") or 0)
    if max_imp > 0 and facts.effective_max_size > max_imp:
        add("TX008", SEV_ERROR, f"取り込みの最大 {facts.effective_max_size} がこの場所の上限 {max_imp} を超える")
    if zone.get("requireCompression") and facts.is_uncompressed:
        add("TX010", SEV_WARNING, "圧縮しない設定。理由が無ければ Compressed にする")
    if zone.get("requireMips") and not ui and facts.mipmaps == 0:
        add("TX011", SEV_WARNING, "mipmap が切。3D の面に貼る画像は遠くでちらつく")
    if facts.is_readable == 1:
        add("TX016", SEV_WARNING, "Read/Write が入。CPU 側にも複製が残りメモリが倍になる。スクリプトで画素を読む時だけ入にする")


def _check_owned_source(
    zone: dict,
    rel: str,
    file_name: str,
    kind: Optional[dict],
    width: int,
    height: int,
    sized: bool,
    role_kinds: dict[str, dict[str, str]],
    add: Callable[[str, str, str], None],
) -> None:
    inside = rel[len(zone["path"]) :]
    role = inside.split("/", 1)[0] if "/" in inside else None
    roles = zone.get("roles") or []
    if role is None or (roles and role not in roles):
        add("TX014", SEV_ERROR, f"役のフォルダ（{'・'.join(roles)}）の直下に置く。ここでは使われない")
        return
    use_kinds = zone.get("useKinds") or []
    used = kind is not None and (not use_kinds or kind["name"] in use_kinds)
    if not used:
        add(
            "TX013",
            SEV_WARNING,
            f"名前から種類が分からない（または {zone.get('owner')} が読まない種類）ので、取り込みで使われない。"
            "名前の末尾を _Color・_NormalGL・_Displacement・_Roughness・_AmbientOcclusion などにする",
        )
        return
    role_key = zone["path"] + role
    kinds_map = role_kinds.setdefault(role_key, {})
    kname = kind["name"]
    if kname in kinds_map:
        add("TX018", SEV_WARNING, f"{kname} が 2 つある。取り込みは名前の順で先の {kinds_map[kname]} を使う")
    else:
        kinds_map[kname] = file_name
    if sized and width != height:
        big = max(width, height)
        small = min(width, height)
        if big % small != 0:
            add("TX019", SEV_WARNING, f"縦横の比 {width}×{height} が整数倍でないので、正方形へ引き伸ばされる")


def run_audit(root: Path, rules: dict, rules_path_rel: str) -> AuditResult:
    result = AuditResult(rules_path_rel)
    for prob in validate_rules(rules):
        result.add("TX000", SEV_ERROR, rules_path_rel, prob)

    assets = root / "Assets"
    if not assets.is_dir():
        result.add("TX000", SEV_ERROR, "Assets/", f"Assets フォルダが無い: {root}")
        result.count()
        return result

    files: list[str] = []
    root_abs = root.resolve()
    for dirpath, _dirnames, filenames in os.walk(assets):
        for fn in filenames:
            full = Path(dirpath) / fn
            rel = normalize_path(os.path.relpath(full.resolve(), root_abs))
            if is_excluded(rules, rel) or not is_texture_file(rules, rel):
                continue
            files.append(rel)
    files.sort()

    manifests: dict[str, Optional[tuple[str, Optional[dict]]]] = {}
    hashes: dict[str, str] = {}
    role_kinds: dict[str, dict[str, str]] = {}
    manifest_name = str(rules.get("manifestName") or "texture-source.json")

    for rel in files:
        zone = zone_for(rules, rel)
        if zone is None:
            continue
        result.scanned += 1
        full = root / rel
        file_name = Path(rel).name
        legacy = zone.get("status") == "legacy"

        def add(code: str, severity: str, message: str, _rel: str = rel, _legacy: bool = legacy) -> None:
            eff_sev = SEV_INFO if (_legacy and severity != SEV_INFO) else severity
            eff_msg = ("[legacy] " + message) if _legacy else message
            result.add(code, eff_sev, _rel, eff_msg)

        meta_path = Path(str(full) + ".meta")
        if not meta_path.is_file():
            add("TX001", SEV_ERROR, ".meta が無い。Unity で取り込んでから commit する（移動・削除は .meta と一緒に）")
            continue
        if zone.get("status") == "ignored":
            continue

        facts = TextureImportFacts.parse(meta_path.read_text(encoding="utf-8", errors="replace"))
        sized, width, height = read_image_size(full)
        is_owned = bool(zone.get("owner"))
        generated = is_owned and zone_is_generated(zone, file_name)
        kind = classify_kind(rules, file_name)

        digest = sha256_file(full)
        if digest in hashes:
            add("TX012", SEV_WARNING, f"中身が {hashes[digest]} と同じ。片方を消すか、参照を 1 つにまとめる")
        else:
            hashes[digest] = rel

        source_set: Optional[dict] = None
        if not generated:
            entry = _find_manifest(root, rel, manifest_name, manifests, result)
            if entry is not None and entry[1] is not None:
                source_set = manifest_set_for(entry[1], file_name)
                if source_set is not None:
                    _check_set(root, rules, source_set, entry[0], add)
            if source_set is None and zone.get("requireManifest"):
                add("TX002", SEV_ERROR, f"出所の記録が無い。同じフォルダか上のフォルダの {manifest_name} に、このファイルを覆う組を書く")

        if not zone_allows_format(zone, file_name):
            allowed_fmt = ", ".join(zone.get("formats") or [])
            add("TX015", SEV_ERROR, f"この場所で使えない形式。使える形式: {allowed_fmt}")

        longest = max(width, height)
        max_src = int(zone.get("maxSourcePixels") or 0)
        if sized and max_src > 0 and longest > max_src and not generated:
            add(
                "TX009",
                SEV_WARNING,
                f"元の画像 {width}×{height} が git に置く上限 {max_src} を超える。使う解像度へ縮めて置き、大きい元は git の外に残す",
            )

        if is_owned:
            import_max = int((zone.get("generatedMaxImport") if generated else zone.get("sourceMaxImport")) or 0)
            if not generated:
                _check_owned_source(zone, rel, file_name, kind, width, height, sized, role_kinds, add)
            gen_max = int(zone.get("generatedMaxImport") or 0)
            if generated and gen_max > 0 and facts.effective_max_size > gen_max:
                add("TX008", SEV_ERROR, f"作った画像の取り込みの最大 {facts.effective_max_size} が {gen_max} を超える")
        else:
            import_max = facts.effective_max_size
            _check_import(zone, kind, facts, width, height, sized, add)

        min_ppm = float(zone.get("minPixelsPerMetre") or 0.0)
        tile_m = float((source_set or {}).get("tileMetres") or 0.0)
        if source_set is not None and tile_m > 0.0 and min_ppm > 0.0 and sized:
            gen_max = int(zone.get("generatedMaxImport") or 0)
            cap = (gen_max if gen_max > 0 else width) if is_owned else (import_max if import_max > 0 else width)
            used = min(width, cap)
            density = used / tile_m
            if density < min_ppm:
                add(
                    "TX017",
                    SEV_WARNING,
                    f"画素密度 {density:.0f} px/m が下限 {min_ppm:.0f} px/m より粗い（横 {used} px ÷ {tile_m:g} m）",
                )

        in_res = "/resources/" in rel.lower()
        est = estimate_bytes(width, height, import_max, facts) if sized else 0
        result.estimated_bytes += est
        if in_res:
            result.estimated_resources_bytes += est
        result.records.append({
            "path": rel,
            "zone": zone["name"],
            "kind": "generated" if generated else (kind["name"] if kind else None),
            "width": width,
            "height": height,
            "importMax": import_max,
            "srgb": facts.srgb,
            "textureType": facts.effective_type,
            "estimatedBytes": est,
            "inResources": in_res,
        })

    for role_key, kinds_map in role_kinds.items():
        if kinds_map and "color" not in kinds_map:
            result.add("TX014", SEV_ERROR, f"{role_key}/", "色の画像が無いので、この役の素材は使われない（取り込みは色の画像を必須にしている）")

    result.count()
    return result


def _make_png(path: Path, width: int, height: int, rgb: tuple[int, int, int] = (128, 128, 128)) -> None:
    path.parent.mkdir(parents=True, exist_ok=True)
    img = Image.new("RGB", (width, height), rgb)
    img.save(path, format="PNG")


def _make_meta(
    path: Path,
    *,
    texture_type: int = 0,
    srgb: int = 1,
    mips: int = 1,
    max_size: int = 1024,
    compression: int = 1,
    readable: int = 0,
    flip_green: int = 0,
) -> None:
    text = (
        "fileFormatVersion: 2\n"
        "guid: 00000000000000000000000000000001\n"
        "TextureImporter:\n"
        "  internalIDToNameTable: []\n"
        "  externalObjects: {}\n"
        "  serializedVersion: 12\n"
        "  mipmaps:\n"
        f"    enableMipMap: {mips}\n"
        f"  isReadable: {readable}\n"
        f"  sRGBTexture: {srgb}\n"
        f"  maxTextureSize: {max_size}\n"
        f"  textureType: {texture_type}\n"
        f"  flipGreenChannel: {flip_green}\n"
        "  platformSettings:\n"
        "  - serializedVersion: 3\n"
        "    buildTarget: DefaultTexturePlatform\n"
        f"    maxTextureSize: {max_size}\n"
        "    textureFormat: -1\n"
        f"    textureCompression: {compression}\n"
        "    overridden: 0\n"
    )
    Path(str(path) + ".meta").write_text(text, encoding="utf-8")


def run_self_test() -> int:
    if not HAS_PIL:
        print("ERROR: Pillow (PIL) is required for check_textures_lite.py --self-test", file=sys.stderr)
        return 2

    rules_file = Path(__file__).resolve().parents[1] / DEFAULT_RULES_REL
    rules = load_json_relaxed(rules_file)

    with tempfile.TemporaryDirectory(prefix="vc-tex-lite-") as tmp:
        root = Path(tmp)
        art = root / "Assets" / "Art" / "Test"
        art.mkdir(parents=True, exist_ok=True)
        (art / "texture-source.json").write_text(
            json.dumps(
                {
                    "sets": [
                        {
                            "files": ["ok_*", "bad_*", "zdup_*"],
                            "origin": "original",
                            "license": "project",
                            "tileMetres": 2.0,
                        },
                        {
                            "files": ["lowppm_*"],
                            "origin": "original",
                            "license": "project",
                            "tileMetres": 8.0,
                        },
                        {
                            "files": ["ccby_*"],
                            "origin": "downloaded",
                            "license": "CC-BY-4.0",
                            "source": "https://example.invalid/tex",
                        },
                    ]
                },
                indent=2,
            ),
            encoding="utf-8",
        )

        # Clean valid pair (color + normal)
        p_ok_col = art / "ok_wall_Color.png"
        _make_png(p_ok_col, 256, 256, (10, 20, 30))
        _make_meta(p_ok_col, texture_type=0, srgb=1, mips=1, max_size=1024, compression=1)

        p_ok_nor = art / "ok_wall_NormalGL.png"
        _make_png(p_ok_nor, 256, 256, (128, 128, 255))
        _make_meta(p_ok_nor, texture_type=1, srgb=0, mips=1, max_size=1024, compression=1)

        # TX001: missing .meta
        _make_png(art / "ok_nometa_Color.png", 256, 256, (1, 2, 3))

        # TX002: missing manifest entry
        p_nomf = art / "unlisted_Color.png"
        _make_png(p_nomf, 256, 256, (4, 5, 6))
        _make_meta(p_nomf, texture_type=0, srgb=1)

        # TX003: CC-BY without author
        p_ccby = art / "ccby_Color.png"
        _make_png(p_ccby, 256, 256, (7, 8, 9))
        _make_meta(p_ccby, texture_type=0, srgb=1)

        # TX004 + TX005 + TX006: normalDX imported as sRGB default without flipGreen
        p_ndx = art / "bad_NormalDX.png"
        _make_png(p_ndx, 256, 256, (12, 34, 56))
        _make_meta(p_ndx, texture_type=0, srgb=1, flip_green=0)

        # TX007 + TX008 + TX010 + TX011 + TX016: NPOT, maxSize>2048, uncompressed, no mip, readable
        p_imp = art / "bad_imp_Color.png"
        _make_png(p_imp, 300, 256, (13, 35, 57))
        _make_meta(p_imp, texture_type=0, srgb=1, mips=0, max_size=4096, compression=0, readable=1)

        # TX012: duplicate content (named after ok_wall so finding lands on the duplicate)
        p_dup = art / "zdup_wall_Color.png"
        _make_png(p_dup, 256, 256, (10, 20, 30))
        _make_meta(p_dup, texture_type=0, srgb=1)

        # TX015: disallowed format (.bmp in Assets/Art/)
        p_bmp = art / "bad_format_Color.bmp"
        Image.new("RGB", (256, 256), (99, 88, 77)).save(p_bmp, format="BMP")
        _make_meta(p_bmp, texture_type=0, srgb=1)

        # TX017: low px/m (256 / 8 = 32 < 128)
        p_ppm = art / "lowppm_Color.png"
        _make_png(p_ppm, 256, 256, (44, 55, 66))
        _make_meta(p_ppm, texture_type=0, srgb=1)

        # TX014: owned surface role folder without color
        surf_dir = root / "Assets" / "Resources" / "RegionMap3D" / "Surfaces" / "Cliff"
        p_snor = surf_dir / "rock_NormalGL.png"
        _make_png(p_snor, 256, 256, (127, 127, 254))
        _make_meta(p_snor, texture_type=1, srgb=0)
        (surf_dir / "texture-source.json").write_text(
            json.dumps({"sets": [{"files": ["*"], "origin": "original", "license": "project"}]}),
            encoding="utf-8",
        )

        # Clean legacy file should downgrade to info
        leg = root / "Assets" / "_Textures"
        p_leg = leg / "legacy_Color.bmp"
        p_leg.parent.mkdir(parents=True, exist_ok=True)
        Image.new("RGB", (300, 300), (77, 66, 55)).save(p_leg, format="BMP")
        _make_meta(p_leg, texture_type=0, srgb=1, mips=0, compression=0)

        res = run_audit(root, rules, DEFAULT_RULES_REL)
        codes = {f["code"] for f in res.findings}
        expected = {
            "TX001", "TX002", "TX003", "TX004", "TX005", "TX006",
            "TX007", "TX008", "TX010", "TX011", "TX012", "TX014",
            "TX015", "TX016", "TX017",
        }
        missing = sorted(expected - codes)
        if missing:
            print(f"SELF-TEST FAIL: missing codes {missing}; got {sorted(codes)}", file=sys.stderr)
            return 1

        legacy_findings = [f for f in res.findings if f["path"].startswith("Assets/_Textures/")]
        if not legacy_findings or any(f["severity"] != SEV_INFO for f in legacy_findings):
            print(f"SELF-TEST FAIL: legacy findings not downgraded to info: {legacy_findings}", file=sys.stderr)
            return 1

        ok_findings = [f for f in res.findings if f["path"].endswith(("ok_wall_Color.png", "ok_wall_NormalGL.png"))]
        if ok_findings:
            print(f"SELF-TEST FAIL: valid files produced findings: {ok_findings}", file=sys.stderr)
            return 1

    print(f"check_textures_lite self-test OK ({len(expected)} codes verified)")
    return 0


def main() -> int:
    try:
        sys.stdout.reconfigure(encoding="utf-8")
        sys.stderr.reconfigure(encoding="utf-8")
    except Exception:
        pass

    parser = argparse.ArgumentParser(description="Lightweight Python/Pillow texture auditor.")
    parser.add_argument("--root", default=".")
    parser.add_argument("--rules", default=None)
    parser.add_argument("--out", default=None)
    parser.add_argument("--strict", action="store_true")
    parser.add_argument("--self-test", action="store_true")
    args = parser.parse_args()

    try:
        if args.self_test:
            return run_self_test()
        root = Path(args.root).resolve()
        rules_path = Path(args.rules).resolve() if args.rules else (root / DEFAULT_RULES_REL)
        rules = load_json_relaxed(rules_path)
        try:
            rules_rel = normalize_path(os.path.relpath(rules_path, root))
        except ValueError:
            rules_rel = str(rules_path)

        result = run_audit(root, rules, rules_rel)
        if args.out:
            out_dir = Path(args.out) if os.path.isabs(args.out) else (root / args.out)
            out_dir.mkdir(parents=True, exist_ok=True)
            (out_dir / "texture-audit.json").write_text(
                json.dumps(result.to_dict(), ensure_ascii=False, indent=2),
                encoding="utf-8",
            )
            (out_dir / "texture-audit.md").write_text(result.to_markdown(), encoding="utf-8")
            print(f"報告: {out_dir / 'texture-audit.md'}")

        for f in result.findings:
            if f["severity"] != SEV_INFO:
                print(f"{f['severity'].upper()} {f['code']} {f['path']}: {f['message']}")
        print(result.summary())
        return 1 if (result.errors > 0 or (args.strict and result.warnings > 0)) else 0
    except Exception as exc:
        print(f"texture audit (lite) を実行できない: {exc}", file=sys.stderr)
        return 2


if __name__ == "__main__":
    raise SystemExit(main())
