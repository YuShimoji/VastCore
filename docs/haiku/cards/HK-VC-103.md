# HK-VC-103 記録に残っている探索を止める不具合の候補を洗い出す

Status: accepted 2026-12-20 05:22 JST（done Haiku 5.5 2026-12-20 05:13 JST）
種類: 調査
基準: branch `codex/vc-development-readiness-20260711`（commit `e068fab` 以降）
大きさ: 読むファイル6本前後、30分以内の想定
作成: Claude Opus 2026-12-20
計画: [ワールドマップ探索までの最短の道筋](../EXPLORATION_PLAN.md)

## 目的

見た目の課題と、探索の一巡を止める・遅くする不具合が、多くの文書に混ざって書かれている。探索を止めるものだけを取り出し、上位モデルが直す順を決める材料にする。

## 読むファイル

- `docs/runtime-state.md`
- `CONTINUATION.md`
- `docs/02_design/REGION_MAP_EXPLORATION_SPEC.md` の8節（既知の制限）
- `docs/02_design/environment-readiness.json` の `residualBacklog`
- `.scratch/worker-dispatch/issues/01-inventory.md`
- `docs/02_design/VOYAGE_SPEC.md` の既知の問題の節（あれば）

## やること

1. 不具合・制限・未確認の記述を拾い、1行ずつ表にする：内容（自分の言葉で短く）、出典のファイル:行、日付。
2. 各行を分類する：「止める」（落下・抜け・固まる・戻れない・保存が消える）、「遅くする」（待ち時間・カクつき・着地の負荷）、「見た目だけ」、「未確認」（確かめた記録が無い）。根拠になる語句を書く。
3. 「止める」「遅くする」「未確認」だけを先頭にまとめ、一巡のどの段階（地図・サーチ・降下・地上の移動・帰還）で起きるかを列にする。

## やってはいけないこと

- 見た目の良し悪しを書く。直し方を決める。

## 書いてよい場所

- `docs/haiku/out/HK-VC-103.md`
- `docs/haiku/cards/HK-VC-103.md` の `Status:` 行

## 完了条件

- 手順3のまとめがあり、各行に出典のファイル:行がある。

## 確認方法

- まとめから3行を選び、出典の行を開いて内容が合っていることを確かめる。
