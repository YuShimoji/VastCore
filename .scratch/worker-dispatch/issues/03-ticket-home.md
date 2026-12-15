# 票の置き場と「取った」印をどこに一本化するか
Type: grilling
Label: wayfinder:grilling
Status: open
Blocked by: 01, 02

## Question

票の本文と「取った」印を、Recordinator の Task、`.scratch`、git 外の台帳のどこに置くか。`.scratch` の印は merge するまで他の worktree に見えない。Recordinator は版の照合で同時更新を検出できるが、`task next` は読むだけで、票を取る操作は無い。git 外の台帳は排他できるが、端末ごとに別になる。2人が同時に取ろうとしたとき、どの仕組みが1人だけに渡すか。
