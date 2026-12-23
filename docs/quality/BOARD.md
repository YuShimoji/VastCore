# 品質の盤（自動生成。手で書き換えない）

2026-12-24 04:15 の判定。測定: vastcore.terrain（seed=9, samples=43, commit=9100e454）、vastcore.coverage（seed=9）、vastcore.assets（fbx=756, commit=9100e454）。上から順に直す。生成は `judge.py --board`。直したら同じ測定を回し直し、行が消えることを確かめる。

| 順 | 判定 | 基準 | 落ちた数 | 最悪 | 担当 | 直す場所 |
|---|---|---|---|---|---|---|
| 1 | fail | `terrain.cover.rock_disagreement` 岩と判定する場所が4か所で一致する（本人の指摘） | 43/43 | 0.517 share | upper | RegionGenerator.cs・RegionMapRenderer.cs・RegionChunkData.cs・RegionTerrain.shader |
| 2 | fail | `terrain.surface.far_color` 近景と遠景の地面の色が一致する（本人の指摘） | 42/43 | 30.1 rgb | upper | RegionChunkData.cs・BuildFarData |
| 3 | fail | `terrain.relief.crest_sharpness` 斜面が滑らかすぎず、稜線と岩の段に鋭さがある（本人の指摘） | 23/23 | 4.7 ratio | upper | Assets/Scripts/RegionMap/Core/RegionChunkData.cs（DetailHeight） |
| 4 | fail | `terrain.cover.bare_slope` 急な斜面がむき出しでなく、岩屑・露岩・小石で覆われる（本人の指摘） | 23/23 | 1 share | upper | Assets/Scripts/RegionMap/Core/RegionEcologyScatter.cs・Assets/Resources/RegionMap3D/Biomes/*.json |
| 5 | fail | `ecology.scatter.boundary_jump` 散布プロファイルの切替で層の密度が急変しない（本人の指摘） | 12/43 | 1 share | upper | RegionChunkStreamer.cs・RegionEcologyScatter.cs |
| 6 | fail | `terrain.surface.meadow_edge` 同じ辺で草原の絵が切れない（本人の指摘） | 9/59 | 1 weight | upper | RegionBiomeSurface.cs・RegionChunkView.cs |
| 7 | fail | `terrain.surface.layer_jump` 生物群の境で地面のテクスチャが急に切り替わらない（本人の指摘） | 9/59 | 1 weight | upper | Assets/Scripts/RegionMap/Core/RegionBiomeSurface.cs・RegionChunkView・RegionBiomeSurface.hlsl |
| 8 | fail | `world.coverage.dive_packages` 作り込んだ見た目が世界のどこでも効く（本人の指摘） | 1/1 | 0.309 share | upper | docs/02_design/environment-readiness.json の biomes（面積の大きい順に組み込む） |
| 9 | fail | `terrain.scale.horizon` 山地に立つと周りの山が大きく見える（本人の指摘） | 11/19 | -4.87 deg | upper | Assets/Scripts/RegionMap/Core/RegionGenerator.cs |
| 10 | fail | `world.coverage.biome_dive` 広いバイオームほど作り込みが入っている（本人の指摘） | 7/10 | 0 weight | upper | docs/02_design/environment-readiness.json |
| 11 | fail | `asset.density_consistency` 同じ種類のモデルで細かさがそろう（本人の指摘） | 2/211 | 1.1 log10 | upper | 該当 FBX（粗い側を差し替えるか、細かすぎる側を間引く） |
| 12 | warn | `terrain.relief.fine_detail` 山肌に歩く大きさの起伏（10〜30 m）がある（本人の指摘） | 8/38 | 0.654 ratio | upper | Assets/Scripts/RegionMap/Core/RegionChunkData.cs（RegionChunkBuilder.DetailHeight） |
| 13 | warn | `terrain.relief.drainage` 山肌の谷がつながり、水の抜けない窪みが散らばらない（本人の指摘） | 8/23 | 0.0323 share | upper | Assets/Scripts/RegionMap/Core/RegionChunkData.cs（RegionChunkBuilder.DetailHeight） |
| 14 | warn | `terrain.relief.crest_strength` 稜と谷筋の曲がりが実在の山並みに届く（細部を消して比だけ上げない）（本人の指摘） | 8/23 | 0.173 1/m | upper | Assets/Scripts/RegionMap/Core/RegionChunkData.cs（DetailHeight） |
| 15 | warn | `terrain.seam.near_albedo` 近景チャンクの境で地面の色・模様が切れない（本人の指摘） | 1/43 | 1.42 ratio | upper | Assets/Scripts/RegionMap/Core/RegionChunkData.cs（RegionMapRenderer.Render に渡す窓と、窓ごとに決まる値） |
| 16 | warn | `terrain.seam.mid_height` 中景チャンクの境で地面の高さがずれない（本人の指摘） | 2/43 | 0.0615 m | upper | Assets/Scripts/RegionMap/Core/RegionChunkData.cs |
| 17 | warn | `asset.catalog_size` モデルの大きさが目録（DS-011）の寸法と合う（本人の指摘） | 1/195 | 0.193 log10 | upper | docs/02_design/environment-props-catalog.json（dimensionsM）か、Assets/Art/Models/ の該当 FBX |

面密度の比較範囲（FBX、未判定・適用外を合格に含めない）: excluded:extent>50m 45 / excluded:far-or-lower-lod 377 / measured 211 / unassessed:group<6 123
