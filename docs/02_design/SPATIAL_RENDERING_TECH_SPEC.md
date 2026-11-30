# 3D空間表現技術体系・シェーダー標準・能動提案仕様（DS-016）

- **作成日**: 2026-11-30
- **ステータス**: active（全3D環境・建築・洞窟・構造物共通のレンダリング技術標準と能動提案カタログ）
- **上位仕様**: [SSOT_WORLD.md](../SSOT_WORLD.md) / [INVARIANTS.md](../INVARIANTS.md)
- **関連仕様**: [DS-015 環境パッケージ制作パイプライン](ENVIRONMENT_PRODUCTION_PIPELINE.md) / [DS-011 Props カタログ](ENVIRONMENT_PROPS_CATALOG_SPEC.md) / [DS-012 テクスチャパイプライン](TEXTURE_PIPELINE_SPEC.md) / [REGION_SURFACE_MATERIALS_SPEC.md](REGION_SURFACE_MATERIALS_SPEC.md) / [DS-014 自然地形](NATURAL_ENVIRONMENT_PACKAGES_SPEC.md)

本人原文（2026-11-30、チャット）:

> このプロジェクトで、より高精細で効率的かつアイデアを活かせる空間表現について研究したいのですが、制作過程上でエージェント側は、こちらの語彙や提案の周辺までしか見当の範囲を広げようとしてくれません。本来であれば、より3D技術を積極的に提案して欲しいです。これについて現状もテクスチャの張替えすら依頼しないと行なってくれないような状況が続いていたので、体系化してプロジェクトを向上させて欲しいです。

---

## 1. 構造課題の診断（なぜ語彙周辺に閉じ、テクスチャ張替えすら受動化していたか）

リポジトリ内の全シェーダー・URP設定・制作台帳を監査した結果、エージェントが受動的になっていた直接原因は以下の5点に特定される。

| 層 | 観測された実装・運用上の欠陥 | 発生していた症状 |
|---|---|---|
| **1. 個別シェーダーのPBR欠落** | `RegionTownSolid.shader`（街）が Albedo のみ＋Lambert拡散光（法線・粗さ・鏡面・AO なし）。`CaveStone.shader`（`layered-cave`）は `_BedrockDetail` 既定 `0` で通路全体のテクスチャ読込が切れ、Roughness/AO/GGX も未実装。`EnvironmentPackageGround.shader` は Roughness/Height 無しの頂点カラー線形補間のみ | ユーザーが「テクスチャを張り替えて」「バンプを入れて」と指示するまで単色・拡散塗りのまま提出された |
| **2. 台帳の「揃う」誤認** | `environment-readiness.json` で大半のバイオームの `textures` / `shaders` が `status: "ready"`（`揃う(品質未評価)`）と記録され、シェーダー側の表現技法不足が `missing` / `targetGap` に挙がっていなかった | 着手時の `build-work-hub.py --summary` で「テクスチャ・シェーダーは充足済み」と判断し、材質更新をスキップした |
| **3. 検証ゲートの盲点** | `check-env-package-review.ps1` が `primitiveFallback: false` と 2D 被覆率のみを検査し、PBR 必須チャンネル配線や深度・継ぎ目・環境融合技術の適用有無を問わなかった | Albedo 1枚を貼るだけで機械検証を通過でき、高度な3D表現へ踏み込む強制力が無かった |
| **4. 提案レンズのUI偏重** | `OPERATOR_WORKFLOW.md` の `Creative Exploration Pulse` が UI 軸（レイアウト・色・フォント等）だけを例示し、3D空間レンダリング技術の体系メニューが無かった | ユーザーの語彙（例：テクスチャ、草の量）の周辺だけで微調整を繰り返し、POM・デカール・ハイトブレンド・間接光等を逆提案できなかった |
| **5. URP 17.3 基盤機能の休眠** | `PC_Renderer.asset` に `DecalRendererFeature` が未登録、`PC_RPAsset.asset` で `GPU Resident Drawer` と `APV` が無効、`QualitySettings.asset` で `streamingMipmapsActive: 0` のまま放置されていた | エンジン標準機能で低負荷に解ける表現（投影デカール・大量描画・2Kテクスチャ配信）を手続きメッシュで代替していた |

---

## 2. VastCore 3D空間表現 技術マトリクス（5層・16技術）

Unity 6000.3 / URP 17.3（Forward+ 有効・Linear 色空間・GPU予算 1600×900 で地形増分 1.2 ms 以下）を前提に、事前調査の標準10技術と、VastCore の広域ダイブ・洞窟・都市・森林に不可欠な拡張6技術を **5層・16技術** として定義する。

### 2.1 一覧とプロジェクト内ステータス

| 層 | ID | 技術名 | 主な視覚効果・解決する課題 | VastCore 現状 | GPU/メモリ目安 | 優先度 |
|---|---|---|---|---|---|---|
| **L1 表面PBR** | `T1-PBR` | **標準 PBR フル配線**（Albedo / NormalGL / Roughness / Metallic / AO） | どの太陽角・天候でも破綻しない物理反射と微細陰影の土台 | 砂岩地形・DS-011 Props は済。**街・洞窟・独立地面は欠落** | Base（必須土台） | ★★★★★（必須・依頼待ち禁止） |
| **L1 表面PBR** | `T2-DETAIL` | **Detail Normal & Micro-Roughness** | 一人称接近時（0.3〜2 m）のテクスチャボケ解消 | 未実装（高解像度化に頼りがち） | 距離フェードで +0.05 ms | ★★★★☆ |
| **L1 表面PBR** | `T3-SPECAA` | **Specular Anti-Aliasing**（法線分散 Roughness 補正） | 濡れ岩・舗装・金属の中遠景での鏡面チラつき抑制 | 未実装 | 算術のみ（〜0.01 ms） | ★★★★☆ |
| **L2 立体・深度** | `T4-POM` | **適応型 POM（視差遮蔽）＋ Self-Shadow ＋ PDO** | ポリゴン増ゼロで岩肌・石畳・煉瓦目地に実体的な奥行きと自己影・交差食い込みを付与 | **未実装**（`RegionSurfaceHRA.r` に高さはあるが未活用） | 近景12m限定で +0.15〜0.30 ms | ★★★★★（洞窟・石畳・遺跡の要） |
| **L2 立体・深度** | `T5-SILHOUETTE` | **実変位ベイク LOD メッシュ ＋ GPU Resident Drawer**（※Nanite/Tessellation の Unity 6 最適解） | シルエット自体の凹凸と数千個体のドローコール削減を両立（§2.2 参照） | FBX LOD0-2 は一部済。`GPUResidentDrawer` は現在 OFF | CPU 負荷大幅減・GPU 予算内 | ★★★★☆ |
| **L3 継ぎ目・融合** | `T6-TRIPLANAR` | **勾配保持 Biplanar / Triplanar ＋ TileBreak ＋ Macro 変調** | 急斜面・洞窟壁・複雑岩肌の UV 伸びと反復パターンの完全排除 | 砂岩（`RegionSurfaceMaterials.hlsl`）に Biplanar+TileBreak 済。他シェーダーへ未展開 | Biplanar 2読込（Triplanar比 −33%） | ★★★★★ |
| **L3 継ぎ目・融合** | `T7-HEIGHTBLEND` | **Vertex Paint / 土砂場 × Height Blend（ハイトブレンド）** | 岩の窪みから優先して泥・苔・水・砂が溜まる自然な境界生成 | 砂岩 T2/T3 は済。**`EnvironmentPackageGround` 等が線形補間のまま** | 近景のみ高さ比較（+0.05 ms） | ★★★★★ |
| **L3 継ぎ目・融合** | `T8-DECAL` | **URP DBuffer / Mesh Decals**（投影・メッシュデカール） | モジュラー壁・道路・洞窟のひび割れ・水染み・苔・路面標示・汚れの後付け | **未実装**（`PC_Renderer` に Decal Feature 未登録） | DBuffer MRT で低オーバードロー | ★★★★☆ |
| **L3 継ぎ目・融合** | `T9-WEATHERING` | **Directional Weathering ＋ Cavity 堆積 ＋ 多孔質濡れ（Wetness）** | ワールド上向き面への砂塵/苔/雪の自動堆積、凹部への汚れ集中、水滴/波による暗化と鏡面化 | `RegionProp` に TopDust/Moss/Skirt 済。**Cavity・多孔質濡れは未統合** | 算術＋マスク1読込（+0.04 ms） | ★★★★☆ |
| **L3 継ぎ目・融合** | `T10-RVTSKIRT` | **接地スカート ＆ 地形色・法線ブレンド（軽量 RVT 代替）** | 岩・建物・柱が地面に「刺さって浮く」境界線を消し一体化する | 砂岩転石（T4）と `RegionProp` に基礎あり。建築・洞窟・海岸へ横展開要 | 頂点/定数渡しで +0.03 ms | ★★★★☆ |
| **L4 光・透過・空間** | `T11-BOUNCE` | **指向性間接光（APV / 局所バウンス）＋ Specular Occlusion（Bent Normal）** | 直射光の届かない洞窟・森林下・路地でも法線凹凸を生かし、閉空間での不自然な空反射を消す | 洞窟は手書き点光源近似のみ。Specular Occlusion 未実装 | SH/AO 乗算で +0.02〜0.10 ms | ★★★★★（洞窟・森林の決定打） |
| **L4 光・透過・空間** | `T12-SSS` | **Foliage / Mineral Subsurface Translucency（逆光透過）** | 低い太陽角での樹冠・草・ツタ・薄い鉱物結晶の透け感と立体感 | 草・森林シェーダーに簡易版のみ | +0.03 ms | ★★★☆☆ |
| **L4 光・透過・空間** | `T13-VOLUMETRIC` | **開口部シャフト・局所ボリューム霧（Depth Cue）** | 洞窟の天井裂け目・森林の木漏れ日・谷霧による空間の前後分離 | `com.vastcore.weather` に谷霧試作あり。洞窟・森林は未接続 | 局所ビルボード/低解像度で +0.15 ms | ★★★☆☆ |
| **L4 光・透過・空間** | `T14-INTERIOR` | **Interior Mapping（疑似室内レイキャスト窓）** | 都市建物の1枚ポリゴン窓の奥に天井・壁・室内灯の立体空間を描画 | **未実装**（`RegionTownSolid` は単色暗部＋空反射のみ） | 窓画素のみ算術（+0.06 ms） | ★★★★☆（現代都市に高効果） |
| **L5 量産・最適化** | `T15-TRIMPROC` | **Blender Cycles プロシージャル PBR ベイク ＆ 2K Trim Sheet** | ノード数式による風化・湿り気違いの量産と、複数建築/遺構での1枚テクスチャ共有 | 植物ベイク（`scripts/bake-*.py`）は済。**建築/遺構 Trim Sheet は0枚** | ドローコール・VRAM 大幅削減 | ★★★★☆ |
| **L5 量産・最適化** | `T16-STREAMING` | **Texture Mipmap Streaming ＋ BC7 / BC5 / ASTC 厳格運用** | 2K テクスチャ群の VRAM 予算制御と画質劣化なき GPU 圧縮 | DS-012 で BC7/BC5 検査済。**Mipmap Streaming は現在 OFF** | VRAM −30〜60% | ★★★★☆ |

### 2.2 Unity 6 URP における重要設計判断（UE5 手法のそのまま移植で失敗しないために）

1. **ハードウェア テッセレーションより「Blender 実変位ベイク LOD ＋ POM/PDO ＋ GPU Resident Drawer」を採る**:
   - UE5 の Nanite（クラスタ単位ソフトウェアラスタライザ）は Unity 6 URP に存在しない。一方、従来の GPU Hull/Domain テッセレーションは細かい三角形で 2×2 ピクセル Quad のオーバードローが急増し、VastCore の 1.2 ms 予算を超過しやすい。
   - **VastCore 標準解**: シルエットが大きく動く主役岩・石橋・瓦礫は **Blender 側で Displace メッシュから LOD0/1/2 FBX＋法線をベイク**して実シルエットを持たせ、Unity 6 の **GPU Resident Drawer（BatchRendererGroup）** で大量描画し、近景表面の 2〜10 cm の彫りの深さは **距離減衰付き POM ＋ PDO（画素深度オフセット）** で補う。
2. **Triplanar（3回読込）より「勾配保持 Biplanar（2回読込）」を優先する**:
   - [REGION_SURFACE_MATERIALS_SPEC.md](REGION_SURFACE_MATERIALS_SPEC.md) §3.3 で実証済みのとおり、Inigo Quilez 式 Biplanar（`ddx`/`ddy` 明示渡し）は Triplanar と視覚差がほぼ無くテクスチャフェッチを 33% 削減できる。洞窟壁・崖・大型岩塊は原則 Biplanar を共通利用する。
3. **洞窟・暗所では PBR 単体で止めず必ず「指向性バウンス ＋ Specular Occlusion」をセットにする**:
   - 直達光が無い洞窟内や北向き崖下では、定数アンビエント（フラットな環境光）を入れると Normal Map も POM も陰影差が出ず「平たい粘土」に戻る。必ず開口部・反射壁方向の指向性 SH/ライトで法線内積を取り、`SpecularOcclusion = saturate(pow(NoV + ao, exp2(-16 * roughness - 1)) - 1 + ao)` 等で閉空間の鏡面漏れを遮断する。

---

## 3. バイオーム・空間別の標準技術レシピと現行シェーダー改修マップ

各環境パッケージの着手時（DS-015 §3 `realizationMap` 作成時）、エージェントは以下のレシピを**初期ベースラインとして自律採用**し、さらに上位の候補技術を提案する。

| 対象空間 | 自律で必ず入れる必須技術（依頼待ち禁止） | 積極提案・優先検証する上位技術 | 現行シェーダーの具体的ギャップ |
|---|---|---|---|
| **洞窟・地下遺構**<br/>（区間E / 段5） | `T1-PBR`（色・法線・粗さ・AO）<br/>`T6-TRIPLANAR`（Biplanar＋TileBreak）<br/>`T9-WEATHERING`（天井染み出し濡れ Wetness＋Cavity 泥）<br/>`T11-BOUNCE`（指向性反射光＋Specular Occlusion） | `T4-POM`（壁面・石畳の視差遮蔽＋自己影）<br/>`T8-DECAL`（亀裂・鉱脈・水染み・苔デカール）<br/>`T13-VOLUMETRIC`（開口部シャフト光） | `CaveStone.shader` は通路でテクスチャ読込が 0 になり、Roughness/AO/鏡面/POM が未実装。統合時に共通 PBR＋Biplanar＋POM へ刷新する |
| **現代/中世/未来都市・建築**<br/>（区間B / 段9） | `T1-PBR`（煉瓦・コンクリ・金属の法線＋粗さ＋GGX）<br/>`T15-TRIMPROC`（窓枠・軒・基礎・配管の 2K Trim Sheet）<br/>`T10-RVTSKIRT`（建物基礎の接地汚れ帯） | `T14-INTERIOR`（窓の Interior Mapping）<br/>`T8-DECAL`（路面標示・ひび・雨垂れ・看板デカール）<br/>`T5-SILHOUETTE`（GPU Resident Drawer） | `RegionTownSolid.shader` が Albedo のみ＋Lambert で鏡面・法線ゼロ。まず法線・粗さ・窓反射精度を入れ、中層棟で Trim Sheet＋Interior Mapping を検証 |
| **森林・密林・自然公園**<br/>（区間D） | `T1-PBR`＋`T7-HEIGHTBLEND`（落葉・腐植土・小径土・礫の高さ混合）<br/>`T9-WEATHERING`（根元・北面の苔、沢沿い湿潤暗化）<br/>`T12-SSS`（枝葉・シダの逆光透過） | `T2-DETAIL`（近景樹皮の Detail Normal）<br/>`T13-VOLUMETRIC`（樹冠の隙間からの木漏れ日シャフト）<br/>`T11-BOUNCE`（林冠下の緑バウンスと AO 制御） | `EnvironmentPackageGround.shader` が頂点カラー線形補間のみで境界が甘い。Height Blend＋Roughness/AO 配線へ引き上げる |
| **海岸・河川・水際**<br/>（区間C・E） | `T1-PBR`＋`T7-HEIGHTBLEND`（乾砂・湿砂・丸礫・岩盤の高さ混合）<br/>`T9-WEATHERING`（潮位・遡上連動の多孔質暗化＋低 Roughness 水膜）<br/>`T3-SPECAA`（濡れ岩・波面の鏡面チラつき防止） | `T4-POM`（丸礫州・フジツボ/波食棚の近景立体視差）<br/>`T8-DECAL`（海藻・塩吹き・岸壁の潮位汚れ帯デカール） | `HarborQuay` 等の潮位汚れ帯が淡く、礫州の近景立体感がポリゴン頼み。Wetness 物理式と POM/Decal で補強可能 |
| **砂岩・荒野・巨大構造物**<br/>（段8・段5） | `T1-PBR`＋`T6-TRIPLANAR`＋`T7-HEIGHTBLEND`＋`T10-RVTSKIRT`（実装済基盤の維持） | `T4-POM`（アルコーブ近景岩壁・遺跡レリーフ彫刻）<br/>`T15-TRIMPROC`（巨大構造物用の風化巨石・金属装飾 Trim Sheet） | 遠中景の錐・扇状地の形状改善と、段5構造物着手時の Trim Sheet＋POM 組み合わせが次段階 |
| **空・体積雲・気象・HDR照明**<br/>（`com.vastcore.weather` / 区間E） | `T13-VOLUMETRIC`（単一統合ボリューム自己影＋3D Perlin-Worley/Curl＋多段光線マーチ）<br/>`T1-PBR`＋`T9-WEATHERING`（地上・海面への `_WeatherCloudShadow` 落影＋多孔質濡れ）<br/>URP `ACES` Tonemapping＋`SplitToning`＋`Bloom`（HDR連携） | `T3-SPECAA`（海面・濡れ舗装の鏡面ギラつき抑制）<br/>1/2解像度＋時系列再投影による体積雲負荷半減 | 分割ボックス＋トーンマップ無効＋空/地面シェーダー非連携のままだと輝度が平坦（`p50` 偏り・自己影なし）に留まる。最初から統合ボリューム＋HDR＋落影の組で組む（[DS-016/CLIMATE §10](CLIMATE_VISUAL_INTEGRATION_SPEC.md)） |

---

## 4. エージェントの自律適用境界と「能動3D技術提案プロトコル」

「勝手にゲーム仕様を決めない（[INVARIANTS.md](../INVARIANTS.md)）」という製品境界と、「3D空間表現技術をプロとして能動的に使い・提案する」ことを混同してはならない。以下の3区分で行動を固定する。

```mermaid
flowchart LR
  A["空間・環境タスク着手"] --> B["区分A: 依頼待ち禁止（自律必須）<br/>既存/CC0 PBRテクスチャ張替え・法線/粗さ/AO配線<br/>HeightBlend・Biplanar・接地スカート・SpecularAA"]
  A --> C["区分B: outcome内で自律適用＋事後報告<br/>近景限定POM・DetailNormal・DirectionalWeathering<br/>BlenderプロシージャルPBR/TrimSheet生成"]
  A --> D["区分C: 先回り設計提示（承認後ON）<br/>ProjectSettings/QualitySettings変更（Decal/GPUResident/Streaming）<br/>GPU予算1.2ms変更・新規パッケージ追加"]
```

*図の説明*: 左がタスク着手、右の3枠が技術適用の権限区分。区分A・Bはユーザーの語彙になくても開発AIが自律で設計・実装し、区分Cは具体的な利得とコストを添えて能動提案する。

### 4.1 区分A：指示待ち禁止・標準自律実施（黙って最初からやるもの）
- 単色・頂点カラー・プロシージャル色のみのシェーダーや Albedo 1枚貼りの面を見つけたら、「テクスチャを張り替えて」と依頼される前に、DS-012 準拠の既存共有 PBR または CC0 PBR（Albedo + NormalGL + Roughness + AO + 必要時 Height）を調達・配線する。
- 地表や複数材質の境界には線形補間ではなく **Height Blend** を使い、急斜面・非UV岩肌には **Biplanar / Triplanar + TileBreak** を使う。
- 濡れ・砂塵・苔・接地なじみが実景参照に存在する環境では、シェーダーの **Directional Weathering / Wetness / Ground Skirt** を最初から有効化する。

### 4.2 区分B：Outcome 内で積極的に組み込み、前後比較で効果を示すもの
- GPU 予算（1600×900 で地形増分 1.2 ms 以下）と `ProjectSettings/` 不変の範囲内で収まるシェーダー技術（近景距離フェード付き `T4-POM`、`T2-DETAIL`、窓の `T14-INTERIOR`、洞窟/林内の `T11-BOUNCE`、Blender Cycles による `T15-TRIMPROC` ベイク）は、ユーザーの依頼文にその専門用語が無くても `realizationMap` に組み込んで実装し、DS-015 §3.4 に従い描画時間と画質差を計測して採否（`kept`）を記録する。

### 4.3 区分C：ボトルネック解消のためにエージェントから能動提案するもの（Creative / Tech Pulse）
- 各環境パッケージの着手時（Gate 1/2）および完了報告時（Gate 5 / `proactiveTechProposals`）に、**ユーザーが挙げた語彙の外側から、現在の視覚・負荷ボトルネックに最も効く 3D 技術を 1〜2 件、以下の形式で必ず提案する**：
  1. **提案技術（DS-016 ID）**: 例 `T8-DECAL`（URP DBuffer Decal Renderer Feature 有効化）
  2. **解決する視覚/負荷課題**: モジュラー建物と道路の反復感・雨垂れ・ひび割れをメッシュ増加ゼロで解消
  3. **必要な変更とコスト**: `PC_Renderer.asset` への `DecalRendererFeature` 追加（`ProjectSettings`/Renderer 変更承認対象）、GPU 目安 +0.1〜0.2 ms
  4. **推奨判断**: 次区間（都市近景または洞窟統合）の着手時に有効化する

### 4.4 Round 0 構造天井プリフライト ＆ 知識還流プロトコル（初回精度とノウハウ定着）

「初回が既存の弱い構造を温存したまま数値微調整で提出され、指摘1回で構造刷新して激変する」現象を防ぐため、全エージェント（Codex / Claude Code / Antigravity）は Round 1 の実装前に以下 4 点を**Round 0 プリフライト**として診断する。1つでも天井を塞ぐ構造欠陥があれば、数値調整の Round 1〜2 を挟まず**最初から構造刷新（`structuralPivot: true`）で着手**する。

1. **ジオメトリ／ボリューム構造**: 分割ボックス・単枚板・Box/Tube・低ポリ多面体により「自己影が落ちない」「立体シルエットが読めない」構造になっていないか（例：積乱雲の分割 Box → 単一統合 `CumulonimbusSuper`、草原の水平板 → 交差ワイドカーテン＋FBX）。
2. **シェーダー物理配線**: Albedo 単枚・Lambert・線形補間・定数アンビエントになっていないか（区分 A のフル PBR・IBL・HeightBlend・Biplanar・落影・環境光を最初から接続する）。
3. **ポストプロセス・URP 連携**: 対象シーン/プリセットで `ACES` Tonemapping・`HDR` 出力・`DepthNormals`・`DBuffer Decal` が OFF のまま放置されていないか（シェーダー単体でいくら密度や色を変えてもトーンマップと世界照明が切れていれば画は平坦に留まる）。
4. **完成想定図の定量アンカー**: 着手時に `targetConceptImage`（同じ視点で描いた絵。図面・説明図は不可。組み画像は `targetConceptCrop` で区画を指定）から輝度・コントラスト・細部量の目標値を決め、Round 1 試写で差が大きければ微調整ではなく構造を変更する。

**実行（全エージェント共通の4コマンド。指示文の書き方やエージェントの種類に依存させない）**

| 時点 | コマンド | 結果 |
|---|---|---|
| Round 1 の前 | `python scripts/env_look_preflight.py round0 <review_dir> [--target target.png] [--keywords grass]` | `package-review.json` に `round0Preflight`（上の4点。`todo` → `ok`／`ceiling`／`not_applicable` と根拠1行。1〜3 の `ok`・`ceiling` は根拠画像 `evidenceImage`＝単色表示・物を外した材質だけの画・ポスト入切）を作り、4 の目標値を想定図から自動で入れる。共有シェーダーの関数一覧と `environment-readiness.json` の `testedDecisions`（検証済みの判断）を表示する |
| Look-Dev の各巡 | `python scripts/env_look_preflight.py compare <review_dir> <候補.png>` | 1視点・1太陽角の候補と想定図の差を2つに分けて出す。細部・構図の差 `detailGap`（輝度を標準化した帯ごとの輪郭・細かな質感と明暗の配置。露出・彩度では動かない。近い < 0.20 ≤ 一部の差 < 0.40 ≤ 遠い）と、色調の差 `gap`（固定の10指標。近い < 0.06 ≤ 一部の差 < 0.15 ≤ 遠い）。構造の改善は `detailGap` で判断する |
| 返却の前 | `python scripts/env_look_preflight.py baseline <review_dir> [--against <他の作業フォルダ>]` | 想定図・今回と、既存品の最終画像（`environment-readiness.json` で部品がすべて基準到達のバイオームを先頭に、次に環境パッケージ）を1枚に並べ、`qualityBaseline`（`verdict` not_below／below、要素3件以上、判定者と `reviewerRole` user／independent_agent／self）の枠を作る |
| 返却の前 | `python scripts/build-env-review-page.py <review_dir>` | `imageMetrics`（画像の SHA-256 付き）を書き、比較ページの先頭に並べ比べ、続けて定量比較を載せる |

`check-env-package-review.ps1 -RequireSpatialTechGate` は次を拒否する：`round0Preflight` が無い・未判定、`ceiling` があるのに Round 1 が構造刷新でない、`imageMetrics` が無い・画像と不一致（手入力や古い値）、想定図が図面（`not_comparable`）、`verdict: far` のまま `converged`、構造刷新をしたのに `knowledgeLoopback` が無い、Round 0 の根拠画像が無い、`imageMetrics` が旧版（色調の差だけ）、`qualityBaseline` が無い・未判定・並べ比べ画像と不一致、`below` のまま `converged`／`standalone_unaccepted`、制作担当の自己判定だけで `converged`、撮り直しの前に本人か監査が出した `below`（`qualityBaseline.history`）を自己判定で覆す。`partial` で `converged` と、色調の差だけ下がった巡（`toneOnlyGain`）は警告（差を「なし」と書かない）。

想定図との差の数値は、パッケージ同士の品質を比べられない。2026-11-30 の AlpineRiver は色調の差 0.091 で過去の全パッケージより小さく、細部・構図の差 0.369 も過去品（0.53〜0.90）より小さかったが、本人は既存品より明らかに劣ると判定した。Round 3→5 の色調の差の改善は露出・彩度によるもので、細部・構図の差は 0.352→0.369 と悪化していた。既存品を下回っていないかは並べ比べで判定する。指標は平坦さ・暗部・細部量・想定図の種類の誤りを捉えるが、目の高さの立体量は測れない（草原の 5 巡で輝度の差は小さいまま本人は量不足と判断した）。立体量は `groundEvidence.volumeCheck` と目視で決める。

- **知識還流ルール**: 構造刷新や新技法で画・負荷が改善した場合、その成果を `runtime-state.md`（100行上限で履歴へ押し出される）だけに留めず、完了時に (1) 共通コード/シェーダー（`VastcoreSurfaceTech.hlsl`, `RegionAtmosphere.hlsl` 等）、(2) 本仕様 §3 の標準レシピ、(3) `environment-readiness.json` の `testedDecisions`（採否・条件・数値・再検討の条件。容量で履歴へ移さない）、(4) 機械検証スクリプトのいずれかへ昇格させ、`package-review.json` の `knowledgeLoopback`（`kind`: `shared_code`／`spec`／`tested_decision`／`check_script`、`path`、`note`）に記録する。

---

## 5. 基盤有効化ロードマップと実装状況（Phase S1〜S3）

1. **Phase S1（共通 HLSL 抽出・既存シェーダーのフルPBR化 — 2026-11-30 基盤実装済）**:
   - 共通ヘッダ [VastcoreSurfaceTech.hlsl](../../Assets/Resources/RegionMap3D/VastcoreSurfaceTech.hlsl)（`VastcoreSpecularAA`, `VastcoreSpecularOcclusion`, `VastcoreHeightBlend3`, `VastcoreParallaxOcclusion`, `VastcoreApplyPorousWetness`, `VastcoreInteriorWindow`）と天候・配信ランタイム制御 [VastcoreSpatialRendering.cs](../../Assets/Scripts/RegionMap/View/VastcoreSpatialRendering.cs) を新設。
   - [RegionTownSolid.shader](../../Assets/Resources/RegionMap3D/RegionTownSolid.shader)（＋`TownSolid.mat`）に 5 種の CC0 NormalGL 配線・GGX 鏡面・基礎接地スカート・窓 Interior Mapping・DBuffer Decal・雨天濡れ対応を統合し、[EnvironmentPackageGround.shader](../../Assets/Resources/RegionMap3D/EnvironmentPackageGround.shader) を 3 層 Height Blend＋DBuffer Decal＋雨天水膜対応へ刷新済み。残る洞窟 `CaveStone.shader` は区間E（ジャンル3 Packet）統合時に同基盤へ載せ替える。
2. **Phase S2（URP DBuffer Decal & Mipmap Streaming 有効化 — 2026-11-30 実装済）**:
   - [PC_Renderer.asset](../../Assets/Settings/PC_Renderer.asset) に `DecalRendererFeature`（DBuffer 方式・`AlbedoNormalMAOS`・描画距離 500 m）を登録済み（冪等メニュー [VastcoreSpatialSetupMenu.cs](../../Assets/Scripts/RegionMap/Editor/VastcoreSpatialSetupMenu.cs)）。
   - [TexturePipelineUnity.cs](../../Assets/Scripts/TexturePipeline/Editor/TexturePipelineUnity.cs) で 3D テクスチャ初回取込時の `streamingMipmaps = true` を自動付与し、ランタイム起動時に `QualitySettings.streamingMipmapsActive = true`（予算 768 MB）を有効化済み。
3. **Phase S3（ジャンル別アセット拡充 & GPU Resident Drawer / APV 実機計測 — 次工程）**:
   - ジャンル別制作 ⇄ 独立レビューループ（`D:\AI-Runs\VastCore\mission-packets\GENRE_PROMPTS_AND_REVIEW_LOOP.md` の全6ジャンル＋監査 Packet）により、雨天パック・都市中層棟/2K Trim Sheet・洞窟統合・海岸/水際・森林LOD・遺構/産業 Props を順次拡充し、PC Player で `GPU Resident Drawer` の実フレーム時間を検証する。
