# 環境パッケージ制作・品質収束・資産再利用パイプライン（DS-015）

- **作成日**: 2026-11-28
- **ステータス**: active（全環境パッケージ共通の制作・検証・自律収束手順）
- **対象**: 砂岩・草原・海岸・洞窟・森林/密林/自然公園・現代/中世/未来都市・道路・水・天候など、見た目を含むすべての環境パッケージ制作
- **関連仕様**: [OPERATOR_WORKFLOW.md](../OPERATOR_WORKFLOW.md) / [REPO_LOCAL_RULES.md](../REPO_LOCAL_RULES.md) / [DS-011 Props カタログ](ENVIRONMENT_PROPS_CATALOG_SPEC.md) / [DS-012 テクスチャパイプライン](TEXTURE_PIPELINE_SPEC.md) / [DS-013 水環境](COASTAL_WATER_SPEC.md) / [DS-014 自然地形](NATURAL_ENVIRONMENT_PACKAGES_SPEC.md)

---

## 1. 解決する4つの構造的課題

2026-11-25〜28 の制作で繰り返した問題（理想図と実機の乖離・促さないと進まない・ループが安定しない・地表の剥き出し・他成果を再利用できない）と、それぞれの症状・対策の表は [履歴](../archive/REGION_MAP_EXPLORATION_HISTORY.md) の「2026-11-29 文書の容量のために正本から移した行（区間A）」へ原文のまま移した。対策の本文は2〜5節。

---

## 2. 部品先行チェック・共有資産再利用優先順位

### 2.0 着手前の部品先行・委任プリフライト（Objects / Textures / Shaders）

景観の構築前に `python scripts/build-work-hub.py --summary`（正本 [environment-readiness.json](environment-readiness.json)）と [props-inventory.html](../props-inventory.html) で、**オブジェクト・テクスチャ（[DS-012](TEXTURE_PIPELINE_SPEC.md)）・シェーダー**を仕分ける。部品は有無でなく `quality`（想定図との差・三角形・LOD・許可）で判定し、品質未評価の部品を進捗や再利用の根拠にしない。

1. `reused`（既存共有資産・CC0 のそのまま利用）
2. `extracted_shared`（単独サンプル専用コードを本編から呼べる共通部品へ抽出）
3. `built_first`（小規模な不足部品を景観組立より先に制作・取り込み）
4. `delegated`（建物キット・複数 FBX/LOD・新規 PBR セットなど重い部品不足は、自セッションで手続き箱へ逃げず §6.2 の Mission Packet で別セッションへ割り振る）

新しい環境パッケージで要素を作る際は、必ず次の優先順位で実現手段を選ぶ。上位で解決できる要素を下位（特に C# 手続きメッシュ）で力押ししない。**有料アセットの本体導入は標準経路に含めない**（git 完結・再利用性を保つため、CC0 公開素材と既存資産の横展開で完結させる）。

1. **Tier 1（最優先）: リポジトリ内の既存共有資産・シェーダー・プレハブ・パッケージ**
2. **Tier 2: CC0 公開素材（Poly Haven / ambientCG 等）の取り込み・Blender による FBX/LOD 変換および多方向ベイク（[DS-012](TEXTURE_PIPELINE_SPEC.md) 準拠）**
3. **Tier 3（最後）: 新規 C# 手続きメッシュ／専用シェーダー**（地形骨格・配置ロジック・既存資産の合成に限定。リアル調の細部形状や質感を頂点カラー単色メッシュや Box/Tube 合成で代用しない）

### 2.1 リポジトリ内の再利用可能資産クイックマップ

| 区分 | 置き場所・代表ファイル | 再利用できる内容 | 適用先の例 |
|---|---|---|---|
| **地形表面 PBR** | `Assets/Resources/RegionMap3D/Surfaces/`（`Cliff`, `Crust`, `Deposit`, `Mudstone`, `Sand`, `Talus`, `Wash`） | 1K/2K の写真 PBR（色・法線・粗さ・高さ）と `RegionSurfaceImport` 規則 | 海岸岩盤・崖・砂浜・林床・公園の土・道路路肩 |
| **共通シェーダー / HLSL** | `Assets/Resources/RegionMap3D/`（`RegionAtmosphere.hlsl`, `RegionShadows.hlsl`, `RegionSurfaceMaterials.hlsl`, `RegionBiomeSurface.hlsl`, `RegionProp.shader`, `RegionTerrain.shader`） | Linear 色空間の霞・GPU 遠距離影・トライプラナー・上面堆積（砂塵/苔/雪）・接地スカート | 全 3D 環境の空・霞・影・地形・Props の見た目統一 |
| **環境 Props FBX (71+)** | `Assets/Art/Models/`（`NAT`, `RUB`, `STR`, `CNT`, `SET`, `EXP`）＋ `Assets/Art/Textures/` ＋ `RegionPropAssets.cs` | LOD0/LOD1 付き FBX（層状岩・丸礫・流木・岩屑・木箱・樽・柵・瓦礫等）と共有 PBR マッピング | 海岸・洞窟・森林・草原・都市・道路の近景接地と密度 |
| **植生アトラス / ベイク** | `Assets/Resources/RegionMap3D/MeadowTussocks.png`, `WoodlandFoliage.png`, `DesertPlants.png`, `scripts/bake-meadow-tussocks.py`, `scripts/bake-woodland-foliage.py` | Blender Cycles と CC0 植物からベイクした多方向草株・2×2 広葉/針葉枝葉アルファ抜きアトラス | 草原・森林・密林・自然公園・砂丘・林縁・路肩の樹木・低木・下草 |
| **路肩・海岸プレハブ** | `Assets/Prefabs/CoastalVerge/nat_coastal_verge.prefab`（`coastal_verge_meshes.asset`・3材質） | 角礫・短草・乾草の2段 LOD 再利用プレハブ（DS-011 角礫＋`Ground007` 準拠、`07e476f`） | 海岸・道路路肩・法面・砂利帯の接地補完 |
| **遠景インポスター LOD** | `Assets/Resources/RegionMap3D/FracturedRock.asset`, `RegionFracturedRockImpostor.shader`, `Editor/RegionFracturedRockBake.cs` | 遠景の再照明インポスターと近景結合 LOD1 の切替基盤（`5513993`） | 砂岩の割れ岩・遠景岩塊・大規模 Props 群の負荷削減 |
| **水環境パッケージ** | `Packages/com.vastcore.water/`（`ShoreContact.shader` 等）＋ [DS-013](COASTAL_WATER_SPEC.md) | 波面・岸の接触・泡・濡れ帯の共通表現 | 海岸 A/B/C・湖・川岸・港湾・水辺公園 |
| **天候・空・霧** | `Packages/com.vastcore.weather/` ＋ `RegionWeatherMaker.cs`（Weather Maker 連携）＋ `RegionCloudLayer.cs` | 2D 地図と整合する雲・谷霧・太陽高度・大気霞 | 全 3D 環境の空・天候・遠景の奥行き |
| **建築・街区キット** | `Assets/Art/ModernCity/` | 建物・店舗・街路のモジュラー構成と検証ルート（ただし最終質感は単色プリミティブに留めず PBR/実素材へ差し替えること） | 現代都市・郊外・施設 |

### 2.2 有料アセットの扱い（標準では導入しない）

`C:\Users\PLANNER007\Unity_Rendering_Assets_2026-11-26.csv` にある所有済み有料アセットは、**標準の制作経路では導入しない**。環境表現（植生・岩・水面・道路・街路）は、公開資料・CC0 素材（Poly Haven / ambientCG 等）と Blender ベイク・既存シェーダーで git 完結に再現する。有料アセットの調査は手法・構成の参照に留め、導入は `Weather Maker` のように基盤の自作コストが極端に高く、本人が明示的に採用を指示した場合に限る。

---

## 3. 着手前設計：理想図→実現手段マップ（Visual-to-Asset Decomposition）

コードを書く前に、**「理想図に描かれたリアルさを、Unity 内で具体的にどの資産と技術で出すか」**を距離帯ごとに分解する。これを省略して実装に入らない。

### 3.1 距離帯ごとの支配要因（やってはいけない代替）

| 距離帯 | 画を決める支配要因 | 効かない力押し（禁止パターン） |
|---|---|---|
| **遠景（150 m〜）** | シルエット・大きな塊の明暗・大気霞の段差。地面の下草や落葉は床の焼き込み色 | 遠景に細かな高ポリ植生やノイズテクスチャを貼る／近景の株を拡大して遠くまで撒く |
| **中景（60〜150 m）** | 数 m〜数十 m の構造（段・割れ目・群落の塊・建築ボリューム）＋大周期の材質・影 | 地面に緑や茶色を塗って植生や岩の代わりにする／同じ形の等間隔反復 |
| **近景（0〜60 m）** | 実寸 PBR 材質（法線・粗さ・AO）・実形状の FBX/ベイク葉群・接地スカート・小礫/落葉の遷移 | C# の頂点カラー単色メッシュ、UV なし Box/Tube/球の合成でリアル調を狙う |

### 3.2 実現手段マップ（実装前チェック表）

各環境パッケージの着手時、最低限以下の列を埋めて `package-review.json` の `realizationMap` に記録する。

| 距離帯 | 理想図で読めるべき要素 | 実現手段（Tier 1〜3 を明記） | 使う資産・シェーダー・素材 | リスク（乖離しやすい点） |
|---|---|---|---|---|
| 遠 | 例：岬と入り江の輪郭、奥行き霞 | Tier 1: 高さ場 + `RegionAtmosphere.hlsl` | 既存高さ場・霞シェーダー | 遠景のコントラスト過多 |
| 中 | 例：樹冠の群落と切れ間、崖の節理 | Tier 2: CC0 樹冠カード/FBX 群落 | Poly Haven / Blender ベイク | 単調な球体・反復配置 |
| 近 | 例：落葉・小礫・濡れ岩の接地 | Tier 1+2: 既存 PBR + DS-011 FBX | `Surfaces/` + `NAT`/`RUB` FBX | 浮き・継ぎ目・テカリ過多 |

- **プリミティブ／単色禁止ゲート**: `realizationMap` の近景・中景に「C# 頂点カラー単色メッシュ」や「UV・PBR なしの Box/Tube 合成」が残っている場合、実装に進んではならない。先に Tier 1（既存資産）または Tier 2（CC0＋Blender ベイク）の調達・差し替えを設計に含める。
- **地表の区分**: 地面が主役の場面では、完成想定図の「通路や裸岩など意図して空ける面」「地形に沿って連続する地被や底質」「岩・草株・倒木がまとまる箇所」を同じ代表区間に示す。斜面、段差、低所、土や礫がたまる側を決め、地形・材質・Props が同じ境界を読めるようにする。近景で使う資産は、出所と実寸が分かる接地画で照合し、足りない役だけ素材を追加する。

### 3.3 被覆率の予算（地表を埋める散布）

2026-11-28 に計測したまばらさの原因（3つ）は [履歴](../archive/REGION_MAP_EXPLORATION_HISTORY.md) の「2026-11-29 文書の容量のために正本から移した行（区間A）」へ原文のまま移した。

- **役を3層に分ける**: 地被（地面を連続して隠す低い株・礫・落葉。被覆の大半を受け持つ）、群れ（シダ・低木・岩の塊。空地とまとまりの形を作る）、見本（目を引く個体）。地被が無い近景を、見本の数を増やして埋めない。
- **間隔は目標から逆算する**: 距離帯ごとの目標被覆率 c と、1株が上から隠す面積 A（`RegionGroundCover.HiddenArea` = 届く半径の円 × 充填率）から、独立配置の割合 `λ = -ln(1 - c) / A`（`RateFor`・`SpacingFor`）で間隔を決める。場所ごとの差は c の場（パッチ・群落・通路際で下げる）で付け、採用確率は `ln(1 - c) / ln(1 - c_max)` にする。
- **形は充填率で選ぶ**: 地被の株は上から見て届く円の6割以上を隠す形にする（林床の `FloorCover` は外周9枚＋内側4枚で0.72）。色は床の材質に寄せ、平らな大きい葉を並べて紙のように見せない。
- **目安**: 近景（0〜30 m）の通路以外で、林床 0.55 以上、密林 0.65 以上、草地 0.8 以上。意図して空ける面（通路・裸岩・水際）は c の場で0にし、計測から外す。中景は塊のつながりと材質で受け持ち、数値は記録して差を残す。
- **計測（配置）**: 林は `dotnet run --project tools/RegionMapPreview -c Release -- --seed <n> --ground-cover --out <任意>` で、上から見た距離帯ごとの被覆率と裸地の割合（隠れる割合 25% 未満のマス）を出す。数え方は `RegionGroundCover.Measure`（届く円 × 充填率、重なりは `1 - Π(1 - fill)`）。近景の下限は EditMode テスト `Woodland_FloorCoverHidesMostOfTheNearGroundButLeavesTheTrailOpen` で固定する。
- **計測（画面）**: 撮影の入口に `-groundExposure true`（`region-woodland.ps1 -GroundExposure`、`region-map.ps1 -GroundExposure`）を付けると、`RegionTerrainViewMenu.Capture` で撮る各視点について、同じフォルダの `ground-exposure.csv` に距離帯ごとの地面の画素・露出画素・被覆を書く（`RegionGroundExposure`）。地面（`RegionTerrain`・`RegionDryCreekGround`・`Road Margin` のシェーダー）を距離入りの印で描き、植生・Props あり／なしの2回の描画を比べる。傾き 44° を超える面は除く。通路・砂浜・岩棚のような意図して空ける面も地面として数えるため、目標は視点ごとに決め、差の理由を `belowTargetReason` に書く。草原の区画のように描画の直前に作られる物は、計測の前に1回描画してそろえる。
- **中景**: 近景の株を遠くまで同じ大きさで置かない。林床は 40〜135 m で株を2倍にし、1 m² あたりの数を約4分の1にした同じ目標の環（`ScatterFloorRing`）で続ける。

- 2026-11-28 の各環境適用例（温帯林・密林・草原・海岸）と三角形数の記録は [履歴](../archive/REGION_MAP_EXPLORATION_HISTORY.md) へ移した。

- **遠景（150 m 以遠）**: 下草は床の焼き込み色（`BakeForestFloor`）で受け持つ。同じ `FloorCoverTarget` の分布で樹冠の下を暗くし、46 m 以内は塗らず 110 m まで半分、135 m 以遠で全量にして環の境目を出さない。形の被覆の計測（§3.3 画面）には床色は出ないため、遠景は画で判定する。株を遠くまで増やす案と樹木のインポスターは §4.4 のとおり不採用。

### 3.4 費用対効果の確認（足す前・最適化する前）

- **効いている要因を先に測る**: 散布・形状・LOD を足す前に、その距離帯の画を決めている要因（§3.1）と、詰まっている資源を確かめる。地面の画素が約0.5 m を超える距離では、形を足すより材質の色で受け持つ。
- **変更ごとに効果と費用を並べる**: 各巡の変更について、狙った計測値の変化（被覆率・露出・輪郭）と費用（三角形数・描画時間・テクスチャのメモリ）を `iterations[].cost` に書く。効果が計測の揺れの範囲か、費用に比べて小さい変更は戻し（`kept: false`）、理由を §4.4 に1行で残す。
- **最適化は採用の前に時間を測る**: LOD・インポスター・まとめ描画は、同じ視点で入切して描画時間の中央値を比べる（3回以上、45フレームの中央値）。差が出なければ採らない。三角形数だけで効果を判断しない。
- **移動で作り直すものはメインスレッドで計算しない**: 地上の散布や地形の継ぎ目のように、歩行・降下で作り直すものは、頂点の計算をワーカーで行い、メインスレッドでは時間の上限内でメッシュを転送するだけにする（`RegionGrasslandCover`、`RegionChunkView.ScheduleTerrainCoverage`）。着地の前後は `./scripts/region-map.ps1 -Mode explore -GrasslandGround` が書く `landing-frames.csv`（フレーム時間・PlayerLoop・GC・地形と草の時間）と `landing-summary.txt` で比べる。Editor 側の揺れは PlayerLoop の列で切り分ける。合格の線は本人の選択（2026-11-29）で、着地後2秒の最長フレームが 33 ms 以下、かつ着地から2秒以内に草が出そろうこと（`landing-summary.txt` の末尾に合否）。降下中のフレームは線の外。

---

## 4. 自律収束ループ（促され待ちを無くす実行規約）

方向が既定または承認済みの環境パッケージでは、**1回の試作・撮影で止まらず、以下のループを自律で完遂してからユーザーへ提出する**。

```mermaid
flowchart TD
  S0["0. 調査・資産照合<br/>参照写真 + 既存資産マップ + 理想図"] --> S1["1. 実現手段マップ作成<br/>距離帯×要素×Tier1-3紐付け"]
  S1 --> S2["2. Round 1 実装・同条件撮影<br/>通常入口 / 2地点 / 太陽4角 / 単色・入切"]
  S2 --> S3["3. 乖離診断（4軸）<br/>形・材質・接地/隙間・光と影"]
  S3 --> S4["4. Round 2 原因別修正・再撮影<br/>1条件ずつ切り分け検証"]
  S4 --> S5["5. 再診断"]
  S5 --> G2{"数値調整で収束したか？"}
  G2 -- 収束 --> S6["6. 機械検証・正本同期・提出<br/>check-env-package-review.ps1"]
  G2 -- 未収束 --> P1["構造ピボット（自律1回）<br/>手法切替・CC0/Blender素材拡充・シェーダー変更"]
  P1 --> G3{"構造ピボットで改善？<br/>または外部境界か？"}
  G3 -- 改善 --> S6
  G3 -- 境界到達 --> E1["停止＆エスカレーション<br/>外部依存・方針変更を選択肢提示"]
```

*図の説明*: 角丸は通常工程、ひし形は判定分岐。Round 1 で止めず、最低 Round 2（必要時は構造ピボット 1 回）まで自律で回し、検証スクリプト通過後に提出する。

### 4.1 自律継続ルール（いつ進み、いつ止めるか）

- **止めてはいけない場面（自律で続行する）**:
  - 単色での形・接地確認が終わったとき（確認は開発 AI 自身の診断として行い、そのまま材質・植生・光の工程へ進む）
  - Round 1 の試写で理想図との乖離（のっぺり・隙間・葉が太い・接地浮き・反復・暗すぎ/明るすぎ）が見つかったとき
  - 既存の CC0 取得経路・Blender ベイク・DS-011 FBX 再利用・シェーダー修正で直せる不足が見つかったとき
  - テスト通過・比較ページ生成・正本更新・commit/push の前後
- **止めてユーザーへエスカレーションする3条件のみ**:
  1. **外部・契約境界**: 未導入の購入済み Unity アセット導入、`Packages/` 変更、破壊的変更、GPU 予算（1600×900 で地形増分 1.2 ms 等）の前提変更が必要なとき。
  2. **未確定の美術方向**: 初回の大きな方向分岐（2〜3の異なるアプローチから選ぶ必要があるとき）。※ただし方向に依存しない調査・基準撮影は先に完了させる。
  3. **構造ピボット後の未収束**: Round 1 → Round 2 → 構造ピボット（素材/手法の切替）を自律で実行しても理想図との乖離が解消できず、制作方針や外部素材調達経路の変更が必要なとき。

### 4.2 乖離診断の4軸（Round 1 → Round 2 で必ず実施）

初回の試写と理想図を同じ構図・目の高さで並べ、次の4軸で原因を切り分ける。**「残る差」を文章で書くだけで終わらせず、特定した主因を Round 2 で修正する。**

1. **形とシルエット**: 材質・植生を切った単色画（または幅 200 px 縮小）で、遠・中の塊と段差が理想図どおり読めるか。
2. **材質と質感**: PBR 法線・粗さ・実寸（`tileMetres`）・鏡面抑制が効いているか。単色塗りやプラスチック光沢になっていないか。
3. **接地・隙間・反復**: 足元視点と見下ろし視点、および立体物の入切差分で、浮き・隙間・帯状の露出・等間隔の反復を検出し潰す。
4. **光・影・空気**: 太陽高度 4 条件（60/38/20/10°）と 2 地点で、影の破綻・不自然な暗部・空と霞の不整合（`RegionAtmosphere` / `Weather Maker` との乖離）がないか。

地面が主役の代表区間では、同じ Unity 視点から次の三つを撮り、差の主因を判断する。変更する条件を一つに絞った比較を使い、最終版は全部を入れて再撮影する。

| 対象 | 比較で確かめること |
|---|---|
| 地形 | 単色で段差や窪み、盛り上がりが読めるか。足りない形は地形の断面で試し、歩行線と接地を再確認する |
| 材質 | Props を外して、土・礫・落葉などの境界と実寸を読む。色、法線、粗さのどれが平坦さ・光沢・繰り返しに効いたかを見比べる |
| Props | 上から群落と空地の形、歩行目線で接地と輪郭を見る。意図した裸地を除いて隙間が帯状に続く場合は、総数を増やす前に群れの位置と地被・材質へのつながりを変えて比べる |

### 4.3 撮影・計測の統一基準

- **入口**: 必ず通常の Unity メニュー／探索入口から開いて確認する（バッチ専用シーンだけの確認で閉じない）。
- **比較条件**: 前（HEAD または Round 1）と後（最終版）で、カメラ位置・FOV・seed・太陽高度・天候・波/風の時刻を完全一致させる。
- **完成想定図と候補の識別**: Canvas から出した画像は元の図に対応する書き出しを使い、Canvas のリンク・版または書き出し情報を残す。実景・別途生成した図も出所を明示する。Unity 側は基準版と候補版の識別子を記録し、想定図と構図に差がある場合は比較できる区間を示す。
- **比較ページ**: `D:\AI-Runs\VastCore\<作業名>\index.html` に、出典付きの実景・想定図・Unity 前後・通常入口・目標と実装の対応・部位の拡大・全モデル・構築時間／三角形数／GPUを載せる。`python scripts/build-env-review-page.py <作業フォルダ>` で `package-review.json` から生成。Props のバイオーム・パッケージ別一覧 [props-inventory.html](../props-inventory.html) は `python scripts/build-props-inventory.py` で更新。

### 4.4 検証済みの判断（着手前に読む・同じ試行を繰り返さない）

同条件では繰り返さない。採否・条件・数値は各1行。`kept: false` は返却前に該当行を更新する。

| 手法 | 結果 | 判断 | 再検討の条件 |
|---|---|---|---|
| 林床の株を2倍・4倍に広げて林の端（367 m）まで撒く（2026-11-28） | 遠景の形の被覆 51% → 57%、三角形 約+52万 | 不採用。床の焼き込み色に替えた（§3.3） | 低い視点で遠景の地面が画の主役になるとき |
| 切り抜きアトラスの `mipMapsPreserveCoverage`（閾値 0.37、2026-11-28） | 中景 60〜150 m の被覆 90% → 95%、費用なし | 採用。アルファで切り抜くアトラスはすべてこの設定にする | ― |
| 両面URP/Litで草や葉を描く | 葉の裏が黒い | 不採用。`RegionPlants` を使用 | ― |
| 草の距離延長、Mip −1、透過緩和、丈制限0.82 m（seed 8） | 歩行稜線7,345→7,345／7,345／7,351 px。丈制限は3 px突出0列 | 棄却 | 稜線が範囲外、素材変更 |
| 草の16本リボン、低い面 −18 cm、側面ベイク（seed 8） | 立体葉113 px／平たい抜け／α>0.34で2.13〜2.28% | 棄却 | 葉幅・被覆・素材が変わるとき |
| 散布の採用確率を手で決め、係数を掛け合わせる（〜2026-11-27） | 林の下草が通路を除く地面の 2〜20% しか隠さない | 不採用。被覆率の予算（§3.3）に替えた | ― |
| 地表の割れ岩の再照明インポスター（14.4 px 未満・影の距離より遠い、`RegionFracturedRocks`） | GPU 中央値 晴れ 11.49 → 10.77 ms、夕方 13.78 → 12.97 ms（`D:\AI-Runs\VastCore\impostor-ground-route\`） | 採用（砂岩の地上歩行） | ― |
| 遠景の樹木のインポスター（粗い型を横8方向で焼き、52 m 区画の LODGroup で替える、2026-11-29） | 見た目は保てたが、温帯林・密林・公園の各視点で描画時間の中央値 3〜6 ms がメッシュと差なし（樹冠 60万〜148万三角形）。画像に約 42 MB | 不採用。試作は `D:\AI-Runs\VastCore\woodland-tree-impostor\` | 写実の木（数千三角形）を遠景まで並べるとき（SP-021 4.2 段9-3）。§3.4 で測る |
| 林床の株をインポスターにする | 株がすでに2枚の面のカードで、遠景は床色で足りる | 対象外 | ― |
| 草のタイルを描画の直前に同期で作る（1フレーム2枚、〜2026-11-28） | seed 8 の草原で、着地直前の 0.7 秒に毎フレーム 11〜17 ms | 不採用。ワーカーで作り、転送はフレームあたり 1.5 ms まで（2026-11-29） | ― |
| 着地後の計画を降下中に前倒し：なし／近景だけ／全リング（2026-11-29、seed 8、Editor。`D:\AI-Runs\VastCore\grassland-landing\`） | 着地後2秒の 33 ms 超は 8／4／0、降下中は 5／10／11〜16、草が出そろうまで 1.07／0.6／0.1〜0.2 秒 | 全リングを採用（操作を始める着地後を優先） | 降下中の重さが目立つときは近景だけにする |
| 街を地面の地図へ描き、アルファを自然の地面の割合にする（全リングで街区の中身まで展開、2026-11-29、seed 9） | 近景チャンクの作成 34〜68 ms（ワーカー）、舗装の画素 24〜36%。同じ割合を `StructureCoverage` へ写し、草の質感・草の葉・植物・割れ岩が1つの値で止まる | 採用（地面と草の被覆の一本化） | ― |
| 街の木に林の木の型（公園・粗い型）を使う（2026-11-29） | 高さ 120 m から樹冠が細く透け、ヤシのように見えた | 不採用。でこぼこの丸い樹冠（1本 約60頂点）を建物と同じメッシュにした | 歩く視点で街の木が画の主役になるとき |
| 建物の箱は近景（3×3 チャンク）だけ（2026-11-29） | 高い所から見て中景の住宅地が地図の色だけになり、想定図の緑の塊と離れた | 不採用（2巡目）。中景にも 512 m の区画ごとに建物と 6 頂点の菱形の木を立て、近景のチャンクが来た区画を隠す（中景 1 チャンク 頂点 9万以下、作成 103 ms 以下） | 中景の木の菱形が近くで読めるとき |
| 街の建物と樹冠を頂点色だけで塗る（2026-11-29） | 窓も階も無い箱は縮尺の手掛かりが無く、住宅地の 36 m の板が浮いた（§3.2 の門） | 不採用（2巡目）。面の m を UV に持たせ、ModernCity の CC0 の煉瓦・コンクリート・石灰岩と窓（4 m×3 m、戸建て 3.2 m×2.8 m）・階の帯・屋根の葺き目、樹冠は WoodlandFoliage の葉を 3 方向から貼る（`RegionTownSolid.shader`）。中層棟は 3 m の階で 3〜8 階 | 法線の画像が要るほど近くで見るとき |

旧経路の `AdvancedPrimitiveLODSystem` は凍結中で、地域の場面では使わない。

---

## 5. 機械検証ゲート（`package-review.json` と検証スクリプト）

環境パッケージの返却前・commit 前に、レビューディレクトリ（`D:\AI-Runs\VastCore\<作業名>\`）へ `package-review.json` を出力し、以下を実行して通過させる。

```powershell
.\scripts\check-env-package-review.ps1 -ReviewDir "D:\AI-Runs\VastCore\<作業名>"
# 地表が主役・部品先行の新規制作・改修の返却
.\scripts\check-env-package-review.ps1 -ReviewDir "D:\AI-Runs\VastCore\<作業名>" -RequireGroundEvidence -RequirePartsGate
```

### 5.1 `package-review.json` 最小スキーマ

```json
{
  "packageId": "woodland-temperate-forest",
  "specPath": "docs/02_design/NATURAL_ENVIRONMENT_PACKAGES_SPEC.md",
  "entryMenu": "Vastcore > Region Map > Woodland Samples > Forest",
  "references": [
    { "range": "mid", "source": "https://...", "takeaways": ["樹冠の塊", "林床の落葉層"] }
  ],
  "targetConceptImage": "target.png",
  "unityBeforeImage": "before/mid-38.png",
  "unityAfterImage": "after/mid-38.png",
  "reusedAssets": [
    { "tier": 1, "path": "Assets/Resources/RegionMap3D/RegionAtmosphere.hlsl", "role": "遠景霞と光" },
    { "tier": 1, "path": "Assets/Art/Models/NAT/nat_dry_root_log/", "role": "倒木 Props" }
  ],
  "realizationMap": [
    { "range": "far", "element": "山の輪郭と谷の霞", "tier": 1, "method": "高さ場と RegionAtmosphere.hlsl", "primitiveFallback": false },
    { "range": "mid", "element": "樹冠の群落と切れ間", "tier": 2, "method": "CC0ベイク樹冠クラスタ", "primitiveFallback": false },
    { "range": "near", "element": "林床と落葉の接地", "tier": 1, "method": "Poly Haven Forest Floor PBR + DS-011 FBX", "primitiveFallback": false }
  ],
  "iterations": [
    {
      "round": 1,
      "diagnosis": "中景の樹冠が球状で隙間が目立ち、林床が単色に見える",
      "action": "単色・入切で原因を切り分け、CC0 葉群ベイクと Forest Floor PBR へ差し替え",
      "structuralPivot": true,
      "improved": true
    },
    {
      "round": 2,
      "diagnosis": "道脇の落葉境界が直線的",
      "action": "路肩の段差と落葉ブレンド幅を広げて再撮影",
      "structuralPivot": false,
      "improved": true,
      "kept": false,
      "rejectReason": "落葉の帯を広げても露出 near 0.71 → 0.72 で揺れの範囲、三角形 +80k。§4.4 に記録",
      "cost": { "triangles": 80000, "gpuMs": null }
    }
  ],
  "metrics": {
    "buildMs": 990,
    "triangles": 1840000,
    "gpuMs": null,
    "gpuBudgetNote": "PC Player 計測待ち"
  },
  "remainingGaps": [
    "遠景の丘の霞コントラスト微差"
  ],
  "stopReason": "converged"
}
```

地表が主役の新規制作・改修では、各 `iterations` にその巡の変更後または切り分け比較の `evidenceImage` を追加し、`round` は1から順に記録する。`groundEvidence` は次を持つ。

```json
{
  "conceptSource": "Canvas書き出しの識別子、実景または生成の出所",
  "captureConditions": "地点・seed・カメラ位置と向き・画角・日照・必要に応じて天候と時刻",
  "candidateRevision": "候補のcommitまたは検証した作業ツリーを特定できる識別子",
  "playEvidence": "play/walk-result.txt",
  "terrain": { "comparisonImage": "diagnosis/terrain.png", "finding": "単色で見比べた結果と効いた形状変更" },
  "material": { "comparisonImage": "diagnosis/material.png", "finding": "同じ地形で見比べた材質差と実寸" },
  "props": { "comparisonImage": "diagnosis/props.png", "finding": "空地・群れ・接地を見比べた結果" },
  "coverage": {
    "method": "RegionMapPreview --ground-cover（seed 9）",
    "bands": [
      { "band": "near", "target": 0.55, "measured": 0.71 },
      { "band": "mid", "target": 0.45, "measured": 0.26, "belowTargetReason": "中景は塊と材質で受け持つ。次巡で群れの層を広げる" }
    ]
  }
}
```

### 5.2 検証スクリプトが拒否（FAIL）する条件

- 必須フィールド欠落、または `targetConceptImage` / `unityBeforeImage` / `unityAfterImage` のファイルが存在しない
- `references` が空（出典なき制作）
- `reusedAssets` が空（既存資産の調査・再利用を行っていない）
- `realizationMap` に `far` / `mid` / `near` のいずれかが欠けている、または `primitiveFallback: true` が正当な理由（`fallbackReason`）なしに残っている
- `iterations` が 2 巡未満（ただし `stopReason` が `"converged_round1"` かつ `remainingGaps` が空の場合のみ 1 巡を許容）
- `stopReason` が許可値（`converged`, `converged_round1`, `standalone_unaccepted`, `escalated_boundary`, `escalated_direction`, `escalated_after_pivot`）以外
- 中身の判定（2026-11-29、3件が自分の初回撮影を想定図にして通った）: `targetConceptImage` が自分の Unity 撮影（`round-`・`unity-`・`ground-` 等）か前後画像と同じ。`converged` なのに `targetAccepted`（想定図を受け入れた人と日付）が空、`metrics.gpuMs` が null、被覆が目標未満（`belowTargetReason` があっても）。満たすまでは `standalone_unaccepted` で返す
- 地表が主役の返却で、`iterations` の各巡に `kept`（真偽値）が無い、または `kept: false` に `rejectReason` が無い（戻した理由は §4.4 にも1行残す）
- `stopReason` が `escalated_after_pivot` なのに `iterations` に `structuralPivot: true` の記録がない（数値微調整だけで諦めた）

`-RequirePartsGate` 指定時（または該当欄が存在する場合）は、(1) `partsReadiness` に `objects` / `textures` / `shaders` の 3 分類（`status`: `reused` | `extracted_shared` | `built_first` | `delegated` | `not_needed`、`delegated` 時は `delegateTarget` または `packetPath`）があること、(2) `sceneModels` が空なら `sceneModelsNote` があること、(3) `remainingGaps` が 1 件以上なら `residualTasks` に 6 項目（`purpose`, `effect`, `requirements`, `currentState`, `owner`, `nextMove`）があること、(4) `index.html` が存在することを要求する（未指定時は WARN）。`nextEntrypoint`（`actor`, `summary`）で次担当も引き継ぐ。

`-RequireGroundEvidence` または `groundEvidence` がある場合は、地形・材質・Props の比較画像と所見、距離帯ごとの被覆率（`groundEvidence.coverage`：`method` と `bands[]` に `band`（`near`・`mid` 必須）・`target`・`measured`。下回る帯は `belowTargetReason` が要る。値は §3.3 の配置か画面の計測から取る）、想定図の出所、撮影条件、候補版、通常入口での操作の証跡を要求する。完成想定図と Unity 前後の画像の重複、巡の画像の使い回し（`unityBeforeImage` との重複含む）、3軸比較画像同士の使い回し、近・中景の最終画に残った `primitiveFallback: true`、1巡の返却も拒否する。既存の検証記録は従来のコマンドで開ける。通過後に比較ページを開き、地表の三つの差が縮んだか、残る差は何かを監修が判定する。

### 5.3 比較レビューページと 3D Props ライブラリの標準構築ガイドライン（全エージェント共通）

Codex・Claude・Antigravity のいずれが環境パッケージを提出する場合も、報告ページは手書きの簡易 HTML や文字列リストで済ませず、以下の標準ツール群と必須 5 要素で統一構築する。

1. **必須 5 要素（報告ページ `D:\AI-Runs\VastCore\<作業名>\index.html`）**:
   - **目標 vs 実現の視覚比較**: 「完成想定図 vs 今回実機」「変更前 vs 今回実機」の 2 本のドラッグ比較スライダー＋部位別クローズアップ 3 列比較（`package-review.json` の `cropRegions` で 3〜4 部位を自動クロップ）。
   - **項目別 目標 vs 実現度マトリクス**: `goals` 配列に各評価項目の「目指したこと・変更前・実現したこと・達成度（達成/大幅改善/一部改善/残差あり）・残る差」を記述する。
   - **全画像のクリック拡大（Lightbox）**: 参照写真・想定図・前後・クロップ・3 軸切り分け・別地点のすべてをクリックでフルスクリーン拡大（原寸/フィット切替・←/→キー・Esc）可能にする。
   - **使用モデル・Props の 3D 閲覧ライブラリ表示**: `sceneModels` 配列にスクショ内の全モデル/Props を記載し、文字列一覧ではなく接地済みサムネイル（見切れなし）とリアルタイム WebGL 3D オービットビューア（Y=0 床グリッド接地・左ドラッグ自由360°上下左右回転・右/Shiftドラッグでパン・ホイール拡大縮小・自動回転は初期OFF＋操作時自動停止・`R`視点リセット・`G`グリッド切替・`file://`でCORSなし動作）で表示する。
   - **全 Props 一覧への導線**: ページ上部と Props 節から [docs/props-inventory.html](../props-inventory.html)（全バイオーム・パッケージ別 3D ライブラリ）へリンクする。
2. **標準生成コマンド（返却前に実行）**:
   ```powershell
   # 1. 新規/更新 FBX がある場合に接地済みサムネイル＋WebGL 3D メッシュバンドルを書き出し
   python scripts/export-props-3d-library.py "C:\Program Files\Blender Foundation\Blender 5.2\blender.exe" --out "D:\AI-Runs\VastCore\props-3d"
   # 2. 全 Props バイオーム・パッケージ別 3D ライブラリ（docs/props-inventory.html）を更新
   python scripts/build-props-inventory.py --props3d "D:\AI-Runs\VastCore\props-3d"
   # 3. package-review.json から標準比較レビューページを生成
   python scripts/build-env-review-page.py "D:\AI-Runs\VastCore\<作業名>" --props3d "D:\AI-Runs\VastCore\props-3d"
   # 4. environment-readiness.json を更新し、全体進捗・導線ハブ（D:\AI-Runs\VastCore\work-hub\index.html）を再生成
   python scripts/build-work-hub.py --check && python scripts/build-work-hub.py
   ```

---

## 6. Codex / 開発担当向け Mission Packet テンプレート（環境パッケージ用）

環境パッケージの新規制作・改修を依頼する際は、以下の項目を埋めて渡す（手順の重複記述は避け、本書を参照する）。

```text
[VASTCORE MISSION]
Outcome: <対象環境>の代表区間を通常入口から開き、理想図と同構図で遠・中・近の質感と接地を確認できる状態にする
Why now: <解消する現在の見た目・構造上のボトルネック>
Scope: <対象パッケージ・メニュー・出力先 D:\AI-Runs\VastCore\<作業名>\> / 含まない: 未承認の有料アセット導入・Packages変更
Acceptance:
  - 参照写真（出典付き）・完成想定図（Canvas書き出し等）・実現手段マップ（DS-015 §3、近中景 primitiveFallback=false）
  - 通常入口からの同条件前後撮影（2地点・太陽60/38/20/10°）と操作証跡
  - 距離帯ごとの被覆率の目標と計測値（DS-015 §3.3。地被・群れ・見本の3層、間隔は目標被覆率から逆算）
  - 着手前に DS-015 §4.4 の該当行を読み、同じ条件の不採用手法を繰り返さない
  - 最低2巡の自律診断・修正（未収束なら構造ピボット1回）の記録。各巡の効果と費用（§3.4）と採否 `kept`
  - DS-015 §5.3 に従い build-env-review-page.py で比較ページ（スライダー・部位クロップ・画像拡大・3D Props ライブラリ）を生成
  - .\scripts\check-env-package-review.ps1 -ReviewDir "D:\AI-Runs\VastCore\<作業名>" -RequireGroundEvidence 通過
Risk tier: routine
Autonomy: DS-015 §4 に従い、共有資産照合→実装→診断→Round 2→必要時ピボット→機械検証→正本同期→commit/push まで自律完遂
Stop only if: 未承認の有料アセット導入・Packages変更、GPU予算前提の変更、構造ピボット後の未収束、初回の大方針分岐
Creative checkpoint: 選択済み intent と proof slice（未確定なら方向案2〜3件を先出ししつつ調査・基準撮影を進める）
Sync on close: 該当設計文書（DS-011/013/014等）、environment-readiness.json、runtime-state.md（サイズ上限厳守）
Start from: codex/vc-development-readiness-20260711, docs/02_design/ENVIRONMENT_PRODUCTION_PIPELINE.md, docs/02_design/environment-readiness.json, <該当spec>
```

### 6.2 部品調達・共通化用 Mission Packet テンプレート

景観構築の前に不足オブジェクト・テクスチャ・シェーダー、または `sample_only` 部品の共通化を切り出す場合は、以下を埋めて別セッションへ渡す。

```text
[VASTCORE PARTS MISSION]
Outcome: <対象環境>で使う <オブジェクト / テクスチャ / シェーダー> を実行時呼出可能な共有部品として揃える
Why now: 本編構築前に不足部品を先行調達し、手続き箱・重複実装を防ぐ
Scope: 対象部品と配置先（Assets/Art/Models/ / Resources/ / Scripts/RegionMap/View/） / 含まない: 本編レイアウト全面改修・有料アセット導入
Acceptance:
  - 参照実景・実寸・ピボット・LOD基準（DS-011 / DS-012）の遵守
  - scripts/check-textures.ps1 / props-3d 書き出し / docs/props-inventory.html 更新
  - environment-readiness.json の該当部品ステータスを ready へ更新し build-work-hub.py を再生成
Stop only if: ライセンス不明・Packages変更・未決の美術方向分岐
Start from: codex/vc-development-readiness-20260711, docs/02_design/environment-readiness.json, docs/02_design/ENVIRONMENT_PRODUCTION_PIPELINE.md
```
