#!/bin/bash
# VIM-003 kit_v2 in Unity: take visual slot of D:/vcv/VastCore via heavy.ps1, shoot kit_v2 with custom shaders & boxProjection probes, restore & verify copy, release slot.
HEAVY=/d/AI-Runs/board-work/Recordinator/scripts/board-worker/heavy.ps1
if [ -z "${KIT_V2_INNER:-}" ]; then export KIT_V2_INNER=1; exec pwsh -NoProfile -File $HEAVY --timeout-minutes 24 --wait-minutes 45 --card VIM-003 -- "$(cygpath -w "$(command -v bash)")" "$(cygpath -m "$0")" "$@"; fi
set -u
K=$(cygpath -u "$1")
K2=$(cygpath -u "$2")
PY="$3"
T=$(cd "$(dirname "$0")" && pwd)
R=$T/../..
C=/d/vcv/VastCore
U=$K2/unity
WHO='VastCore VIM-003 kit_v2'

list(){ (cd $C && { find Assets Packages ProjectSettings -type f -printf '%p %s\n'; find Assets/Settings Packages ProjectSettings -type f -exec md5sum {} +; } | sort); }
S=$U/stage/_PlateCheck
rm -rf "$U/stage"
mkdir -p "$S/kit" "$S/Editor" "$U/out"
rm -f "$U"/out/*

cp "$T/PlateKitCheckV2.cs" "$S/Editor/"
cp "$T/KitWallPBR.shader" "$T/KitArchGlass.shader" "$S/kit/"
cp "$K2"/model/*.fbx "$K2"/model/*.png "$K2"/model/*.hdr "$S/kit/"

"$PY" "$T/kit_shots_v2.py" "$T/kit_modern_hall.json" "$(cygpath -m "$K")" "$(cygpath -m "$S/kit")" || exit 3

pwsh -NoProfile -File "$R/scripts/unity-slot.ps1" acquire -Kind visual -Holder "$WHO" -Purpose 'VIM-003 kit_v2 シェーダー・反射・LOD比較' -Minutes 25 -Restore "Assets/_PlateCheck と .meta を $(cygpath -m "$U") へ移す" || exit 2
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
timeout 1100 "C:/Program Files/Unity/Hub/Editor/6000.3.6f1/Editor/Unity.exe" -batchmode -projectPath D:/vcv/VastCore -executeMethod PlateKitCheckV2.Run -logFile "$(cygpath -m "$U")/out/unity.log"
echo "unity exit $?"
grep -E "error CS|Shader error|Exception" "$U/out/unity.log" | sort -u | head -15
cat "$U/out/report.json"
