---
id: HK-VC-107
title: 探索版で差し替えが要るモデルを洗い出す
status: later
device: any
agent: claude,codex,antigravity,haiku
review: peer
depends:
done_when: `CreatePrimitive` の全箇所が表にあり、画像で崩れて見える物が少なくとも画像1枚につき1行（崩れが無い画像は「なし」と書く）。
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
# HK-VC-107 探索版で差し替えが要るモデルを洗い出す

Status: open
種類: 調査（読み取りだけ）
基準: branch `codex/vc-development-readiness-20260711`（完了条件 K1〜K8 の計測が入った commit 以降）
大きさ: コードの検索と画像の確認、60分以内の想定
作成: Claude Opus 2026-12-20
計画: [ワールドマップ探索までの最短の道筋](../EXPLORATION_PLAN.md) の完了条件 K5

## 目的

本人の所見「モデル自体の差し替えが必要な箇所が多い」（2026-12-20）を、差し替え候補の一覧にする。上位はこの一覧から、作り直す物・既存の素材で足りる物・後回しの物を分ける。差し替えるかどうかは本人が決める。

## 読むファイル

- `Assets/Scripts/RegionMap/View/` の `GameObject.CreatePrimitive` を使う所（19か所）と、メッシュを手で組む所（`new Mesh` を使う所）
- 通し試験の出力 `D:/AI-Runs/VastCore/exploration-v1/` の最新の回の `results.md`（「差し替えが要るモデル」「物の種類」の表）と、着地ごとの画像 `*-ground.png`・`*-drone.png`
- `Assets/Art/` の下の既存の素材（フォルダ名とファイル名だけでよい）

## やること

1. `CreatePrimitive` を使う所を全部挙げ、何を表しているか（自分の体・バギー・ドローン・洞窟の入口・地上の物・雨など）を書く。
2. 画像を見て、形が崩れて見える物（宙に浮いた板、継ぎ目の目立つ木、箱のままの物など）を挙げ、どの画像のどのあたりかを書く。どのコードが描いているかは、名前やフォルダから分かる範囲で書き、分からなければ「不明」とする。
3. 1と2を1つの表にまとめる。列は「物・描いているコード（file:line）・今の形・出た画像・`Assets/Art/` にある近い素材（無ければ空欄）・目立ち方（着地のたびに見える／特定の生物群だけ／遠くだけ）」。

## やってはいけないこと

- ソース・素材・シーンを直す。素材をダウンロードする・生成する。
- 差し替えるか、どれを使うかを決める（候補を並べるだけ）。

## 書いてよい場所

- `docs/haiku/out/HK-VC-107.md`
- `docs/haiku/cards/HK-VC-107.md` の `Status:` 行

## 完了条件

- `CreatePrimitive` の全箇所が表にあり、画像で崩れて見える物が少なくとも画像1枚につき1行（崩れが無い画像は「なし」と書く）。

## 確認方法

- `rg -c "CreatePrimitive" Assets/Scripts/RegionMap` の合計と、表の「描いているコード」列の数が合うことを確かめる。

## 履歴
- 2027-01-01T09:28:50Z add agent:recordinator-harvest（docs/haiku/cards/HK-VC-107.md から移した）
- 2027-01-01T09:28:50Z later full: 着手列が満杯（前の状態 ready）
- 2027-01-01T12:47:00Z note antigravity-app@J: かんばんトリアージでユニバーサル担当指定（AGENTS.md 2026-12-25）へ統一
