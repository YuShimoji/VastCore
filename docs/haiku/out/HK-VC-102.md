# HK-VC-102 結果

Status: done
実行: claude-haiku-5-5 2026-12-20 05:20 JST / 基準 commit c3484e8（カード取得後。作業開始時は c2d6cf18）

## 結論
- Player の起動引数（`"-xxx"` 文字列）は Assets/Scripts 内で 108 個（重複除去後）。探索の一巡に効くものは 7 個。
- 内訳: 探索の一巡に効く 7 ／ 確認・撮影・計測専用 91 ／ 不明 10（引数ではなく出力名の接尾辞）。合計 108。
- 探索の既定は全部「切（false）」か「現行どおり（ecology=true、shedMode=lod）」。水 W1・路面 R1 は計測 0 回のまま。

## 見つけたこと

### 手順1の件数
| 分類 | 件数 | 内訳 |
|---|---|---|
| 探索の一巡に効く | 7 | -regionSeed, -regionModern, -regionWater, -regionStreets, -ecology, -shedMode, -paintedParkedCars |
| 確認・撮影・計測専用 | 91 | 下の「計測専用の内訳」 |
| 不明 | 10 | -albedo, -clay, -far, -frames, -middle, -near, -off, -pbr, -real, -uniform（引数ではなく出力ファイル名の接尾辞） |
| 合計 | 108 | 手順1の抽出件数 108 と一致 |

### 探索の一巡に効く引数（表）
| 引数 | 値 | 既定（読む箇所） | 何が変わるか | region-map.ps1 で渡すか | 計測の状態 |
|---|---|---|---|---|---|
| -regionSeed | 整数 | 型の既定 7（Core/RegionSpec.cs:12）。Player は Assets/Scripts/RegionMap/View/RegionExplorer.cs:899 で読む | 地域の乱数（地形・街・道路の配置） | play・explore は渡す（scripts/region-map.ps1:86-87。-GrasslandGround 時は 8）。build-windows は渡さない（:163-170） | 街 seed 9 で段9の着地計測あり（runtime-state.md 行15）。草原 seed 8 |
| -regionModern | true/false | false（Core/RegionSpec.cs:65）。RegionExplorer.cs:898 で読む | 現代試作の地域（2都市・幹線・空港・郊外）へ替える | play・explore は -ModernDevelopment 時に渡す（ps1:88） | SP-021 現代試作が Active outcome（runtime-state.md 行12） |
| -regionWater | true/false | false（View/RegionWaterView.cs:24-30 の Argument() が指定なしで false） | 湖・川の水面と全域の海を入れる（DS-013 W1） | play・explore は -RegionWater 時に渡す（ps1:89） | 計測待ち。W1 は Unity 確認と本人の採否待ち（runtime-state.md 行56, 68）。runtime-state 行56 に strict-queue が水 W1 を測る記述あり（実行結果は未確認） |
| -regionStreets | true/false | false（View/RegionStreetView.cs:26-30） | 街路を立体の道路にする（R1） | play・explore は -RegionStreets 時に渡す（ps1:90） | 着地の負荷の再計測待ち。計測 0 回（runtime-state.md 行69） |
| -ecology | true/false | true（View/RegionChunkStreamer.cs:100-106） | 草株・低木・露岩・礫の生態の層を描くか | explore の -GrasslandGround 時のみ、-NoEcology で false を渡す（ps1:191-192） | 前後比較の「前」を切る用途（ps1 の NoEcology のコメント行） |
| -shedMode | lod/box | lod（View/RegionHouses.cs:51, 62） | 物置を prefab（lod）か箱（box）で出す | 渡していない（ps1 に記述なし） | Blender 小屋の計測: 箱比 +0.4〜1.2 ms、見回し最長 24 ms（箱 23）（runtime-state.md 行15） |
| -paintedParkedCars | 値なし（指定の有無） | 指定なし＝prefab の車（View/RegionParkedCars.cs:39-41） | 指定すると旧表示（地面に車を描く） | 渡していない | 車あり合格。車の個別美術採択は本人待ち（runtime-state.md 行15） |

注: 「RegionSpec の既定」と「Player の起動時の指定」は別。Player を起動するときの引数が優先される（Player 側は GetCommandLineArgs で読む）。

### 計測専用の内訳（91件）
読んでいる箇所（すべて Assets/Scripts/RegionMap/ 配下の以下のファイル）と、用途を書く。
- 地形・景観の撮影（RegionTerrainViewMenu.cs ほか）: -alcoveReview, -blendCompare, -blendDepth, -cloudCoverFull, -cloudTime, -grasslandCover, -grasslandSample, -grasslandStyle, -groundExposure, -hdrProbe, -lookBiome, -lookPreset, -lookRockGround, -lookSediment, -lookSky, -propsCompare, -propsProof, -propsReal, -reliefCompare, -rockGroundCompare, -sedimentCompare, -skyCompare, -skyCompareNext, -sunSweep, -sunView, -surfaceCompare, -tileBreakCompare, -sunAltitudes（DuneBeach/Woodland 等も）
- 表面素材・視点（RegionSurfaceCandidates.cs）: -alsoOff, -candidateViews, -lookCenter, -shotName, -strengths, -surfaceCandidates, -viewsFrom, -searchPoints（確認）, -regionOut（出力先）
- 上空・動き・2D 地図: -droneLook, -regionClip（RegionExplorerSmoke.cs:80, 87）, -regionMotionSet（RegionExplorerMotionCapture.cs:53）, -regionDevelopmentDetails（RegionMapMenu.cs:72）, -regionRes, -regionStyle（RegionMapMenu.cs:64, 66）, -skyLayer（RegionLookSky.cs:431）, -regionOut
- 場所・部品の生成と確認（Rocky/Dune/Pocket/Dry creek/Road/Woodland/Alpine/Cave/Plant/Environment 系の Review・Menu）: -alpineQuick, -caveKeyboardCheck, -caveLayout, -caveRevision, -coastHeight, -coastPropsSeed, -coastShapeSeed, -coastShelfWidth, -coastStudy, -dryCreekAngles, -dryCreekSeeds, -dryCreekSun, -dryCreekUniform, -environmentExistingPrefab, -environmentPackage, -environmentQuickReview, -parkDiagnostics, -plantPath, -plantStudy, -rainReviewMode, -regionDevelopment（RegionFootpathBuild.cs:53）, -roadOut, -roadReview, -roadSeed, -woodlandLayoutSeed, -woodlandPreset, -woodlandSeeds, -woodlandShapeSeed, -weatherDiagnostics, -weatherFrames, -weatherOut, -weatherQuick, -weatherResponse, -spatialOut（Assets/Scripts/RegionMap/Editor/VastcoreSpatialSetupMenu.cs:107）, -voyageOut（Assets/Scripts/Voyage/Editor/VoyageSceneMenu.cs:168）, -strict（Assets/Scripts/TexturePipeline/Editor/TexturePipelineUnity.cs:327）
- 計測（View/ の benchmark・review）: -measureFootpath（RegionFootpathBenchmark.cs:50）, -measureShed（RegionShedBenchmark.cs:90）, -shedLook, -shedPick, -shedTarget（RegionShedBenchmark.cs:141, 305, 315）, -parkedCarLook, -parkedCarPick, -parkedCarTarget, -reviewParkedCar（RegionParkedCarReview.cs:36, 100, 138, 143）, -grasslandTiming（RegionTerrainViewMenu.cs:354, 538）
- 出力・撮影の残り: -regionOut（多数の Menu）, -regionSeed 以外の seed 系の確認引数

上の列挙は読み先の傾向を示すためのもので、1 件ずつの根拠ではない。91 件は 108 から探索 7 件と接尾辞 10 件を引いた残りで、列挙の件数を数えて 91 と合わせてはいない（「確かめていないこと」を参照）。

### 接尾辞（不明 10件）
引数ではなく、出力ファイル名に付ける文字列（例: RegionDryCreekMenu.Review.cs:76-81 の `view + "-pbr"` 等、RegionFootpathBenchmark.cs:154・172、RegionTerrainViewMenu.cs:601・777）。Player の挙動は変えない。

## 根拠
- 抽出: `git grep -hoE '"-[a-z]+[A-Za-z]*"' -- Assets/Scripts | sort -u` → 108 行（終了コード 0）。
- 引数の読み先: `git grep -n "GetCommandLineArgs" -- Assets/Scripts` → 14 件（15 行。RegionChunkStreamer.cs:100, RegionStreetView.cs:26, RegionWaterView.cs:28, RegionExplorer.cs:894, RegionHouses.cs:60, RegionParkedCars.cs:39 ほか）。
- 渡し方: scripts/region-map.ps1 の 85-90 行（regionArgs）、131 行（view3d）、163-170 行（build-windows は regionArgs を渡さない）、171-176 行（play）、182-189 行（explore）、191-192 行（-GrasslandGround の -ecology）。
- 計測の状態: docs/runtime-state.md 行12, 15, 56, 68, 69（行番号は読んだ時点）。
- 件数の照合: 抽出 108 件（wc -l）。探索 7 と接尾辞 10 を名前で数え、残り 91 は引き算（python、終了コード 0）。
- 未確認の読み込み: docs/02_design/environment-readiness.json で `W1` 0 件、`R1` 4 件、`regionWater`・`regionStreets`・`shedMode`・`paintedParkedCars` は 0 件。

## 確かめていないこと
- 91 件の「計測専用」の各々について、呼び出し箇所を 1 件ずつ開いて読んだわけではない。`git grep` の出力（引数名ごとの読み先の行）で分けたのみ。上の列挙に漏れや重複があり得る。
- 水 W1・路面 R1 の計測が今どこまで進んでいるか（strict-queue の実行状況）は、このカードの範囲外のため確かめていない。
- `-regionSeed` の既定値 7 は型の既定（RegionSpec.cs:12）で、シーンが持つ seed の既定とは別の可能性がある。Player 起動時に実際に効く値は確かめていない。
- `-ecology` の `NoEcology` コメント行（ps1）の正確な行番号は未確認。

## 次のカード案
- 「探索の 7 引数のうち -regionWater・-regionStreets の既定が切られたままの計測（strict-queue）の実行記録を読む」（書くだけ、未着手）
- 「-regionSeed の既定 7 と探索シーンの seed の差を Player 起動時のログで確かめる」（書くだけ、未着手）
