# 環境パッケージと Props の制作一覧

SP-021 段9の地上景観用。完成想定図と将来の本編接続は [SP-021](REGION_MAP_EXPLORATION_SPEC.md#4-全体工程)、単独サンプル・本編・部品の現況は [制作台帳](environment-readiness.json)、原型IDと実装規格は [DS-011](ENVIRONMENT_PROPS_CATALOG_SPEC.md)、制作と検証は [DS-015](ENVIRONMENT_PRODUCTION_PIPELINE.md) に従う。この一覧の未着手項目は制作候補。

## 環境 → 場所の構成 → Props の役割

最初に歩行時に見分けたい場所を分け、各場所を「地形・表面」「連続する地被」「高さや物量を作る群れ」「近づいて見る個体」に分解する。`NAT` 等は共有部品の分類。礫・倒木・資材容器の原型は各環境から参照できる。

| 大分類 | 場所の構成 | 構成要素と Props | 制作状態 |
|---|---|---|---|
| 起伏・乾いた地表 | 砂岩の台地・岩棚・崖下 | 層の端・崖錐・乾いた流路 → 割れ板岩、粗い転石、砕片の裾、砂だまり、乾いた根 | 砂岩の地形と実Props、および `RuralCoastal/CliffTalus` の独立Prefab |
| 起伏・乾いた地表 | 草原・平野・踏み分け道 | 短草面・高い穂の群れ・裸土 → 草株、低木、転石、芝の欠け、道際の礫 | 草原と路肩の部品あり。被覆・本編の状態は制作台帳 |
| 起伏・乾いた地表 | 岩穴・洞窟 | 入口の段・岩棚・崩落床・湿った窪み → 崩落岩、広がる細片、生成層、滴下跡、鍾乳・石筍 | 洞窟の独立ブランチあり。形と接続は既存任務 |
| 水辺と水位の境 | **川の礫州と岸** | 流れの縁・低い裸礫・一段高い堆積面 → 濡れた丸礫の筋、乾いた礫群、砂の裾、根や漂着枝、岸の草 | 今回 `RiverGravelBar`。涸れ沢とは別に水のある代表区画 |
| 水辺と水位の境 | 高山の渓流 | 残雪の稜線、針葉樹の谷、岩盤に絞られる早瀬、河床が透ける淵、礫と草の小径 | `AlpineRiver`。Seed 9 の山間の河道に置いた景観サンプル |
| 水辺と水位の境 | 海食崖の入り江 | 層理の石灰岩の崖と洞窟、海食柱とアーチ、岩棚が透ける浅瀬、黒い丸礫の浜、崖上の草地と小径 | `SeaCliffCove`。Seed 9 の海岸に置いた景観サンプル。岩と水は既存品と同等、地表（草の房の繰り返し）・中景・空が基準未達（RES-012） |
| 水辺と水位の境 | 湖畔の浅瀬 | 波の小さい入江・裸の砂礫・沈んだ縁石 → 浸水礫、岸の木片、濡れた段差、疎らな抽水草 | DS-013の水面を再利用できる候補 |
| 水辺と水位の境 | 泥の軟岸・湿地 | 開水面・浅い泥棚・ヨシの群れ → 泥の小さな縁、枯れ茎、浮葉、葉の間の空隙 | `RuralCoastal/Wetland` の独立Prefab |
| 水辺と水位の境 | 砂浜・砂丘 | 波打ち際・漂着線・浜草帯・砂丘の風下 → 流木、海草の漂着、砂溜まり、先駆草 | 砂浜・砂丘の単独サンプルあり。漂着線の小物を候補化 |
| 水辺と水位の境 | 岩礁・潮だまり | 海食棚・窪地・時々波をかぶる帯 → 層岩、濡れ岩、窪みの砂礫、生物の付着帯 | 岩礁サンプルあり。固有Propsと近景を候補化。 [NPS 岩礁の潮間帯](https://www.nps.gov/goga/learn/nature/intertidal.htm) |
| 水辺と水位の境 | 港の岸壁 | 舗装面・垂直な壁・水位の境 → 係船柱、防舷材、継ぎ目、濡れ帯 | `RuralCoastal/HarborQuay` の独立Prefab |
| 植生と林床 | **林床の倒木と根返り** | 木陰の腐植・倒木の脇・根が掘り起こした土 → 倒木、破断株、根鉢、樹皮片、苔・芽生え・シダ | 今回 `WoodlandDeadwood`。既存の森林・林縁の涸れ沢から独立した床の部品 |
| 植生と林床 | 林縁・明るい空地 | 樹冠の切れ・小径・低木の縁 → 若木、光側の草株、日陰の落葉、幹の陰に続くシダ | DS-014 の森林・公園・涸れ沢から再利用 |
| 植生と林床 | 密林の下層 | 枝の重なり・しめった裸土・根の張り出し → 薄明の葉群、つる、張り出した根、太いシダ | DS-014 の密林あり。幹と地被をつなぐ近景部品を候補化 |
| 道路・生活・施設 | **道路沿いの排水と路肩** | 舗装端・砂利肩・草の法面・側溝・横断管の出口 → 縁石、コンクリート吐口、金属管、護床の割石、目印や蓋 | 今回 `RoadDrainage`。既存道路の構造を利用できる境界部品 |
| 道路・生活・施設 | 農村の畑と畦 | 畝と畝間・区画を分ける草付きの畦・農道 → 作物の株、土塊、境界の草 | `RuralCoastal/FieldsAndBanks` の独立Prefab |
| 道路・生活・施設 | 街区と建物の間 | 路面と建物入口・裏道・屋上設備 → 排水桝、入口の段、搬入口、排気・空調、街路の小物 | 現代街区キットあり。裏道と屋上の役割別に候補化 |
| 道路・生活・施設 | 郊外と空港の敷地 | 舗装の端・緑地の緩衝帯・区画境界 → 道路標示、柵、縁石、誘導灯、地上設備 | 現代試作に空港あり。歩行目線で使う固有部品は候補 |
| 道路・生活・施設 | 管理・作業施設 | 作業面・積み降ろし・建物と設備の取り合い → パレット、保管容器、支持金具、配管、換気・電源 | DS-011 の容器・設備から再利用。置き方と機材の組は候補 |
| 遺構・滞在の痕跡 | 石造遺構／休憩・作業の跡 | 壁の端・崩落方向／作業面・保管場所 → 壁片、柱基部、敷石、石屑、荷箱、机、布、道具 | DS-011 の一部実モデルあり。地上表示の候補。ゲームの発見物や報酬とは独立 |
| 複数の環境を横断 | 水分・風・積雪・照明 | 岸の濡れ、風下の砂・漂着物、木陰の苔、積雪、時間帯ごとの影 | 既存の水・空・気象・表面を使う。濡れや砂を別Propsの原型IDに増やさず V4/V7 で管理 |

## 初回の制作対象と差分

| パッケージ・担当 | 地表から個体への分解 | 形状・配置・材質で見分ける差分 |
|---|---|---|
| `RiverGravelBar`・河川地形 | 水から陸へ、濡れ礫の縁 → 裸礫と砂の礫州 → 高い岸の草の島。丸礫の筋、障害物に引っ掛かった枝、土と礫の接触を用意 | 丸礫と粗い礫の群れ（V3/V6）、乾いた表面と濡れ縁（V4/V7）、水流に平行な帯と枝際の小さな溜まり（V6）。 [USGS South Seven Rivers の礫州](https://www.usgs.gov/media/images/gravel-bar-south-seven-rivers) |
| `WoodlandDeadwood`・林床 | 腐植と落葉の連続面 → 苔・シダの群れ → 樹皮の落ちた倒木、折れ株、根返りで露出した根と土 | 乾いた破断面と苔のある上面、枝の付き方、根元だけに残る土、周囲の大小の破片（V2/V3/V4/V6/V7）。 [NPS 倒木と幼木](https://www.nps.gov/places/old-mine-tour-nurse-logs.htm) |
| `RoadDrainage`・道路施設 | 舗装端 → 締まった肩と草の法面 → 土の側溝と放流点。段差、吐口の開口、継ぎ目、下流側の護床を用意 | 袖のある吐口と斜切り管、乾いたコンクリートと水の跡、礫が寄る縁（V3/V4/V6/V7）。 [FHWA 側溝と吐口の写真](https://highways.fhwa.dot.gov/safety/local-rural/maintenance-drainage-features-safety/iv-correcting-unsafe-drainage-features) |

分類を二巡した。初回は既存サンプルと台帳を照合して大分類を立て、二巡目で水辺を川・湖・海に、植生を林床・林縁・下層に、道路施設を路肩・市街・敷地に分けた。同じ原型の経年・濡れ・向きは V1〜V7 の差分、持つ機能や施工方法が異なる部品は別原型、天候と濡れの帯は各パッケージが共有する条件とした。制作で役の重複や欠落が出た場合は下位の役割を直し、既存の部品でその場所を組めない場合に大分類を見直す。

品質は、[Propsを高品質モデル基準で洗練](codex://threads/01a225f4-858d-73e1-bdc0-eb2b424daa13) が基準に選んだ筋交い入り木箱に合わせる。歩行目線で板の継ぎ目・釘・木目・接地が読める水準を、石では礫の輪郭と濡れ際、木では繊維・破断・根と土、道路設備では開口の奥行き・継ぎ目・地面との取り合いで確認する。Unity 1 m、実形状の中近景、色・法線・粗さを含む表面、適切な LOD と接地を照合する。形・材質・配置・日照で別々に比較し、見た目が改善した差分を残す。

## 湿地・崖錐・畑と畦・港の岸壁

4区画を単独で配置できる1パッケージ。本人が [A 区画別配置の完成想定図](<D:/AI-Runs/VastCore/environment-packages/RuralCoastal/concept-four-modules.png>) を採用（2026-11-29）。Unity 6000.3.6f1 の通常メニューから全区画の歩行を完走し、地上・俯瞰を日照4条件で撮影した。[4区画の比較ページ](<D:/AI-Runs/VastCore/environment-packages/RuralCoastal/index.html>)

| 区画 | 再利用する部品と地形 | 近景で作るもの・確認すること |
|---|---|---|
| 湿地 | DS-013 の水面と接触表現、礫州の岸材 | ヨシの茎と穂、浅い泥棚と水路を用意し、水中から岸へ草丈と密度が変わることを確認する。 [USFWS Blackwater](https://www.fws.gov/apps/carp/sites/default/files/documents/2024-10/marsh-migration-and-thin-layer-placement-on-blackwater-national-wildlife-refuge-1_1.pdf) |
| 崖錐 | 砂岩の層表現、`Talus` のPBR、DS-011 の角礫と層状岩 | 崖の直下から草地へつながる堆積斜面を作り、裾で礫の密度が下がり、岩塊が地表から浮かないことを歩行目線で確認する。 [NPS Mount Rainier](https://irma.nps.gov/DataStore/FileSource/Get/2230193?filename=MORA_Geomorphology_20160705.pdf) |
| 畑と畦 | `Ground009` の耕土用材質、草原の草株、木柵 | 作物の株と畝を作り、畦の天端と法面が歩行目線でも畝と区別できることを確認する。 [農林水産省の畑作・畦畔写真](https://www.maff.go.jp/kanto/chiikinet/chiba/photo/index_2023.html) |
| 港の岸壁 | DS-013 の水面、道路設備のコンクリート材、荷役パレット | 岸壁の目地と濡れ帯、係船柱の台座、防舷材の取付部を作り、水と壁の接触と歩行面の連続を確認する。 [国土交通省の七尾港岸壁写真](https://www.notofukkousuishin.pa.hrr.mlit.go.jp/storage/002/202603/260331_notokouwan.pdf) |

砂岩の層と地表、草原の地被、筋交い入り木箱の継ぎ目と接地を品質比較に使った。地上視点の中景で、崖錐の被覆は33.3%（目標35%）、岸壁は1.8%（目標2%）。各区画の見え方と計測範囲は比較ページに記録。

## Unity で使う

`Assets/Art/EnvironmentPackages/` の下で `layout.json` を持つフォルダが区画になる（現在10件。都市の `UrbanMainStreet`・`UrbanSuburbanResidential`・`UrbanIndustrialYard` を含む）。区画ごとのメニュー項目は無い。`Vastcore > Region Map > Environment Packages > Package Browser` の一覧から開くか、区画のフォルダ（中のファイルでもよい）を選んで `Open Selected Package`（Project の右クリック `Vastcore > Open Environment Package` も同じ）で開く。

Play で歩行経路を確認する。W/S で前後、A/D で視線、Space で自動歩行、Home で始点に戻る。開いた区画は `Preview > Next View`・`Walk`・`Sun 60/38/20/10 Degrees` で視点と太陽を切り替える。別シーンへ持ち込む場合は `Assets/Art/EnvironmentPackages/<区画>/<名前>.prefab` を配置する。再制作用のBlenderスクリプトは [build-rural-coastal.py](../../scripts/build-rural-coastal.py)、[build-urban-main-street.py](../../scripts/build-urban-main-street.py) など。

`Alpine River (Seed 9)` は地域探索の Play を開く。地図の「高山の渓流」で X30.9082、Y68.4082 の地点へ移動し、133 m の小径を歩ける。Esc で同じ地図へ戻る。[AlpineRiver.prefab](../../Assets/Resources/RegionMap3D/AlpineRiver.prefab) は Play 時に谷・流水・植生を生成する。水面は URP の Depth Texture と Opaque Texture を使い、訪問時の淵は平面反射で対岸を映す。[同視点の実機比較](<D:/AI-Runs/VastCore/environment-packages/AlpineRiver/look-refinement/index.html>)

旧ワンオフ C# 試作の `AlpineRiverVignette`（専用 C# による 30 m 切断試作）と `SeaCliffCove`（専用 C#・数式岩試作）は `D:/AI-Runs/VastCore/salvage-20261201/` へ退避し、[DS-015](ENVIRONMENT_PRODUCTION_PIPELINE.md) の3トラック方式（共有スキャン岩 `Assets/Art/Models/NAT/nat_scan_*` ＋ `layout.json` データ駆動配置）で再構築する対象とした。旧比較記録は [渓流30m試作](<D:/AI-Runs/VastCore/environment-packages/AlpineRiver/vignette/index.html>)・[海食崖試作](<D:/AI-Runs/VastCore/environment-packages/SeaCliffCove/index.html>)。

FBX を組み合わせる区画の編集元は各フォルダの `layout.json`。`parts` は地形・水面・背景・地被・群れ・個体を持ち、各部品が FBX、LOD、材質と出所を参照する。`views`（`ground` と `overview` を含む任意の数）と `walk` は代表区画の撮影・歩行用。`layout.json` を選んで `Rebuild Selected Package Prefab`（全件は `Rebuild All Package Prefabs`）から再生成する。

C# を足さずに書ける追加の項目は、部品の `scaleXYZ`（非一様の拡大。最大と最小の比は1.35まで）、`decals[]`（URP DBuffer の `DecalProjector`。`baseMap` の α が不透明度、`position`・`size`・`yaw`/`pitch`）、`grassScatter[]`（草原の受入済みの草カーテンと近景の株。地形の元のスロット名 `slots`・`area`/`avoid` の多角形・密度・草丈で指定）、`farClip`、`atmosphere`（晴天午後の設計値からの差分。雲量 `cloudCover` と雲の影 `cloudShadow` を含む）。書き方の例は `RoadDrainage` の `grassScatter` と `UrbanMainStreet` の `decals`。

2026-12-01 Track B-4 で足した任意の項目（書かなければ従来どおり）：`atmosphere.sunAzimuth`（光の進む向きの yaw 度。既定 -38。開く・Sun メニュー・撮影の全部に効く。-X 向きの崖と手前の岩の両方を照らすには 45 前後）、`skyIntensity`（天頂と霞の明るさの倍率）、`horizonSharpness`（1〜12、既定 4.5。下げると地平の白みが上まで広がる）、`cloudBase`/`cloudTop`（低い雲層の底と頂 m、既定 1500/2600）、`cloudBrightness`/`cloudRelief`（雲の日向の明るさ・陰影の強さ、既定 1/1）。水面 `riverWater.reflectionStrength`（0〜1。`RegionWaterBankReflection` が水面頂点を最大1024点保存し、視線の先の水面に平面を当て直して対岸を映す。撮影・Play 歩行でも働く）。`grassScatter[].routeFeather`（m。歩行の空き・`slots`・`avoid`・範囲・急斜面の縁から内側へ低く閉じた芝から全高へ漸増）と `patchContrast`（0〜1。15〜20 m のパッチごとの草丈・被覆の差）。試験値（`sunAzimuth` 45、`reflectionStrength` 0.9、`routeFeather` 1.2、`patchContrast` 0.55、空 1.35/2.6/900/3600/1.15/1.6）の撮影は [trackB4](<D:/AI-Runs/VastCore/environment-rig-20261201/trackB4/>)。

地面の各層は色の画像の隣の Displacement・Roughness・AmbientOcclusion（Poly Haven は `_disp_`・`_rough_`・`_ao_`）を自動で読み、3層の高さブレンドに使う。

地表の `groundLayers` は頂点の RGB で3種の材質の割合、Aで地表の暗さを指定する。`keepGroundSlots` で舗装面の材質を保ち、`foliageSlots` で草と葉に `Vastcore/RegionPlants` を使う。草の根元と礫は地形の三角形に合わせ、高さの違う草を岸・根返りの脇・法面に置く。歩行帯と流水・排水部は空ける。

足元の修正版は [3区画の同一視点比較](<D:/AI-Runs/VastCore/environment-packages/ground-refinement/comparison-round-4.jpg>) で確認できる。各区画の地表・材質・Propsの入切と歩行記録は [川の礫州と岸](<D:/AI-Runs/VastCore/environment-packages/ground-refinement/round-4/RiverGravelBar/index.html>)、[林床の倒木と根返り](<D:/AI-Runs/VastCore/environment-packages/ground-refinement/round-4/WoodlandDeadwood/index.html>)、[道路沿いの排水と路肩](<D:/AI-Runs/VastCore/environment-packages/ground-refinement/round-4/RoadDrainage/index.html>)。

## 再現したいロケーション（初回10件・2026-12-22）

ダイブ後のワールドマップの完成度向上を目的に選定した初回10件（自然物4・人工物3・その他3）。独立環境パッケージ（DS-015）として完成させてからワールドマップへ段階統合する。完成想定図・独自解釈・進捗の一覧は [ロケーション一覧ボード](../../board/locations/loc/index.html) を正本とする。完成想定図10件は2026-12-22本人承認済み。J端末向けに `device: J` / `status: ready` で開放。

| ID | 元ID | 仮称 | カテゴリ | PackageId候補 | 対応バイオーム | かんばん |
|---|---|---|---|---|---|---|
| `LOC-001` | `N-01` | 柱状節理の玄武岩峡谷 | 自然物 | `BasaltColumnCanyon`（独立パッケージ完成・機械ゲート通過・美術採否待ち） | `Rock`, `River`, `Tundra`（河川侵食渓谷・片岸連続足場） | [LOC-001.md](../../board/cards/LOC-001.md) |
| `LOC-002` | `N-02` | 鏡面の塩原と六角塩殻 | 自然物 | `HexSaltMirrorFlat` | `Desert`, `Lake` | [LOC-002.md](../../board/cards/LOC-002.md) |
| `LOC-003` | `N-03` | 白亜の石灰華段丘 | 自然物 | `ChalkTravertineTerraces` | `Rock`, `Savanna` | [LOC-003.md](../../board/cards/LOC-003.md) |
| `LOC-004` | `N-04` | 天窓の陥没泉（セノーテ） | 自然物 | `SkylightCenote` | `Rainforest`, `Forest` | [LOC-004.md](../../board/cards/LOC-004.md) |
| `LOC-005` | `A-01` | 渓谷を跨ぐ超高層斜張橋と橋脚足元 | 人工物 | `CanyonCableStayedPier` | `Grassland`, `Rock`, `River` | [LOC-005.md](../../board/cards/LOC-005.md) |
| `LOC-006` | `A-04` | 凍土に突き出す楔形の貯蔵庫入口 | 人工物 | `PermafrostWedgeVault` | `Snow`, `Tundra` | [LOC-006.md](../../board/cards/LOC-006.md) |
| `LOC-007` | `A-05` | 幾何学階段井戸 | 人工物 | `GeometricStepwell` | `Desert`, `Savanna` | [LOC-007.md](../../board/cards/LOC-007.md) |
| `LOC-008` | `X-01` | 貯水湖から突き出す水没塔と沈下遺構 | その他 | `SubmergedSpireReservoir` | `Lake`, `Coast` | [LOC-008.md](../../board/cards/LOC-008.md) |
| `LOC-009` | `X-03` | 山頂の円盤型ブルータリズム記念碑遺構 | その他 | `SummitDiscMonument` | `Rock`, `Snow`, `Grassland` | [LOC-009.md](../../board/cards/LOC-009.md) |
| `LOC-010` | `X-05` | 岩盤を切り裂く地中コンクリート遺構・光スリット | その他 | `SubterraneanLightCourt` | `Coast`, `Rock`, `Grassland` | [LOC-010.md](../../board/cards/LOC-010.md) |
