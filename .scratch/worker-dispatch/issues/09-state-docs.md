# 状態文書を1本にする節目は、もう来ているか
Type: grilling
Label: wayfinder:grilling
Status: open
Blocked by: 07

## Question

`CONTINUATION.md` への一本化と ProjectSettings の LFS 解除は、2026-12-05 に本人が「`runtime-state.md` を編集中の worktree が統合された時点」で行うと決めた。2026-12-15 の確認では、登録済みの worktree 13件のどれにも両文書の未commit の差分が無く、先行 commit のある4つ（blade・cave・ground-transition・placement）も両文書を変えていない。この状態を節目とみなしてよいか。Pulse・`check-project-state.ps1`・`build-work-hub.py` の読み先を替える順と、戻す条件は何か。
