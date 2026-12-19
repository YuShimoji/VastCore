# HK-VC-002 結果

Status: done
実行: claude-haiku-5-5 2026-12-20 04:58 JST / 基準 commit fa12dc83

## 結論
- `tools/RegionMapPreview/Program.cs` の `case "--…"` は 81 件で、カードの基準（81）と一致した（`git grep -c` 実行、終了 0）。
- 表（下）に 81 行。値の型と既定値は `RegionSpec.cs`・`RegionMapRenderer.cs`・`RegionDetail.cs` とプログラム内の局所変数初期値から読んだ。
- 手順4の実行は成功（終了 0、約 12 秒、ビルド警告 7 件は既存の CS0649 のみ）。出力は `D:\AI-Runs\VastCore\haiku\HK-VC-002\`。

## 見つけたこと

### 表（81 行）

凡例：「未読」は本体の処理を読んでいない（名前と受け取り方だけ確認）。出力名は `Program.cs` の `stem`（`--name` が無ければ `region-seed<seed>`）と `--out` の下に作られる。

| No | オプション | 値 | 既定 | 用途 | 何が変わるか | 出力 |
|---|---|---|---|---|---|---|
| 1 | `--seed` | int | 7 | 地形の形 | 生成の種（`RegionSpec.Seed`） | 名前の接頭辞 `region-seed<n>` |
| 2 | `--res` | int | 1024 | 描画 | 画像の一辺（px） | 画像サイズ |
| 3 | `--size` | float(km) | 256 | 地形の形 | 地域の一辺 km | 未読 |
| 4 | `--land` | float | 0.17 | 地形の形 | 陸の多さ（`LandBias`） | 未読 |
| 5 | `--mountain` | float | 1 | 地形の形 | 山の強さ | 未読 |
| 6 | `--iterations` | int | 40 | 地形の形 | 侵食の回数 | 未読 |
| 7 | `--uplift` | float(m) | 150 | 地形の形 | 隆起の高さ | 未読 |
| 8 | `--erosion` | float | 0.3 | 地形の形 | 侵食の強さ | 未読 |
| 9 | `--maxslope` | float | 0.55 | 地形の形 | 最大の傾き | 未読 |
| 10 | `--diffusion` | float | 0.012 | 地形の形 | 斜面の拡散 | 未読 |
| 11 | `--jitter` | float | 0.8 | 地形の形 | 水の流れの揺らぎ | 未読 |
| 12 | `--rough` | float(m) | 14 | 地形の形 | 地表の起伏の大きさ | 未読 |
| 13 | `--incision` | float | 0 | 地形の形 | 川の掘り込みの閾値 | 未読 |
| 14 | `--falloff` | float | 1.3 | 地形の形 | 縁での減衰 | 未読 |
| 15 | `--humidity` | float | 0.5 | 気候 | 湿り気 | 未読 |
| 16 | `--north` | float(℃) | -3 | 気候 | 北側の気温 | 未読 |
| 17 | `--south` | float(℃) | 25 | 気候 | 南側の気温 | 未読 |
| 18 | `--style` | 文字列（カンマ区切り） | satellite | 描画 | `satellite` `atlas` `relief` を順に描く | 手順ごとに `<name>-<style>.png` |
| 19 | `--clouds` | float | 0.58 | 描画 | 雲の量（`CloudCover`） | 画像へ反映 |
| 20 | `--exaggeration` | float | 2.6 | 描画 | 起伏の誇張（`Exaggeration`） | 画像へ反映 |
| 21 | `--shadow` | float | 0.3 | 描画 | 影の強さ（`CastShadow`） | 画像へ反映 |
| 22 | `--out` | 文字列 | `artifacts/region-map` | 共通 | 出力フォルダ（無ければ作る） | 全出力の置き場 |
| 23 | `--name` | 文字列 | なし | 共通 | 出力ファイルの接頭辞 | `<name>-…` |
| 24 | `--scale` | int | 1 | 描画 | 画像を 1/n に縮めて保存 | 画像サイズ |
| 25 | `--sites` | フラグ | off | 地点・エリア | 探索地点に印を付ける | 描画 PNG に反映 |
| 26 | `--cloudtile` | フラグ | off | 雲・天気 | 雲の模様だけの1枚を作って終了（他の処理はしない） | `<name または clouds-seed<n>>-tile.png` |
| 27 | `--areas` | フラグ | off | 地点・エリア | エリアの一覧と図を出す | `-areas.png`、`-areas.json` |
| 28 | `--suitability` | フラグ | off | 地点・エリア | 適地の採点の図を出す（`--areas` の出力も一緒に出る） | `-suitability.png`、`-areas.json` |
| 29 | `--measure` | フラグ | off | 計測 | 地形の計測値を出す | `-measurements.csv`、`-measurements.png` |
| 30 | `--trace-terrain` | フラグ | off | 計測 | 生成の各段階の地形を記録する | `-terrain-trace.csv`、`-trace-<段階>.png` |
| 31 | `--lake-detail` | フラグ | off | 計測 | 湖の細部を描く | `-lake-detail.png` |
| 32 | `--compare-baseline` | フラグ | off | 計測 | 平地の比較を出す | `-plain-comparison.csv` |
| 33 | `--baseline-terrain` | フラグ | off | 計測 | 生成に基準地形を使う（`Generate` の最後の引数。未読） | 未読 |
| 34 | `--modern-development` | フラグ | off | 現代の開発 | 2都市・幹線・空港を置く。置けない地形なら終了コード 1 | 描画 PNG に反映、コンソールに開発の説明 |
| 35 | `--development-details` | フラグ | off | 現代の開発 | 開発の詳細図を作る（`--modern-development` を含む） | 未読（`WriteDevelopmentDetails`） |
| 36 | `--land-cover` | フラグ | off | 描画 | 土地被覆の描画（`LandCover`）と平滑な起伏（`SmoothRelief`）を入れる | 描画 PNG に反映 |
| 37 | `--land-cover-bench` | int | 0 | 計測 | 土地被覆の作成＋描画の時間を測る。終わると終了（画像は作らない想定。未読） | 未読 |
| 38 | `--development-size` | 文字列（カンマ区切り） | `8` | 現代の開発 | 開発の詳細図の一辺 km | 未読 |
| 39 | `--development-at` | 文字列 | なし | 現代の開発 | 開発の詳細図の場所の指定（未読） | 未読 |
| 40 | `--cloudframes` | int | 0 | 雲・天気 | 雲の連番画像の枚数 | `<stem>-clouds/f-0000.png`… |
| 41 | `--cloudstep` | float | 4 | 雲・天気 | 連番の1コマの時間の刻み | 未読（連番に反映） |
| 42 | `--cloudbefore` | フラグ | off | 雲・天気 | 連番を、風の変化の前の状態でも作る | `<stem>-clouds-before/` |
| 43 | `--weather-preview` | フラグ | off | 雲・天気 | 天気の確認図を作って終了（他の処理はしない） | `-weather.csv`、`-prevailing.png`、`-reversed.png`、`-storm/` |
| 44 | `--names` | フラグ | off | 地点・エリア | 地名の一覧を出す | `-names.json` |
| 45 | `--naming` | ファイルパス | なし | 地点・エリア | 命名規則のテキストを読み込む | 未読 |
| 46 | `--naming-export` | ファイルパス | なし | 地点・エリア | 既定の命名規則を書き出す（書いて続行） | 指定パスのテキスト、コンソールに場所 |
| 47 | `--sound` | 文字列 | なし | 地点・エリア | 地名の音（`NamingSound`） | 未読 |
| 48 | `--namestyle` | 列挙 | `Descriptive` | 地点・エリア | 地名の作り方（`RegionNameStyle`） | 未読 |
| 49 | `--detail` | 文字列（地点の番号） | なし | 詳細・3D | 指定した地点の詳細地形を作る | 詳細図の PNG（未読） |
| 50 | `--detailsize` | 文字列（カンマ区切り） | `8` | 詳細・3D | 詳細地形の一辺 km | 未読 |
| 51 | `--detailexag` | float | 1.5 | 詳細・3D | 詳細図の起伏の誇張 | 未読 |
| 52 | `--detailres` | int | 1024 | 詳細・3D | 詳細地形の解像度 | 未読 |
| 53 | `--detailrough` | float | 1 | 詳細・3D | 詳細地形の粗さ | 未読 |
| 54 | `--gully` | int | 5 | 詳細・3D | 侵食の溝の回数（`GullyPasses`） | 未読 |
| 55 | `--strata` | float | 0 | 詳細・3D | 地層の強さ | 未読（`-strata` の名前に反映） |
| 56 | `--stratathick` | float(m) | 120 | 詳細・3D | 地層1枚の厚さ | 未読 |
| 57 | `--view3d` | 文字列 `方位,見下ろす角,高さ倍率,距離km,幅,高さ` | なし | 詳細・3D | 斜めから見た絵を作る（既定例 `0,32,3,220,1600,900`） | `<stem>-3d-….png` |
| 58 | `--view3d-focus` | 文字列 `地図X,地図Y,窓の一辺km` | なし | 詳細・3D | 指定の窓を拡大して作り直し、その中心を見る | `<stem>-3d-detail-….png`、`-3d-detail-top.png` |
| 59 | `--view3d-lit` | フラグ | off | 詳細・3D | 3Dの絵を陰影付きにする | 名前に `-lit` |
| 60 | `--steep-coasts` | フラグ | off | 地形の形 | 急な海岸を説明する（コンソール） | コンソールのみ |
| 61 | `--coast-survey` | フラグ | off | 地点・エリア | 海岸の調査 | `-coast.csv`、`-coast-<名前>-plan.png` と各視点の PNG |
| 62 | `--routes` | フラグ | off | 地点・エリア | 通行の区分と道筋を描く（`--view3d-focus` が無いとき） | `-routes.png` |
| 63 | `--volume` | フラグ | off | 詳細・3D | 崖を体積で作り直す（`--view3d` と `--voxel` と合わせて使う） | `-volume-section.png` |
| 64 | `--voxel` | float | 1 | 詳細・3D | 体積の刻み（正の数で体積の崖を有効化） | 未読 |
| 65 | `--mesa` | float | 0 | 詳細・3D | 台地の強さ | 未読 |
| 66 | `--mesa-any` | フラグ | off | 詳細・3D | 台地を全ての気候で作る | 未読 |
| 67 | `--mesa-sites` | フラグ | off | 詳細・3D | 台地の地点を説明する（コンソール） | コンソールのみ |
| 68 | `--ground-cover` | フラグ | off | 描画 | 地表の被覆を説明する（コンソール） | コンソールのみ |
| 69 | `--look` | 文字列 | なし | 詳細・3D | 見え方の図を作る（視点の指定。未読） | `<stem>-look-<視点>.png` |
| 70 | `--look-at` | 文字列 | なし | 詳細・3D | `--look` の見る先（未読） | 未読 |
| 71 | `--look-center` | 文字列 | なし | 詳細・3D | `--look` などの中心（未読） | 未読 |
| 72 | `--sediment-compare` | 文字列（出力先） | なし | 計測 | 堆積の比較図を作る | `<out>/seed<n>-outer…`、`-inner…`（`-shade-s0/s1.png`、`-diff.png`、`-<名前>.png` を含む） |
| 73 | `--sediment` | float | 1 | 計測 | 堆積量（`SedimentAmount`） | 未読 |
| 74 | `--sediment-gravity` | float | 1.25 | 計測 | 堆積の重力係数（`SedimentGravity`） | 未読 |
| 75 | `--sediment-water` | float | 0.4 | 計測 | 堆積の水係数（`SedimentWater`） | 未読 |
| 76 | `--forms` | フラグ | off | 地点・エリア | 形の図を作る（`--detail` と一緒に使う） | `<name>-form-<形>.png`、`-broad.png` |
| 77 | `--ecology` | 文字列 | なし | 詳細・3D | 生態の図を作る（未読） | `<stem>-ecology-<種>-<輪>.png` |
| 78 | `--ecology-at` | 文字列 | `50:50` | 詳細・3D | 生態の図の場所 | 未読 |
| 79 | `--ecology-size` | float | 512 | 詳細・3D | 生態の図の一辺 | 未読 |
| 80 | `--ecology-ring` | 文字列 | `near` | 詳細・3D | 輪（近い・遠いなど。未読） | 未読 |
| 81 | `--formscale` | float | 1 | 地点・エリア | 形の大きさ（`--forms` 用） | 未読 |

注:
- 「出力」の欄で「未読」は、その処理の中身（ファイル名や値の使い方）を読んでいないことを示す。
- 終了する系（早く return する）: `--cloudtile`、`--weather-preview`、`--land-cover-bench`。
- 本カードの「用途」の分類は、名前と上の読めた範囲からの分類で、作者の分類ではない。

### 用途別の要約（1行ずつ）
- 地形の形: 1, 3〜14, 60
- 気候: 15〜17
- 描画: 18〜24, 36, 68
- 地点・エリア: 25, 27, 28, 44〜48, 61, 62, 76, 81
- 現代の開発: 34, 35, 38, 39
- 詳細・3D: 49〜59, 63〜67, 69〜71, 77〜80
- 雲・天気: 26, 40〜43
- 計測: 29〜33, 37, 72〜75

### 組み合わせ 5 件（コピペ用。`<OUT>` は出力先）
1. 基本の衛星図: `dotnet run --project tools/RegionMapPreview -c Release -- --seed 7 --style satellite --out <OUT>`
2. 地点つき: `dotnet run --project tools/RegionMapPreview -c Release -- --seed 9 --style satellite --sites --out <OUT>`
3. 現代の開発つき: `dotnet run --project tools/RegionMapPreview -c Release -- --seed 7 --style satellite --modern-development --out <OUT>`
4. 傾きの計測: `dotnet run --project tools/RegionMapPreview -c Release -- --seed 7 --style satellite --measure --out <OUT>`
5. 出力先の指定と縮小: `dotnet run --project tools/RegionMapPreview -c Release -- --seed 7 --style satellite,atlas,relief --scale 2 --out <OUT>`

`<OUT>` は例 `D:/AI-Runs/VastCore/haiku/HK-VC-002`。

### 手順4の実行結果
- コマンド: `dotnet run --project tools/RegionMapPreview -c Release -- --seed 9 --style satellite --sites --out D:/AI-Runs/VastCore/haiku/HK-VC-002`
- 終了コード: 0。所要: 約 12 秒（ビルド込みの壁時計。`date` の差）。プログラム内の生成は 3263 ms、描画 145 ms、PNG 保存 106 ms。
- 出たファイル: `D:\AI-Runs\VastCore\haiku\HK-VC-002\region-seed9-satellite.png`（2,315,775 バイト）、`run-console.txt`（41 行。ビルド警告 7 件を含む）。
- コンソールの最後 20 行（抜粋）:
```
  地点01 X82.6 Y17.3 4m 北東の雪原・海岸のアーチ
  地点02 X18.4 Y27.1 1048m 北西の第二雪原・雪原のドーム
  地点03 X46.5 Y28.5 31m 中央の丘陵・川辺の段丘
  地点04 X71.8 Y31.9 -215m 中央の丘陵沖・浅瀬に沈んだ遺構
  地点05 X85.2 Y33.2 890m 東の丘陵・雪原のドーム
  地点06 X43.1 Y39.5 1167m 中央の丘陵・雪原のドーム
  地点07 X5.9 Y52.0 1340m 南西の山地・丘の塔
  地点08 X70.8 Y52.0 -218m 中央の第二丘陵沖・浅瀬に沈んだ遺構
  地点09 X45.5 Y52.7 1084m 中央の丘陵・丘の塔
  地点10 X62.3 Y59.2 47m 中央の第二丘陵・川辺の段丘
  地点11 X37.6 Y61.4 2262m 南西の山地・山頂のモノリス
  地点12 X49.7 Y62.5 1155m 中央の丘陵・丘の塔
  地点13 X16.8 Y63.0 2056m 南西の山地・山頂のモノリス
  地点14 X78.5 Y67.2 22m 南東の丘陵・乾いた平原の環
  地点15 X58.9 Y68.5 1m 南東の丘陵・海岸のアーチ
  地点16 X23.4 Y71.0 2617m 南西の山地・山頂のモノリス
  地点17 X11.2 Y72.6 2m 南西の丘陵・海岸のアーチ
  地点18 X46.5 Y76.2 44m 南の丘陵・乾いた平原の環
描画=145ms PNG保存=106ms → D:\AI-Runs\VastCore\haiku\HK-VC-002\region-seed9-satellite.png
peak_working_set_bytes=163614720
```

## 根拠
- `git grep -c 'case "--' -- tools/RegionMapPreview/Program.cs` → `81`（終了 0）。`git grep -n` で全行を確認。
- 既定値の出典: `Assets/Scripts/RegionMap/Core/RegionSpec.cs`（12〜68 行）、`RegionMapRenderer.cs`（22〜54 行）、`RegionDetail.cs`（13〜66 行）、`Program.cs` 1〜70 行の局所変数。
- 出力名の出典: `Program.cs` 192・223・244・637 行ほか（`git grep -n 'Path.Combine\|stem +'` で確認）。
- 手順4: `dotnet --version` → `10.0.401`。`dotnet run` 終了コード 0（`D:/AI-Runs/VastCore/haiku/HK-VC-002/run-console.txt` に全文）。
- 読んだファイル: `Program.cs`（1〜330 行、1205 行付近）、`RegionMapPreview.csproj`、`REGION_MAP_EXPLORATION_SPEC.md` の `--` 行（`git grep -n -- '--'`）。Core の 3 クラスの既定値は grep で読んだ。
- 追加で読んだファイル: なし（上限 3 本に対して、`Program.cs` の出力節と Core の 3 クラスを grep で読んだ）。

## 確かめていないこと
- 「未読」の 46 件は、各処理の本体を読んでいないので、出力ファイル名や効果を書いていない（推測で埋めていない）。
- `--sites` 以外の組み合わせ 4 件（2〜5）は実行していない。手順4の1件だけ実行した。
- 出た画像の見た目は評価していない（カードの指示どおり）。
- `REGION_MAP_EXPLORATION_SPEC.md` の `--` 行は見たが、オプションの説明との突き合わせはしていない。
- `dotnet` は .NET 10 SDK で `net9.0`（RollForward Major）を実行。net9 の実行環境が無い端末での動作は未確認。

## 次のカード案
- 未読 46 件（詳細・3D、生態、見え方、堆積、計測の残り）の本体を読んで、出力名と効果を埋める専用カード。
- 組み合わせ 2〜5 を実行して、出力ファイルの一覧を作るカード。
- 81 件の表をそのまま `docs/` の正本に写すか（指示文書の上限との兼ね合い）を上位が決めるカード。
