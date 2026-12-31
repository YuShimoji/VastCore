#!/bin/bash
# VIM-003 (2) D1 Flowing Ribbon Pavilion in Unity:
# Acquire visual slot of D:/vcv/VastCore via heavy.ps1, shoot day/dusk/aerial/rear/left/close/LOD0..2,
# restore & verify copy, release slot.
HEAVY=/d/AI-Runs/board-work/Recordinator/scripts/board-worker/heavy.ps1
if [ -z "${RIBBON_INNER:-}" ]; then export RIBBON_INNER=1; exec pwsh -NoProfile -File $HEAVY --timeout-minutes 20 --wait-minutes 40 --card VIM-003 -- "$(cygpath -w "$(command -v bash)")" "$(cygpath -m "$0")" "$@"; fi
set -u
RIBBON_DIR=$(cygpath -u "$1")
KIT2_DIR=$(cygpath -u "$2")
T=$(cd "$(dirname "$0")" && pwd)
R=$T/../..
C=/d/vcv/VastCore
U=$RIBBON_DIR/unity
WHO='VastCore VIM-003 d1_ribbon'

list(){ (cd $C && { find Assets Packages ProjectSettings -type f -printf '%p %s\n'; find Assets/Settings Packages ProjectSettings -type f -exec md5sum {} +; } | sort); }
S=$U/stage/_PlateCheck
rm -rf "$U/stage"
mkdir -p "$S/ribbon" "$S/Editor" "$U/out"
rm -f "$U"/out/*

cp "$T/PlateRibbonCheck.cs" "$S/Editor/"
cp "$T/KitWallPBR.shader" "$T/KitArchGlass.shader" "$S/ribbon/"
cp "$RIBBON_DIR"/model/d1_ribbon.fbx "$RIBBON_DIR"/model/d1_ribbon_Aluminum_*.png "$RIBBON_DIR"/model/d1_ribbon_Concrete_*.png "$S/ribbon/"
cp "$KIT2_DIR"/model/modern_hall_kit_v2_Wall_*.png "$KIT2_DIR"/model/modern_hall_kit_v2_Detail_*.png "$KIT2_DIR"/model/modern_hall_kit_v2_Plaza_*.png "$KIT2_DIR"/model/sky_*.hdr "$S/ribbon/"

pwsh -NoProfile -File "$R/scripts/unity-slot.ps1" acquire -Kind visual -Holder "$WHO" -Purpose 'VIM-003 (2) D1流線型リボン建築 Unity実比較・LOD・昼夕撮影' -Minutes 20 -Restore "Assets/_PlateCheck と .meta を $(cygpath -m "$U") へ移す" || exit 2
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
timeout 900 "C:/Program Files/Unity/Hub/Editor/6000.3.6f1/Editor/Unity.exe" -batchmode -projectPath D:/vcv/VastCore -executeMethod PlateRibbonCheck.Run -logFile "$(cygpath -m "$U")/out/unity.log"
echo "unity exit $?"
grep -E "error CS|Shader error|Exception" "$U/out/unity.log" | sort -u | head -15
cat "$U/out/report.json"
