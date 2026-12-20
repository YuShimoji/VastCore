# 品質の盤（自動生成。手で書き換えない）

2026-12-20 19:24 の判定。測定: vastcore.terrain（seed=9, samples=43, commit=89d9fb38）、vastcore.coverage（seed=9）、vastcore.assets（fbx=557, commit=89d9fb38）。上から順に直す。生成は `judge.py --board`。直したら同じ測定を回し直し、行が消えることを確かめる。

| 順 | 判定 | 基準 | 落ちた数 | 最悪 | 担当 | 直す場所 |
|---|---|---|---|---|---|---|
| 1 | fail | `ecology.scatter.overlap` 植生と岩が互いに刺さらず、一般的な散布ツールのように間を空けて置かれる（本人の指摘） | 43/43 | 0.447 share | upper | Assets/Scripts/RegionMap/Core/RegionEcologyScatter.cs |
| 2 | fail | `terrain.texture.patch_lines` 地面の色に四角い継ぎはぎの直線が出ない（本人の指摘） | 30/43 | 8.99 ratio | upper | Assets/Scripts/RegionMap/Core/RegionChunkData.cs（BuildDetailData の sx・sy＝最寄りの升の値）と RegionMapRenderer.cs |
| 3 | fail | `terrain.relief.crest_sharpness` 斜面が滑らかすぎず、稜線と岩の段に鋭さがある（本人の指摘） | 23/23 | 4.7 ratio | upper | Assets/Scripts/RegionMap/Core/RegionChunkData.cs（DetailHeight） |
| 4 | fail | `terrain.cover.bare_slope` 急な斜面がむき出しでなく、岩屑・露岩・小石で覆われる（本人の指摘） | 23/23 | 0.999 share | upper | Assets/Scripts/RegionMap/Core/RegionEcologyScatter.cs・Assets/Resources/RegionMap3D/Biomes/*.json |
| 5 | fail | `terrain.surface.layer_jump` 生物群の境で地面のテクスチャが急に切り替わらない（本人の指摘） | 22/43 | 1 weight | upper | Assets/Scripts/RegionMap/Core/RegionBiomeSurface.cs・RegionChunkView・RegionBiomeSurface.hlsl |
| 6 | fail | `terrain.seam.near_albedo` 近景チャンクの境で地面の色・模様が切れない（本人の指摘） | 15/43 | 2.6 ratio | upper | Assets/Scripts/RegionMap/Core/RegionChunkData.cs（RegionMapRenderer.Render に渡す窓と、窓ごとに決まる値） |
| 7 | fail | `world.coverage.dive_packages` 作り込んだ見た目が世界のどこでも効く（本人の指摘） | 1/1 | 0.309 share | upper | docs/02_design/environment-readiness.json の biomes（面積の大きい順に組み込む） |
| 8 | fail | `terrain.seam.lod_color` 近景と中景の境で地面の色が変わらない（本人の指摘） | 29/43 | 18.3 rgb | upper | Assets/Scripts/RegionMap/Core/RegionMapRenderer.cs（解像度で変わる色の決め方） |
| 9 | fail | `asset.catalog_size` モデルの大きさが目録（DS-011）の寸法と合う（本人の指摘） | 29/126 | 0.868 log10 | upper | docs/02_design/environment-props-catalog.json（dimensionsM）か、Assets/Art/Models/ の該当 FBX |
| 10 | fail | `terrain.scale.horizon` 山地に立つと周りの山が大きく見える（本人の指摘） | 11/19 | -4.87 deg | upper | Assets/Scripts/RegionMap/Core/RegionGenerator.cs |
| 11 | fail | `world.coverage.biome_dive` 広いバイオームほど作り込みが入っている（本人の指摘） | 7/10 | 0 weight | upper | docs/02_design/environment-readiness.json |
| 12 | fail | `asset.lod_size` LOD を切り替えても大きさが変わらない（本人の指摘） | 3/107 | 0.103 log10 | upper | Assets/Art/Models/ の該当 Lod1 |
| 13 | fail | `asset.density_consistency` 同じ種類のモデルで細かさがそろう（本人の指摘） | 19/242 | 2.89 log10 | upper | 該当 FBX（粗い側を差し替えるか、細かすぎる側を間引く） |
| 14 | fail | `asset.untextured` 単色のマテリアルのままのモデルが無い（本人の指摘） | 8/44 | 1 share | upper | 該当 FBX の .meta が指すマテリアル |
| 15 | warn | `terrain.relief.fine_detail` 山肌に歩く大きさの起伏（10〜30 m）がある（本人の指摘） | 8/38 | 0.654 ratio | upper | Assets/Scripts/RegionMap/Core/RegionChunkData.cs（RegionChunkBuilder.DetailHeight） |
| 16 | warn | `terrain.relief.drainage` 山肌の谷がつながり、水の抜けない窪みが散らばらない（本人の指摘） | 8/23 | 0.0323 share | upper | Assets/Scripts/RegionMap/Core/RegionChunkData.cs（RegionChunkBuilder.DetailHeight） |
| 17 | warn | `terrain.seam.mid_height` 中景チャンクの境で地面の高さがずれない（本人の指摘） | 2/43 | 0.0615 m | upper | Assets/Scripts/RegionMap/Core/RegionChunkData.cs |
| 18 | warn | `terrain.seam.mid_albedo` 中景チャンクの境で地面の色・模様が切れない（本人の指摘） | 1/43 | 1.44 ratio | upper | Assets/Scripts/RegionMap/Core/RegionChunkData.cs |
| 19 | warn | `terrain.scale.mountain_relief` 山として塗った所に山の起伏がある（本人の指摘） | 1/1 | 0.607 share | upper | Assets/Scripts/RegionMap/Core/RegionGenerator.cs・RegionSpec.cs（UpliftMeters・MountainAmount とバイオームの決め方） |
