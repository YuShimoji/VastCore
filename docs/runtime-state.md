# VastCore Runtime State

Last Updated: 2026-11-30

## Current Position

| Field | Value |
|---|---|
| Project | VastCore Terrain Engine |
| Branch | `codex/vc-development-readiness-20260711` |
| Integrated baseline | 湖と平野の筋 `9e825c5` と3D砂岩 `a7907cb` を統合。探索画面の拡大 `63e0fc9`、写真の縮尺の細部 `b8795a6`、現代試作 `439a92b`。以前の版は [履歴](archive/REGION_MAP_EXPLORATION_HISTORY.md) |
| Active outcome | SP-021 現代試作。2都市・都市間幹線・空港・郊外を同じ座標で広域と拡大に描く。×4 で地形、×128〜512（1画素3 m未満）で敷地・屋根・屋上設備・樹木・車・車線・影を描く。[道路パッケージ](02_design/ENVIRONMENT_PROPS_CATALOG_SPEC.md#61-平野田園の高速道路と一般幹線)は3プリセットと幹線から敷地への入口を持つ。路肩の短草・礫と舗装際を2 seedで確認（通常生成・接地・負荷）。 |
| Active artifact | `docs/02_design/REGION_MAP_EXPLORATION_SPEC.md` |
| Next mission | 段9 は素材の工程が先（2026-11-29 本人「素材の工程を先にして、写実寄りで進めたいです。」）。工程と現在地は [SP-021 4.2節](02_design/REGION_MAP_EXPLORATION_SPEC.md#42-段9-の工程素材が先)、品質と再開手順は[台帳](02_design/environment-readiness.json)の RES-009・`quality`（`python scripts/build-work-hub.py --summary` の [2]）。方式は本人が推奨を採用（2026-11-29、[比較](<D:/AI-Runs/VastCore/asset-pipeline/method-comparison.md>)）。街路樹2種（jacaranda・自作プラタナス）と方向2の戸建てを近景に置き着地合格（2026-11-30）。残りは PC Player の GPU・中層棟・物置と車。他の本人確認待ちは写真の縮尺の細部（[依頼](USER_REQUEST_LEDGER.md)）、Voyage の手動操作・物理パッド。旧版は [履歴](archive/REGION_MAP_EXPLORATION_HISTORY.md) の「2026-11-29 段9 を素材の工程へ組み替えたとき…」。 |
| Current bottleneck | 段9 は、基準部品（街路樹2種・戸建て）を着地の負荷の範囲で出し、3地点の比較で樹冠は想定図の7〜10割（2026-11-30、[比較](<D:/AI-Runs/VastCore/stage9-base-parts/compare3/index.html>)）。残りは中層棟・物置・車と PC Player の GPU（SP-021 4.2節）。2Dの写真の縮尺の細部は寄ってから絵が出るまで 10〜36 秒、街区・空港・郊外の粗さと他時代・施設への展開が残る（SP-021 8節）。地域の規模と採用解像度、平野の筋を減らすしきい値は未決（SP-021 9節）。巨大構造物は形の画像の道具待ち（`01M821KYJMRRFKP1VY1F6Q1HS2`）。 |
| Change relation | 訂正（2026-11-24、本人「今現在のこのプロジェクトで間違った方向に進みつつあるので訂正してほしいです。」。本人が選んだ訂正は作業対象と進め方の2つ）。同日の差し戻し3件・動きの回答・段6の「保留」と所見「色々ゲーム部分を勝手に決めすぎ」も同じ向き。2026-11-22 の依頼「複数のタスクの軸が考えられるため整理して、そのまま可能なら開発を継続」で開発担当が作った軸 A〜H の順（SP-021 4.1節）は、次の作業の順として使わない |

目的は [SSOT_WORLD](SSOT_WORLD.md) 1節と1.1節。目標アンカー：

- 開発目標：seedから地域一帯の詳細な鳥瞰図を自動で作り、その上にポイントクリック的な宝探しの探索ゲームを載せられる。
- 今回の増分：現代の土地利用を地形に重ね、鳥瞰図で2都市と幹線と空港を見分け、拡大して街区・道路・施設の接続を確かめられる。さらに寄ると、建物・屋根・樹木・車が航空写真の縮尺で見える（探索画面では ×128 以上）。
- 現在のボトルネック：上の表の Current bottleneck。

全体工程（段1〜6）と現在地の表は [SP-021](02_design/REGION_MAP_EXPLORATION_SPEC.md) 4節が持つ。SP-017 / SP-020（Arch・Prefab Stamp・DualGridの経路）は未実施のまま保留で、2026-11-21再開準備時の状態本文は [再開履歴](restart/VC_RESTART_20261101_HISTORY.md) の「2026-11-21 thank版（SP-017再開準備）」へ原文のまま移した。`af36a0e` の当時の確認（EditMode 603/603・PlayMode 9/9、修正版の通常GUI往復は未実施、そのコードは以後変えていない）も同じ節。

## 作業ツリーと端末の現物（2026-11-22 thank観測）

- SP-021で追加したもの：`Assets/Scripts/RegionMap/`（Core・View・Editor、asmdef 2件）、`Assets/Scenes/RegionExplorer.unity`、`Assets/Tests/EditMode/RegionMapTests.cs`、`tools/RegionMapPreview/`、`scripts/region-map.ps1`。`1982fdd` の後に足したのは `Core/RegionDetail.cs`（拡大した地形）・`Core/RegionStructures.cs`（構造物の形の案）・`Core/RegionNames.cs`（呼び名の響き）の3件。変えたのは `Core/` の `RegionData`・`RegionGenerator`・`RegionSite`・`RegionAreas`・`RegionSpec`・`RegionMapRenderer`、テスト、`tools/RegionMapPreview/Program.cs`。
- 砂岩の台地の骨格・転石・固定視点は `48974a3`、表面材質は `ddb06ac`、植生は `0f70616`。通常シーンの崖下のアルコーブは `RegionMesaAlcove` が地層の境目を選び、`RegionAlcoveView` が局所の体積・崩落岩・しみ出しの緑・追加視点を組み込む。軸 G の旧記録は履歴の「2026-11-25 3D化の見え方の第1区切り」。
- DS-011 Props（2026-11-27）：`Core/RegionJson.cs`・`RegionPropCatalog.cs`・`RegionPropPlacement.cs`・`View/RegionPropView.cs`・`RegionPropCatalogTests.cs` で `environment-props-catalog.json`（7ドメイン・38原型・V1〜V7）の P0 代表6種を仮配置（既定 `RegionLookSpec.Props = false`）。実モデルの差し替えは `View/RegionPropAssets.cs`・`Editor/RegionPropAssetDatabase.cs`・`Resources/RegionMap3D/RegionProp.shader`・`RegionPropAssetsTests.cs`（`Assets/Art/Models/<Domain>/<CatalogId>/`、既定 `PropsRealAssets = false`、[DS-011 8節](02_design/ENVIRONMENT_PROPS_CATALOG_SPEC.md)）。Poly Haven 2組は `Assets/Art/Textures/`。地上の割れ岩は再照明LOD。
- 砂岩の通い道は地域探索の左下から seed 8 の地上を開く。W/Sで歩き、Tabで従来の岩棚と新PBR候補を比較し、Escで地図へ戻る。[本編Playerの撮影・描画計測](<D:/AI-Runs/GameProjects/operations/wilderness-variations-20261126/structure/vastcore/urp/index.html#native>)。岩棚の初期表示は従来版。
- 命名・拡大表示・音・2026-11-27再開確認の旧ポインタは [履歴](archive/REGION_MAP_EXPLORATION_HISTORY.md) へ移した（2026-11-30）。
- 未commitのまま保持するもの（前から同じ）：`.serena/project.yml`、`docs/04_reports/LEGACY_UI_MIGRATION_REPORT.md` の差分、untrackedの `Assets/Resources/Stamps/`（旧失敗候補）とそのmeta。どれも上書き・削除しない。PLANNER007 ではほかに Unity・IDE が自動で書いた3件（2026-11-29 確認）：`QualitySettings.asset`（Editor の品質 Mobile→PC と Unity 6000.3 の形式の更新）、`VastCore.slnx`（asmdef の一覧の再生成）、probuilder の `Settings.json`（改行だけ）。
- PLANNER007 の worktree（2026-11-30）：`layered-cave`（洞窟 8 commit）の本体（`CaveMouth/`、`CaveStone.shader`、`RegionCaveInterior`/`Mouth`/`Walk`、`RegionVolume`/`TerrainView`/`PlantView`）をワークツリーへ統合・DS-016 PBR 化・実ダイブ接続済み（worktree 自体は削除せず保持）。`D:\VastCore\jovial-driscoll-5ebe98` は統合済み・変更なし。`D:\VastCore-sky-trial` と `modern-city-block` は統合済みだが未commitの変更あり。どれも削除していない。
- 生成物は ignored の `artifacts/region-map/`（鳥瞰図PNG、探索画面の画像 `explorer-*.png`、下の確認ページ、ラフの元 `rough-20261122-screen/`）と `artifacts/logs/region-map-*.log`。thank端末にだけある。
- UnityバッチはHub必須（`No valid Unity Editor license found`、exit 198）。同じプロジェクトは起動中のEditorが占有する（`another Unity instance is running`）。写し `D:\vcv\VastCore` はAssets・Packages・ProjectSettings・scriptsとLibrary、git管理外。不要時は削除可。割れ岩計測の一時入力は写しのUnity終了後に復元。
- 残しているローカル限定の履歴（`master`、`feature/mcp-verification`、stash 2件）とworktree `.codex-tmp/cloud-codex-20261011/VastCore` は再開準備時のまま。砂岩の照明・雲・探索の独立比較は [mesa-lighting-comparison](https://github.com/YuShimoji/VastCore/tree/mesa-lighting-comparison) の `edb73dce` に保存。

## Current Trust Assessment

- 再開確認（thank、2026-11-30、`0b93a9e9` を取り込み）：状態・LFS 検査と RegionMapPreview Release ビルドは通過。素材検査の残りは Voyage の既存 UI 画像25枚の出所記録（TX002）。Unity 6000.3.6f1 は Package Manager の `path` undefined でコンパイル前に終了（exit 1）。この端末の Unity テストと PC Player 計測は未確認。[既知の症状](restart/VC_RESTART_20261101_HISTORY.md#2026-11-21-thank版sp-017再開準備--状態本文原文)

- [Rural Coastal](02_design/ENVIRONMENT_PACKAGE_CATALOG.md#湿地崖錐畑と畦港の岸壁) はA案の4区画を個別Prefab化。Unity 6000.3.6f1の通常メニューで全区画を完走。日照4条件の撮影とEditorのGPU計測（地上1.63〜10.15ms）は [比較ページ](<D:/AI-Runs/VastCore/environment-packages/RuralCoastal/index.html>)。台帳に想定図との差を記録。Windows Playerと本編配置時の負荷は未計測。
- 段9の [独立環境パッケージ3件](02_design/ENVIRONMENT_PACKAGE_CATALOG.md) は、足元の起伏、地表材、草の群れと礫の接地を改修。Unity 6000.3.6f1 で地上・俯瞰を日照4条件で確認し、通常メニューのPlayを全3件完走。[修正前後の地上画像](<D:/AI-Runs/VastCore/environment-packages/ground-refinement/comparison-round-4.jpg>) と [比較ページ](<D:/AI-Runs/VastCore/work-hub/index.html>) を用意。想定図の受入と本編B・C・Dの配置、PC PlayerのGPUは各区間で確認する。
- Seed 9「高山の渓流」は交差草株・写真測量の岩・岸の平面反射を追加。133 m の歩行と地図復帰を再確認。前版は本人が基準未達と判定し、改修版の景観採否は未判定。[同視点比較](<D:/AI-Runs/VastCore/environment-packages/AlpineRiver/look-refinement/index.html>)
- 2026-11-21〜26 の探索画面・拡大表示・軸E/F/H・命名・3D砂岩初期確認と過去の本人回答ポインタは [履歴](archive/REGION_MAP_EXPLORATION_HISTORY.md) へ原文のまま移した。今も効く選択は SP-021 9節。
- 2026-11-23〜28 の本人回答（サーチ・動き）・DS-011 Props・シームレス移動の検査記録は [履歴](archive/REGION_MAP_EXPLORATION_HISTORY.md) へ原文のまま移した（2026-11-30）。
- 着地の負荷（2026-11-29、seed 8 の草原、Editor）：草のタイルと遠景の継ぎ目をワーカーで作り、着地後の計画を降下中に前倒し。着地後2秒の 33 ms 超 5→0、草が出そろうまで 1.36→0.1〜0.2 秒、着地画面は画素一致。降下の最初の1秒に 33 ms 超が 11〜16 残る（GC と Editor 側）。本人選択の合格線「着地後2秒の最長33 ms以下・草2秒以内」を満たす。計測法は [DS-015 §3.4](02_design/ENVIRONMENT_PRODUCTION_PIPELINE.md)。2026-11-29：草原の地表をチャンク中心1点の判定で付けていたため、湖岸のチャンクとの間に直線の境界が出た（本人報告、seed 9 X59.30 Y68.41）。草原を含むチャンクは草原の地表にし、被覆は頂点の草地度合いで混ぜた。撮影は `-DroneLook 'x,y'`（[前後](<D:/AI-Runs/VastCore/drone-chunk-seam/>)）。3Dのチャンクは2Dの街・道路を描かない。描き方は段9 の組込で決める（2026-11-29 本人）。

## Next Action

次の作業は SP-021 4節の工程表の不足から選ぶ。段9 は4.2節の順（素材→LOD・遠景→実行時の経路→接続→展開）で、部品の品質の天井を確かめる前に接続の巡を重ねない（2026-11-24 の訂正では段1・2・5。2026-11-25 以後の本人の依頼で段7〜10 が加わった）。本人の回答の「次に足したいもの」と表面の軸の受入を、工程表と照合せずに次の作業にしない。SP-017のArch往復検証も自動で次の作業にしない。

- 段9 の街の完成想定図は、本人が方向2（豪州・北米の地方都市）を選び（2026-11-29）、2D 街区を作り直して3視点で出し直した。街区は 201×101 m（NSW の町割り）で、用途（目抜き通り・店・大型店・工場・公園・学校・川沿いの林・住宅）を持つ。中景の建物は 3×3 チャンクで約3倍（三角形 9.5万→30万）。本人が受け入れた（2026-11-29）。[比較](<D:/AI-Runs/VastCore/stage9-town-round4/index.html>)・[参照](<D:/AI-Runs/VastCore/stage9-town-reference/index.html>)
- 開発担当は [台帳の RES-009](02_design/environment-readiness.json) から再開し、街の着地初回の負荷と樹冠の差、PC Player の GPU 計測、残る部品を扱う。遠景の木は写実部品を使って SP-021 4.2節の 9-3 で再評価する。
1. 写真の縮尺の細部は `dotnet run --project tools/RegionMapPreview -c Release -- --seed 9 --development-details --development-size 8,1,0.5 --development-at "110.8:202.5" --out <出力>` で出す（`--development-size` は窓の一辺 km の並び、`--development-at` は追加で切り出す位置 km を `x:y;x:y`）。探索画面で見るには `./scripts/region-map.ps1 -Mode play -ModernDevelopment -Seed 9` で開き、街の上でホイールを回して ×128 以上へ寄る（`-Mode explore` に付けると4か所を撮る）。
   - 現代試作は `./scripts/region-map.ps1 -Mode setup -Seed 9 -ModernDevelopment` または RegionMapPreview の `--seed 9 --development-details` で広域・拡大を出す。Unity は `Vastcore > Region Map > Export Modern Development PNG...` でも広域を書き出せる。開発担当はこの試作を基準に次段の配置と見え方を比較する。
2. 本人（段5）：巨大構造物の形の方向を決める4枚の画像のための、画像生成の道具の用意（記名ノート `01M826EJVYAQ286JCV61M303BM`）。使えたら開発担当が4枚を生成し、方向を選ぶ問いを1つ送る。地形つきの画像と形への起こし方は、方向が決まった後。それまで構造物の形は作らない（プリミティブからの案は不採用。承認済みの計画は [SP-021 履歴](archive/REGION_MAP_EXPLORATION_HISTORY.md)）。
3. 本人の判断（方式の分岐）：地域の規模と解像度（256km・1024² のまま／広げる／細かくする。SP-021 9節）。回答が無い間は今の規模のまま Next Action 1 を進める。
   - 起動元（判断）：平野の筋を減らすしきい値 `RegionSpec.IncisionThreshold`（0／0.05／0.08／0.12、SP-021 8節・9節）。0.05 で seed 9 の都市が別の場所へ移り（Next Action 1 の `--development-at` も変わる）、0.08 以上では都市を置けない。決まるまで既定0。
4. 止めているもの（再開は本人の指示）：動き（軸 E）、音（軸 F）、サーチのゲーム性と遠征の規則（軸 H）、命名の響きと表示、段6。コード・確認ページ・回答の記録は残す。本人が挙げた直す点（波紋が距離に見える、矢印が答えの座標を指す、演出が機能に見える、発見物の分類を開発担当が決めた）は SP-021 4.1節と9節。命名の数えられる生成の欠陥は第3版で直した（2026-11-25、`1c69f16`。数は履歴）。
5. 進め方：問いは、答えで方式が分かれる時だけ送る（[INTERACTION_NOTES](INTERACTION_NOTES.md)、[INVARIANTS](INVARIANTS.md)）。本人が Unity Editor を開いている間は写し `D:\vcv\VastCore` で確かめて1回で戻し、写しの Unity が動いている間は写しの C# を編集しない。
6. 砂岩の3Dはアルコーブ・光と空気・表面の段3まで。晴れは Weather Maker、砂塵は自作。本人の選択は Linear・雲量上限0.8（形を優先）・夕方の雲は今の淡さ（2026-11-27、sky-trial m36）。空・雲・霞の作業は終了。終了後の追加は本人の選択「模様を2Dの風で流す」で、塊が2Dと同じ向き・速さで流れる（一周で戻さない。m43）。thank 端末にも Weather Maker を導入し、PC・Mobile の描画設定を維持した。探索から地上へ地点と雲の時刻を渡せる。個々の雲の輪郭の照合には差が残る。[通常の入口と確認結果](02_design/REGION_TERRAIN_LOOK_SPEC.md#scene-workflow)・[本人の選択](USER_REQUEST_LEDGER.md)。砂岩表面/崖/Props/地表被覆/水DS-013の旧記録は [履歴](archive/REGION_MAP_EXPLORATION_HISTORY.md#2026-11-30-文書の容量のために-runtime-state-から移した行原文のまま) へ移した。
- 草原（2026-11-29）：Blender 5.2 Cycles で 2048px ワイド草カーテン・1024px シームレス遠景毛並み・`nat_grass_tussock` FBX 3変種を再制作し、水平下敷きを廃して交差ワイドカーテン＋地形法線ライティングへ刷新（5巡目）。視錐台 847k→257k〜320k 三角形、1600×900 MSAA4 GPU 差 +0.60〜2.30 ms（`look-mid` +1.81 ms）、sRGB 中央値 [99,96,60]（想定図 [97,97,49]）、着地後最大 8.8 ms・草 0.23 秒、EditMode 28/28 通過。[完成図と実画面（5巡目）](<D:/AI-Runs/VastCore/review-20261127-grassland-multibiome/ground-cover/connected-grass/meadow-rebuild/index.html>)・[前回](<D:/AI-Runs/VastCore/review-20261127-grassland-multibiome/ground-cover/connected-grass/meadow-clumps/index.html>)。残るは本人による実機目視・美術採否。
- 3D空間表現体系（2026-11-30）：[DS-016](02_design/SPATIAL_RENDERING_TECH_SPEC.md) Phase S1・S2 を実装し検証完了（[VastcoreSurfaceTech.hlsl](../Assets/Resources/RegionMap3D/VastcoreSurfaceTech.hlsl)、`RegionTownSolid` 5種NormalGL＋GGX＋窓Interior Mapping＋DBuffer Decal＋雨天濡れ、`EnvironmentPackageGround` 3層Height Blend、`PC_Renderer` DBuffer Decal、Mipmap Streaming 768MB、[晴天/雨天検証画](<D:/AI-Runs/VastCore/spatial-tech-s1-s2/>)）。ジャンル別制作・独立レビューループ6組は [Prompt一覧](<D:/AI-Runs/VastCore/mission-packets/GENRE_PROMPTS_AND_REVIEW_LOOP.md>)。
- 初回精度と知識還流（2026-11-30）：環境・見た目の作業は `env_look_preflight.py round0`（根拠画像付き）で始め、各巡 `compare` の細部・構図の差で判断し、返却前に `baseline` で既存品と並べる。`check-env-package-review.ps1 -RequireSpatialTechGate` が `imageMetrics` v2 と `qualityBaseline` を必須にした（[DS-016 §4.4](02_design/SPATIAL_RENDERING_TECH_SPEC.md)）。想定図は見せたらターンを終えて待ち、初回は30 m の一場面（REPO_LOCAL_RULES）。積乱雲は並べ比べが未判定で検査が止まる。刷新順は RES-010。
- シェーダー総点検・自然環境光統一（2026-11-30）：`RegionAtmosphere.hlsl` / `RegionAtmosphere.cs` に指数高さ積分霞・Mie前方散乱・Sky Dome解析IBL・Jimenez Multi-Bounce AO・Specular AA・Lagarde Specular Occlusion・`RegionIndirectDiffuse`・逆光SSSを整備し、`RegionTerrain`・`RegionWoodland` / `RegionParkFoliage`（Cutout `DepthOnly`/`DepthNormals` 追加）・`RegionPlants`・`RegionGrasslandCover`・`RegionTownSolid`・`RegionProp`・`EnvironmentPackageGround`・`RegionDryCreekGround`・`RegionRoadMargin`・`RegionCoastWater`・`RegionFracturedRockImpostor`・`RegionTreeContactShadow`・`WildernessUrpSurface`/`Tread` を統一。`ClearAfternoon` を ACES＋SplitToning 化し `PC_Renderer` SSAO を調整。`D:\vcv\VastCore` でコンパイル通過・撮影ログのシェーダー警告/エラー0件・2巡比較済み（[前後比較](<D:/AI-Runs/VastCore/shader-audit-20261130/index.html>)）。EditMode 753/755（失敗2件は街路樹旧テスト・Voyage UI テクスチャ台帳で変更範囲外）。
- 既存失敗の修正（2026-11-30、`fcff13e` 起点）：`RegionCoastWater.shader` に `RegionShadows.hlsl` の include を足しシェーダエラー解消、EditMode `ModernDevelopment_NearChunk…`（近景の木が写実プレハブ化されメッシュ数を数えられない前提ずれ）と PlayMode `ExplorerButtons_…`（ボタン名に ` [F]`/` [R]`、降下地点の地形準備待ちが無かった）をテスト側で修正、`RegionMotion.Advance` は破棄済みの対象の動きを捨てる（「別の地域」で MissingReference）、`StampExporterPersistenceTests` は空フォルダ `Resources/Stamps` を後片付け。EditMode 758/759（失敗は TX002 のみ）・PlayMode 14/14。LFS 実体が未展開の worktree では TMP Settings がポインタのままで PlayMode が落ちるため `git lfs pull` が要る。
- 積乱雲・体積雲・ワールドHDR連携（2026-11-30）：`Packages/com.vastcore.weather/` に `WeatherCloudNoise.compute`（128³ Perlin-Worley＋32³ Curl/Worley）、単一統合 `CumulonimbusSuper`（84-step・8段光線マーチ・HDR散乱・対流シア）、`SampleSky` Rayleigh+Mie HDR、`SampleSurface` `_WeatherCloudShadow` 落影＋FBM山稜＋Fresnel海波、URP `ACES` Tonemapping＋SplitToning＋Bloom を連携（[DS-016 §10](02_design/CLIMATE_VISUAL_INTEGRATION_SPEC.md#10-積乱雲と体積雲の立体化極限陰影hdrワールド照明連携2026-11-30)）。Round 4 後に空気感・海面深み・雨柱を再調律（太陽斜光 18°/`#FFD8A4`・スレート空 `#284D6E`・海面暗色 `#0B1620`＋波法線強化・遠景島平滑低背化・`Volume.shader` 2Dハッシュ化＋上層ストリーク＋縦筋RainCurtain）し、`CumulonimbusAcrossSea` 1600×900（27.92 ms）および `BeyondRidge`/`StreetThunderstorm`/`MountainValleyFog` の非回帰を確認（`ExitCode=0`）。[比較ページ](<D:/AI-Runs/VastCore/cumulonimbus-realism/index.html>)・[更新画](<D:/AI-Runs/VastCore/cumulonimbus-realism/round5-final/CumulonimbusAcrossSea-weather.png>)。
- [Voyage SP-022](02_design/VOYAGE_SPEC.md) とゲームプレイ総点検（2026-11-30）：
  - 音・機体・屋内・会話：①環境音（機関音3重鳴り解消・5点バイオーム/昼夜/AGL風/洞窟残響/移動音連動）、②SE（実`.ogg`橋渡し、`Pick()`偏り・クールダウン・カスタム減衰・`forceToMono`）、③飛空艇（ロフト気嚢・NACA尾翼・カテナリー索・ナセル＋CNT PBR）、④屋内（部屋別Flush・陰影5灯・ReflectionProbe 4基・動的室内光・ラグコライダ・建具トリム）、⑤会話・UI（NonAlloc視線・対話カメラ・ロボ回避・JSONキャッシュ・UIプーリング・`cook`分岐）。
  - 探索・洞窟・移動：⑥移動・探索（3レイ壁滑り/コヨーテ/しゃがみ/バギー安定・衝突音/手動ドローン・240mスキャン/建物コライダ）、⑦洞窟（`layered-cave`統合＋物体空間PBR＋Near崖口・実ダイブ進入）、⑧2D地図（`RegionDungeons`表示）、⑨ファストトラベル統一（`FastTravelRegistry`・発見カード・永続化）。`RegionMapPreview` 0エラー、`D:\vcv-gp\VastCore` コンパイル通、EditMode 751/759（新規4/4・関連27/27全通、失敗8件は既存/非グラフィック固有。`CaveMouth` TXエラー0）。未確認：`Voyage.unity`再保存、実機目視/試聴。

## External Pulse And Remote Resume

[#48 Project Pulse](https://github.com/YuShimoji/VastCore/issues/48) は `.github/workflows/project-pulse.yml` による本ファイルの外部投影。`PROJECT_PULSE_BRANCH` はこのreadiness branch。Draft [PR #49](https://github.com/YuShimoji/VastCore/pull/49) は祖先 `f145df6` のworkflow変更。GitHubのdefault branchは歴史的な `master` のまま。

既存checkoutで再開するときは、readiness branchを明示する。Unity は `6000.3.6f1`。Git LFS の取得を省略した環境では `git lfs pull` でモデルとテクスチャを取得してから開く。

```powershell
git fetch origin --prune
git switch codex/vc-development-readiness-20260711
git pull --ff-only
.\scripts\check-project-state.ps1 -ExpectedBranch codex/vc-development-readiness-20260711
```

追跡branchが無い場合は、switchの代わりに `git switch --track origin/codex/vc-development-readiness-20260711` を使う。その後 `AGENTS.md`、`docs/REPO_LOCAL_RULES.md`、本ファイルを読む。`D:/AI-Runs/` の比較資料は端末ごとの出力。Weather Maker を使う確認には購入済みパッケージを各端末に導入する。
