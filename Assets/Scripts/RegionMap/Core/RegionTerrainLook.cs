using System;
using System.Threading.Tasks;

namespace Vastcore.RegionMap
{
    public enum RegionGrasslandStyle { Continuous, Previous, Denser, Overlapping, Tussocks, TussockGeometry, Colonies }

    /// <summary>
    /// 決まった視点 1 つ。位置は、場面の中心（RegionLookSpec.CenterMapX・Y）からの東・南への距離（m）と、その場所の地面からの高さ（m）。
    /// </summary>
    [Serializable]
    public sealed class RegionLookViewpoint
    {
        public string Name;
        public float EyeEast, EyeSouth, EyeAbove;
        public float TargetEast, TargetSouth, TargetAbove;
        public float FovDegrees = 40f;

        public RegionLookViewpoint()
        {
        }

        public RegionLookViewpoint(string name, float eyeEast, float eyeSouth, float eyeAbove, float targetEast, float targetSouth, float targetAbove, float fov)
        {
            Name = name;
            EyeEast = eyeEast; EyeSouth = eyeSouth; EyeAbove = eyeAbove;
            TargetEast = targetEast; TargetSouth = targetSouth; TargetAbove = targetAbove;
            FovDegrees = fov;
        }
    }

    /// <summary>
    /// 見え方の想定（docs/02_design/REGION_TERRAIN_LOOK_SPEC.md）と見比べる場面の指定。
    /// 既定は seed 9 の南の乾いた平原（X43.61 Y76.92）。1 km 四方を 1 m の格子で作り、そのまわり 6 km 四方を粗い格子で作る
    /// （遠景は 2〜5 km 先を見るので、1 km の窓だけでは足りない）。
    /// </summary>
    [Serializable]
    public sealed class RegionLookSpec
    {
        public float CenterMapX = 43.61f;
        public float CenterMapY = 76.92f;

        /// <summary>細かく作る窓の一辺（km）。実際の一辺は、外側の格子の線に合わせて少し変わる。</summary>
        public float InnerKm = 1f;

        /// <summary>外側の窓の一辺（km）。</summary>
        public float OuterKm = 6f;

        /// <summary>内側・外側それぞれの一辺のセル数。</summary>
        public int Resolution = 1024;

        public float Mesa = 1f;

        /// <summary>
        /// 土砂の場の強さ（RegionDetailSpec.Sediment）。1 が標準で、崖の落ち口の下に岩屑の溝と錐、裾に扇状地ができ、
        /// 内外の窓が土砂の地図（Deposit・Wear・SedimentFlow・Scree・Coarse）を持つ。0 で土砂の場を流さない（T3 より前の地形）。
        /// </summary>
        public float Sediment = 1f;

        public bool Rocks = true;

        /// <summary>
        /// 岩と地面のなじませと分級（T4）。土砂の地図のある窓で、大きい岩を錐の裾とその先へ寄せ、根元に土砂をためて岩を少し埋め、
        /// 岩の下の方を地面の色へつなぐ。土砂の地図が無い時（Sediment 0）は何もしない。false で T3 までの置き方と描き方。
        /// </summary>
        public bool RockGround = true;

        public bool Vegetation = true;
        public bool GrasslandCover = true;
        public RegionGrasslandStyle GrasslandStyle = RegionGrasslandStyle.Colonies;
        public bool Props = false;
        public int PropsSeedOffset = 0;
        /// <summary>
        /// DS-011 の実アセットの差し替え口。true で、Props の Proof に加えて Assets/Art/Models/ の実モデル（Unity が取り込める形式）と
        /// 共有の写真素材の材質（V4 の明るさ・V7 の砂塵と地面なじませ）で置いた組も作る。既定は切（今までの比較は変わらない）。
        /// </summary>
        public bool PropsRealAssets = false;

        /// <summary>DS-012 草原環境セットサンプル用。true で草原座標に 8 ファミリ・19 変種の実モデルサンプルを並べる。</summary>
        public bool GrasslandSample = false;

        /// <summary>場面の代表バイオームを明示上書きする場合に指定。null の場合は中心座標の地形バイオームから自動判定する。</summary>
        public RegionBiome? BiomeOverride = null;

        public static RegionLookSpec CreateGrasslandSample(float centerMapX = 37.55f, float centerMapY = 57.86f)
        {
            return new RegionLookSpec
            {
                CenterMapX = centerMapX,
                CenterMapY = centerMapY,
                Mesa = 0f,
                Sediment = 0f,
                Rocks = false,
                RockGround = false,
                Vegetation = true,
                Props = true,
                PropsRealAssets = true,
                GrasslandSample = true,
                BiomeOverride = RegionBiome.Grassland,
                Far = new RegionLookViewpoint("far", -140f, 110f, 32f, 0f, 0f, 2f, 36f),
                Mid = new RegionLookViewpoint("mid", -28f, 32f, 11f, -0.5f, -0.5f, 1.0f, 44f),
                Near = new RegionLookViewpoint("near", -6.5f, 8.8f, 2.1f, -0.5f, -0.5f, 0.8f, 46f),
            };
        }

        /// <summary>指定バイオーム・地図座標向けの 3D 場面設定を生成する。</summary>
        public static RegionLookSpec ForBiome(RegionBiome biome, float centerMapX, float centerMapY,
            bool withProps = false, bool withRealAssets = false)
        {
            if (biome == RegionBiome.Desert)
            {
                return new RegionLookSpec
                {
                    CenterMapX = centerMapX,
                    CenterMapY = centerMapY,
                    Props = withProps,
                    PropsRealAssets = withRealAssets,
                    BiomeOverride = biome,
                };
            }

            if (biome == RegionBiome.Grassland)
            {
                return new RegionLookSpec
                {
                    CenterMapX = centerMapX,
                    CenterMapY = centerMapY,
                    Mesa = 0f,
                    Sediment = 0f,
                    Rocks = false,
                    RockGround = false,
                    Vegetation = true,
                    Props = withProps,
                    PropsRealAssets = withRealAssets,
                    GrasslandSample = withProps,
                    BiomeOverride = biome,
                    Far = new RegionLookViewpoint("far", -140f, 110f, 32f, 0f, 0f, 2f, 36f),
                    Mid = new RegionLookViewpoint("mid", -28f, 32f, 11f, -0.5f, -0.5f, 1.0f, 44f),
                    Near = new RegionLookViewpoint("near", -6.5f, 8.8f, 2.1f, -0.5f, -0.5f, 0.8f, 46f),
                };
            }

            return new RegionLookSpec
            {
                CenterMapX = centerMapX,
                CenterMapY = centerMapY,
                Mesa = 0f,
                Sediment = 0f,
                Rocks = false,
                RockGround = false,
                Vegetation = true,
                Props = withProps,
                PropsRealAssets = withRealAssets,
                BiomeOverride = biome,
                Far = new RegionLookViewpoint("far", -160f, 120f, 36f, 0f, 0f, 2f, 36f),
                Mid = new RegionLookViewpoint("mid", -32f, 36f, 12f, -0.5f, -0.5f, 1.0f, 44f),
                Near = new RegionLookViewpoint("near", -7.5f, 9.5f, 2.2f, -0.5f, -0.5f, 0.8f, 48f),
            };
        }

        // 3 つの視点は、既定の場所（seed 9 の X43.61 Y76.92）に合わせて決めた値。太陽は北西から差すので、
        // 西と北を向いた崖に光が斜めに当たる向きから見る。場所を変えたら、視点も決め直す。

        /// <summary>遠景：西の平原の地上 4 m から、2.5 km 先の台地・ビュート・尖塔の並びを見る。</summary>
        public RegionLookViewpoint Far = new RegionLookViewpoint("far", -2500f, 200f, 4f, 0f, 0f, 90f, 30f);

        /// <summary>中景：南西の平地の地上 2 m から、300〜400 m 先のビュート 3 つと、左の台地の崖を見る。</summary>
        public RegionLookViewpoint Mid = new RegionLookViewpoint("mid", -470f, 120f, 2f, -150f, -60f, 30f, 50f);

        /// <summary>近景：ビュートの南西の崖の足もと（岩肌から 15〜20 m）の岩屑の斜面に立ち、崖に沿って北を見る。</summary>
        public RegionLookViewpoint Near = new RegionLookViewpoint("near", -121f, -69f, 1.7f, -112f, -178f, 15f, 60f);

        public RegionLookViewpoint[] Viewpoints()
        {
            return new[] { Far, Mid, Near };
        }
    }

    /// <summary>
    /// 場面の部品 1 つ（外側の地形・内側の地形・岩）。座標は m で、X 東・Y 上・Z 南。外側の窓の北西の角が原点。
    /// UnityEngine に依存しない配列だけを持つ。
    /// </summary>
    public sealed class RegionLookPart
    {
        public string Name;

        /// <summary>地面の画像を描く元（真上から見た絵を Uv で貼る）。岩は null。</summary>
        public RegionData Data;

        public float[] Positions;
        public float[] Normals;

        internal bool TryGridHeight(float x, float z, int cellIndex, out float height)
        {
            int start = cellIndex * 6;
            float[] p = Positions;
            for (int t = start; t < start + 6; t += 3)
            {
                int a = 3 * Indices[t];
                int b = 3 * Indices[t + 1];
                int c = 3 * Indices[t + 2];
                float dx = x - p[a], dz = z - p[a + 2];
                float bx = p[b] - p[a], bz = p[b + 2] - p[a + 2];
                float cx = p[c] - p[a], cz = p[c + 2] - p[a + 2];
                float area = bx * cz - cx * bz;
                float u = (dx * cz - cx * dz) / area;
                float v = (bx * dz - dx * bz) / area;
                if (u >= -0.001f && v >= -0.001f && u + v <= 1.001f)
                {
                    height = p[a + 1] + u * (p[b + 1] - p[a + 1]) + v * (p[c + 1] - p[a + 1]);
                    return true;
                }
            }
            height = 0f;
            return false;
        }

        /// <summary>頂点ごとの画像上の位置（0〜1）。岩は null（画像を貼らない）。</summary>
        public float[] Uv;

        public int[] Indices;

        /// <summary>頂点ごとの、日が当たる度合い（0〜1。地形と岩の影を先に計算したもの）。</summary>
        public float[] Sun;

        /// <summary>頂点ごとの、空の開け具合（0〜1。割れ目の中や崖の足もとで小さい）。</summary>
        public float[] Sky;

        /// <summary>頂点ごとの、岩肌の色にする度合い（0〜1。崖の面と岩は 1）。</summary>
        public float[] Rock;

        /// <summary>頂点ごとの岩肌の色のむら（0〜1。色に 0.66 + 0.34 × この値 を掛ける。地形は 0.5）。</summary>
        public float[] Tint;

        /// <summary>
        /// 岩だけ（T4 のなじませを入れた時）。頂点ごとに 4 つ（RegionRockField.GroundBand）。地形と、なじませの無い岩は null。
        /// </summary>
        public float[] Surface;

        /// <summary>
        /// 地形だけ（台地の壁を切った時、RegionMesaWall.Apply）。頂点ごとに、地形の値（Talus・層の境など）を読む格子の番号。
        /// null の時は頂点の番号がそのまま格子の番号。
        /// </summary>
        public int[] GridIndex;

        /// <summary>地形だけ（台地の壁を切った時）。頂点ごとの、崩落跡の新しい面の度合い（0〜1）。null は崩落跡なし。</summary>
        public float[] Scar;

        public int VertexCount
        {
            get { return Positions.Length / 3; }
        }

        public int TriangleCount
        {
            get { return Indices.Length / 3; }
        }
    }

    /// <summary>
    /// 見え方の想定と見比べる場面。外側の地形（内側の範囲は抜く）、内側の地形、岩の 3 つの部品と、決まった 3 つの視点を持つ。
    /// 内側の地形は、縁から 3 セル（外側のセル）ぶんの幅で外側の地形へなじませる（継ぎ目に段を作らない）。
    /// 日の当たり方は、Unity の影の届く距離（50 m）に頼らず、高さの格子から先に計算して頂点に持たせる。
    /// </summary>
    public sealed class RegionLookScene
    {
        /// <summary>地形の簡易描画と、砂岩の表面材質を適用しない場所で使う岩肌の色。</summary>
        public const float RockRed = 0.77f, RockGreen = 0.45f, RockBlue = 0.30f;

        /// <summary>岩肌に入れる、高さに沿った縞の強さ（仮の値）。</summary>
        public const float BandAmount = 0.06f;

        public RegionLookSpec Spec;
        public RegionBiome PrimaryBiome;
        public RegionBiomeSurfaceProfile BiomeSurface;
        public RegionDetail Outer;
        public RegionDetail Inner;
        public RegionRockField InnerRocks;
        public RegionRockField OuterRocks;
        public RegionLookPart OuterTerrain;
        public RegionLookPart InnerTerrain;
        public RegionLookPart Rocks;
        public RegionPropProofSlice PropsSlice;

        public float OuterCell, InnerCell;

        /// <summary>内側の地形の範囲（場面の座標）。</summary>
        public float InnerMinX, InnerMinZ, InnerMaxX, InnerMaxZ;

        /// <summary>場面の中心（RegionLookSpec.CenterMapX・Y）の、場面の座標。</summary>
        public float CenterX, CenterZ;

        /// <summary>
        /// 崩落跡を正面やや斜めから見る視点（中景 70 m・近景 30 m、目の高さ 1.7 m）。中心に近く、目が崩落跡より低い所に立てる崩落跡を選ぶ。
        /// 崩落跡の無い場面は null。
        /// </summary>
        public RegionLookViewpoint[] ScarViews;

        /// <summary>地図の 1 単位の長さ（m）と、地域の seed・解像度（RegionSpec）。3D の空の雲を 2D の雲に合わせる時に使う（RegionCloudSky）。</summary>
        public float MetersPerMapUnit;
        public int RegionSeed, RegionResolution;

        /// <summary>
        /// 影を落とす高さの格子（描画時に GPU が太陽の方へたどる。RegionTerrainShadows）。
        /// 内側は 1.2 m 以上の岩を足した高さで、頂点 (i, j) は (InnerMinX + i * InnerCell, InnerMinZ + j * InnerCell)。
        /// 外側は頂点 (i, j) が ((i + 0.5) * OuterCell, (j + 0.5) * OuterCell)。頂点に持たせる日当たり（Sun）と同じ入力。
        /// </summary>
        public float[] ShadowInner, ShadowOuter;
        public int ShadowInnerSize, ShadowOuterSize;

        /// <summary>太陽の方を向く単位ベクトル（北西・高さ 38 度。鳥瞰図と同じ）。</summary>
        public static void SunDirection(out float x, out float y, out float z)
        {
            double altitude = RegionVolumePatch.SunAltitudeDegrees * Math.PI / 180.0;
            x = -(float)Math.Cos(altitude) * 0.70710678f;
            y = (float)Math.Sin(altitude);
            z = -(float)Math.Cos(altitude) * 0.70710678f;
        }

        public RegionLookPart[] Parts()
        {
            return Rocks != null ? new[] { OuterTerrain, InnerTerrain, Rocks } : new[] { OuterTerrain, InnerTerrain };
        }

        /// <summary>地面の高さ（m）。内側の範囲は内側の地形、その外は外側の地形から読む。海は 0。</summary>
        public float HeightAt(float x, float z)
        {
            float value;
            if (x >= InnerMinX && z >= InnerMinZ && x <= InnerMaxX && z <= InnerMaxZ)
                value = Sample(Inner.Data.Height, Inner.Data.Resolution, (x - InnerMinX) / InnerCell, (z - InnerMinZ) / InnerCell);
            else
                value = Sample(Outer.Data.Height, Outer.Data.Resolution, x / OuterCell - 0.5f, z / OuterCell - 0.5f);
            return value > 0f ? value : 0f;
        }

        /// <summary>内側の描画メッシュの三角形から地表高を得る。格子の外では通常の地面高に戻る。</summary>
        public float RenderedHeightAt(float x, float z)
        {
            if (InnerTerrain == null || x < InnerMinX || z < InnerMinZ ||
                x > InnerMaxX || z > InnerMaxZ)
                return HeightAt(x, z);

            int n = InnerTerrain.Data.Resolution;
            int i = Math.Min(n - 2, (int)((x - InnerMinX) / InnerCell));
            int j = Math.Min(n - 2, (int)((z - InnerMinZ) / InnerCell));
            return InnerTerrain.TryGridHeight(x, z, i + j * (n - 1), out float height) ? height : HeightAt(x, z);
        }

        /// <summary>視点を場面の座標に直す。eye・target は長さ 3（X・Y・Z）。</summary>
        public void Resolve(RegionLookViewpoint viewpoint, float[] eye, float[] target)
        {
            eye[0] = CenterX + viewpoint.EyeEast;
            eye[2] = CenterZ + viewpoint.EyeSouth;
            eye[1] = HeightAt(eye[0], eye[2]) + viewpoint.EyeAbove;
            target[0] = CenterX + viewpoint.TargetEast;
            target[2] = CenterZ + viewpoint.TargetSouth;
            target[1] = HeightAt(target[0], target[2]) + viewpoint.TargetAbove;
        }

        public static RegionLookScene Build(RegionData region, RegionLookSpec spec)
        {
            if (region == null) throw new ArgumentNullException("region");
            if (spec == null) spec = new RegionLookSpec();
            RegionDetail outer = RegionDetailBuilder.Build(region, new RegionDetailSpec
            {
                CenterMapX = spec.CenterMapX, CenterMapY = spec.CenterMapY, SizeKm = spec.OuterKm, Resolution = spec.Resolution, Mesa = spec.Mesa,
                Sediment = spec.Sediment,
            });
            int n = outer.Data.Resolution;
            float outerCell = outer.Data.CellMeters;
            float metersPerMapUnit = region.SizeKm * 1000f / RegionData.MapUnits;
            float centerX = (spec.CenterMapX - outer.OriginMapX) * metersPerMapUnit;
            float centerZ = (spec.CenterMapY - outer.OriginMapY) * metersPerMapUnit;

            // 内側の窓は、外側のセル k 個ぶん。両端の頂点を、外側の頂点の線に重ねる
            int k = (int)Math.Round(spec.InnerKm * 1000f / outerCell);
            if (k < 8) k = 8; else if (k > n - 8) k = n - 8;
            int ka = Clamp((int)Math.Round(centerX / outerCell - 0.5f - k * 0.5f), 2, n - 3 - k);
            int la = Clamp((int)Math.Round(centerZ / outerCell - 0.5f - k * 0.5f), 2, n - 3 - k);
            int m = Math.Max(64, spec.Resolution);
            float span = k * outerCell;
            float innerCell = span / (m - 1);
            float minX = (ka + 0.5f) * outerCell;
            float minZ = (la + 0.5f) * outerCell;
            RegionDetail inner = RegionDetailBuilder.Build(region, new RegionDetailSpec
            {
                CenterMapX = outer.OriginMapX + (minX + (m * 0.5f - 0.5f) * innerCell) / metersPerMapUnit,
                CenterMapY = outer.OriginMapY + (minZ + (m * 0.5f - 0.5f) * innerCell) / metersPerMapUnit,
                SizeKm = m * innerCell / 1000f, Resolution = m, Mesa = spec.Mesa, Sediment = spec.Sediment,
            });

            var scene = new RegionLookScene
            {
                Spec = spec, Outer = outer, Inner = inner, OuterCell = outerCell, InnerCell = innerCell,
                InnerMinX = minX, InnerMinZ = minZ, InnerMaxX = minX + span, InnerMaxZ = minZ + span,
                CenterX = centerX, CenterZ = centerZ,
                MetersPerMapUnit = metersPerMapUnit, RegionSeed = region.Spec.Seed, RegionResolution = region.Spec.Resolution,
            };
            RegionBiome detectedBiome = RegionBiomeSurface.ResolvePrimaryBiome(inner.Data, centerX - minX, centerZ - minZ, innerCell);
            if (!RegionBiomeSurface.IsLandBiome(detectedBiome))
                detectedBiome = region.BiomeAtMap(spec.CenterMapX, spec.CenterMapY);
            scene.PrimaryBiome = spec.BiomeOverride ?? detectedBiome;
            scene.BiomeSurface = RegionBiomeSurface.ProfileFor(scene.PrimaryBiome);

            // 内側の縁を、外側の地形へなじませる。土砂の地図も同じ幅で外側の地図へなじませる（窓の境で層が切り替わらない）
            float[] outerHeight = outer.Data.Height;
            float[] innerHeight = inner.Data.Height;
            float[][] innerMaps = SedimentMaps(inner.Data);
            float[][] outerMaps = SedimentMaps(outer.Data);
            float band = 3f * outerCell;
            Parallel.For(0, m, y =>
            {
                for (int x = 0; x < m; x++)
                {
                    int edge = Math.Min(Math.Min(x, m - 1 - x), Math.Min(y, m - 1 - y));
                    float t = RegionNoise.Smooth(0f, band, edge * innerCell);
                    if (t >= 1f) continue;
                    float ox = (minX + x * innerCell) / outerCell - 0.5f, oz = (minZ + y * innerCell) / outerCell - 0.5f;
                    float coarse = Sample(outerHeight, n, ox, oz);
                    int i = x + y * m;
                    innerHeight[i] = coarse + (innerHeight[i] - coarse) * t;
                    if (innerMaps == null) continue;
                    for (int k = 0; k < innerMaps.Length; k++)
                    {
                        float edgeValue = outerMaps != null ? Sample(outerMaps[k], n, ox, oz) : 0f;
                        innerMaps[k][i] = edgeValue + (innerMaps[k][i] - edgeValue) * t;
                    }
                }
            });

            double worldInnerX = inner.OriginMapX * (double)metersPerMapUnit + 0.5 * innerCell;
            double worldInnerZ = inner.OriginMapY * (double)metersPerMapUnit + 0.5 * innerCell;
            double worldOuterX = outer.OriginMapX * (double)metersPerMapUnit + 0.5 * outerCell;
            double worldOuterZ = outer.OriginMapY * (double)metersPerMapUnit + 0.5 * outerCell;
            // T4 は土砂の地図のある窓だけ（Sediment 0 では T3 までと同じ岩と地形）
            bool rockGround = spec.Rocks && spec.RockGround && innerMaps != null;
            if (spec.Rocks)
            {
                scene.InnerRocks = RegionRockField.Build(inner.Data, worldInnerX, worldInnerZ, minX, minZ, 0f, null, rockGround);
                // 外側は遠くからしか見ないので、大きい岩だけ置く
                scene.OuterRocks = RegionRockField.Build(outer.Data, worldOuterX, worldOuterZ, 0.5f * outerCell, 0.5f * outerCell, 4f,
                    new[] { scene.InnerMinX, scene.InnerMinZ, scene.InnerMaxX, scene.InnerMaxZ }, rockGround && outerMaps != null);
            }
            // 根元に土砂をため、地面を少し上げて岩を埋める（外側は 1 セルが岩より大きいので、内側だけ）
            if (rockGround) RegionRockField.Settle(inner.Data, scene.InnerRocks, minX, minZ);

            // 影を落とす高さ：内側は、1.2 m 以上の岩を地形に足した物（岩の影と、岩の足もとの暗さが地面に出る）
            float[] caster = innerHeight;
            if (scene.InnerRocks != null && scene.InnerRocks.Rocks.Length > 0)
            {
                caster = (float[])innerHeight.Clone();
                foreach (RegionRock rock in scene.InnerRocks.Rocks)
                {
                    if (rock.Size < 1.2f) continue;
                    float radius = 0.42f * rock.Size;
                    float lx = (rock.X - minX) / innerCell, lz = (rock.Z - minZ) / innerCell;
                    int reach = (int)Math.Ceiling(radius / innerCell);
                    for (int dz = -reach; dz <= reach; dz++)
                    {
                        for (int dx = -reach; dx <= reach; dx++)
                        {
                            int x = (int)(lx + 0.5f) + dx, z = (int)(lz + 0.5f) + dz;
                            if (x < 0 || z < 0 || x >= m || z >= m) continue;
                            float ex = (x - lx) * innerCell, ez = (z - lz) * innerCell;
                            if (ex * ex + ez * ez > radius * radius) continue;
                            float top = rock.Y + rock.Top * 0.85f;
                            if (top > caster[x + z * m]) caster[x + z * m] = top;
                        }
                    }
                }
            }

            scene.ShadowInner = caster;
            scene.ShadowInnerSize = m;
            scene.ShadowOuter = outerHeight;
            scene.ShadowOuterSize = n;

            float[] outerSun = BakeSun(outerHeight, outerHeight, n, outerCell, null, 0, 0f, 0f, 0f);
            float[] outerSky = BakeSky(outerHeight, outerHeight, n, outerCell, new[] { 6f, 12f, 24f, 48f, 96f });
            float[] innerRadii = { 1.5f, 3f, 6f, 12f, 24f, 48f };
            float[] innerSun = BakeSun(innerHeight, caster, m, innerCell, outerHeight, n, outerCell, minX, minZ);
            float[] innerSky = BakeSky(innerHeight, caster, m, innerCell, innerRadii);
            // 岩そのものの明るさは、岩を足す前の地形から読む（自分の影に入らないように）
            float[] plainSun = caster == innerHeight ? innerSun : BakeSun(innerHeight, innerHeight, m, innerCell, outerHeight, n, outerCell, minX, minZ);
            float[] plainSky = caster == innerHeight ? innerSky : BakeSky(innerHeight, innerHeight, m, innerCell, innerRadii);

            scene.OuterTerrain = TerrainPart("Outer Terrain", outer.Data, 0.5f * outerCell, 0.5f * outerCell, outerCell, outerSun, outerSky, ka, ka + k, la, la + k);
            scene.InnerTerrain = TerrainPart("Inner Terrain", inner.Data, minX, minZ, innerCell, innerSun, innerSky, -1, -1, -1, -1);
            // 台地の崖の壁に縦の頂点を足し、層の出入りと崩落跡を刻む（高さ場の壁は全高 1 枚の面になるため）
            RegionMesaWall.Apply(scene.InnerTerrain, inner.Data, minX, minZ, innerCell);
            scene.ScarViews = ScarViewpoints(scene, inner.Data, minX, minZ, innerCell);
            if (spec.Rocks)
            {
                scene.Rocks = RockPart(scene.InnerRocks, plainSun, plainSky, m, minX, minZ, innerCell,
                    scene.OuterRocks, outerSun, outerSky, n, 0.5f * outerCell, 0.5f * outerCell, outerCell);
                if (rockGround)
                {
                    // 岩の下の方を地面の色へつなぐ帯（シェーダーは岩の画素で、同じ位置の地面の色を作って混ぜる）
                    scene.Rocks.Surface = new float[scene.Rocks.VertexCount * 4];
                    RegionRockField.GroundBand(scene.InnerRocks, inner.Data, innerHeight, minX, minZ, innerCell, scene.Rocks.Surface, 0);
                    RegionRockField.GroundBand(scene.OuterRocks, outer.Data, outerHeight, 0.5f * outerCell, 0.5f * outerCell, outerCell,
                        scene.Rocks.Surface, scene.InnerRocks.VertexCount);
                }
            }
            if (spec.GrasslandSample || (spec.Props && scene.PrimaryBiome == RegionBiome.Grassland))
            {
                scene.PropsSlice = RegionGrasslandSample.BuildSlice(scene, spec.PropsSeedOffset);
                scene.PropsSlice.UseRealAssets = spec.PropsRealAssets;
            }
            else if (spec.Props)
            {
                string catalogPath = RegionPropCatalog.FindDefaultCatalogPath();
                if (catalogPath != null)
                {
                    RegionPropCatalog catalog = RegionPropCatalog.LoadFromFile(catalogPath);
                    scene.PropsSlice = RegionPropPlacementSolver.BuildProofSlice(catalog, scene, spec.PropsSeedOffset);
                    scene.PropsSlice.UseRealAssets = spec.PropsRealAssets;
                }
            }
            return scene;
        }

        /// <summary>土砂の地図 5 つ（Deposit・Wear・SedimentFlow・Scree・Coarse）。土砂の場を流していない窓は null。</summary>
        private static float[][] SedimentMaps(RegionData data)
        {
            if (data.Deposit == null || data.Wear == null || data.SedimentFlow == null || data.Scree == null || data.Coarse == null) return null;
            return new[] { data.Deposit, data.Wear, data.SedimentFlow, data.Scree, data.Coarse };
        }

        /// <summary>
        /// 台地の崖（傾き 1.2 以上）の勾配の向きを、前後 2 セル（5×5、Sobel）で求め直す。大きさは中心差分のまま。
        /// 格子に斜めの崖は 1 セルずつの階段なので、中心差分の向きが頂点ごとに x 寄りと z 寄りに入れ替わり、
        /// 全高を通る約 2 m 間隔の縦の明暗と、トライプラナーの貼り方の切り替わりになって見えた。
        /// </summary>
        private static void SteepDirection(float[] height, int n, int i, int j, ref float slopeX, ref float slopeZ)
        {
            float magnitude = (float)Math.Sqrt(slopeX * slopeX + slopeZ * slopeZ);
            float steep = RegionNoise.Smooth(1.2f, 3f, magnitude);
            if (steep <= 0f) return;
            float gx = 0f, gz = 0f;
            for (int dj = -2; dj <= 2; dj++)
            {
                int jj = Math.Min(n - 1, Math.Max(0, j + dj));
                for (int di = -2; di <= 2; di++)
                {
                    int ii = Math.Min(n - 1, Math.Max(0, i + di));
                    float h = Ground(height[ii + jj * n]);
                    gx += SobelSmooth[dj + 2] * SobelSlope[di + 2] * h;
                    gz += SobelSmooth[di + 2] * SobelSlope[dj + 2] * h;
                }
            }
            float wide = (float)Math.Sqrt(gx * gx + gz * gz);
            if (wide < 1e-6f) return;
            float x = gx / wide * magnitude, z = gz / wide * magnitude;
            slopeX += (x - slopeX) * steep;
            slopeZ += (z - slopeZ) * steep;
        }

        private static readonly float[] SobelSmooth = { 1f, 4f, 6f, 4f, 1f };
        private static readonly float[] SobelSlope = { -1f, -2f, 0f, 2f, 1f };

        /// <summary>
        /// 高さの格子を地形の部品にする。頂点 (i, j) は (minX + i * cell, 高さ, minZ + j * cell)。
        /// hole を渡すと、頂点の番号がその範囲に入る四角を抜く（内側の地形が入る所）。
        /// </summary>
        private static RegionLookViewpoint[] ScarViewpoints(RegionLookScene scene, RegionData data, float minX, float minZ, float cell)
        {
            float[] sites = data?.MesaScarSites;
            if (sites == null) return null;
            int best = -1;
            float bestScore = float.MaxValue;
            for (int s = 0; s < sites.Length; s += RegionMesaWall.SiteStride)
            {
                float x = minX + sites[s + RegionMesaWall.SiteX] * cell, z = minZ + sites[s + RegionMesaWall.SiteZ] * cell;
                float inX = sites[s + RegionMesaWall.SiteInX], inZ = sites[s + RegionMesaWall.SiteInZ];
                bool fits = true;
                foreach (float distance in new[] { 70f, 30f })
                {
                    float ex = x - inX * distance - inZ * 0.25f * distance, ez = z - inZ * distance + inX * 0.25f * distance;
                    if (ex < scene.InnerMinX + 20f || ez < scene.InnerMinZ + 20f || ex > scene.InnerMaxX - 20f || ez > scene.InnerMaxZ - 20f) fits = false;
                    else if (scene.HeightAt(ex, ez) > sites[s + RegionMesaWall.SiteY] - 0.5f * sites[s + RegionMesaWall.SiteHeight]) fits = false;
                }
                if (!fits) continue;
                float dx = x - scene.CenterX, dz = z - scene.CenterZ;
                float score = dx * dx + dz * dz;
                if (score < bestScore) { bestScore = score; best = s; }
            }
            if (best < 0) return null;
            float sx = minX + sites[best + RegionMesaWall.SiteX] * cell, sz = minZ + sites[best + RegionMesaWall.SiteZ] * cell;
            float nx = sites[best + RegionMesaWall.SiteInX], nz = sites[best + RegionMesaWall.SiteInZ];
            float tx = sx - nx * 1.5f, tz = sz - nz * 1.5f;
            float above = sites[best + RegionMesaWall.SiteY] - scene.HeightAt(tx, tz);
            RegionLookViewpoint View(string name, float distance, float fov)
            {
                float ex = sx - nx * distance - nz * 0.25f * distance, ez = sz - nz * distance + nx * 0.25f * distance;
                return new RegionLookViewpoint(name, ex - scene.CenterX, ez - scene.CenterZ, 1.7f, tx - scene.CenterX, tz - scene.CenterZ, above, fov);
            }
            return new[] { View("scar-mid", 70f, 50f), View("scar-near", 30f, 62f) };
        }

        private static RegionLookPart TerrainPart(string name, RegionData data, float minX, float minZ, float cell, float[] sun, float[] sky,
            int holeX0, int holeX1, int holeZ0, int holeZ1)
        {
            int n = data.Resolution;
            float[] height = data.Height;
            var positions = new float[n * n * 3];
            var normals = new float[n * n * 3];
            var uv = new float[n * n * 2];
            var rock = new float[n * n];
            var tint = new float[n * n];
            float[] cliff = data.Cliff;
            float[] talus = data.Talus;
            bool mesa = data.Caprock != null;
            Parallel.For(0, n, j =>
            {
                for (int i = 0; i < n; i++)
                {
                    int v = i + j * n;
                    positions[v * 3] = minX + i * cell;
                    positions[v * 3 + 1] = Ground(height[v]);
                    positions[v * 3 + 2] = minZ + j * cell;
                    int left = (i > 0 ? i - 1 : i) + j * n, right = (i < n - 1 ? i + 1 : i) + j * n;
                    int up = i + (j > 0 ? j - 1 : j) * n, down = i + (j < n - 1 ? j + 1 : j) * n;
                    float slopeX = (Ground(height[right]) - Ground(height[left])) / ((right - left) * cell);
                    float slopeZ = (Ground(height[down]) - Ground(height[up])) / ((down - up) / n * cell);
                    if (mesa) SteepDirection(height, n, i, j, ref slopeX, ref slopeZ);
                    float length = (float)Math.Sqrt(slopeX * slopeX + 1f + slopeZ * slopeZ);
                    normals[v * 3] = -slopeX / length;
                    normals[v * 3 + 1] = 1f / length;
                    normals[v * 3 + 2] = -slopeZ / length;
                    uv[v * 2] = i / (float)(n - 1);
                    uv[v * 2 + 1] = j / (float)(n - 1);
                    // 崖の面は岩肌の色。岩屑の斜面も、同じ岩が砕けた物なので、半分ほど岩肌の色へ寄せる
                    float amount = cliff != null ? cliff[v] : 0f;
                    if (talus != null) amount = Math.Max(amount, 0.55f * Math.Min(1f, 1.3f * talus[v]));
                    rock[v] = amount;
                    tint[v] = 0.5f;
                }
            });

            bool hole = holeX0 >= 0;
            int quads = (n - 1) * (n - 1) - (hole ? (holeX1 - holeX0) * (holeZ1 - holeZ0) : 0);
            var indices = new int[quads * 6];
            int t = 0;
            for (int j = 0; j < n - 1; j++)
            {
                for (int i = 0; i < n - 1; i++)
                {
                    if (hole && i >= holeX0 && i < holeX1 && j >= holeZ0 && j < holeZ1) continue;
                    int a = i + j * n, b = a + 1, c = a + n, d = c + 1;
                    // 高さの差が小さい方の対角線で割る（RegionTerrainMesh と同じ）
                    if (Math.Abs(positions[a * 3 + 1] - positions[d * 3 + 1]) <= Math.Abs(positions[b * 3 + 1] - positions[c * 3 + 1]))
                    {
                        indices[t++] = a; indices[t++] = b; indices[t++] = d;
                        indices[t++] = a; indices[t++] = d; indices[t++] = c;
                    }
                    else
                    {
                        indices[t++] = a; indices[t++] = b; indices[t++] = c;
                        indices[t++] = b; indices[t++] = d; indices[t++] = c;
                    }
                }
            }
            return new RegionLookPart
            {
                Name = name, Data = data, Positions = positions, Normals = normals, Uv = uv, Indices = indices,
                Sun = sun, Sky = sky, Rock = rock, Tint = tint,
            };
        }

        private static RegionLookPart RockPart(RegionRockField inner, float[] innerSun, float[] innerSky, int innerN, float innerMinX, float innerMinZ, float innerCell,
            RegionRockField outer, float[] outerSun, float[] outerSky, int outerN, float outerMinX, float outerMinZ, float outerCell)
        {
            int innerCount = inner.VertexCount, outerCount = outer.VertexCount;
            int count = innerCount + outerCount;
            var part = new RegionLookPart
            {
                Name = "Rocks",
                Positions = new float[count * 3], Normals = new float[count * 3], Indices = new int[count],
                Sun = new float[count], Sky = new float[count], Rock = new float[count], Tint = new float[count],
            };
            Array.Copy(inner.Positions, 0, part.Positions, 0, innerCount * 3);
            Array.Copy(outer.Positions, 0, part.Positions, innerCount * 3, outerCount * 3);
            Array.Copy(inner.Normals, 0, part.Normals, 0, innerCount * 3);
            Array.Copy(outer.Normals, 0, part.Normals, innerCount * 3, outerCount * 3);
            Array.Copy(inner.Tint, 0, part.Tint, 0, innerCount);
            Array.Copy(outer.Tint, 0, part.Tint, innerCount, outerCount);
            for (int i = 0; i < count; i++)
            {
                part.Indices[i] = i;
                part.Rock[i] = 1f;
            }
            Light(part, 0, inner, innerSun, innerSky, innerN, innerMinX, innerMinZ, innerCell);
            Light(part, innerCount, outer, outerSun, outerSky, outerN, outerMinX, outerMinZ, outerCell);
            return part;
        }

        /// <summary>岩の頂点の明るさ：岩の置かれた地面の日当たりと空の開け具合を読み、地面に近い所ほど暗くする。</summary>
        private static void Light(RegionLookPart part, int first, RegionRockField field, float[] sun, float[] sky, int n, float minX, float minZ, float cell)
        {
            foreach (RegionRock rock in field.Rocks)
            {
                float lx = (rock.X - minX) / cell, lz = (rock.Z - minZ) / cell;
                float direct = Sample(sun, n, lx, lz);
                float open = Sample(sky, n, lx, lz);
                for (int v = 0; v < rock.VertexCount; v++)
                {
                    int index = rock.FirstVertex + v;
                    part.Sun[first + index] = direct;
                    part.Sky[first + index] = open * (0.5f + 0.5f * field.Lift[index]);
                }
            }
        }

        /// <summary>
        /// 日が当たる度合い（0〜1）を、セルごとに太陽の方へ進んで調べる。ground は光を受ける面、caster は影を落とす面の高さ。
        /// 格子の外へ出たら、far（外側の地形。頂点 k が (k + 0.5) * farCell）を渡していればそちらで続ける。
        /// 影の縁は、遮る物から離れるほどぼける。
        /// </summary>
        private static float[] BakeSun(float[] ground, float[] caster, int n, float cell, float[] far, int farN, float farCell, float minX, float minZ)
        {
            float sunX, sunY, sunZ;
            SunDirection(out sunX, out sunY, out sunZ);
            float flat = (float)Math.Sqrt(sunX * sunX + sunZ * sunZ);
            float hx = sunX / flat, hz = sunZ / flat, rise = sunY / flat;
            float top = float.MinValue, farTop = float.MinValue;
            for (int i = 0; i < caster.Length; i++) if (caster[i] > top) top = caster[i];
            if (far != null) for (int i = 0; i < far.Length; i++) if (far[i] > farTop) farTop = far[i];
            var result = new float[n * n];
            Parallel.For(0, n, y =>
            {
                for (int x = 0; x < n; x++)
                {
                    float start = Ground(ground[x + y * n]) + 0.35f;
                    float visible = 1f;
                    float s = 1.2f * cell;
                    bool inside = true;
                    while (visible > 0f)
                    {
                        float ray = start + s * rise;
                        if (inside)
                        {
                            float px = x + hx * s / cell, pz = y + hz * s / cell;
                            if (px < 0f || pz < 0f || px > n - 1 || pz > n - 1)
                            {
                                if (far == null) break;
                                inside = false;
                                continue;
                            }
                            if (ray > top && (far == null || ray > farTop)) break;
                            float clear = (ray - Sample(caster, n, px, pz)) / (0.03f * s + 0.3f);
                            if (clear < visible) visible = clear;
                            s += cell;
                        }
                        else
                        {
                            if (ray > farTop) break;
                            float fx = (minX + x * cell + hx * s) / farCell - 0.5f, fz = (minZ + y * cell + hz * s) / farCell - 0.5f;
                            if (fx < 0f || fz < 0f || fx > farN - 1 || fz > farN - 1) break;
                            float clear = (ray - Sample(far, farN, fx, fz)) / (0.03f * s + 0.3f);
                            if (clear < visible) visible = clear;
                            s += farCell;
                        }
                    }
                    result[x + y * n] = visible > 0f ? visible : 0f;
                }
            });
            return result;
        }

        /// <summary>
        /// 空の開け具合（0〜1）。8 方向で、radii（m）の距離にある面を見上げる角度を調べ、高く見上げるほど空が狭いとする。
        /// 割れ目の中、崖の足もと、岩の足もとが暗くなる。
        /// </summary>
        private static float[] BakeSky(float[] ground, float[] caster, int n, float cell, float[] radii)
        {
            float[] dx = { 1f, 0.7071f, 0f, -0.7071f, -1f, -0.7071f, 0f, 0.7071f };
            float[] dz = { 0f, 0.7071f, 1f, 0.7071f, 0f, -0.7071f, -1f, -0.7071f };
            var result = new float[n * n];
            Parallel.For(0, n, y =>
            {
                for (int x = 0; x < n; x++)
                {
                    float here = Ground(ground[x + y * n]);
                    float blocked = 0f;
                    for (int k = 0; k < 8; k++)
                    {
                        float steepest = 0f;
                        for (int r = 0; r < radii.Length; r++)
                        {
                            float px = x + dx[k] * radii[r] / cell, pz = y + dz[k] * radii[r] / cell;
                            if (px < 0f || pz < 0f || px > n - 1 || pz > n - 1) break;
                            float tangent = (Sample(caster, n, px, pz) - here) / radii[r];
                            if (tangent > steepest) steepest = tangent;
                        }
                        blocked += steepest / (float)Math.Sqrt(1f + steepest * steepest);
                    }
                    result[x + y * n] = 1f - 0.9f * blocked / 8f;
                }
            });
            return result;
        }

        private static float Ground(float height)
        {
            return height > 0f ? height : 0f;
        }

        private static float Sample(float[] values, int n, float x, float y)
        {
            int x0 = (int)x, y0 = (int)y;
            if (x0 < 0) x0 = 0; else if (x0 > n - 2) x0 = n - 2;
            if (y0 < 0) y0 = 0; else if (y0 > n - 2) y0 = n - 2;
            float fx = x - x0, fy = y - y0;
            if (fx < 0f) fx = 0f; else if (fx > 1f) fx = 1f;
            if (fy < 0f) fy = 0f; else if (fy > 1f) fy = 1f;
            int i = x0 + y0 * n;
            float top = values[i] + (values[i + 1] - values[i]) * fx;
            float bottom = values[i + n] + (values[i + n + 1] - values[i + n]) * fx;
            return top + (bottom - top) * fy;
        }

        private static int Clamp(int value, int low, int high)
        {
            return value < low ? low : (value > high ? high : value);
        }
    }
}
