"""Read the FBX and Prefab references used by the environment package layouts."""

import json
from pathlib import Path


ENVIRONMENT_PACKAGES = {
    "RiverGravelBar": ("川の礫州と岸", "coast_water", "NAT"),
    "WoodlandDeadwood": ("林床の倒木と根返り", "woodland", "NAT"),
    "RoadDrainage": ("道路沿いの排水と路肩", "urban_road", "STR"),
    "RuralCoastal/Wetland": ("湿地・ヨシの水路", "coast_water", "NAT"),
    "RuralCoastal/CliffTalus": ("崖錐・割れ岩の斜面", "cave_mountain", "NAT"),
    "RuralCoastal/FieldsAndBanks": ("農村の畑と畦", "grassland", "NAT"),
    "RuralCoastal/HarborQuay": ("港の岸壁と係船設備", "coast_water", "STR"),
    "UrbanMainStreet": ("目抜き通り・店舗前と裏道", "urban_main_street", "STR"),
}


def package_folder(repo: Path, package_id: str) -> Path:
    return repo / "Assets/Art/EnvironmentPackages" / package_id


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
