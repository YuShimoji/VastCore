# 品質の盤（自動生成。手で書き換えない）

2026-12-30 07:19 の判定。測定: vastcore.terrain（seed=9, samples=43, commit=a51e5665）、vastcore.coverage（seed=9）、vastcore.grass、vastcore.assets（fbx=769, commit=a51e5665）。上から順に直す。生成は `judge.py --board`。直したら同じ測定を回し直し、行が消えることを確かめる。

| 順 | 判定 | 基準 | 落ちた数 | 最悪 | 担当 | 直す場所 |
|---|---|---|---|---|---|---|
| 1 | fail | `terrain.relief.crest_sharpness` 斜面が滑らかすぎず、稜線と岩の段に鋭さがある（本人の指摘） | 23/23 | 4.7 ratio | upper | Assets/Scripts/RegionMap/Core/RegionChunkData.cs（DetailHeight） |
| 2 | fail | `terrain.cover.bare_slope` 急な斜面がむき出しでなく、岩屑・露岩・小石で覆われる（本人の指摘） | 23/23 | 1 share | upper | Assets/Scripts/RegionMap/Core/RegionEcologyScatter.cs・Assets/Resources/RegionMap3D/Biomes/*.json |
| 3 | fail | `ecology.scatter.boundary_jump` 散布プロファイルの切替で層の密度が急変しない（本人の指摘） | 12/43 | 1 share | upper | RegionChunkStreamer.cs・RegionEcologyScatter.cs |
| 4 | fail | `terrain.seam.near_albedo` 近景チャンクの境で地面の色・模様が切れない（本人の指摘） | 9/43 | 1.84 ratio | upper | Assets/Scripts/RegionMap/Core/RegionChunkData.cs（RegionMapRenderer.Render に渡す窓と、窓ごとに決まる値） |
| 5 | fail | `vegetation.grass.blade_width` 草の葉が短冊（バラン）に見えない（本人の指摘） | 3/3 | 4.24 px | upper | Assets/Scripts/RegionMap/View/RegionOrchardGrass.Recipe.cs（BuildMeadowTurf・BuildMeadowClump・BuildMeadowPanicleLod） |
| 6 | fail | `world.coverage.dive_packages` 作り込んだ見た目が世界のどこでも効く（本人の指摘） | 1/1 | 0 share | upper | docs/02_design/environment-readiness.json の biomes（面積の大きい順に組み込む） |
| 7 | fail | `world.coverage.biome_dive` 広いバイオームほど作り込みが入っている（本人の指摘） | 10/10 | 0 weight | upper | docs/02_design/environment-readiness.json |
| 8 | fail | `terrain.scale.horizon` 山地に立つと周りの山が大きく見える（本人の指摘） | 3/10 | -2.73 deg | upper | Assets/Scripts/RegionMap/Core/RegionGenerator.cs |
| 9 | fail | `asset.density_consistency` 同じ種類のモデルで細かさがそろう（本人の指摘） | 2/211 | 1.1 log10 | upper | 該当 FBX（粗い側を差し替えるか、細かすぎる側を間引く） |
| 10 | warn | `terrain.texture.patch_lines` 地面の色に四角い継ぎはぎの直線が出ない（本人の指摘） | 9/43 | 2.57 ratio | upper | Assets/Scripts/RegionMap/Core/RegionChunkData.cs（BuildDetailData の sx・sy＝最寄りの升の値）と RegionMapRenderer.cs |
| 11 | warn | `terrain.relief.fine_detail` 山肌に歩く大きさの起伏（10〜30 m）がある（本人の指摘） | 8/38 | 0.654 ratio | upper | Assets/Scripts/RegionMap/Core/RegionChunkData.cs（RegionChunkBuilder.DetailHeight） |
| 12 | warn | `terrain.relief.drainage` 山肌の谷がつながり、水の抜けない窪みが散らばらない（本人の指摘） | 8/23 | 0.0323 share | upper | Assets/Scripts/RegionMap/Core/RegionChunkData.cs（RegionChunkBuilder.DetailHeight） |
| 13 | warn | `terrain.relief.crest_strength` 稜と谷筋の曲がりが実在の山並みに届く（細部を消して比だけ上げない）（本人の指摘） | 8/23 | 0.173 1/m | upper | Assets/Scripts/RegionMap/Core/RegionChunkData.cs（DetailHeight） |
| 14 | warn | `terrain.seam.mid_height` 中景チャンクの境で地面の高さがずれない（本人の指摘） | 2/43 | 0.0615 m | upper | Assets/Scripts/RegionMap/Core/RegionChunkData.cs |
| 15 | warn | `asset.catalog_size` モデルの大きさが目録（DS-011）の寸法と合う（本人の指摘） | 1/195 | 0.193 log10 | upper | docs/02_design/environment-props-catalog.json（dimensionsM）か、Assets/Art/Models/ の該当 FBX |
| 16 | fail | `asset.pivot` 根元が置き方ごとの接地範囲に収まる | 55/195 | 3.15 ratio | upper | 該当 Lod0 の原点 |

面密度の比較範囲（FBX、未判定・適用外を合格に含めない）: excluded:extent>50m 48 / excluded:far-or-lower-lod 382 / measured 211 / unassessed:group<6 128

## 検査の穴

- `C-20261128-1` 「Canvasで描画した理想図と、実際に作成して作業区切りで提出されたスクリーンショットはかなりかけ離れています」: 基準が無い（測る方法が未定）
- `C-20261130-1` 「草のボリュームが足りないと繰り返し伝えているがAsset作り直しを行わない。」: 基準が無い（測る方法が未定）
- `C-20261229-1` 「以前の崖の提出物のように、できていないものはできていないと批判的にメタレビューし、改善するシステムを組み上げてください。」: 基準が無い（測る方法が未定）
