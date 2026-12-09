# VastCore Runtime State

Last Updated: 2026-12-08

## Current Position

| Field | Value |
|---|---|
| Project | VastCore Terrain Engine |
| Branch | `codex/vc-development-readiness-20260711` |
| Integrated baseline | 湖と平野の筋 `9e825c5` と3D砂岩 `a7907cb` を統合。探索画面の拡大 `63e0fc9`、写真の縮尺の細部 `b8795a6`、現代試作 `439a92b`。以前の版は [履歴](archive/REGION_MAP_EXPLORATION_HISTORY.md) |
| Active outcome | SP-021 現代試作。2都市・都市間幹線・空港・郊外を同じ座標で広域と拡大に描く。×4 で地形、×128〜512（1画素3 m未満）で敷地・屋根・屋上設備・樹木・車・車線・影を描く。[道路パッケージ](02_design/ENVIRONMENT_PROPS_CATALOG_SPEC.md#61-平野田園の高速道路と一般幹線)は3プリセットと幹線から敷地への入口を持つ。路肩の短草・礫と舗装際を2 seedで確認（通常生成・接地・負荷）。 |
| Active artifact | `docs/02_design/REGION_MAP_EXPLORATION_SPEC.md` |
| Next mission | 段9は素材が先（2026-11-29 本人「素材の工程を先にして、写実寄りで進めたいです。」）。工程は [SP-021 4.2節](02_design/REGION_MAP_EXPLORATION_SPEC.md#42-段9-の工程素材が先)、品質・再開は[台帳](02_design/environment-readiness.json)の RES-009・`quality`（`python scripts/build-work-hub.py --summary` の [2]）。本人が推奨方式を採用（2026-11-29、[比較](<D:/AI-Runs/VastCore/asset-pipeline/method-comparison.md>)）。近景の街路樹2種（jacaranda・自作プラタナス）と方向2の戸建て（2026-11-30）、2〜8階の中層棟・物置（2026-12-01）は着地確認済み。近景の駐車車両を追加し、個別美術は本人確認待ち。段9-3は通常ダイブ実測待ち。本人確認待ちは写真の縮尺の細部（[依頼](USER_REQUEST_LEDGER.md)）、Voyageの手動操作・物理パッド。旧版は [履歴](archive/REGION_MAP_EXPLORATION_HISTORY.md) の「2026-11-29 段9 を素材の工程へ組み替えたとき…」。 |
| Current bottleneck | 段9 は、基準部品（街路樹2種・戸建て）を着地の負荷の範囲で出し、3地点の比較で樹冠は想定図の7〜10割（2026-11-30、[比較](<D:/AI-Runs/VastCore/stage9-base-parts/compare3/index.html>)）。2〜8階の中層棟も近景に立つ（2026-12-01、[比較](<D:/AI-Runs/VastCore/stage9-midrise/index.html>)、見た目は本人受入、9〜10階の板は箱のまま）。物置は Blender の小屋（Player で箱比 +0.4〜1.2 ms・見回しの最長 24 ms（箱 23）、[比較](<D:/AI-Runs/VastCore/cabin-pilot/index.html>)）。駐車車両は CC0 の5ドア車を車室・車寄せに配置。PC Playerの街（seed 9、着地後2秒の最大15.4〜20.9 ms・草0.847〜1.238秒、3回）で合格。中心街の駐車場通路も2回合格。車室直上に着地した参考試験は37.0 ms。個別美術は本人確認待ち（[比較](<D:/AI-Runs/VastCore/stage9-car/index.html>)）。2Dの写真の縮尺の細部は寄ってから絵が出るまで 10〜36 秒、街区・空港・郊外の粗さと他時代・施設への展開が残る（SP-021 8節）。地域の規模と採用解像度、平野の筋を減らすしきい値は未決（SP-021 9節）。巨大構造物は形の画像の道具待ち（`01M821KYJMRRFKP1VY1F6Q1HS2`）。 |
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
- PLANNER007の2026-12-01 worktree回収・thank生成物の記録は [履歴](archive/REGION_MAP_EXPLORATION_HISTORY.md#2026-12-08-文書の容量のために正本から移した行原文のまま) へ移動。
- UnityバッチはHub必須（`No valid Unity Editor license found`、exit 198）。同じプロジェクトは起動中のEditorが占有する（`another Unity instance is running`）。写し `D:\vcv\VastCore` はAssets・Packages・ProjectSettings・scriptsとLibrary、git管理外。不要時は削除可。割れ岩計測の一時入力は写しのUnity終了後に復元。
- 残しているローカル限定の履歴（`master`、`feature/mcp-verification`、stash 2件）とworktree `.codex-tmp/cloud-codex-20261011/VastCore` は再開準備時のまま。砂岩の照明・雲・探索の独立比較は [mesa-lighting-comparison](https://github.com/YuShimoji/VastCore/tree/mesa-lighting-comparison) の `edb73dce` に保存。

## Current Trust Assessment

- 再開確認（PLANNER007、2026-12-08、Loop1〜5反映）：`check-assemblies.py`（error 0・warning 0）、`check-textures.ps1`（error 0・warning 45、TX003/Voyage UI重複解消）、`check-compile.ps1` PASS、EditMode `RegionEcologyScatter` 10/10・`RegionMapTests` 39/39 PASS。`RegionMapPreview` 2D細部はSHA-256一致のまま17.2s→16.0s短縮。段9-3 GPU計測は他Unity稼働中のため未実施。
- 再開確認（thank、2026-11-30、`0b93a9e9` を取り込み）：状態・LFS 検査と RegionMapPreview Release ビルドは通過。素材検査の残りは Voyage の既存 UI 画像25枚の出所記録（TX002）。Unity 6000.3.6f1 は Package Manager の `path` undefined でコンパイル前に終了（exit 1）。この端末の Unity テストと PC Player 計測は未確認。[既知の症状](restart/VC_RESTART_20261101_HISTORY.md#2026-11-21-thank版sp-017再開準備--状態本文原文)

- [Rural Coastal](02_design/ENVIRONMENT_PACKAGE_CATALOG.md#湿地崖錐畑と畦港の岸壁) はA案の4区画を個別Prefab化。Unity 6000.3.6f1の通常メニューで全区画を完走。日照4条件の撮影とEditorのGPU計測（地上1.63〜10.15ms）は [比較ページ](<D:/AI-Runs/VastCore/environment-packages/RuralCoastal/index.html>)。台帳に想定図との差を記録。Windows Playerと本編配置時の負荷は未計測。
- 段9の [独立環境パッケージ10件](02_design/ENVIRONMENT_PACKAGE_CATALOG.md)（都市3件 101 FBX を含む）は共通 `Package Browser` で開き、`layout.json` の `decals`・`grassScatter`・3層 Height Blend を反映（2026-12-01、`de18ad0`/`254d4b4`、C#追加なし）。Track A 第1バッチ（`7f1a1b7`、CC0岩7種＋デカール10種）と `env_asset_kit_preflight.py`・`env_package_code_audit.py` を導入。[撮影](<D:/AI-Runs/VastCore/environment-rig-20261201/all>)・[Work Hub（環境4系統の現在地・履歴・成果物）](<D:/AI-Runs/VastCore/work-hub/index.html>)。
  2026-12-01：`RegionSky.shader` の16刻みとジッター、草の `accent` と `tint #A8D699`、`UrbanMainStreet` の `grassScatter` で横縞・白い穂・単色芝を修正。[after3](<D:/AI-Runs/VastCore/environment-rig-20261201/after3>)の `RoadDrainage`・`UrbanMainStreet` の `ground-38` はコード監査 ERROR 0。同時点で他8件の再撮影・想定図受入・PC Player GPU は未実施。
- 環境制作体制の回収・3トラック刷新（2026-12-01）：旧ワンオフ C# 試作（`AlpineRiverVignette`・`SeaCliffCove` 計24パス）を [salvage-20261201](<D:/AI-Runs/VastCore/salvage-20261201/>) へ完全退避して隔離し、共有 `_CLUSTER_LIGHT_LOOP` 修正と `RegionAlpineRiver`（Seed 9 渓流）は保持（旧2行の原文は [履歴](archive/REGION_MAP_EXPLORATION_HISTORY.md#2026-12-01-文書の容量とワンオフ試作回収のために-runtime-state-から移した行原文のまま)）。以降は [DS-015 §6](02_design/ENVIRONMENT_PRODUCTION_PIPELINE.md#6-3トラック分離データ駆動パイプライン規約2026-12-01-刷新) と [再キックスタート手順書](<D:/AI-Runs/VastCore/kickstart-overhaul-20261130/README-KICKSTART-PLAYBOOK.md>) に従う。
- AlpineRiverReach：Track C-2（`54257faa`）は Track A-3（`654a405`、角岩・節理崖）と B-3（`6545173`、斜面 Triplanar・Detail Normal）を反映。被覆近79.5%・中65.6%、detailGap 0.206。草の十字と近景の暗さを直した共有改修は TD-032。共有 B-4 の宣言値は [CATALOG](02_design/ENVIRONMENT_PACKAGE_CATALOG.md)。Claude既定モデルは `.claude/settings.json` の `sonnet`。
  Track C-3（2026-12-02）は明灰色花崗岩3種・成木/中木/群落5種、崖の接続岩、太陽方位45°・対岸反射・草縁を反映。2巡・C#/Shader変更0、太陽高度4条件と48.92 m歩行、detailGap 0.178。積雲の輪郭、草縁の板の筋、斜面の林に差が残り `escalated_boundary`。[最終比較](<D:/AI-Runs/VastCore/environment-packages/AlpineRiverReach/index.html>)を独立検収へ。PC Player GPUは未計測（RES-011）。
- 2026-11-21〜28 の探索画面・拡大表示・軸E/F/H・命名・3D砂岩初期確認・本人回答（サーチ・動き）・DS-011 Props・シームレス移動の検査記録と草原の再制作（2026-11-29）は [履歴](archive/REGION_MAP_EXPLORATION_HISTORY.md) へ原文のまま移した（2026-11-30）。今も効く選択は SP-021 9節。
- 着地の負荷（2026-11-29、seed 8 の草原、Editor）：草のタイルと遠景の継ぎ目をワーカーで作り、着地後の計画を降下中に前倒し。着地後2秒の 33 ms 超 5→0、草が出そろうまで 1.36→0.1〜0.2 秒、着地画面は画素一致。降下の最初の1秒に 33 ms 超が 11〜16 残る（GC と Editor 側）。本人選択の合格線「着地後2秒の最長33 ms以下・草2秒以内」を満たす。計測法は [DS-015 §3.4](02_design/ENVIRONMENT_PRODUCTION_PIPELINE.md)。2026-11-29：草原の地表をチャンク中心1点の判定で付けていたため、湖岸のチャンクとの間に直線の境界が出た（本人報告、seed 9 X59.30 Y68.41）。草原を含むチャンクは草原の地表にし、被覆は頂点の草地度合いで混ぜた。撮影は `-DroneLook 'x,y'`（[前後](<D:/AI-Runs/VastCore/drone-chunk-seam/>)）。3Dのチャンクの街・道路は、`72d5fddf` 以後は2Dの地図を地形の色に焼いて描く（2026-11-29 本人「描き方は段9 の組込で決める」）。

## Next Action

次の作業は SP-021 4節の工程表の不足から選ぶ。段9 は4.2節の順（素材→LOD・遠景→実行時の経路→接続→展開）で、部品の品質の天井を確かめる前に接続の巡を重ねない（2026-11-24 の訂正では段1・2・5。2026-11-25 以後の本人の依頼で段7〜10 が加わった）。本人の回答の「次に足したいもの」と表面の軸の受入を、工程表と照合せずに次の作業にしない。SP-017のArch往復検証も自動で次の作業にしない。

- 段9 の街の完成想定図は、本人が方向2（豪州・北米の地方都市）を選び（2026-11-29）、2D 街区を作り直して3視点で出し直した。街区は 201×101 m（NSW の町割り）で、用途（目抜き通り・店・大型店・工場・公園・学校・川沿いの林・住宅）を持つ。中景の建物は 3×3 チャンクで約3倍（三角形 9.5万→30万）。本人が受け入れた（2026-11-29）。[比較](<D:/AI-Runs/VastCore/stage9-town-round4/index.html>)・[参照](<D:/AI-Runs/VastCore/stage9-town-reference/index.html>)
- 段9 の街路 prop（2026-12-09、本人「より厳しく評価して開発案を呈示してください」）：評価の根本原因は「置く仕組み無し・表面の層無し・形の作り方・具体性と変種の軸無し・並べ方の規則無し」。地上目線の想定（P0、[参照板](<D:/AI-Runs/VastCore/stage9-street-props-p0/index.html>)）で本人が方向3 混成（中心街＝豪州ゴールバーン型、幹線沿い＝北米ボーズマン型）を選んだ。素材は自作で、CC0 モデルは形の参考だけ（本人「CC0はあくまで形状を参考に、自分のモデルに落とし込むような利用をしたいです。」）。P1 共通の表面（2K アトラス8帯・デカール12種）と P2 prop 14種（LOD0/1/2・劣化2段）は `138bba33`（[比較](<D:/AI-Runs/VastCore/stage9-street-props-p1p2/index.html>)）。木の電柱 287・車 235〜273 px/m は下限 384 未満。P3 の Core は `beb09303`：置き方の規則 `Resources/RegionMap3D/StreetProps/street-props.json`（種類を足すのは JSON と prefab だけ）から歩道上の位置を出す。seed 9 の目抜き通りの周り 5×5 チャンクで 2667 個、1 チャンク最大 187、車道上 0、白鳥首の街灯は片側 100 m に 3.4 本、`Collect` の時間は変わらない。View（`RegionTownProps.cs`、`-regionStreetProps` で有効）・`RegionChunkView` の結線・prefab と材質を作る Editor は Unity 枠待ちのパッチ（[p3-view-editor.patch](<D:/AI-Runs/VastCore/stage9-street-props-p3/p3-view-editor.patch>)、地表の stage2-shore.patch と同時に当たる）。枠で当てて prefab を作り、向き・接地・見え方・着地 33 ms を確かめる。その後 P4 並べ方（駐車場の車止め・店の看板・車4車種）→P5 店先の具体性。
- 生態の層（2026-12-08）：草タイル接続（`d579f12a`）・多バイオーム（`7112ba12`）・B-2 デカール（`af9f6491`）完了。草の段1（12-09、本人「夏の混生草原」）は風・中景の塊・色・上空の間引き・遠景の細板（`b2a7d284`、[比較](<D:/AI-Runs/VastCore/grass-quality/index.html>)）。近景の多様さは板で3回失敗し段2（本物の葉）待ち。残りは木の層の素材、レジストリ再焼き込み、`UrbanMainStreet` 再撮影、HeightBlend3。
- 地表の第1段（2026-12-09、本人「第1段に着手」）：本編の `RegionBiomeSurface.hlsl` の草・土・岩の線形混合を、共通の `VastcoreHeightBlend3` による高さ混合に替え、境界の揺らぎ・崖の根元の岩屑・凹地の湿り・継ぎ目の陰を足した（`RegionTerrain.shader` と合わせて2ファイル、未commit）。Unity でのコンパイルと撮影は交通整理の視覚確認枠待ち（本人がアプリから申込、2026-12-09 01:46 の返答は待ち列の8番手。明示の貸出を受けてから撮影する）。再開手順・写し・合格線は [README](<D:/AI-Runs/VastCore/ground-blend-stage1/README.md>)。水際の濡れの帯は Core の `RegionShoreBand`（`8a6d00ed`、チャンクの湖・川の水位から頂点ごとの濡れ）を commit し、`RegionChunkView.cs` の UV3 とシェーダーへの接続は共有ファイルのため `stage2-shore.patch` で枠の中で当てる。
- 段9-3は遠景LODの通常ダイブ検証。12月7日、Playerと計測DLLのSHA-256一致、厳密GPU枠未割当、実測0回。既存担当が枠割当と他プロセスGPU負荷1%以下を確認後、seed 9の2地点で着地33 ms・草2秒以内とLOD切替を確認。厳密計測順は段9-3→車室直上→段9-5。[再開手順](<D:/AI-Runs/VastCore/stage9-tree-lod/resume.md>)
1. 写真の縮尺の細部は `dotnet run --project tools/RegionMapPreview -c Release -- --seed 9 --development-details --development-size 8,1,0.5 --development-at "110.8:202.5" --out <出力>` で出す（`--development-size` は窓の一辺 km の並び、`--development-at` は追加で切り出す位置 km を `x:y;x:y`）。探索画面で見るには `./scripts/region-map.ps1 -Mode play -ModernDevelopment -Seed 9` で開き、街の上でホイールを回して ×128 以上へ寄る（`-Mode explore` に付けると4か所を撮る）。
   - 現代試作は `./scripts/region-map.ps1 -Mode setup -Seed 9 -ModernDevelopment` または RegionMapPreview の `--seed 9 --development-details` で広域・拡大を出す。Unity は `Vastcore > Region Map > Export Modern Development PNG...` でも広域を書き出せる。開発担当はこの試作を基準に次段の配置と見え方を比較する。
2. 本人（段5）：巨大構造物の形の方向を決める4枚の画像のための、画像生成の道具の用意（記名ノート `01M826EJVYAQ286JCV61M303BM`）。使えたら開発担当が4枚を生成し、方向を選ぶ問いを1つ送る。地形つきの画像と形への起こし方は、方向が決まった後。それまで構造物の形は作らない（プリミティブからの案は不採用。承認済みの計画は [SP-021 履歴](archive/REGION_MAP_EXPLORATION_HISTORY.md)）。
3. 本人の判断（方式の分岐）：地域の規模と解像度（256km・1024² のまま／広げる／細かくする。SP-021 9節）。回答が無い間は今の規模のまま Next Action 1 を進める。
   - 起動元（判断）：平野の筋を減らすしきい値 `RegionSpec.IncisionThreshold`（0／0.05／0.08／0.12、SP-021 8節・9節）。0.05 で seed 9 の都市が別の場所へ移り（Next Action 1 の `--development-at` も変わる）、0.08 以上では都市を置けない。決まるまで既定0。
4. 止めているもの（再開は本人の指示）：動き（軸 E）、音（軸 F）、サーチのゲーム性と遠征の規則（軸 H）、命名の響きと表示、段6。コード・確認ページ・回答の記録は残す。本人が挙げた直す点（波紋が距離に見える、矢印が答えの座標を指す、演出が機能に見える、発見物の分類を開発担当が決めた）は SP-021 4.1節と9節。命名の数えられる生成の欠陥は第3版で直した（2026-11-25、`1c69f16`。数は履歴）。
5. 進め方：問いは、答えで方式が分かれる時だけ送る（[INTERACTION_NOTES](INTERACTION_NOTES.md)、[INVARIANTS](INVARIANTS.md)）。本人が Unity Editor を開いている間は写し `D:\vcv\VastCore` で確かめて1回で戻し、写しの Unity が動いている間は写しの C# を編集しない。
6. 砂岩の3Dはアルコーブ・光と空気・表面の段3まで。晴れは Weather Maker、砂塵は自作。本人の選択は Linear・雲量上限0.8（形を優先）・夕方の雲は今の淡さ（2026-11-27、sky-trial m36）。空・雲・霞の作業は終了。終了後の追加は本人の選択「模様を2Dの風で流す」で、塊が2Dと同じ向き・速さで流れる（一周で戻さない。m43）。thank 端末にも Weather Maker を導入し、PC・Mobile の描画設定を維持した。探索から地上へ地点と雲の時刻を渡せる。個々の雲の輪郭の照合には差が残る。[通常の入口と確認結果](02_design/REGION_TERRAIN_LOOK_SPEC.md#scene-workflow)・[本人の選択](USER_REQUEST_LEDGER.md)。砂岩表面/崖/Props/地表被覆/水DS-013の旧記録は [履歴](archive/REGION_MAP_EXPLORATION_HISTORY.md#2026-11-30-文書の容量のために-runtime-state-から移した行原文のまま) へ移した。
- 3D空間表現・シェーダー統一・積乱雲HDR（2026-11-30）および初回精度・機械監査ゲート（2026-11-30〜12-01）の記録は [履歴](archive/REGION_MAP_EXPLORATION_HISTORY.md#2026-12-08-文書の容量のために正本から移した行原文のまま) へ移動。
- [Voyage SP-022](02_design/VOYAGE_SPEC.md) とゲームプレイ総点検（2026-11-30）：
  - 音・機体・屋内・会話：①環境音（機関音3重鳴り解消・5点バイオーム/昼夜/AGL風/洞窟残響/移動音連動）、②SE（実`.ogg`橋渡し、`Pick()`偏り・クールダウン・カスタム減衰・`forceToMono`）、③飛空艇（ロフト気嚢・NACA尾翼・カテナリー索・ナセル＋CNT PBR）、④屋内（部屋別Flush・陰影5灯・ReflectionProbe 4基・動的室内光・ラグコライダ・建具トリム）、⑤会話・UI（NonAlloc視線・対話カメラ・ロボ回避・JSONキャッシュ・UIプーリング・`cook`分岐、`Packages/com.yushimoji.narrativegen`＋`VoyageNarrativeSession`で`ScreenFrameBuilder`直結、2026-12-01 `D:\vcv\VastCore` Unity 6000.3.6f1 EditMode `VoyageNarrativeTests` 5/5 PASS）。
  - 探索・洞窟・移動：⑥移動・探索（3レイ壁滑り/コヨーテ/しゃがみ/バギー安定・衝突音/手動ドローン・240mスキャン/建物コライダ）、⑦洞窟（`layered-cave`統合＋物体空間PBR＋Near崖口・実ダイブ進入）、⑧2D地図（`RegionDungeons`表示）、⑨ファストトラベル統一（`FastTravelRegistry`・発見カード・永続化）。`RegionMapPreview` 0エラー、`D:\vcv-gp\VastCore` コンパイル通、EditMode 751/759（新規4/4・関連27/27全通、失敗8件は既存/非グラフィック固有。`CaveMouth` TXエラー0）。未確認：`Voyage.unity`再保存、実機目視/試聴。

- 水（2026-12-09 本人選択 W1）：厳格評価で、地域探索の3Dに海・湖・川の水面が無いこと（色分けのみ）を最重大とした。W1 は湖・川の水面をチャンクごとに作り、海をカメラ追従の同心リングで水平線まで覆う。合格線と評価は [DS-013 末尾](02_design/COASTAL_WATER_SPEC.md#2026-12-09-厳格評価とw1本流へ水を通す)。Hydrology Mission 03・04 と海岸 M05 は本人の美術採否待ちのまま。
- 都市の路面（2026-12-09 本人承認 R1）：街路を立体の道路にする R1 を実装した（`-regionStreets true`、既定は切）。評価・実装・残りは [DS-011 6.2節](02_design/ENVIRONMENT_PROPS_CATALOG_SPEC.md#62-都市の路面の厳格評価と-r12026-12-09)。残りは、空いた機械での着地の負荷の再計測（その後に既定を入れる）。
- 崖（2026-12-09 本人承認 案1）：メサを作り直した（柱状図の3層・段々・帽子の厚さ 86/66/48 m・黒い筋・転石の質感・天井の渦の解消、RegionMapTests 39/39、負荷 場面+5%・CPU+16%で合格）。追加（Unity 未確認）：縦線＝法線の中心差分→急な面は5×5で向き、崩落跡と真下の岩の山。次：交通整理の視覚確認枠で seed 8・9 撮影比較。[SP-021 5.5節](02_design/REGION_TERRAIN_LOOK_SPEC.md#55-2026-12-09-崖の厳格評価と案1)。
- 2D鳥瞰図（2026-12-09 本人承認 案A）：厳格評価で、中域（×4〜×64）と街の外を最重大とした（250 m の格子の透け・自然地に木と被覆の区画が0・広域で都市が見分けられない・幹線の行き止まり）。案A は中域の土地被覆層。本人が想定図を受入（「この想定で実装」）、`54b6af10` で実装（林分・伐採地・露岩・崖錐・湿地・河原・樹冠と影・滑らかな起伏と川、探索画面の広域と拡大窓だけ。3D の地面は不変）。窓の作成＋描画は現行比 1.12 倍（5回の中央値）。並べ比べ（評価ページ8節）：格子の段は ×10 で消え、林の地域で被覆6種以上、中域の再採点は2→4前後（6以上は未達）。次の不足：拡大窓の地形の川の溝が折れ線のままで線とずれ灰色の帯に見える、乾いた地域の被覆2〜3種、湖岸の段は未確認。Unity の EditMode は交通整理の枠の割当待ち。都市の見分け・幹線の行き止まりは案B（未承認）。評価・合格線は [SP-021 4.3節](02_design/REGION_MAP_EXPLORATION_SPEC.md#43-2026-12-09-2d鳥瞰図の厳格評価と案a)。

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
