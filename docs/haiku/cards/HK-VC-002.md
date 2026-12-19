# HK-VC-002 RegionMapPreview の全オプションと使い方をまとめる

Status: accepted 2026-12-20 05:10 JST（done 2026-12-20 04:58 JST）
種類: 調査
基準: branch `codex/vc-development-readiness-20260711`（commit `0921218` 以降）
大きさ: 読むファイル3本（`Program.cs` は約560行）、30分以内の想定
作成: Claude Opus 2026-12-20

## 目的

`tools/RegionMapPreview` は Unity を使わずに地域の鳥瞰図を作り、地点・開発・傾きなどの数値も出す道具。オプションが81個あり、使い方が `Program.cs` の中にしか無い。一覧にして、上位モデルや他の担当が Unity を開かずに確かめられることを増やす。

## 読むファイル

- `tools/RegionMapPreview/Program.cs`（引数の解釈と出力）
- `tools/RegionMapPreview/RegionMapPreview.csproj`（.NET の版）
- `docs/02_design/REGION_MAP_EXPLORATION_SPEC.md` のうち、オプション名が出てくる節だけ（`git grep -n -- '--' docs/02_design/REGION_MAP_EXPLORATION_SPEC.md` で探す）

## やること

1. `Program.cs` の `case "--…"` をすべて拾い、オプションごとに1行の表を作る：名前、値の有無と型、既定値、何が変わるか（コードから読める範囲）、何を出力するか（ファイル名の形・コンソールの行）。
2. オプションを用途でまとめる（地形の形、描画、地点・エリア、現代の開発、詳細・3D、雲・天気、計測 など）。
3. よく使いそうな組み合わせを5つ、そのまま貼れるコマンドで書く。最低限：基本の衛星図、地点つき、現代の開発つき（`--modern-development`）、傾きの計測（`--measure`）、出力先の指定。
4. 試しに1つだけ実行する：`dotnet run --project tools/RegionMapPreview -c Release -- --seed 9 --style satellite --sites --out D:/AI-Runs/VastCore/haiku/HK-VC-002`。所要時間、出たファイル、コンソールの最後20行を記録する。`dotnet` が無ければ入れずに returned（情報不足）にする。.NET SDK の導入は端末の設定の変更なので、上位が扱う。

## やってはいけないこと

- `Program.cs` やその他のソースを変える。
- 出た画像の見た目を評価する。

## 書いてよい場所

- `docs/haiku/out/HK-VC-002.md`
- `docs/haiku/cards/HK-VC-002.md` の `Status:` 行
- `D:/AI-Runs/VastCore/haiku/HK-VC-002/`

## 完了条件

- 表の行数が `git grep -c 'case "--' tools/RegionMapPreview/Program.cs` の数と同じ（2026-12-20 時点で81）。
- 手順4の結果（成功ならファイルと時間、失敗なら終了コードと出力）がある。

## 確認方法

- 上の `git grep -c` を実行して表の行数と比べる。
