# HK-VC-105 seed 9 の地点と、通し試験に使う降下地点の候補を表にする

Status: accepted 2026-12-20 05:22 JST（done 2026-12-20 05:18）
種類: 試作（試験の材料づくり）
基準: branch `codex/vc-development-readiness-20260711`（commit `e068fab` 以降）
大きさ: 実行1〜2回、20分以内の想定
作成: Claude Opus 2026-12-20
計画: [ワールドマップ探索までの最短の道筋](../EXPLORATION_PLAN.md)

## 目的

上位モデルが組む通し試験は、決まった地点へカーソルを動かしてサーチし、降りる。seed 9 の地点18件と、すでに記録で使っている座標（住宅地・中心街・割れ岩など）を1つの表にし、試験で使う地点を選びやすくする。

## 読むファイル

- `docs/runtime-state.md` と `CONTINUATION.md` のうち、seed 9 の座標が書かれた行（`git grep -nE "[0-9]+\.[0-9]+, ?[0-9]+\.[0-9]+|X[0-9]+\.[0-9]+" -- docs/runtime-state.md CONTINUATION.md docs/02_design/REGION_MAP_EXPLORATION_SPEC.md`）

## やること

1. `dotnet run --project tools/RegionMapPreview -c Release -- --seed 9 --res 1024 --style satellite --modern-development --sites --areas --out D:/AI-Runs/VastCore/haiku/HK-VC-105` を実行する（ビルド済みなら `--no-build` を付ける）。
2. コンソールの `地点NN X… Y… …m 呼び名` の行（地点の行は毎回出る）と、エリアの行を拾い、地点ごとに1行の表にする：番号、X、Y、標高、呼び名、エリア名（エリアの行から、X・Y が入るエリアを書く。分からなければ空欄）。
3. 文書に記録のある seed 9 の座標（住宅地・中心街の通路・割れ岩の X44.10・Y76.10 など）を同じ表に「記録の座標」として足す（出典のファイル:行）。
4. 通し試験の候補として、異なる地面（街・草原・岩場・水際）から4か所を選び、選んだ理由を地形の種類と標高だけで書く（見た目の評価は書かない）。

## やってはいけないこと

- ソースを変える。地点の配置を変える。

## 書いてよい場所

- `docs/haiku/out/HK-VC-105.md`
- `docs/haiku/cards/HK-VC-105.md` の `Status:` 行
- `D:/AI-Runs/VastCore/haiku/HK-VC-105/`

## 完了条件

- 地点の行がコンソールに出た件数と同じだけある（2026-11 の記録では18件）。
- 候補4か所に理由がある。

## 確認方法

- コンソールの `地点` の行の数と表の行数を比べる。
