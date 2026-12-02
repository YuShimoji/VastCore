# VastCore Assembly Architecture (SSOT)

本ドキュメントは VastCore の Unity Assembly Definition (asmdef) 依存グラフと名前空間規約の**唯一の正 (SSOT)** である。
asmdef の追加・変更・参照修正を行う場合、必ず本ドキュメントを先に更新し、実装をそれに合わせること。

最終更新: 2026-03-08

---

## 1. 依存グラフ (DAG)

```mermaid
graph TD
    subgraph Runtime["Runtime Assemblies"]
        Utilities["Vastcore.Utilities"]
        Core["Vastcore.Core"]
        Generation["Vastcore.Generation"]
        Terrain["Vastcore.Terrain"]
        Player["Vastcore.Player"]
        Camera["Vastcore.Camera"]
        UI["Vastcore.UI"]
        Game["Vastcore.Game"]
    end

    subgraph EditorOnly["Editor-Only Assemblies"]
        EditorRoot["Vastcore.Editor.Root"]
        Editor["Vastcore.Editor"]
        EditorTools["Vastcore.Editor.Tools"]
        EditorStruct["Vastcore.Editor.StructureGenerator"]
    end

    subgraph Test["Test Assemblies"]
        Testing["Vastcore.Testing"]
        TestingRuntime["Vastcore.Testing.Runtime"]
        TestEdit["Vastcore.Tests.EditMode"]
        TestPlay["Vastcore.Tests.PlayMode"]
    end

    subgraph Isolated["Isolated"]
        Legacy["Vastcore.Legacy"]
    end

    Core --> Utilities
    Generation --> Core
    Generation --> Utilities
    Terrain --> Core
    Terrain --> Utilities
    Terrain --> Generation
    Player --> Core
    Player --> Utilities
    Player --> Terrain
    Player --> Generation
    Camera --> Core
    Camera --> Utilities
    Camera --> Player
    UI --> Core
    UI --> Utilities
    UI --> Player
    Game --> Core
    Game --> Utilities
    Game --> Player
    Game --> Terrain
    Game --> Camera
    Game --> Generation
    Game --> UI

    EditorRoot --> Core
    EditorRoot --> Generation
    EditorRoot --> Terrain
    EditorRoot --> Utilities
    Editor --> Core
    Editor --> Utilities
    Editor --> Generation
    Editor --> Terrain
    EditorStruct --> Terrain
    EditorStruct --> Core
    EditorStruct --> Utilities
    EditorStruct --> Generation

    Testing --> Core
    Testing --> Utilities
    Testing --> Generation
    Testing --> Terrain
    Testing --> Player
    Testing --> UI
    TestEdit --> Core
    TestEdit --> Utilities
    TestEdit --> Generation
    TestEdit --> Terrain
    TestEdit --> Player
    TestEdit --> UI
    TestEdit --> Testing
    TestEdit --> EditorStruct
    TestPlay --> Core
    TestPlay --> Player
    TestPlay --> UI
    TestPlay --> Terrain
```

## 2. アセンブリ一覧

### 2.1 Runtime (ランタイム)

| Assembly | Directory | rootNamespace | autoReferenced | 依存先 |
|----------|-----------|---------------|----------------|--------|
| `Vastcore.Utilities` | `Assets/Scripts/Utilities/` | `Vastcore.Utilities` | false | *(none)* |
| `Vastcore.Core` | `Assets/Scripts/Core/` | `Vastcore.Core` | false | Utilities |
| `Vastcore.Generation` | `Assets/Scripts/Generation/` | `Vastcore.Generation` | **true** | Core, Utilities |
| `Vastcore.Terrain` | `Assets/Scripts/Terrain/` | `Vastcore.Terrain` | false | Core, Utilities, Generation |
| `Vastcore.Player` | `Assets/Scripts/Player/` | `Vastcore.Player` | false | Core, Utilities, Terrain, Generation |
| `Vastcore.Camera` | `Assets/Scripts/Camera/` | `Vastcore.Camera` | false | Core, Utilities, Player |
| `Vastcore.UI` | `Assets/Scripts/UI/` | `Vastcore.UI` | false | Core, Utilities, Player |
| `Vastcore.Game` | `Assets/Scripts/Game/` | `Vastcore.Game` | false | Core, Utilities, Player, Terrain, Camera, Generation, UI |

### 2.2 Editor-Only (エディタ専用)

| Assembly | Directory | rootNamespace | 依存先 |
|----------|-----------|---------------|--------|
| `Vastcore.Editor.Root` | `Assets/Editor/` | `Vastcore.Editor` | Core, Generation, Terrain, Utilities |
| `Vastcore.Editor` | `Assets/Scripts/Editor/` | `Vastcore.Editor` | Core, Utilities, Generation, Terrain |
| `Vastcore.Editor.Tools` | `Assets/Editor/Tools/` | `Vastcore.EditorTools` | *(none)* |
| `Vastcore.Editor.StructureGenerator` | `Assets/Editor/StructureGenerator/` | `Vastcore.Editor.StructureGenerator` | Terrain, Core, Utilities, Generation |

### 2.3 Test / Legacy

| Assembly | Directory | rootNamespace |
|----------|-----------|---------------|
| `Vastcore.Testing` | `Assets/Scripts/Testing/` | `Vastcore.Testing` |
| `Vastcore.Testing.Runtime` | `Assets/Scripts/Testing/RuntimeTests/` | `Vastcore.Testing.RuntimeTests` |
| `Vastcore.Tests.EditMode` | `Assets/Tests/EditMode/` | `Vastcore.Tests.EditMode` |
| `Vastcore.Tests.PlayMode` | `Assets/Tests/PlayMode/` | `Vastcore.Tests.PlayMode` |
| `Vastcore.Legacy` | `Assets/_Scripts/` | *(empty)* |

---

## 3. 絶対ルール

### R1: 循環参照禁止
依存グラフは必ず DAG (有向非循環グラフ) を維持する。追加する参照が既存の逆方向パスを作らないか、上記グラフで確認すること。

### R2: レイヤー方向の遵守
```
Utilities → Core → Generation → Terrain / Player → Camera / UI → Game
```
**下位 → 上位** への参照は禁止。上位 → 下位のみ許可。

### R3: 名前空間とアセンブリの 1:1 対応
- 各 asmdef の `rootNamespace` に一致する名前空間のみ使用する。

### R4: 同名型の重複定義禁止
同じ完全修飾名 (namespace + class name) を複数のアセンブリに定義してはならない。
ビルド時に CS0029 (型変換不可) や CS0433 (型の競合) を引き起こす。

### R5: interface を `FindFirstObjectByType<T>()` に渡さない
Unity の generic 制約 `T : UnityEngine.Object` を満たさない interface 型は使用不可。
代わりに `GameObject.FindGameObjectWithTag()` + `GetComponent<T>()` パターンを使う。

### R6: autoReferenced の管理
- `autoReferenced: true` にできるのは**他の名前付きアセンブリから参照されないアセンブリのみ**。
- 現在 `true` が許可されているのは: `Vastcore.Generation`。
- `autoReferenced` の変更は本ドキュメントの更新を必須とする。

### R7: C# 言語バージョンの制約
プロジェクトの C# バージョンは Unity が決定する (現在 C# 9.0)。
C# 10 以降の機能 (引数なし struct コンストラクタ、global using 等) は使用禁止。

### R8: 条件コンパイルシンボルの隔離
`DEFORM_AVAILABLE` 等のオプショナルパッケージに依存するコードは、必ず `#if` ～ `#endif` で**完全に**囲む。`#if` の外側にシンボル参照が漏れてはならない。

---

## 4. 新規アセンブリ追加手順

1. 本ドキュメントの「依存グラフ」と「アセンブリ一覧」に追加先を記載する
2. 循環参照が発生しないことを DAG 上で確認する
3. asmdef ファイルを作成する
4. 参照元の asmdef に参照を追加する
5. Unity Editor で Reimport → コンパイル成功を確認する
6. 本ドキュメントの Mermaid 図を更新する

## 5. 型の配置ルール

| 型の用途 | 配置先アセンブリ | 例 |
|----------|----------------|-----|
| ロガー、共通ユーティリティ | `Vastcore.Utilities` | `VastcoreLogger` |
| インターフェース、基底クラス | `Vastcore.Core` | `IPlayerController`, `TerrainSynthesizer` |
| 地形生成データ型、enum | `Vastcore.Generation` | `BiomeType`, `HeightMapChannel`, `BiomePreset` |
| 地形ランタイムシステム | `Vastcore.Terrain` | `IntelligentCacheSystem`, `PlayerTrackingSystem` |
| プレイヤーシステム | `Vastcore.Player` | `PlayerController` |
| UI システム | `Vastcore.UI` | `UIRealtimeManager`, `RealtimeUIBehaviour` |
| 地形生成 (Unity Terrain) | `Vastcore.Generation` | `TerrainGenerator`, `HeightMapGenerator` |

---

## 6. 2026-02-22 Addendum (WorldGen Assembly)

This addendum documents the new runtime assembly introduced for the volumetric world generation baseline.

### 6.1 New Runtime Assembly

| Assembly | Directory | rootNamespace | autoReferenced | References |
|----------|-----------|---------------|----------------|------------|
| `Vastcore.WorldGen` | `Assets/Scripts/WorldGen/` | `Vastcore.WorldGen` | false | `Vastcore.Core`, `Vastcore.Utilities`, `Vastcore.Generation` |

### 6.2 Reference Updates

- `Vastcore.Terrain` now references `Vastcore.WorldGen`
- `Vastcore.Editor` now references `Vastcore.WorldGen`
- `Vastcore.Testing` now references `Vastcore.WorldGen`
- `Vastcore.Tests.EditMode` now references `Vastcore.WorldGen` (M3 follow-up test coverage)
- `Vastcore.Testing` is configured as test assembly (`optionalUnityReferences: TestAssemblies`) and runs on `Editor` platform for EditMode test discovery
- `Vastcore.Tests.PlayMode` remains a test-only assembly but must not exclude the
  `Editor` platform; Unity's Editor-based PlayMode runner needs that platform to
  discover and execute the suite in local batchmode and CI.

### 6.3 Dependency Direction

Current direction for the new path:

```text
Vastcore.Generation -> Vastcore.WorldGen -> Vastcore.Terrain
```

`Vastcore.WorldGen` does not reference `Vastcore.Terrain`.
Heightmap integration is injected through `IHeightmapFieldFactory` to avoid cyclic dependencies.

---

## 気象パッケージ（SP-015）

| Assembly | Directory | rootNamespace | autoReferenced | References |
|----------|-----------|---------------|----------------|------------|
| `Vastcore.Weather` | `Packages/com.vastcore.weather/Runtime/` | `Vastcore.Weather` | false | UnityEngine、シェーダーは URP 17.3 |
| `Vastcore.Weather.Editor` (Editor only) | `Packages/com.vastcore.weather/Editor/` | `Vastcore.Weather.Editor` | false | `Vastcore.Weather`、`Unity.RenderPipelines.Universal.Runtime` |

気象の配置・時刻・濡れはシーン単位。地域データからつなぐ場合は上位側が位置・向き・時刻を渡す。

## 7. 2026-11-21 Addendum (RegionMap Assembly)

地域鳥瞰図と探索（SP-021）のためのアセンブリ。住宅の降雨試作は共有 `Vastcore.Weather` の雨幕を使用する。探索を利用する側からは `Vastcore.Voyage` が参照する。

| Assembly | Directory | rootNamespace | autoReferenced | References |
|----------|-----------|---------------|----------------|------------|
| `Vastcore.RegionMap` | `Assets/Scripts/RegionMap/` | `Vastcore.RegionMap` | false | `Vastcore.Weather`, `UnityEngine.UI`, `Unity.InputSystem`, `Unity.RenderPipelines.Core.Runtime`, `Unity.RenderPipelines.Universal.Runtime` |
| `Vastcore.RegionMap.Editor` (Editor only) | `Assets/Scripts/RegionMap/Editor/` | `Vastcore.RegionMap.Editor` | false | `Vastcore.RegionMap` |

- `Vastcore.Tests.EditMode` に `Vastcore.RegionMap` への参照を追加した（`RegionMapTests.cs` のため）。
- `Vastcore.Tests.PlayMode` は探索シーンのボタンとゲームパッド操作を検証するため、`Vastcore.RegionMap`、`UnityEngine.UI`、`Unity.InputSystem` を参照する。
- `Assets/Scripts/RegionMap/Core/` は UnityEngine を参照しない。同じソースを `tools/RegionMapPreview`（dotnet コンソール）からもコンパイルするので、ここへ UnityEngine の型を入れない。
- `Vastcore.Terrain` などへ依存させない理由: Terrain は Deform・ProBuilder に依存しており、地図の生成と描画にそれらを巻き込まないため。既存アセンブリと結ぶ必要が出たら（SP-021 段5）、上位側（Game など）から `Vastcore.RegionMap` を参照する。

## 8. 2026-11-27 Addendum (TexturePipeline Editor Assembly)

テクスチャの準備の規則と検査（DS-012 [TEXTURE_PIPELINE_SPEC](TEXTURE_PIPELINE_SPEC.md)）。どのアセンブリにも依存しない Editor 専用の島。

| Assembly | Directory | rootNamespace | autoReferenced | References |
|----------|-----------|---------------|----------------|------------|
| `Vastcore.TexturePipeline.Editor` (Editor only) | `Assets/Scripts/TexturePipeline/Editor/` | `Vastcore.TexturePipeline` | false | *(none)* |

- `Vastcore.Tests.EditMode` に参照を追加した（`TexturePipelineTests.cs` が `Vastcore.RegionMap` の `RegionSurfaceMaps` と規則の一致を確かめるため）。
- `Shared/` は UnityEngine を参照しない。同じソースを `tools/TextureAudit`（dotnet コンソール）からもコンパイルするので、ここへ UnityEngine・UnityEditor の型を入れない。

## 9. 水環境（DS-013）

| Assembly | Directory | autoReferenced | References |
|----------|-----------|----------------|------------|
| `Vastcore.Water` | `Packages/com.vastcore.water/Runtime/` | false | UnityEngine。シェーダーは URP 17.3 の HLSL を使用 |
| `Vastcore.CoastalWater` | `Assets/Environments/CoastalWater/` | false | `Vastcore.Water`, `Unity.InputSystem`, `Unity.RenderPipelines.Universal.Runtime` |
| `Vastcore.CoastalWater.Editor` | `Assets/Environments/CoastalWater/Editor/` | false | `Vastcore.Water`, `Vastcore.CoastalWater`, `Unity.RenderPipelines.Core.Runtime`, `Unity.RenderPipelines.Universal.Runtime` |

岸の断面と海況は水パッケージへ渡す。浜・道路・撮影は上位の環境サンプルが持つ。地域探索への接続点も上位に置く。

## 10. 2026-11-28 Addendum (Voyage Assembly)

タイトル・船内・画面遷移・音（[SP-022](VOYAGE_SPEC.md)）。`Vastcore.RegionMap` の上位に置き、地図の画面を外から止める・入力を塞ぐ時は `RegionHost`（RegionMap 側の静的な切替）を使う。RegionMap から Voyage は参照しない。

| Assembly | Directory | rootNamespace | autoReferenced | References |
|----------|-----------|---------------|----------------|------------|
| `Vastcore.Voyage` | `Assets/Scripts/Voyage/` | `Vastcore.Voyage` | false | `Vastcore.RegionMap`, `UnityEngine.UI`, `Unity.InputSystem`, `Unity.RenderPipelines.Core.Runtime`, `Unity.RenderPipelines.Universal.Runtime` |
| `Vastcore.Voyage.Editor` (Editor only) | `Assets/Scripts/Voyage/Editor/` | `Vastcore.Voyage.Editor` | false | `Vastcore.Voyage`, `Vastcore.RegionMap`, `UnityEngine.UI`, `Unity.InputSystem` |
