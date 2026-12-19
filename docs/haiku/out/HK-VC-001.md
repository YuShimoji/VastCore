# HK-VC-001 結果

Status: done
実行: Claude Haiku 5.5 (claude-haiku-5-5) 2026-12-19 19:54 JST（機器の時計。カードの日付 2026-12-20 とは1日ずれている） / 基準 commit 7096bad7

## 結論
- `check-assemblies.py` は asmdef 29 件、error 0・warning 0、終了コード 0。Mermaid 出力も終了コード 0。
- 依存されている数の上位は `Vastcore.Core` と `Vastcore.Utilities`（各 12）、次に `Vastcore.Generation`（8）、`Vastcore.Terrain`（7）、`Vastcore.Player`（6）。
- 表は 29 行（asmdef 件数と一致）。ファイルは変更していない（`.asmdef`・`ASSEMBLY_ARCHITECTURE.md` は未変更）。

## 見つけたこと
| 順位 | アセンブリ | 依存されている数 |
|---|---|---|
| 1 | `Vastcore.Core` | 12 |
| 1 | `Vastcore.Utilities` | 12 |
| 3 | `Vastcore.Generation` | 8 |
| 4 | `Vastcore.Terrain` | 7 |
| 5 | `Vastcore.Player` | 6 |

依存先と依存されている数は、下の Mermaid（検査スクリプトの出力）の辺を数えた。種類は名前とフォルダから分類した（推測を含む。確かめていないこと参照）。

## 依存地図（表）
表は `docs/02_design/ASSEMBLY_ARCHITECTURE.md` の一覧と同じ依存関係を示す。

| 名前 | 種類 | フォルダ | 依存先 | 依存されている数 |
|---|---|---|---|---|
| Vastcore.ModernCity.Editor | Editor | Assets/Art/ModernCity/Editor | Vastcore.ModernCity | 0 |
| Vastcore.ModernCity | Runtime | Assets/Art/ModernCity | - | 1 |
| Vastcore.Editor.StructureGenerator | Editor | Assets/Editor/StructureGenerator | Vastcore.Core, Vastcore.Generation, Vastcore.Terrain, Vastcore.Utilities | 1 |
| Vastcore.Editor.Tools | Editor | Assets/Editor/Tools | - | 0 |
| Vastcore.Editor.Root | Editor | Assets/Editor | Vastcore.Core, Vastcore.Generation, Vastcore.Player, Vastcore.Terrain, Vastcore.Utilities | 0 |
| Vastcore.CoastalWater.Editor | Editor | Assets/Environments/CoastalWater/Editor | Vastcore.CoastalWater, Vastcore.Water | 0 |
| Vastcore.CoastalWater | Runtime | Assets/Environments/CoastalWater | Vastcore.Water | 1 |
| Vastcore.Camera | Runtime | Assets/Scripts/Camera | Vastcore.Core, Vastcore.Player, Vastcore.Utilities | 2 |
| Vastcore.Core | Runtime | Assets/Scripts/Core | Vastcore.Utilities | 12 |
| Vastcore.DeformStubs | Runtime | Assets/Scripts/Deform | - | 0 |
| Vastcore.Editor | Editor | Assets/Scripts/Editor | Vastcore.Core, Vastcore.Generation, Vastcore.Terrain, Vastcore.Utilities, Vastcore.WorldGen | 0 |
| Vastcore.Game | Runtime | Assets/Scripts/Game | Vastcore.Camera, Vastcore.Core, Vastcore.Generation, Vastcore.Player, Vastcore.Terrain, Vastcore.UI, Vastcore.Utilities | 0 |
| Vastcore.Generation | Runtime | Assets/Scripts/Generation | Vastcore.Core, Vastcore.Utilities | 8 |
| Vastcore.Player | Runtime | Assets/Scripts/Player | Vastcore.Core, Vastcore.Generation, Vastcore.Terrain, Vastcore.Utilities | 6 |
| Vastcore.RegionMap.Editor | Editor | Assets/Scripts/RegionMap/Editor | Vastcore.RegionMap | 0 |
| Vastcore.RegionMap | Runtime | Assets/Scripts/RegionMap | Vastcore.Weather | 5 |
| Vastcore.Terrain | Runtime | Assets/Scripts/Terrain | Vastcore.Core, Vastcore.Generation, Vastcore.Utilities, Vastcore.WorldGen | 7 |
| Vastcore.TexturePipeline.Editor | Editor | Assets/Scripts/TexturePipeline/Editor | - | 1 |
| Vastcore.UI | Runtime | Assets/Scripts/UI | Vastcore.Core, Vastcore.Player, Vastcore.Utilities | 3 |
| Vastcore.Utilities | Runtime | Assets/Scripts/Utilities | - | 12 |
| Vastcore.Voyage.Editor | Editor | Assets/Scripts/Voyage/Editor | Vastcore.RegionMap, Vastcore.Voyage | 0 |
| Vastcore.Voyage | Runtime | Assets/Scripts/Voyage | NarrativeGen, Vastcore.RegionMap | 2 |
| Vastcore.WorldGen | Runtime | Assets/Scripts/WorldGen | Vastcore.Core, Vastcore.Generation, Vastcore.Utilities | 3 |
| Vastcore.Tests.EditMode | Test | Assets/Tests/EditMode | NarrativeGen, Vastcore.Camera, Vastcore.Core, Vastcore.Editor.StructureGenerator, Vastcore.Generation, Vastcore.Player, Vastcore.RegionMap, Vastcore.Terrain, Vastcore.TexturePipeline.Editor, Vastcore.UI, Vastcore.Utilities, Vastcore.Voyage, Vastcore.WorldGen | 0 |
| Vastcore.Tests.PlayMode | Test | Assets/Tests/PlayMode | Vastcore.Core, Vastcore.Player, Vastcore.RegionMap, Vastcore.Terrain, Vastcore.UI | 0 |
| Vastcore.Water | Runtime | Packages/com.vastcore.water/Runtime | - | 2 |
| Vastcore.Weather.Editor | Editor | Packages/com.vastcore.weather/Editor | Vastcore.Weather | 0 |
| Vastcore.Weather | Runtime | Packages/com.vastcore.weather/Runtime | - | 2 |
| NarrativeGen | Runtime | Packages/com.yushimoji.narrativegen/Runtime | - | 2 |

## Mermaid（`python scripts/check-assemblies.py --mermaid` の出力をそのまま）

```mermaid
graph TD
    subgraph Runtime
        NarrativeGen["NarrativeGen"]
        Vastcore_Camera["Vastcore.Camera"]
        Vastcore_CoastalWater["Vastcore.CoastalWater"]
        Vastcore_Core["Vastcore.Core"]
        Vastcore_DeformStubs["Vastcore.DeformStubs"]
        Vastcore_Game["Vastcore.Game"]
        Vastcore_Generation["Vastcore.Generation"]
        Vastcore_ModernCity["Vastcore.ModernCity"]
        Vastcore_Player["Vastcore.Player"]
        Vastcore_RegionMap["Vastcore.RegionMap"]
        Vastcore_Terrain["Vastcore.Terrain"]
        Vastcore_UI["Vastcore.UI"]
        Vastcore_Utilities["Vastcore.Utilities"]
        Vastcore_Voyage["Vastcore.Voyage"]
        Vastcore_Water["Vastcore.Water"]
        Vastcore_Weather["Vastcore.Weather"]
        Vastcore_WorldGen["Vastcore.WorldGen"]
    end
    subgraph Editor
        Vastcore_CoastalWater_Editor["Vastcore.CoastalWater.Editor"]
        Vastcore_Editor["Vastcore.Editor"]
        Vastcore_Editor_Root["Vastcore.Editor.Root"]
        Vastcore_Editor_StructureGenerator["Vastcore.Editor.StructureGenerator"]
        Vastcore_Editor_Tools["Vastcore.Editor.Tools"]
        Vastcore_ModernCity_Editor["Vastcore.ModernCity.Editor"]
        Vastcore_RegionMap_Editor["Vastcore.RegionMap.Editor"]
        Vastcore_TexturePipeline_Editor["Vastcore.TexturePipeline.Editor"]
        Vastcore_Voyage_Editor["Vastcore.Voyage.Editor"]
        Vastcore_Weather_Editor["Vastcore.Weather.Editor"]
    end
    subgraph Test
        Vastcore_Tests_EditMode["Vastcore.Tests.EditMode"]
        Vastcore_Tests_PlayMode["Vastcore.Tests.PlayMode"]
    end
    Vastcore_Camera --> Vastcore_Core
    Vastcore_Camera --> Vastcore_Player
    Vastcore_Camera --> Vastcore_Utilities
    Vastcore_CoastalWater --> Vastcore_Water
    Vastcore_CoastalWater_Editor --> Vastcore_CoastalWater
    Vastcore_CoastalWater_Editor --> Vastcore_Water
    Vastcore_Core --> Vastcore_Utilities
    Vastcore_Editor --> Vastcore_Core
    Vastcore_Editor --> Vastcore_Generation
    Vastcore_Editor --> Vastcore_Terrain
    Vastcore_Editor --> Vastcore_Utilities
    Vastcore_Editor --> Vastcore_WorldGen
    Vastcore_Editor_Root --> Vastcore_Core
    Vastcore_Editor_Root --> Vastcore_Generation
    Vastcore_Editor_Root --> Vastcore_Player
    Vastcore_Editor_Root --> Vastcore_Terrain
    Vastcore_Editor_Root --> Vastcore_Utilities
    Vastcore_Editor_StructureGenerator --> Vastcore_Core
    Vastcore_Editor_StructureGenerator --> Vastcore_Generation
    Vastcore_Editor_StructureGenerator --> Vastcore_Terrain
    Vastcore_Editor_StructureGenerator --> Vastcore_Utilities
    Vastcore_Game --> Vastcore_Camera
    Vastcore_Game --> Vastcore_Core
    Vastcore_Game --> Vastcore_Generation
    Vastcore_Game --> Vastcore_Player
    Vastcore_Game --> Vastcore_Terrain
    Vastcore_Game --> Vastcore_UI
    Vastcore_Game --> Vastcore_Utilities
    Vastcore_Generation --> Vastcore_Core
    Vastcore_Generation --> Vastcore_Utilities
    Vastcore_ModernCity_Editor --> Vastcore_ModernCity
    Vastcore_Player --> Vastcore_Core
    Vastcore_Player --> Vastcore_Generation
    Vastcore_Player --> Vastcore_Terrain
    Vastcore_Player --> Vastcore_Utilities
    Vastcore_RegionMap --> Vastcore_Weather
    Vastcore_RegionMap_Editor --> Vastcore_RegionMap
    Vastcore_Terrain --> Vastcore_Core
    Vastcore_Terrain --> Vastcore_Generation
    Vastcore_Terrain --> Vastcore_Utilities
    Vastcore_Terrain --> Vastcore_WorldGen
    Vastcore_Tests_EditMode --> NarrativeGen
    Vastcore_Tests_EditMode --> Vastcore_Camera
    Vastcore_Tests_EditMode --> Vastcore_Core
    Vastcore_Tests_EditMode --> Vastcore_Editor_StructureGenerator
    Vastcore_Tests_EditMode --> Vastcore_Generation
    Vastcore_Tests_EditMode --> Vastcore_Player
    Vastcore_Tests_EditMode --> Vastcore_RegionMap
    Vastcore_Tests_EditMode --> Vastcore_Terrain
    Vastcore_Tests_EditMode --> Vastcore_TexturePipeline_Editor
    Vastcore_Tests_EditMode --> Vastcore_UI
    Vastcore_Tests_EditMode --> Vastcore_Utilities
    Vastcore_Tests_EditMode --> Vastcore_Voyage
    Vastcore_Tests_EditMode --> Vastcore_WorldGen
    Vastcore_Tests_PlayMode --> Vastcore_Core
    Vastcore_Tests_PlayMode --> Vastcore_Player
    Vastcore_Tests_PlayMode --> Vastcore_RegionMap
    Vastcore_Tests_PlayMode --> Vastcore_Terrain
    Vastcore_Tests_PlayMode --> Vastcore_UI
    Vastcore_UI --> Vastcore_Core
    Vastcore_UI --> Vastcore_Player
    Vastcore_UI --> Vastcore_Utilities
    Vastcore_Voyage --> NarrativeGen
    Vastcore_Voyage --> Vastcore_RegionMap
    Vastcore_Voyage_Editor --> Vastcore_RegionMap
    Vastcore_Voyage_Editor --> Vastcore_Voyage
    Vastcore_Weather_Editor --> Vastcore_Weather
    Vastcore_WorldGen --> Vastcore_Core
    Vastcore_WorldGen --> Vastcore_Generation
    Vastcore_WorldGen --> Vastcore_Utilities
```

## 根拠
- `python scripts/check-assemblies.py` → 最終行 `assembly check: asmdef 29 件、error 0・warning 0`、終了コード 0。
- `python scripts/check-assemblies.py --mermaid` → 終了コード 0。出力は上の Mermaid（辺の数は同出力の `-->` 行を数えた）。
- `find Assets Packages -name '*.asmdef'` → 29 件（`asmdef` 一覧は作業用の一時ファイルに保存、リポジトリには入れていない）。
- `docs/02_design/ASSEMBLY_ARCHITECTURE.md` §2 の表（先頭〜`Vastcore.RegionMap.Editor` 行）と Mermaid の依存先は一致を目視で確認した。

## 確かめていないこと
- 種別（Runtime/Editor/Test）は asmdef の名前とフォルダから推測で分類した。`includePlatforms` 等の asmdef 項目を厳密には突き合わせていない。
- §2 表の残り行（テスト・後半の Editor 行）を 1 行ずつ突き合わせてはいない。
- 依存数は検査スクリプトが読んだ参照だけで数えた。Unity の標準・パッケージへの参照は含まない（文書の方針どおり）。
- 機器の時計（2026-12-19）とカードの日付（2026-12-20）がずれている。結果の日時はどちらが正かを確かめていない。
- 実行: 2026-12-19 の時計を使った。

## 次のカード案
- 変更影響の見積もり用に、`Vastcore.Core`・`Vastcore.Utilities` を変えたときに再コンパイルの対象になる asmdef を一覧にする（書くだけ）。
