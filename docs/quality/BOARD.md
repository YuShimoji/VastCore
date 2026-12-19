# 品質の盤（自動生成。手で書き換えない）

2026-12-19 21:07 の判定。測定: vastcore.terrain（seed=9, samples=43, commit=b291cf8）、vastcore.coverage（seed=9）、vastcore.assets（fbx=556, commit=b291cf8）。上から順に直す。生成は `judge.py --board`。直したら同じ測定を回し直し、行が消えることを確かめる。

| 順 | 判定 | 基準 | 落ちた数 | 最悪 | 担当 | 直す場所 |
|---|---|---|---|---|---|---|
| 1 | fail | `terrain.texture.patch_lines` 地面の色に四角い継ぎはぎの直線が出ない（本人の指摘） | 31/43 | 16.6 ratio | upper | Assets/Scripts/RegionMap/Core/RegionChunkData.cs（BuildDetailData の sx・sy＝最寄りの升の値）と RegionMapRenderer.cs |
| 2 | fail | `terrain.relief.grid_crease` 山肌に格子の直線の折れ目が出ない（本人の指摘） | 23/23 | 3.42 ratio | upper | Assets/Scripts/RegionMap/Core/RegionChunkData.cs（SampleCoarseBilinear を使う BuildDetailData・sampleOutside） |
| 3 | fail | `terrain.relief.fine_detail` 山肌に歩く大きさの起伏（10〜30 m）がある（本人の指摘） | 19/23 | 0.386 ratio | upper | Assets/Scripts/RegionMap/Core/RegionChunkData.cs（RegionChunkBuilder.DetailHeight） |
| 4 | fail | `world.coverage.dive_packages` 作り込んだ見た目が世界のどこでも効く（本人の指摘） | 1/1 | 0.309 share | upper | docs/02_design/environment-readiness.json の biomes（面積の大きい順に組み込む） |
| 5 | fail | `terrain.seam.lod_step` 近景と中景の境に段ができない（本人の指摘） | 19/43 | 9.36 m | upper | Assets/Scripts/RegionMap/View/RegionChunkStreamer.cs（近景と中景の受け持ちの境）と RegionChunkData.cs |
| 6 | fail | `asset.catalog_size` モデルの大きさが目録（DS-011）の寸法と合う（本人の指摘） | 19/99 | 0.566 log10 | upper | docs/02_design/environment-props-catalog.json（dimensionsM）か、Assets/Art/Models/ の該当 FBX |
| 7 | fail | `terrain.scale.horizon` 山地に立つと周りの山が大きく見える（本人の指摘） | 12/19 | -4.9 deg | upper | Assets/Scripts/RegionMap/Core/RegionGenerator.cs |
| 8 | fail | `terrain.seam.lod_color` 近景と中景の境で地面の色が変わらない（本人の指摘） | 8/43 | 19.8 rgb | upper | Assets/Scripts/RegionMap/Core/RegionMapRenderer.cs（解像度で変わる色の決め方） |
| 9 | fail | `world.coverage.biome_dive` 広いバイオームほど作り込みが入っている（本人の指摘） | 7/10 | 0 weight | upper | docs/02_design/environment-readiness.json |
| 10 | fail | `asset.lod_size` LOD を切り替えても大きさが変わらない（本人の指摘） | 3/81 | 0.103 log10 | upper | Assets/Art/Models/ の該当 Lod1 |
| 11 | fail | `asset.density_consistency` 同じ種類のモデルで細かさがそろう（本人の指摘） | 19/242 | 2.89 log10 | upper | 該当 FBX（粗い側を差し替えるか、細かすぎる側を間引く） |
| 12 | fail | `asset.untextured` 単色のマテリアルのままのモデルが無い（本人の指摘） | 8/44 | 1 share | upper | 該当 FBX の .meta が指すマテリアル |
| 13 | warn | `terrain.seam.near_albedo` 近景チャンクの境で地面の色・模様が切れない（本人の指摘） | 3/43 | 1.66 ratio | upper | Assets/Scripts/RegionMap/Core/RegionChunkData.cs（RegionMapRenderer.Render に渡す窓と、窓ごとに決まる値） |
| 14 | warn | `terrain.seam.mid_albedo` 中景チャンクの境で地面の色・模様が切れない（本人の指摘） | 2/43 | 1.52 ratio | upper | Assets/Scripts/RegionMap/Core/RegionChunkData.cs |
| 15 | warn | `terrain.scale.mountain_relief` 山として塗った所に山の起伏がある（本人の指摘） | 1/1 | 0.607 share | upper | Assets/Scripts/RegionMap/Core/RegionGenerator.cs・RegionSpec.cs（UpliftMeters・MountainAmount とバイオームの決め方） |
| 16 | warn | `terrain.relief.steep_faces` 山地に岩場・崖の急な面がある（本人の指摘） | 2/12 | 0.0313 share | upper | Assets/Scripts/RegionMap/Core/RegionChunkData.cs・RegionMesaWall.cs |
