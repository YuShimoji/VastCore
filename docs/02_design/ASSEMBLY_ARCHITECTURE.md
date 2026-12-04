# VastCore Assembly Architecture (SSOT)

本ドキュメントは VastCore の Unity Assembly Definition (asmdef) の依存と名前空間規約の**唯一の正 (SSOT)** である。
asmdef の追加・変更・参照修正を行う場合、必ず本ドキュメントの表を先に更新し、実装をそれに合わせること。

表と実物の一致、および下の規則 R1〜R4・R6 は、Unity を使わない検査で確かめる。

```powershell
python scripts/check-assemblies.py            # 検査（0 = 通過、1 = 指摘あり、2 = 実行できない）
python scripts/check-assemblies.py --mermaid  # 実際の依存グラフを Mermaid で出す
```

最終更新: 2026-12-05（2026-03-08 版と、その後の追記5つを1つの表にまとめ、実物と合わせた）

---

## 1. 全体の形

系統は2つあり、互いに参照しない。

```text
構造物配置の系統（2026-11-21 から保留）
  Utilities → Core → Generation → WorldGen → Terrain → Player → Camera / UI → Game

地域鳥瞰図と探索の系統（現在の作業）
  Weather ─→ RegionMap ─→ Voyage ←─ NarrativeGen
  Water ──→ CoastalWater
```

矢印の左が下の層で、参照は右（上）から左（下）へだけ向ける。`Vastcore.RegionMap` を `Vastcore.Terrain` などへ依存させないのは、Terrain が Deform・ProBuilder に依存しており、地図の生成と描画にそれらを巻き込まないため。2つの系統を結ぶ必要が出たら、上位側（Game など）から `Vastcore.RegionMap` を参照する。

## 2. アセンブリ一覧

「参照先」はこのプロジェクトの asmdef だけを書く。Unity 標準・パッケージのアセンブリ（`UnityEngine.UI`、`Unity.InputSystem`、URP など）への参照は各 asmdef が正で、この表には書かない。Runtime の「層」は、参照先より大きい整数にする。

<!-- assemblies:begin -->
| Assembly | 種別 | 層 | Directory | autoReferenced | 参照先（プロジェクト内） |
|---|---|---|---|---|---|
| `Vastcore.Utilities` | Runtime | 0 | `Assets/Scripts/Utilities/` | false | - |
| `Vastcore.Core` | Runtime | 1 | `Assets/Scripts/Core/` | false | `Vastcore.Utilities` |
| `Vastcore.Generation` | Runtime | 2 | `Assets/Scripts/Generation/` | false | `Vastcore.Core`, `Vastcore.Utilities` |
| `Vastcore.WorldGen` | Runtime | 3 | `Assets/Scripts/WorldGen/` | false | `Vastcore.Core`, `Vastcore.Generation`, `Vastcore.Utilities` |
| `Vastcore.Terrain` | Runtime | 4 | `Assets/Scripts/Terrain/` | false | `Vastcore.Core`, `Vastcore.Generation`, `Vastcore.Utilities`, `Vastcore.WorldGen` |
| `Vastcore.Player` | Runtime | 5 | `Assets/Scripts/Player/` | false | `Vastcore.Core`, `Vastcore.Generation`, `Vastcore.Terrain`, `Vastcore.Utilities` |
| `Vastcore.Camera` | Runtime | 6 | `Assets/Scripts/Camera/` | false | `Vastcore.Core`, `Vastcore.Player`, `Vastcore.Utilities` |
| `Vastcore.UI` | Runtime | 6 | `Assets/Scripts/UI/` | false | `Vastcore.Core`, `Vastcore.Player`, `Vastcore.Utilities` |
| `Vastcore.Game` | Runtime | 7 | `Assets/Scripts/Game/` | false | `Vastcore.Camera`, `Vastcore.Core`, `Vastcore.Generation`, `Vastcore.Player`, `Vastcore.Terrain`, `Vastcore.UI`, `Vastcore.Utilities` |
| `Vastcore.DeformStubs` | Runtime | 0 | `Assets/Scripts/Deform/` | true | - |
| `Vastcore.Weather` | Runtime | 0 | `Packages/com.vastcore.weather/Runtime/` | false | - |
| `Vastcore.Water` | Runtime | 0 | `Packages/com.vastcore.water/Runtime/` | false | - |
| `NarrativeGen` | Runtime | 0 | `Packages/com.yushimoji.narrativegen/Runtime/` | true | - |
| `Vastcore.ModernCity` | Runtime | 0 | `Assets/Art/ModernCity/` | false | - |
| `Vastcore.RegionMap` | Runtime | 1 | `Assets/Scripts/RegionMap/` | false | `Vastcore.Weather` |
| `Vastcore.CoastalWater` | Runtime | 1 | `Assets/Environments/CoastalWater/` | false | `Vastcore.Water` |
| `Vastcore.Voyage` | Runtime | 2 | `Assets/Scripts/Voyage/` | false | `NarrativeGen`, `Vastcore.RegionMap` |
| `Vastcore.Editor.Root` | Editor | - | `Assets/Editor/` | false | `Vastcore.Core`, `Vastcore.Generation`, `Vastcore.Player`, `Vastcore.Terrain`, `Vastcore.Utilities` |
| `Vastcore.Editor` | Editor | - | `Assets/Scripts/Editor/` | false | `Vastcore.Core`, `Vastcore.Generation`, `Vastcore.Terrain`, `Vastcore.Utilities`, `Vastcore.WorldGen` |
| `Vastcore.Editor.Tools` | Editor | - | `Assets/Editor/Tools/` | false | - |
| `Vastcore.Editor.StructureGenerator` | Editor | - | `Assets/Editor/StructureGenerator/` | false | `Vastcore.Core`, `Vastcore.Generation`, `Vastcore.Terrain`, `Vastcore.Utilities` |
| `Vastcore.RegionMap.Editor` | Editor | - | `Assets/Scripts/RegionMap/Editor/` | false | `Vastcore.RegionMap` |
| `Vastcore.Voyage.Editor` | Editor | - | `Assets/Scripts/Voyage/Editor/` | false | `Vastcore.RegionMap`, `Vastcore.Voyage` |
| `Vastcore.CoastalWater.Editor` | Editor | - | `Assets/Environments/CoastalWater/Editor/` | false | `Vastcore.CoastalWater`, `Vastcore.Water` |
| `Vastcore.ModernCity.Editor` | Editor | - | `Assets/Art/ModernCity/Editor/` | false | `Vastcore.ModernCity` |
| `Vastcore.TexturePipeline.Editor` | Editor | - | `Assets/Scripts/TexturePipeline/Editor/` | false | - |
| `Vastcore.Weather.Editor` | Editor | - | `Packages/com.vastcore.weather/Editor/` | false | `Vastcore.Weather` |
| `Vastcore.Tests.EditMode` | Test | - | `Assets/Tests/EditMode/` | false | `NarrativeGen`, `Vastcore.Camera`, `Vastcore.Core`, `Vastcore.Editor.StructureGenerator`, `Vastcore.Generation`, `Vastcore.Player`, `Vastcore.RegionMap`, `Vastcore.Terrain`, `Vastcore.TexturePipeline.Editor`, `Vastcore.UI`, `Vastcore.Utilities`, `Vastcore.Voyage`, `Vastcore.WorldGen` |
| `Vastcore.Tests.PlayMode` | Test | - | `Assets/Tests/PlayMode/` | false | `Vastcore.Core`, `Vastcore.Player`, `Vastcore.RegionMap`, `Vastcore.Terrain`, `Vastcore.UI` |
<!-- assemblies:end -->

`Assets/TutorialInfo/` の2ファイルだけが asmdef を持たず、既定の `Assembly-CSharp` / `Assembly-CSharp-Editor` に入る。

### 2.1 アセンブリごとの決まり

- **WorldGen**: `Vastcore.Terrain` を参照しない。高さ場との結合は `IHeightmapFieldFactory` で注入し、循環を避ける。
- **Weather（SP-015）・Water（DS-013）**: 配置・時刻・濡れ・海況はシーン単位で、地域データからつなぐ場合は上位側が位置・向き・時刻を渡す。岸の断面と海況は水パッケージへ渡し、浜・道路・撮影は上位の環境サンプル（`Vastcore.CoastalWater`）が持つ。
- **RegionMap（SP-021）**: 住宅の降雨試作は共有 `Vastcore.Weather` の雨幕を使う。`Vastcore.Voyage` を参照しない。
- **Voyage（SP-022）**: `Vastcore.RegionMap` の上位。地図の画面を外から止める・入力を塞ぐ時は `RegionHost`（RegionMap 側の静的な切替）を使う。
- **TexturePipeline.Editor（DS-012）**: どのアセンブリにも依存しない Editor 専用の島。
- **ModernCity**: 街区の環境パッケージ用。実行時は歩行確認の1ファイルで、組み立てと検査は Editor 側が持つ。
- **Tests.PlayMode**: テスト専用だが `Editor` プラットフォームを除外しない。Unity の Editor 上の PlayMode ランナーがそのプラットフォームでスイートを見つけて実行する。
- **DeformStubs**: Deform パッケージが無い環境向けのスタブ。`com.beans.deform` があると `DEFORM_AVAILABLE` が立ち、中身は空になる。

### 2.2 Unity を参照しないソース

次の領域は同じソースを dotnet のコンソールからもコンパイルするので、UnityEngine・UnityEditor の型を入れない。

<!-- unity-free:begin -->
| Directory | 一緒にコンパイルする側 |
|---|---|
| `Assets/Scripts/RegionMap/Core/` | `tools/RegionMapPreview` |
| `Assets/Scripts/TexturePipeline/Editor/Shared/` | `tools/TextureAudit` |
<!-- unity-free:end -->

---

## 3. 絶対ルール

### R1: 循環参照禁止
依存グラフは必ず DAG (有向非循環グラフ) を維持する。追加する参照が既存の逆方向パスを作らないか確認すること。

### R2: レイヤー方向の遵守
**下位 → 上位** への参照は禁止。上位 → 下位のみ許可。Runtime は表の層が小さい方へだけ参照し、Editor・Test を参照しない。Editor は Test を参照しない。

### R3: 名前空間とアセンブリの 1:1 対応
各 asmdef の `rootNamespace` に一致する名前空間（とその下位）のみ使用する。

### R4: 同名型の重複定義禁止
同じ完全修飾名 (namespace + class name) を複数のアセンブリに定義してはならない。
ビルド時に CS0029 (型変換不可) や CS0433 (型の競合) を引き起こす。

### R5: interface を `FindFirstObjectByType<T>()` に渡さない
Unity の generic 制約 `T : UnityEngine.Object` を満たさない interface 型は使用不可。
代わりに `GameObject.FindGameObjectWithTag()` + `GetComponent<T>()` パターンを使う。

### R6: autoReferenced の管理
- `autoReferenced: true` にできるのは**他の名前付きアセンブリから参照されないアセンブリのみ**。
- 現在 `true` なのは `Vastcore.DeformStubs`（どこからも参照されない）と `NarrativeGen`（下の「既知のずれ」）。
- `autoReferenced` の変更は本ドキュメントの更新を必須とする。

### R7: C# 言語バージョンの制約
プロジェクトの C# バージョンは Unity が決定する (現在 C# 9.0)。
C# 10 以降の機能 (引数なし struct コンストラクタ、global using 等) は使用禁止。

### R8: 条件コンパイルシンボルの隔離
`DEFORM_AVAILABLE` 等のオプショナルパッケージに依存するコードは、必ず `#if` ～ `#endif` で**完全に**囲む。`#if` の外側にシンボル参照が漏れてはならない。

R5・R7・R8 は検査スクリプトの対象外で、Unity のコンパイル（[COMPILATION_GUARD_PROTOCOL](../03_guides/COMPILATION_GUARD_PROTOCOL.md)）で確かめる。

---

## 4. 既知のずれ（増やさない）

規則に合っていないが、保留中の系統にあるため今は直していないもの。検査は件数が増えたら失敗にする。直して件数が減ったら、下の表の数も下げる。

### 4.1 既知の名前空間のずれ（R3）

`rootNamespace` の外の名前空間を使うファイルの数。内訳は `python scripts/check-assemblies.py --verbose`。

<!-- known-namespace-drift:begin -->
| Assembly | ファイル数 | 主な中身 |
|---|---|---|
| `Vastcore.Terrain` | 42 | `Vastcore.Generation` 系の名前空間のまま Terrain へ移したファイル |
| `Vastcore.Editor.StructureGenerator` | 20 | `Vastcore.Editor.Generation` 系の名前空間 |
| `Vastcore.Core` | 6 | `Vastcore.Generation.Map`・`Vastcore.UI`・`Vastcore.Utilities`・`Vastcore` |
| `Vastcore.Generation` | 1 | `Vastcore.Core` |
<!-- known-namespace-drift:end -->

### 4.2 そのほか

- `NarrativeGen` は `autoReferenced: true` のまま `Vastcore.Voyage` と `Vastcore.Tests.EditMode` から参照されている（R6。検査は警告で出す）。`false` にする変更は Unity のコンパイル確認とセットで行う。
- 名前空間が違うので R4 には当たらないが、同じ単純名の型が複数ある: `PrimitiveTerrainObject`・`TerrainTile`（`Vastcore.Core` と `Vastcore.Generation`）、`PerformanceMonitor`（`Vastcore.Generation.Map` と、`Vastcore.Core` の中の `Vastcore.UI`）。両方の名前空間を `using` すると CS0104 になる。

---

## 5. 新規アセンブリ追加手順

1. 本ドキュメントの「アセンブリ一覧」に、種別・層・置き場所・参照先を書く
2. 循環参照が発生せず、参照が下の層へだけ向くことを表で確認する
3. asmdef ファイルを作成する（`autoReferenced: false`）
4. 参照元の asmdef に参照を追加する
5. `python scripts/check-assemblies.py` を通す
6. Unity Editor で Reimport → コンパイル成功を確認する

フォルダを空にする時は、そのフォルダの `.meta` も一緒に消す（git は空フォルダを運ばないので `.meta` だけが残る）。

## 6. 型の配置ルール

| 型の用途 | 配置先アセンブリ | 例 |
|----------|----------------|-----|
| ロガー、共通ユーティリティ | `Vastcore.Utilities` | `VastcoreLogger` |
| インターフェース、基底クラス | `Vastcore.Core` | `IPlayerController`, `TerrainSynthesizer` |
| 地形生成データ型、enum | `Vastcore.Generation` | `BiomeType`, `HeightMapChannel`, `BiomePreset` |
| 地形ランタイムシステム | `Vastcore.Terrain` | `IntelligentCacheSystem`, `PlayerTrackingSystem` |
| プレイヤーシステム | `Vastcore.Player` | `PlayerController` |
| UI システム | `Vastcore.UI` | `UIRealtimeManager`, `RealtimeUIBehaviour` |
| 地形生成 (Unity Terrain) | `Vastcore.Generation` | `TerrainGenerator`, `HeightMapGenerator` |
| 地域の生成・鳥瞰図の描画（Unity 非依存） | `Vastcore.RegionMap`（`Core/`） | `RegionGenerator`, `RegionMapRenderer` |
| 地域の3D表示・探索画面 | `Vastcore.RegionMap`（`View/`） | `RegionExplorer`, `RegionPropView` |
| タイトル・船内・会話・画面遷移 | `Vastcore.Voyage` | `VoyageNarrativeSession` |
