---
id: HK-VC-106
title: 探索版の Player で通し試験を2回回し、結果の表を並べる
status: later
device: any
agent: claude,codex,antigravity,haiku
review: peer
depends:
done_when: 2回分の終了コードと、2回×3巡の行がある表（6行）。「止める」行の数を回ごとに書いてある。
lease_hours: 2
owner:
claimed_at:
result:
blocked_reason:
question:
source: haiku-card
legacy_status: open
later_reason: full
---
# HK-VC-106 探索版の Player で通し試験を2回回し、結果の表を並べる

Status: open
種類: 定型の検証
基準: branch `codex/vc-development-readiness-20260711`（試験の入口が入った commit 以降）
大きさ: 試験2回（1回 約3分）、30分以内の想定
作成: Claude Opus 2026-12-20
計画: [ワールドマップ探索までの最短の道筋](../EXPLORATION_PLAN.md) の順5

## 目的

上位が組んだ探索版の Player と通し試験（地図→サーチ→降下→徒歩・バギー・ドローン→チャンク越え→帰還を3巡）を、そのまま2回回す。2回とも「止める」行が0かを、上位が探索 v1 の終了条件の判定に使う。

## 読むファイル

- `scripts/exploration-player.ps1`（起動の仕方と出力先）
- `docs/haiku/EXPLORATION_PLAN.md` の「道筋」の表

## やること

1. Player があるか確かめる：`Test-Path C:/Users/PLANNER007/VastCore/VastCore/artifacts/region-map/windows/VastCoreRegionExplorer.exe`。無ければ returned（材料の不足、「Player が無い」）。ビルドはしない。
2. GPU の枠を取る（Player は GPU を使うので、他の撮影と重ねない）。
   `pwsh scripts/unity-slot.ps1 acquire -Kind visual -Holder 'Haiku HK-VC-106' -Purpose '探索版 Player の通し試験2回' -Minutes 30 -Restore '戻す物なし（Player の実行だけ）' -Resume 'docs/haiku/cards/HK-VC-106.md'`
   取れなかったら（終了コードが0でない）、出力の最後10行を結果に書いて returned（待ち）にする。
3. 試験を2回回す。1回ごとに終わるまで待つ（約5〜8分、20分で打ち切り）。
   `pwsh scripts/exploration-player.ps1 -Mode smoke -Out D:/AI-Runs/VastCore/haiku/HK-VC-106/run1`
   `pwsh scripts/exploration-player.ps1 -Mode smoke -Out D:/AI-Runs/VastCore/haiku/HK-VC-106/run2`
   それぞれの終了コード（0 通過・1 止める不具合あり、または完了条件 K1〜K8 に不合格あり・2 試験できず）を記録する。2026-12-20 から試験は一巡のあとに水の下の地点と散らした地点にも降りるので、1回 約5〜8分かかる。
4. 枠を返す：`pwsh scripts/unity-slot.ps1 release -Kind visual -Holder 'Haiku HK-VC-106' -Note '通し試験2回'`
5. 2回の `results.md` を読み、表にする：巡ごとに「サーチ・降下（秒）・徒歩（m）・バギー（m）・チャンクの境（回）・ドローン・地面（最小の高さ）・帰還（秒）・発見済み・保存と復元」の結果と、「止める」の付いた行の全文。区間の表からは各巡の「降下」と「徒歩」の最長フレーム ms を写す。エラーのログがあれば先頭5行を写す。`results.md` の先頭の「完了条件（K1〜K8）」の表も、回ごとに値と合否を写す。

## やってはいけないこと

- Unity Editor を開く・Player をビルドする・ソースや試験を直す。「止める」行があっても直さず、そのまま書く。
- 枠を取らずに Player を回す。枠を返し忘れる。

## 書いてよい場所

- `docs/haiku/out/HK-VC-106.md`
- `docs/haiku/cards/HK-VC-106.md` の `Status:` 行
- `D:/AI-Runs/VastCore/haiku/HK-VC-106/`

## 完了条件

- 2回分の終了コードと、2回×3巡の行がある表（6行）。「止める」行の数を回ごとに書いてある。

## 確認方法

- `D:/AI-Runs/VastCore/haiku/HK-VC-106/run1/results.md` と `run2/results.md` が両方あり、表の巡の行が6行あることを数える。

## 履歴
- 2027-01-01T09:28:50Z add agent:recordinator-harvest（docs/haiku/cards/HK-VC-106.md から移した）
- 2027-01-01T09:28:50Z later full: 着手列が満杯（前の状態 ready）
- 2027-01-01T12:47:00Z note antigravity-app@J: かんばんトリアージでユニバーサル担当指定（AGENTS.md 2026-12-25）へ統一
