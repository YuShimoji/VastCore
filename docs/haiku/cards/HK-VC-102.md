# HK-VC-102 Player の起動引数のうち探索に効くものと既定を一覧にする

Status: accepted 2026-12-20 05:22 JST（done claude-haiku-5-5 2026-12-20 05:20 JST）
種類: 調査
基準: branch `codex/vc-development-readiness-20260711`（commit `e068fab` 以降）
大きさ: 検索が主、30分以内の想定
作成: Claude Opus 2026-12-20
計画: [ワールドマップ探索までの最短の道筋](../EXPLORATION_PLAN.md)

## 目的

Player の起動引数は約108個あり、多くは確認・撮影用。上位モデルが「探索版」の設定（既定は変えずに入れる機能）を決めるために、探索の一巡に効く引数と、その既定・計測の状態を一覧にする。

## 読むファイル

- `git grep -n "GetCommandLineArgs" -- Assets/Scripts` で出るファイルの、引数を読む部分
- `scripts/region-map.ps1`（`-Mode build-windows` と `play` が渡す引数）
- `docs/runtime-state.md` の Next Action（水 W1・路面 R1 など計測待ちの機能の行）
- `docs/02_design/environment-readiness.json`（`residualBacklog` と各機能の状態）

## やること

1. `git grep -hoE '"-[a-z]+[A-Za-z]*"' -- Assets/Scripts | sort -u` で引数の名前をすべて拾う。
2. 各引数を「探索の一巡に効く（地上の見え方・水・道路・草・部品の出し入れ・負荷）」「確認・撮影・計測専用」「不明」に分ける。分け方の根拠（読んでいる箇所のファイル:行）を書く。
3. 「探索の一巡に効く」ものだけを表にする：引数、値、既定、何が変わるか、`region-map.ps1` の `build-windows` / `play` で渡しているか、計測の状態（runtime-state・台帳の記述から。例：路面 R1 は着地の負荷の再計測待ち）。
4. 同じ働きを持つ設定（`RegionLookSpec` などの既定値）がコードにあれば、その場所も列にする。

## やってはいけないこと

- 既定値や引数を変える。探索版の設定を決める（それは上位）。

## 書いてよい場所

- `docs/haiku/out/HK-VC-102.md`
- `docs/haiku/cards/HK-VC-102.md` の `Status:` 行

## 完了条件

- 手順1の全引数が3分類のどれかに入っている（件数を書く）。
- 「探索の一巡に効く」表がある。

## 確認方法

- 手順1の件数と、3分類の件数の合計を比べる。
