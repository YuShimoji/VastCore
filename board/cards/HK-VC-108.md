---
id: HK-VC-108
title: 地形の起伏の細かさと見える距離の参考値を一次資料で調べる
status: later
device: any
agent: claude,codex,antigravity,haiku
review: peer
depends:
done_when: 表に、出典の付いた値が少なくとも4行（粗さ3行以上、見える距離1行以上）。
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
# HK-VC-108 地形の起伏の細かさと見える距離の参考値を一次資料で調べる

Status: open
種類: 調査（Web の一次資料）
基準: なし（リポジトリは読むだけ）
大きさ: 資料5〜8件、60分以内の想定
作成: Claude Opus 2026-12-20
計画: [ワールドマップ探索までの最短の道筋](../EXPLORATION_PLAN.md) の完了条件 K2・K3

## 目的

探索 v1 の完了条件 K2（起伏の細かさ）と K3（見える範囲の規模）の線は、上位が仮に置いた値（K2：1〜32 m の起伏の RMS ≥ 1.0 m、32〜512 m ≥ 15 m／K3：全方向 20 km）。実際の地形の値と比べて、線が甘すぎるか厳しすぎるかを判断する材料を集める。

## 読むファイル

- `docs/haiku/EXPLORATION_PLAN.md` の「完了条件 K1〜K8」の表（測り方の定義）

## やること

1. 実際の地形（山地・丘陵・砂漠・平原）の表面の粗さを、数 m〜数百 m の尺度で測った値を一次資料（論文・USGS などの公的機関の資料・DEM の解説）から探す。RMS・標準偏差・局所の高低差（半径数 km の最高と最低の差）など、どの尺度で何を測った値かを必ず書く。
2. 晴れた日に地上から山並みが見える距離（大気の見通し）の参考値を探す。
3. 見つけた値を表にする。列は「地形の種類・尺度（m）・量（RMS など）・値・出典（URL と表・図の番号）・測り方の違い（今回の定義との差）」。
4. 最後に、K2・K3 の仮の線と比べて「実際の山地なら超える／超えない」を1行ずつ書く。線をどうするかは書かない（上位と本人が決める）。

## やってはいけないこと

- 出典の無い値を書く。ブログやまとめの孫引きを一次資料として扱う。
- リポジトリのソースや計画を直す。

## 書いてよい場所

- `docs/haiku/out/HK-VC-108.md`
- `docs/haiku/cards/HK-VC-108.md` の `Status:` 行

## 完了条件

- 表に、出典の付いた値が少なくとも4行（粗さ3行以上、見える距離1行以上）。

## 確認方法

- 表の各行の URL が開け、書いた値がその資料の表・図にあることを、上位が2行選んで確かめる。

## 履歴
- 2027-01-01T09:28:50Z add agent:recordinator-harvest（docs/haiku/cards/HK-VC-108.md から移した）
- 2027-01-01T09:28:50Z later full: 着手列が満杯（前の状態 ready）
- 2027-01-01T12:47:00Z note antigravity-app@J: かんばんトリアージでユニバーサル担当指定（AGENTS.md 2026-12-25）へ統一
