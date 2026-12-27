"""Read the FBX and Prefab references used by the environment package layouts."""

import json
from pathlib import Path


ENVIRONMENT_PACKAGES = {
    "AlpineRiverReach": ("高山渓流の河岸", "coast_water", "NAT"),
    "FjordGlacialValley": ("氷河フィヨルド全体（Nano Banana複数図案実験）", "coast_water", "NAT"),
    "BasaltColumnCanyon": ("柱状節理の玄武岩峡谷", "cave_mountain", "NAT"),
    "HexSaltMirrorFlat": ("鏡面の塩原と六角塩殻", "coast_water", "NAT"),
    "RiverGravelBar": ("川の礫州と岸", "coast_water", "NAT"),
    "WoodlandDeadwood": ("林床の倒木と根返り", "woodland", "NAT"),
    "RoadDrainage": ("道路沿いの排水と路肩", "urban_road", "STR"),
    "RuralCoastal/Wetland": ("湿地・ヨシの水路", "coast_water", "NAT"),
    "RuralCoastal/CliffTalus": ("崖錐・割れ岩の斜面", "cave_mountain", "NAT"),
    "RuralCoastal/FieldsAndBanks": ("農村の畑と畦", "grassland", "NAT"),
    "RuralCoastal/HarborQuay": ("港の岸壁と係船設備", "coast_water", "STR"),
    "UrbanMainStreet": ("地方都市の目抜き通り・店舗前と裏道", "urban_road", "STR"),
    "UrbanSuburbanResidential": ("郊外の住宅街・前庭と公園", "urban_road", "STR"),
    "UrbanIndustrialYard": ("地方都市周縁の倉庫・作業ヤードと幹線道路の境界", "urban_road", "STR"),
    "GeometricLibrary": ("幾何学的図書館", "urban_road", "STR"),
    "ConnectedResidentialQuarter": ("立体複合住宅街区", "urban_road", "STR"),
    "LakesideRetreat": ("湖畔のロッジ", "coast_water", "STR"),
    "InteractiveOffice": ("内部探索型オフィス", "urban_road", "STR"),
}

PACKAGE_ROOT = "Assets/Art/EnvironmentPackages"


def package_folder(repo: Path, package_id: str) -> Path:
    return repo / PACKAGE_ROOT / package_id


def discover_package_ids(repo: Path) -> list[str]:
    """Every folder with a layout.json, as Unity's package menu finds them (RegionEnvironmentPackageMenu.PackageIds)."""
    root = repo / PACKAGE_ROOT
    return sorted(p.parent.relative_to(root).as_posix() for p in root.rglob("layout.json"))


def unregistered_package_ids(repo: Path) -> list[str]:
    """Packages Unity can open that ENVIRONMENT_PACKAGES does not list yet (the inventory and 3D library skip them)."""
    return [package_id for package_id in discover_package_ids(repo) if package_id not in ENVIRONMENT_PACKAGES]


def package_asset(repo: Path, package_id: str, path: str) -> Path:
    return repo / path if path.startswith("Assets/") else package_folder(repo, package_id) / path


def environment_package_parts(repo: Path, package_id: str) -> list[dict]:
    layout_file = package_folder(repo, package_id) / "layout.json"
    if not layout_file.is_file():
        return []

    layout = json.loads(layout_file.read_text(encoding="utf-8-sig"))
    models = {}
    for part in layout["parts"]:
        path = package_asset(repo, package_id, part["asset"])
        if not path.is_file():
            continue
        relative = path.relative_to(repo).as_posix()
        if relative in models:
            continue
        model_id = f"{package_id.lower().replace('/', '_')}_{path.stem.removesuffix('_lod0').lower()}"
        lod1 = package_asset(repo, package_id, part["lod1"]) if part.get("lod1") else None
        models[relative] = {**part, "id": model_id, "path": relative,
                            "lod1Path": lod1.relative_to(repo).as_posix() if lod1 and lod1.is_file() else ""}
    return list(models.values())
