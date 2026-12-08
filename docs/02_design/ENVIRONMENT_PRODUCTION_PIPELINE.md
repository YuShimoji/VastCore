# 環境パッケージ制作・品質収束・資産再利用パイプライン（DS-015）

- **作成日**: 2026-11-28
- **ステータス**: active（全環境パッケージ共通の制作・検証・自律収束手順）
- **対象**: 砂岩・草原・海岸・洞窟・森林/密林/自然公園・現代/中世/未来都市・道路・水・天候など、見た目を含むすべての環境パッケージ制作
- **関連仕様**: [OPERATOR_WORKFLOW.md](../OPERATOR_WORKFLOW.md) / [REPO_LOCAL_RULES.md](../REPO_LOCAL_RULES.md) / [DS-011 Props カタログ](ENVIRONMENT_PROPS_CATALOG_SPEC.md) / [DS-012 テクスチャパイプライン](TEXTURE_PIPELINE_SPEC.md) / [DS-013 水環境](COASTAL_WATER_SPEC.md) / [DS-014 自然地形](NATURAL_ENVIRONMENT_PACKAGES_SPEC.md) / [DS-016 3D空間表現技術](SPATIAL_RENDERING_TECH_SPEC.md)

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
4. `delegated`（建物キット・複数 FBX/LOD・新規 PBR セットなど重い部品不足は、自セッションで手続き箱へ逃げず [Mission Packet](../OPERATOR_WORKFLOW.md#supervisor-to-developer-mission-packet) で §6 の Track A へ割り振る）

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
| **実写スキャン岩・劣化デカール** | `Assets/Art/Models/NAT/nat_scan_*`（7種）、`Assets/Art/Textures/DEC/`（10種）、`scripts/asset_kit_batch.py` | CC0 スキャン岩（実寸・底面ピボット・LOD0 へ法線ベイク）と DBuffer デカール。表に1行足して再実行すると取得から .meta・出所記録まで揃う | 海食崖・露頭・河岸・林床、路面と壁の劣化 |

### 2.2 有料アセットの扱い（標準では導入しない）

`C:\Users\PLANNER007\Unity_Rendering_Assets_2026-11-26.csv` にある所有済み有料アセットは、**標準の制作経路では導入しない**。環境表現（植生・岩・水面・道路・街路）は、公開資料・CC0 素材（Poly Haven / ambientCG 等）と Blender ベイク・既存シェーダーで git 完結に再現する。有料アセットの調査は手法・構成の参照に留め、導入は `Weather Maker` のように基盤の自作コストが極端に高く、本人が明示的に採用を指示した場合に限る。

### 2.3 制作方式の選択と制作能力の蓄積

Tier は「どこから持ってくるか」、本節は不足した部品を「どう作るか」を決める。方式の語彙（`M-*`）・操作手段（`IF-*`）・物体群ごとの既存技術と成熟度・実測・再生成手順の正本は [`environment-readiness.json`](environment-readiness.json) の `productionCapabilities`（`build-work-hub.py --summary` の [7]）。複数方式の組合せは方式を並べて表す。

- **依頼の受け方**: 本人は参考画像と言葉で景観を依頼する。部品の抽出、距離帯の要求品質（§3.1）、既存資産・既存技術との照合、方式と操作手段の選択はエージェントが行い、部品ごとの方式を本人に選ばせない。`realizationMap` の実現手段に Tier と方式 ID を書く。
- **方式と操作手段を分ける**: 造形原理と MCP・CLI・Python API・GUI 等の操作手段を分ける。再利用する技術は、編集・再生成・派生ができるよう、Python、Geometry Nodes、編集可能な `.blend`、Modifier Stack、部品ライブラリ、構造化レシピ、Unity Editor Tool など用途に合う形で保存し、出所記録から辿れるようにする。
- **選び方**: 一点物・少数は再利用→取得（必要なら派生）を先に検討する。既存技術で要求品質を満たし、加工・統合までの総費用を抑えられる場合は、少数でも独自生成や部品組立を選べる。同系統を多数、または2パッケージ以上で要るものは既存の生成技術に引数・変種を足す。形が読めない距離帯と大量配置は表現の代替（§3.1・DS-016）を先にする。判断には台帳の `standardRoute`・`limits`・`gaps` と実測を使い、測っていない時間・品質は「未計測」と書く。
- **自然岩の試作**: 製品の近景には §6 の実写スキャン規制を適用し、低品質な数式造形で代用しない。独立した能力開発・比較ではプロシージャル生成、破砕、侵食、画像補助造形を試作できる。製品採用は実物の品質比較に基づき判断する。
- **外部技術と外部依存**: ローカルで動くライブラリ・アルゴリズム・CC0 素材は使ってよい。有料・クラウドの生成（Image-to-3D、BlenderMCP の `generate_3d` 等）は標準経路にせず、§2.2 と同じく本人の指示がある場合だけ使う。画像はシルエット・高さ・変位・投影・比率の読み取り（画像補助造形）と、Visual Hull・深度・写真測量（画像からの復元）を分けて扱う。
- **制作ループと能力開発の境界**: 既存スクリプトへの引数・変種・取得の行・取り込み設定の追加は制作ループ（§4・§6）の中で済ませる。新しい生成スクリプト・部品ライブラリ・方式比較が要る不足は、`residualBacklog` に1件起票して能力開発として分け、制作は台帳の代替経路で続ける。能力開発を終えたら該当の物体群だけを書き換える（全資産の遡及記入・再監査はしない）。

---

## 3. 着手前設計：理想図→実現手段マップ（Visual-to-Asset Decomposition）

コードを書く前に、**「理想図に描かれたリアルさを、Unity 内で具体的にどの資産と技術で出すか」**を距離帯ごとに分解する。これを省略して実装に入らない。

### 3.1 距離帯ごとの支配要因（やってはいけない代替）

| 距離帯 | 画を決める支配要因 | 効かない力押し（禁止パターン） |
|---|---|---|
| **遠景（150 m〜）** | シルエット・大きな塊の明暗・大気霞の段差。地面の下草や落葉は床の焼き込み色 | 遠景に細かな高ポリ植生やノイズテクスチャを貼る／近景の株を拡大して遠くまで撒く |
| **中景（60〜150 m）** | 数 m〜数十 m の構造（段・割れ目・群落の塊・建築ボリューム）＋大周期の材質・影 | 地面に緑や茶色を塗って植生や岩の代わりにする／同じ形の等間隔反復 |
| **近景（0〜60 m）** | 実寸 PBR 材質（法線・粗さ・AO）・実形状の FBX/ベイク葉群・接地スカート・小礫/落葉の遷移 | C# の頂点カラー単色メッシュ、UV なし Box/Tube/球の合成でリアル調を狙う／1株の草板を45〜90°ずらして同じ根元で交差させる（短草・見下ろしで十字・X に見える。風向きを揃えても消えない。TD-032）／受入済みの方式を、成立条件（草丈・密度・地表・視点）を確かめずに別環境へ転用する |

### 3.2 実現手段マップ（実装前チェック表）

各環境パッケージの着手時、最低限以下の列を埋めて `package-review.json` の `realizationMap` に記録する。

| 距離帯 | 理想図で読めるべき要素 | 実現手段（Tier 1〜3 と §2.3 の方式 ID） | 使う資産・シェーダー・素材 | リスク（乖離しやすい点） |
|---|---|---|---|---|
| 遠 | 例：岬と入り江の輪郭、奥行き霞 | Tier 1: 高さ場 + `RegionAtmosphere.hlsl` | 既存高さ場・霞シェーダー | 遠景のコントラスト過多 |
| 中 | 例：樹冠の群落と切れ間、崖の節理 | Tier 2: CC0 樹冠カード/FBX 群落 | Poly Haven / Blender ベイク | 単調な球体・反復配置 |
| 近 | 例：落葉・小礫・濡れ岩の接地 | Tier 1+2: 既存 PBR + DS-011 FBX | `Surfaces/` + `NAT`/`RUB` FBX | 浮き・継ぎ目・テカリ過多 |

- **プリミティブ／単色・Albedo単枚禁止ゲート（[DS-016](SPATIAL_RENDERING_TECH_SPEC.md) §4）**: `realizationMap` の近景・中景に「C# 頂点カラー単色メッシュ」「UV・PBR なしの Box/Tube 合成」「法線・粗さ・AO を欠いた Albedo 単枚／Lambert 塗り」を残してはならない。テクスチャ張替えとフルPBR配線（`T1-PBR`）、Height Blend（`T7-HEIGHTBLEND`）、Biplanar（`T6-TRIPLANAR`）、接地・ウェザリング（`T9`/`T10`）はユーザーの指示を待たず自律必須とする。さらにユーザーの語彙外の有効技術（近景 `T4-POM`、デカール `T8-DECAL`、指向性バウンス `T11-BOUNCE`、窓 `T14-INTERIOR`、Trim Sheet `T15-TRIMPROC` 等）を DS-016 §3 から選定・提案し、`package-review.json` の `spatialTech`（採用技術ID配列）と `proactiveTechProposals`（次段提案1〜2件）に記録する。
- **地表の区分**: 地面が主役の場面では、完成想定図の「通路や裸岩など意図して空ける面」「地形に沿って連続する地被や底質」「岩・草株・倒木がまとまる箇所」を同じ代表区間に示す。斜面、段差、低所、土や礫がたまる側を決め、地形・材質・Props が同じ境界を読めるようにする。近景で使う資産は、出所と実寸が分かる接地画で照合し、足りない役だけ素材を追加する。

### 3.3 被覆率の予算（地表を埋める散布）

2026-11-28 に計測したまばらさの原因（3つ）は [履歴](../archive/REGION_MAP_EXPLORATION_HISTORY.md) の「2026-11-29 文書の容量のために正本から移した行（区間A）」へ原文のまま移した。

- **役を3層に分ける**: 地被（地面を連続して隠す低い株・礫・落葉。被覆の大半を受け持つ）、群れ（シダ・低木・岩の塊。空地とまとまりの形を作る）、見本（目を引く個体）。地被が無い近景を、見本の数を増やして埋めない。
- **間隔は目標から逆算する**: 距離帯ごとの目標被覆率 c と、1株が上から隠す面積 A（`RegionGroundCover.HiddenArea` = 届く半径の円 × 充填率）から、独立配置の割合 `λ = -ln(1 - c) / A`（`RateFor`・`SpacingFor`）で間隔を決める。場所ごとの差は c の場（パッチ・群落・通路際で下げる）で付け、採用確率は `ln(1 - c) / ln(1 - c_max)` にする。
- **形は充填率で選ぶ**: 地被の株は投影円の6割以上を隠す（林床の `FloorCover` は外周9枚＋内側4枚で0.72）。色は床に寄せ、大きな平面の反復を避ける。色と形を別々に試し、株元と葉先の重なりを歩行目線で見る。
- **2D 被覆率と 3D ボリュームの分離**: 上から見た被覆率（`ground-exposure`）は地面露出防止の下限であり、歩行目線の立体ボリューム（高さ・層の厚み・シルエット）の代替にしない。水平下敷きや細線の増量で数値だけ上げず、歩行目線で基準物（柵・岩・人物丈）に対する立ち上がり高さと、アセット単体の実充填率・制作手法（Blender Cycles / 実 PBR。旧 UV 枠内の簡易 2D ラスタライズで代用しない）を合わせて確認する。
- **目安**: 近景（0〜30 m）の通路以外で、林床 0.55 以上、密林 0.65 以上、草地 0.8 以上。意図して空ける面（通路・裸岩・水際）は c の場で0にし、計測から外す。中景は塊のつながりと材質で受け持ち、数値は記録して差を残す。
- **計測（配置）**: 林は `dotnet run --project tools/RegionMapPreview -c Release -- --seed <n> --ground-cover --out <任意>` で、上から見た距離帯ごとの被覆率と裸地の割合（隠れる割合 25% 未満のマス）を出す。数え方は `RegionGroundCover.Measure`（届く円 × 充填率、重なりは `1 - Π(1 - fill)`）。近景の下限は EditMode テスト `Woodland_FloorCoverHidesMostOfTheNearGroundButLeavesTheTrailOpen` で固定する。
- **計測（画面）**: 撮影の入口に `-groundExposure true`（`region-woodland.ps1 -GroundExposure`、`region-map.ps1 -GroundExposure`）を付けると、`RegionTerrainViewMenu.Capture` で撮る各視点について、同じフォルダの `ground-exposure.csv` に距離帯ごとの地面の画素・露出画素・被覆を書く（`RegionGroundExposure`）。地面（`RegionTerrain`・`RegionDryCreekGround`・`Road Margin` のシェーダー）を距離入りの印で描き、植生・Props あり／なしの2回の描画を比べる。傾き 44° を超える面は除く。通路・砂浜・岩棚のような意図して空ける面も地面として数えるため、目標は視点ごとに決め、差の理由を `belowTargetReason` に書く。草原の区画のように描画の直前に作られる物は、計測の前に1回描画してそろえる。
- **中景**: 近景の株を遠くまで同じ大きさで置かない。林床は 40〜135 m で株を2倍にし、1 m² あたりの数を約4分の1にした同じ目標の環（`ScatterFloorRing`）で続ける。

- 2026-11-28 の各環境適用例（温帯林・密林・草原・海岸）と三角形数の記録は [履歴](../archive/REGION_MAP_EXPLORATION_HISTORY.md) へ移した。

- **遠景（150 m 以遠）**: 下草は床の焼き込み色（`BakeForestFloor`）で受け持つ。同じ `FloorCoverTarget` の分布で樹冠の下を暗くし、46 m 以内は塗らず 110 m まで半分、135 m 以遠で全量にして環の境目を出さない。形の被覆の計測（§3.3 画面）には床色は出ないため、遠景は画で判定する。株を遠くまで増やす案と樹木のインポスターは §4.4 のとおり不採用。

### 3.4 費用対効果の確認（足す前・最適化する前）

- **効いている要因を先に測る**: 散布・形状・LOD を足す前に、その距離帯の画を決めている要因（§3.1）と、詰まっている資源を確かめる。地面の画素が約0.5 m を超える距離では、形を足すより材質の色で受け持つ。
- **変更ごとに効果と費用を並べる**: 各巡の効果（被覆率・露出・輪郭）と費用（三角形・描画時間・テクスチャメモリ）は `iterations[].cost` に書く。効果が計測の揺れの範囲か費用に比べ小さければ戻し（`kept: false`）、§4.4 に理由を1行で残す。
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
- **同一指摘 2 回での強制リセット**: 同じ見た目上の不満（ボリューム不足・質感差・想定図乖離）が微調整で 2 回連続して解消しない場合（または本人から同趣旨の差し戻しを 2 回受けた場合）、既存アセット・既存描画構造を保ったままの延命を禁止し、アセット再制作＋描画方式の置換（構造ピボット）へ切り替える。
- **部分的肯定の解釈**: 「今の足元を保ちつつ〜」のような部分的肯定は「見た目の結果」の維持であり、旧アセット・旧 UV 枠・旧メッシュ構造を凍結する制約として扱わない。
- **独立した視覚チェック**: 提出前に実装文脈と切り離した目で想定図と実機の 3 視点（歩行・見下ろし・近接）を原寸比較し、想定図にあって実機で消えた要素（小道・稜線・高さ・影）を列挙する。長大セッションで同一問題が続く場合は、新セッションまたは別視点レビューへ切り替えて評価する。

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

- **入口と撮影**: 通常の Unity メニュー／探索入口から開き、既存の Play Mode 自動撮影を使う。[検収の区分](../OPERATOR_WORKFLOW.md#capture-and-input-acceptance) に従う。
- **比較条件**: 前（HEAD または Round 1）と後（最終版）で、カメラ位置・FOV・seed・太陽高度・天候・波/風の時刻を完全一致させる。
- **完成想定図と候補の識別**: Canvas から出した画像は元の図に対応する書き出しを使い、Canvas のリンク・版または書き出し情報を残す。実景・別途生成した図も出所を明示する。Unity 側は基準版と候補版の識別子を記録し、想定図と構図に差がある場合は比較できる区間を示す。
- **比較ページ**: `D:\AI-Runs\VastCore\<作業名>\index.html` に、出典付きの実景・想定図・Unity 前後・通常入口・目標と実装の対応・部位の拡大・全モデル・構築時間／三角形数／GPUを載せる。`python scripts/build-env-review-page.py <作業フォルダ>` で `package-review.json` から生成。Props のバイオーム・パッケージ別一覧 [props-inventory.html](../props-inventory.html) は `python scripts/build-props-inventory.py` で更新。

### 4.4 検証済みの判断（着手前に読む・同じ試行を繰り返さない）

同条件では繰り返さない。表の正本は [`environment-readiness.json`](environment-readiness.json) の `testedDecisions`（採否・条件・数値・再検討の条件を各1件。容量のために履歴へ移さない）。`kept: false` は返却前に1件足す。着手時は `python scripts/env_look_preflight.py round0 <review_dir> --keywords <tag>` が該当件を表示する（DS-016 §4.4）。2026-11-29・11-30 に [履歴](../archive/REGION_MAP_EXPLORATION_HISTORY.md) へ移した16行は 2026-11-30 に同じ台帳へ戻した。

旧経路の `AdvancedPrimitiveLODSystem` は凍結中で、地域の場面では使わない。

---

## 5. 機械検証ゲート（`package-review.json` と検証スクリプト）

環境パッケージの返却前・commit 前に、レビューディレクトリ（`D:\AI-Runs\VastCore\<作業名>\`）へ `package-review.json` を出力し、以下を実行して通過させる。

```powershell
.\scripts\check-env-package-review.ps1 -ReviewDir "D:\AI-Runs\VastCore\<作業名>" -RequirePartsGate -RequireSpatialTechGate -RequireCodeAndVisualAudit
# 地表が主役・部品先行の新規制作・改修の返却
.\scripts\check-env-package-review.ps1 -ReviewDir "D:\AI-Runs\VastCore\<作業名>" -RequireGroundEvidence -RequirePartsGate -RequireSpatialTechGate -RequireCodeAndVisualAudit
```

### 5.1 `package-review.json` スキーマ契約

必須キー（`packageId`, `specPath`, `entryMenu`, `references`, `targetConceptImage`, `unityBeforeImage`, `unityAfterImage`, `reusedAssets`, `realizationMap`, `partsReadiness`, `spatialTech`, `proactiveTechProposals`, `round0Preflight`, `imageMetrics` v2, `qualityBaseline`, `iterations`, `metrics`, `remainingGaps`, `residualTasks`, `stopReason`, 地表主役時の `groundEvidence`）の実行契約は `scripts/check-env-package-review.ps1` が検証する。2026-11-28 版の JSON 記入例全文は [履歴](../archive/REGION_MAP_EXPLORATION_HISTORY.md#2026-12-01-3トラック体制への更新と容量整理で-ds-015-から移した行原文のまま) へ原文のまま移した。

### 5.2 検証スクリプトが拒否（FAIL）する条件

- 必須フィールド欠落、または `targetConceptImage` / `unityBeforeImage` / `unityAfterImage` のファイルが存在しない
- `references` が空（出典なき制作）
- `reusedAssets` が空（既存資産の調査・再利用を行っていない）
- `realizationMap` に `far` / `mid` / `near` のいずれかが欠けている、または `primitiveFallback: true` が正当な理由（`fallbackReason`）なしに残っている
- `iterations` が 2 巡未満（ただし `stopReason` が `"converged_round1"` かつ `remainingGaps` が空の場合のみ 1 巡を許容）
- `stopReason` が許可値（`converged`, `converged_round1`, `standalone_unaccepted`, `escalated_boundary`, `escalated_direction`, `escalated_after_pivot`）以外
- 中身の判定（2026-11-29、3件が自分の初回撮影を想定図にして通った）: `targetConceptImage` が自分の Unity 撮影（`round-`・`unity-`・`ground-` 等）か前後画像と同じ。`converged` なのに `targetAccepted`（想定図を受け入れた人と日付）が空、`metrics.gpuMs` が null、被覆が目標未満（`belowTargetReason` があっても）。満たすまでは `standalone_unaccepted` で返す
- 地表が主役の返却で、`iterations` の各巡に `kept`（真偽値）が無い、または `kept: false` に `rejectReason` が無い（戻した理由は `testedDecisions` にも1件残す）
- `stopReason` が `escalated_after_pivot` なのに `iterations` に `structuralPivot: true` の記録がない（数値微調整だけで諦めた）
- `kept: false` が 2 巡以上あるのに `structuralPivot: true` が無い場合、および `-RequireGroundEvidence -RequirePartsGate` かつ `converged` で `groundEvidence.volumeCheck`（歩行目線の基準物に対する高さ・厚み・アセット実体所見）が欠ける場合は FAIL

`-RequirePartsGate` 指定時（または該当欄が存在する場合）は、以下の 5 条件を要求する（未指定時は WARN）：
(1) `partsReadiness` に `objects` / `textures` / `shaders` の 3 分類（`status`: `reused` | `extracted_shared` | `built_first` | `delegated` | `not_needed`、`delegated` 時は `delegateTarget` または `packetPath`）があること。
(2) `spatialTech`（[DS-016](SPATIAL_RENDERING_TECH_SPEC.md) の技術 ID 配列。基本 `T1-PBR` を含み、Albedo 単枚・Lambert のみの放置を禁止）と `proactiveTechProposals`（語彙外の次段 3D 技術提案 1〜2 件：`techId`, `target`, `benefit`, `cost`）があること。
(3) `sceneModels` が空なら `sceneModelsNote` があること、(4) `remainingGaps` が 1 件以上なら `residualTasks` に 6 項目（`purpose`, `effect`, `requirements`, `currentState`, `owner`, `nextMove`）があること、(5) `index.html` が存在すること。`nextEntrypoint`（`actor`, `summary`）で次担当も引き継ぐ。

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

## 6. 3トラック分離・データ駆動パイプライン規約（2026-12-01 刷新）

従来の「1セッションが C# メッシュ造形・モデリング・シェーダー・コールドバッチ撮影を直列で抱える」方式を廃止し、全環境パッケージ制作を以下の **Track A ∥ Track B → Track C** に分離する（旧 2026-11-28 版テンプレート全文は [履歴](../archive/REGION_MAP_EXPLORATION_HISTORY.md#2026-12-01-3トラック体制への更新と容量整理で-ds-015-から移した行原文のまま)、実行用 Prompt は `D:\AI-Runs\VastCore\kickstart-overhaul-20261130\`）。

- **モデル・トークン上限**: 作業担当のモデル上限は Claude `claude-sonnet-5-5`（effort `high`、走査・集計は `haiku`）または Codex `high` とし、150k〜200k トークンで分割する（Opus 5.5 による多巡撮影ループは禁止）。
- **Track A（共有 Asset Kit 工場・Unity 起動禁止）**:
  - Blender 5.2 と Python（`scripts/asset_kit_batch.py`）のみで `Assets/Art/Models/`・`Assets/Art/Textures/` に実寸等方スケール・底面ピボット・LOD0/1・PBR 4枚（Albedo/NormalGL/Roughness/AO）を一括整備する。
  - 製品向けの自然岩・露頭は **100% CC0 実写スキャン由来** とし、`primitive_cube_add` × `voronoi` 等の数式造形による代用を禁止する（比較試作は §2.3）。
  - 納品前に必ず `python scripts/env_asset_kit_preflight.py <dir> --render [--natural]`（1.70 m 基準棒付きクレイ検品シート・軸整列率検査）と `scripts/check-textures.ps1` をエラー 0 で通す。`Assets/Scripts/` と `.shader` は触らない。
- **Track B（共有 Look & Scatter Rig）**:
  - 共通の `RegionEnvironmentPackageMenu`、`RegionPackageDecal`、`RegionPackageGrassScatter`、`RegionPackageEcology`（`layout.json` の `ecology` で地域の地面と生態の層をゲーム内のチャンクと同じ関数から作る。素材は `environment-props-catalog.json` の `biomeTags`・`ecologyRole` で層のプールに入る）、および共有シェーダー（Forward+ `_CLUSTER_LIGHT_LOOP` 必須、3層 Height Blend、`ClearAfternoon` 設計値＋遠景雲）のみを整備する。`Assets/Art/Models/` は触らず Track A と並列実行する。
- **Track C（C# ゼロ `layout.json` 組立・上限 2 巡ハードキャップ）**:
  - **新規 `.cs` / 新規 `.shader` 作成禁止**: パッケージ固有の `new Mesh` ビルダーや専用シェーダーを作らず、`Assets/Art/EnvironmentPackages/<Id>/layout.json` と共通 `RegionEnvironmentPackageMenu` のみで組む。
  - **30 m 空中切断・`URP/Unlit` 写真看板・非一様引き潰し禁止**: 地形と水面は外周（180〜300 m）まで連続させ、手前 35 m に高密度部品を集中させる。スキャン資産の `scaleXYZ` 最大/最小軸比は `1.25` 以内（エンジン上限 `1.35`）とする。
  - **高速確認と 2 巡上限**: 開いた検証 Editor への `unity recompile` と `-environmentQuickReview true`（`ground-38.png` 1枚）で回し、各巡で `env_look_preflight.py compare`（`detailGap`）と `scripts/env_package_code_audit.py` の両方を実行する。**2 巡で `below` が残る要素はシーン側での座標微調整を即停止し、不足部品仕様を Track A へ差し戻す。**
  - 候補モデルの比較・原因切り分けの反復: `python scripts/model_trial_loop.py guide`
  - 返却時は `check-env-package-review.ps1 -RequireGroundEvidence -RequirePartsGate -RequireSpatialTechGate -RequireCodeAndVisualAudit` を通過させる（`-RequireSpatialTechGate` 指定時は `env_package_code_audit.py` が自動実行される）。
