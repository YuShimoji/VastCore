# 未統合の worktree をどれから統合し、どれを閉じるか
Type: grilling
Label: wayfinder:grilling
Status: open

## Question

2026-12-15 に `git merge-tree` で調べた結果。統合する・成果だけ移す・閉じるのどれにするか。閉じる前に差分と未追跡ファイルを `D:/AI-Runs/VastCore/removed/` へ保存する。

| branch | 先行 commit | 衝突 | 未commit |
|---|---|---|---|
| runtime-asset-placement | 2 | 0 | 0 |
| natural-ground-transition | 5 | 0 | 32 |
| layered-cave | 9 | 6 | 3 |
| grassland-blade-geometry（下の行を含む） | 15 | 5 | 1 |
| grassland-vegetation-integration | 10 | 4 | 15 |
| props-catalog-foundation | 1 | 9 | 2 |
| feature/grassland-env-sample | 1 | 19 | 3 |

先行 commit の無い worktree は5つ。うち modern-city-block（25件）と sky-asset-trial（31件）には未commit の変更がある。
