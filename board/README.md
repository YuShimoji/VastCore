# かんばん（board/）

[再現したいロケーションの10景を比較](#再現したいロケーション)

このrepoの作業を、1枚1ファイルのカード（`board/cards/<ID>.md`）で進める。先にpushできた取り方だけが有効。
取り方・振り分け・検収・返し方の決まりは、ここへ写さない。正本は Recordinator の [board/README.md](https://github.com/YuShimoji/Recordinator/blob/main/board/README.md)（端末では `D:\AI-Runs\board-work\Recordinator\board\README.md`）。
取る時は `recordinator board next --repo <このrepoの自分のclone> --agent <担当> --device <端末>` を使い、正本を読めない時は、カードを取らずに理由を返す。

## VastCoreでの置き方（2026-12-20）

- `docs/haiku/cards/` のHaikuの作業カードは、そのまま同じかんばんのカードとして並ぶ（`docs/haiku/RUNBOOK.md` のStatus行が正本）。
  Haikuのカードは、終えるとHaiku以外の担当の確認（accept）を待つ。
- 品質の盤（`docs/quality/BOARD.md`）の不合格・警告の行は、1基準1枚の `VCQ-` カードになる（`recordinator board from-quality --quality-board docs/quality/BOARD.md --prefix VCQ`）。
  盤を作り直してその行が消えると、カードは測定を結果にして閉じる。
  盤の順（順の列）が取る順番で、`priority` に入る。
- prop は種類ごとに本人へ採否を聞かず、自動判定で進める。本人には区切りごとに1回まとめて見せ、返事を待たない（[DS-018](../docs/02_design/PROP_AUTO_GATE_SPEC.md)、2026-12-24 本人依頼）。`done_when` に本人の採否・回答を書かない。

## カードの数を増やさない（2026-12-27 かんばん整理）

- `result` が「統合先」で始まるカードは、別のカードへまとめて閉じた物。作業は終わっていない。残りの条件は統合先の「取り込んだ条件」が持つ。
- 題名に「束」と付くカードは、順番が来た時に元のカードを1件だけ `ready` に戻し、束の `depends` にそのIDを足して進める。
- 品質の盤の不合格は、直す担当のカードに条件として足す。閉じた VCQ カードの `source` は消さない。収穫がこの値で同じ基準の作り直しを防いでいる。
- 新しいカードを足す前に、同じ場所を直すカードが無いかを探し、あればそこへ条件を足す。
- 本文は目的・完了条件・今の状態・次の一手に絞り、1,500字を目安にする。古い追記はGitの履歴で追う。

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
