# HK-VC-104 地図の生成と拡大の待ち時間を Unity なしで測る

Status: accepted 2026-12-20 05:22 JST（done claude-haiku-5-5 2026-12-20 05:18 JST）
種類: 定型の検証
基準: branch `codex/vc-development-readiness-20260711`（commit `e068fab` 以降）
大きさ: 実行9〜12回、30分以内の想定
作成: Claude Opus 2026-12-20
計画: [ワールドマップ探索までの最短の道筋](../EXPLORATION_PLAN.md)

## 目的

探索版を開いてから地図が出るまでの待ちの大半は、地域の生成（侵食が大半）。Unity を使わない `tools/RegionMapPreview` で seed ごとの生成と拡大の時間を測り、上位モデルが待ち時間の目標と、直す価値のある段を決める材料にする。

## 読むファイル

- `docs/02_design/REGION_MAP_EXPLORATION_SPEC.md` の7節（実行方法）と8節（生成時間の記録）

## やること

1. `dotnet build tools/RegionMapPreview -c Release -v q --nologo` を1回。
2. seed 7・8・9 それぞれ3回、`dotnet run --project tools/RegionMapPreview -c Release --no-build -- --seed <seed> --res 1024 --style satellite --modern-development --out D:/AI-Runs/VastCore/haiku/HK-VC-104` を実行し、コンソールの `工程:` の行と、`描画=…ms PNG保存=…ms` の行、全体の時間（`Measure-Command` か `time`）を記録する。
3. seed 9 の拡大を1回、`dotnet run --project tools/RegionMapPreview -c Release --no-build -- --seed 9 --development-details --development-size 8,1,0.5 --out D:/AI-Runs/VastCore/haiku/HK-VC-104` で実行し、`development_detail … build=…ms render=…ms` の行を記録する。
4. 表にする：seed、回、工程ごとの時間、描画、全体。seed ごとの中央値も出す。SP-021 8節の記録（1024² で 17.0 秒など）と並べる。
5. 実行中に他の重い処理（Unity・別の計測）が動いていたかを `Get-Process Unity -ErrorAction SilentlyContinue` で確かめて書く。

## やってはいけないこと

- ソースを変える。`unity-slot.ps1` の枠を取る（この計測は CPU だけで、厳密計測ではない）。

## 書いてよい場所

- `docs/haiku/out/HK-VC-104.md`
- `docs/haiku/cards/HK-VC-104.md` の `Status:` 行
- `D:/AI-Runs/VastCore/haiku/HK-VC-104/`

## 完了条件

- seed 7・8・9 の3回ずつと、seed 9 の拡大1回の行がある（失敗した回は終了コードと出力の最後20行）。

## 確認方法

- 表の行数が10行（9回＋拡大1回）あることを数える。
