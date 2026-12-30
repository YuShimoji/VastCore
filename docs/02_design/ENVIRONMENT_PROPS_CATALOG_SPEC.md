# 環境用 Props カタログ・制作基準・バリエーション設計仕様 (DS-011)

- **作成日**: 2026-11-27
- **ステータス**: active (設計・3Dアセット制作基準)
- **上位仕様**: [SSOT_WORLD.md](../SSOT_WORLD.md)
- **関連仕様**: [REGION_TERRAIN_LOOK_SPEC.md](REGION_TERRAIN_LOOK_SPEC.md) / [REGION_SURFACE_MATERIALS_SPEC.md](REGION_SURFACE_MATERIALS_SPEC.md) / [SP018_PARAMETRIC_VARIATION_SPEC.md](SP018_PARAMETRIC_VARIATION_SPEC.md) / [BUILDING_DEFINITION_SPEC.md](BUILDING_DEFINITION_SPEC.md) / [BUILDING_STRUCTURE_INVENTORY.md](BUILDING_STRUCTURE_INVENTORY.md) / [DS-019 全アセット図鑑・経緯データ化](ASSET_ENCYCLOPEDIA_AND_PROVENANCE_SPEC.md)
- **機械可読データ**: [environment-props-catalog.json](environment-props-catalog.json)（横断展開・提案経緯検査は [asset-encyclopedia.json](asset-encyclopedia.json) / `scripts/check_proposal_provenance.py`）

---

## 1. 目的と現状ギャップ

VastCore には大型建築やプリミティブ地形生成の枠組み（[BUILDING_STRUCTURE_INVENTORY.md](BUILDING_STRUCTURE_INVENTORY.md)）、3D砂岩景観の転石（[RegionRockField](../../Assets/Scripts/RegionMap/Core/RegionRocks.cs)）・植生4種（[RegionPlantField](../../Assets/Scripts/RegionMap/Core/RegionPlantField.cs)）はあるが、**環境中景〜近景の複雑性を担う環境 Props の体系・リスト・バリエーション基準**が存在しなかった。

本書は、外部の環境アセット体系（Quixel Megascans / Fab の環境キット、Skyrim Creation Kit の分類および Base Object Swapper・SMIM 等のバリエーション手法、AAA 3Dゲームのプロップ制作標準）を構造面で分析し、VastCore の世界観（砂岩・自然地形／古代遺構／中世〜現代〜未来の都市・拠点・産業施設）で迷わず 3D アセットを制作・配置できる**分類体系・技術基準・バリエーション設計・データ定義**を確定する。

> **境界**: [INVARIANTS.md](../INVARIANTS.md) に従い、参照元の固有名・画面意匠は複製せず、分類設計・モジュール化・差分展開の仕組みだけを適用する。

---

## 2. 外部体系の調査分析と VastCore への適用方針

### 2.1 Quixel Megascans (Fab) パッケージ体系の分析

Megascans 系（Medieval Village / Roman Ruins / Quarry / Industrial 等）では、単発の小道具を並べるのではなく、**1テーマにつき4層を1セット**で揃えることで接地感と密度を両立している。

| 層 | Megascans での構成要素 | 役割 | VastCore での対応 |
|---|---|---|---|
| 1. Structural Assemblies | 壁片・柱・梁・階段・配管・レール | 空間の骨格と導線を作る | `STR`（構造・境界・導線）＋ モジュラー建築キット |
| 2. Hero / Standard Props | 木箱・樽・荷車・機械・家具・コンテナ | 場所の用途と生活・産業痕を示す | `CNT`（容器）/ `MAC`（設備）/ `SET`（拠点・生活） |
| 3. Debris & Rubble | 瓦礫山・煉瓦片・木片・砂利塊・倒木 | 構造物の足元を隠し、自然地形と繋ぐ | `RUB`（瓦礫・崩壊）/ `NAT`（自然近景補完） |
| 4. Atlases & Decals | 枯葉・草株・紙屑・ひび割れ・汚れ・水染み | テクスチャの繰り返しと直線の境界を消す | 地面混合・TopDust・デカール/スカート補完 |

### 2.2 Skyrim Creation Kit / Mod パッケージ体系の分析

Skyrim（Creation Kit + SMIM + Ruins Clutter Improved + Base Object Swapper 系）は、広大なオープンワールドで負荷を抑えつつ手置きと自動配置の両面で密度を出すため、以下の3原則を採っている。

1. **挙動・衝突クラスによる分離**:
   - `Static`（建築・大型瓦礫・背景岩: 物理計算なし・バッチング最優先）
   - `MovableStatic` / `Interactive`（揺れる鎖・荷車・開く箱・破壊片: 必要箇所のみ個別制御）
   - `Container` / `Landmark`（木箱・樽・遺物匣・祭壇: 探索・発見の対象になり得る要素）
   - `Clutter`（皿・工具・小石・骨: 物理爆発を防ぐため原則 Static 複合塊として扱う）
2. **Base Object Swapper (BOS) 型の同ID異形展開**:
   - 配置側には論理名（例: `cnt_crate_wood`）だけを置き、生成・配置時に地域・時代・状態に応じて「健全／破損／蓋開き」「材質違い」「中身溢れ」を確率テーブルで差し替える。
3. **Clutter Layering（3段の接地レイヤー）**:
   - 大型構造物（Macro）の周囲に中型 Props（Meso）を寄せ、足元を瓦礫・土砂・小礫スカート（Micro）で埋めることで「地面に刺さった箱」を防ぐ。

### 2.3 VastCore への統合方針（4つの柱）

1. **「単体完成品」ではなく「キット単位」で制作する**: Crate を1個作るときも「本体＋蓋＋補強板＋破損片（スプリント）」を同一テクスチャ・トリムシート上で組む。
2. **全 Props に同じランダムを掛けない**: 人工物（Crate・壁・柵）は**接地・直交・積み上げ整合**を保ったうえで「組み方・損傷・材質」を変え、自然物・瓦礫（Rubble・岩塊）は**広がり方・埋没深度・傾き・疎密**を変える。
3. **既存パイプラインへの直結**:
   - [SP-018](SP018_PARAMETRIC_VARIATION_SPEC.md) の `ScaleRange` / `RotationMode` / `PositionJitter` / `MaterialVariants` / `ChildToggleGroups` をそのまま Props バリエーションの第1層として使う。
   - [SP-019](BUILDING_DEFINITION_SPEC.md) の `StructureTagProfile` と同じフラットタグで時代・用途・バイオーム親和度を記述する。
   - [REGION_SURFACE_MATERIALS_SPEC.md](REGION_SURFACE_MATERIALS_SPEC.md) の砂塵・湿り気・鏡面抑制（乾いた材質は鏡面弱め）を共有し、3D砂岩地形上で浮かないようにする。

---

## 3. 3Dアセット制作技術基準（迷わないための統一規格）

3Dモデリング・UV・Unity 取込時に毎回判断がぶれないよう、数値基準を以下に固定する。詳細は [environment-props-catalog.json](environment-props-catalog.json) の `technicalStandards` を正本とする。

### 3.1 スケール・グリッド・ピボット規則

| 区分 | スケール基準 | ピボット（原点）位置 | 接地・埋没ルール |
|---|---|---|---|
| **積載・直立 Props**（Crate, Barrel, Drum, Chest, Furniture） | 1 unit = 1 m。外寸は `0.25m` / `0.5m` / `1.0m` のモジュール倍数（例: Crate `1.0×1.0×1.0m`, `0.5×0.5×0.5m`） | **底面中心** `(0, minY, 0)`。Z+ または X+ を正面に統一 | 傾いた地形でも直立〜最大 `6°` 追従。足元埋没は `0〜0.03m` |
| **モジュラー構造片**（Wall, Pillar, Fence, Pipe, Rail） | 幅 `1.0 / 2.0 / 4.0m`、高さ `1.0 / 2.0 / 3.0m` のグリッド整合 | **底面の接合端**または**底面中心**（キット内で統一） | 壁下端に `0.15m` の基礎スカートを持たせ斜面浮きを防止 |
| **瓦礫・破片塊**（Rubble Pile, Debris Cluster, Scree） | 塊径 `1.0〜6.0m`、小破片 `0.15〜0.8m` | **重心直下の接地平面** `(centerX, contactY, centerZ)` | 傾斜面追従最大 `28°`。下面に `0.08〜0.20m` の埋没スカート必須 |
| **自然補完**（Stratified Boulder, Driftwood, Pebble Cluster） | `0.2〜8.0m`（既存 `RegionRockField` の `0.2〜9m` と連続） | **重心直下の底面 10〜20% 上方**（斜面に深く刺せる位置） | 地表への埋没 `15〜35%` を前提に底面メッシュも閉じる |

- [海岸の砂利と短草](../../Assets/Prefabs/CoastalVerge/nat_coastal_verge.prefab) は Y=0 に接地し、+Z は進行方向、+X は法面側。接線に沿わせて間隔と向きを変える。

### 3.2 テクセル密度・UV・シェーダー方針（Unity URP / Linear）

- **テクセル密度目標**:
  - **Tier S（近景小物 `<0.8m`）**: `512 px/m`（トリムシートまたは 1K/2K アトラス共有）
  - **Tier M（標準 Prop `0.8〜3.0m`）**: `512 px/m`（主役は固有 1K〜2K、量産品は 2K トリムシート共有）
  - **Tier L（大型瓦礫・構造モジュール `3.0〜8.0m`）**: `256 px/m`（2K タイリング材質＋頂点カラー/マスク）
  - **Tier XL（巨大遺構・ランドマーク `>8.0m`）**: `128 px/m`＋World/Triplanar 詳細マスク
- **マテリアル・色空間**:
  - プロジェクト設定は **Linear**（`2026-11-27` 確定）。アルベドの暗部は sRGB `30〜40`（Linear `0.015〜0.025`）を下回らない。
  - **環境順応シェーダー入力（推奨）**: 全 Props 共通で上面マスク（`WorldNormal.y`）による**砂塵・雪・苔の堆積（Top Layer）**と、接地近傍（`LocalY < 0.25m`）の**土砂なじませ（Ground Skirt Blend）**を受け取れる設計にする。

### 3.3 LOD・ポリゴン数・コライダー基準

| Tier | 代表サイズ | LOD0 三角形目安 | LOD1 / LOD2 比率 | カリング距離目安 | コライダー方針 |
|---|---|---|---|---|---|
| **S (Micro)** | `0.1〜0.8m` | `150〜1,200` | `50% / なし` | `40〜80m` | 装飾破片は **Collider なし**。容器のみ Box/Capsule |
| **M (Standard)** | `0.8〜3.0m` | `800〜4,000` | `50% / 20%` | `120〜250m` | Simple Box / Capsule（積み上げ対象は外寸に厳密一致） |
| **L (Large)** | `3.0〜8.0m` | `2,500〜10,000` | `45% / 15%` | `350〜800m` | 複数 Box 複合 または 128〜256 tris Convex Hull |
| **XL (Landmark)** | `>8.0m` | `8,000〜30,000` | `45% / 15% / 5%` | `1,500m〜` | 歩行可能面のみ専用低ポリ MeshCollider、他は Box 複合 |

---

## 4. 環境 Props 体系化リスト（全7ドメイン・38原型アセット）

VastCore の現行3D景観（砂岩・乾燥地）と今後の展開予定（古代遺構／中世集落／現代工場・基地・都市／未来施設）を過不足なく覆うため、**7ドメイン・38原型アセット**（P0:17 / P1:10 / P2:11）に体系化する。各アセットの完全な数値パラメータ・タグ・材質・確率は [environment-props-catalog.json](environment-props-catalog.json) に定義する。

| ドメイン | 対象領域 | 代表ID | 優先度(P0:砂岩/探索基礎, P1:遺構/拠点, P2:都市/産業) |
|---|---|---|---|
| **NAT** | 自然近景補完 | `nat_sand_drift`, `nat_stratified_slab`, `nat_pebble_cluster`, `nat_dry_root_log`, `nat_cliff_overhang_cap` | P0（既存 `RegionRockField` の多面体岩を補う層状岩・吹きだまり・流木） |
| **RUB** | 瓦礫・崩壊 | `rub_stone_rubble_pile`, `rub_masonry_blocks`, `rub_concrete_debris`, `rub_wood_splinters`, `rub_scrap_metal_pile` | P0〜P2（構造物の根元・崖下・廃墟の接地境界を馴染ませる要） |
| **STR** | 構造・境界 | `str_ruin_pillar`, `str_ruin_wall_segment`, `str_stone_stair_slab`, `str_wooden_fence`, `str_metal_barricade`, `str_scaffold_frame`, `str_utility_pole` | P0〜P2（導線・視線誘導・遮蔽・通行制御） |
| **CNT** | 容器・積荷 | `cnt_wood_crate`, `cnt_metal_cargo_container`, `cnt_wood_barrel`, `cnt_steel_drum`, `cnt_fabric_sack`, `cnt_supply_pallet`, `cnt_relic_chest` | P0〜P2（時代別・材質別・組み方別の差異が最も効く補給/探索群） |
| **MAC** | 設備・機械 | `mac_field_generator`, `mac_pipe_module`, `mac_antenna_relay`, `mac_ore_cart_rail`, `mac_solar_array` | P1〜P2（工場・基地・採掘場・現代/未来拠点の説得力） |
| **SET** | 生活・野営 | `set_expedition_tent`, `set_campfire_hearth`, `set_work_table_bench`, `set_trail_signpost`, `set_lantern_beacon` | P0〜P1（人間のスケール感と「誰かが居た/居る」物語性） |
| **EXP** | 探索・遺構 | `exp_monolith_fragment`, `exp_stone_altar_pedestal`, `exp_survey_marker`, `exp_carved_relief_stele` | P0〜P1（SP-021 探索地点・宝探し目標と直接結びつく目印群） |

### 4.1 制作順（ボトルネック駆動の推奨優先度）

1. **P0（17件・最優先：3D砂岩＋探索拠点の即時品質向上）**:
   - `nat_stratified_slab`, `nat_sand_drift`, `nat_pebble_cluster`, `nat_dry_root_log`, `nat_cliff_overhang_cap`
   - `rub_stone_rubble_pile`, `rub_masonry_blocks`
   - `str_ruin_pillar`, `str_ruin_wall_segment`, `cnt_wood_crate`, `cnt_wood_barrel`, `cnt_fabric_sack`
   - `set_expedition_tent`, `set_campfire_hearth`, `set_trail_signpost`, `exp_monolith_fragment`, `exp_survey_marker`
2. **P1（10件・中世集落・古代遺跡・採掘拠点の拡張）**:
   - `rub_wood_splinters`, `str_stone_stair_slab`, `str_wooden_fence`, `cnt_supply_pallet`, `cnt_relic_chest`
   - `mac_ore_cart_rail`, `set_work_table_bench`, `set_lantern_beacon`, `exp_stone_altar_pedestal`, `exp_carved_relief_stele`
3. **P2（11件・現代/未来・工場/基地/空港の展開時）**:
   - `rub_concrete_debris`, `rub_scrap_metal_pile`, `str_metal_barricade`, `str_scaffold_frame`, `str_utility_pole`
   - `cnt_metal_cargo_container`, `cnt_steel_drum`, `mac_field_generator`, `mac_pipe_module`, `mac_antenna_relay`, `mac_solar_array`

---

## 5. Props 別ランダムバリエーション設計（7つの直交軸）

**原則**: ランダム化は「見た目の反復を消す」ことと「物理・構造の破綻（浮き・めり込み・傾きすぎた箱）を起こさない」ことを両立させるため、以下の **7軸** を Prop ごとに明示的に許可／禁止する。

| 軸ID | 軸名称 | 制御パラメータ例 | 適用方法（Unity 側） |
|---|---|---|---|
| **V1** | Transform（姿勢・寸法） | `positionJitter`, `yawRange`, `maxSlopeTiltDeg`, `scaleRange`, `nonUniformScaleMax` | 配置ソルバ / `PrefabStampDefinition` |
| **V2** | Damage（損傷段階） | `pristine`, `worn`, `damaged`, `ruined`（欠け・板抜け・凹み・折れ） | `ChildToggleGroups` または破損別バリアントメッシュ |
| **V3** | Construction（組み方・構造） | 板の張り方・補強枠・蓋の開閉・積み段数・ジョイント角 | サブメッシュのモジュール切替 / 複合レシピ |
| **V4** | Material & Weathering（材質・経年） | `MaterialVariants`（生木/古木/塗装/金属）、Per-Instance 色相・汚れ・縁摩耗 | `MaterialVariants` + `MaterialPropertyBlock` |
| **V5** | Contents & Attachments（中身・付属物） | 縄・留め具・タグ・溢れ出た中身・上に載る小物 | オプション子オブジェクトの確率トグル |
| **V6** | Cluster & Spread（群生・広がり方） | `Single`, `StackedGrid`, `Huddled`, `RadialScatter`, `DirectionalCone`, `WallSkirt` | 複合配置ルール（コア＋周辺散乱の2段階配置） |
| **V7** | Biome Overgrowth（環境順応） | `TopDust`（砂塵）, `TopSnow`（雪）, `MossMask`（苔）, `GroundSkirt`（埋没） | シェーダーのグローバル/領域パラメータ連動 |

### 5.1 代表 Props のバリエーション詳細仕様

#### A. Crate（木箱・貨物箱 `cnt_wood_crate` / `cnt_metal_cargo_container`）
- **やってはいけないこと**: 強いランダム回転X/Z（斜めに傾いた木箱は壊れたか物理演算ミスに見える）、不均一スケールの過剰適用（板厚が歪む）。
- **与えるべきバリエーション**:
  - **V3 組み方（Construction、必須5型）**:
    1. `slat_open`: 隙間のあるすのこ枠組み（中の荷物が透けて見える）
    2. `plank_closed`: 隙間なく板を張った密閉箱
    3. `framed_reinforced`: 対角筋交い（X字/Z字ブレース）＋角補強金具付き
    4. `lid_ajar_or_open`: 蓋が外れた／斜めに立て掛けられた開放型（中身が見える）
    5. `long_weapon_or_gear`: 長尺物用の横長（`1.5×0.5×0.5m`）またはパレット一体型
  - **V4 材質（MaterialVariants）**: `raw_pine`（新しい白木）、`weathered_cedar`（日焼け・割れ木）、`painted_stencil`（軍用/産業用の色塗装＋ステンシル印字）、`iron_banded`（鉄帯補強）。
  - **V2 損傷（Damage）**: `pristine` (40%) / `worn_chipped` (35%) / `broken_slat` (20%, 板1〜2枚欠損) / `collapsed` (5%, 潰れた残骸＋周囲へ木片散乱)。
  - **V6 積み方・広がり方（Cluster）**: 単体置きではなく **`StackedGrid`（パレット上に 2〜4 個を直角〜±12° ずらして2段まで積む）** または **`Huddled`（壁際・テント横に大きさ違いを2〜3個寄せる）** を標準とする。斜面に置く場合は最大 `4°` 傾きまで許容し、それ以上は基礎パレット/土台板を下に敷く。

#### B. Rubble / Debris（瓦礫・崩壊群 `rub_stone_rubble_pile`, `rub_masonry_blocks`, `rub_concrete_debris`）
- **役割**: 直線的な建築・崖・道路と自然地面の境界を壊し、自然物と人工物を繋ぐ。
- **与えるべきバリエーション**:
  - **V6 広がり方（Cluster & Spread、最重要軸）**:
    1. `DirectionalCone`（崩落扇状）: 崖や崩れた壁から一定方向へ、大塊（根元）→ 中塊 → 小片・砂利（先端）の**サイズ勾配**を持って広がる。
    2. `WallSkirt`（壁・基礎沿い帯状）: 壁や柱の足元に沿って帯状に溜まり、直線的な接地境界を隠す。
    3. `RadialImpact`（同心円散乱）: 落石・破壊点の周囲へ中心高・外側低の密度分布で散る。
    - いずれも **Core Pile（大型の複合メッシュ塊 1〜2 個）＋ Mid Fragments（0.3〜0.8m 塊 3〜8 個）＋ Micro Scatter（0.05〜0.25m 破片 10〜25 個）** の3層で広げる。
  - **V1 姿勢・スケール**: Yaw `0〜360°` 完全自由、Pitch/Roll `±18°`（ブロック系は平たい面が下を向きやすいバイアスを掛ける）、均一スケール `0.6〜1.5x`、不均等スケール最大 `±20%`。
  - **V4/V7 材質・順応**: 親構造物と同一の石材/コンクリート材を引き継ぎ、地面との接点 `0〜0.15m` に土砂ブレンド＋`TopDust` を強く掛ける。

#### C. Barrel / Drum（木樽・ドラム缶 `cnt_wood_barrel`, `cnt_steel_drum`）
- **V3 組み方・状態**: 縦置き閉鎖 / 蓋なし開放（液体/砂/資材入り） / **横倒し＋転がり止め楔**（斜面や荷車付近用）。
- **V4 材質**: 木樽＝古材＋鉄タガ（錆度3段階） / 銅・真鍮タガ。ドラム缶＝塗装色4種（黄/赤/オリーブ/灰）× 錆・凹み度合い。
- **V2 損傷**: 木樽＝板1枚割れ・タガ外れ。ドラム缶＝側面の凹み（2パターン）・潰れ・底抜け。
- **V6 群生**: `2〜5本` の小集団（1〜2本が横倒しだと生活感が出る）。

#### D. Ruin Pillar / Wall Segment（遺跡柱・壁片 `str_ruin_pillar`, `str_ruin_wall_segment`）
- **V2 損傷（破断断面キット）**: 完品 / 中段斜め折れ（上部欠損＋近くに折れた柱頭 `Drum` が転がるペア配置）/ 基部のみ残存。
- **V3 構造**: フルーティング（縦溝）あり／無地角柱／砂岩ブロック積み。
- **V6 広がり**: 折れた柱や崩れた壁は**必ず `rub_stone_rubble_pile` または `rub_masonry_blocks` を足元へ自動随伴**させる（単体で地面に刺さない）。

#### E. Fence / Barricade / Signpost（柵・防壁・道標）
- **V3 組み方**: 連続スナップ用エンド/コーナー/ミドル片に加え、**1スパン欠損・傾き片（`±8°`）** を混ぜて直線的単調さを消す。
- **V5 付属物**: 道標なら矢印板の枚数（1〜3枚）・方向角・ランタン吊り下げフック・布/紐の有無を `ChildToggleGroups` で切り替える。

---

## 6. 既存 VastCore システムとの接続マッピング

| VastCore 既存要素 | 本仕様の対応先 | 接続方法 |
|---|---|---|
| `RegionRockField` (`0.2〜9m` 角ばった岩) | `NAT` の自然岩層（特に `nat_stratified_slab`, `nat_pebble_cluster`） | 既存プロシージャル多面体は崖錐・遠中景の量産を担い、近景の層状岩・小石クラスタを本カタログのメッシュで補う |
| `RegionSediment` (`Deposit`, `Scree`, `Wear`) | `RUB` / `NAT` の配置密度・広がり方向 | `Scree` と `Deposit` の勾配ベクトルを `DirectionalCone` 瓦礫の主軸方向に使う |
| `PrefabStampDefinition` (SP-018) | V1 (`PositionJitter`, `ScaleRange`, `RotationMode`), V2/V3/V5 (`ChildToggleGroups`), V4 (`MaterialVariants`) | 1 Prop 原型 = 1 `PrefabStampDefinition`（またはバリアント群）として登録可能 |
| `StructureTagProfile` (SP-019) | JSON の `structureTags` | 既存のフラットタグ（`weathered`, `fortified`, `functional`, `sacred`, `primitive` 等）を継承し、小道具向けに最小限の時代/環境タグを補う |
| `RegionSurfaceMaterials` (T2/T3) | V4 / V7 の砂塵・土砂なじませ | `Surfaces/<Role>` と同じ色相・鏡面抑制（反射率低め）と高さブレンド思想を Props シェーダーへ揃える |

### 6.1 平野・田園の高速道路と一般幹線

本人選択は「平野・田園」。開けた土地を挟んで約4.6 kmずつ道路を通す。高速は上下線を分け、中央分離帯・舗装路肩・ガードレールが続く。一般幹線は側方の短い進入口から砂利敷きの64 m × 42 mの空き地へつながる。寸法の参照は[国土交通省の車線・中央帯・路肩の断面](https://www.mlit.go.jp/road/sign/kouzourei_kaisetsu.html)。画面の参照は遠景の[水原バイパス空撮](https://www.hrr.mlit.go.jp/press/2022/10/221014niikoku.pdf#page=2)、中景の[圏央道沿道](https://www.ktr.mlit.go.jp/oomiya/oomiya00131.html)、近景の[新東名の土工部](https://www.c-nexco.co.jp/corporate/pressroom/news_release/4941.html)。

- Unity の `Vastcore > Region Map > Highway Corridor Preview` で `Seed` と `Road layout` を選び、`Generate preview`。`Country` は片側2車線の高速と片側1車線の幹線、`Sweeping` は同じ断面で曲がりを増やし、`Wide` はそれぞれ片側3・2車線。`Shape only` と遠景・中景・入口・高速の固定視点がある。
- [道路データ](../../Assets/Scripts/RegionMap/Core/RegionRoads.cs)はメートル単位の中心線、高さの取得関数、幅員から縦断と地形のすり付けを作る。[道路部品](../../Assets/Scripts/RegionMap/View/RegionRoadView.cs)は同じ断面を舗装、標示、防護柵、当たり判定に使う。敷地の `RegionRoadsideSite` は、道路ID、中心線に沿った距離、側、入口・敷地の座標と向きを持つ。敷地IDは生成した場面内で一意。探索マップからの道路・敷地呼び出しは別の接続工程。
- 舗装は `Asphalt010`、砂利は `Ground007`、地表は `Grass005` と `Ground009`。低木と林縁は `DesertPlants`、短草と長草は草原の `MeadowTussocks`、代表区間の立体の葉と丘の樹冠は森林環境の `RegionWoodlandGeometry` を再利用する。樹冠は谷底からの距離と粗密の異なる二つの分布で林を作り、幹と樹冠の詳細度を斜面の奥で落とす。[素材の出所](../../Assets/Resources/MapGenerator/Textures/texture-source.json)・[草株の出所](../../Assets/Resources/RegionMap3D/texture-source.json)・[植生の配置](../../Assets/Scripts/RegionMap/View/RegionRoadLandscape.cs)
- 道路脇は舗装端から砂利2.2 m、法面、底幅3 mの浅い溝、畦、田畑へつなぐ。地形格子を4.5 mから2.25 mへ細かくし、[断面と敷地の除外](../../Assets/Scripts/RegionMap/Core/RegionRoadMargin.cs)を地形・植生・路肩に共用する。既存の砂利・土・草を実寸で混ぜ、畦や溝に沿って丈の違う株を群れと空きに分ける。遠景の尾根は[別の粗い地形](../../Assets/Scripts/RegionMap/View/RegionRoadGroundView.cs)で二重に重ねる。
- 自然地形ではまず単色で断面を確認。草の生育斑は地表と短草で共用する。敷地から南北420 mでは路側面の三角形に草と礫を接地し、舗装と平坦地を空ける。細粒に大粒を少数混ぜて沈み方を変え、既存砂利の法線を併用する。舗装際を覆う薄い帯は舗装と同じ分割点に沿わせる。畝は Terrain Lit の光沢を避けるため RGB で作る。[前後・完成想定図・実測](<D:/AI-Runs/VastCore/highway-arterial/roadside-detail/index.html#edge-wear>)
- Unity 6000.3.6f1 の通常メニューで Country / 8・Sweeping / 19 を生成し、Entrance・Highway を確認。道路179点と入口・敷地80点の前後計測は一致。入口の0.62 mで1.14 cm／1.10 cm、平坦部25点は表示桁で0.000 cm。描画と生成は同じ固定視点で前後を測定。道路の EditMode 6件通過。

### 6.2 都市の路面の厳格評価と R1（2026-12-09）

評価の本文は [SP-021 の履歴](../archive/REGION_MAP_EXPLORATION_HISTORY.md) へ原文のまま移した。

開発案：R1 本流の街路を立体の道路に、R2 質感と付属物（ひび・補修は Mission 01 の路面の結果を使う）、R3 道路網の形（round4 の街区が変わるので本人の判断）、R4 素材の拡充。R1 を先に進める（2026-12-09 本人承認）。
- R1 の合格線：seed 9 の3地点（住宅街・目抜き通り・中心街）で、近景30 m に縁石・中央線・停止線・横断歩道が読める。路面の輪郭がにじまない。交差点・車道が見分けられる。着地後2秒の最長 33 ms 以下・草2秒以内を保つ。

R1 の実装（`-regionStreets true`・`region-map.ps1 -RegionStreets`、既定は切）：
- 仕組み：近景チャンクで `RegionDevelopment.Streets` を、車道（横断勾配2%）・側溝 0.45 m・縁石 0.15 m・歩道 3 m・隅切りの交差点・標示のメッシュにする。`RegionStreetNetwork`・`RegionStreetMesh`・`RegionStreetLevel`（道路の高さ。±32 m で均し 8 m の世界格子）。
  - 地形は車道の下 8 cm・歩道の下 +10 cm、外へ 6 m ですり付ける。`HeightAt` は路面の上面を返し、路面にも当たり判定を焼く。
  - 譲れの線は幅 0.6 m（WA Main Roads 標準図 200431-0002）。
  - 近景では 2D の街路を塗らない（`SkipStreetPaint`。歩道の色のにじみが淡い帯だった）。草・植物は街路の形（`Covers`）で止め、歩道のすぐ外の頂点は 0.13（草の葉だけ止める）。
  - 住宅の区画道路は、既存の幅3 mの車寄せへ縁石から1 mの切下げと路肩舗装をつなぐ。残り2 mの歩行帯を通し、敷地側の舗装縁を地表へ落とす。歩道と側溝は一列の断面で継ぐ。区間ごとに断面を切ると歩道と側溝に隙間が出たため第2巡の分割案を戻した。[seed 9 前後・斜め歩行・接地](<D:/AI-Runs/VastCore/street-r1/entrance-07/index.html>)
- 確認（`D:\AI-Runs\VastCore\street-r1\`）：EditMode 8 件。縁の高さの差 0 mm。チャンクのワーカー時間 310→428 ms。縁石・標示・隅切りが読める（譲れの線は側道から 25〜30 m）。草は3地点とも 1.3〜1.6 秒。
- 残り：
  - 着地の負荷の再計測。目抜き通り 21 ms・中心街 23 ms、住宅街は 121 ms の山（他の Unity の稼働中）。
  - 歩道の脇の草の縁が 2 m 格子の段になる（草の層が最も近い頂点で判定するため）。

---

## 7. 未決事項・本人の判断待ち

- **制作手法（決定済み）**: 2026-11-29 に本人が組合せ（CC0 の取得・加工が主、無い形は Blender スクリプトで生成）を採用。物体群ごとの方式の選び方は [DS-015 §2.3](ENVIRONMENT_PRODUCTION_PIPELINE.md#23-制作方式の選択と制作能力の蓄積)、既存技術と成熟度は [台帳](environment-readiness.json) の `productionCapabilities`。
- **現代・未来（P2）の着手順**: SP-021 の現行優先（3D砂岩と鳥瞰図詳細化）に合わせ、本仕様では **P0（砂岩・探索拠点・基礎自然/遺構）を先、P1/P2 を後続**としている。
- **モデルの取り込み経路（2026-11-27、本人の選択「A：FBX に変換」）**: GameProjects の主経路はハイブリッド（CC0 スキャン PBR＋構造・反復回避の生成＋近景の主役だけ手編集。GameProjects `docs/decision-log.md` 2026-11-27）。受け取った P0 の GLB 71 個（`D:\AI-Runs\GameProjects\operations\vastcore-handoff-staging-20261127\bundle-full`、175 MB。各ファイルが 2K の画像を埋め込む）は glTF の取り込み手段が無いので Unity で読めない。(A) Blender で形と材質の名前だけの FBX に変換する（`scripts/glb-to-fbx.py`。Packages は変えない。71 個で 12 MB、LFS。画像は 8節の共有の材質）と (B) glTFast を足して GLB を読む（依存の追加、画像がモデルごとに重複）から (A) を選んだ。FBX は `Assets/Art/Models/` に置き、GLB と FBX の sha256・三角形の数は `Assets/Art/Models/model-source.json`。GLB が更新されたら同じスクリプトで変換し直す。

---

## 8. 実アセットの差し替え口（2026-11-27）

Props Proof は同じ配置に `DS011_Props_Proof`（仮形状）と `DS011_Props_Real`（FBX）を作る。`RegionLookSpec.PropsRealAssets` の既定は切。メニューから開くと実モデルを表示する。

| 部分 | 中身 |
|---|---|
| 置き場所 | `Assets/Art/Models/<Domain>/<CatalogId>/<変種>_lod0.fbx`・`_lod1.fbx`。LOD 無表記は LOD0。Unity が読めない組は仮形状で置く。`RegionPropModelImport` は接線を計算し、カメラ・光・動き・Collider を除く |
| 読み出し | `IRegionPropAssetSource`。Editor は AssetDatabase、Player は Resources の `RegionPropAssetRegistry`。Editor の再生成メニューとビルド前処理で焼く |
| 変種 | `RegionPropAssets` は損傷・組み方・形を名前に照合し、同じ群れの隣に違う型を選ぶ。木箱見本と野営具見本は指定の形を優先する |
| 大きさ | 横幅をカタログの寸法×倍率に合わせる。瓦礫2種は大・中・細を1 FBX で持つため、CorePile に原寸で置き、法線に合わせる |
| 材質（V4） | FBX の材質名から木・砂岩・砂・布・鍛鉄の共有 PBR を割り当てる。砂岩の粗さは 0.88。色合わせは8.1節。焼き込み材質は固有 UV の色・法線・ARM（AO／粗さ／金属度）を使う。個体の色差は MaterialPropertyBlock で渡す |
| 環境順応（V7） | `Vastcore/RegionProp` が上面の砂塵（`TopDust`）と接地帯（`GroundSkirtBlendM`）を地形の光・空気に合わせる |
| 撮影 | Unity の `-executeMethod Vastcore.RegionMap.Editor.RegionTerrainViewMenu.CaptureFromCommandLine -propsCompare true -propsReal true` で比較 PNG を撮る |

配置の傾きの符号を直した（`RegionPropPlacementSolver.ResolveTilt`）。前と右の向きを Core の座標で取り違えていて、斜面の向きによって下り側が浮いていた（プレースホルダも同じ）。

### 8.1 比較の結果（2026-11-27）

2026-11-27 の初回 GLB→FBX 比較結果と色合わせの数値記録は [履歴](../archive/REGION_MAP_EXPLORATION_HISTORY.md#ds-011-81-初回比較結果2026-11-27-正本から原文のまま移動) へ移動。

通常メニューでの再撮影と、地上探索の Player 計測は §8.2。

### 8.2 木箱・木樽・瓦礫・野営具の通常配置

`Vastcore > Region Map > Open 3D Mesa Look + DS-011 Props Proof` で、通常の AssetDatabase 読み出しから `DS011_Props_Real` を表示する。撮影は既存の `CaptureFromCommandLine` に `-regionSeed 9 -propsCompare true -propsReal true -lookSky ours` を渡す。実モデルの二段積みは `props-stack-real.png`、斜面は `props-rubble-real.png`、接地の値は `props-proof-report.txt`。

人工物の品質基準は筋交い入り木箱の実寸の継ぎ目・金具・材質・接地。全38原型にFBXがあり、最後の12原型は各2段LOD。`props-camp` と `props-survey` は[前回の比較](<D:/AI-Runs/VastCore/props-quality/index.html>)。[素材と変換元](../../Assets/Art/Models/model-source.json)。

通常のダイブ先では、野営地・遺構・段丘の旧レール・整備ヤードに実モデルを出す。ヤードは遠征開始地点付近、現代開発時は空港脇。近景チャンクで水域と斜度を調べ、描画地形に接地させ、1フレーム最大2点ずつ生成する。[Playerの比較とGPU計測](<D:/AI-Runs/VastCore/props-in-exploration/index.html>)。

木箱の敷木は下段の蓋または空荷台の板に合わせる。立てた木樽と横倒し樽は姿勢に合う FBX を選ぶ。瓦礫は `clusterModelVariant` の指定があれば群れに1点を置き、描画地形の三角形に合わせて下り方向へ接地する。

[seed 9の通常配置での撮影結果](<D:/AI-Runs/VastCore/ds011-glb-fbx-20261127/seed9-placement/props-proof-report.txt>)では、筋交い入り木箱の敷木2本と蓋の高さの差は最大0.043 cm。斜度30.6°の瓦礫は地面に触れる28片の最低点を地表から0.3〜1.2 cm下へ収め、上の2片は支持する石に追従させた。

## 9. 現代の混在街路と入れる建物（移動）

制作・確認・配布の記録は[履歴](../archive/REGION_MAP_EXPLORATION_HISTORY.md#2026-12-22-文書の容量のために正本から移した行原文のまま)へ原文のまま移した。入口は `Vastcore > Modern City > Open Sample`（`Assets/Art/ModernCity/`）。

## 10. モデルの使用・編集・補給（2026-12-22 本人承認）

本人「レガシー化した草の一枚モデルなど使用し続けていることで景観に影響がでているため、モデルの使用を体系化してほしいです。」選択は、自作レシピ＋共通変形／草原の草と木から／旧い板草は先に外す。データの正本はカタログJSON。

### 10.1 使用の規則

| `lifecycle` | 意味 | 新規使用 |
|---|---|---|
| `accepted` | 本人の採択記録がある。`acceptance` に対象の変種と出典を書く | 可 |
| `candidate` | 本人の採択記録が無い既存品・新作 | 可。通常ダイブの既定は、自動判定（[DS-018](PROP_AUTO_GATE_SPEC.md)）が不合格0・未判定0の物 |
| `legacy` | 置き換え対象。`replacedBy` と残りの使用数を `legacyLedger` に書く | 不可 |
| `retired` | 使用0件。資産を消してよい | 不可 |

- `legacyLedger.assets[].uses` はファイルごとの出現数（`match` の語の合計）。検査は、一覧に無いファイルと増えた数を失敗にする。減ったら一覧も減らす。増やす変更はしない。
- 素材名だけでなく GUID と呼び出し口（`RegionGrasslandCover.AddTo`・`grassScatter`・`RegionPlantView`）も数える。素材名を書かずに板を呼べるため。
- 外す順：通常ダイブ → 環境パッケージ5件・道路・砂丘を、置き換え後に1件ずつ。

### 10.2 レシピ

`Assets/Art/PropRecipes/<id>.json`。焼いた結果は8節の `Assets/Art/Models/<Domain>/<CatalogId>/<変種>_lodN` に置く。

```json
{ "schemaVersion": 1, "id": "meadow_round_broadleaf", "family": "tree", "catalogId": "nat_meadow_broadleaf",
  "seed": 1200, "variants": 4,
  "params": { "heightM": [6.0, 9.0], "trunkRadiusM": [0.16, 0.24], "crownShape": "round" },
  "deform": { "lean": [0.0, 0.15], "wind": 0.1 },
  "lods": [ { "maxM": 60, "leafKeep": 1.0, "leafScale": 1.0 }, { "maxM": 250, "leafKeep": 0.3, "leafScale": 1.8 } ],
  "sources": [ "https://..." ] }
```

| family | `params` |
|---|---|
| `tree` | `heightM` `trunkRadiusM` `crownBaseM` `crownShape`（round／oval／cone／flat／wind） `crownWidthM` `branchAngleDeg` `branchDensity` `upTropism` `leafSizeM` `leafAmount` `deadRatio` |
| `shrub` | `heightM` `spreadM` `stems` `branchDensity` `leafSizeM` `leafAmount` `trim` `deadRatio` |
| `grass` | `heightM` `tillers` `bladeWidthM` `bend` `panicleRatio` `dryRatio` `spreadM` |

- 値は数値か `[最小, 最大]`。変種の値は `hash(seed, 変種番号, 引数名)` で引く。引数を足しても他の値を動かさない。
- 未知の引数・範囲の逆転・`sources` の無いレシピは読み込みで拒否する。`leafKeep` を減らした分は `leafScale` で補い、葉の総面積を保つ。
- 全LODは同じ骨格・同じ根元から作る。

### 10.3 共通変形

量は0〜1。種類（各 props の `deformClass`）ごとの上限と、量1の実寸は `deformStandard`。上限の数値は開発担当の初期値で、本人の採用ではない。

- 適用順は taper→twist→bend→lean→wind→sag→noise→wear→groundFit で固定。順を変えると形が変わるため、画面でも選ばせない。
- 頂点の**位置と seed だけ**から移動量を決め、頂点番号を使わない。LODで頂点数が違っても輪郭が揃う。
- 上限を超えた量は丸めずに拒否する。全て0なら入力と完全に一致する。法線は変形の局所の傾きから計算し直す。
- 焼く時だけ掛ける。実行時の処理は増やさない。
- 式とハッシュの正本は [RegionPropDeform.cs](../../Assets/Scripts/RegionMap/Core/RegionPropDeform.cs)・[RegionPropRecipe.cs](../../Assets/Scripts/RegionMap/Core/RegionPropRecipe.cs)（FNV-1a 32ビット、傾く向きは +X）。他言語へ写す時は `RegionPropRecipeTests` の固定値（seed 1200・変種 2）と一致させる。凹凸は3軸独立・3段の値ノイズ。
- 全LODに同じ根元と変形前の寸法を渡す。LODごとの外形から測ると変形量がずれる。

### 10.4 `worldMatrix`（要る物の表）

1行＝土地×層×物。`id`・`biomes`・`landUse`・`layer`・`role`・`nameJa`・`example`（実在の種・型）・`sources`（URL）・`sizeM`（[最小, 最大]）・`densityPerHa`・`habitat`（湿り・傾斜・標高）・`bands`（0–18／18–60／60–150／150 m〜の表現）・`params`・`deformClass`・`supply`・`catalogId`・`route`・`priority`。
層が要らない土地は `notNeeded` に `biome`・`layer`・`reason` を書く。`biomes` の全区分×全層が、行か `notNeeded` のどちらかに当たれば完了。未作成の物を `props` に入れない（`props` は実在する物の一覧）。

### 10.5 補給と散布

- 経路は `reuse`→`cc0`→`recipe` の順。`cc0` は Poly Haven と ambientCG。承認済みの取得12点は [VPR-008](../../board/cards/VPR-008.md)。それ以外と岩・崖は取得前に本人へ聞く。有料・クラウド生成は使わない。
- 散布は `Biomes/*.json` の層のまま。層に `mix`（`[{ "catalogId": "...", "weight": 1.0 }]`）だけ足す。無ければ今の選び方。
- 草原の距離分担：0〜18 m 立体の草と草花、18〜60 m 同じ根元の簡略株、60〜150 m 群落の低い塊と低木、150 m〜 地表と木の遠景（株は置かない）。
- 木・低木・シダの量産形式は葉束キット（[VPR-018](../../board/cards/VPR-018.md)、`accepted` 12/30、更新前提）。種ごとの JSON（`Assets/Art/FoliageKits/`）を `scripts/blender/foliage_kit.py` で葉束の絵と LOD3段にする。置く位置は変えず、対応・倍率・切替距離は `FoliageKit/foliage-kit.json`、表示は 既定で入（`-foliageKit false` で旧）。
- 作業は [VPR-001〜012](../../board/cards/VPR-001.md)。次のバイオームは草原の自動判定（VPR-012）の後に、不足の大きい順で決める。
