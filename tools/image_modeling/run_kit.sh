#!/bin/bash
# VIM-003 parts kit in Unity: take the visual slot of the shared copy, shoot kit and present model with PlateKitCheck.cs, put the copy back, give the slot back.
#   bash run_kit.sh <kit dir> <modern_hall dir> <venv python>
# Runs itself under heavy.ps1 first, so the slot is only taken once the machine is free for a heavy job.
HEAVY=/d/AI-Runs/board-work/Recordinator/scripts/board-worker/heavy.ps1
if [ -z "${KIT_INNER:-}" ]; then export KIT_INNER=1; exec pwsh -NoProfile -File $HEAVY --timeout-minutes 24 --wait-minutes 45 --card VIM-003 -- "$(cygpath -w "$(command -v bash)")" "$(cygpath -m "$0")" "$@"; fi
set -u; K=$(cygpath -u "$1"); M=$(cygpath -u "$2"); PY="$3"; T=$(cd "$(dirname "$0")" && pwd); R=$T/../..; C=/d/vcv/VastCore; U=$K/unity; WHO='VastCore VIM-003'
list(){ (cd $C && { find Assets Packages ProjectSettings -type f -printf '%p %s\n'; find Assets/Settings Packages ProjectSettings -type f -exec md5sum {} +; } | sort); }
S=$U/stage/_PlateCheck; rm -rf "$U/stage"; mkdir -p "$S/kit" "$S/Editor" "$U/out"; rm -f "$U"/out/*
cp "$T/PlateKitCheck.cs" "$S/Editor/"; cp "$K"/model/*.fbx "$K"/model/*.png "$K"/model/*.hdr "$S/kit/"; cp "$M"/model/*.fbx "$M"/model/*.png "$S/kit/"
"$PY" "$T/kit_shots.py" "$T/kit_modern_hall.json" "$(cygpath -m "$K")" "$(cygpath -m "$M")" "$(cygpath -m "$S/kit")" || exit 3
pwsh -NoProfile -File "$R/scripts/unity-slot.ps1" acquire -Kind visual -Holder "$WHO" -Purpose 'VIM-003 部品式と現在版の同一カメラ比較' -Minutes 25 -Restore "Assets/_PlateCheck と .meta を $(cygpath -m "$U") へ移す" || exit 2
list > "$U/before.txt"
back(){ D=$U/imported; rm -rf "$D"; mkdir "$D"; mv $C/Assets/_PlateCheck $C/Assets/_PlateCheck.meta "$D/" 2>/dev/null; list > "$U/after.txt"
  if cmp -s "$U/before.txt" "$U/after.txt"; then echo "copy unchanged"; pwsh -NoProfile -File "$R/scripts/unity-slot.ps1" release -Kind visual -Holder "$WHO" -Note '写しは開始前と一致' | head -2; else echo "COPY DIFFERS, slot kept"; diff "$U/before.txt" "$U/after.txt" | head; fi; }
trap back EXIT; trap 'exit 9' TERM INT HUP
cp -r "$S" $C/Assets/_PlateCheck; export PLATE_OUT=$(cygpath -w "$U/out")
timeout 1100 "C:/Program Files/Unity/Hub/Editor/6000.3.6f1/Editor/Unity.exe" -batchmode -projectPath D:/vcv/VastCore -executeMethod PlateKitCheck.Run -logFile "$(cygpath -m "$U")/out/unity.log" ; echo "unity exit $?"
grep -E "error CS|Exception" "$U/out/unity.log" | sort -u | head -5; cat "$U/out/report.json"
