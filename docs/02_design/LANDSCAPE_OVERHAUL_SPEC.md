# 広域景観・マップ作成システム全面改修仕様（DS-021）

- **ID**: DS-021
- **作成日**: 2026-12-27
- **ステータス**: draft（設計確定・Phase 0 着手準備完了）
- **上位仕様**: [INVARIANTS.md](../INVARIANTS.md) / [SSOT_WORLD.md](../SSOT_WORLD.md)
- **関連仕様**: [DS-015 環境パッケージ制作パイプライン](ENVIRONMENT_PRODUCTION_PIPELINE.md) / [DS-016 3D空間表現技術](SPATIAL_RENDERING_TECH_SPEC.md) / [DS-017 地表の状態](TERRAIN_SURFACE_COVER_DESIGN.md) / [DS-018 prop の自動判定](PROP_AUTO_GATE_SPEC.md) / [ASSEMBLY_ARCHITECTURE.md](ASSEMBLY_ARCHITECTURE.md)
- **カード**: [VLO-001](../../board/cards/VLO-001.md)〜[VLO-009](../../board/cards/VLO-009.md)

## 本人決定の記録（2026-12-27）

1. **進行中ライン（DS-017 地表作り直し `VGS-001〜021`）との優先順**: VGS ラインを止めず並行で Phase 0〜1（環境摩擦解消・8 層シェーダー・`RegionSurfaceState` 互換化）を先行し、共通基盤を双方へ合流させる。
2. **複数図案→3D 変換（Stage 1）の深度推定バックエンド**: ローカル ONNX（Depth Anything V2 Small/Base、Apache-2.0、オフライン再現・課金なし）＋上面図アンカー最適化を標準経路とする。
3. **正本化とカード起票**: 本設計を `docs/02_design/LANDSCAPE_OVERHAUL_SPEC.md`（DS-021）として正本化し、Phase 0〜4 を `VLO-001〜009` のユニバーサルカードとして登録する。

---

## 1. 背景と現行構造ボトルネックの実測値

フィヨルド全体実験および現行コード調査で確認した、広域自然景観における構造的な 5 つのボトルネックを以下に固定する。

| 対象 | 観測された現行仕様・制約 | 広域景観での破綻点 |
|---|---|---|
| [RegionEnvironmentPackageMenu.cs](../../Assets/Scripts/RegionMap/Editor/RegionEnvironmentPackageMenu.cs) | `DefaultFarClip = 210f`、`farClip` 上限 `5000f`、`FogDensity = 0.001f` 固定、`MaxScaleRatio = 1.35f`、`PackageGroundMaterial` は `layers.Length != 3` で例外 | 数 km 級の山稜・霞に合わず、4 層以上の地質を単一メッシュへ載せられない |
| [RegionEnvironmentPackageMenu.Review.cs](../../Assets/Scripts/RegionMap/Editor/RegionEnvironmentPackageMenu.Review.cs) / [RegionGroundExposure.cs](../../Assets/Scripts/RegionMap/View/RegionGroundExposure.cs) / [RegionGroundExposureMarker.shader](../../Assets/Resources/RegionMap3D/RegionGroundExposureMarker.shader) | `CoverageEdges = { 0f, 12f, 85f }` 固定。マーカーは `ARGB32`（`4 m × 255 = 1020 m` 上限）、かつ `normal.y < 0.72`（約 44° 超）を除外 | 85 m 以遠・1 km 超の遠景と大絶壁（急斜面）が計測対象外になる |
| [EnvironmentPackageGround.shader](../../Assets/Resources/RegionMap3D/EnvironmentPackageGround.shader) | 頂点カラー RGB の 3 層固定、各層単一周期（`_LayerN.x`）＋小振幅 `sin` drift、急斜面は 3 面サンプリング（top + sideX + sideZ） | 大絶壁で格子反復が発生し、4 層以上は別メッシュ分離が必要。急斜面コストも過大 |
| `Assets/Art/EnvironmentPackages/FjordGlacialValley/layout.json` / `scripts/build-fjord-valley.py`（実測時参照・現作業ツリー不在） | `layout.json` が **18,233 行**、`build-fjord-valley.py` が **1,226 行**（制御点 `INLET` と `fbm/ridged/bell` の手書き数式） | 個別パーツ手置きと手書き数式が広域景観のスケールに耐えない |
| [check-env-package-review.ps1](../../scripts/check-env-package-review.ps1) / [unity-slot.ps1](../../scripts/unity-slot.ps1) / [check-textures.ps1](../../scripts/check-textures.ps1) | `stopReason = escalated_boundary` で `qualityBaseline.verdict = below` を許容し EXIT 0 で終了。`D:\vcv\VastCore` の `visual` 枠は 1 本固定・手動同期。`check-textures.ps1` は毎回 `dotnet build` を要求（SDK 不在で終了コード 2） | 未達試作の提出・commit 経路、並列検証競合、同期漏れ、ローカル実行環境依存による検証停止 |

---

## 2. 全体アーキテクチャと本編系統合契約

独立環境パッケージ（DS-015 / DS-016）と本編地域マップ（SP-021 / DS-017 / DS-018）の間で、**データ形式・シェーダー基盤・散布エンジンを共通化**する。

- **アセンブリ境界**: 新規 asmdef は追加せず、[ASSEMBLY_ARCHITECTURE.md](ASSEMBLY_ARCHITECTURE.md) の単方向依存と C# 9.0 制約を維持する。
  - Unity 非依存データ型・計算：`Vastcore.RegionMap`（`Assets/Scripts/RegionMap/Core/`）
  - 実行時描画・散布コンポーネント：`Vastcore.RegionMap`（`Assets/Scripts/RegionMap/View/`）
  - ビルド・レビューメニュー：`Vastcore.RegionMap.Editor`（`Assets/Scripts/RegionMap/Editor/`）
- **本編互換契約**:
  - Field IR の `height.r32`（float32 raw・北西→南東行優先）は DS-017 §5 の `RegionDem` と完全互換とする。
  - Field IR の `macro_state.png` の `A` チャンネル（`Exposure`）および `G` チャンネル（`Wetness`）は DS-017 §7.2 `RegionSurfaceState` と共通定義にする。
  - 広域森林散布は DS-017 §4 の Matérn II 硬い円アルゴリズム（`RegionEcologyScatter`）および `RegionEcologyLayers` の GPU インスタンシング描画を再利用する。
- **性能予算**: 1600×900 での地形増分 **≤ 1.2 ms**、着地・歩行フレーム **≤ 33 ms**。

```mermaid
flowchart TB
  subgraph Authoring["オフライン変換層（Python / Blender CLI・Unity 非依存）"]
    IMG["複数図案 (俯瞰/上面/地上/崖/逆視点) + world_spec.json"]
    ING["tools/landscape_ingest/ 深度抽出・視点整合・フィールド合成"]
    IR["共通 Field IR (fields/) height.r32 / splat_0..1 / macro_state / macro_albedo / macro_normal / forest_density / features.json"]
    BLD["scripts/build_landscape_from_fields.py LOD地形FBX・遠景樹冠シェル・疎な layout.json"]
    IMG --> ING --> IR --> BLD
  end

  subgraph Core["Vastcore.RegionMap (Core: Unity 非依存)"]
    DEM["RegionDem (.r32 共通読込)"]
    STATE["RegionSurfaceState (DS-017 §7.2)"]
    SCAT_CORE["RegionEcologyScatter (Matérn II)"]
  end

  subgraph Runtime["Vastcore.RegionMap (View / Shaders)"]
    SHD["Vastcore/LandscapeGround (8層 Top-3 HeightBlend + Biplanar + 3階層周期)"]
    ECO["RegionPackageScatter / RegionEcologyLayers + RegionLandscapeCanopyShell"]
    WF["RegionPackageWaterfall + RegionWaterfall.shader"]
    EXP["RegionGroundExposure (RGFloat 広域・面分類計測)"]
  end

  subgraph Gate["検証・実行基盤 (scripts/)"]
    ENV["tool-env.ps1 / bootstrap-env.ps1 / check_textures_lite.py"]
    SLOT["unity-slot.ps1 (visual プール) + sync-unity-copy.ps1"]
    CHK["check-env-package-review.ps1 (EXIT 0 / 10 / 1 + Round 0 Capability Gate)"]
  end

  IR -. "本編 -realDem 直結" .-> DEM
  BLD --> SHD
  BLD --> ECO
  BLD --> WF
  STATE --> SHD
  SCAT_CORE --> ECO
  ENV --> CHK
  SLOT --> CHK
```

---

## 3. 広域スケール対応

### 3.1 `layout.json` の `scaleProfile`

`RegionEnvironmentPackageMenu.cs` の `Layout` に `scaleProfile`（省略時は既存互換の `"vignette"`）を追加し、カメラ・霞・影・計測帯を一括連動させる。

| `scaleProfile` | 想定規模 | `farClip` 既定（上限） | `nearClip` | `FogDensity` 既定 | `CoverageEdges` (m) | 遠距離影 |
|---|---|---|---|---|---|---|
| `vignette`（既定） | 〜200 m | 250 m（5000 m） | 0.07 m | `0.0010` | `0, 12, 85` | URP Cascade のみ |
| `corridor` | 200 m〜1.5 km | 1800 m（12000 m） | 0.15 m | `0.00035` | `0, 12, 85, 300, 1000` | Cascade + `RegionShadows.hlsl` |
| `macro_landscape` | 1.5 km〜10 km | 6000 m（12000 m） | 0.25 m | `0.00018` | `0, 15, 85, 300, 1000, 3500` | Cascade + `RegionShadows.hlsl` 必須 |

- `layout.farClip` の検証上限を現行 `5000f` から `12000f` へ引き上げ、明示指定時はプロファイル既定を上書きする。
- `nearClipPlane` をプロファイル連動とし、`farClip = 6000 m` 時の深度バッファ精度劣化（Z-fighting）を防ぐ。

### 3.2 `RegionGroundExposure` の `RGFloat` 広域・絶壁計測化

`RegionGroundExposure.cs` と `RegionGroundExposureMarker.shader` を拡張する。

- **描画フォーマット**: `RenderTextureFormat.ARGB32`（1020 m 上限）から **`RenderTextureFormat.RGFloat`**（32 bit 浮動小数点×2）へ変更する。
  - `R`：カメラからの実距離（m、上限なし）。
  - `G`：面分類 ID（`0 = 空/対象外`, `1 = 緩斜面地面 (normal.y >= 0.72)`, `2 = 急斜面・絶壁 (normal.y < 0.72)`, `3 = 遠景樹冠シェル`）。
- **CSV 出力拡張**: `ground-exposure.csv` に `surface_class` 列（`ground` / `cliff` / `canopy`）を追加する。
  - `ground`（0–85 m）：近中景の地表露出率（既存互換）。
  - `cliff`（85–1000 m）：絶壁面の岩モジュール・濡れ帯・節理カバレッジ。
  - `canopy`（85–3500 m）：中遠景の連続樹林被覆率。
- **計測帯の動的化**: `RegionEnvironmentPackageMenu.Review.cs` の固定 `CoverageEdges = { 0f, 12f, 85f }` を廃止し、`layout.scaleProfile`（または明示指定 `layout.coverageEdges`）から読み取る。

### 3.3 役割別アセット階層と `scaleXYZ` ポリシー分離

`RegionEnvironmentPackageMenu.cs` と `scripts/env_package_code_audit.py` の `scaleXYZ` 制限を `assetClass`（省略時は `scan_near` で既存互換）により分離する。

| `assetClass` | 用途・距離帯 | `scaleXYZ` 軸比上限 | マテリアル条件 | 配置方法 |
|---|---|---|---|---|
| `scan_near`（既定） | 近景スキャン岩・小物（0–60 m） | **1.25**（エンジン上限 1.35） | UV テクスチャ可 | `parts[]` または `scatterLayers[]` |
| `cliff_macro_kit` | 大絶壁モジュール・岩柱・岩棚（30–500 m） | **2.00** | World-Space Biplanar（`rockTextureMetres > 0`）必須 | `parts[]` / `cliffSockets` |
| `canopy_shell` | 遠景連続樹冠シェル（150 m〜数 km） | 地形メッシュ一致（制限外） | 樹冠専用ベイクシェーダー | `canopyShells[]`（1〜2 メッシュ） |

- Track A 標準ラインナップに、**高さ 30〜80 m 級の絶壁マクロモジュール（`nat_macro_cliff_*`：垂直柱・水平節理棚・角礫扇基部）** と **北方針葉樹 3 種×LOD0〜2（`nat_conifer_spruce` / `pine` / `larch`）** を追加する。

---

## 4. 8 層マルチスケール地形シェーダー（`Vastcore/LandscapeGround`）

`EnvironmentPackageGround.shader` の 3 層頂点カラー・単一周期タイリング制限を解消するため、[RegionSurfaceMaterials.hlsl](../../Assets/Resources/RegionMap3D/RegionSurfaceMaterials.hlsl)（`Texture2DArray`＋Biplanar＋TileBreak）と [VastcoreSurfaceTech.hlsl](../../Assets/Resources/RegionMap3D/VastcoreSurfaceTech.hlsl) を統合した新シェーダー **`Vastcore/LandscapeGround`** を導入する（既存 3 層 `groundLayers` は後方互換として維持）。

### 4.1 レイヤーとワールド制御マップ

- **テクスチャ配列（Unity Editor ビルド時に `PackageGroundMaterial` が自動パッキング・キャッシュ）**:
  - `TEXTURE2D_ARRAY(_LayerAlbedo)`：BC7 sRGB、最大 8 スライス
  - `TEXTURE2D_ARRAY(_LayerNormal)`：BC5 Linear（OpenGL Normal）、最大 8 スライス
  - `TEXTURE2D_ARRAY(_LayerHRA)`：BC7 Linear（`R`=Height, `G`=Roughness, `B`=AO, `A`=Porosity）、最大 8 スライス
- **ワールド制御マップ（`worldBounds = float4(minX, minZ, invSizeX, invSizeZ)`）**:
  - `TEXTURE2D(_Splat0)`（RGBA8 Linear）：Layer 0〜3 重み
  - `TEXTURE2D(_Splat1)`（RGBA8 Linear）：Layer 4〜7 重み
  - `TEXTURE2D(_MacroAlbedo)`（BC7 sRGB）：広域オルソ・地質色
  - `TEXTURE2D(_MacroNormal)`（BC5 Linear）：中遠景の大節理・尾根・谷筋法線
  - `TEXTURE2D(_MacroState)`（RGBA8 Linear）：
    - `R` = Macro AO / 明暗変調
    - `G` = **Wetness**（滝飛沫・沢筋・水際濡れ帯 → `VastcoreApplyPorousWetness` 入力。濡れ片麻岩はレイヤー枠を消費しない）
    - `B` = **Snow Mask**（残雪蓄積量 → 法線 Y × Height で窪みから積もる境界を生成）
    - `A` = **Exposure**（DS-017 §7.2 `RegionSurfaceState.Exposure` 共通定義）

### 4.2 GPU 予算内（地形増分 ≤ 1.2 ms）の設計

1. **Top-3 Sparse Layer Blending**: フラグメント冒頭で 8 層重みから算術比較のみで上位 3 スライス（`idx0..2`, `w0..2`）を抽出し、配列サンプルを最大 3 層に制限する。
2. **勾配保持 Biplanar 投影**: 急斜面の 3 面サンプリング（top + sideX + sideZ）を 2 主軸 Biplanar（読込 −33%）へ統一。緩斜面（`geomNormal.y > 0.78`）は 1 面（XZ）のみ。
3. **Near / Meso / Macro の 3 階層周期と距離カリング**:
   - **Near（0–50 m）**: 実寸周期（0.4–1.0/m）＋ 8-offset TileBreak。`viewDist > 120 m` では `[branch]` で読込スキップ。
   - **Meso（15–350 m）**: 同一配列をマクロ周期（0.03–0.08/m）でサンプルし、`smoothstep(20, 110, viewDist)` で Near とブレンドして大絶壁の格子反復を消す。
   - **Macro（80 m〜数 km）**: `_MacroAlbedo` / `_MacroNormal` / `_MacroState` を常時適用。
4. **URP Forward+ 必須契約**: `#pragma multi_compile _ _CLUSTER_LIGHT_LOOP`、`RegionAtmosphere.hlsl`、`RegionShadows.hlsl`、DBuffer Decal、`VastcoreSpecularAA` を必須搭載する。

### 4.3 `layout.json` スキーマ追加（`landscapeMaterial`）

```json
"landscapeMaterial": {
  "worldBounds": [-1200, -1000, 1200, 3200],
  "splat0": "fields/splat_0.png",
  "splat1": "fields/splat_1.png",
  "macroAlbedo": "fields/macro_albedo.png",
  "macroNormal": "fields/macro_normal.png",
  "macroState": "fields/macro_state.png",
  "blendDepth": 0.14,
  "snowLayerIndex": 5,
  "layers": [
    {
      "name": "gneiss_dry",
      "color": "...",
      "normal": "...",
      "nearTile": 0.35,
      "macroTile": 0.025,
      "normalStrength": 0.85,
      "smoothness": 0.18,
      "tint": "#D8DCE0"
    }
  ]
}
```

---

## 5. 共有リグ拡張と 3-Track / 検証ゲート厳格化

### 5.1 共有「滝・流水・飛沫・濡れ帯」システム（`waterfalls[]`）

- **配置先**: `Core/RegionWaterfallSpec.cs`、`View/RegionPackageWaterfall.cs`、`Assets/Resources/RegionMap3D/RegionWaterfall.shader`、`RegionMistVolume.shader`。
- **`layout.json` 項目**: `id`, `lipPosition [x,y,z]`, `basePosition [x,y,z]`, `widthTopM`, `widthBottomM`, `discharge`（0..1）, `profileCurve`, `mistRadiusM`, `wetMarginM`, `foamRadiusM`。
- **描画要素**:
  1. **流水リボン**: 落口→滝壺の細分割メッシュを共有コンポーネント内で生成。デュアルスクロール UV＋法線歪み＋フレネル＋深度ソフトエッジ＋`_FixedTime` 決定論撮影対応。
  2. **飛沫・ミスト**: 滝壺および段差に深度フェード付きソフトビルボード群（`RegionAtmosphere.hlsl` 追従）。
  3. **濡れ帯・白泡**: `wetMarginM` 範囲の岩壁へ DBuffer Wetness Decal（または `_MacroState.g` 焼込）と、着水点の白泡リングを配置。

### 5.2 共有「広域連続森林・遠景樹冠シェル」（`scatterLayers[]` / `canopyShells[]`）

- **配置先**: `View/RegionPackageScatter.cs`（[RegionEcologyLayers.cs](../../Assets/Scripts/RegionMap/View/RegionEcologyLayers.cs) の GPU インスタンシングを再利用）、`View/RegionLandscapeCanopyShell.cs`、`Assets/Resources/RegionMap3D/RegionCanopyShell.shader`。
- **`scatterLayers[]` 項目**: `name`, `densityMask`（R8 PNG）, `worldBounds`, `species[]`（DS-011 カタログ ID と重み）, `spacingM`, `minSlopeDeg`, `maxSlopeDeg`, `minAltitudeM`, `maxAltitudeM`, `maxExposure`, `nearDistanceM`（既定 90）, `midDistanceM`（既定 280）, `seed`。配置は Matérn II（`RegionEcologyScatter`）で決定論・重なりゼロを保証する。
- **`canopyShells[]`**: `build_landscape_from_fields.py` が `forest_density.png > 0.25` の地形領域を法線方向へ 6〜14 m（樹高連動）押し出し、外縁を 0 m へテーパした軽量シェル FBX を自動生成。`RegionCanopyShell.shader` でベイク樹冠色・クラスタ法線・高さノイズ・`T12-SSS` 逆光透過・霞を適用し、180 m 未満は距離フェードで実インスタンス木へ引き渡す。

### 5.3 Round 0 Capability Gate と `check-env-package-review.ps1` の 3 値終了コード化

DS-015 / DS-016 と `check-env-package-review.ps1` を以下へ改定する。

1. **Round 0 Capability Preflight**: Track C 着手前に `python scripts/env_look_preflight.py capability-check <package_dir>` を実行し、想定図の必須要素に対する Track B 共有リグ対応（`waterfalls[]`, `landscapeMaterial`, `scatterLayers[]`）と Track A 実在アセット（別樹種・静的透過板の代用禁止）を検証する。欠落時は Track C を開始せず不足分の Track A/B カードを先行起票する。
2. **3 値終了コード化**:

| 終了コード | ステータス | 条件 | 許可される操作 |
|---|---|---|---|
| `0` | `PASS` | `stopReason` が `converged` または DS-018 自動判定通過の `candidate_ready`、かつ `qualityBaseline.verdict == not_below` | 正本ブランチへの統合・commit 可 |
| `10` | `ESCALATED_NOT_SHIPPABLE` | `stopReason` が `escalated_*`、または `qualityBaseline.verdict == below` | **正本パッケージへの commit 禁止**。`D:\AI-Runs\VastCore\<run>\escalation-packet.json` のみ返却 |
| `1` | `FAIL_CONTRACT` | スキーマ不備・画像重複・`env_package_code_audit.py` ERROR・代用樹種違反 | 修正必須 |

3. **2 巡ハードキャップの境界**: 座標・パラメータ微調整の 2 巡上限は維持。一方、Track A/B 能力不足（未対応要素・樹種欠落）検知時は 2 巡消化を待たず即時 `EXIT 10` で差し戻す。

---

## 6. 「複数図案→Field IR→3D 景観」ローカル変換基盤

手書き数式スクリプトを廃止し、ローカル完結の `tools/landscape_ingest/` と `scripts/build_landscape_from_fields.py` を新設する。

### 6.1 共通 Field IR 仕様（`Assets/Art/EnvironmentPackages/<Id>/fields/`）

| ファイル | 形式 | 内容・用途 |
|---|---|---|
| `fields.json` | UTF-8 JSON | `worldBoundsMeters`, `resolution [W, H]`, `seaLevelY`, `elevationRange`, `views[]`, `sourceImages[]`（SHA-256・出典）, `reproCommand` |
| `height.r32` | float32 raw（北西→南東） | 標高場（m）。**本編 `RegionDem` と完全互換** |
| `macro_albedo.png` | 2048×2048 sRGB PNG | 図案群から投影統合した広域地表色（ライティング除去済み） |
| `macro_normal.png` | 2048×2048 Linear PNG | 標高場＋マクロ節理から計算した広域法線 |
| `splat_0.png` / `splat_1.png` | 2048×2048 Linear RGBA | 最大 8 層の地質重み（正規化 `sum == 1`） |
| `macro_state.png` | 2048×2048 Linear RGBA | `R`=Macro AO, `G`=Wetness, `B`=Snow, `A`=Exposure（DS-017 §7.2） |
| `forest_density.png` | 2048×2048 R8 PNG | 広域森林密度（0..1） |
| `forest_species.png` | 1024×1024 RGBA8 PNG | 樹種構成比（R=針葉高木, G=広葉, B=低木, A=林床岩/倒木） |
| `features.json` | UTF-8 JSON | 海岸線・流路ポリライン、`waterfalls[]`、`cliffSockets[]`、`walk[]` |

### 6.2 4 ステージ処理フロー（Depth Anything V2 ローカル ONNX 採用）

1. **Stage 1（`ingest_extract.py`）**: 複数図案＋`world_spec.json` を取り込み、**Depth Anything V2 Small/Base（Apache-2.0・ローカル ONNX Runtime、CPU/CUDA 両対応）** で正規化相対深度マップを生成。色相/明度/テクスチャ特徴＋パレット定義で意味領域マスク（`water` / `cliff_rock` / `forest` / `grass_moss` / `scree_talus` / `snow` / `waterfall`）を抽出。
2. **Stage 2（`ingest_solve_height.py`）**: 上面/鳥瞰図で水域・海岸線・流路・尾根線のトポロジーを初期固定し、NumPy/SciPy のマルチグリッド最適化（512²→1024²/2048²）で各視点深度・シルエット誤差＋物理制約（水域 `Y <= 0`、安息角 35°、流路単調降下）を解く。図案解像度未満（2〜15 m）の岩肌節理・侵食筋のみ DS-017 §7.5 の侵食フィルタで付加する。
3. **Stage 3（`ingest_derive_fields.py`）**: `height.r32` から `slope`, `curvature`, `flow_accumulation`, `exposure`, `macro_normal` を算出。各視点の色・マスクを Z-buffer 可視性判定付きマルチビュー逆投影で融合し、`macro_albedo.png`・`splat_0/1.png`・`forest_density.png`・`macro_state.png` と `features.json`（`waterfalls[]`, `cliffSockets[]`）を生成。
4. **Stage 4（`reproject_check.py` / `build_landscape_from_fields.py`）**: Unity 起動前に Blender/Python で各図案のカメラ姿勢から簡易再投影レンダリングし、元図案との **シルエット IoU ≥ 0.85・領域 IoU ≥ 0.75** を検証。合格後に LOD0/LOD1 適応地形 FBX、遠景樹冠シェル FBX、疎な `layout.json`（1,000 行未満目標）、`model-source.json` を出力する。

---

## 7. Unity 検証経路と実行環境の摩擦解消

### 7.1 共有写しの自動差分同期・復元と `visual` 枠プール化

- **`scripts/sync-unity-copy.ps1`**:
  - 同期対象は `Assets/`, `Packages/`, `ProjectSettings/`（`Library/`, `Temp/`, `Logs/` は保持）。
  - 写し側 `copy-head.txt` と現作業ツリーの差分＋untracked 候補のみ同期し、`.meta` ペア必須検証と Git LFS 実体検査を行う。
  - 上書き・追加対象を `D:\AI-Runs\VastCore\slots\<slotId>\restore-manifest.json` へ自動記録し、`unity-slot.ps1 release` 時に復元＋SHA-256 照合を通過した場合のみ返却する。
- **`unity-slot.ps1` のプール化**:
  - `strict` 枠は従来どおり全排他・単一枠を維持。
  - `visual` 枠は `D:\AI-Runs\VastCore\slots\pool.json` に複数写し（例：`visual-1 = D:\vcv\VastCore`, `visual-2 = D:\vcv\VastCore2`）を定義可能とし、**VRAM 空き ≥ 6000 MiB かつ `strict` 未使用** なら空き枠を自動割当し `-CopyPath` を返す。

### 7.2 Python / .NET SDK 非依存のツール実行基盤

- **`scripts/tool-env.ps1` / `bootstrap-env.ps1` / `requirements-tools.txt`**:
  - 依存パッケージを `pillow`, `numpy`, `scipy`（任意 `onnxruntime`）に固定。
  - 全 `.ps1` スクリプトは `tool-env.ps1` 経由で以下の優先順に Python を解決する：
    1. `$env:VASTCORE_PYTHON`
    2. `<repo>\.venv\Scripts\python.exe`（`bootstrap-env.ps1` で構築）
    3. Blender 5.2 同梱 Python
    4. グローバル `python`
  - 依存不足時は不足モジュール名と復旧コマンド（`.\scripts\bootstrap-env.ps1`）を出力して `EXIT 2`。
- **`scripts/check-textures.ps1` の 2 層フォールバック**:
  - 層 1：`dotnet --list-sdks` で SDK 9+ が確認できた場合のみ `dotnet build`。不在時はプリビルド済み `TextureAudit.dll` / `TextureAudit.exe` で実行。
  - 層 2：上記も不在時は純 Python の `scripts/check_textures_lite.py`（Pillow のみで `texture-rules.json` の命名・解像度・`.meta`・sRGB/Linear 整合を検査）へ自動切替（警告出力あり）し、検証停止を防ぐ。

---

## 8. 実装ロードマップ・カード一覧（`VLO-001`〜`VLO-009`）

| カード | Phase | 主な変更・新設対象 | 依存 | 合格条件 |
|---|---|---|---|---|
| [VLO-001](../../board/cards/VLO-001.md) | 0-A | `scripts/tool-env.ps1`, `bootstrap-env.ps1`, `requirements-tools.txt`, `check_textures_lite.py`, `check-textures.ps1`, `check-env-package-review.ps1` | — | グローバル python の PIL/numpy 不在かつ .NET SDK 不在でも検証完走 |
| [VLO-002](../../board/cards/VLO-002.md) | 0-B | `scripts/sync-unity-copy.ps1`, `scripts/unity-slot.ps1` | — | 差分同期→自動復元 SHA-256 一致、VRAM 検査付き 2 枠 acquire/release 競合なし |
| [VLO-003](../../board/cards/VLO-003.md) | 1-A | `RegionEnvironmentPackageMenu.cs`, `RegionEnvironmentPackageMenu.Review.cs`, `RegionGroundExposure.cs`, `RegionGroundExposureMarker.shader` | VLO-001, VLO-002 | `scaleProfile` 連動、`RGFloat` で 3500 m 帯と `ground/cliff/canopy` 出力、既存無回帰 |
| [VLO-004](../../board/cards/VLO-004.md) | 1-B | `Assets/Resources/RegionMap3D/LandscapeGround.shader`, `VastcoreSurfaceTech.hlsl`, `RegionEnvironmentPackageMenu.cs` | VLO-003 | 単一地形で 6 層以上＋濡れ/残雪/露出描画、3 層互換、1600×900 地形増分 ≤ 1.2 ms |
| [VLO-005](../../board/cards/VLO-005.md) | 2-A | `RegionPackageScatter.cs`, `RegionLandscapeCanopyShell.cs`, `RegionCanopyShell.shader` | VLO-004 | 1 km 超の連続樹林を `layout.json` 1,000 行未満で近景→遠景接続、≤ 33 ms |
| [VLO-006](../../board/cards/VLO-006.md) | 2-B | `RegionWaterfallSpec.cs`, `RegionPackageWaterfall.cs`, `RegionWaterfall.shader`, `RegionMistVolume.shader` | VLO-004 | `waterfalls[]` で流水・飛沫・濡れ帯・白泡を `_FixedTime` 決定論描画、ERROR 0 |
| [VLO-007](../../board/cards/VLO-007.md) | 2-C | `RegionEnvironmentPackageMenu.cs`, `env_package_code_audit.py`, Track A マクロ崖・針葉樹キット | VLO-003 | `assetClass` 別 `scaleXYZ` 対応、30〜80 m 級崖＆針葉樹キットが DS-018 自動判定通過 |
| [VLO-008](../../board/cards/VLO-008.md) | 3 | `tools/landscape_ingest/`, `scripts/build_landscape_from_fields.py` | VLO-001, VLO-004, VLO-005, VLO-006 | フィヨルド 5 図案→`fields/`（`RegionDem` 互換）生成、シルエット IoU ≥ 0.85・領域 IoU ≥ 0.75 |
| [VLO-009](../../board/cards/VLO-009.md) | 4 | `env_look_preflight.py`, `check-env-package-review.ps1`, DS-015, DS-016 | VLO-005〜008 | Capability Gate・3 値終了コード（0/10/1）稼働、フィヨルド全体が EXIT 0 通過 |
