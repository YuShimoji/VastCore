---
id: HK-VC-003
title: 判断待ち V2 の4案で seed 9 の都市がどう動くかを並べる
status: blocked
device: any
agent: haiku,antigravity
review: upper
depends:
done_when: 4案すべての行が表にある（失敗した回は終了コードと出力の最後20行）。
lease_hours: 2
owner:
claimed_at:
result:
blocked_reason: 2026-12-20 探索 v1 の計画で V2 を 0 に仮決めしたため後回し（本人が V2 を見直すときに open に戻す）
question:
source: haiku-card
legacy_status: hold 2026-12-20 探索 v1 の計画で V2 を 0 に仮決めしたため後回し（本人が V2 を見直すときに open に戻す）
---
# HK-VC-003 判断待ち V2 の4案で seed 9 の都市がどう動くかを並べる

Status: hold 2026-12-20 探索 v1 の計画で V2 を 0 に仮決めしたため後回し（本人が V2 を見直すときに open に戻す）
種類: 試作（比較材料づくり）
基準: branch `codex/vc-development-readiness-20260711`（commit `0921218` 以降）
大きさ: 読むファイル2本、実行4回、30分以内の想定
作成: Claude Opus 2026-12-20

## 目的

`CONTINUATION.md` の判断待ち V2（平野の筋を減らすしきい値 `RegionSpec.IncisionThreshold`、0／0.05／0.08／0.12）は本人の回答待ち。4案を同じ条件で Unity なしに作り、都市の位置と開発の数値を並べて、上位モデルが本人に渡す材料にする。どれが良いかは書かない。

## 読むファイル

- `CONTINUATION.md` の「判断待ち」の V2 の行
- `docs/02_design/REGION_MAP_EXPLORATION_SPEC.md` の `IncisionThreshold` が出てくる行（`git grep -n IncisionThreshold docs/02_design/REGION_MAP_EXPLORATION_SPEC.md`）

## やること

1. しきい値 X を 0、0.05、0.08、0.12 の順に、次を1回ずつ実行する。
   `dotnet run --project tools/RegionMapPreview -c Release -- --seed 9 --style satellite --modern-development --sites --incision X --out D:/AI-Runs/VastCore/haiku/HK-VC-003 --name incision-X`
2. 各回のコンソールから、都市ごとの位置（`…: x=…km y=…km` の行）、`highway=`・`city_blocks=`・`rural_buildings=` の行、所要時間、出た画像のファイル名を拾う。
3. 4案を1つの表にする（行＝しきい値、列＝都市の位置・幹線の長さ・街区の数・郊外の建物の数・時間・画像）。0 との差（都市が何 km 動いたか、置けなかった都市）も列にする。
4. 4枚の画像を横に並べた1枚の画像を作る（Python の Pillow が使えれば。無ければ省いて「確かめていないこと」に書く）。保存先は同じフォルダの `incision-compare.png`。

## やってはいけないこと

- `RegionSpec` の既定値やソースを変える。既定は本人の回答まで 0 のまま。
- どの案が良いか、見た目の良し悪しを書く。

## 書いてよい場所

- `docs/haiku/out/HK-VC-003.md`
- `docs/haiku/cards/HK-VC-003.md` の `Status:` 行
- `D:/AI-Runs/VastCore/haiku/HK-VC-003/`

## 完了条件

- 4案すべての行が表にある（失敗した回は終了コードと出力の最後20行）。
- 画像のパスと大きさが結果にある。

## 確認方法

- `ls D:/AI-Runs/VastCore/haiku/HK-VC-003/` の内容と、結果の表の画像名を照らし合わせる。

## 履歴
- 2027-01-01T09:28:50Z add agent:recordinator-harvest（docs/haiku/cards/HK-VC-003.md から移した）
