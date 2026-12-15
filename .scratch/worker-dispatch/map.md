# 残タスクを一本化し、担当が自分で票を取れるようにする
Label: wayfinder:map

## Destination

どの担当（Codex・Claude・Antigravity）も、1か所に並んだ着手可能な票を同じ手順で取り、結果を同じ票へ返せる。基盤の残タスク（残タスクの一本化、未commitの変更と未統合 worktree の始末、状態文書の一本化）は完了している。景観制作の残りは、担当がすぐ着手できる票になっている。

## Notes

- 本人の依頼（2026-12-15）「残タスクを完了させ、Workerにタスクを安定的に割り振りできるようにする開発基盤を整理したいです。」。同日の回答で、終点は「基盤は完了、景観は票に」、渡し方は「担当が票を取る」に決まった。統括と Web 監修は、票の作成・優先順・検収を受け持つ。
- この地図は実行も含む。判断が決まった票は、その票の中で実行と読み戻しまで行う。1セッション1票（research を除く）。
- grilling の票は grilling と domain-modeling を使い、本人の回答で決める。担当が代わりに答えない。見た目の採否には推奨を付けない。
- 共有 checkout では他担当の変更に触れず、commit はパス指定で行う。計測待ち列 `D:/AI-Runs/VastCore/strict-queue/` は動いていることがあるので、`unity-slot.ps1 status` を先に見る。
- 現状の入口: [CONTINUATION](../../CONTINUATION.md)・[現況](../../docs/runtime-state.md)・[依頼単位と共有枠](../../docs/OPERATOR_WORKFLOW.md)・[環境台帳](../../docs/02_design/environment-readiness.json)・[段9の工程](../../docs/02_design/REGION_MAP_EXPLORATION_SPEC.md)・[景観の判断地図](../world-environment/map.md)。
- research の結果は、既存地図の前例に合わせて子票の Answer に書く（調査用の branch は作らない）。

## Decisions so far

- [残タスクは重複を除くと何件で、どれが今着手できるか](issues/01-inventory.md)　未完は51件。担当なしで今取れるのは6件だけで、残りは枠待ち11・他の作業待ち13・本人の回答待ち13・担当あり7・この地図1。
- [3種の担当は票の置き場の候補を読み書きできるか](issues/02-worker-access.md)　書けるのは Codex のスレッドと Claude。新規の外部起動 Codex は書けず、Antigravity は実績が無い。二重取りを止められるのは Recordinator（版の明示が条件）と git 外の台帳で、どちらも同じ端末の中だけ。

## Not yet specified

- 一本化した後、元の置き場（環境台帳の残作業、景観地図の子票、枠の待ち列、依頼票）のどれを参照専用にし、Work Hub の読み先をどう替えるか。置き場が決まると切り出せる。
- 取ったまま止まった担当の票を、いつ誰が列へ戻すか。票を取った印の持ち方で変わる。
- 着手可能な票が尽きたとき、誰が何を見て補充するか。
- 別端末（thank）の担当が同じ列に加わる方法。`D:/AI-Runs` は端末ごとに別。

## Out of scope

- 草・水・街・洞窟などの景観の制作と、見た目の採否。この地図では票にするところまで。
- PiWash など他プロジェクトの運用の変更。GPU の取り合いは VastCore 側の決まりで扱う。
