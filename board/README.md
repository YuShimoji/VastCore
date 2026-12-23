# かんばん（board/）

[再現したいロケーションの10景を比較](#再現したいロケーション)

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

## 振り分けの決まり（2026-12-20 本人「Claudeに作業が集中するのを防ぎ、他のAI IDEにも取らせたい」）

- カードの `prefer` に、向く担当を書く。
  - `codex`: 試験で確かめられるコードの直し・試験を足す・機械的な置き換え。
  - `antigravity`: 素材・画面・調べもの・実機で動かして確かめる作業。
  - `claude`: 設計の判断・方針の比較・複数repoにまたがる直し・他の担当の結果の確認。
- カードを足すときは `--prefer` を必ず付ける（収穫・AIでの収穫も同じ）。迷ったら `codex`。
- `prefer` が自分でないカードは、readyになってから24時間は `board next` が渡さない（その担当に残す）。24時間を過ぎたら誰でも取れる。
- Claudeは確かめる側。`board next` はClaudeにまず確認待ち（review）を渡し、次に `prefer: claude` のカードを渡す。
  `prefer` の無いカードもCodex・Antigravityに先に回す。
- 確認待ちを渡されたら、取る手続きは要らない。結果を確かめて `board accept` か `board reject --note <足りない点>` で閉じる。
- IDを名指しした `board take` はこの決まりに縛られない。急ぐときや本人の指示があるときに使う。

## 進める・終える・止まる

- 1度に持つのは1枚だけ。
- 長くかかるときは `lease_hours` が切れる前に `claimed_at` を更新してpushする（`board renew`）。
- 終えたら `status: done` と、`done_when` を満たした証拠（commit・ファイル・リンク）を `result` に書いてpushする（`board done --result`）。
- 本人の判断が要るときは、推奨で先へ進めないかをまず考える。
  進めないときだけRecordinatorに問いを出し（`recordinator ask`）、カードを `status: blocked`、`blocked_reason`・`question` に問いのIDを書いてpushする（`board block`）。
  問いが閉じると `board unblock` で `ready` に戻る。
- 取得・配置・変換・実行は担当が行う。本人に回すのはログインなど本人にしかできない一歩だけ。
- 自分では終えられないと分かったら、理由を履歴に書いて `status: ready` に戻す（`board release`）。

## 自動で足す（収穫）

- `recordinator board harvest --repo .` が、測れる所からカードを足し、測れたら閉じる。
  - 品質の盤（`board/harvest.json` の `quality_boards`）: 不合格の基準1つにカード1枚。盤から行が消えたら閉じる。
  - 試験の結果（`junit` のJUnit XML）: 落ちた試験1つにカード1枚。通ったら閉じる。
  - Recordinatorで本人が答えた問い（`projects` のProject名、`questions_since` 以降）: 回答を作業に反映するカード1枚。問いのIDを書いたcommitがあれば閉じる。保留・後で・任せる等の回答はカードにしない。
- `recordinator board harvest-all` は、この端末に `board register` したすべてのrepoで同じことをする。
- 文章で書かれた次の一手（`CONTINUATION.md` など）は、担当が読んでカードにする（下の「AIでの収穫」）。

## AIでの収穫

1. `CONTINUATION.md`（無ければ状態文書）の「次の一手」と「未了」を読む。
2. 1セッションで終わり、`done_when` を測れる形で書ける作業だけをカードにする。
   本人の判断が要るもの、権利・公開・認証・支払い、取り返しのつかない操作はカードにしない。
3. 1回に足すのは3枚まで。`recordinator board add ... --source continuation:<短い名前>` で足す（同じ出所・ほぼ同じ題名の2枚目は道具が断る）。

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
- prop は種類ごとに本人へ採否を聞かず、自動判定で進める。本人には区切りごとに1回まとめて見せ、返事を待たない（[DS-018](../docs/02_design/PROP_AUTO_GATE_SPEC.md)、2026-12-24 本人依頼）。`done_when` に本人の採否・回答を書かない。

## 再現したいロケーション

現代の同じワールドに置く地上構想画。画像を押すと、出典・約30 m先の見え方・別の土地で変える条件を記したカードが開く。美術採用と3D実装は別工程。

### 広く使える風景

| | |
| --- | --- |
| [![石造りの村道](locations/01-lane.jpg)](cards/VCL-001.md)<br>[01　石造りの村道](cards/VCL-001.md) ・ 人工物 | [![舟屋の入江](locations/02-boathouses.jpg)](cards/VCL-002.md)<br>[02　舟屋の入江](cards/VCL-002.md) ・ 人工物 |
| [![苔むす巨岩林](locations/03-moss.jpg)](cards/VCL-003.md)<br>[03　苔むす巨岩林](cards/VCL-003.md) ・ 自然物 | [![白い砂の海](locations/04-dunes.jpg)](cards/VCL-004.md)<br>[04　白い砂の海](cards/VCL-004.md) ・ 自然物 |
| [![波打つ丘の畑](locations/05-fields.jpg)](cards/VCL-005.md)<br>[05　波打つ丘の畑](cards/VCL-005.md) ・ その他 | [![朝霧の峠](locations/06-pass.jpg)](cards/VCL-006.md)<br>[06　朝霧の峠](cards/VCL-006.md) ・ その他 |

### 珍しい条件で現れる絶景

| | |
| --- | --- |
| [![谷を渡る大水路](locations/07-aqueduct.jpg)](cards/VCL-007.md)<br>[07　谷を渡る大水路](cards/VCL-007.md) ・ 人工物 | [![海崖の廃鉱](locations/08-mine.jpg)](cards/VCL-008.md)<br>[08　海崖の廃鉱](cards/VCL-008.md) ・ 人工物 |
| [![玄武岩の峡谷](locations/09-basalt.jpg)](cards/VCL-009.md)<br>[09　玄武岩の峡谷](cards/VCL-009.md) ・ 自然物 | [![湖に沈んだ村](locations/10-lake.jpg)](cards/VCL-010.md)<br>[10　湖に沈んだ村](cards/VCL-010.md) ・ その他 |
