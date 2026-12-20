# かんばん（board/）

このフォルダのカードは、どの担当（Claude・Codex・Antigravity・Haiku など）でも、どの端末（U9・J・Thank・クラウド）でも、1枚ずつ取って進める作業の一覧です。
カードは `board/cards/<ID>.md` の1ファイルで、gitが取り合いの鍵です。
先にpushできた取り方だけが有効です。

## 取る

1. `git pull --ff-only` で最新にする。
2. `status: ready` で、`depends` のカードがすべて `done`、`device`・`agent` が自分に合うものを、IDの若い順に選ぶ。
   `status: doing` でも `claimed_at` から `lease_hours` を過ぎたカードは、期限切れとして取ってよい。
3. `status: doing`、`owner: <担当>@<端末>`、`claimed_at: <UTCの時刻>` に書き換え、履歴に1行足して、そのカードだけをcommitしてpushする。
4. pushが拒まれたら、別の担当が先に取った。自分のcommitを捨てて1からやり直す。

Recordinatorがある端末では `recordinator board next --agent <担当> --device <端末>` が1から4をまとめて行う。

## 進める・終える・止まる

- 1度に持つのは1枚だけ。
- 長くかかるときは `lease_hours` が切れる前に `claimed_at` を更新してpushする（`board renew`）。
- 終えたら `status: done` と、`done_when` を満たした証拠（commit・ファイル・リンク）を `result` に書いてpushする（`board done --result`）。
- 本人の判断が要るときは、推奨で先へ進めないかをまず考える。
  進めないときだけRecordinatorに問いを出し（`recordinator ask`）、カードを `status: blocked`、`blocked_reason`・`question` に問いのIDを書いてpushする（`board block`）。
  問いが閉じると `board unblock` で `ready` に戻る。
- 取得・配置・変換・実行は担当が行う。本人に回すのはログインなど本人にしかできない一歩だけ。
- 自分では終えられないと分かったら、理由を履歴に書いて `status: ready` に戻す（`board release`）。

## カードを足す

`recordinator board add --prefix <接頭辞> --title <題名> --done-when <測れる完了条件>`。
手で足すときは、既存のカードを写して `id` を次の番号にする。
`done_when` は、誰が見ても満たしたか分かる一行にする（「良くなった」ではなく「判定がaccept」「誤り率5%未満」）。

## VastCoreでの置き方（2026-12-20）

- `docs/haiku/cards/` のHaikuの作業カードは、そのまま同じかんばんのカードとして並ぶ（`docs/haiku/RUNBOOK.md` のStatus行が正本）。
  Haikuのカードは、終えるとHaiku以外の担当の確認（accept）を待つ。
- 品質の盤（`docs/quality/BOARD.md`）の不合格・警告の行は、1基準1枚の `VCQ-` カードになる（`recordinator board from-quality --quality-board docs/quality/BOARD.md --prefix VCQ`）。
  盤を作り直してその行が消えると、カードは測定を結果にして閉じる。
  盤の順（順の列）が取る順番で、`priority` に入る。
- 3Dモデル・景観の採否は本人が決める。カードの完了条件は測れる基準（盤の行が消える等）にし、見た目の好みを完了条件にしない。
