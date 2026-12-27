using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Vastcore.RegionMap
{
    /// <summary>3D 表示にする窓の指定（3D 化の試作）。既定は、崖と洞窟の試作を確かめた seed 9 の山の 0.5 km。</summary>
    [System.Serializable]
    public sealed class RegionTerrainViewSpec
    {
        public float CenterMapX = 38.8f;
        public float CenterMapY = 60.9f;
        public float SizeKm = 0.5f;
        public int Resolution = 1024;

        /// <summary>地層の段の強さ（RegionDetailSpec.Strata）。0 だと崖が無く、体積で作る場所も選ばれない。</summary>
        public float Strata = 1f;

        /// <summary>体積で作り直す部分の升目（m）。0 以下なら体積は作らない。</summary>
        public float VoxelMeters = 0.66f;
    }

    /// <summary>
    /// 拡大した地形と、体積で作り直した部分（崖下のえぐれと洞窟）を、Unity の Mesh にして並べる（3D 化の試作）。
    /// Core の座標（X 東・Y 上・Z 南、m）を、Unity の座標（X 東・Y 上・Z 北）へ、Z の符号を逆にして写す。
    /// </summary>
    public static class RegionTerrainView
    {
        public const string ShaderResource = "RegionMap3D/RegionTerrain";

        public sealed class Result
        {
            public GameObject Root;
            public RegionData Terrain;
            public RegionVolumeSpec Volume;
            public RegionVolumePatch Patch;

            /// <summary>見どころ（Unity の座標）。体積があれば崖の足もと、無ければ窓の中心の地面。</summary>
            public Vector3 Focus;

            /// <summary>見どころを正面から見る時にカメラを置く方位（度。0 で南から北を見る）。</summary>
            public float FacingYawDegrees;
        }

        public static Result Build(RegionData region, RegionTerrainViewSpec spec)
        {
            if (spec == null) spec = new RegionTerrainViewSpec();
            RegionData terrain = RegionDetailBuilder.Build(region, new RegionDetailSpec
            {
                CenterMapX = spec.CenterMapX,
                CenterMapY = spec.CenterMapY,
                SizeKm = spec.SizeKm,
                Resolution = spec.Resolution,
                Strata = spec.Strata,
            }).Data;
            RegionVolumeSpec volume = spec.VoxelMeters > 0f ? RegionVolumeFeatures.CliffShelterAndCave(terrain, spec.VoxelMeters) : null;
            if (volume != null && volume.Cavities.Count > 1) RegionCaveMouth.ShapeRecess(volume);
            RegionVolumePatch patch = volume != null ? RegionVolumePatch.Build(terrain, volume) : null;

            // 光は Unity が計算するので、貼る画像には陰影と落ち影を焼き込まない
            byte[] pixels = RegionMapRenderer.Render(terrain, new RegionRenderOptions { CloudCover = 0f, Exaggeration = 0f, CastShadow = 0f });
            Texture2D texture = RegionMapTexture.Create(pixels, terrain.Resolution);
            texture.name = "Region Terrain Ground";
            texture.hideFlags = HideFlags.DontSave;
            Material material = CreateMaterial(texture);

            var root = new GameObject("Region Terrain 3D");
            RegionTerrainMesh grid = RegionTerrainMesh.Build(terrain, 1, 1f);
            AddPart(root.transform, "Terrain", TerrainMesh(grid, patch), material);
            float span = (terrain.Resolution - 1) * terrain.CellMeters;
            if (patch != null) AddPart(root.transform, "Volume", PatchMesh(patch, span), material);

            var result = new Result { Root = root, Terrain = terrain, Volume = volume, Patch = patch };
            if (volume != null)
            {
                result.Focus = new Vector3(volume.FocusX, volume.FocusY, -volume.FocusZ);
                result.FacingYawDegrees = volume.FacingYawDegrees;
                if (volume.Cavities.Count > 1) RegionCaveMouth.Build(result, material);
            }
            else
            {
                float center = span * 0.5f;
                result.Focus = new Vector3(center, RegionVolumePatch.SampleHeight(terrain, center, center), -center);
            }
            return result;
        }

        /// <summary>
        /// カメラを、見どころから distance（m）離れた所へ置いて、見どころへ向ける。
        /// yawOffsetDegrees は正面からのずれ、pitchDegrees は見下ろす角度（確認ツールの --view3d と同じ決め方）。
        /// </summary>
        public static void Place(Transform camera, Result result, float yawOffsetDegrees, float pitchDegrees, float distance)
        {
            float yaw = (result.FacingYawDegrees + yawOffsetDegrees) * Mathf.Deg2Rad;
            float pitch = pitchDegrees * Mathf.Deg2Rad;
            float flat = distance * Mathf.Cos(pitch);
            // Core では Z が南なので、Unity では符号が逆になる
            camera.position = result.Focus + new Vector3(flat * Mathf.Sin(yaw), distance * Mathf.Sin(pitch), -flat * Mathf.Cos(yaw));
            camera.rotation = Quaternion.LookRotation(result.Focus - camera.position, Vector3.up);
        }

        /// <summary>太陽の向き（光が進む向き）。北西・高さ 38 度から照らす（鳥瞰図と同じ）。</summary>
        public static Quaternion SunRotation()
        {
            return SunRotation(RegionVolumePatch.SunAltitudeDegrees);
        }

        /// <summary>北西から、高さ altitudeDegrees（度）で照らす向き。</summary>
        public static Quaternion SunRotation(float altitudeDegrees)
        {
            float altitude = altitudeDegrees * Mathf.Deg2Rad;
            var toSun = new Vector3(-Mathf.Cos(altitude) * 0.70710678f, Mathf.Sin(altitude), Mathf.Cos(altitude) * 0.70710678f);
            return Quaternion.LookRotation(-toSun, Vector3.up);
        }

        /// <summary>地形のメッシュ。hole を渡すと、その箱の範囲の三角形を抜く（縁は 1.5 升ぶん残して重ねる）。</summary>
        public static Mesh TerrainMesh(RegionTerrainMesh source, RegionVolumePatch hole)
        {
            int count = source.VertexCount;
            float[] p = source.Positions;
            var vertices = new Vector3[count];
            var uv = new Vector2[count];
            for (int v = 0; v < count; v++)
            {
                vertices[v] = new Vector3(p[v * 3], p[v * 3 + 1], -p[v * 3 + 2]);
                uv[v] = new Vector2(source.Uv[v * 2], 1f - source.Uv[v * 2 + 1]);
            }

            int[] triangles = source.Indices;
            if (hole != null)
            {
                float overlap = 1.5f * hole.Spec.VoxelMeters;
                float minX = hole.MinX + overlap, maxX = hole.MaxX - overlap;
                float minZ = hole.MinZ + overlap, maxZ = hole.MaxZ - overlap;
                var kept = new List<int>(triangles.Length);
                for (int t = 0; t < triangles.Length; t += 3)
                {
                    int a = triangles[t], b = triangles[t + 1], c = triangles[t + 2];
                    if (Inside(p, a, minX, maxX, minZ, maxZ) && Inside(p, b, minX, maxX, minZ, maxZ) && Inside(p, c, minX, maxX, minZ, maxZ)) continue;
                    kept.Add(a);
                    kept.Add(b);
                    kept.Add(c);
                }
                triangles = kept.ToArray();
            }

            var mesh = new Mesh { name = "Region Terrain", indexFormat = IndexFormat.UInt32, hideFlags = HideFlags.DontSave };
            mesh.SetVertices(vertices);
            mesh.SetUVs(0, uv);
            mesh.SetTriangles(triangles, 0, true);
            mesh.RecalculateNormals();
            return mesh;
        }

        /// <summary>
        /// 体積で作り直した部分のメッシュ。span は地形の一辺（m。貼る画像の位置を決める）。
        /// 頂点カラーの R に「真上が空か」、G に「日が当たるか」を入れる（開けた面は Unity の影に任せるので、G は真上が空なら 1）。
        /// </summary>
        public static Mesh PatchMesh(RegionVolumePatch patch, float span)
        {
            int count = patch.VertexCount;
            float[] p = patch.Positions;
            float[] n = patch.Normals;
            var vertices = new Vector3[count];
            var normals = new Vector3[count];
            var uv = new Vector2[count];
            var colors = new Color32[count];
            for (int v = 0; v < count; v++)
            {
                vertices[v] = new Vector3(p[v * 3], p[v * 3 + 1], -p[v * 3 + 2]);
                normals[v] = new Vector3(n[v * 3], n[v * 3 + 1], -n[v * 3 + 2]);
                uv[v] = new Vector2(p[v * 3] / span, 1f - p[v * 3 + 2] / span);
                colors[v] = new Color32((byte)(patch.Sky[v] * 255f), (byte)(Mathf.Max(patch.Sky[v], patch.Sun[v]) * 255f), 255, 255);
            }

            // Z を逆にすると回り方も逆になるので、面の向きを頂点の外向きに合わせ直す
            int[] triangles = (int[])patch.Indices.Clone();
            for (int t = 0; t < triangles.Length; t += 3)
            {
                int a = triangles[t], b = triangles[t + 1], c = triangles[t + 2];
                Vector3 face = Vector3.Cross(vertices[b] - vertices[a], vertices[c] - vertices[a]);
                if (Vector3.Dot(face, normals[a] + normals[b] + normals[c]) >= 0f) continue;
                triangles[t + 1] = c;
                triangles[t + 2] = b;
            }

            var mesh = new Mesh { name = "Region Volume", indexFormat = IndexFormat.UInt32, hideFlags = HideFlags.DontSave };
            mesh.SetVertices(vertices);
            mesh.SetNormals(normals);
            mesh.SetUVs(0, uv);
            mesh.SetColors(colors);
            mesh.SetTriangles(triangles, 0, true);
            return mesh;
        }

        /// <summary>見え方の想定と見比べる場面（RegionLookScene）を Unity に並べた物。</summary>
        public sealed class LookResult
        {
            public GameObject Root;
            public RegionLookScene Scene;
            public int[] PlantCounts;
            public RegionAlcoveView Alcove;
            public RegionPropView.Result Props;
            internal RegionGrasslandCover GroundCover;
            public bool HasGrasslandCover => GroundCover != null;

            public void BindLookCamera(Camera camera)
            {
                if (GroundCover != null) GroundCover.Camera = camera;
            }

            public void SetGrasslandBladesVisible(bool visible) => GroundCover?.SetVisible(visible);
            public void SetGrasslandCoverageMask(bool enabled) => GroundCover?.SetCoverageMask(enabled);

            public (int tiles, long triangles) GrasslandGeometryInView(Camera camera) =>
                GroundCover?.GeometryInView(camera) ?? default;
        }

        /// <summary>
        /// 砂岩の台地に内外の地形・転石・植生を並べる。地形の影は頂点に持たせ、
        /// カメラに近い岩と植生は Unity の影も落とす。
        /// </summary>
        public static LookResult BuildLook(RegionData region, RegionLookSpec spec)
            => BuildLook(RegionLookScene.Build(region, spec));

        internal static LookResult BuildLook(RegionLookScene scene)
        {
            // 遠くまで届く地形の影は、描画のたびに GPU が高さの格子から出す（太陽を回すと影も動く）
            RegionTerrainShadows.Bind(scene);
            // 地層の起伏と岩肌の細かな凹凸を、場面を作る時に一度だけ GPU で焼く
            RegionSurfaceRelief.Bind();
            // Resources/RegionMap3D/Surfaces/<役>/ に置かれた写真素材を配列へ束ねる（無ければ今の手続きの絵）
            RegionSurfaceMaterials.Bind();
            // 土砂の地図は窓ごとに画像にして、その窓のマテリアルへ結び付ける（アルコーブは内側のマテリアルを写すので同じ地図を読む）
            RegionSedimentLayers.Begin();
            var root = new GameObject("Region Terrain Look");
            var plain = new RegionRenderOptions { CloudCover = 0f, Exaggeration = 0f, CastShadow = 0f };
            var result = new LookResult { Root = root, Scene = scene };
            Material innerMaterial = null;
            RegionBiomeSurfaceProfile biomeProfile = scene.BiomeSurface ?? RegionBiomeSurface.ProfileFor(scene.PrimaryBiome);
            bool meadowCover = scene.Spec.GrasslandCover && scene.Spec.Vegetation && scene.PrimaryBiome == RegionBiome.Grassland;
            RegionPosition origin = scene.Outer.Data.DevelopmentOrigin;
            foreach (RegionLookPart part in scene.Parts())
            {
                Texture2D texture;
                if (part.Data != null)
                {
                    texture = RegionMapTexture.Create(RegionMapRenderer.Render(part.Data, plain), part.Data.Resolution);
                }
                else
                {
                    var white = new Color32(255, 255, 255, 255);
                    texture = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                    texture.SetPixels32(new[] { white, white, white, white });
                    texture.Apply();
                }
                texture.name = part.Name + " Ground";
                texture.hideFlags = HideFlags.DontSave;
                Material material = CreateMaterial(texture);
                material.name = part.Name;
                bool hasSandstone = part.Data?.MesaContactHeight != null || (part.Data == null && scene.Spec.Mesa > 0f);
                if (hasSandstone)
                {
                    material.SetColor("_RockColor", new Color(RegionLookScene.RockRed, RegionLookScene.RockGreen, RegionLookScene.RockBlue, 1f));
                    material.EnableKeyword("REGION_SANDSTONE");
                    material.SetFloat("_LooseRock", part.Data == null ? 1f : 0f);
                }
                else
                {
                    material.SetColor("_RockColor", new Color(biomeProfile.CliffR, biomeProfile.CliffG, biomeProfile.CliffB, 1f));
                }
                material.SetFloat("_BandAmount", RegionLookScene.BandAmount);
                if (part.Data != null && (!hasSandstone || (scene.PrimaryBiome != RegionBiome.Desert && scene.PrimaryBiome != RegionBiome.Rock)))
                {
                    material.EnableKeyword("REGION_BIOME_SURFACE");
                    RegionSurfaceMaterials.BindBiomeSurfaces(material, biomeProfile);
                    if (meadowCover) RegionGrasslandCover.BindGround(material, origin.X, origin.Y,
                        scene.PropsSlice, scene.Spec.GrasslandStyle);
                }
                if (part == scene.InnerTerrain)
                    RegionSedimentLayers.Bind(material, part.Data, scene.InnerMinX, scene.InnerMinZ, scene.InnerCell);
                else if (part == scene.OuterTerrain)
                    RegionSedimentLayers.Bind(material, part.Data, 0.5f * scene.OuterCell, 0.5f * scene.OuterCell, scene.OuterCell);
                else if (part == scene.Rocks && part.Surface != null && innerMaterial != null)
                    RegionSedimentLayers.ShareWithRocks(innerMaterial, material);
                if (part == scene.InnerTerrain) innerMaterial = material;
                MeshRenderer renderer = AddPart(root.transform, part.Name, LookMesh(part), material);
                // 地形の影は頂点に持たせてあるため、地形メッシュによる二重の投影を省く
                if (part == scene.Rocks)
                    result.Alcove?.BindRocks(renderer.GetComponent<MeshFilter>().sharedMesh);
                if (part == scene.InnerTerrain)
                    result.Alcove = RegionAlcoveView.Build(root.transform, scene, renderer, material);
                if (part.Data != null) renderer.shadowCastingMode = ShadowCastingMode.Off;
            }

            var points = new GameObject("Viewpoints");
            points.transform.SetParent(root.transform, false);
            foreach (RegionLookViewpoint viewpoint in scene.Spec.Viewpoints())
            {
                var point = new GameObject(viewpoint.Name);
                point.transform.SetParent(points.transform, false);
                PlaceLook(point.transform, scene, viewpoint);
            }
            result.PlantCounts = RegionPlantView.AddTo(root.transform, scene, result.Alcove);
            if (meadowCover) result.GroundCover = RegionGrasslandCover.AddTo(root.transform, scene);
            if (result.Alcove != null)
            {
                result.Alcove.AddViewpoints(points.transform);
                result.Alcove.Show(true, true);
            }
            if (scene.PropsSlice != null)
            {
                bool weatherGrassland = meadowCover && RegionGrasslandCover.HasCanopy(scene.Spec.GrasslandStyle);
                result.Props = RegionPropView.AddTo(root.transform, scene.PropsSlice, scene.HeightAt, weatherGrassland);
                foreach (RegionLookViewpoint vp in new[]
                {
                    scene.PropsSlice.GrasslandEyeViewpoint, scene.PropsSlice.GrasslandPanoramaViewpoint,
                    scene.PropsSlice.GrasslandFootViewpoint, scene.PropsSlice.GrasslandFenceViewpoint,
                    scene.PropsSlice.CratesViewpoint, scene.PropsSlice.RubbleViewpoint,
                    scene.PropsSlice.CampViewpoint, scene.PropsSlice.SurveyViewpoint
                })
                {
                    if (vp == null) continue;
                    var point = new GameObject(vp.Name);
                    point.transform.SetParent(points.transform, false);
                    PlaceLook(point.transform, scene, vp);
                }
            }
            return result;
        }

        /// <summary>決まった視点の位置と向きを写す（画角は RegionLookViewpoint.FovDegrees を Camera.fieldOfView に入れる）。</summary>
        public static void PlaceLook(Transform target, RegionLookScene scene, RegionLookViewpoint viewpoint)
        {
            var eye = new float[3];
            var look = new float[3];
            scene.Resolve(viewpoint, eye, look);
            target.position = new Vector3(eye[0], eye[1], -eye[2]);
            target.rotation = Quaternion.LookRotation(new Vector3(look[0] - eye[0], look[1] - eye[1], -(look[2] - eye[2])), Vector3.up);
        }

        /// <summary>
        /// 場面の部品のメッシュ。頂点カラーは R = 空の開け具合、G = 日が当たる度合い、B = 1 − 岩肌の度合い、A = 色のむら。
        /// </summary>
        public static Mesh LookMesh(RegionLookPart part)
        {
            int count = part.VertexCount;
            float[] p = part.Positions;
            float[] n = part.Normals;
            var vertices = new Vector3[count];
            var normals = new Vector3[count];
            var uv = new Vector2[count];
            var colors = new Color32[count];
            for (int v = 0; v < count; v++)
            {
                vertices[v] = new Vector3(p[v * 3], p[v * 3 + 1], -p[v * 3 + 2]);
                normals[v] = new Vector3(n[v * 3], n[v * 3 + 1], -n[v * 3 + 2]);
                if (part.Uv != null) uv[v] = new Vector2(part.Uv[v * 2], 1f - part.Uv[v * 2 + 1]);
                colors[v] = new Color32((byte)(Mathf.Clamp01(part.Sky[v]) * 255f), (byte)(Mathf.Clamp01(part.Sun[v]) * 255f),
                    (byte)((1f - Mathf.Clamp01(part.Rock[v])) * 255f), (byte)(Mathf.Clamp01(part.Tint[v]) * 255f));
            }

            int[] triangles = part.Indices;
            if (part.Data == null)
            {
                // 岩は、面の向きから回り方を確かめる（Z を逆にしているので）
                triangles = (int[])triangles.Clone();
                for (int t = 0; t < triangles.Length; t += 3)
                {
                    int a = triangles[t], b = triangles[t + 1], c = triangles[t + 2];
                    Vector3 face = Vector3.Cross(vertices[b] - vertices[a], vertices[c] - vertices[a]);
                    if (Vector3.Dot(face, normals[a]) >= 0f) continue;
                    triangles[t + 1] = c;
                    triangles[t + 2] = b;
                }
            }

            var mesh = new Mesh { name = part.Name, indexFormat = IndexFormat.UInt32, hideFlags = HideFlags.DontSave };
            mesh.SetVertices(vertices);
            mesh.SetNormals(normals);
            if (part.Uv != null) mesh.SetUVs(0, uv);
            if (part.Surface != null)
            {
                // 岩の下の方を地面の色へつなぐ値（RegionRockField.GroundBand）
                var surface = new Vector4[count];
                float[] s = part.Surface;
                for (int v = 0; v < count; v++) surface[v] = new Vector4(s[v * 4], s[v * 4 + 1], s[v * 4 + 2], s[v * 4 + 3]);
                mesh.SetUVs(1, surface);
            }
            else if (part.Data?.MesaContactHeight != null)
            {
                RegionData data = part.Data;
                var surface = new Vector4[count];
                for (int v = 0; v < count; v++)
                {
                    surface[v] = SandstoneChannels(data, part.GridIndex != null ? part.GridIndex[v] : v, vertices[v].y);
                    // 崩落跡の新しい面（RegionMesaWall）は、x（Talus）を負の値にして渡す。シェーダーは Talus を
                    // smoothstep(0.04, ...) で読むので、負の値は Talus 0 のまま（RegionSandstone.hlsl の scar）
                    if (part.Scar != null && part.Scar[v] > 0f) surface[v].x = -part.Scar[v];
                }
                mesh.SetUVs(1, surface);
            }
            if (part.Data != null)
            {
                RegionData data = part.Data;
                bool hasSandstone = data.MesaContactHeight != null;
                var biomeChannels = new Vector4[count];
                var meadow = new Vector2[count];
                for (int v = 0; v < count; v++)
                {
                    RegionBiomeSurface.ComputeTerrainChannels(data, part.GridIndex != null ? part.GridIndex[v] : v, hasSandstone,
                        out float bx, out float by, out float bz, out float bw);
                    biomeChannels[v] = new Vector4(bx, by, bz, bw);
                    // 固定画面は1つの土地だけを描く。草地度合いで草原の絵を敷く、これまでの見え方を保つ
                    meadow[v] = new Vector2(RegionNoise.Smooth(0.40f, 0.65f, bx), 0f);
                }
                mesh.SetUVs(2, biomeChannels);
                mesh.SetUVs(3, meadow);
            }
            mesh.SetColors(colors);
            mesh.SetTriangles(triangles, 0, true);
            return mesh;
        }

        internal static Vector4 SandstoneChannels(RegionData data, int i, float y)
        {
            float wet = data.WaterCoverage != null ? data.WaterCoverage[i] : 0f;
            float dryLand = data.Height[i] <= 0f || data.LakeDepth[i] > 0f ? 0f
                : (1f - Mathf.Clamp01(wet)) * RegionNoise.Smooth(0.42f, 0.30f, data.Moisture[i]);
            return new Vector4(data.Talus[i], y - data.MesaContactHeight[i],
                Mathf.InverseLerp(0.10f, 0.32f, data.Moisture[i]), dryLand);
        }

        private static bool Inside(float[] positions, int vertex, float minX, float maxX, float minZ, float maxZ)
        {
            float x = positions[vertex * 3];
            float z = positions[vertex * 3 + 2];
            return x > minX && x < maxX && z > minZ && z < maxZ;
        }

        private static Material CreateMaterial(Texture2D texture)
        {
            Shader shader = Resources.Load<Shader>(ShaderResource);
            if (shader == null) shader = Shader.Find("Universal Render Pipeline/Lit");
            var material = new Material(shader) { name = "Region Terrain", hideFlags = HideFlags.DontSave };
            material.SetTexture("_BaseMap", texture);
            return material;
        }

        internal static MeshRenderer AddPart(Transform parent, string name, Mesh mesh, Material material)
        {
            var part = new GameObject(name);
            part.transform.SetParent(parent, false);
            part.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = part.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = ShadowCastingMode.On;
            renderer.receiveShadows = true;
            return renderer;
        }
    }
}
