#!/bin/bash
# VIM-003 (3) Photoreal Optical & Material Upgrade Unity harness:
# Stages generated FBX + measured Poly Haven Concrete/Timber PBR + FoliageKit (kit_heath) + ACES/SSAO/VertexAO shaders.
HEAVY=/d/AI-Runs/board-work/Recordinator/scripts/board-worker/heavy.ps1
if [ -z "${MGEN_INNER:-}" ]; then export MGEN_INNER=1; exec pwsh -NoProfile -File $HEAVY --timeout-minutes 20 --wait-minutes 40 --card VIM-003 -- "$(cygpath -w "$(command -v bash)")" "$(cygpath -m "$0")" "$@"; fi
set -u
GEN_DIR=$(cygpath -u "$1")
KIT2_DIR=$(cygpath -u "$2")
PY="$3"
T=$(cd "$(dirname "$0")" && pwd)
R=$T/../..
MAIN_REPO=/c/Users/user/source/repos/VastCore
C=/d/vcv/VastCore
U=$GEN_DIR/unity
WHO='VastCore VIM-003 modern_gen_photoreal'

list(){ (cd $C && { find Assets Packages ProjectSettings -type f -printf '%p %s\n'; find Assets/Settings Packages ProjectSettings -type f -exec md5sum {} +; } | sort); }
S=$U/stage/_PlateCheck
rm -rf "$U/stage"
mkdir -p "$S/gen/foliage" "$S/Editor" "$U/out"
rm -f "$U"/out/*

cp "$T/PlateModernGenCheck.cs" "$S/Editor/"
cp "$T/KitWallPBR.shader" "$T/KitPanelPBR.shader" "$T/KitArchGlass.shader" "$S/gen/"
cp "$GEN_DIR"/models/*.fbx "$GEN_DIR"/models/modern_*.png "$S/gen/"
cp "$GEN_DIR"/models/*_foliage_points.txt "$S/gen/" 2>/dev/null || true
cp "$KIT2_DIR"/model/modern_hall_kit_v2_Detail_*.png "$KIT2_DIR"/model/modern_hall_kit_v2_Plaza_*.png "$KIT2_DIR"/model/sky_*.hdr "$S/gen/"

# Measured Poly Haven Concrete & Timber PBR from repo
cp "$MAIN_REPO/Assets/Art/Textures/STR/concrete_road_barrier_02/concrete_road_barrier_02_diff_1k.jpg" "$S/gen/"
cp "$MAIN_REPO/Assets/Art/Textures/STR/concrete_road_barrier_02/concrete_road_barrier_02_nor_gl_1k.jpg" "$S/gen/"
cp "$MAIN_REPO/Assets/Art/Textures/CNT/weathered_pine_timber/raw_plank_wall_diff_2k.jpg" "$S/gen/"
cp "$MAIN_REPO/Assets/Art/Textures/CNT/weathered_pine_timber/raw_plank_wall_nor_gl_2k.jpg" "$S/gen/"

# Real FoliageKit (VPR-018 kit_heath) for D6 biophilic terraces
cp "$MAIN_REPO/Assets/Resources/RegionMap3D/FoliageKit/kit_heath/kit_heath_spray_rgba.png" "$S/gen/foliage/"
cp "$MAIN_REPO/Assets/Resources/RegionMap3D/FoliageKit/kit_heath/kit_heath__0_lod0.fbx" "$S/gen/foliage/"
cp "$MAIN_REPO/Assets/Resources/RegionMap3D/FoliageKit/kit_heath/kit_heath__1_lod0.fbx" "$S/gen/foliage/"
cp "$MAIN_REPO/Assets/Resources/RegionMap3D/FoliageKit/kit_heath/kit_heath__2_lod0.fbx" "$S/gen/foliage/"
cp "$MAIN_REPO/Assets/Resources/RegionMap3D/FoliageKit/kit_heath/kit_heath__3_lod0.fbx" "$S/gen/foliage/"

"$PY" -c "import json,sys; m=json.load(open(sys.argv[1],encoding='utf-8'))['models']; open(sys.argv[2],'w',encoding='utf-8').write('\n'.join(' '.join([x['id'],*map(str,x['cam_hero']),*map(str,x['cam_tgt']),*map(str,x['cam_close']),*map(str,x['cam_close_tgt'])]) for x in m)+'\n')" "$(cygpath -m "$GEN_DIR/models/manifest.json")" "$(cygpath -m "$S/gen/models_list.txt")" || exit 3

pwsh -NoProfile -File "$R/scripts/unity-slot.ps1" acquire -Kind visual -Holder "$WHO" -Purpose 'VIM-003 (3) D1+D6 光学基盤・実測PBR・実透過ロビー・葉束キット比較撮影' -Minutes 20 -Restore "Assets/_PlateCheck と .meta を $(cygpath -m "$U") へ移す" || exit 2
list > "$U/before.txt"
back(){
  D=$U/imported
  rm -rf "$D"
  mkdir "$D"
  mv $C/Assets/_PlateCheck $C/Assets/_PlateCheck.meta "$D/" 2>/dev/null
  list > "$U/after.txt"
  if cmp -s "$U/before.txt" "$U/after.txt"; then
    echo "copy unchanged"
    pwsh -NoProfile -File "$R/scripts/unity-slot.ps1" release -Kind visual -Holder "$WHO" -Note '写しは開始前と一致' | head -2
  else
    echo "COPY DIFFERS, slot kept"
    diff "$U/before.txt" "$U/after.txt" | head
  fi
}
trap back EXIT
trap 'exit 9' TERM INT HUP

cp -r "$S" $C/Assets/_PlateCheck
export PLATE_OUT=$(cygpath -w "$U/out")
timeout 900 "C:/Program Files/Unity/Hub/Editor/6000.3.6f1/Editor/Unity.exe" -batchmode -projectPath D:/vcv/VastCore -executeMethod PlateModernGenCheck.Run -logFile "$(cygpath -m "$U")/out/unity.log"
echo "unity exit $?"
grep -E "error CS|Shader error|Exception" "$U/out/unity.log" | sort -u | head -15
cat "$U/out/report.json"
