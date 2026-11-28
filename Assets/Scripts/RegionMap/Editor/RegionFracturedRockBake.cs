using System;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace Vastcore.RegionMap.Editor
{
    public static class RegionFracturedRockBake
    {
        private const string AssetPath = "Assets/Resources/RegionMap3D/FracturedRock.asset";
        private const string RuntimeShader = "Assets/Resources/RegionMap3D/RegionFracturedRockImpostor.shader";
        private const string MapShader = "Assets/Scripts/RegionMap/Editor/RegionFracturedRockBake.shader";
        private const string ModelPath =
            "Assets/Art/Models/NAT/nat_stratified_slab/fractured_boulder__split_cleft_lod1.fbx";
        private const int Size = 128, Azimuths = 12, BakeLayer = 29;
        private const TextureFormat MapFormat = TextureFormat.BC7;
        private static readonly float[] Elevations = { 8f, 28f, 52f };

        // Run with the project's graphics API available so the bake uses the imported surface and normal map.
        public static void BakeFromCommandLine()
        {
            int pc = Array.IndexOf(QualitySettings.names, "PC");
            if (pc < 0) throw new InvalidOperationException("The PC quality level is required to bake the rock.");
            QualitySettings.SetQualityLevel(pc, true);
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            Bake();
        }

        private static void Bake()
        {
            Mesh lod1 = MergeModel();
            var rock = new Material(Require<Shader>("Universal Render Pipeline/Lit", Shader.Find("Universal Render Pipeline/Lit")))
            {
                name = "Split cleft sandstone LOD1",
                enableInstancing = true
            };
            rock.SetTexture("_BaseMap", Load<Texture2D>(RegionPropAssets.StoneSet + "worn_rock_natural_01_diff_2k.jpg"));
            rock.SetTexture("_BumpMap", Load<Texture2D>(RegionPropAssets.StoneSet + "worn_rock_natural_01_nor_gl_2k.jpg"));
            rock.SetColor("_BaseColor", RegionPropAssets.StoneMatch);
            rock.SetFloat("_BumpScale", .85f);
            rock.SetFloat("_Smoothness", .08f);
            rock.EnableKeyword("_NORMALMAP");

            (Texture2DArray albedo, Texture2DArray normals) = BakeViews(lod1, rock);
            var impostor = new Material(Load<Shader>(RuntimeShader))
            {
                name = "Split cleft relit impostor",
                enableInstancing = true
            };
            impostor.SetTexture("_RockAlbedo", albedo);
            impostor.SetTexture("_RockNormals", normals);

            var quad = new Mesh { name = "Split cleft impostor quad" };
            quad.vertices = new[] { new Vector3(-1f, -1f), new Vector3(-1f, 1f), new Vector3(1f, 1f), new Vector3(1f, -1f) };
            quad.uv = new[] { Vector2.zero, Vector2.up, Vector2.one, Vector2.right };
            quad.triangles = new[] { 0, 1, 2, 0, 2, 3 };
            // Billboards turn in the shader. Their CPU bounds must include the rotated quad.
            quad.bounds = new Bounds(Vector3.zero, Vector3.one * (2f * Mathf.Sqrt(2f)));

            var asset = AssetDatabase.LoadAssetAtPath<RegionFracturedRockAsset>(AssetPath);
            Object[] previous = asset ? AssetDatabase.LoadAllAssetsAtPath(AssetPath) : Array.Empty<Object>();
            if (!asset)
            {
                asset = ScriptableObject.CreateInstance<RegionFracturedRockAsset>();
                AssetDatabase.CreateAsset(asset, AssetPath);
            }
            foreach (Object child in new Object[] { lod1, rock, albedo, normals, quad, impostor })
                AssetDatabase.AddObjectToAsset(child, asset);

            var properties = new SerializedObject(asset);
            properties.FindProperty("_lod1").objectReferenceValue = lod1;
            properties.FindProperty("_rock").objectReferenceValue = rock;
            properties.FindProperty("_quad").objectReferenceValue = quad;
            properties.FindProperty("_impostor").objectReferenceValue = impostor;
            properties.ApplyModifiedPropertiesWithoutUndo();
            foreach (Object obsolete in previous)
                if (obsolete != asset) Object.DestroyImmediate(obsolete, true);
            EditorUtility.SetDirty(asset);
            AssetDatabase.SaveAssets();
            AssetDatabase.ImportAsset(AssetPath, ImportAssetOptions.ForceSynchronousImport);
            Debug.Log($"[Fractured rock bake] {lod1.GetIndexCount(0) / 3} triangles, {albedo.depth} views at {Size}x{Size}, {albedo.format}.");
        }

        private static Mesh MergeModel()
        {
            var model = Load<GameObject>(ModelPath);
            var parts = model.GetComponentsInChildren<MeshFilter>(true).Where(x => x.sharedMesh).ToArray();
            if (parts.Length != 1 || parts[0].sharedMesh.subMeshCount != 1)
                throw new InvalidOperationException("The split-cleft LOD1 must have one part and one material.");
            MeshFilter part = parts[0];
            var mesh = new Mesh { name = "Combined split cleft LOD1" };
            mesh.CombineMeshes(new[]
            {
                new CombineInstance
                {
                    mesh = part.sharedMesh,
                    subMeshIndex = 0,
                    transform = model.transform.worldToLocalMatrix * part.transform.localToWorldMatrix
                }
            }, true, true);
            if (mesh.GetIndexCount(0) != part.sharedMesh.GetIndexCount(0))
                throw new InvalidOperationException("The combined mesh lost triangles.");
            if (mesh.tangents.Length != mesh.vertexCount) mesh.RecalculateTangents();
            return mesh;
        }

        private static (Texture2DArray Albedo, Texture2DArray Normals) BakeViews(Mesh mesh, Material source)
        {
            Shader shader = Load<Shader>(MapShader);
            if (!shader.isSupported || ShaderUtil.ShaderHasError(shader))
                throw new InvalidOperationException("The rock map shader failed to compile.");

            var albedo = MakeArray("Split cleft linear albedo");
            var normals = MakeArray("Split cleft object-space normals");
            var maps = new Material(shader);
            maps.SetTexture("_BaseMap", source.GetTexture("_BaseMap"));
            maps.SetTexture("_BumpMap", source.GetTexture("_BumpMap"));
            maps.SetColor("_BaseColor", source.GetColor("_BaseColor"));
            maps.SetFloat("_BumpScale", source.GetFloat("_BumpScale"));

            var model = new GameObject("Split cleft bake object") { layer = BakeLayer };
            model.transform.position = -mesh.bounds.center;
            model.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = model.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = maps;
            renderer.shadowCastingMode = ShadowCastingMode.Off;

            var camera = new GameObject("Split cleft bake camera").AddComponent<Camera>();
            camera.enabled = false;
            camera.cullingMask = 1 << BakeLayer;
            camera.orthographic = true;
            camera.orthographicSize = mesh.bounds.extents.magnitude * 1.08f;
            camera.allowHDR = false;
            camera.allowMSAA = false;
            camera.aspect = 1f;
            camera.nearClipPlane = .01f;
            camera.farClipPlane = 30f;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = Color.magenta;
            var target = new RenderTexture(Size, Size, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear);
            target.Create();
            var pixels = new Texture2D(Size, Size, TextureFormat.RGBA32, false, true);

            try
            {
                for (int row = 0; row < Elevations.Length; row++)
                for (int column = 0; column < Azimuths; column++)
                {
                    float azimuth = column * Mathf.PI * 2f / Azimuths;
                    float elevation = Elevations[row] * Mathf.Deg2Rad;
                    var eye = new Vector3(Mathf.Sin(azimuth) * Mathf.Cos(elevation), Mathf.Sin(elevation),
                        Mathf.Cos(azimuth) * Mathf.Cos(elevation));
                    camera.transform.SetPositionAndRotation(eye * (4f * camera.orthographicSize),
                        Quaternion.LookRotation(-eye, Vector3.up));
                    int index = row * Azimuths + column;
                    WriteSlice(albedo, index, BakeMap(camera, target, pixels, maps, false));
                    WriteSlice(normals, index, BakeMap(camera, target, pixels, maps, true));
                }
                albedo.Apply(false, true);
                normals.Apply(false, true);
                return (albedo, normals);
            }
            finally
            {
                Object.DestroyImmediate(pixels);
                Object.DestroyImmediate(target);
                Object.DestroyImmediate(camera.gameObject);
                Object.DestroyImmediate(model);
                Object.DestroyImmediate(maps);
            }
        }

        private static Texture2DArray MakeArray(string name)
            => new Texture2DArray(Size, Size, Azimuths * Elevations.Length, MapFormat, true, true)
            {
                name = name,
                filterMode = FilterMode.Trilinear,
                wrapMode = TextureWrapMode.Clamp
            };

        private static void WriteSlice(Texture2DArray array, int index, Color32[] colors)
        {
            var slice = new Texture2D(Size, Size, TextureFormat.RGBA32, true, true);
            try
            {
                slice.SetPixels32(colors);
                slice.Apply(true, false);
                EditorUtility.CompressTexture(slice, MapFormat, TextureCompressionQuality.Best);
                if (slice.format != array.format || slice.mipmapCount != array.mipmapCount)
                    throw new InvalidOperationException("Could not compress a complete rock view with mipmaps.");
                for (int mip = 0; mip < array.mipmapCount; mip++)
                    array.SetPixelData(slice.GetPixelData<byte>(mip), mip, index);
            }
            finally { Object.DestroyImmediate(slice); }
        }

        private static Color32[] BakeMap(Camera camera, RenderTexture target, Texture2D pixels, Material material, bool normal)
        {
            material.SetFloat("_MapMode", normal ? 1f : 0f);
            RenderPipeline.SubmitRenderRequest(camera, new RenderPipeline.StandardRequest { destination = target });
            RenderTexture previous = RenderTexture.active;
            try
            {
                RenderTexture.active = target;
                pixels.ReadPixels(new Rect(0, 0, Size, Size), 0, 0, false);
            }
            finally { RenderTexture.active = previous; }

            Color32[] colors = pixels.GetPixels32();
            int solid = 0;
            Color32 empty = normal ? new Color32(128, 128, 128, 0) : new Color32(30, 23, 18, 0);
            for (int i = 0; i < colors.Length; i++)
            {
                Color32 color = colors[i];
                bool background = color.r > 245 && color.g < 12 && color.b > 245;
                colors[i] = background ? empty : new Color32(color.r, color.g, color.b, 255);
                if (!background) solid++;
            }
            if (solid < 180 || solid > colors.Length * .94f)
                throw new InvalidOperationException($"Rock bake has {solid} solid pixels, expected a cutout silhouette.");
            return colors;
        }

        private static T Load<T>(string path) where T : Object => Require(path, AssetDatabase.LoadAssetAtPath<T>(path));

        private static T Require<T>(string name, T asset) where T : Object
            => asset ? asset : throw new InvalidOperationException("Missing rock bake input " + name);
    }
}
